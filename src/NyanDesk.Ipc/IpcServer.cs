using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace NyanDesk.Ipc;

/// <summary>
/// Local service channel: accepts connections from the platform transport
/// (named pipe on Windows, Unix domain socket elsewhere), performs the HMAC
/// handshake, verifies the peer identity and dispatches authenticated messages.
/// </summary>
public sealed class IpcServer : IAsyncDisposable
{
    private readonly IpcServerEndpoint _endpoint;
    private readonly IIpcRequestHandler _handler;
    private readonly Action<string>? _log;
    private readonly SemaphoreSlim _slots = new(IpcConstants.MaxInstances, IpcConstants.MaxInstances);
    private readonly List<Task> _handlers = [];
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private IpcChannelListener? _listener;
    private Task? _acceptLoop;
    private bool _disposed;

    /// <summary>Creates a server for <paramref name="endpoint"/>.</summary>
    public IpcServer(IpcServerEndpoint endpoint, IIpcRequestHandler handler, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(handler);
        _endpoint = endpoint;
        _handler = handler;
        _log = log;
    }

    /// <summary>Endpoint this server listens on.</summary>
    public IpcServerEndpoint Endpoint => _endpoint;

    /// <summary>Starts listening. The transport is bound synchronously.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_acceptLoop is not null)
        {
            throw new InvalidOperationException("The IPC server is already started.");
        }

        _cts = new CancellationTokenSource();
        lock (_sync)
        {
            _listener = IpcChannelListener.Create(_endpoint, _log);
        }

