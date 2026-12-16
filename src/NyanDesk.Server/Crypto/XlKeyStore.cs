namespace NyanDesk.Server.Crypto;

/// <summary>Contents of a decrypted <c>.xlkey</c> file.</summary>
/// <param name="ServerKey">The 114-character server key.</param>
/// <param name="Fingerprint">Lowercase hex SHA-256 of the UTF-8 key.</param>
public sealed record XlKeyContent(string ServerKey, string Fingerprint);

/// <summary>
/// Creates and reads the encrypted server-key file. The plaintext key only exists
/// in memory and is never written next to the encrypted container.
/// </summary>
public static class XlKeyStore
{
    /// <summary>File name of the encrypted server key.</summary>
    public const string FileName = ".xlkey";

    /// <summary>Full path of <c>.xlkey</c> below <paramref name="dataDirectory"/>.</summary>
    public static string GetPath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(dataDirectory, FileName);
    }

    /// <summary>Loads and decrypts the file, or returns <c>null</c> when it is absent.</summary>
    public static async Task<XlKeyContent?> TryLoadAsync(
        string dataDirectory,
        CancellationToken cancellationToken = default)
    {
        string path = GetPath(dataDirectory);
        if (!File.Exists(path))
        {
            return null;
        }

        byte[] masterMaterial = await MasterKeyFile
            .GetOrCreateAsync(dataDirectory, cancellationToken)
            .ConfigureAwait(false);
        (string serverKey, byte[] fingerprint) = await XlKeyFile
            .ReadAsync(path, masterMaterial, MachineBinding.CurrentHash(), cancellationToken)
            .ConfigureAwait(false);

        return new XlKeyContent(serverKey, Convert.ToHexStringLower(fingerprint));
    }

    /// <summary>Encrypts <paramref name="serverKey"/> into a new <c>.xlkey</c> file.</summary>
    public static async Task<XlKeyContent> CreateAsync(
        string dataDirectory,
        string serverKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentException.ThrowIfNullOrEmpty(serverKey);

        ServerDataLayout.EnsureDirectory(dataDirectory);
        byte[] masterMaterial = await MasterKeyFile
            .GetOrCreateAsync(dataDirectory, cancellationToken)
            .ConfigureAwait(false);
        byte[] fingerprint = await XlKeyFile
            .WriteAsync(
                GetPath(dataDirectory),
                serverKey,
                masterMaterial,
                MachineBinding.CurrentHash(),
                cancellationToken)
            .ConfigureAwait(false);

        return new XlKeyContent(serverKey, Convert.ToHexStringLower(fingerprint));
    }

    /// <summary>
    /// Deletes the encrypted key and the legacy Argon2 record, then installs a
    /// freshly generated key. The new plaintext is returned exactly once so the
    /// caller can print it.
    /// </summary>
    public static async Task<XlKeyContent> ResetAsync(
        string dataDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ServerDataLayout.EnsureDirectory(dataDirectory);

        DeleteIfExists(GetPath(dataDirectory));
        DeleteIfExists(ServerDataLayout.GetAdminKeyFilePath(dataDirectory));

        string serverKey = ServerKeyGenerator.Generate();
        return await CreateAsync(dataDirectory, serverKey, cancellationToken).ConfigureAwait(false);
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
