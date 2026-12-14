namespace NyanDesk.Server.Crypto;

/// <summary>
/// Persisted form of the server key (<c>admin-key.json</c>). Only the Argon2id
/// hash and its salt are stored; the plaintext key never touches disk.
/// </summary>
public sealed record AdminKeyRecord
{
    /// <summary>Document schema version.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Hash algorithm identifier.</summary>
    public string Algorithm { get; init; } = "argon2id";

    /// <summary>Base64-encoded random salt.</summary>
    public string Salt { get; init; } = string.Empty;

    /// <summary>Base64-encoded Argon2id hash.</summary>
    public string Hash { get; init; } = string.Empty;

    /// <summary>Memory cost in KiB used when the hash was produced.</summary>
    public int MemoryKiB { get; init; } = Argon2idHasher.MemoryKiB;

    /// <summary>Number of passes used when the hash was produced.</summary>
    public int Iterations { get; init; } = Argon2idHasher.Iterations;

    /// <summary>Degree of parallelism used when the hash was produced.</summary>
    public int Parallelism { get; init; } = Argon2idHasher.Parallelism;

    /// <summary>Hash length in bytes.</summary>
    public int OutputBytes { get; init; } = Argon2idHasher.OutputBytes;

    /// <summary>Creation time of the key.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>Outcome of a server key bootstrap attempt.</summary>
/// <param name="Created">Whether a new key was generated and persisted.</param>
/// <param name="PlaintextKey">The new key, only present when <paramref name="Created"/> is true.</param>
public sealed record ServerKeyInitialization(bool Created, string? PlaintextKey);
