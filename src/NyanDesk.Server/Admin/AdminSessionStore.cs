using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace NyanDesk.Server.Admin;

/// <summary>An absolute-expiry hidden admin session.</summary>
public sealed record AdminSession(string Token, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc);

/// <summary>In-memory session table for the hidden admin console.</summary>
public sealed class AdminSessionStore
{
    private readonly ConcurrentDictionary<string, AdminSession> _sessions = new(StringComparer.Ordinal);
    private readonly TimeSpan _ttl;

    /// <summary>Creates the store using <see cref="ServerOptions.AdminSessionTtl"/>.</summary>
    public AdminSessionStore(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ttl = options.AdminSessionTtl;
    }

    /// <summary>Issues a new session.</summary>
    public AdminSession Issue(DateTimeOffset now)
    {
        Prune(now);
        var session = new AdminSession(
            Base64Url.Encode(RandomNumberGenerator.GetBytes(32)),
            now,
            now + _ttl);
        _sessions[session.Token] = session;
        return session;
    }

    /// <summary>Resolves a cookie token, rejecting unknown or expired sessions.</summary>
    public bool TryResolve(string? token, DateTimeOffset now, [NotNullWhen(true)] out AdminSession? session)
    {
        session = null;
        if (string.IsNullOrEmpty(token) || !_sessions.TryGetValue(token, out AdminSession? found))
        {
            return false;
        }

        if (found.ExpiresAtUtc <= now)
        {
            _sessions.TryRemove(token, out _);
            return false;
        }

        session = found;
        return true;
    }

    /// <summary>Revokes one session.</summary>
    public void Revoke(string? token)
    {
        if (!string.IsNullOrEmpty(token))
        {
            _sessions.TryRemove(token, out _);
        }
    }

    /// <summary>Revokes every admin session.</summary>
    public void RevokeAll()
    {
        _sessions.Clear();
    }

    /// <summary>Removes expired sessions.</summary>
    public void Prune(DateTimeOffset now)
    {
        foreach (KeyValuePair<string, AdminSession> pair in _sessions)
        {
            if (pair.Value.ExpiresAtUtc <= now)
            {
                _sessions.TryRemove(pair.Key, out _);
            }
        }
    }
}
