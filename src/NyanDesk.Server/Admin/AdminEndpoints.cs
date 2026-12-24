using System.Net.WebSockets;
using System.Text.Json;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Crypto;
using NyanDesk.Server.Devices;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Http;
using NyanDesk.Server.Logging;
using NyanDesk.Server.Storage;
using NyanDesk.Server.Web;

namespace NyanDesk.Server.Admin;

/// <summary>Body of admin login.</summary>
public sealed record AdminLoginRequest(string? ServerKey);

/// <summary>Admin login / session response.</summary>
public sealed record AdminSessionResponse(bool Authenticated, DateTime ExpiresAtUtc);

/// <summary>Response of server-key reset; the plaintext key is shown exactly once.</summary>
public sealed record AdminKeyResetResponse(string ServerKey, string Fingerprint, DateTime ResetAtUtc);

/// <summary>Response of audit log query.</summary>
public sealed record AdminAuditResponse(int Count, IReadOnlyList<AuditEvent> Events);

/// <summary>Response of server log file query.</summary>
public sealed record AdminServerLogResponse(int Count, IReadOnlyList<string> Lines);

/// <summary>WebSocket message: server log stream ready.</summary>
public sealed record AdminServerLogReadyMessage(string Type);

/// <summary>WebSocket message: one new server log file line.</summary>
public sealed record AdminServerLogPushMessage(string Type, string Line);

/// <summary>
/// Hidden admin console endpoints. The entry path is generated at startup and
/// never advertised; Linux desktop host requests are rejected by header/UA marker.
/// </summary>
public static class AdminEndpoints
{
    /// <summary>Admin session cookie name.</summary>
    public const string SessionCookieName = "nyandesk_admin_session";

    /// <summary>Header required on admin state-changing requests.</summary>
    public const string CsrfHeader = WebEndpoints.CsrfHeader;

    /// <summary>User-agent marker used by the Linux desktop WebView.</summary>
    public const string HostUserAgentMarker = "NyanDeskHost";

    /// <summary>Header optionally sent by the Linux desktop WebView.</summary>
    public const string HostClientHeader = "X-NyanDesk-Host-Client";

    private const int MaxBodyBytes = 8 * 1024;
    private const int DefaultAuditLimit = 200;
    private const int MaxAuditLimit = 1000;

    private const string AdminCsp =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
        "connect-src 'self' ws: wss:; font-src 'self'; object-src 'none'; " +
        "base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>Adds hidden-entry validation, host rejection and security headers.</summary>
    public static void Configure(WebApplication app, ServerOptions options, AdminEntry entry)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(entry);

