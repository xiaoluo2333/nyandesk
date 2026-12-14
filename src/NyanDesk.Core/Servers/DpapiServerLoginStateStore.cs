using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Core.Servers;

/// <summary>
/// Stores the server login record as a DPAPI-protected blob in a single file.
/// The caller is responsible for directory ACLs (SYSTEM + Administrators in production).
/// </summary>
public sealed class DpapiServerLoginStateStore : IServerLoginStateStore
{
    private static readonly byte[] Entropy = SHA256.HashData("NyanDesk/server-login/v1"u8);

    /// <summary>Creates a store for the given file path.</summary>
    public DpapiServerLoginStateStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    /// <summary>Absolute path of the DPAPI blob.</summary>
    public string FilePath { get; }

    /// <inheritdoc />
    [SupportedOSPlatform("windows")]
    public async Task<ServerLoginRecord?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        byte[] blob = await File.ReadAllBytesAsync(FilePath, cancellationToken).ConfigureAwait(false);
        byte[] payload;
        try
        {
            payload = ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException ex)
        {
            throw new ServerLoginException(
                ServerLoginError.StoreFailure,
                "The server login record could not be decrypted or was tampered with.",
                ex);
        }

        try
        {
            return ServerLoginStateSerializer.Deserialize(payload);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or DecoderFallbackException)
        {
            throw new ServerLoginException(
                ServerLoginError.StoreFailure,
                "The server login record is invalid.",
                ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    [SupportedOSPlatform("windows")]
    public async Task SaveAsync(ServerLoginRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        byte[] payload = ServerLoginStateSerializer.Serialize(record);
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

    /// <inheritdoc />
    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }

        return Task.CompletedTask;
    }
}
