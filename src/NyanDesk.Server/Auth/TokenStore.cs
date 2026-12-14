using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace NyanDesk.Server.Auth;

/// <summary>Opaque signaling token bound to a device code and public key.</summary>
/// <param name="Value">Base64url token value handed to the client.</param>
/// <param name="DeviceCode">Compact device code the token is bound to.</param>
/// <param name="PublicKey">Base64url public key the token is bound to.</param>
/// <param name="ExpiresAtUtc">Expiry time.</param>
public sealed record ServerToken(string Value, string DeviceCode, string PublicKey, DateTimeOffset ExpiresAtUtc);

/// <summary>
/// In-memory token store. Tokens are 32 CSPRNG bytes encoded as base64url, never
/// persisted and never logged.
/// </summary>
public sealed class TokenStore
{
    private readonly TimeSpan _ttl;
    private readonly ConcurrentDictionary<string, ServerToken> _tokens = new(StringComparer.Ordinal);

    /// <summary>Creates a store using <see cref="ServerOptions.TokenTtl"/>.</summary>
    public TokenStore(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ttl = options.TokenTtl;
    }

    /// <summary>Issues a new token bound to a device.</summary>
    public ServerToken Issue(string deviceCode, string publicKey, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKey);

        PruneExpired(now);

        var token = new ServerToken(
            Base64Url.Encode(RandomNumberGenerator.GetBytes(32)),
            deviceCode,
            publicKey,
            now + _ttl);

        _tokens[token.Value] = token;
        return token;
    }

    /// <summary>Resolves a token, rejecting unknown or expired values.</summary>
    public bool TryResolve(
        string? value,
        DateTimeOffset now,
        [NotNullWhen(true)] out ServerToken? token)
    {
        token = null;
        if (string.IsNullOrEmpty(value) || !_tokens.TryGetValue(value, out ServerToken? found))
        {
            return false;
        }

        if (found.ExpiresAtUtc <= now)
        {
            _tokens.TryRemove(value, out _);
            return false;
        }

        token = found;
        return true;
    }

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (KeyValuePair<string, ServerToken> pair in _tokens)
        {
            if (pair.Value.ExpiresAtUtc <= now)
            {
                _tokens.TryRemove(pair.Key, out _);
            }
        }
    }
}
