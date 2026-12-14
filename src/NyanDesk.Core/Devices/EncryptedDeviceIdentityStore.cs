using NyanDesk.Core.Storage;
using System.Security.Cryptography;

namespace NyanDesk.Core.Devices;

/// <summary>
/// Stores the device identity in an AES-256-GCM encrypted file for platforms
/// without DPAPI. The plaintext payload format is identical to the DPAPI store.
/// </summary>
public sealed class EncryptedDeviceIdentityStore : IDeviceIdentityStore
{
    private readonly ProtectedFileStore _store;

    /// <summary>Creates a store protected by <paramref name="keyProvider"/>.</summary>
    public EncryptedDeviceIdentityStore(string filePath, IEncryptionKeyProvider keyProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(keyProvider);
        FilePath = Path.GetFullPath(filePath);
        _store = new ProtectedFileStore(FilePath, "NyanDesk/device-identity/v1", keyProvider);
    }

    /// <summary>Absolute path of the encrypted identity blob.</summary>
    public string FilePath { get; }

    /// <inheritdoc />
    public async Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default)
    {
        byte[]? payload;
        try
        {
            payload = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or CryptographicException)
        {
            throw new DeviceIdentityStoreException(
                "Device identity blob could not be decrypted or was tampered with.",
                ex);
        }

        if (payload is null)
        {
            return null;
        }

        try
        {
            return DeviceIdentitySerializer.Deserialize(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new DeviceIdentityStoreException("Device identity payload is invalid.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);

        byte[] payload = DeviceIdentitySerializer.Serialize(identity);
        try
        {
            await _store.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }
}
