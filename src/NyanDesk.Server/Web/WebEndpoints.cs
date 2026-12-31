using System.Text.Json;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Crypto;
using NyanDesk.Server.Devices;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Http;
using NyanDesk.Server.Sessions;
using NyanDesk.Server.Signal;
using NyanDesk.Server.Storage;

namespace NyanDesk.Server.Web;

/// <summary>Body of <c>POST /api/v1/auth/web-login</c>.</summary>
public sealed record WebLoginRequest(string? DeviceName, string? ServerKey);

/// <summary>Response of <c>POST /api/v1/auth/web-login</c>.</summary>
public sealed record WebLoginResponse(string DeviceName, DateTime ExpiresAtUtc, string ServerVersion);

/// <summary>Response of <c>GET /api/v1/web/session</c>.</summary>
public sealed record WebSessionResponse(bool Authenticated, string DeviceName, DateTime ExpiresAtUtc, string ServerVersion);

/// <summary>Device entry exposed to the browser console.</summary>
public sealed record WebDeviceSummary(
    string DeviceCode,
    string DeviceCodeDisplay,
    string DeviceName,
    string Platform,
    string Fingerprint,
    DateTime RegisteredAtUtc);

/// <summary>Response of <c>GET /api/v1/devices</c>.</summary>
public sealed record WebDeviceListResponse(int Count, IReadOnlyList<WebDeviceSummary> Devices);

/// <summary>One file in the browser kernel manifest.</summary>
public sealed record WebKernelFileResponse(string Path, string Url, long Size, string Sha256);

/// <summary>Response of <c>GET /api/v1/web/kernel/manifest.json</c>.</summary>
public sealed record WebKernelManifestResponse(string Version, IReadOnlyList<WebKernelFileResponse> Files);

/// <summary>Body of <c>POST /api/v1/web/sessions</c>.</summary>
public sealed record WebCreateSessionRequest(
    string? HostDeviceCode,
    string? Permission,
    string? ControllerPublicKey);

/// <summary>Response of <c>POST /api/v1/web/sessions</c>.</summary>
public sealed record WebSessionTicketResponse(
    string SessionId,
    SessionState State,
    string Token,
    DateTime ExpiresAtUtc,
    bool HostOnline,
    DateTime ServerTimeUtc,
    string ControllerDeviceCode,
    string ControllerDeviceCodeDisplay,
    string SignalToken,
    DateTime SignalTokenExpiresAtUtc,
    string HostPublicKey,
    uint HostCollisionCounter);

/// <summary>Body of <c>POST /api/v1/web/signal-token</c>.</summary>
public sealed record WebSignalTokenRequest(string? PublicKey);

/// <summary>Response of <c>POST /api/v1/web/signal-token</c>.</summary>
public sealed record WebSignalTokenResponse(
    string Token,
    DateTime ExpiresAtUtc,
    string DeviceCode,
    string DeviceCodeDisplay);

/// <summary>Structured error body for the browser console endpoints.</summary>
public sealed record WebErrorBody(string Code, string Message);

/// <summary>Error envelope: <c>{"error":{"code":"…","message":"…"}}</c>.</summary>
public sealed record WebErrorEnvelope(WebErrorBody Error);

/// <summary>
/// Hosts the shared web bundle under <c>/app/</c>, the versioned browser kernel
/// package and the cookie-authenticated web console API.
/// </summary>
public static class WebEndpoints
{
    /// <summary>Base path of the shared web UI.</summary>
    public const string AppPath = "/app/";

    /// <summary>Manifest endpoint of the versioned browser kernel package.</summary>
    public const string KernelManifestPath = "/api/v1/web/kernel/manifest.json";

    /// <summary>Cookie-authenticated web session status.</summary>
    public const string SessionPath = "/api/v1/web/session";

    /// <summary>Server-key login for the browser console.</summary>
    public const string WebLoginPath = "/api/v1/auth/web-login";

