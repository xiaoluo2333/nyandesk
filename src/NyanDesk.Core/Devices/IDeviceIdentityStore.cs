namespace NyanDesk.Core.Devices;

/// <summary>Persistence boundary for the device identity.</summary>
public interface IDeviceIdentityStore
{
    /// <summary>Loads the stored identity, or <c>null</c> when none exists.</summary>
    Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Persists the identity, replacing any existing value.</summary>
    Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default);
}
