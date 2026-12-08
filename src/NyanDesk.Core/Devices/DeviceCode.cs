using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace NyanDesk.Core.Devices;

/// <summary>
/// Nine-digit public device identifier derived from an Ed25519 public key.
/// The value is a public label, never a secret or an authenticator.
/// </summary>
public readonly struct DeviceCode : IEquatable<DeviceCode>
{
    /// <summary>Number of decimal digits in a device code.</summary>
    public const int DigitCount = 9;

    /// <summary>Exclusive upper bound of a device code value.</summary>
    public const uint Modulus = 1_000_000_000;

    private const ulong RejectionLimit = ulong.MaxValue - (ulong.MaxValue % Modulus);

    private static ReadOnlySpan<byte> DerivationDomain => "NyanDesk/device-code/v1"u8;

    private DeviceCode(uint value) => Value = value;

    /// <summary>Raw numeric value in the range 0..999999999.</summary>
    public uint Value { get; }

    /// <summary>
    /// Derives a device code from a 32-byte Ed25519 public key and a collision counter.
    /// Deterministic for identical inputs.
    /// </summary>
    public static DeviceCode Derive(ReadOnlySpan<byte> publicKey, uint collisionCounter = 0)
    {
        if (publicKey.Length != DeviceIdentity.PublicKeySize)
        {
            throw new ArgumentException(
                $"Public key must be {DeviceIdentity.PublicKeySize} bytes.",
                nameof(publicKey));
        }

        ReadOnlySpan<byte> domain = DerivationDomain;
        Span<byte> input = stackalloc byte[domain.Length + 1 + DeviceIdentity.PublicKeySize + 4 + 1];
        domain.CopyTo(input);
        input[domain.Length] = 0;
        publicKey.CopyTo(input.Slice(domain.Length + 1, DeviceIdentity.PublicKeySize));
        BinaryPrimitives.WriteUInt32BigEndian(
            input.Slice(domain.Length + 1 + DeviceIdentity.PublicKeySize, 4),
            collisionCounter);

        ref byte attemptSlot = ref input[^1];
        Span<byte> digest = stackalloc byte[32];
        for (int attempt = 0; attempt < 256; attempt++)
        {
            attemptSlot = (byte)attempt;
            SHA256.HashData(input, digest);
            ulong candidate = BinaryPrimitives.ReadUInt64BigEndian(digest);
            if (candidate < RejectionLimit)
            {
                return new DeviceCode((uint)(candidate % Modulus));
            }
        }

        throw new CryptographicException("Device code derivation exhausted all rejection attempts.");
    }

    /// <summary>Creates a code from an already validated numeric value.</summary>
    public static DeviceCode FromValue(uint value)
    {
        if (value >= Modulus)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Device code must be below 1000000000.");
        }

        return new DeviceCode(value);
    }

    /// <summary>Parses either <c>123456789</c> or <c>123-456-789</c>.</summary>
    public static bool TryParse(string? text, out DeviceCode code)
    {
        code = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        string digits;
        if (trimmed.Length == 9)
        {
            digits = trimmed;
        }
        else if (trimmed.Length == 11 && trimmed[3] == '-' && trimmed[7] == '-')
        {
            digits = string.Concat(trimmed.AsSpan(0, 3), trimmed.AsSpan(4, 3), trimmed.AsSpan(8, 3));
        }
        else
        {
            return false;
        }

        foreach (char c in digits)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        code = new DeviceCode(uint.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture));
        return true;
    }

    /// <summary>Parses a device code or throws <see cref="FormatException"/>.</summary>
    public static DeviceCode Parse(string text) =>
        TryParse(text, out DeviceCode code)
            ? code
            : throw new FormatException("Device code must be 9 digits, optionally formatted as 3-3-3.");

    /// <summary>Returns the canonical 9-digit form without separators.</summary>
    public string ToCompactString() => Value.ToString("D9", CultureInfo.InvariantCulture);

    /// <summary>Returns the user-facing 3-3-3 form.</summary>
    public string ToDisplayString()
    {
        string digits = ToCompactString();
        return string.Create(
            digits.Length + 2,
            digits,
            static (span, source) =>
            {
                source.AsSpan(0, 3).CopyTo(span);
                span[3] = '-';
                source.AsSpan(3, 3).CopyTo(span[4..]);
                span[7] = '-';
                source.AsSpan(6, 3).CopyTo(span[8..]);
            });
    }

    public bool Equals(DeviceCode other) => Value == other.Value;

    public override bool Equals(object? obj) => obj is DeviceCode other && Equals(other);

    public override int GetHashCode() => (int)Value;

    public override string ToString() => ToCompactString();

    public static bool operator ==(DeviceCode left, DeviceCode right) => left.Equals(right);

    public static bool operator !=(DeviceCode left, DeviceCode right) => !left.Equals(right);

    /// <summary>Encodes a public key using unpadded base64url (43 characters for 32 bytes).</summary>
    internal static string ToBase64Url(ReadOnlySpan<byte> data)
    {
        string base64 = Convert.ToBase64String(data);
        return base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Decodes unpadded base64url text.</summary>
    internal static byte[] FromBase64Url(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string padded = text.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - (padded.Length % 4)) % 4);
        return Convert.FromBase64String(padded);
    }
}
