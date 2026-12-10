using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace NyanDesk.Ipc;

/// <summary>
/// Client connection to the local service pipe. Performs the nonce handshake and
/// authenticates every subsequent frame with the derived session key.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class IpcClientConnection : IAsyncDisposable
{
    private readonly NamedPipeClientStream _stream;
    private byte[]? _sessionKey;

    private IpcClientConnection(NamedPipeClientStream stream, byte[] sessionKey)
    {
        _stream = stream;
        _sessionKey = sessionKey;
    }

    /// <summary>Connects to the pipe and completes the handshake.</summary>
    public static async Task<IpcClientConnection> ConnectAsync(
        string pipeName,
        TimeSpan connectTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);

        var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            int timeoutMilliseconds = connectTimeout <= TimeSpan.Zero
                ? 1
                : (int)Math.Min(int.MaxValue, connectTimeout.TotalMilliseconds);
            await stream.ConnectAsync(timeoutMilliseconds, cancellationToken).ConfigureAwait(false);

            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            handshakeCts.CancelAfter(IpcConstants.HandshakeTimeout);
            byte[] sessionKey = await IpcHandshake.ConnectClientAsync(stream, handshakeCts.Token).ConfigureAwait(false);
            return new IpcClientConnection(stream, sessionKey);
        }
        catch
        {
            // Any failure before the handshake completes means the connection is unusable.
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Requests the public device identity from the service.</summary>
    public async Task<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken = default)
    {
        IpcMessage response = await SendAsync(
            IpcMessageType.GetIdentity,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);

        if (response.Type == IpcMessageType.Error)
        {
            throw CreateRemoteException(response.Payload);
        }

        if (response.Type != IpcMessageType.IdentityResult)
        {
            throw new IpcProtocolException(
                IpcProtocolError.UnexpectedResponse,
                "Service returned an unexpected identity response.");
        }

        IdentityResultPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize(response.Payload, IpcJsonContext.Default.IdentityResultPayload);
        }
        catch (JsonException ex)
        {
            throw new IpcProtocolException(IpcProtocolError.UnexpectedResponse, "Identity payload is malformed.", ex);
        }

        return payload ?? throw new IpcProtocolException(
            IpcProtocolError.UnexpectedResponse,
            "Identity payload is empty.");
    }

    /// <summary>Requests the current sanitized server login state.</summary>
    public Task<ServerLoginStatePayload> GetServerLoginStateAsync(CancellationToken cancellationToken = default) =>
        SendServerLoginAsync(IpcMessageType.GetServerLoginState, ReadOnlyMemory<byte>.Empty, cancellationToken);

    /// <summary>Logs in with a server key; the key is sent only over the authenticated local pipe.</summary>
    public Task<ServerLoginStatePayload> ServerKeyLoginAsync(
        string serverUrl,
        string serverKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverKey);

        byte[] request = JsonSerializer.SerializeToUtf8Bytes(
            new ServerLoginRequestPayload(serverUrl, serverKey),
            IpcJsonContext.Default.ServerLoginRequestPayload);
        return SendServerLoginAsync(IpcMessageType.ServerKeyLogin, request, cancellationToken);
    }

    /// <summary>Removes the stored server key.</summary>
    public Task<ServerLoginStatePayload> ServerLogoutAsync(CancellationToken cancellationToken = default) =>
        SendServerLoginAsync(IpcMessageType.ServerLogout, ReadOnlyMemory<byte>.Empty, cancellationToken);

    /// <summary>Sends a Ping and expects Pong.</summary>
    public async Task PingAsync(CancellationToken cancellationToken = default)
    {
        IpcMessage response = await SendAsync(
            IpcMessageType.Ping,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);

        if (response.Type == IpcMessageType.Error)
        {
            throw CreateRemoteException(response.Payload);
        }

        if (response.Type != IpcMessageType.Pong)
        {
            throw new IpcProtocolException(
                IpcProtocolError.UnexpectedResponse,
                "Service returned an unexpected ping response.");
        }
    }

    /// <summary>
    /// Sends one authenticated frame and reads one response. Intended for
    /// diagnostics and tests; application code should use typed methods.
    /// </summary>
    public async Task<IpcMessage> SendAsync(
        IpcMessageType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        byte[] sessionKey = _sessionKey
            ?? throw new ObjectDisposedException(nameof(IpcClientConnection));

        await IpcMessageCodec.WriteAsync(_stream, type, payload, sessionKey, cancellationToken).ConfigureAwait(false);

        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        readCts.CancelAfter(IpcConstants.IdleTimeout);
        IpcMessage? response = await IpcMessageCodec.ReadAsync(_stream, sessionKey, readCts.Token).ConfigureAwait(false);
        return response ?? throw new IOException("The local service closed the connection.");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_sessionKey is not null)
        {
            CryptographicOperations.ZeroMemory(_sessionKey);
            _sessionKey = null;
        }

        await _stream.DisposeAsync().ConfigureAwait(false);
    }

    private async Task<ServerLoginStatePayload> SendServerLoginAsync(
        IpcMessageType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        IpcMessage response = await SendAsync(type, payload, cancellationToken).ConfigureAwait(false);
        if (response.Type == IpcMessageType.Error)
        {
            throw CreateRemoteException(response.Payload);
        }

        if (response.Type != IpcMessageType.ServerLoginState)
        {
            throw new IpcProtocolException(
                IpcProtocolError.UnexpectedResponse,
                "Service returned an unexpected server login response.");
        }

        ServerLoginStatePayload? state;
        try
        {
            state = JsonSerializer.Deserialize(response.Payload, IpcJsonContext.Default.ServerLoginStatePayload);
        }
        catch (JsonException ex)
        {
            throw new IpcProtocolException(
                IpcProtocolError.UnexpectedResponse,
                "Server login payload is malformed.",
                ex);
        }

        return state ?? throw new IpcProtocolException(
            IpcProtocolError.UnexpectedResponse,
            "Server login payload is empty.");
    }

    private static IpcRemoteException CreateRemoteException(byte[] payload)
    {
        try
        {
            IpcErrorPayload? error = JsonSerializer.Deserialize(payload, IpcJsonContext.Default.IpcErrorPayload);
            if (error is not null)
            {
                return new IpcRemoteException(error.Code, error.Message);
            }
        }
        catch (JsonException)
        {
        }

        return new IpcRemoteException(IpcErrorCodes.InternalError, "The local service returned an error.");
    }
}
