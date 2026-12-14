using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NyanDesk.Core.Devices;

namespace NyanDesk.Protocol;

/// <summary>
/// Ed25519 signature over an HTTP control request. The canonical string binds the
/// method, path, timestamp and body hash so a captured signature cannot be reused
/// for a different call. Servers reject signatures older than
/// <see cref="DefaultClockSkew"/> to bound replay.
/// </summary>
public static class DeviceRequestSignature
{
    /// <summary>Header carrying the unpadded base64url device public key.</summary>
    public const string DeviceHeader = "X-NyanDesk-Device";

    /// <summary>Header carrying the Unix timestamp in seconds.</summary>
    public const string TimestampHeader = "X-NyanDesk-Timestamp";

    /// <summary>Header carrying the base64 Ed25519 signature.</summary>
    public const string SignatureHeader = "X-NyanDesk-Signature";

    /// <summary>Accepted clock skew for request timestamps.</summary>
    public static TimeSpan DefaultClockSkew => TimeSpan.FromMinutes(2);

    private static ReadOnlySpan<byte> Domain => "ND-SIG/1"u8;

    /// <summary>Builds the canonical string that is signed.</summary>
    public static string BuildCanonical(
        string method,
        string path,
        long unixTimestampSeconds,
        ReadOnlySpan<byte> body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(body, hash);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Encoding.UTF8.GetString(Domain)}\n{method.ToUpperInvariant()}\n{path}\n{unixTimestampSeconds}\n{Convert.ToHexStringLower(hash)}");
    }

    /// <summary>Signs a request body with the device identity.</summary>
    public static byte[] Sign(
        DeviceIdentity identity,
        string method,
        string path,
        long unixTimestampSeconds,
        ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(identity);
        string canonical = BuildCanonical(method, path, unixTimestampSeconds, body);
        return identity.Sign(Encoding.UTF8.GetBytes(canonical));
    }

    /// <summary>Verifies a request signature against the device public key.</summary>
    public static bool Verify(
        ReadOnlySpan<byte> publicKey,
        string method,
        string path,
        long unixTimestampSeconds,
        ReadOnlySpan<byte> body,
        ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != DeviceIdentity.PublicKeySize || signature.Length != DeviceIdentity.SignatureSize)
        {
            return false;
        }

        string canonical = BuildCanonical(method, path, unixTimestampSeconds, body);
        return DeviceIdentity.Verify(publicKey, Encoding.UTF8.GetBytes(canonical), signature);
    }

    /// <summary>Returns whether a request timestamp is inside the accepted window.</summary>
    public static bool IsTimestampFresh(long unixTimestampSeconds, DateTimeOffset now, TimeSpan? window = null)
    {
        TimeSpan skew = window ?? DefaultClockSkew;
        double age = now.ToUnixTimeSeconds() - unixTimestampSeconds;
        return Math.Abs(age) <= skew.TotalSeconds;
    }

    /// <summary>Encodes a signature for the wire.</summary>
    public static string EncodeSignature(ReadOnlySpan<byte> signature) => Convert.ToBase64String(signature);

    /// <summary>Decodes a signature taken from <see cref="SignatureHeader"/>.</summary>
    public static bool TryDecodeSignature(string? encoded, out byte[] signature)
    {
        signature = [];
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        try
        {
            byte[] decoded = Convert.FromBase64String(encoded);
            if (decoded.Length != DeviceIdentity.SignatureSize)
            {
                return false;
            }

            signature = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Encodes a public key as unpadded base64url for <see cref="DeviceHeader"/>.</summary>
    public static string EncodePublicKey(ReadOnlySpan<byte> publicKey) =>
        Convert.ToBase64String(publicKey).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Decodes a public key from <see cref="DeviceHeader"/>.</summary>
    public static bool TryDecodePublicKey(string? encoded, out byte[] publicKey)
    {
        publicKey = [];
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        try
        {
            string padded = encoded.Replace('-', '+').Replace('_', '/');
            padded += new string('=', (4 - (padded.Length % 4)) % 4);
            byte[] decoded = Convert.FromBase64String(padded);
            if (decoded.Length != DeviceIdentity.PublicKeySize)
            {
                return false;
            }

            publicKey = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
