using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Generators;

namespace NyanDesk.Server.Crypto;

/// <summary>
/// Binary format and authenticated encryption for <c>.xlkey</c>.
/// <para>
/// The file is XChaCha20-Poly1305 over the UTF-8 server key. The file key is an
/// Argon2id derivation of the master material and a random 16-byte salt, and the
/// complete 132-byte header (magic, version, KDF parameters, nonce, plaintext
/// fingerprint and machine-binding hash) is authenticated as associated data.
/// Any modification of header or ciphertext therefore fails before the key is used.
/// </para>
/// </summary>
public static class XlKeyFile
{
    /// <summary>Eight-byte magic identifying the container.</summary>
    public static ReadOnlySpan<byte> Magic => "NDXLKEY1"u8;

    /// <summary>Current container version.</summary>
    public const byte Version = 1;

    /// <summary>Argon2id KDF identifier.</summary>
    public const byte KdfArgon2id = 1;

    /// <summary>Salt length in bytes.</summary>
    public const int SaltBytes = 16;

    /// <summary>XChaCha20 nonce length in bytes.</summary>
    public const int NonceBytes = 24;

    /// <summary>SHA-256 fingerprint length in bytes.</summary>
    public const int FingerprintBytes = 32;

    /// <summary>Poly1305 tag length in bytes.</summary>
    public const int TagBytes = 16;

    /// <summary>KDF memory cost in KiB (32 MiB).</summary>
    public const int MemoryKiB = 32768;

    /// <summary>KDF passes.</summary>
    public const int Iterations = 3;

    /// <summary>KDF parallelism.</summary>
    public const int Parallelism = 1;

    /// <summary>Largest accepted server key length.</summary>
    public const int MaxPlaintextBytes = 4096;

    /// <summary>Total header size.</summary>
    public const int HeaderBytes = 132;

    private const int FooterBytes = 4;

    /// <summary>Writes <paramref name="serverKey"/> to <paramref name="path"/> atomically with mode 0600.</summary>
    public static async Task<byte[]> WriteAsync(
        string path,
        string serverKey,
        byte[] masterMaterial,
        byte[] machineHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrEmpty(serverKey);
        ArgumentNullException.ThrowIfNull(masterMaterial);
        if (machineHash.Length != FingerprintBytes)
        {
            throw new ArgumentException("The machine hash must be 32 bytes.", nameof(machineHash));
        }

        byte[] plaintext = Encoding.UTF8.GetBytes(serverKey);
        if (plaintext.Length > MaxPlaintextBytes)
        {
            throw new ArgumentException("The server key is too long.", nameof(serverKey));
        }

        byte[] salt = Argon2idHasher.GenerateSalt();
        byte[] fingerprint = SHA256.HashData(plaintext);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        uint ciphertextLength = (uint)(plaintext.Length + TagBytes);

        byte[] container = new byte[HeaderBytes + ciphertextLength];
        Span<byte> header = container.AsSpan(0, HeaderBytes);

        Magic.CopyTo(header);
        header[8] = Version;
        header[9] = KdfArgon2id;
        header[10] = 0;
        header[11] = 1;
        salt.CopyTo(header[12..28]);
        BinaryPrimitives.WriteUInt32BigEndian(header[28..32], MemoryKiB);
        BinaryPrimitives.WriteUInt32BigEndian(header[32..36], Iterations);
        BinaryPrimitives.WriteUInt32BigEndian(header[36..40], Parallelism);
        nonce.CopyTo(header[40..64]);
        fingerprint.CopyTo(header[64..96]);
        machineHash.CopyTo(header[96..128]);
        BinaryPrimitives.WriteUInt32BigEndian(header[128..132], ciphertextLength);

        byte[] fileKey = DeriveKey(masterMaterial, salt, MemoryKiB, Iterations, Parallelism);
        IAeadCipher cipher = new XChaCha20Poly1305();
        cipher.Init(
            forEncryption: true,
            new AeadParameters(new KeyParameter(fileKey), TagBytes * 8, nonce, header.ToArray()));

        int written = cipher.ProcessBytes(plaintext, 0, plaintext.Length, container, HeaderBytes);
        written += cipher.DoFinal(container, HeaderBytes + written);
        CryptographicOperations.ZeroMemory(fileKey);

        if (written != ciphertextLength)
        {
            throw new XlKeyException(XlKeyFailure.InvalidFormat, "The encrypted container length is inconsistent.");
        }

        await ServerDataLayout.WriteFileAtomicAsync(path, container, cancellationToken).ConfigureAwait(false);
        return fingerprint;
    }

