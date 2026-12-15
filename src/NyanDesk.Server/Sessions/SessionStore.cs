using System.Security.Cryptography;

namespace NyanDesk.Server.Sessions;

/// <summary>Lifecycle of a remote session (Spec §17.13).</summary>
public enum SessionState
{
    /// <summary>Controller requested a session; host has not answered.</summary>
    Pending = 0,

    /// <summary>Host approved; peers may connect.</summary>
    Approved = 1,

    /// <summary>Data channel established and E2EE completed.</summary>
    Active = 2,

    /// <summary>Host rejected the request.</summary>
    Rejected = 3,

    /// <summary>Session closed normally.</summary>
    Closed = 4,

    /// <summary>Session expired before approval or after the maximum lifetime.</summary>
    Expired = 5,
}

/// <summary>ICE-like connectivity candidate (Spec §12.5).</summary>
public sealed record SessionCandidate(string Type, string Address, int Port, uint Priority, string? Foundation)
{
    /// <summary>Candidate types accepted by the control plane.</summary>
    public static readonly string[] AllowedTypes = ["host", "srflx", "relay"];

    /// <summary>Validates address and port bounds.</summary>
    public bool IsValid() =>
        AllowedTypes.Contains(Type, StringComparer.Ordinal) &&
        !string.IsNullOrWhiteSpace(Address) &&
        Address.Length <= 64 &&
        Port is > 0 and <= 65535;
}

/// <summary>Server-side session record. Mutable lists are guarded by <see cref="SessionStore"/>.</summary>
public sealed class SessionRecord
{
    /// <summary>16-hex-character session identifier.</summary>
    public required string SessionId { get; init; }

    /// <summary>Controller (initiator) device code.</summary>
    public required string ControllerDeviceCode { get; init; }

    /// <summary>Host (target) device code.</summary>
    public required string HostDeviceCode { get; init; }

    /// <summary>Controller public key, base64url.</summary>
    public required string ControllerPublicKey { get; init; }

    /// <summary>Host public key, base64url.</summary>
    public required string HostPublicKey { get; init; }

    /// <summary>Requested permission template.</summary>
    public string Permission { get; init; } = "view";

    /// <summary>Current state.</summary>
    public SessionState State { get; set; } = SessionState.Pending;

    /// <summary>Creation time.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Approval or rejection time.</summary>
    public DateTimeOffset? DecidedAtUtc { get; set; }

    /// <summary>Hard expiry for pending and active sessions.</summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>Controller candidates.</summary>
    public List<SessionCandidate> ControllerCandidates { get; } = [];

    /// <summary>Host candidates.</summary>
    public List<SessionCandidate> HostCandidates { get; } = [];
}

/// <summary>Public projection of a session returned by HTTP endpoints.</summary>
public sealed record SessionView(
    string SessionId,
    string ControllerDeviceCode,
    string HostDeviceCode,
    string Permission,
    SessionState State,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    bool HostOnline,
    IReadOnlyList<SessionCandidate> ControllerCandidates,
    IReadOnlyList<SessionCandidate> HostCandidates);

/// <summary>In-memory session registry with lazy expiry.</summary>
public sealed class SessionStore
{
    /// <summary>Maximum candidates accepted per side.</summary>
    public const int MaxCandidatesPerSide = 32;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SessionRecord> _sessions =
        new(StringComparer.Ordinal);
    private readonly TimeSpan _pendingTtl;
    private readonly TimeSpan _activeTtl;

    /// <summary>Creates a store with the configured lifetimes.</summary>
    public SessionStore(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _pendingTtl = options.SessionPendingTtl;
        _activeTtl = options.SessionActiveTtl;
    }

    /// <summary>Creates a pending session from a controller to a registered host.</summary>
    public SessionRecord Create(
        string controllerDeviceCode,
        string controllerPublicKey,
        string hostDeviceCode,
        string hostPublicKey,
        string permission,
        DateTimeOffset now)
    {
        string sessionId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var record = new SessionRecord
        {
            SessionId = sessionId,
            ControllerDeviceCode = controllerDeviceCode,
            ControllerPublicKey = controllerPublicKey,
            HostDeviceCode = hostDeviceCode,
            HostPublicKey = hostPublicKey,
            Permission = permission,
            CreatedAtUtc = now,
            ExpiresAtUtc = now + _pendingTtl,
        };

        _sessions[sessionId] = record;
        return record;
    }