        _acceptLoop = AcceptLoopAsync(_cts.Token);
    }

    /// <summary>Stops listening and waits for active connections to finish.</summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        IpcChannelListener? listener;
        lock (_sync)
        {
            cts = _cts;
            loop = _acceptLoop;
            listener = _listener;
            _cts = null;
            _acceptLoop = null;
            _listener = null;
        }

        cts?.Cancel();
        if (listener is not null)
        {
            await listener.DisposeAsync().ConfigureAwait(false);
        }

        if (loop is not null)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        Task[] pending;
        lock (_sync)
        {
            pending = _handlers.ToArray();
        }

        if (pending.Length > 0)
        {
            try
            {
                await Task.WhenAll(pending).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        cts?.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
        _disposed = true;
        _slots.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            IpcChannelListener listener;
            lock (_sync)
            {
                listener = _listener ?? throw new ObjectDisposedException(nameof(IpcServer));
            }

            IpcChannelConnection connection;
            try
            {
                connection = await listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                _log?.Invoke($"ipc.accept.socket_error={ex.SocketErrorCode}");
                continue;
            }
            catch (IOException)
            {
                _log?.Invoke("ipc.accept.io_error");
                continue;
            }

            try
            {
                await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await connection.Stream.DisposeAsync().ConfigureAwait(false);
                break;
            }

            Task handlerTask;
            lock (_sync)
            {
                _handlers.RemoveAll(static task => task.IsCompleted);
                handlerTask = HandleConnectionAsync(connection, cancellationToken);
                _handlers.Add(handlerTask);
            }

            _ = handlerTask.ContinueWith(
                static (_, state) => ((SemaphoreSlim)state!).Release(),
                _slots,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private async Task HandleConnectionAsync(IpcChannelConnection connection, CancellationToken cancellationToken)
    {
        await using (connection.Stream)
        {
            byte[]? sessionKey = null;
            try
            {
                _log?.Invoke("ipc.connection.accepted");

                // The handshake must run before the identity check on Windows: the
                // client has to have written a byte before impersonation is allowed.
                // No secret is exchanged before the check below.
                using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    handshakeCts.CancelAfter(IpcConstants.HandshakeTimeout);
                    sessionKey = await IpcHandshake
                        .AcceptServerAsync(connection.Stream, handshakeCts.Token)
                        .ConfigureAwait(false);
                }

                if (!connection.ValidatePeer())
                {
                    _log?.Invoke("ipc.reject.no_identity");
                    return;
                }

                _log?.Invoke("ipc.connection.authenticated");

                while (!cancellationToken.IsCancellationRequested)
                {
                    IpcMessage? message;
                    using (var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        idleCts.CancelAfter(IpcConstants.IdleTimeout);
                        try
                        {
                            message = await IpcMessageCodec
                                .ReadAsync(connection.Stream, sessionKey, idleCts.Token)
                                .ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            _log?.Invoke("ipc.timeout.idle");
                            break;
                        }
                    }

                    if (message is null)
                    {
                        break;
                    }

                    await DispatchAsync(connection.Stream, sessionKey, message, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (IOException ex)
            {
                _log?.Invoke($"ipc.disconnect.hr=0x{ex.HResult:X8}");
            }
            catch (IpcProtocolException ex)
            {
                _log?.Invoke($"ipc.protocol.{ex.Error}");
            }
            finally
            {
                if (sessionKey is not null)
                {
                    CryptographicOperations.ZeroMemory(sessionKey);
                }
            }
        }
    }

    private async ValueTask DispatchAsync(
        Stream stream,
        byte[] sessionKey,
        IpcMessage message,
        CancellationToken cancellationToken)
    {
        switch (message.Type)
        {
            case IpcMessageType.GetIdentity:
                await HandleGetIdentityAsync(stream, sessionKey, cancellationToken).ConfigureAwait(false);
                break;

            case IpcMessageType.GetServerLoginState:
                await HandleServerLoginStateAsync(stream, sessionKey, cancellationToken).ConfigureAwait(false);
                break;

            case IpcMessageType.ServerKeyLogin:
                await HandleServerKeyLoginAsync(stream, sessionKey, message.Payload, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case IpcMessageType.ServerLogout:
                await HandleServerLogoutAsync(stream, sessionKey, cancellationToken).ConfigureAwait(false);
                break;

            case IpcMessageType.ServerTlsRequest:
                await HandleServerTlsAsync(stream, sessionKey, message.Payload, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case IpcMessageType.Ping:
                await IpcMessageCodec.WriteAsync(
                    stream,
                    IpcMessageType.Pong,
                    ReadOnlyMemory<byte>.Empty,
                    sessionKey,
                    cancellationToken).ConfigureAwait(false);
                break;

            default:
                _log?.Invoke("ipc.reject.unsupported_type");
                await IpcMessageCodec.WriteAsync(
                    stream,
                    IpcMessageType.Error,
                    IpcPayloads.CreateError(IpcErrorCodes.UnsupportedMessage, "Unsupported local message type."),
                    sessionKey,
                    cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private async ValueTask HandleGetIdentityAsync(
        Stream stream,
        byte[] sessionKey,
        CancellationToken cancellationToken)
    {
        IdentityResultPayload payload;
        try
        {
            payload = await _handler.GetIdentityAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // The service must answer with a safe error instead of dropping the channel.
        catch (Exception)
#pragma warning restore CA1031
        {
            _log?.Invoke("ipc.identity.unavailable");
            await IpcMessageCodec.WriteAsync(
                stream,
                IpcMessageType.Error,
                IpcPayloads.CreateError(IpcErrorCodes.IdentityUnavailable, "Device identity is unavailable."),
                sessionKey,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await IpcMessageCodec.WriteAsync(
            stream,
            IpcMessageType.IdentityResult,
            IpcPayloads.CreateIdentity(payload),
            sessionKey,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleServerLoginStateAsync(
        Stream stream,
        byte[] sessionKey,
        CancellationToken cancellationToken)
    {
        await WriteServerLoginStateAsync(
            stream,
            sessionKey,
            _handler.GetServerLoginStateAsync,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleServerKeyLoginAsync(
        Stream stream,
        byte[] sessionKey,
        byte[] requestPayload,
        CancellationToken cancellationToken)
    {
        ServerLoginRequestPayload? request;
        try
        {
            request = JsonSerializer.Deserialize(
                requestPayload,
                IpcJsonContext.Default.ServerLoginRequestPayload);
        }
        catch (JsonException)
        {
            await WriteErrorAsync(
                stream,
                sessionKey,
                IpcErrorCodes.InvalidRequest,
                "Server login request is malformed.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request is null)
        {
            await WriteErrorAsync(
                stream,
                sessionKey,
                IpcErrorCodes.InvalidRequest,
                "Server login request is empty.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteServerLoginStateAsync(
            stream,
            sessionKey,
            token => _handler.ServerKeyLoginAsync(request, token),
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleServerLogoutAsync(
        Stream stream,
        byte[] sessionKey,
        CancellationToken cancellationToken)
    {
        await WriteServerLoginStateAsync(
            stream,
            sessionKey,
            _handler.ServerLogoutAsync,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask WriteServerLoginStateAsync(
        Stream stream,
        byte[] sessionKey,
        Func<CancellationToken, ValueTask<ServerLoginStatePayload>> action,
        CancellationToken cancellationToken)
    {
        ServerLoginStatePayload payload;
        try
        {
            payload = await action(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (IpcRemoteException ex)
        {
            _log?.Invoke($"ipc.server_login.{ex.Code}");
            await WriteErrorAsync(
                stream,
                sessionKey,
                ex.Code,
                ex.Message,
                cancellationToken).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031 // The service must answer with a safe error instead of dropping the channel.
        catch (Exception)
#pragma warning restore CA1031
        {
            _log?.Invoke("ipc.server_login.unavailable");
            await WriteErrorAsync(
                stream,
                sessionKey,
                IpcErrorCodes.ServerLoginUnavailable,
                "Server login state is unavailable.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await IpcMessageCodec.WriteAsync(
            stream,
            IpcMessageType.ServerLoginState,
            IpcPayloads.CreateServerLoginState(payload),
            sessionKey,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleServerTlsAsync(
        Stream stream,
        byte[] sessionKey,
        byte[] requestPayload,
        CancellationToken cancellationToken)
    {
        ServerTlsRequestPayload? request;
        try
        {
            request = JsonSerializer.Deserialize(
                requestPayload,
                IpcJsonContext.Default.ServerTlsRequestPayload);
        }
        catch (JsonException)
        {
            await WriteErrorAsync(
                stream,
                sessionKey,
                IpcErrorCodes.InvalidRequest,
                "Server TLS request is malformed.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Operation))
        {
            await WriteErrorAsync(
                stream,
                sessionKey,
                IpcErrorCodes.InvalidRequest,
                "Server TLS request is empty.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        ServerTlsResultPayload result;
        try
        {
            result = await _handler.ServerTlsAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (IpcRemoteException ex)
        {
            _log?.Invoke($"ipc.server_tls.{ex.Code}");
            await WriteErrorAsync(
                stream,
                sessionKey,
                ex.Code,
                ex.Message,
                cancellationToken).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031 // The service must answer with a safe error instead of dropping the channel.
        catch (Exception)
#pragma warning restore CA1031
        {
            _log?.Invoke("ipc.server_tls.unavailable");
            await WriteErrorAsync(
                stream,
                sessionKey,
                IpcErrorCodes.ServerLoginUnavailable,
                "Server TLS operation is unavailable.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await IpcMessageCodec.WriteAsync(
            stream,
            IpcMessageType.ServerTlsResult,
            IpcPayloads.CreateServerTlsResult(result),
            sessionKey,
            cancellationToken).ConfigureAwait(false);
    }

    private static ValueTask WriteErrorAsync(
        Stream stream,
        byte[] sessionKey,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        IpcMessageCodec.WriteAsync(
            stream,
            IpcMessageType.Error,
            IpcPayloads.CreateError(code, message),
            sessionKey,
            cancellationToken);
}
