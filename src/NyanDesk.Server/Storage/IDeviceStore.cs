using NyanDesk.Server.Devices;

namespace NyanDesk.Server.Storage;

/// <summary>
/// Persistence contract for device public keys. The JSON implementation is
/// <see cref="DeviceRegistry"/>; <see cref="PostgresDeviceStore"/> stores the same
/// records in <c>nd_devices</c>.
/// </summary>
public interface IDeviceStore
{
    /// <summary>Finds a device by its compact nine-digit code.</summary>
    Task<DeviceRecord?> FindAsync(string deviceCode, CancellationToken cancellationToken = default);

    /// <summary>Returns every registered device ordered by compact device code.</summary>
    Task<IReadOnlyList<DeviceRecord>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers a public key. Repeated registration of the same key is idempotent
    /// and keeps the original registration time.
    /// </summary>
    Task<DeviceRegistrationResult> RegisterAsync(
        ReadOnlyMemory<byte> publicKey,
        uint collisionCounter,
        string deviceName,
        string platform,
        CancellationToken cancellationToken = default);
}
