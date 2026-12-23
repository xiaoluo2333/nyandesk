using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace NyanDesk.Server.Web;

/// <summary>An absolute-expiry browser console session; never persisted or logged.</summary>
/// <param name="Token">Opaque cookie value.</param>
/// <param name="DeviceName">Device name the session was opened with.</param>
/// <param name="CreatedAtUtc">Creation time.</param>
/// <param name="ExpiresAtUtc">Absolute expiry; never extended by activity.</param>
public sealed record WebSession(
    string Token,
    string DeviceName,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// In-memory web console session table. Cookie values are 32 CSPRNG bytes encoded
/// as base64url and expire after <see cref="ServerOptions.WebSessionTtl"/> without
/// sliding renewal.
/// </summary>
public sealed class WebSessionStore
{
    private readonly ConcurrentDictionary<string, WebSession> _sessions = new(StringComparer.Ordinal);
    private readonly TimeSpan _ttl;

    /// <summary>Creates a store using <see cref="ServerOptions.WebSessionTtl"/>.</summary>
    public WebSessionStore(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ttl = options.WebSessionTtl;
    }

    /// <summary>Issues a new absolute-expiry session.</summary>
    public WebSession Issue(string deviceName, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceName);
        Prune(now);

        var session = new WebSession(
            Base64Url.Encode(RandomNumberGenerator.GetBytes(32)),
            deviceName,
            now,
            now + _ttl);

        _sessions[session.Token] = session;
        return session;
    }

    /// <summary>Resolves a cookie value, rejecting unknown or expired sessions.</summary>
    public bool TryResolve(string? token, DateTimeOffset now, [NotNullWhen(true)] out WebSession? session)
    {
        session = null;
        if (string.IsNullOrEmpty(token) || !_sessions.TryGetValue(token, out WebSession? found))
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

    /// <summary>Revokes a single session, if present.</summary>
    public void Revoke(string? token)
    {
        if (!string.IsNullOrEmpty(token))
        {
            _sessions.TryRemove(token, out _);
        }
    }

    /// <summary>Revokes every web console session (used after server-key rotation).</summary>
    public void RevokeAll()
    {
        _sessions.Clear();
    }

    /// <summary>Removes expired sessions.</summary>
    public void Prune(DateTimeOffset now)
    {
        foreach (KeyValuePair<string, WebSession> pair in _sessions)
        {
            if (pair.Value.ExpiresAtUtc <= now)
            {
                _sessions.TryRemove(pair.Key, out _);
            }
        }
    }
}
