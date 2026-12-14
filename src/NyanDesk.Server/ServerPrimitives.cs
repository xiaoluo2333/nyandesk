namespace NyanDesk.Server;

/// <summary>Unpadded base64url helpers used for keys, tokens and frame session ids.</summary>
internal static class Base64Url
{
    /// <summary>Encodes bytes as unpadded base64url.</summary>
    internal static string Encode(ReadOnlySpan<byte> data)
    {
        string base64 = Convert.ToBase64String(data);
        return base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Decodes unpadded base64url text.</summary>
    internal static bool TryDecode(string? text, out byte[] data)
    {
        data = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            string padded = text.Replace('-', '+').Replace('_', '/');
            padded += new string('=', (4 - (padded.Length % 4)) % 4);
            data = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>
/// Server clock truncated to whole seconds so wire timestamps match the
/// documented <c>yyyy-MM-ddTHH:mm:ssZ</c> shape.
/// </summary>
internal static class ServerTime
{
    /// <summary>Current UTC time truncated to seconds.</summary>
    internal static DateTimeOffset UtcNow => DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
}
