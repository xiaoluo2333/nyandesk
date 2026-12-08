using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NyanDesk.Core.Devices;

/// <summary>
/// Plaintext identity payload used only inside the DPAPI blob.
/// Layout: magic "NDID" | version 1 | collisionCounter (u32 BE) | seed (32) | publicKey (32).
/// </summary>
public static class DeviceIdentitySerializer
{
    private const int MagicSize = 4;
    private const byte CurrentVersion = 1;
    private const int PayloadSize = MagicSize + 1 + 4 + DeviceIdentity.SeedSize + DeviceIdentity.PublicKeySize;

    private static ReadOnlySpan<byte> Magic => "NDID"u8;

    /// <summary>Serializes an identity to the fixed 73-byte plaintext payload.</summary>
    public static byte[] Serialize(DeviceIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        byte[] payload = new byte[PayloadSize];
        Magic.CopyTo(payload);
        payload[MagicSize] = CurrentVersion;
        BinaryPrimitives.WriteUInt32BigEndian(
            payload.AsSpan(MagicSize + 1, 4),
            identity.CollisionCounter);
        identity.Seed.CopyTo(payload.AsSpan(MagicSize + 5, DeviceIdentity.SeedSize));
        identity.PublicKey.CopyTo(payload.AsSpan(MagicSize + 5 + DeviceIdentity.SeedSize, DeviceIdentity.PublicKeySize));
        return payload;
    }

    /// <summary>
    /// Deserializes and validates the payload. Rejects bad magic, version, length
    /// and a public key that does not match the seed.
    /// </summary>
    public static DeviceIdentity Deserialize(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != PayloadSize)
        {
            throw new InvalidDataException($"Identity payload must be exactly {PayloadSize} bytes.");
        }

        if (!payload[..MagicSize].SequenceEqual(Magic))
        {
            throw new InvalidDataException("Identity payload magic is invalid.");
        }

        if (payload[MagicSize] != CurrentVersion)
        {
            throw new InvalidDataException("Identity payload version is not supported.");
        }

        uint collisionCounter = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(MagicSize + 1, 4));
        ReadOnlySpan<byte> seed = payload.Slice(MagicSize + 5, DeviceIdentity.SeedSize);
        ReadOnlySpan<byte> expectedPublicKey = payload.Slice(
            MagicSize + 5 + DeviceIdentity.SeedSize,
            DeviceIdentity.PublicKeySize);

        DeviceIdentity identity = DeviceIdentity.FromSeed(seed, collisionCounter);
        if (!CryptographicOperations.FixedTimeEquals(identity.PublicKey, expectedPublicKey))
        {
            throw new InvalidDataException("Identity payload public key does not match the seed.");
        }

        return identity;
    }
}
