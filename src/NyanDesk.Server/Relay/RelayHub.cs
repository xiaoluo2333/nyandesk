using System.Collections.Concurrent;
using System.Net.WebSockets;
using NyanDesk.Server.Sessions;

namespace NyanDesk.Server.Relay;

/// <summary>Outcome of forwarding one relay datagram.</summary>
public enum RelayForwardResult
{
    /// <summary>Delivered to the peer.</summary>
    Delivered = 0,

    /// <summary>No peer is currently connected; the datagram was dropped.</summary>
    NoPeer = 1,

    /// <summary>The sender exceeded its bandwidth quota.</summary>
    QuotaExceeded = 2,

    /// <summary>The datagram exceeded the relay's maximum message size.</summary>
    TooLarge = 3,
}

/// <summary>
/// Zero-knowledge relay: pairs two authenticated peers of one session and copies
/// opaque binary payloads between them. The relay never parses, decrypts or stores
/// frame contents; it only counts bytes for quotas and audit metadata.
/// </summary>
public sealed class RelayHub
{
    /// <summary>Maximum accepted datagram size (matches the 1 MiB control limit).</summary>
    public const int MaxMessageBytes = 1024 * 1024;

    private readonly ConcurrentDictionary<string, RelayPair> _pairs = new(StringComparer.Ordinal);
    private readonly RelayQuotaOptions _quota;

    /// <summary>Creates the hub using relay quota settings.</summary>
    public RelayHub(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _quota = new RelayQuotaOptions(options.RelayPerSessionBytesPerSecond, options.RelayMaxSessionDuration);
    }

    /// <summary>Attaches a peer to a session; rejects a third connection.</summary>
    public RelayJoinResult Join(string sessionId, SessionRole role, WebSocket socket)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(socket);

        RelayPair pair = _pairs.GetOrAdd(sessionId, static id => new RelayPair(id, DateTimeOffset.UtcNow));
        RelayPeer peer = new(socket, role, new RelayMeter(_quota));
        lock (pair)
        {
            RelayPeer? existing = role == SessionRole.Controller ? pair.Controller : pair.Host;
            if (existing is not null && existing.Socket.State == WebSocketState.Open)
            {
                return RelayJoinResult.Rejected();
            }

            if (role == SessionRole.Controller)
            {
                pair.Controller = peer;
            }
            else
            {
                pair.Host = peer;
            }
        }

        return RelayJoinResult.Accepted(pair.SessionId);
    }

    /// <summary>Detaches a peer when its socket ends.</summary>
    public void Leave(string sessionId, SessionRole role)
    {
        if (!_pairs.TryGetValue(sessionId, out RelayPair? pair))
        {
            return;
        }

        lock (pair)
        {
            if (role == SessionRole.Controller)
            {
                pair.Controller = null;
            }
            else
            {
                pair.Host = null;
            }

            if (pair.Controller is null && pair.Host is null)
            {
                _pairs.TryRemove(sessionId, out _);
            }
        }
    }

    /// <summary>Forwards opaque bytes to the other side of the session.</summary>
    public async Task<RelayForwardResult> ForwardAsync(
        string sessionId,
        SessionRole fromRole,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        if (payload.Length > MaxMessageBytes)
        {
            return RelayForwardResult.TooLarge;
        }

        if (!_pairs.TryGetValue(sessionId, out RelayPair? pair))
        {
            return RelayForwardResult.NoPeer;
        }

        RelayPeer? sender;
        RelayPeer? receiver;
        lock (pair)
        {
            sender = fromRole == SessionRole.Controller ? pair.Controller : pair.Host;
            receiver = fromRole == SessionRole.Controller ? pair.Host : pair.Controller;
        }

        if (sender is null || !sender.Meter.TryConsume(payload.Length))
        {
            return RelayForwardResult.QuotaExceeded;
        }

        if (receiver is null || receiver.Socket.State != WebSocketState.Open)
        {
            return RelayForwardResult.NoPeer;
        }

        try
        {
            await receiver.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await receiver.Socket
                    .SendAsync(payload, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                receiver.Gate.Release();
            }

            receiver.Meter.RecordReceived(payload.Length);
            return RelayForwardResult.Delivered;
        }
        catch (WebSocketException)
        {
            return RelayForwardResult.NoPeer;
        }
    }

    /// <summary>Returns byte counters for diagnostics; never exposes frame contents.</summary>
    public RelaySessionStats? GetStats(string sessionId)
    {
        if (!_pairs.TryGetValue(sessionId, out RelayPair? pair))
        {
            return null;
        }

        lock (pair)
        {
            return new RelaySessionStats(
                pair.SessionId,
                pair.Controller?.Meter.BytesSent ?? 0,
                pair.Host?.Meter.BytesSent ?? 0,
                pair.Controller?.Meter.Expired(pair.CreatedAt) ?? true,
                pair.Host?.Meter.Expired(pair.CreatedAt) ?? true);
        }
    }

    private sealed class RelayPair
    {
        public RelayPair(string sessionId, DateTimeOffset createdAt)
        {
            SessionId = sessionId;
            CreatedAt = createdAt;
        }

        public string SessionId { get; }

        public DateTimeOffset CreatedAt { get; }

        public RelayPeer? Controller { get; set; }

        public RelayPeer? Host { get; set; }
    }

    private sealed record RelayPeer(WebSocket Socket, SessionRole Role, RelayMeter Meter)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }
}

/// <summary>Result of joining a relay session.</summary>
public sealed record RelayJoinResult(bool Joined, string SessionId)
{
    /// <summary>Creates a rejected result.</summary>
    public static RelayJoinResult Rejected() => new(false, string.Empty);

    /// <summary>Creates an accepted result.</summary>
    public static RelayJoinResult Accepted(string sessionId) => new(true, sessionId);
}

/// <summary>Byte counters for one relay session.</summary>
public sealed record RelaySessionStats(
    string SessionId,
    long ControllerBytesSent,
    long HostBytesSent,
    bool ControllerExpired,
    bool HostExpired);

/// <summary>Relay quota configuration.</summary>
internal sealed record RelayQuotaOptions(double BytesPerSecond, TimeSpan MaxSessionDuration);

/// <summary>Token bucket plus total-byte counter for one relay peer.</summary>
internal sealed class RelayMeter
{
    private readonly RelayQuotaOptions _options;
    private readonly long _startedAt = Environment.TickCount64;
    private double _tokens;
    private long _lastRefill = Environment.TickCount64;

    public RelayMeter(RelayQuotaOptions options)
    {
        _options = options;
        _tokens = options.BytesPerSecond;
    }

    public long BytesSent { get; private set; }

    public long BytesReceived { get; private set; }

    public bool TryConsume(int bytes)
    {
        long now = Environment.TickCount64;
        double elapsed = (now - _lastRefill) / 1000.0;
        _lastRefill = now;
        _tokens = Math.Min(_options.BytesPerSecond, _tokens + (elapsed * _options.BytesPerSecond));

        if (_tokens < bytes)
        {
            return false;
        }

        _tokens -= bytes;
        BytesSent += bytes;
        return true;
    }

    public void RecordReceived(int bytes) => BytesReceived += bytes;

    public bool Expired(DateTimeOffset sessionCreatedAt) =>
        DateTimeOffset.UtcNow - sessionCreatedAt > _options.MaxSessionDuration ||
        Environment.TickCount64 - _startedAt > _options.MaxSessionDuration.TotalMilliseconds;
}