    /// <summary>Reads and authenticates <paramref name="path"/>, returning the server key.</summary>
    public static async Task<(string ServerKey, byte[] Fingerprint)> ReadAsync(
        string path,
        byte[] masterMaterial,
        byte[] machineHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(masterMaterial);

        if (!File.Exists(path))
        {
            throw new XlKeyException(XlKeyFailure.Missing, "The .xlkey file does not exist.");
        }

        byte[] container = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        if (container.Length < HeaderBytes + TagBytes)
        {
            throw new XlKeyException(XlKeyFailure.InvalidFormat, "The .xlkey file is truncated.");
        }

        ReadOnlySpan<byte> header = container.AsSpan(0, HeaderBytes);
        if (!header[..Magic.Length].SequenceEqual(Magic))
        {
            throw new XlKeyException(XlKeyFailure.InvalidFormat, "The .xlkey magic is not recognised.");
        }

        if (header[8] != Version)
        {
            throw new XlKeyException(
                XlKeyFailure.UnsupportedVersion,
                $"The .xlkey version {header[8]} is not supported.");
        }

        if (header[9] != KdfArgon2id || header[10] != 0)
        {
            throw new XlKeyException(XlKeyFailure.InvalidFormat, "The .xlkey KDF is not recognised.");
        }

        int memoryKiB = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header[28..32]));
        int iterations = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header[32..36]));
        int parallelism = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header[36..40]));
        uint ciphertextLength = BinaryPrimitives.ReadUInt32BigEndian(header[128..132]);

        if (memoryKiB is < 8192 or > 1_048_576 ||
            iterations is < 1 or > 16 ||
            parallelism is < 1 or > 16)
        {
            throw new XlKeyException(XlKeyFailure.InvalidFormat, "The .xlkey KDF parameters are out of range.");
        }

        if (ciphertextLength < TagBytes || ciphertextLength > MaxPlaintextBytes + TagBytes ||
            container.Length != HeaderBytes + ciphertextLength)
        {
            throw new XlKeyException(XlKeyFailure.InvalidFormat, "The .xlkey ciphertext length is inconsistent.");
        }

        byte[] salt = header[12..28].ToArray();
        byte[] nonce = header[40..64].ToArray();
        byte[] fingerprint = header[64..96].ToArray();
        byte[] storedMachine = header[96..128].ToArray();

        if (!storedMachine.AsSpan().SequenceEqual(machineHash))
        {
            throw new XlKeyException(
                XlKeyFailure.MachineMismatch,
                "The .xlkey file was created on a different machine.");
        }

        byte[] plaintext;
        try
        {
            byte[] fileKey = DeriveKey(masterMaterial, salt, memoryKiB, iterations, parallelism);
            IAeadCipher cipher = new XChaCha20Poly1305();
            cipher.Init(
                forEncryption: false,
                new AeadParameters(new KeyParameter(fileKey), TagBytes * 8, nonce, header.ToArray()));

            byte[] ciphertext = container.AsSpan(HeaderBytes).ToArray();
            plaintext = new byte[cipher.GetOutputSize(ciphertext.Length)];
            int written = cipher.ProcessBytes(ciphertext, 0, ciphertext.Length, plaintext, 0);
            written += cipher.DoFinal(plaintext, written);
            CryptographicOperations.ZeroMemory(fileKey);

            if (written != ciphertextLength - TagBytes)
            {
                throw new XlKeyException(
                    XlKeyFailure.InvalidFormat,
                    "The decrypted server key length is inconsistent.");
            }

            plaintext = plaintext[..written];
        }
        catch (InvalidCipherTextException ex)
        {
            throw new XlKeyException(
                XlKeyFailure.AuthenticationFailed,
                "The .xlkey file could not be authenticated; the master key is wrong or the file was modified.",
                ex);
        }

        byte[] actualFingerprint = SHA256.HashData(plaintext);
        if (!CryptographicOperations.FixedTimeEquals(actualFingerprint, fingerprint))
        {
            throw new XlKeyException(
                XlKeyFailure.AuthenticationFailed,
                "The .xlkey fingerprint does not match its contents.");
        }

        return (Encoding.UTF8.GetString(plaintext), fingerprint);
    }

    /// <summary>Computes the lowercase hex fingerprint of a server key.</summary>
    public static string ComputeFingerprint(string serverKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(serverKey);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(serverKey)));
    }

    private static byte[] DeriveKey(
        byte[] masterMaterial,
        byte[] salt,
        int memoryKiB,
        int iterations,
        int parallelism)
    {
        byte[] secret = Encoding.ASCII.GetBytes(Convert.ToBase64String(masterMaterial));
        var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithVersion(Argon2Parameters.Version13)
            .WithSalt(salt)
            .WithMemoryAsKB(memoryKiB)
            .WithIterations(iterations)
            .WithParallelism(parallelism)
            .Build();

        var generator = new Argon2BytesGenerator();
        generator.Init(parameters);
        byte[] output = new byte[32];
        generator.GenerateBytes(secret, output);
        CryptographicOperations.ZeroMemory(secret);
        return output;
    }
}
