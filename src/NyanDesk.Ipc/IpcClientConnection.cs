using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace NyanDesk.Ipc;

/// <summary>
/// Client connection to the local service channel. Performs the nonce handshake and
/// authenticates every subsequent frame with the derived session key. The transport
/// (named pipe or Unix domain socket) is chosen by <see cref="IpcServerEndpoint"/>.
/// </summary>
public sealed class IpcClientConnection : IAsyncDisposable
{
    private readonly Stream _stream;
    private byte[]? _sessionKey;

    private IpcClientConnection(Stream stream, byte[] sessionKey)
    {
        _stream = stream;
        _sessionKey = sessionKey;
    }

    /// <summary>Connects to a Windows named pipe and completes the handshake.</summary>
    [SupportedOSPlatform("windows")]
    public static Task<IpcClientConnection> ConnectAsync(
        string pipeName,
        TimeSpan connectTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        return ConnectAsync(IpcServerEndpoint.ForNamedPipe(pipeName), connectTimeout, cancellationToken);
    }

    /// <summary>Connects to <paramref name="endpoint"/> and completes the handshake.</summary>
    public static Task<IpcClientConnection> ConnectAsync(
        IpcServerEndpoint endpoint,
        TimeSpan connectTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return endpoint.UnixSocketPath is null
            ? ConnectPipeAsync(endpoint.Name, connectTimeout, cancellationToken)
            : ConnectUnixSocketAsync(endpoint.UnixSocketPath, connectTimeout, cancellationToken);
    }

    private static async Task<IpcClientConnection> ConnectPipeAsync(
        string pipeName,
        TimeSpan connectTimeout,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Named pipes are only available on Windows.");
        }

        var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await stream.ConnectAsync(ToTimeoutMilliseconds(connectTimeout), cancellationToken)
                .ConfigureAwait(false);
            return await CompleteHandshakeAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Any failure before the handshake completes means the connection is unusable.
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<IpcClientConnection> ConnectUnixSocketAsync(
        string socketPath,
        TimeSpan connectTimeout,
        CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Unix domain sockets are not available on Windows.");
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (connectTimeout > TimeSpan.Zero)
            {
                timeoutCts.CancelAfter(connectTimeout);
            }

            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), timeoutCts.Token)
                .ConfigureAwait(false);

            var stream = new NetworkStream(socket, ownsSocket: true);
            return await CompleteHandshakeAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            throw new TimeoutException("Timed out while connecting to the local service.");
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task<IpcClientConnection> CompleteHandshakeAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        try
        {
            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            handshakeCts.CancelAfter(IpcConstants.HandshakeTimeout);
            byte[] sessionKey = await IpcHandshake.ConnectClientAsync(stream, handshakeCts.Token)
                .ConfigureAwait(false);
            return new IpcClientConnection(stream, sessionKey);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static int ToTimeoutMilliseconds(TimeSpan timeout) =>
        timeout <= TimeSpan.Zero ? 1 : (int)Math.Min(int.MaxValue, timeout.TotalMilliseconds);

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

    /// <summary>Executes a server TLS management operation through the service.</summary>
    public async Task<ServerTlsResultPayload> ServerTlsAsync(
        ServerTlsRequestPayload request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
            request,
            IpcJsonContext.Default.ServerTlsRequestPayload);
        IpcMessage response = await SendAsync(
            IpcMessageType.ServerTlsRequest,
            payload,
            cancellationToken).ConfigureAwait(false);
        if (response.Type == IpcMessageType.Error)
        {
            throw CreateRemoteException(response.Payload);
        }

        if (response.Type != IpcMessageType.ServerTlsResult)
        {
            throw new IpcProtocolException(
                IpcProtocolError.UnexpectedResponse,
                "Service returned an unexpected server TLS response.");
        }

        ServerTlsResultPayload? result;
        try
        {
            result = JsonSerializer.Deserialize(response.Payload, IpcJsonContext.Default.ServerTlsResultPayload);
        }
        catch (JsonException ex)
        {
            throw new IpcProtocolException(
                IpcProtocolError.UnexpectedResponse,
                "Server TLS result payload is malformed.",
                ex);
        }

        return result ?? throw new IpcProtocolException(
            IpcProtocolError.UnexpectedResponse,
            "Server TLS result payload is empty.");
    }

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