    /// <summary>Finds and lazily expires a session.</summary>
    public bool TryGet(string sessionId, DateTimeOffset now, out SessionRecord? record)
    {
        record = null;
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? found))
        {
            return false;
        }

        if (found.State is SessionState.Pending or SessionState.Approved or SessionState.Active &&
            found.ExpiresAtUtc <= now)
        {
            found.State = SessionState.Expired;
            _sessions.TryRemove(sessionId, out _);
            record = found;
            return true;
        }

        record = found;
        return true;
    }

    /// <summary>Marks a pending session approved or rejected.</summary>
    public bool Decide(string sessionId, string hostDeviceCode, bool approved, DateTimeOffset now)
    {
        if (!TryGet(sessionId, now, out SessionRecord? record) || record is null)
        {
            return false;
        }

        if (!string.Equals(record.HostDeviceCode, hostDeviceCode, StringComparison.Ordinal) ||
            record.State != SessionState.Pending)
        {
            return false;
        }

        record.State = approved ? SessionState.Approved : SessionState.Rejected;
        record.DecidedAtUtc = now;
        record.ExpiresAtUtc = approved ? now + _activeTtl : now;
        return true;
    }

    /// <summary>Adds candidates from one side, replacing the previous set.</summary>
    public bool AddCandidates(string sessionId, bool fromController, IReadOnlyList<SessionCandidate> candidates,
        DateTimeOffset now)
    {
        if (!TryGet(sessionId, now, out SessionRecord? record) || record is null ||
            record.State is SessionState.Rejected or SessionState.Closed or SessionState.Expired)
        {
            return false;
        }

        if (candidates.Count > MaxCandidatesPerSide || candidates.Any(static candidate => !candidate.IsValid()))
        {
            return false;
        }

        List<SessionCandidate> target = fromController ? record.ControllerCandidates : record.HostCandidates;
        lock (record)
        {
            target.Clear();
            target.AddRange(candidates);
        }

        return true;
    }

    /// <summary>Marks a session active after the data channel is established.</summary>
    public bool MarkActive(string sessionId, DateTimeOffset now)
    {
        if (!TryGet(sessionId, now, out SessionRecord? record) || record is null ||
            record.State != SessionState.Approved)
        {
            return false;
        }

        lock (record)
        {
            record.State = SessionState.Active;
        }

        return true;
    }

    /// <summary>Closes a session.</summary>
    public bool Close(string sessionId, DateTimeOffset now)
    {
        if (!TryGet(sessionId, now, out SessionRecord? record) || record is null)
        {
            return false;
        }

        lock (record)
        {
            record.State = SessionState.Closed;
        }

        return true;
    }

    /// <summary>True when the two devices have a non-expired pending, approved or active session.</summary>
    public bool HasPair(string deviceCodeA, string deviceCodeB, DateTimeOffset now)
    {
        foreach (SessionRecord record in _sessions.Values)
        {
            if (record.State is not (SessionState.Pending or SessionState.Approved or SessionState.Active))
            {
                continue;
            }

            bool matches = (record.ControllerDeviceCode == deviceCodeA && record.HostDeviceCode == deviceCodeB) ||
                           (record.ControllerDeviceCode == deviceCodeB && record.HostDeviceCode == deviceCodeA);
            if (!matches)
            {
                continue;
            }

            if (TryGet(record.SessionId, now, out SessionRecord? current) && current is not null &&
                current.State is SessionState.Pending or SessionState.Approved or SessionState.Active)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes sessions that expired long ago.</summary>
    public int Prune(DateTimeOffset now)
    {
        int removed = 0;
        foreach (SessionRecord record in _sessions.Values)
        {
            if (record.ExpiresAtUtc + TimeSpan.FromHours(1) <= now ||
                record.State is SessionState.Closed or SessionState.Rejected or SessionState.Expired)
            {
                if (_sessions.TryRemove(record.SessionId, out _))
                {
                    removed++;
                }
            }
        }

        return removed;
    }
}
