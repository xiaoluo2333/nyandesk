using NyanDesk.Core.Devices;
using NyanDesk.Server.Devices;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Http;
using NyanDesk.Server.Signal;
using NyanDesk.Server.Storage;

namespace NyanDesk.Server.Sessions;

/// <summary>Body of <c>POST /api/v1/sessions</c>.</summary>
public sealed record CreateSessionRequest(string? HostDeviceCode, string? Permission, string? ControllerDeviceCode);

/// <summary>Response of session creation.</summary>
public sealed record CreateSessionResponse(
    string SessionId,
    SessionState State,
    string Token,
    DateTime ExpiresAtUtc,
    bool HostOnline,
    DateTime ServerTimeUtc);

/// <summary>Body of <c>POST /api/v1/sessions/{id}/approve</c>.</summary>
public sealed record ApproveSessionRequest(bool Approved);

/// <summary>Response of session approval.</summary>
public sealed record ApproveSessionResponse(
    string SessionId,
    SessionState State,
    string? Token,
    DateTime? ExpiresAtUtc,
    DateTime ServerTimeUtc);

/// <summary>Body of <c>POST /api/v1/sessions/{id}/candidates</c>.</summary>
public sealed record SessionCandidatesRequest(IReadOnlyList<SessionCandidate>? Candidates);

/// <summary>Response of <c>GET /api/v1/sessions/{id}/ice</c>.</summary>
public sealed record SessionIceResponse(
    string SessionId,
    SessionState State,
    string? RelayUrl,
    string? RelayToken,
    DateTime? RelayTokenExpiresAtUtc,
    IReadOnlyList<SessionCandidate> ControllerCandidates,
    IReadOnlyList<SessionCandidate> HostCandidates);

/// <summary>Response of <c>POST /api/v1/relay/token</c>.</summary>
public sealed record RelayTokenResponse(string Token, string? RelayUrl, DateTime ExpiresAtUtc);

/// <summary>HTTP endpoints for session creation, approval, candidate exchange and relay tokens.</summary>
public static class SessionEndpoints
{
    /// <summary>Path of the session collection.</summary>
    public const string SessionsPath = "/api/v1/sessions";

    /// <summary>Path of session approval.</summary>
    public const string ApproveSuffix = "/approve";

    /// <summary>Path suffix for candidates.</summary>
    public const string CandidatesSuffix = "/candidates";

    /// <summary>Path suffix for ICE information.</summary>
    public const string IceSuffix = "/ice";

    /// <summary>Path suffix for closing a session.</summary>
    public const string CloseSuffix = "/close";

    /// <summary>Path of relay token issuance.</summary>
    public const string RelayTokenPath = "/api/v1/relay/token";

    private const int MaxPermissionLength = 32;

    /// <summary>Creates a session from a signed controller request.</summary>
    public static async Task<IResult> CreateAsync(
        HttpContext context,
        ServerOptions options,
        IDeviceStore devices,
        SessionStore sessions,
        SessionTokenStore sessionTokens,
        SignalHub hub,
        AuditLog audit,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        DeviceRequestVerification verification = await DeviceSignatureVerifier
            .VerifyAsync(context.Request, options.ClockSkew, cancellationToken)
            .ConfigureAwait(false);

        if (!verification.IsValid)
        {
            return ApiErrors.AuthenticationFailed();
        }

        CreateSessionRequest? request = ApiJson.TryDeserialize<CreateSessionRequest>(verification.Body);
        if (request is null || string.IsNullOrWhiteSpace(request.HostDeviceCode) ||
            string.IsNullOrWhiteSpace(request.ControllerDeviceCode))
        {
            return ApiErrors.InvalidRequest("invalid request body");
        }

        string? controllerCode = DeviceCode.TryParse(request.ControllerDeviceCode, out DeviceCode parsed)
            ? parsed.ToCompactString()
            : null;
        string? hostCode = DeviceCode.TryParse(request.HostDeviceCode, out DeviceCode parsedHost)
            ? parsedHost.ToCompactString()
            : null;

        if (controllerCode is null || hostCode is null)
        {
            return ApiErrors.InvalidRequest("invalid device code");
        }

        DeviceRecord? controller = await devices.FindAsync(controllerCode, cancellationToken).ConfigureAwait(false);
        if (controller is null || !string.Equals(controller.PublicKey,
                Base64Url.Encode(verification.PublicKey), StringComparison.Ordinal))
        {
            return ApiErrors.AuthenticationFailed();
        }

        if (string.Equals(controllerCode, hostCode, StringComparison.Ordinal))
        {
            return ApiErrors.InvalidRequest("a device cannot control itself");
        }

        DeviceRecord? host = await devices.FindAsync(hostCode, cancellationToken).ConfigureAwait(false);
        if (host is null)
        {
            // Do not reveal whether a device exists.
            return ApiErrors.DeviceUnavailable();
        }

        string permission = string.IsNullOrWhiteSpace(request.Permission) ? "view" : request.Permission.Trim();
        if (permission.Length > MaxPermissionLength)
        {
            return ApiErrors.InvalidRequest("permission is too long");
        }

        DateTimeOffset now = ServerTime.UtcNow;
        SessionRecord session = sessions.Create(
            controllerCode,
            controller.PublicKey,
            hostCode,
            host.PublicKey,
            permission,
            now);

        SessionToken token = sessionTokens.Issue(
            session.SessionId,
            SessionRole.Controller,
            controllerCode,
            session.ExpiresAtUtc);

        logger.LogInformation("Session {SessionId} created from {Controller} to {Host}.", session.SessionId,
            controllerCode, hostCode);
        await audit.TryWriteAsync(
            new AuditEvent(AuditKinds.SessionCreated, now, session.SessionId, controllerCode, permission),
            cancellationToken).ConfigureAwait(false);

        return Results.Json(
            new CreateSessionResponse(
                session.SessionId,
                session.State,
                token.Value,
                session.ExpiresAtUtc.UtcDateTime,
                hub.IsOnline(hostCode),
                now.UtcDateTime),
            ApiJson.Options);
    }

