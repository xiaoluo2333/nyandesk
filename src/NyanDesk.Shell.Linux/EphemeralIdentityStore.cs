using NyanDesk.Core.Devices;

namespace NyanDesk.Shell.Linux;

/// <summary>
/// In-memory identity for the unauthenticated health probe. It never touches disk:
/// the probe only needs a signature-capable identity, and the real identity stays
/// with the local service.
/// </summary>
internal sealed class EphemeralIdentityStore : IDeviceIdentityStore
{
    private DeviceIdentity? _identity;

    public Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_identity);

    public Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
    {
        _identity = identity;
        return Task.CompletedTask;
    }
}
