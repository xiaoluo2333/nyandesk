using NyanDesk.Core.Storage;
using System.Security.Cryptography;

namespace NyanDesk.Core.Servers;

/// <summary>
/// Stores the server login record in an AES-256-GCM encrypted file for platforms
/// without DPAPI. The plaintext payload format is identical to the DPAPI store.
/// </summary>
public sealed class EncryptedServerLoginStateStore : IServerLoginStateStore
{
    private readonly ProtectedFileStore _store;

    /// <summary>Creates a store protected by <paramref name="keyProvider"/>.</summary>
    public EncryptedServerLoginStateStore(string filePath, IEncryptionKeyProvider keyProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(keyProvider);
        FilePath = Path.GetFullPath(filePath);
        _store = new ProtectedFileStore(FilePath, "NyanDesk/server-login/v1", keyProvider);
    }

    /// <summary>Absolute path of the encrypted login blob.</summary>
    public string FilePath { get; }

    /// <inheritdoc />
    public async Task<ServerLoginRecord?> LoadAsync(CancellationToken cancellationToken = default)
    {
        byte[]? payload;
        try
        {
            payload = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or CryptographicException)
        {
            throw new ServerLoginException(
                ServerLoginError.StoreFailure,
                "The server login record could not be decrypted or was tampered with.",
                ex);
        }

        if (payload is null)
        {
            return null;
        }

        try
        {
            return ServerLoginStateSerializer.Deserialize(payload);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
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
    public async Task SaveAsync(ServerLoginRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        byte[] payload = ServerLoginStateSerializer.Serialize(record);
        try
        {
            await _store.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ServerLoginException(
                ServerLoginError.StoreFailure,
                "The server login could not be saved.",
                ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    public Task ClearAsync(CancellationToken cancellationToken = default) =>
        _store.DeleteAsync(cancellationToken);
}
