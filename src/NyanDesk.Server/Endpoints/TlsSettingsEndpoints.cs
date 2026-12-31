using System.Text;
using NyanDesk.Core.Certificates;
using NyanDesk.Server.Http;
using NyanDesk.Server.Tls;
using NyanDesk.Server.Web;

namespace NyanDesk.Server.Endpoints;

/// <summary>Body of <c>POST /api/v1/web/tls/import</c>.</summary>
public sealed record ServerTlsImportRequest(
    string? Mode,
    string? FileName,
    string? ContentBase64,
    string? PrivateKeyFileName,
    string? PrivateKeyContentBase64,
    string? Password);

/// <summary>Body of <c>POST /api/v1/web/tls/mode</c>.</summary>
public sealed record ServerTlsModeRequest(string? Mode);

/// <summary>Body of <c>POST /api/v1/web/tls/port80</c>.</summary>
public sealed record ServerPort80Request(string? Policy);

/// <summary>Marker type used for structured logging of TLS settings actions.</summary>
public sealed class TlsEndpointLog;

/// <summary>
/// Cookie-authenticated web settings endpoints for certificate track selection
/// (self-signed / public IP / public domain), public certificate import with real
/// SAN/chain/key validation and hot reload, plus the port-80 redirect policy.
/// </summary>
public static class TlsSettingsEndpoints
{
    /// <summary>GET/POST base path for server TLS settings.</summary>
    public const string BasePath = "/api/v1/web/tls";

    /// <summary>POST path importing a public certificate and hot reloading the web track.</summary>
    public const string ImportPath = BasePath + "/import";

    /// <summary>POST path switching the web track back to the self-signed certificate.</summary>
    public const string ModePath = BasePath + "/mode";

    /// <summary>POST path updating the port-80 policy.</summary>
    public const string Port80Path = BasePath + "/port80";

    private const int MaxBodyBytes = 256 * 1024;

