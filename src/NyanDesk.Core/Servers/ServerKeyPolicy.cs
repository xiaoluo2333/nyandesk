using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Core.Servers;

/// <summary>Validation result for a server key.</summary>
public enum ServerKeyValidationError
{
    None,
    Empty,
    TooShort,
    TooLong,
    InvalidCharacter,
}

/// <summary>
/// Server-key policy. Keys are printable ASCII secrets without whitespace; the
/// server generates 114-character keys by default, but any sufficiently long key
/// issued by a compatible server is accepted.
/// </summary>
public static class ServerKeyPolicy
{
    /// <summary>Minimum accepted key length.</summary>
    public const int MinimumLength = 32;

    /// <summary>Maximum accepted key length.</summary>
    public const int MaximumLength = 256;

    /// <summary>Validates a server key without storing or logging it.</summary>
    public static ServerKeyValidationError Validate(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return ServerKeyValidationError.Empty;
        }

        if (key.Length < MinimumLength)
        {
            return ServerKeyValidationError.TooShort;
        }

        if (key.Length > MaximumLength)
        {
            return ServerKeyValidationError.TooLong;
        }

        foreach (char c in key)
        {
            // Printable ASCII excluding space; keys are pasted, not typed with whitespace.
            if (c < 0x21 || c > 0x7E)
            {
                return ServerKeyValidationError.InvalidCharacter;
            }
        }

        return ServerKeyValidationError.None;
    }

    /// <summary>
    /// Returns a display hint that reveals only the first and last four characters.
    /// The full key is never returned by IPC or written to logs.
    /// </summary>
    public static string Mask(string key, string emptyValue = "—")
    {
        if (string.IsNullOrEmpty(key))
        {
            return emptyValue;
        }

        if (key.Length <= 8)
        {
            return new string('*', key.Length);
        }

        return string.Concat(key.AsSpan(0, 4), "****", key.AsSpan(key.Length - 4));
    }

    /// <summary>Lowercase SHA-256 fingerprint of the UTF-8 key, used for UI verification.</summary>
    public static string ComputeFingerprint(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }
}
