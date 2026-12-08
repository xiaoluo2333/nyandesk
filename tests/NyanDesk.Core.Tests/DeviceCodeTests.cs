using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NyanDesk.Core.Devices;

namespace NyanDesk.Core.Tests;

public sealed class DeviceCodeTests
{
    private static byte[] TestPublicKey(byte firstByte = 0)
    {
        byte[] key = new byte[DeviceIdentity.PublicKeySize];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(i + firstByte);
        }

        return key;
    }

    private static uint ReferenceDerivation(byte[] publicKey, uint collisionCounter)
    {
        byte[] domain = Encoding.UTF8.GetBytes("NyanDesk/device-code/v1");
        const ulong modulus = 1_000_000_000UL;
        ulong limit = ulong.MaxValue - (ulong.MaxValue % modulus);
        for (int attempt = 0; attempt < 256; attempt++)
        {
            byte[] buffer = new byte[domain.Length + 1 + 32 + 4 + 1];
            domain.CopyTo(buffer, 0);
            buffer[domain.Length] = 0;
            publicKey.CopyTo(buffer, domain.Length + 1);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(domain.Length + 1 + 32, 4), collisionCounter);
            buffer[^1] = (byte)attempt;
            byte[] digest = SHA256.HashData(buffer);
            ulong value = BinaryPrimitives.ReadUInt64BigEndian(digest.AsSpan(0, 8));
            if (value < limit)
            {
                return (uint)(value % modulus);
            }
        }

        throw new InvalidOperationException("Reference derivation failed.");
    }

    [Fact]
    public void Derive_MatchesDocumentedFormula()
    {
        byte[] publicKey = TestPublicKey();
        DeviceCode code = DeviceCode.Derive(publicKey, collisionCounter: 0);
        Assert.Equal(ReferenceDerivation(publicKey, 0), code.Value);
    }

    [Fact]
    public void Derive_IsDeterministic()
    {
        byte[] publicKey = TestPublicKey();
        Assert.Equal(DeviceCode.Derive(publicKey), DeviceCode.Derive(publicKey));
    }

    [Fact]
    public void Derive_ChangesWithCollisionCounter()
    {
        byte[] publicKey = TestPublicKey();
        DeviceCode first = DeviceCode.Derive(publicKey, 0);
        DeviceCode second = DeviceCode.Derive(publicKey, 1);
        Assert.NotEqual(first, second);
        Assert.Equal(ReferenceDerivation(publicKey, 1), second.Value);
    }

    [Fact]
    public void Derive_RejectsWrongKeyLength()
    {
        Assert.Throws<ArgumentException>(() => DeviceCode.Derive(new byte[31]));
        Assert.Throws<ArgumentException>(() => DeviceCode.Derive(new byte[33]));
    }

    [Fact]
    public void FromValue_RejectsOutOfRange()
    {
        Assert.Equal(0u, DeviceCode.FromValue(0).Value);
        Assert.Equal(999_999_999u, DeviceCode.FromValue(999_999_999).Value);
        Assert.Throws<ArgumentOutOfRangeException>(() => DeviceCode.FromValue(1_000_000_000));
    }

    [Fact]
    public void ToDisplayString_FormatsThreeByThree()
    {
        Assert.Equal("123-456-789", DeviceCode.FromValue(123_456_789).ToDisplayString());
        Assert.Equal("000-000-000", DeviceCode.FromValue(0).ToDisplayString());
        Assert.Equal("000-000-042", DeviceCode.FromValue(42).ToDisplayString());
    }

    [Fact]
    public void ToDisplayString_HandlesLeadingZerosFromDerivation()
    {
        // Find a key whose derived code is below 100000000 so the 9-digit form has a leading zero.
        byte[] publicKey = new byte[DeviceIdentity.PublicKeySize];
        DeviceCode code = default;
        for (int i = 0; i < 4096; i++)
        {
            publicKey[0] = (byte)(i % 256);
            publicKey[1] = (byte)(i / 256);
            code = DeviceCode.Derive(publicKey);
            if (code.Value < 100_000_000)
            {
                break;
            }
        }

        Assert.True(code.Value < 100_000_000, "Expected to find a leading-zero code in the search space.");
        string compact = code.ToCompactString();
        string display = code.ToDisplayString();
        Assert.Equal(9, compact.Length);
        Assert.Equal('0', compact[0]);
        Assert.Equal(11, display.Length);
        Assert.Equal('-', display[3]);
        Assert.Equal('-', display[7]);
        Assert.Equal(compact, display.Replace("-", string.Empty, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("123456789")]
    [InlineData("123-456-789")]
    [InlineData(" 123-456-789 ")]
    [InlineData("000000000")]
    [InlineData("000-000-000")]
    public void TryParse_AcceptsSupportedForms(string input)
    {
        Assert.True(DeviceCode.TryParse(input, out DeviceCode code));
        Assert.Equal(input.Replace("-", string.Empty, StringComparison.Ordinal).Trim(), code.ToCompactString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345678")]
    [InlineData("1234567890")]
    [InlineData("123-456789")]
    [InlineData("123456-789")]
    [InlineData("123-456-78")]
    [InlineData("123_456_789")]
    [InlineData("abcdefghi")]
    [InlineData("123-456-78a")]
    [InlineData("-12345678")]
    [InlineData("+12345678")]
    public void TryParse_RejectsInvalidInput(string? input)
    {
        Assert.False(DeviceCode.TryParse(input, out _));
    }

    [Fact]
    public void Parse_ThrowsForInvalidInput()
    {
        Assert.Throws<FormatException>(() => DeviceCode.Parse("nope"));
    }

    [Fact]
    public void Equality_ComparesValue()
    {
        Assert.True(DeviceCode.FromValue(42) == DeviceCode.FromValue(42));
        Assert.True(DeviceCode.FromValue(42) != DeviceCode.FromValue(43));
        Assert.Equal(42, DeviceCode.FromValue(42).GetHashCode());
        Assert.Equal(
            42.ToString("D9", CultureInfo.InvariantCulture),
            DeviceCode.FromValue(42).ToString());
    }
}