    /// <summary>Maps the TLS settings endpoints.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(BasePath, GetStatusAsync);
        app.MapPost(ImportPath, ImportAsync);
        app.MapPost(ModePath, SetModeAsync);
        app.MapPost(Port80Path, SetPort80Async);
    }

    private static Task<IResult> GetStatusAsync(
        HttpContext context,
        WebSessionStore sessions,
        ServerTlsManager tlsManager)
    {
        context.Response.Headers.CacheControl = "no-store";
        IResult? rejection = Authorize(context, sessions);
        if (rejection is not null)
        {
            return Task.FromResult(rejection);
        }

        return Task.FromResult(Json(tlsManager.GetStatus(CurrentHost(context))));
    }

    private static async Task<IResult> ImportAsync(
        HttpContext context,
        WebSessionStore sessions,
        ServerTlsManager tlsManager,
        ILogger<TlsEndpointLog> logger,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasCsrfHeader(context) || !IsSameOrigin(context))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        if (Authorize(context, sessions) is { } rejection)
        {
            return rejection;
        }

        ServerTlsImportRequest? request = await ReadJsonAsync<ServerTlsImportRequest>(context, cancellationToken)
            .ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.ContentBase64))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "请选择证书文件。");
        }

        ServerCertificateKind kind = ParseImportMode(request.Mode);
        if (kind == ServerCertificateKind.SelfSigned)
        {
            return Error(
                StatusCodes.Status400BadRequest,
                "invalid_request",
                "公开证书导入需选择 IP 版或域名版。");
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(request.ContentBase64);
        }
        catch (FormatException)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "证书文件内容无效。");
        }

        string? keyPem = null;
        if (!string.IsNullOrWhiteSpace(request.PrivateKeyContentBase64))
        {
            try
            {
                keyPem = Encoding.UTF8.GetString(Convert.FromBase64String(request.PrivateKeyContentBase64));
            }
            catch (FormatException)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid_request", "私钥文件内容无效。");
            }
        }

        string fileName = Path.GetFileName(request.FileName ?? "certificate.pem");
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        bool looksLikePem = data.AsSpan(0, Math.Min(data.Length, 64)).IndexOf("-----BEGIN"u8) >= 0;
        bool isPfx = extension is ".pfx" or ".p12" || !looksLikePem;
        var importRequest = new PublicCertificateImportRequest(
            kind,
            CurrentHost(context),
            ChainPem: isPfx ? null : Encoding.UTF8.GetString(data),
            PrivateKeyPem: keyPem,
            Pfx: isPfx ? data : null,
            PfxPassword: request.Password);

        ServerTlsActionResultView result;
        try
        {
            result = await tlsManager.ImportPublicAsync(importRequest, cancellationToken).ConfigureAwait(false);
        }
        catch (CertificateException ex)
        {
            logger.LogWarning("Public certificate import rejected: {Code}; message={Message}.", ex.Error, ex.Message);
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }

        logger.LogInformation(
            "Public certificate imported: mode={Mode}; server SHA-256={Fingerprint}; reloaded={Reloaded}.",
            result.Status.Mode,
            result.Status.Certificate?.ServerFingerprint,
            result.Reloaded);
        return Json(result);
    }

    private static async Task<IResult> SetModeAsync(
        HttpContext context,
        WebSessionStore sessions,
        ServerTlsManager tlsManager,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasCsrfHeader(context) || !IsSameOrigin(context))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        if (Authorize(context, sessions) is { } rejection)
        {
            return rejection;
        }

        ServerTlsModeRequest? request = await ReadJsonAsync<ServerTlsModeRequest>(context, cancellationToken)
            .ConfigureAwait(false);
        if (request?.Mode is null ||
            !string.Equals(request.Mode, ServerTlsSettingsStore.ModeSelfSigned, StringComparison.Ordinal))
        {
            return Error(
                StatusCodes.Status400BadRequest,
                "invalid_request",
                "公开证书请通过导入切换到 IP 版或域名版。");
        }

        try
        {
            ServerTlsActionResultView result = await tlsManager
                .ActivateSelfSignedAsync(CurrentHost(context), cancellationToken)
                .ConfigureAwait(false);
            return Json(result);
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }
    }

    private static async Task<IResult> SetPort80Async(
        HttpContext context,
        WebSessionStore sessions,
        ServerTlsManager tlsManager,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HasCsrfHeader(context) || !IsSameOrigin(context))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        if (Authorize(context, sessions) is { } rejection)
        {
            return rejection;
        }

        ServerPort80Request? request = await ReadJsonAsync<ServerPort80Request>(context, cancellationToken)
            .ConfigureAwait(false);
        if (request?.Policy is null)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "缺少 80 端口策略。");
        }

        try
        {
            ServerTlsStatusView status = await tlsManager
                .UpdatePort80PolicyAsync(request.Policy, CurrentHost(context), cancellationToken)
                .ConfigureAwait(false);
            return Json(status);
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", ex.Message);
        }
    }

    private static IResult? Authorize(HttpContext context, WebSessionStore sessions)
    {
        string? token = context.Request.Cookies.TryGetValue(WebEndpoints.SessionCookieName, out string? value) &&
            !string.IsNullOrEmpty(value)
            ? value
            : null;
        if (!sessions.TryResolve(token, ServerTime.UtcNow, out _))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "未登录或会话已过期。");
        }

        return null;
    }

    private static ServerCertificateKind ParseImportMode(string? mode) => mode switch
    {
        ServerTlsSettingsStore.ModePublicIp => ServerCertificateKind.PublicIp,
        ServerTlsSettingsStore.ModePublicDomain => ServerCertificateKind.PublicDomain,
        _ => ServerCertificateKind.SelfSigned,
    };

    private static string CurrentHost(HttpContext context)
    {
        string host = context.Request.Host.Host;
        if (!string.IsNullOrWhiteSpace(host))
        {
            return host;
        }

        return context.Connection.LocalIpAddress?.ToString() ?? string.Empty;
    }

    private static bool HasCsrfHeader(HttpContext context) =>
        string.Equals(context.Request.Headers[WebEndpoints.CsrfHeader].ToString(), "1", StringComparison.Ordinal);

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
            return System.Text.Json.JsonSerializer.Deserialize<T>(
                buffer.GetBuffer().AsSpan(0, (int)buffer.Length),
                ApiJson.Options);
        }
        catch (System.Text.Json.JsonException)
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
