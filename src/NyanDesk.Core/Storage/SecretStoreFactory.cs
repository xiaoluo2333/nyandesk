using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;

namespace NyanDesk.Core.Storage;

/// <summary>
/// Chooses the platform secret store without branching the domain logic:
/// DPAPI on Windows, AES-256-GCM files elsewhere.
/// </summary>
public static class SecretStoreFactory
{
    /// <summary>File name of the device identity blob.</summary>
    public const string DeviceIdentityFileName = "device-identity.bin";

    /// <summary>File name of the server login blob.</summary>
    public const string ServerLoginFileName = "server-login.bin";

    /// <summary>Creates the device identity store for <paramref name="dataDirectory"/>.</summary>
    public static IDeviceIdentityStore CreateDeviceIdentityStore(
        string dataDirectory,
        IEncryptionKeyProvider? keyProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        string path = Path.Combine(dataDirectory, DeviceIdentityFileName);
        if (OperatingSystem.IsWindows())
        {
            return new DpapiDeviceIdentityStore(path);
        }

        ArgumentNullException.ThrowIfNull(keyProvider);
        return new EncryptedDeviceIdentityStore(path, keyProvider);
    }

    /// <summary>Creates the server login store for <paramref name="dataDirectory"/>.</summary>
    public static IServerLoginStateStore CreateServerLoginStateStore(
        string dataDirectory,
        IEncryptionKeyProvider? keyProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        string path = Path.Combine(dataDirectory, ServerLoginFileName);
        if (OperatingSystem.IsWindows())
        {
            return new DpapiServerLoginStateStore(path);
        }

        ArgumentNullException.ThrowIfNull(keyProvider);
        return new EncryptedServerLoginStateStore(path, keyProvider);
    }
}
