namespace NyanDesk.Core.Devices;

/// <summary>
/// Loads or creates the single device identity and caches it for the process lifetime.
/// Concurrent callers observe exactly one identity.
/// </summary>
public sealed class DeviceIdentityService : IDisposable
{
    private readonly IDeviceIdentityStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DeviceIdentity? _identity;
    private bool _disposed;

    public DeviceIdentityService(IDeviceIdentityStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Returns the existing identity, creating and persisting one on first use.</summary>
    public async Task<DeviceIdentityInfo> GetOrCreateAsync(CancellationToken cancellationToken = default)
    {
        DeviceIdentity identity = await GetIdentityAsync(cancellationToken).ConfigureAwait(false);
        return DeviceIdentityInfo.From(identity);
    }

    /// <summary>
    /// Signs <paramref name="message"/> with the device private key. The seed never
    /// leaves this type, so callers cannot leak it into logs or IPC payloads.
    /// </summary>
    public async Task<byte[]> SignAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        DeviceIdentity identity = await GetIdentityAsync(cancellationToken).ConfigureAwait(false);
        return identity.Sign(message.Span);
    }

    private async Task<DeviceIdentity> GetIdentityAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        DeviceIdentity? cached = Volatile.Read(ref _identity);
        if (cached is not null)
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_identity is null)
            {
                DeviceIdentity? loaded = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
                if (loaded is null)
                {
                    loaded = DeviceIdentity.Create();
                    await _store.SaveAsync(loaded, cancellationToken).ConfigureAwait(false);
                }

                Volatile.Write(ref _identity, loaded);
            }

            return _identity;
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
}