        app.Use(async (context, next) =>
        {
            PathString path = context.Request.Path;
            if (!path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            IHeaderDictionary headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Frame-Options"] = "DENY";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers["Content-Security-Policy"] = AdminCsp;
            headers["Cache-Control"] = "no-store";

            if (IsHostClient(context.Request))
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "forbidden",
                    "Linux 桌面壳禁止访问管理后台。").ConfigureAwait(false);
                return;
            }

            if (!IsSameOrigin(context.Request))
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "forbidden",
                    "请求来源不受信任。").ConfigureAwait(false);
                return;
            }

            if (!entry.Matches(path))
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status404NotFound,
                    "not_found",
                    "页面不存在。").ConfigureAwait(false);
                return;
            }

            if (string.Equals(path.Value, entry.Path, StringComparison.Ordinal))
            {
                context.Response.Redirect(entry.Path + "/");
                return;
            }

            await next(context).ConfigureAwait(false);
        });
    }

    /// <summary>Maps the hidden admin page, assets and API endpoints.</summary>
    public static void Map(WebApplication app, ServerOptions options, AdminEntry entry)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(entry);

        string? webRoot = WebAssetPaths.ResolveWebRoot(options);
        string? adminRoot = webRoot is null ? null : Path.Combine(webRoot, "admin");

        app.MapGet(entry.Path + "/", (HttpContext context) => ServeIndex(context, adminRoot));
        app.MapGet(
            entry.Path + "/assets/{**path}",
            (string path, HttpContext context) => ServeAsset(path, context, adminRoot));

        app.MapGet(entry.Path + "/api/session", (HttpContext context, AdminSessionStore sessions) =>
            GetSession(context, sessions));
        app.MapPost(entry.Path + "/api/login", LoginAsync);
        app.MapPost(entry.Path + "/api/logout", LogoutAsync);
        app.MapGet(entry.Path + "/api/devices", ListDevicesAsync);
        app.MapPost(entry.Path + "/api/keys/reset", ResetKeyAsync);
        app.MapGet(entry.Path + "/api/audit", QueryAuditAsync);
        app.MapGet(entry.Path + "/api/server-logs", QueryServerLogsAsync);
        app.MapGet(entry.Path + "/api/server-logs/ws", StreamServerLogsAsync);
    }

    private static IResult ServeIndex(HttpContext context, string? adminRoot)
    {
        if (adminRoot is null)
        {
            return Error(StatusCodes.Status404NotFound, "admin_unavailable", "管理后台界面未构建。");
        }

        string indexPath = Path.Combine(adminRoot, "index.html");
        if (!File.Exists(indexPath))
        {
            return Error(StatusCodes.Status404NotFound, "admin_unavailable", "管理后台缺少 index.html。");
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Text(File.ReadAllText(indexPath), "text/html; charset=utf-8");
    }

    private static IResult ServeAsset(string relativePath, HttpContext context, string? adminRoot)
    {
        if (adminRoot is null || string.IsNullOrWhiteSpace(relativePath))
        {
            return Results.NotFound();
        }

        string normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Contains("..", StringComparison.Ordinal))
        {
            return Results.NotFound();
        }

        string assetsRoot = Path.Combine(adminRoot, "assets");
        string fullPath = Path.GetFullPath(Path.Combine(assetsRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        string rootPrefix = Path.GetFullPath(assetsRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.Ordinal) || !File.Exists(fullPath))
        {
            return Results.NotFound();
        }

        string contentType = Path.GetExtension(fullPath).ToLowerInvariant() switch
        {
            ".js" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream",
        };
        context.Response.Headers.CacheControl = "no-cache";
        return Results.File(fullPath, contentType);
    }

    private static IResult GetSession(HttpContext context, AdminSessionStore sessions)
    {
        if (!sessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out AdminSession? session))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或管理会话已过期。");
        }

        return Json(new AdminSessionResponse(true, session.ExpiresAtUtc.UtcDateTime));
    }

    private static async Task<IResult> LoginAsync(
        HttpContext context,
        AdminEntry entry,
        AdminKeyStore adminKeys,
        AdminSessionStore sessions,
        FailureRateLimiter limiter,
        AuditLog audit,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        if (!HasCsrfHeader(context) || !IsSameOrigin(context.Request))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        AdminLoginRequest? request = await ReadJsonAsync<AdminLoginRequest>(context, cancellationToken)
            .ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.ServerKey))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "服务器密钥不能为空。");
        }

        string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        string limiterKey = "admin-login|" + address;
        DateTimeOffset now = ServerTime.UtcNow;
        if (limiter.IsBlocked(limiterKey, now))
        {
            logger.LogWarning("Admin login rate limit hit.");
            return Error(StatusCodes.Status429TooManyRequests, "rate_limited", "登录尝试过于频繁，请稍后再试。");
        }

        if (!await adminKeys.VerifyAsync(request.ServerKey, cancellationToken).ConfigureAwait(false))
        {
            limiter.RecordFailure(limiterKey, now);
            await audit.TryWriteAsync(new AuditEvent(AuditKinds.AdminLoginFailed, now), cancellationToken)
                .ConfigureAwait(false);
            logger.LogInformation("Admin login rejected.");
            return Error(StatusCodes.Status401Unauthorized, "login_failed", "服务器密钥不正确。");
        }

        limiter.Reset(limiterKey);
        AdminSession session = sessions.Issue(now);
        context.Response.Cookies.Append(SessionCookieName, session.Token, CreateCookieOptions(context, session.ExpiresAtUtc, entry));
        await audit.TryWriteAsync(new AuditEvent(AuditKinds.AdminLoginSucceeded, now), cancellationToken)
            .ConfigureAwait(false);
        logger.LogInformation("Admin session created.");
        return Json(new AdminSessionResponse(true, session.ExpiresAtUtc.UtcDateTime));
    }

    private static async Task<IResult> LogoutAsync(
        HttpContext context,
        AdminEntry entry,
        AdminSessionStore sessions,
        AuditLog audit,
        CancellationToken cancellationToken)
    {
        if (!HasCsrfHeader(context) || !IsSameOrigin(context.Request))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        sessions.Revoke(ReadSessionToken(context));
        context.Response.Cookies.Delete(
            SessionCookieName,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = context.Request.IsHttps,
                Path = entry.Path,
            });
        await audit.TryWriteAsync(new AuditEvent(AuditKinds.AdminLogout, ServerTime.UtcNow), cancellationToken)
            .ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ListDevicesAsync(
        HttpContext context,
        AdminSessionStore sessions,
        IDeviceStore devices,
        CancellationToken cancellationToken)
    {
        if (!sessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或管理会话已过期。");
        }

        IReadOnlyList<DeviceRecord> records = await devices.ListAsync(cancellationToken).ConfigureAwait(false);
        WebDeviceSummary[] items = [.. records.Select(static record => new WebDeviceSummary(
            record.DeviceCode,
            FormatDeviceCode(record.DeviceCode),
            record.DeviceName,
            record.Platform,
            record.Fingerprint,
            record.RegisteredAtUtc.UtcDateTime))];
        return Json(new WebDeviceListResponse(items.Length, items));
    }

    private static async Task<IResult> ResetKeyAsync(
        HttpContext context,
        AdminEntry entry,
        AdminSessionStore adminSessions,
        WebSessionStore webSessions,
        AdminKeyStore adminKeys,
        AuditLog audit,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        if (!HasCsrfHeader(context) || !IsSameOrigin(context.Request))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        if (!adminSessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或管理会话已过期。");
        }

        XlKeyContent content = await adminKeys.ResetAsync(cancellationToken).ConfigureAwait(false);
        webSessions.RevokeAll();
        adminSessions.RevokeAll();
        DateTimeOffset now = ServerTime.UtcNow;
        AdminSession replacement = adminSessions.Issue(now);
        context.Response.Cookies.Append(
            SessionCookieName,
            replacement.Token,
            CreateCookieOptions(context, replacement.ExpiresAtUtc, entry));
        await audit.TryWriteAsync(new AuditEvent(AuditKinds.AdminKeyReset, now), cancellationToken)
            .ConfigureAwait(false);
        logger.LogWarning("Server key rotated via hidden admin console.");
        return Json(new AdminKeyResetResponse(content.ServerKey, content.Fingerprint, now.UtcDateTime));
    }

    private static async Task<IResult> QueryAuditAsync(
        HttpContext context,
        AdminSessionStore sessions,
        IAuditStore auditStore,
        CancellationToken cancellationToken)
    {
        if (!sessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或管理会话已过期。");
        }

        int limit = DefaultAuditLimit;
        if (int.TryParse(context.Request.Query["limit"], out int parsedLimit))
        {
            limit = Math.Clamp(parsedLimit, 1, MaxAuditLimit);
        }

        string? kind = NullIfWhiteSpace(context.Request.Query["kind"]);
        string? device = NullIfWhiteSpace(context.Request.Query["device"]);
        string? session = NullIfWhiteSpace(context.Request.Query["session"]);
        bool filtered = kind is not null || device is not null || session is not null;
        int readLimit = filtered ? MaxAuditLimit : limit;

        IReadOnlyList<AuditEvent> recent = await auditStore.ReadRecentAsync(readLimit, cancellationToken)
            .ConfigureAwait(false);
        IEnumerable<AuditEvent> query = recent;
        if (kind is not null)
        {
            query = query.Where(item => item.Kind.Contains(kind, StringComparison.OrdinalIgnoreCase));
        }

        if (device is not null)
        {
            query = query.Where(item => item.DeviceCode is not null &&
                item.DeviceCode.Contains(device, StringComparison.OrdinalIgnoreCase));
        }

        if (session is not null)
        {
            query = query.Where(item => item.SessionId is not null &&
                item.SessionId.Contains(session, StringComparison.OrdinalIgnoreCase));
        }

        AuditEvent[] events = [.. query.Take(limit)];
        return Json(new AdminAuditResponse(events.Length, events));
    }

    private static IResult QueryServerLogsAsync(
        HttpContext context,
        AdminSessionStore sessions,
        ServerLogFile serverLog)
    {
        if (!sessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或管理会话已过期。");
        }

        int limit = DefaultAuditLimit;
        if (int.TryParse(context.Request.Query["limit"], out int parsedLimit))
        {
            limit = Math.Clamp(parsedLimit, 1, MaxAuditLimit);
        }

        IReadOnlyList<string> lines = serverLog.ReadRecent(limit);
        return Json(new AdminServerLogResponse(lines.Count, lines));
    }

    private static async Task<IResult> StreamServerLogsAsync(
        HttpContext context,
        AdminSessionStore sessions,
        AdminServerLogHub hub,
        CancellationToken cancellationToken)
    {
        if (!sessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或管理会话已过期。");
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "需要 WebSocket 升级。");
        }

        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        using AdminServerLogSubscription subscription = hub.Subscribe();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task receiveTask = ReceiveLoopAsync(socket, linked);

        try
        {
            await SendJsonAsync(socket, new AdminServerLogReadyMessage("ready"), linked.Token).ConfigureAwait(false);
            await foreach (string line in subscription.Reader.ReadAllAsync(linked.Token).ConfigureAwait(false))
            {
                await SendJsonAsync(
                    socket,
                    new AdminServerLogPushMessage("log", line),
                    linked.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            await linked.CancelAsync().ConfigureAwait(false);
            try
            {
                await receiveTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (WebSocketException)
            {
            }

            if (socket.State == WebSocketState.Open)
            {
                try
                {
                    await socket.CloseAsync(
                        WebSocketCloseStatus.NormalClosure,
                        "log stream closed",
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (WebSocketException)
                {
                }
            }
        }

        return Results.Empty;
    }

    private static async Task ReceiveLoopAsync(WebSocket socket, CancellationTokenSource linked)
    {
        byte[] buffer = new byte[256];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult result = await socket
                    .ReceiveAsync(buffer, linked.Token)
                    .ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket
                        .CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", linked.Token)
                        .ConfigureAwait(false);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            await linked.CancelAsync().ConfigureAwait(false);
        }
    }

    private static async Task SendJsonAsync<T>(WebSocket socket, T message, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message, ApiJson.Options);
        await socket
            .SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool IsHostClient(HttpRequest request)
    {
        if (request.Headers.ContainsKey(HostClientHeader))
        {
            return true;
        }

        string userAgent = request.Headers.UserAgent.ToString();
        return userAgent.Contains(HostUserAgentMarker, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSameOrigin(HttpRequest request)
    {
        string? origin = request.Headers.Origin;
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        string expected = string.Concat(request.Scheme, "://", request.Host);
        return string.Equals(origin, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasCsrfHeader(HttpContext context) =>
        string.Equals(context.Request.Headers[CsrfHeader].ToString(), "1", StringComparison.Ordinal);

    private static string? ReadSessionToken(HttpContext context) =>
        context.Request.Cookies.TryGetValue(SessionCookieName, out string? token) && !string.IsNullOrEmpty(token)
            ? token
            : null;

    private static CookieOptions CreateCookieOptions(
        HttpContext context,
        DateTimeOffset expiresAt,
        AdminEntry entry) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps,
        Path = entry.Path,
        Expires = expiresAt,
        IsEssential = true,
    };

    private static string FormatDeviceCode(string compact) =>
        DeviceCode.TryParse(compact, out DeviceCode code) ? code.ToDisplayString() : compact;

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static async Task<T?> ReadJsonAsync<T>(HttpContext context, CancellationToken cancellationToken)
        where T : class
    {
        if (context.Request.ContentLength is > MaxBodyBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await context.Request.Body.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (buffer.Length == 0 || buffer.Length > MaxBodyBytes)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(
                buffer.GetBuffer().AsSpan(0, (int)buffer.Length),
                ApiJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Json<T>(T value) =>
        Results.Json(value, ApiJson.Options, statusCode: StatusCodes.Status200OK);

    private static IResult Error(int statusCode, string code, string message) =>
        Results.Json(
            new WebErrorEnvelope(new WebErrorBody(code, message)),
            ApiJson.Options,
            statusCode: statusCode);

    private static async Task WriteErrorAsync(HttpContext context, int statusCode, string code, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(
            JsonSerializer.Serialize(new WebErrorEnvelope(new WebErrorBody(code, message)), ApiJson.Options),
            context.RequestAborted).ConfigureAwait(false);
    }
}
