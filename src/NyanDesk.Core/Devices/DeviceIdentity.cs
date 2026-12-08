using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace NyanDesk.Core.Devices;

/// <summary>
/// Ed25519 device identity (RFC 8032). The private key is stored as a 32-byte seed.
/// Instances are immutable; the seed is never logged or serialized outside DPAPI.
/// </summary>
public sealed class DeviceIdentity
{
    /// <summary>Ed25519 seed and public key length in bytes.</summary>
    public const int SeedSize = 32;

    /// <summary>Ed25519 public key length in bytes.</summary>
    public const int PublicKeySize = 32;

    /// <summary>Ed25519 signature length in bytes.</summary>
    public const int SignatureSize = 64;

    private readonly byte[] _seed;
    private readonly byte[] _publicKey;

    private DeviceIdentity(byte[] seed, byte[] publicKey, uint collisionCounter)
    {
        _seed = seed;
        _publicKey = publicKey;
        CollisionCounter = collisionCounter;
    }

    /// <summary>Collision counter used when deriving the device code.</summary>
    public uint CollisionCounter { get; }

    /// <summary>Private seed. Never persist without DPAPI protection.</summary>
    public ReadOnlySpan<byte> Seed => _seed;

    /// <summary>Raw Ed25519 public key.</summary>
    public ReadOnlySpan<byte> PublicKey => _publicKey;

    /// <summary>Nine-digit public device code for the current collision counter.</summary>
    public DeviceCode DeviceCode => DeviceCode.Derive(_publicKey, CollisionCounter);

    /// <summary>Generates a new identity from a cryptographically random seed.</summary>
    public static DeviceIdentity Create(uint collisionCounter = 0) =>
        FromSeed(RandomNumberGenerator.GetBytes(SeedSize), collisionCounter);

    /// <summary>Recreates an identity from an existing seed and validates the derived public key.</summary>
    public static DeviceIdentity FromSeed(ReadOnlySpan<byte> seed, uint collisionCounter = 0)
    {
        if (seed.Length != SeedSize)
        {
            throw new ArgumentException($"Seed must be {SeedSize} bytes.", nameof(seed));
        }

        byte[] seedCopy = seed.ToArray();
        var privateKey = new Ed25519PrivateKeyParameters(seedCopy, 0);
        byte[] publicKey = privateKey.GeneratePublicKey().GetEncoded();
        return new DeviceIdentity(seedCopy, publicKey, collisionCounter);
    }

    /// <summary>Signs a message with the device private key.</summary>
    public byte[] Sign(ReadOnlySpan<byte> message)
    {
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, new Ed25519PrivateKeyParameters(_seed, 0));
        byte[] messageCopy = message.ToArray();
        signer.BlockUpdate(messageCopy, 0, messageCopy.Length);
        return signer.GenerateSignature();
    }

    /// <summary>Verifies an Ed25519 signature against a raw public key.</summary>
    public static bool Verify(
        ReadOnlySpan<byte> publicKey,
        ReadOnlySpan<byte> message,
        ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != PublicKeySize || signature.Length != SignatureSize)
        {
            return false;
        }

        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, new Ed25519PublicKeyParameters(publicKey.ToArray(), 0));
        byte[] messageCopy = message.ToArray();
        verifier.BlockUpdate(messageCopy, 0, messageCopy.Length);
        return verifier.VerifySignature(signature.ToArray());
    }

    /// <summary>SHA-256 fingerprint of the public key.</summary>
    public byte[] ComputeFingerprint() => SHA256.HashData(_publicKey);

    /// <summary>Lowercase hexadecimal SHA-256 fingerprint (64 characters).</summary>
    public string FingerprintHex => Convert.ToHexStringLower(ComputeFingerprint());

    /// <summary>Unpadded base64url encoding of the public key.</summary>
    public string PublicKeyBase64Url => DeviceCode.ToBase64Url(_publicKey);
}
