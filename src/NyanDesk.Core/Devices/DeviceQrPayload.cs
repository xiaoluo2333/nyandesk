using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Core.Devices;

/// <summary>
/// QR payload for device pairing:
/// <c>nyandesk://device?v=1&amp;code=123456789&amp;fp=&lt;sha256 hex&gt;&amp;pk=&lt;base64url&gt;[&amp;srv=&lt;https url&gt;]</c>.
/// Contains only public material.
/// </summary>
public sealed class DeviceQrPayload
{
    public const string SchemeName = "nyandesk";
    public const string DeviceHost = "device";
    public const int CurrentVersion = 1;

    private DeviceQrPayload(
        DeviceCode code,
        string publicKeyBase64Url,
        string fingerprintHex,
        Uri? server)
    {
        Code = code;
        PublicKeyBase64Url = publicKeyBase64Url;
        FingerprintHex = fingerprintHex;
        Server = server;
    }

    /// <summary>Device code encoded in the payload.</summary>
    public DeviceCode Code { get; }

    /// <summary>Unpadded base64url Ed25519 public key.</summary>
    public string PublicKeyBase64Url { get; }

    /// <summary>Lowercase SHA-256 fingerprint of the public key.</summary>
    public string FingerprintHex { get; }

    /// <summary>Optional self-hosted server base URL. Must be HTTPS.</summary>
    public Uri? Server { get; }

    /// <summary>Builds a payload from a device identity.</summary>
    public static DeviceQrPayload Create(DeviceIdentity identity, Uri? server = null)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (server is not null)
        {
            ValidateServer(server);
        }

        return new DeviceQrPayload(
            identity.DeviceCode,
            identity.PublicKeyBase64Url,
            identity.FingerprintHex,
            server);
    }

    /// <summary>
    /// Builds a payload from the public fields obtained over IPC (no private key needed).
    /// The fingerprint is recomputed from the public key.
    /// </summary>
    public static DeviceQrPayload FromPublicIdentity(
        DeviceCode code,
        ReadOnlySpan<byte> publicKey,
        Uri? server = null)
    {
        if (publicKey.Length != DeviceIdentity.PublicKeySize)
        {
            throw new ArgumentException(
                $"Public key must be {DeviceIdentity.PublicKeySize} bytes.",
                nameof(publicKey));
        }

        if (server is not null)
        {
            ValidateServer(server);
        }

        byte[] key = publicKey.ToArray();
        return new DeviceQrPayload(
            code,
            DeviceCode.ToBase64Url(key),
            Convert.ToHexStringLower(SHA256.HashData(key)),
            server);
    }

    /// <summary>Renders the canonical URI string.</summary>
    public string ToUriString()
    {
        var builder = new StringBuilder("nyandesk://device?v=");
        builder.Append(CurrentVersion.ToString(CultureInfo.InvariantCulture));
        builder.Append("&code=").Append(Code.ToCompactString());
        builder.Append("&fp=").Append(FingerprintHex);
        builder.Append("&pk=").Append(PublicKeyBase64Url);
        if (Server is not null)
        {
            builder.Append("&srv=").Append(Uri.EscapeDataString(Server.AbsoluteUri));
        }

        return builder.ToString();
    }

    /// <summary>Parses and validates a payload URI.</summary>
    public static DeviceQrPayload Parse(string text)
    {
        if (!TryParse(text, out DeviceQrPayload? payload) || payload is null)
        {
            throw new FormatException("Invalid NyanDesk device QR payload.");
        }

        return payload;
    }

    /// <summary>Attempts to parse a payload URI; invalid or unsafe input returns <c>false</c>.</summary>
    public static bool TryParse(string? text, out DeviceQrPayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, SchemeName, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, DeviceHost, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        Dictionary<string, string> query = ParseQuery(uri.Query);
        if (!query.TryGetValue("v", out string? versionText) ||
            !string.Equals(versionText, CurrentVersion.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ||
            !query.TryGetValue("code", out string? codeText) ||
            !query.TryGetValue("fp", out string? fingerprint) ||
            !query.TryGetValue("pk", out string? publicKeyText))
        {
            return false;
        }

        if (!DeviceCode.TryParse(codeText, out DeviceCode code))
        {
            return false;
        }

        byte[] publicKey;
        try
        {
            publicKey = DeviceCode.FromBase64Url(publicKeyText);
        }
        catch (FormatException)
        {
            return false;
        }

        if (publicKey.Length != DeviceIdentity.PublicKeySize)
        {
            return false;
        }

        string normalizedFingerprint = fingerprint.Trim().ToLowerInvariant();
        if (normalizedFingerprint.Length != 64 || !IsHex(normalizedFingerprint))
        {
            return false;
        }

        string computedFingerprint = Convert.ToHexStringLower(SHA256.HashData(publicKey));
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(normalizedFingerprint),
                Encoding.ASCII.GetBytes(computedFingerprint)))
        {
            return false;
        }

        // The device code is a public label; the cryptographic binding is fingerprint + public key.
        // Collision counters are resolved by the service at registration time (M3).
        Uri? server = null;
        if (query.TryGetValue("srv", out string? serverText))
        {
            if (!Uri.TryCreate(serverText, UriKind.Absolute, out Uri? parsedServer) || !IsSafeHttps(parsedServer))
            {
                return false;
            }

            server = parsedServer;
        }

        payload = new DeviceQrPayload(code, DeviceCode.ToBase64Url(publicKey), normalizedFingerprint, server);
        return true;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(query) || query == "?")
        {
            return result;
        }

        ReadOnlySpan<char> span = query.AsSpan();
        if (span[0] == '?')
        {
            span = span[1..];
        }

        foreach (Range range in span.Split('&'))
        {
            ReadOnlySpan<char> pair = span[range];
            if (pair.IsEmpty)
            {
                continue;
            }

            int separator = pair.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            string key = Uri.UnescapeDataString(pair[..separator].ToString());
            string value = Uri.UnescapeDataString(pair[(separator + 1)..].ToString());
            if (key.Length == 0)
            {
                continue;
            }

            // Reject duplicate keys instead of silently picking one.
            if (!result.TryAdd(key, value))
            {
                result.Clear();
                return result;
            }
        }

        return result;
    }

    private static bool IsHex(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiHexDigitLower(c) && !char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSafeHttps(Uri uri) =>
        uri.IsAbsoluteUri &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrEmpty(uri.Host) &&
        string.IsNullOrEmpty(uri.UserInfo);

    private static void ValidateServer(Uri server)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!IsSafeHttps(server))
        {
            throw new ArgumentException("Server URL must be an absolute HTTPS URL without user info.", nameof(server));
        }
    }
}