    /// <summary>Returns session state to either side holding a session token.</summary>
    public static IResult Get(
        HttpContext context,
        string sessionId,
        SessionStore sessions,
        SessionTokenStore sessionTokens,
        SignalHub hub)
    {
        if (!TryAuthorize(context, sessionTokens, sessions, sessionId, out SessionToken? token,
                out SessionRecord? session))
        {
            return ApiErrors.AuthenticationFailed();
        }

        return Results.Json(ToView(session!, hub), ApiJson.Options);
    }

    /// <summary>Approves or rejects a pending session as the host device.</summary>
    public static async Task<IResult> ApproveAsync(
        HttpContext context,
        string sessionId,
        ServerOptions options,
        SessionStore sessions,
        SessionTokenStore sessionTokens,
        IDeviceStore devices,
        SignalHub hub,
        AuditLog audit,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        DeviceRequestVerification verification = await DeviceSignatureVerifier
            .VerifyAsync(context.Request, options.ClockSkew, cancellationToken)
            .ConfigureAwait(false);

        if (!verification.IsValid)
        {
            return ApiErrors.AuthenticationFailed();
        }

        ApproveSessionRequest? request = ApiJson.TryDeserialize<ApproveSessionRequest>(verification.Body);
        if (request is null)
        {
            return ApiErrors.InvalidRequest("invalid request body");
        }

        DateTimeOffset now = ServerTime.UtcNow;
        if (!sessions.TryGet(sessionId, now, out SessionRecord? session) || session is null)
        {
            return ApiErrors.AuthenticationFailed();
        }

        DeviceRecord? host = await devices.FindAsync(session.HostDeviceCode, cancellationToken).ConfigureAwait(false);
        if (host is null || !string.Equals(host.PublicKey, Base64Url.Encode(verification.PublicKey),
                StringComparison.Ordinal))
        {
            return ApiErrors.AuthenticationFailed();
        }

        if (!sessions.Decide(sessionId, session.HostDeviceCode, request.Approved, now))
        {
            return ApiErrors.SessionStateConflict();
        }

        if (!request.Approved)
        {
            // Keep the controller's read-only session token so the browser can
            // observe the Rejected state while polling; rejected sessions cannot
            // obtain relay tokens or join /data or /relay.
            logger.LogInformation("Session {SessionId} was rejected by the host.", sessionId);
            await audit.TryWriteAsync(
                new AuditEvent(AuditKinds.SessionRejected, now, sessionId, session.HostDeviceCode),
                cancellationToken).ConfigureAwait(false);
            return Results.Json(
                new ApproveSessionResponse(sessionId, SessionState.Rejected, null, null, now.UtcDateTime),
                ApiJson.Options);
        }

        SessionToken hostToken = sessionTokens.Issue(
            sessionId,
            SessionRole.Host,
            session.HostDeviceCode,
            session.ExpiresAtUtc);

        logger.LogInformation("Session {SessionId} was approved by the host.", sessionId);
        await audit.TryWriteAsync(
            new AuditEvent(AuditKinds.SessionApproved, now, sessionId, session.HostDeviceCode),
            cancellationToken).ConfigureAwait(false);
        return Results.Json(
            new ApproveSessionResponse(
                sessionId,
                session.State,
                hostToken.Value,
                hostToken.ExpiresAtUtc.UtcDateTime,
                now.UtcDateTime),
            ApiJson.Options);
    }

    /// <summary>Stores one side's connectivity candidates.</summary>
    public static IResult AddCandidates(
        HttpContext context,
        string sessionId,
        SessionCandidatesRequest request,
        SessionStore sessions,
        SessionTokenStore sessionTokens)
    {
        if (!TryAuthorize(context, sessionTokens, sessions, sessionId, out SessionToken? token, out _) || token is null)
        {
            return ApiErrors.AuthenticationFailed();
        }

        if (request?.Candidates is null)
        {
            return ApiErrors.InvalidRequest("invalid request body");
        }

        DateTimeOffset now = ServerTime.UtcNow;
        bool fromController = token.Role == SessionRole.Controller;
        if (!sessions.AddCandidates(sessionId, fromController, request.Candidates, now))
        {
            return ApiErrors.InvalidRequest("invalid candidates");
        }

        return Results.NoContent();
    }

