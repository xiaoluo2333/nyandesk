using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace NyanDesk.Core.Devices;

/// <summary>
/// Stores the device identity as a DPAPI-protected blob in a single file.
/// The caller is responsible for directory ACLs (SYSTEM + Administrators in production).
/// </summary>
public sealed class DpapiDeviceIdentityStore : IDeviceIdentityStore
{
    private static readonly byte[] Entropy = SHA256.HashData("NyanDesk/device-identity/v1"u8);

    /// <summary>Creates a store for the given file path.</summary>
    public DpapiDeviceIdentityStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    /// <summary>Absolute path of the DPAPI blob.</summary>
    public string FilePath { get; }

    /// <inheritdoc />
    [SupportedOSPlatform("windows")]
    public async Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        byte[] blob = await File.ReadAllBytesAsync(FilePath, cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] payload = ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser);
            try
            {
                return DeviceIdentitySerializer.Deserialize(payload);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(payload);
            }
        }
        catch (CryptographicException ex)
        {
            throw new DeviceIdentityStoreException(
                "Device identity blob could not be decrypted or was tampered with.",
                ex);
        }
        catch (InvalidDataException ex)
        {
            throw new DeviceIdentityStoreException(
                "Device identity payload is invalid.",
                ex);
        }
    }

    /// <inheritdoc />
    [SupportedOSPlatform("windows")]
    public async Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);

        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        byte[] payload = DeviceIdentitySerializer.Serialize(identity);
        byte[] blob;
        try
        {
            blob = ProtectedData.Protect(payload, Entropy, DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }

        string tempPath = FilePath + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, blob, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, FilePath, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
