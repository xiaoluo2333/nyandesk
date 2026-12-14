using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace NyanDesk.Server.Crypto;

/// <summary>
/// Argon2id hashing for the server key. Parameters are fixed at m=64 MiB, t=3 and
/// p=1, which keeps a single verification well below the login rate-limit budget
/// while remaining expensive for offline guessing.
/// </summary>
public static class Argon2idHasher
{
    /// <summary>Memory cost in KiB (64 MiB).</summary>
    public const int MemoryKiB = 65536;

    /// <summary>Number of passes.</summary>
    public const int Iterations = 3;

    /// <summary>Degree of parallelism.</summary>
    public const int Parallelism = 1;

    /// <summary>Derived key length in bytes.</summary>
    public const int OutputBytes = 32;

    /// <summary>Salt length in bytes.</summary>
    public const int SaltBytes = 16;

    /// <summary>Generates a random salt.</summary>
    public static byte[] GenerateSalt() => RandomNumberGenerator.GetBytes(SaltBytes);

    /// <summary>Derives a 32-byte Argon2id hash using the default cost parameters.</summary>
    public static byte[] Hash(string secret, ReadOnlySpan<byte> salt) =>
        Hash(secret, salt, MemoryKiB, Iterations, Parallelism, OutputBytes);

    /// <summary>Derives an Argon2id hash with explicit cost parameters.</summary>
    public static byte[] Hash(
        string secret,
        ReadOnlySpan<byte> salt,
        int memoryKiB,
        int iterations,
        int parallelism,
        int outputBytes)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        if (salt.IsEmpty)
        {
            throw new ArgumentException("The salt must not be empty.", nameof(salt));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(outputBytes, 16);
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(parallelism, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryKiB, 8);

        var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithVersion(Argon2Parameters.Version13)
            .WithSalt(salt.ToArray())
            .WithMemoryAsKB(memoryKiB)
            .WithIterations(iterations)
            .WithParallelism(parallelism)
            .Build();

        byte[] password = Encoding.UTF8.GetBytes(secret);
        try
        {
            byte[] hash = new byte[outputBytes];
            var generator = new Argon2BytesGenerator();
            generator.Init(parameters);
            generator.GenerateBytes(password, hash);
            return hash;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
        }
    }
}