    /// <summary>Returns both sides' candidates plus relay information.</summary>
    public static IResult GetIce(
        HttpContext context,
        string sessionId,
        ServerOptions options,
        SessionStore sessions,
        SessionTokenStore sessionTokens,
        RelayTokenStore relayTokens,
        SignalHub hub)
    {
        if (!TryAuthorize(context, sessionTokens, sessions, sessionId, out SessionToken? token,
                out SessionRecord? session) || token is null || session is null)
        {
            return ApiErrors.AuthenticationFailed();
        }

        if (session.State is SessionState.Pending)
        {
            return ApiErrors.SessionStateConflict();
        }

        List<SessionCandidate> controllerCandidates;
        List<SessionCandidate> hostCandidates;
        lock (session)
        {
            controllerCandidates = [.. session.ControllerCandidates];
            hostCandidates = [.. session.HostCandidates];
        }

        RelayAccessToken? relayToken = null;
        if (session.State is SessionState.Approved or SessionState.Active)
        {
            // The relay endpoint is always served by this host; RelayUrl is only an
            // optional advertisement override for deployments with a separate node.
            relayToken = relayTokens.Issue(sessionId, token.DeviceCode, token.Role, ServerTime.UtcNow);
        }

        return Results.Json(
            new SessionIceResponse(
                sessionId,
                session.State,
                options.RelayUrl,
                relayToken?.Value,
                relayToken?.ExpiresAtUtc.UtcDateTime,
                controllerCandidates,
                hostCandidates),
            ApiJson.Options);
    }

    /// <summary>Closes a session and revokes its tokens.</summary>
    public static async Task<IResult> CloseAsync(
        HttpContext context,
        string sessionId,
        SessionStore sessions,
        SessionTokenStore sessionTokens,
        AuditLog audit,
        CancellationToken cancellationToken)
    {
        if (!TryAuthorize(context, sessionTokens, sessions, sessionId, out SessionToken? token,
                out _) || token is null)
        {
            return ApiErrors.AuthenticationFailed();
        }

        DateTimeOffset now = ServerTime.UtcNow;
        if (!sessions.Close(sessionId, now))
        {
            return ApiErrors.SessionStateConflict();
        }

        sessionTokens.RevokeSession(sessionId);
        await audit.TryWriteAsync(
            new AuditEvent(AuditKinds.SessionClosed, now, sessionId, token.DeviceCode),
            cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>Mints a relay token for the calling side of an approved session.</summary>
    public static IResult IssueRelayToken(
        HttpContext context,
        ServerOptions options,
        SessionStore sessions,
        SessionTokenStore sessionTokens,
        RelayTokenStore relayTokens)
    {
        string? sessionId = context.Request.Query["sessionId"].ToString();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return ApiErrors.InvalidRequest("sessionId is required");
        }

        if (!TryAuthorize(context, sessionTokens, sessions, sessionId, out SessionToken? token,
                out SessionRecord? session) || token is null || session is null)
        {
            return ApiErrors.AuthenticationFailed();
        }

        if (session.State is not (SessionState.Approved or SessionState.Active))
        {
            return ApiErrors.SessionStateConflict();
        }

        RelayAccessToken relayToken = relayTokens.Issue(sessionId, token.DeviceCode, token.Role, ServerTime.UtcNow);
        return Results.Json(
            new RelayTokenResponse(relayToken.Value, options.RelayUrl, relayToken.ExpiresAtUtc.UtcDateTime),
            ApiJson.Options);
    }

    private static bool TryAuthorize(
        HttpContext context,
        SessionTokenStore tokens,
        SessionStore sessions,
        string sessionId,
        out SessionToken? token,
        out SessionRecord? session)
    {
        token = null;
        session = null;

        string authorization = context.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        string? value = authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[prefix.Length..].Trim()
            : context.Request.Query["access_token"].ToString();

        if (!tokens.TryResolve(value, ServerTime.UtcNow, out token) ||
            !string.Equals(token.SessionId, sessionId, StringComparison.Ordinal))
        {
            return false;
        }

        return sessions.TryGet(sessionId, ServerTime.UtcNow, out session) && session is not null;
    }

    private static SessionView ToView(SessionRecord session, SignalHub hub)
    {
        List<SessionCandidate> controllerCandidates;
        List<SessionCandidate> hostCandidates;
        lock (session)
        {
            controllerCandidates = [.. session.ControllerCandidates];
            hostCandidates = [.. session.HostCandidates];
        }

        return new SessionView(
            session.SessionId,
            session.ControllerDeviceCode,
            session.HostDeviceCode,
            session.Permission,
            session.State,
            session.CreatedAtUtc,
            session.DecidedAtUtc,
            session.ExpiresAtUtc,
            hub.IsOnline(session.HostDeviceCode),
            controllerCandidates,
            hostCandidates);
    }
}
