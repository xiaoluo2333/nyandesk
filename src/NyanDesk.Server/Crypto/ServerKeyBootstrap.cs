using System.Security.Cryptography;
using System.Text.Json;
using NyanDesk.Core.Servers;

namespace NyanDesk.Server.Crypto;

/// <summary>
/// Creates, loads and verifies the single server key stored in
/// <c>admin-key.json</c>. Verification uses Argon2id and a constant-time
/// comparison so failures leak nothing beyond "rejected".
/// </summary>
public static class ServerKeyBootstrap
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    /// <summary>Loads the stored key record, or returns <c>null</c> when none exists.</summary>
    public static async Task<AdminKeyRecord?> TryLoadAsync(
        string dataDirectory,
        CancellationToken cancellationToken = default)
    {
        string path = ServerDataLayout.GetAdminKeyFilePath(dataDirectory);
        if (!File.Exists(path))
        {
            return null;
        }

        byte[] json = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<AdminKeyRecord>(json, SerializerOptions);
    }

    /// <summary>
    /// Hashes <paramref name="plaintextKey"/> and atomically replaces
    /// <c>admin-key.json</c>. Used on first start and by tests that need a known key.
    /// </summary>
    public static async Task<AdminKeyRecord> CreateAsync(
        string dataDirectory,
        string plaintextKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ServerKeyValidationError validation = ServerKeyPolicy.Validate(plaintextKey);
        if (validation != ServerKeyValidationError.None)
        {
            throw new ArgumentException($"The server key is invalid ({validation}).", nameof(plaintextKey));
        }

        ServerDataLayout.EnsureDirectory(dataDirectory);

        byte[] salt = Argon2idHasher.GenerateSalt();
        byte[] hash = Argon2idHasher.Hash(plaintextKey, salt);
        var record = new AdminKeyRecord
        {
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(hash),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(record, SerializerOptions);
        await ServerDataLayout
            .WriteFileAtomicAsync(ServerDataLayout.GetAdminKeyFilePath(dataDirectory), json, cancellationToken)
            .ConfigureAwait(false);

        return record;
    }

    /// <summary>
    /// Ensures a key exists. A generated key is returned exactly once so the caller
    /// can print it; later calls return <see cref="ServerKeyInitialization.Created"/>
    /// <c>false</c> and never expose the key again.
    /// </summary>
    public static async Task<ServerKeyInitialization> EnsureAsync(
        string dataDirectory,
        string? providedKey,
        CancellationToken cancellationToken = default)
    {
        AdminKeyRecord? existing = await TryLoadAsync(dataDirectory, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return new ServerKeyInitialization(false, null);
        }

        string key = providedKey ?? ServerKeyGenerator.Generate();
        await CreateAsync(dataDirectory, key, cancellationToken).ConfigureAwait(false);
        return new ServerKeyInitialization(true, key);
    }

    /// <summary>Verifies <paramref name="candidate"/> against a stored record in constant time.</summary>
    public static bool Verify(string? candidate, AdminKeyRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(record.Salt);
            expected = Convert.FromBase64String(record.Hash);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length == 0 || expected.Length == 0)
        {
            return false;
        }

        byte[] actual = Argon2idHasher.Hash(
            candidate,
            salt,
            record.MemoryKiB,
            record.Iterations,
            record.Parallelism,
            record.OutputBytes);

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