    /// <summary>Logout for the browser console.</summary>
    public const string WebLogoutPath = "/api/v1/auth/web-logout";

    /// <summary>Registered device list for the browser console.</summary>
    public const string DevicesPath = "/api/v1/devices";

    /// <summary>Browser-originated session creation using the web console cookie.</summary>
    public const string WebSessionsPath = "/api/v1/web/sessions";

    /// <summary>Issues a signaling token for a browser ephemeral device identity.</summary>
    public const string WebSignalTokenPath = "/api/v1/web/signal-token";

    /// <summary>Name of the HttpOnly session cookie.</summary>
    public const string SessionCookieName = "nyandesk_web_session";

    /// <summary>Custom header required on state-changing browser requests.</summary>
    public const string CsrfHeader = "X-NyanDesk-Web";

    private const int MaxBodyBytes = 8 * 1024;
    private const int MaxDeviceNameLength = 64;
    private const int MaxPermissionLength = 32;

    private const string AppCsp =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
        "connect-src 'self' ws: wss:; worker-src 'self'; font-src 'self'; object-src 'none'; " +
        "base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>Adds security headers and static file serving for <c>/app/</c>.</summary>
    public static void Configure(WebApplication app, ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);

        app.Use(async (context, next) =>
        {
            if (IsBrowserPath(context.Request.Path))
            {
                if (context.Request.IsHttps)
                {
                    context.Response.Headers.StrictTransportSecurity = "max-age=31536000";
                }
                else if (!IsLoopbackRequest(context))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsJsonAsync(
                        new WebErrorEnvelope(new WebErrorBody("https_required", "浏览器访问必须使用 HTTPS/WSS。")),
                        ApiJson.Options,
                        context.RequestAborted).ConfigureAwait(false);
                    return;
                }

                IHeaderDictionary headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                headers["X-Frame-Options"] = "DENY";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                if (context.Request.Path.StartsWithSegments("/app"))
                {
                    headers["Content-Security-Policy"] = AppCsp;
                }
            }

            await next(context).ConfigureAwait(false);
        });

        string? webRoot = WebAssetPaths.ResolveWebRoot(options);
        if (webRoot is not null)
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                RequestPath = "/app",
                FileProvider = new PhysicalFileProvider(webRoot),
                ContentTypeProvider = new FileExtensionContentTypeProvider(),
                OnPrepareResponse = context =>
                {
                    bool isIndex = context.File.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase);
                    context.Context.Response.Headers.CacheControl = isIndex ? "no-store" : "no-cache";
                },
            });
        }
    }

    /// <summary>Maps the web console, kernel package and static frontend endpoints.</summary>
    public static void Map(WebApplication app, ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);

        string? webRoot = WebAssetPaths.ResolveWebRoot(options);

        app.MapGet("/", () => Results.Redirect(AppPath));
        app.MapGet(AppPath, (HttpContext context) => ServeIndex(context, webRoot));
        app.MapGet("/app/index.html", (HttpContext context) => ServeIndex(context, webRoot));

        app.MapGet(
            KernelManifestPath,
            (HttpContext context, ServerOptions currentOptions, WebKernelCatalog catalog) =>
                KernelManifest(context, currentOptions, catalog));
        app.MapGet(
            "/app/kernel/{version}/{**path}",
            (string version, string path, HttpContext context, ServerOptions currentOptions, WebKernelCatalog catalog) =>
                KernelFile(version, path, context, currentOptions, catalog));

        app.MapGet(
            SessionPath,
            (HttpContext context, ServerOptions currentOptions, WebSessionStore sessions) =>
                GetSession(context, currentOptions, sessions));
        app.MapPost(WebLoginPath, WebLoginAsync);
        app.MapPost(WebLogoutPath, WebLogoutAsync);
        app.MapGet(DevicesPath, ListDevicesAsync);
        app.MapPost(WebSessionsPath, CreateWebSessionAsync);
        app.MapPost(WebSignalTokenPath, IssueWebSignalTokenAsync);
    }

    private static IResult ServeIndex(HttpContext context, string? webRoot)
    {
        if (webRoot is null)
        {
            return Error(StatusCodes.Status404NotFound, "web_ui_unavailable", "Web UI 未构建（缺少 web/dist）。");
        }

        string indexPath = Path.Combine(webRoot, "index.html");
        if (!File.Exists(indexPath))
        {
            return Error(StatusCodes.Status404NotFound, "web_ui_unavailable", "Web UI 缺少 index.html。");
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Text(File.ReadAllText(indexPath), "text/html; charset=utf-8");
    }

    private static IResult KernelManifest(
        HttpContext context,
        ServerOptions options,
        WebKernelCatalog catalog)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!catalog.Available)
        {
            return Error(
                StatusCodes.Status503ServiceUnavailable,
                "kernel_unavailable",
                "Web 内核资源未安装。");
        }

        string version = options.Version;
        WebKernelFileResponse[] files = [.. catalog.Files.Select(file => new WebKernelFileResponse(
            file.Path,
            BuildKernelUrl(version, file.Path),
            file.Size,
            file.Sha256))];

        return Json(new WebKernelManifestResponse(version, files));
    }

    private static IResult KernelFile(
        string version,
        string path,
        HttpContext context,
        ServerOptions options,
        WebKernelCatalog catalog)
    {
        if (!string.Equals(version, options.Version, StringComparison.Ordinal))
        {
            return Results.NotFound();
        }

        string? fullPath = catalog.ResolvePath(path);
        if (fullPath is null)
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.File(fullPath, ContentTypeFor(path));
    }

    private static IResult GetSession(HttpContext context, ServerOptions options, WebSessionStore sessions)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!sessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out WebSession? session))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或会话已过期。");
        }

        return Json(new WebSessionResponse(
            true,
            session.DeviceName,
            session.ExpiresAtUtc.UtcDateTime,
            options.Version));
    }

    private static async Task<IResult> WebLoginAsync(
        HttpContext context,
        ServerOptions options,
        AdminKeyStore adminKeys,
        IDeviceStore devices,
        WebSessionStore sessions,
        FailureRateLimiter limiter,
        AuditLog audit,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasCsrfHeader(context) || !IsSameOrigin(context))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        WebLoginRequest? request = await ReadJsonAsync<WebLoginRequest>(context, cancellationToken)
            .ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.DeviceName) ||
            string.IsNullOrWhiteSpace(request.ServerKey))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "设备名与服务器密钥均为必填。");
        }

        string deviceName = request.DeviceName.Trim();
        if (deviceName.Length > MaxDeviceNameLength)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "设备名过长。");
        }

        string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        string limiterKey = "web-login|" + address;
        DateTimeOffset now = ServerTime.UtcNow;
        if (limiter.IsBlocked(limiterKey, now))
        {
            logger.LogWarning("Web login rate limit hit.");
            return Error(StatusCodes.Status429TooManyRequests, "rate_limited", "登录尝试过于频繁，请稍后再试。");
        }

        IReadOnlyList<DeviceRecord> registered = await devices.ListAsync(cancellationToken).ConfigureAwait(false);
        bool nameAllowed = registered.Count == 0
            ? string.Equals(deviceName, options.WebBootstrapDeviceName, StringComparison.Ordinal)
            : registered.Any(record => string.Equals(record.DeviceName, deviceName, StringComparison.Ordinal));

        // Always run the key comparison so a wrong device name costs the same as a wrong key.
        bool keyMatches = await adminKeys.VerifyAsync(request.ServerKey, cancellationToken).ConfigureAwait(false);

        if (!nameAllowed || !keyMatches)
        {
            limiter.RecordFailure(limiterKey, now);
            await audit.TryWriteAsync(
                new AuditEvent(AuditKinds.WebLoginFailed, now, Detail: deviceName),
                cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Web login rejected.");
            return Error(StatusCodes.Status401Unauthorized, "login_failed", "设备名或服务器密钥不正确。");
        }

        limiter.Reset(limiterKey);
        WebSession session = sessions.Issue(deviceName, now);
        context.Response.Cookies.Append(
            SessionCookieName,
            session.Token,
            CreateCookieOptions(context, session.ExpiresAtUtc));

        await audit.TryWriteAsync(
            new AuditEvent(AuditKinds.WebLoginSucceeded, now, Detail: deviceName),
            cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Web session created.");

        return Json(new WebLoginResponse(
            session.DeviceName,
            session.ExpiresAtUtc.UtcDateTime,
            options.Version));
    }

    private static async Task<IResult> WebLogoutAsync(
        HttpContext context,
        WebSessionStore sessions,
        AuditLog audit,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasCsrfHeader(context) || !IsSameOrigin(context))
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
                Path = "/",
            });
        await audit.TryWriteAsync(new AuditEvent(AuditKinds.WebLogout, ServerTime.UtcNow), cancellationToken)
            .ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ListDevicesAsync(
        HttpContext context,
        WebSessionStore sessions,
        IDeviceStore devices,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!sessions.TryResolve(ReadSessionToken(context), ServerTime.UtcNow, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或会话已过期。");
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

    private static async Task<IResult> CreateWebSessionAsync(
        HttpContext context,
        ServerOptions options,
        WebSessionStore webSessions,
        IDeviceStore devices,
        SessionStore sessions,
        SessionTokenStore sessionTokens,
        TokenStore tokens,
        SignalHub hub,
        AuditLog audit,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasCsrfHeader(context) || !IsSameOrigin(context))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        DateTimeOffset now = ServerTime.UtcNow;
        if (!webSessions.TryResolve(ReadSessionToken(context), now, out WebSession? webSession))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或会话已过期。");
        }

        WebCreateSessionRequest? request = await ReadJsonAsync<WebCreateSessionRequest>(context, cancellationToken)
            .ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.HostDeviceCode) ||
            string.IsNullOrWhiteSpace(request.ControllerPublicKey))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "目标设备码与控制器公钥均为必填。");
        }

        if (!Base64Url.TryDecode(request.ControllerPublicKey, out byte[] publicKey) ||
            publicKey.Length != DeviceIdentity.PublicKeySize)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "控制器公钥无效。");
        }

        if (!DeviceCode.TryParse(request.HostDeviceCode, out DeviceCode hostCode))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "目标设备码无效。");
        }

        string controllerCode = DeviceCode.Derive(publicKey).ToCompactString();
        if (string.Equals(controllerCode, hostCode.ToCompactString(), StringComparison.Ordinal))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "会话双方不能是同一设备。");
        }

        string publicKeyText = Base64Url.Encode(publicKey);
        DeviceRecord? existingController = await devices.FindAsync(controllerCode, cancellationToken)
            .ConfigureAwait(false);
        if (existingController is not null)
        {
            return Error(StatusCodes.Status409Conflict, "device_code_collision", "设备码冲突，请重试。");
        }

        DeviceRecord? host = await devices.FindAsync(hostCode.ToCompactString(), cancellationToken)
            .ConfigureAwait(false);
        if (host is null)
        {
            return Error(StatusCodes.Status404NotFound, "device_unavailable", "目标设备不可用。");
        }

        string permission = string.IsNullOrWhiteSpace(request.Permission) ? "view" : request.Permission.Trim();
        if (permission.Length > MaxPermissionLength)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "权限模板过长。");
        }

        SessionRecord session = sessions.Create(
            controllerCode,
            publicKeyText,
            host.DeviceCode,
            host.PublicKey,
            permission,
            now);
        SessionToken sessionToken = sessionTokens.Issue(
            session.SessionId,
            SessionRole.Controller,
            controllerCode,
            session.ExpiresAtUtc);
        ServerToken signalToken = tokens.Issue(controllerCode, publicKeyText, now);

        logger.LogInformation(
            "Web session {SessionId} created from {Controller} to {Host}.",
            session.SessionId,
            controllerCode,
            host.DeviceCode);
        await audit.TryWriteAsync(
            new AuditEvent(AuditKinds.SessionCreated, now, session.SessionId, controllerCode, "web:" + permission),
            cancellationToken).ConfigureAwait(false);

        return Json(new WebSessionTicketResponse(
            session.SessionId,
            session.State,
            sessionToken.Value,
            session.ExpiresAtUtc.UtcDateTime,
            hub.IsOnline(host.DeviceCode),
            now.UtcDateTime,
            controllerCode,
            FormatDeviceCode(controllerCode),
            signalToken.Value,
            signalToken.ExpiresAtUtc.UtcDateTime,
            host.PublicKey,
            host.CollisionCounter));
    }

    private static async Task<IResult> IssueWebSignalTokenAsync(
        HttpContext context,
        WebSessionStore webSessions,
        IDeviceStore devices,
        TokenStore tokens,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasCsrfHeader(context) || !IsSameOrigin(context))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        DateTimeOffset now = ServerTime.UtcNow;
        if (!webSessions.TryResolve(ReadSessionToken(context), now, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或会话已过期。");
        }

        WebSignalTokenRequest? request = await ReadJsonAsync<WebSignalTokenRequest>(context, cancellationToken)
            .ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.PublicKey) ||
            !Base64Url.TryDecode(request.PublicKey, out byte[] publicKey) ||
            publicKey.Length != DeviceIdentity.PublicKeySize)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "公钥无效。");
        }

        string publicKeyText = Base64Url.Encode(publicKey);
        string deviceCode = DeviceCode.Derive(publicKey).ToCompactString();
        DeviceRecord? existing = await devices.FindAsync(deviceCode, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return Error(StatusCodes.Status409Conflict, "device_code_collision", "设备码冲突，请重试。");
        }

        ServerToken token = tokens.Issue(deviceCode, publicKeyText, now);
        return Json(new WebSignalTokenResponse(
            token.Value,
            token.ExpiresAtUtc.UtcDateTime,
            deviceCode,
            FormatDeviceCode(deviceCode)));
    }

    private static string FormatDeviceCode(string compact)
    {
        if (DeviceCode.TryParse(compact, out DeviceCode code))
        {
            return code.ToDisplayString();
        }

        return compact;
    }

    private static string BuildKernelUrl(string version, string path)
    {
        string encodedVersion = Uri.EscapeDataString(version);
        string encodedPath = string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
        return $"/app/kernel/{encodedVersion}/{encodedPath}";
    }

    private static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".js" => "text/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".wasm" => "application/wasm",
        ".css" => "text/css; charset=utf-8",
        _ => "application/octet-stream",
    };

    private static bool IsBrowserPath(PathString path) =>
        path.StartsWithSegments("/app") ||
        path.StartsWithSegments("/api/v1/web") ||
        path.StartsWithSegments("/api/v1/auth/web-login") ||
        path.StartsWithSegments("/api/v1/auth/web-logout");

    private static bool IsLoopbackRequest(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address &&
        System.Net.IPAddress.IsLoopback(address);

    private static bool HasCsrfHeader(HttpContext context) =>
        string.Equals(context.Request.Headers[CsrfHeader].ToString(), "1", StringComparison.Ordinal);

    private static bool IsSameOrigin(HttpContext context)
    {
        string? origin = context.Request.Headers.Origin;
        if (string.IsNullOrEmpty(origin))
        {
            return true;
        }

        string expected = string.Concat(context.Request.Scheme, "://", context.Request.Host);
        return string.Equals(origin, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadSessionToken(HttpContext context) =>
        context.Request.Cookies.TryGetValue(SessionCookieName, out string? token) && !string.IsNullOrEmpty(token)
            ? token
            : null;

    private static CookieOptions CreateCookieOptions(HttpContext context, DateTimeOffset expiresAt) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps,
        Path = "/",
        Expires = expiresAt,
        IsEssential = true,
    };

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
}
