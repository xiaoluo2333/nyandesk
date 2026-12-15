using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace NyanDesk.Server.Sessions;

/// <summary>Role of a holder of a session token.</summary>
public enum SessionRole
{
    /// <summary>Controller (initiator).</summary>
    Controller = 0,

    /// <summary>Host (target).</summary>
    Host = 1,
}

/// <summary>Opaque session token bound to a session, role and device.</summary>
public sealed record SessionToken(string Value, string SessionId, SessionRole Role, string DeviceCode,
    DateTimeOffset ExpiresAtUtc);

/// <summary>In-memory session token store; tokens are never logged or persisted.</summary>
public sealed class SessionTokenStore
{
    private readonly ConcurrentDictionary<string, SessionToken> _tokens = new(StringComparer.Ordinal);

    /// <summary>Issues a token for one side of a session.</summary>
    public SessionToken Issue(string sessionId, SessionRole role, string deviceCode, DateTimeOffset expiresAtUtc)
    {
        var token = new SessionToken(
            Base64Url.Encode(RandomNumberGenerator.GetBytes(32)),
            sessionId,
            role,
            deviceCode,
            expiresAtUtc);

        _tokens[token.Value] = token;
        return token;
    }

    /// <summary>Resolves a token presented as <c>Authorization: Bearer</c>.</summary>
    public bool TryResolve(string? value, DateTimeOffset now, [NotNullWhen(true)] out SessionToken? token)
    {
        token = null;
        if (string.IsNullOrEmpty(value) || !_tokens.TryGetValue(value, out SessionToken? found))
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

    /// <summary>Revokes every token of a session.</summary>
    public void RevokeSession(string sessionId)
    {
        foreach (KeyValuePair<string, SessionToken> pair in _tokens)
        {
            if (string.Equals(pair.Value.SessionId, sessionId, StringComparison.Ordinal))
            {
                _tokens.TryRemove(pair.Key, out _);
            }
        }
    }

    /// <summary>Removes expired tokens.</summary>
    public void Prune(DateTimeOffset now)
    {
        foreach (KeyValuePair<string, SessionToken> pair in _tokens)
        {
            if (pair.Value.ExpiresAtUtc <= now)
            {
                _tokens.TryRemove(pair.Key, out _);
            }
        }
    }
}

/// <summary>Short-lived relay token bound to a session and device (Spec §12.6).</summary>
public sealed record RelayAccessToken(string Value, string SessionId, string DeviceCode, SessionRole Role,
    DateTimeOffset ExpiresAtUtc);

/// <summary>Issues relay tokens; the relay accepts only tokens minted here.</summary>
public sealed class RelayTokenStore
{
    private readonly ConcurrentDictionary<string, RelayAccessToken> _tokens = new(StringComparer.Ordinal);
    private readonly TimeSpan _ttl;

    /// <summary>Creates the store using <see cref="ServerOptions.RelayTokenTtl"/>.</summary>
    public RelayTokenStore(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ttl = options.RelayTokenTtl;
    }

    /// <summary>Mints a relay token for one side of a session.</summary>
    public RelayAccessToken Issue(string sessionId, string deviceCode, SessionRole role, DateTimeOffset now)
    {
        var token = new RelayAccessToken(
            Base64Url.Encode(RandomNumberGenerator.GetBytes(32)),
            sessionId,
            deviceCode,
            role,
            now + _ttl);

        _tokens[token.Value] = token;
        return token;
    }

    /// <summary>Validates a relay token.</summary>
    public bool TryResolve(string? value, DateTimeOffset now, [NotNullWhen(true)] out RelayAccessToken? token)
    {
        token = null;
        if (string.IsNullOrEmpty(value) || !_tokens.TryGetValue(value, out RelayAccessToken? found) ||
            found.ExpiresAtUtc <= now)
        {
            if (value is not null)
            {
                _tokens.TryRemove(value, out _);
            }

            return false;
        }

        token = found;
        return true;
    }
}
