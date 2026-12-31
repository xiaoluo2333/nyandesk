namespace NyanDesk.Server.Storage;

/// <summary>Audit event kinds written by the control plane.</summary>
public static class AuditKinds
{
    /// <summary>A controller opened a session request.</summary>
    public const string SessionCreated = "session.created";

    /// <summary>The host approved a pending session.</summary>
    public const string SessionApproved = "session.approved";

    /// <summary>The host rejected a pending session.</summary>
    public const string SessionRejected = "session.rejected";

    /// <summary>A session was closed by one of its peers.</summary>
    public const string SessionClosed = "session.closed";

    /// <summary>A peer attached to the zero-knowledge relay.</summary>
    public const string RelayJoined = "relay.joined";

    /// <summary>A peer detached from the relay.</summary>
    public const string RelayLeft = "relay.left";

    /// <summary>A browser console session was created with the server key.</summary>
    public const string WebLoginSucceeded = "web.login.succeeded";

    /// <summary>A browser console login attempt was rejected.</summary>
    public const string WebLoginFailed = "web.login.failed";

    /// <summary>A browser console session ended.</summary>
    public const string WebLogout = "web.logout";

    /// <summary>An admin console session was created with the server key.</summary>
    public const string AdminLoginSucceeded = "admin.login.succeeded";

    /// <summary>An admin console login attempt was rejected.</summary>
    public const string AdminLoginFailed = "admin.login.failed";

    /// <summary>An admin console session ended.</summary>
    public const string AdminLogout = "admin.logout";

    /// <summary>The server key was rotated from the admin console.</summary>
    public const string AdminKeyReset = "admin.key_reset";
}

/// <summary>
/// One audit record. Fields hold identifiers and byte counts only: message
/// contents are never persisted, so the relay and server stay zero-knowledge.
/// </summary>
/// <param name="Kind">One of <see cref="AuditKinds"/>.</param>
/// <param name="OccurredAtUtc">Event time in UTC.</param>
/// <param name="SessionId">Session identifier when the event belongs to a session.</param>
/// <param name="DeviceCode">Compact device code of the acting peer.</param>
/// <param name="Detail">Short free-form detail such as a permission template or role.</param>
public sealed record AuditEvent(
    string Kind,
    DateTimeOffset OccurredAtUtc,
    string? SessionId = null,
    string? DeviceCode = null,
    string? Detail = null);

/// <summary>Append-only audit sink for session and relay metadata.</summary>
public interface IAuditStore
{
    /// <summary>Appends one event.</summary>
    Task WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Returns the most recent events, newest first.</summary>
    Task<IReadOnlyList<AuditEvent>> ReadRecentAsync(int limit, CancellationToken cancellationToken = default);
}
