using System.Text;
using NyanDesk.Core.Devices;

namespace NyanDesk.Core.Tests;

public sealed class DeviceIdentityTests
{
    // RFC 8032 section 7.1, test vector 1.
    private const string Vector1Secret = "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60";
    private const string Vector1Public = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";
    private const string Vector1Signature =
        "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e06522490155" +
        "5fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b";

    // RFC 8032 section 7.1, test vector 2 (single byte 0x72).
    private const string Vector2Secret = "4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb";
    private const string Vector2Public = "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c";
    private const string Vector2Signature =
        "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da" +
        "085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00";

    private static byte[] Hex(string value) => Convert.FromHexString(value);

    [Fact]
    public void Rfc8032_Vector1_SignsAndVerifies()
    {
        DeviceIdentity identity = DeviceIdentity.FromSeed(Hex(Vector1Secret));
        Assert.Equal(Vector1Public, Convert.ToHexStringLower(identity.PublicKey));

        byte[] signature = identity.Sign(ReadOnlySpan<byte>.Empty);
        Assert.Equal(Vector1Signature, Convert.ToHexStringLower(signature));
        Assert.True(DeviceIdentity.Verify(identity.PublicKey, ReadOnlySpan<byte>.Empty, signature));
    }

    [Fact]
    public void Rfc8032_Vector2_SignsAndVerifies()
    {
        DeviceIdentity identity = DeviceIdentity.FromSeed(Hex(Vector2Secret));
        Assert.Equal(Vector2Public, Convert.ToHexStringLower(identity.PublicKey));

        byte[] message = [0x72];
        byte[] signature = identity.Sign(message);
        Assert.Equal(Vector2Signature, Convert.ToHexStringLower(signature));
        Assert.True(DeviceIdentity.Verify(identity.PublicKey, message, signature));
    }

    [Fact]
    public void Verify_RejectsTamperedSignature()
    {
        DeviceIdentity identity = DeviceIdentity.FromSeed(Hex(Vector1Secret));
        byte[] signature = identity.Sign(ReadOnlySpan<byte>.Empty);
        signature[0] ^= 0xFF;
        Assert.False(DeviceIdentity.Verify(identity.PublicKey, ReadOnlySpan<byte>.Empty, signature));
    }

    [Fact]
    public void Verify_RejectsTamperedMessage()
    {
        DeviceIdentity identity = DeviceIdentity.FromSeed(Hex(Vector2Secret));
        byte[] signature = identity.Sign([0x72]);
        Assert.False(DeviceIdentity.Verify(identity.PublicKey, [0x73], signature));
    }

    [Fact]
    public void Verify_RejectsWrongLengths()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        byte[] signature = identity.Sign([1, 2, 3]);
        Assert.False(DeviceIdentity.Verify(new byte[31], [1, 2, 3], signature));
        Assert.False(DeviceIdentity.Verify(identity.PublicKey, [1, 2, 3], new byte[63]));
    }

    [Fact]
    public void FromSeed_RejectsInvalidLength()
    {
        Assert.Throws<ArgumentException>(() => DeviceIdentity.FromSeed(new byte[31]));
        Assert.Throws<ArgumentException>(() => DeviceIdentity.FromSeed(new byte[33]));
    }

    [Fact]
    public void Create_ProducesUniqueIdentities()
    {
        DeviceIdentity first = DeviceIdentity.Create();
        DeviceIdentity second = DeviceIdentity.Create();
        Assert.NotEqual(Convert.ToHexString(first.PublicKey), Convert.ToHexString(second.PublicKey));
        Assert.Equal(32, first.Seed.Length);
        Assert.Equal(32, first.PublicKey.Length);
    }

    [Fact]
    public void Fingerprint_IsLowercaseSha256()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string fingerprint = identity.FingerprintHex;
        Assert.Equal(64, fingerprint.Length);
        Assert.Equal(fingerprint.ToLowerInvariant(), fingerprint);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(identity.PublicKey)), fingerprint);
    }

    [Fact]
    public void DeviceCode_UsesCollisionCounter()
    {
        DeviceIdentity identity = DeviceIdentity.Create(collisionCounter: 3);
        Assert.Equal(3u, identity.CollisionCounter);
        Assert.Equal(DeviceCode.Derive(identity.PublicKey, 3), identity.DeviceCode);
        Assert.NotEqual(DeviceCode.Derive(identity.PublicKey, 0), identity.DeviceCode);
    }

    [Fact]
    public void PublicKeyBase64Url_IsUnpadded()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string encoded = identity.PublicKeyBase64Url;
        Assert.Equal(43, encoded.Length);
        Assert.DoesNotContain('=', encoded);
        Assert.DoesNotContain('+', encoded);
        Assert.DoesNotContain('/', encoded);
        Assert.Equal(Convert.ToBase64String(identity.PublicKey).TrimEnd('=').Replace('+', '-').Replace('/', '_'), encoded);
    }

    [Fact]
    public void Info_ProjectsPublicFields()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        DeviceIdentityInfo info = DeviceIdentityInfo.From(identity);
        Assert.Equal(identity.DeviceCode.Value, info.DeviceCodeValue);
        Assert.Equal(identity.DeviceCode.ToDisplayString(), info.DeviceCodeDisplay);
        Assert.Equal(identity.DeviceCode.ToCompactString(), info.DeviceCodeCompact);
        Assert.Equal(Convert.ToBase64String(identity.PublicKey), info.PublicKeyBase64);
        Assert.Equal(identity.FingerprintHex, info.FingerprintHex);
    }

    [Fact]
    public void Serializer_RoundTrips()
    {
        DeviceIdentity identity = DeviceIdentity.Create(collisionCounter: 9);
        byte[] payload = DeviceIdentitySerializer.Serialize(identity);
        Assert.Equal(73, payload.Length);
        Assert.Equal("NDID", Encoding.ASCII.GetString(payload, 0, 4));

        DeviceIdentity restored = DeviceIdentitySerializer.Deserialize(payload);
        Assert.Equal(Convert.ToHexString(identity.Seed), Convert.ToHexString(restored.Seed));
        Assert.Equal(Convert.ToHexString(identity.PublicKey), Convert.ToHexString(restored.PublicKey));
        Assert.Equal(9u, restored.CollisionCounter);
        Assert.Equal(identity.DeviceCode, restored.DeviceCode);
    }

    [Fact]
    public void Serializer_RejectsBadMagic()
    {
        byte[] payload = DeviceIdentitySerializer.Serialize(DeviceIdentity.Create());
        payload[0] = (byte)'X';
        Assert.Throws<InvalidDataException>(() => DeviceIdentitySerializer.Deserialize(payload));
    }

    [Fact]
    public void Serializer_RejectsUnsupportedVersion()
    {
        byte[] payload = DeviceIdentitySerializer.Serialize(DeviceIdentity.Create());
        payload[4] = 2;
        Assert.Throws<InvalidDataException>(() => DeviceIdentitySerializer.Deserialize(payload));
    }

    [Fact]
    public void Serializer_RejectsTruncatedPayload()
    {
        byte[] payload = DeviceIdentitySerializer.Serialize(DeviceIdentity.Create());
        Assert.Throws<InvalidDataException>(() => DeviceIdentitySerializer.Deserialize(payload.AsSpan(0, payload.Length - 1)));
    }

    [Fact]
    public void Serializer_RejectsPublicKeyMismatch()
    {
        byte[] payload = DeviceIdentitySerializer.Serialize(DeviceIdentity.Create());
        payload[^1] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => DeviceIdentitySerializer.Deserialize(payload));
    }
}
