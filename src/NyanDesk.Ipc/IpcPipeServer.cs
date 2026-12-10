using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace NyanDesk.Ipc;

/// <summary>
/// Windows named-pipe server for the local service channel.
/// The pipe ACL grants the current machine's users and administrators access and
/// explicitly denies network logons. Every accepted connection is handshaken and
/// authenticated with HMAC-SHA256.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class IpcPipeServer : IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly IIpcRequestHandler _handler;
    private readonly Action<string>? _log;
    private readonly SemaphoreSlim _slots = new(IpcConstants.MaxInstances, IpcConstants.MaxInstances);
    private readonly List<Task> _handlers = [];
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private NamedPipeServerStream? _current;
    private Task? _acceptLoop;
    private bool _disposed;

    /// <summary>Creates a server for the given pipe name.</summary>
    public IpcPipeServer(string pipeName, IIpcRequestHandler handler, Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentNullException.ThrowIfNull(handler);
        _pipeName = pipeName;
        _handler = handler;
        _log = log;
    }

    /// <summary>Starts listening. The first pipe instance is created synchronously.</summary>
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
            _current = CreateServer();
        }

        _acceptLoop = AcceptLoopAsync(_cts.Token);
    }

    /// <summary>Stops listening and waits for active connections to finish.</summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_sync)
        {
            cts = _cts;
            loop = _acceptLoop;
            _cts = null;
            _acceptLoop = null;
            _current?.Dispose();
            _current = null;
        }

        cts?.Cancel();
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
            NamedPipeServerStream server;
            lock (_sync)
            {
                server = _current!;
            }

            try
            {
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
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
                server.Dispose();
                break;
            }

            Task handlerTask;
            lock (_sync)
            {
                _handlers.RemoveAll(static task => task.IsCompleted);
                handlerTask = HandleConnectionAsync(server, cancellationToken);
                _handlers.Add(handlerTask);
            }

            _ = handlerTask.ContinueWith(
                static (_, state) => ((SemaphoreSlim)state!).Release(),
                _slots,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            try
            {
                lock (_sync)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    _current = CreateServer();
                }
            }
            catch (IOException)
            {
                _log?.Invoke("ipc.accept.create_failed");
                break;
            }
            catch (UnauthorizedAccessException)
            {
                _log?.Invoke("ipc.accept.create_denied");
                break;
            }
        }
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream server, CancellationToken cancellationToken)
    {
        await using (server)
        {
            byte[]? sessionKey = null;
            try
            {
                _log?.Invoke("ipc.connection.accepted");

                // GetImpersonationUserName requires that the client has already written
                // at least one byte (otherwise Windows returns ERROR_CANNOT_IMPERSONATE).
                // The handshake reads the Hello nonce first; no secrets are exchanged before
                // the identity check below.
                using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    handshakeCts.CancelAfter(IpcConstants.HandshakeTimeout);
                    sessionKey = await IpcHandshake.AcceptServerAsync(server, handshakeCts.Token).ConfigureAwait(false);
                }

                string? user = server.GetImpersonationUserName();
                _log?.Invoke("ipc.connection.identity_checked");
                if (string.IsNullOrEmpty(user))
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
                            message = await IpcMessageCodec.ReadAsync(server, sessionKey, idleCts.Token).ConfigureAwait(false);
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

                    await DispatchAsync(server, sessionKey, message, cancellationToken).ConfigureAwait(false);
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
        NamedPipeServerStream server,
        byte[] sessionKey,
        IpcMessage message,
        CancellationToken cancellationToken)
    {
        switch (message.Type)
        {
            case IpcMessageType.GetIdentity:
                await HandleGetIdentityAsync(server, sessionKey, cancellationToken).ConfigureAwait(false);
                break;

            case IpcMessageType.GetServerLoginState:
                await HandleServerLoginStateAsync(server, sessionKey, cancellationToken).ConfigureAwait(false);
                break;

            case IpcMessageType.ServerKeyLogin:
                await HandleServerKeyLoginAsync(server, sessionKey, message.Payload, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case IpcMessageType.ServerLogout:
                await HandleServerLogoutAsync(server, sessionKey, cancellationToken).ConfigureAwait(false);
                break;

            case IpcMessageType.Ping:
                await IpcMessageCodec.WriteAsync(
                    server,
                    IpcMessageType.Pong,
                    ReadOnlyMemory<byte>.Empty,
                    sessionKey,
                    cancellationToken).ConfigureAwait(false);
                break;

            default:
                _log?.Invoke("ipc.reject.unsupported_type");
                await IpcMessageCodec.WriteAsync(
                    server,
                    IpcMessageType.Error,
                    IpcPayloads.CreateError(IpcErrorCodes.UnsupportedMessage, "Unsupported local message type."),
                    sessionKey,
                    cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private async ValueTask HandleGetIdentityAsync(
        NamedPipeServerStream server,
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
                server,
                IpcMessageType.Error,
                IpcPayloads.CreateError(IpcErrorCodes.IdentityUnavailable, "Device identity is unavailable."),
                sessionKey,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await IpcMessageCodec.WriteAsync(
            server,
            IpcMessageType.IdentityResult,
            IpcPayloads.CreateIdentity(payload),
            sessionKey,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleServerLoginStateAsync(
        NamedPipeServerStream server,
        byte[] sessionKey,
        CancellationToken cancellationToken)
    {
        await WriteServerLoginStateAsync(
            server,
            sessionKey,
            _handler.GetServerLoginStateAsync,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleServerKeyLoginAsync(
        NamedPipeServerStream server,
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
                server,
                sessionKey,
                IpcErrorCodes.InvalidRequest,
                "Server login request is malformed.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request is null)
        {
            await WriteErrorAsync(
                server,
                sessionKey,
                IpcErrorCodes.InvalidRequest,
                "Server login request is empty.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteServerLoginStateAsync(
            server,
            sessionKey,
            token => _handler.ServerKeyLoginAsync(request, token),
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask HandleServerLogoutAsync(
        NamedPipeServerStream server,
        byte[] sessionKey,
        CancellationToken cancellationToken)
    {
        await WriteServerLoginStateAsync(
            server,
            sessionKey,
            _handler.ServerLogoutAsync,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask WriteServerLoginStateAsync(
        NamedPipeServerStream server,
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
                server,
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
                server,
                sessionKey,
                IpcErrorCodes.ServerLoginUnavailable,
                "Server login state is unavailable.",
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await IpcMessageCodec.WriteAsync(
            server,
            IpcMessageType.ServerLoginState,
            IpcPayloads.CreateServerLoginState(payload),
            sessionKey,
            cancellationToken).ConfigureAwait(false);
    }

    private static ValueTask WriteErrorAsync(
        NamedPipeServerStream server,
        byte[] sessionKey,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        IpcMessageCodec.WriteAsync(
            server,
            IpcMessageType.Error,
            IpcPayloads.CreateError(code, message),
            sessionKey,
            cancellationToken);

    private NamedPipeServerStream CreateServer()
    {
        return NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.InOut,
            IpcConstants.MaxInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 64 * 1024,
            outBufferSize: 64 * 1024,
            CreatePipeSecurity());
    }

    private static PipeSecurity CreatePipeSecurity()
    {
        var security = new PipeSecurity();

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Deny));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        // Only the service account may create additional instances of the pipe;
        // otherwise a local user could impersonate the service endpoint.
        using var currentIdentity = WindowsIdentity.GetCurrent();
        if (currentIdentity.User is not null)
        {
            security.AddAccessRule(new PipeAccessRule(
                currentIdentity.User,
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }

        return security;
    }
}
