using NyanDesk.Core.Devices;

namespace NyanDesk.Core.Servers;

/// <summary>
/// Validates and persists the server-key login. The key is stored with DPAPI and
/// only masked metadata is returned to the UI or IPC peer.
/// </summary>
public sealed class ServerLoginService : IDisposable
{
    private readonly DeviceIdentityService _identityService;
    private readonly IServerLoginStateStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public ServerLoginService(DeviceIdentityService identityService, IServerLoginStateStore store)
    {
        ArgumentNullException.ThrowIfNull(identityService);
        ArgumentNullException.ThrowIfNull(store);
        _identityService = identityService;
        _store = store;
    }

    /// <summary>Returns the current login state without exposing the server key.</summary>
    public async Task<ServerLoginState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ServerLoginRecord? record = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            DeviceIdentityInfo identity = await GetIdentityAsync(cancellationToken).ConfigureAwait(false);
            return ToState(record, identity);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Validates and persists a server-key login.</summary>
    public async Task<ServerLoginState> LoginAsync(
        ServerLoginRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (ServerEndpoint.Validate(request.ServerUrl, out Uri? endpoint) != ServerEndpointError.None ||
            endpoint is null)
        {
            throw new ServerLoginException(ServerLoginError.InvalidServerUrl, "The server URL is invalid.");
        }

        if (ServerKeyPolicy.Validate(request.ServerKey) != ServerKeyValidationError.None)
        {
            throw new ServerLoginException(ServerLoginError.InvalidServerKey, "The server key is invalid.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DeviceIdentityInfo identity = await GetIdentityAsync(cancellationToken).ConfigureAwait(false);
            var record = new ServerLoginRecord(
                endpoint,
                request.ServerKey,
                DateTimeOffset.UtcNow,
                identity.FingerprintHex);

            try
            {
                await _store.SaveAsync(record, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ServerLoginException)
            {
                throw new ServerLoginException(
                    ServerLoginError.StoreFailure,
                    "The server login could not be saved.",
                    ex);
            }

            return ToState(record, identity);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Runs <paramref name="operation"/> with the stored server endpoint and key without
    /// exposing the key outside this service. Throws <see cref="ServerLoginException"/>
    /// with <see cref="ServerLoginError.NotLoggedIn"/> when no credential is stored.
    /// </summary>
    public async Task<T> WithCredentialAsync<T>(
        Func<Uri, string, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ServerLoginRecord? record = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (record is null)
            {
                throw new ServerLoginException(
                    ServerLoginError.NotLoggedIn,
                    "尚未登录服务器，请先在首页使用服务器密钥登录。");
            }

            return await operation(record.ServerUrl, record.ServerKey, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Removes the stored server key and returns the logged-out state.</summary>
    public async Task<ServerLoginState> LogoutAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                await _store.ClearAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ServerLoginException(
                    ServerLoginError.StoreFailure,
                    "The server login could not be removed.",
                    ex);
            }

            DeviceIdentityInfo identity = await GetIdentityAsync(cancellationToken).ConfigureAwait(false);
            return ToState(record: null, identity);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<DeviceIdentityInfo> GetIdentityAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _identityService.GetOrCreateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceIdentityStoreException ex)
        {
            throw new ServerLoginException(
                ServerLoginError.IdentityUnavailable,
                "The device identity is unavailable.",
                ex);
        }
    }

    private static ServerLoginState ToState(ServerLoginRecord? record, DeviceIdentityInfo identity)
    {
        if (record is null)
        {
            return new ServerLoginState(
                IsLoggedIn: false,
                ServerUrl: null,
                ServerHost: null,
                KeyMasked: null,
                KeyFingerprintHex: null,
                LoggedInAtUtc: null,
                identity.FingerprintHex);
        }

        return new ServerLoginState(
            IsLoggedIn: true,
            record.ServerUrl.AbsoluteUri,
            ServerEndpoint.GetDisplayHost(record.ServerUrl),
            ServerKeyPolicy.Mask(record.ServerKey),
            ServerKeyPolicy.ComputeFingerprint(record.ServerKey),
            record.LoggedInAtUtc,
            identity.FingerprintHex);
    }
}
