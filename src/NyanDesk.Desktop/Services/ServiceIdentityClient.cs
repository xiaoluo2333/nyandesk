using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Ipc;

namespace NyanDesk.Desktop.Services;

/// <summary>The local service could not be reached or returned no identity.</summary>
public sealed class ServiceUnavailableException : Exception
{
    public ServiceUnavailableException()
    {
    }

    public ServiceUnavailableException(string message)
        : base(message)
    {
    }

    public ServiceUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The service rejected a server-key login or could not persist it.</summary>
public sealed class ServiceLoginException : Exception
{
    public ServiceLoginException(string code, string message)
        : base(message) => Code = code;

    public ServiceLoginException(string code, string message, Exception innerException)
        : base(message, innerException) => Code = code;

    /// <summary>Stable IPC error code.</summary>
    public string Code { get; }
}

/// <summary>Reads public identity and server-login state from the local service over IPC.</summary>
public sealed class ServiceIdentityClient
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Queries the service, throwing <see cref="ServiceUnavailableException"/> on failure.</summary>
    public async Task<DeviceIdentityInfo> GetIdentityAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using IpcClientConnection client = await ConnectAsync(cancellationToken).ConfigureAwait(false);
            IdentityResultPayload payload = await client.GetIdentityAsync(cancellationToken).ConfigureAwait(false);
            DeviceCode code = DeviceCode.Parse(payload.DeviceCode);
            return new DeviceIdentityInfo(
                code.Value,
                code.ToDisplayString(),
                code.ToCompactString(),
                payload.PublicKey,
                payload.Fingerprint,
                payload.CollisionCounter);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            throw new ServiceUnavailableException("The NyanDesk service is unavailable.", ex);
        }
    }

    /// <summary>Returns the sanitized server login state.</summary>
    public async Task<ServerLoginState> GetServerLoginStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using IpcClientConnection client = await ConnectAsync(cancellationToken).ConfigureAwait(false);
            ServerLoginStatePayload payload = await client.GetServerLoginStateAsync(cancellationToken)
                .ConfigureAwait(false);
            return Map(payload);
        }
        catch (IpcRemoteException ex)
        {
            throw new ServiceLoginException(ex.Code, ex.Message, ex);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            throw new ServiceUnavailableException("The NyanDesk service is unavailable.", ex);
        }
    }

    /// <summary>Sends a server-key login to the service.</summary>
    public async Task<ServerLoginState> LoginAsync(
        string serverUrl,
        string serverKey,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using IpcClientConnection client = await ConnectAsync(cancellationToken).ConfigureAwait(false);
            ServerLoginStatePayload payload = await client.ServerKeyLoginAsync(
                serverUrl,
                serverKey,
                cancellationToken).ConfigureAwait(false);
            return Map(payload);
        }
        catch (IpcRemoteException ex)
        {
            throw new ServiceLoginException(ex.Code, ex.Message, ex);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            throw new ServiceUnavailableException("The NyanDesk service is unavailable.", ex);
        }
    }

    /// <summary>Removes the stored server key.</summary>
    public async Task<ServerLoginState> LogoutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using IpcClientConnection client = await ConnectAsync(cancellationToken).ConfigureAwait(false);
            ServerLoginStatePayload payload = await client.ServerLogoutAsync(cancellationToken).ConfigureAwait(false);
            return Map(payload);
        }
        catch (IpcRemoteException ex)
        {
            throw new ServiceLoginException(ex.Code, ex.Message, ex);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            throw new ServiceUnavailableException("The NyanDesk service is unavailable.", ex);
        }
    }

    /// <summary>Executes a server TLS management operation through the service.</summary>
    public async Task<ServerTlsResultPayload> ServerTlsAsync(
        ServerTlsRequestPayload request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using IpcClientConnection client = await ConnectAsync(cancellationToken).ConfigureAwait(false);
            return await client.ServerTlsAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (IpcRemoteException ex)
        {
            throw new ServiceLoginException(ex.Code, ex.Message, ex);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            throw new ServiceUnavailableException("The NyanDesk service is unavailable.", ex);
        }
    }

    private static async Task<IpcClientConnection> ConnectAsync(CancellationToken cancellationToken) =>
        await IpcClientConnection.ConnectAsync(
            IpcServerEndpoint.Resolve(),
            ConnectTimeout,
            cancellationToken).ConfigureAwait(false);

    private static ServerLoginState Map(ServerLoginStatePayload payload) =>
        new(
            payload.IsLoggedIn,
            payload.ServerUrl,
            payload.ServerHost,
            payload.KeyMasked,
            payload.KeyFingerprint,
            payload.LoggedInAtUtc,
            payload.DeviceFingerprint);

    private static bool IsTransportFailure(Exception ex) =>
        ex is TimeoutException or IOException or UnauthorizedAccessException or IpcProtocolException
            or IpcRemoteException;
}
