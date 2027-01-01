using System.Text;
using NyanDesk.Core.Certificates;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Crypto;
using NyanDesk.Server.Http;
using NyanDesk.Server.Tls;
using NyanDesk.Server.Web;

namespace NyanDesk.Server.Endpoints;

/// <summary>
/// Server-key authenticated TLS management endpoints for native clients. They mirror
/// the web settings TLS endpoints (certificate track selection, public certificate
/// import with real validation and hot reload, port-80 policy) without requiring a
/// browser session cookie. Requests must arrive over HTTPS (or loopback) and present
/// the 114-character server key in <c>X-NyanDesk-Server-Key</c>; the key is never logged.
/// </summary>
public static class TlsControlEndpoints
{
    /// <summary>GET/POST base path for native TLS management.</summary>
    public const string BasePath = "/api/v1/tls";

    /// <summary>POST path importing a public certificate and hot reloading the web track.</summary>
    public const string ImportPath = BasePath + "/import";

    /// <summary>POST path switching the web track back to the self-signed certificate.</summary>
    public const string ModePath = BasePath + "/mode";

    /// <summary>POST path updating the port-80 policy.</summary>
    public const string Port80Path = BasePath + "/port80";

    /// <summary>Header carrying the server key for native management requests.</summary>
    public const string ServerKeyHeader = "X-NyanDesk-Server-Key";

    private const int MaxBodyBytes = 512 * 1024;

    /// <summary>Maps the native TLS management endpoints.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(BasePath, GetStatusAsync);
        app.MapPost(ImportPath, ImportAsync);
        app.MapPost(ModePath, SetModeAsync);
        app.MapPost(Port80Path, SetPort80Async);
    }

    private static async Task<IResult> GetStatusAsync(
        HttpContext context,
        ServerOptions options,
        AdminKeyStore adminKeys,
        FailureRateLimiter limiter,
        ServerTlsManager tlsManager,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        IResult? rejection = await AuthorizeAsync(context, options, adminKeys, limiter, cancellationToken)
            .ConfigureAwait(false);
        return rejection ?? Json(tlsManager.GetStatus(CurrentHost(context)));
    }

    private static async Task<IResult> ImportAsync(
        HttpContext context,
        ServerOptions options,
        AdminKeyStore adminKeys,
        FailureRateLimiter limiter,
        ServerTlsManager tlsManager,
        ILogger<TlsEndpointLog> logger,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await AuthorizeAsync(context, options, adminKeys, limiter, cancellationToken).ConfigureAwait(false)
            is { } rejection)
        {
            return rejection;
        }

        byte[] body = await ReadBodyAsync(context, cancellationToken).ConfigureAwait(false);
        ServerTlsImportRequest? request = body.Length == 0
            ? null
            : ApiJson.TryDeserialize<ServerTlsImportRequest>(body);
        if (request is null || string.IsNullOrWhiteSpace(request.ContentBase64))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "请选择证书文件。");
        }

        ServerCertificateKind kind = ParseImportMode(request.Mode);
        if (kind == ServerCertificateKind.SelfSigned)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "公开证书导入需选择 IP 版或域名版。");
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
            logger.LogWarning("Native public certificate import rejected: {Code}; message={Message}.", ex.Error, ex.Message);
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }

        logger.LogInformation(
            "Native public certificate imported: mode={Mode}; server SHA-256={Fingerprint}; reloaded={Reloaded}.",
            result.Status.Mode,
            result.Status.Certificate?.ServerFingerprint,
            result.Reloaded);
        return Json(result);
    }

    private static async Task<IResult> SetModeAsync(
        HttpContext context,
        ServerOptions options,
        AdminKeyStore adminKeys,
        FailureRateLimiter limiter,
        ServerTlsManager tlsManager,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await AuthorizeAsync(context, options, adminKeys, limiter, cancellationToken).ConfigureAwait(false)
            is { } rejection)
        {
            return rejection;
        }

        byte[] body = await ReadBodyAsync(context, cancellationToken).ConfigureAwait(false);
        ServerTlsModeRequest? request = body.Length == 0 ? null : ApiJson.TryDeserialize<ServerTlsModeRequest>(body);
        if (request?.Mode is null ||
            !string.Equals(request.Mode, ServerTlsSettingsStore.ModeSelfSigned, StringComparison.Ordinal))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "公开证书请通过导入切换到 IP 版或域名版。");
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
        ServerOptions options,
        AdminKeyStore adminKeys,
        FailureRateLimiter limiter,
        ServerTlsManager tlsManager,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await AuthorizeAsync(context, options, adminKeys, limiter, cancellationToken).ConfigureAwait(false)
            is { } rejection)
        {
            return rejection;
        }

        byte[] body = await ReadBodyAsync(context, cancellationToken).ConfigureAwait(false);
        ServerPort80Request? request = body.Length == 0 ? null : ApiJson.TryDeserialize<ServerPort80Request>(body);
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

    private static async Task<IResult?> AuthorizeAsync(
        HttpContext context,
        ServerOptions options,
        AdminKeyStore adminKeys,
        FailureRateLimiter limiter,
        CancellationToken cancellationToken)
    {
        string? key = context.Request.Headers[ServerKeyHeader].ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "缺少服务器密钥。");
        }

        string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        string limiterKey = "tls-control|" + address;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (limiter.IsBlocked(limiterKey, now))
        {
            return Error(StatusCodes.Status429TooManyRequests, "rate_limited", "尝试过于频繁，请稍后再试。");
        }

        bool matches = await adminKeys.VerifyAsync(key, cancellationToken).ConfigureAwait(false);
        if (!matches)
        {
            limiter.RecordFailure(limiterKey, now);
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "服务器密钥不正确。");
        }

        limiter.Reset(limiterKey);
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

    private static async Task<byte[]> ReadBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength is > MaxBodyBytes)
        {
            return [];
        }

        using var buffer = new MemoryStream();
        await context.Request.Body.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.Length == 0 || buffer.Length > MaxBodyBytes ? [] : buffer.ToArray();
    }

    private static IResult Json<T>(T value) =>
        Results.Json(value, ApiJson.Options, statusCode: StatusCodes.Status200OK);

    private static IResult Error(int statusCode, string code, string message) =>
        Results.Json(
            new WebErrorEnvelope(new WebErrorBody(code, message)),
            ApiJson.Options,
            statusCode: statusCode);
}
