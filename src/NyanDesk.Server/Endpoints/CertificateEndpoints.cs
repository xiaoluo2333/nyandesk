using System.Security.Cryptography.X509Certificates;
using System.Text;
using NyanDesk.Core.Certificates;
using NyanDesk.Protocol;
using NyanDesk.Server.Http;

namespace NyanDesk.Server.Endpoints;

/// <summary>Public certificate metadata returned by <c>GET /api/v1/certificate</c>.</summary>
public sealed record CertificateInfoResponse(
    string CaFingerprint,
    string CaSubject,
    DateTimeOffset CaNotBeforeUtc,
    DateTimeOffset CaNotAfterUtc,
    string ServerFingerprint,
    string ServerSubject,
    string ServerIssuer,
    DateTimeOffset ServerNotBeforeUtc,
    DateTimeOffset ServerNotAfterUtc,
    string SerialNumber,
    IReadOnlyList<string> DnsNames,
    IReadOnlyList<string> IpAddresses,
    string CaDownloadPath);

/// <summary>
/// Serves the public server certificate metadata and CA download. Private keys are
/// never exposed; the CA PEM is public material clients import before connecting.
/// </summary>
public static class CertificateEndpoints
{
    /// <summary>Path returning public certificate metadata.</summary>
    public const string InfoPath = "/api/v1/certificate";

    /// <summary>Path returning the CA certificate PEM for download.</summary>
    public const string CaPath = ServerCertificateStore.AuthorityDownloadPath;

    /// <summary>Maps the certificate endpoints.</summary>
    public static void Map(WebApplication app, ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);

        var store = new ServerCertificateStore(options.DataDirectory);

        app.MapGet(InfoPath, () =>
        {
            CertificateStatusInfo? status = store.TryGetStatus();
            if (status is null)
            {
                return Results.Json(
                    new ErrorEnvelope(new ErrorBody(
                        (int)ProtocolErrorCode.Internal,
                        "服务器尚未生成证书，请运行 `NyanDesk.Server cert generate`。")),
                    ApiJson.Options,
                    statusCode: StatusCodes.Status404NotFound);
            }

            return Results.Json(
                new CertificateInfoResponse(
                    status.Authority.Sha256Fingerprint,
                    status.Authority.Subject,
                    status.Authority.NotBeforeUtc,
                    status.Authority.NotAfterUtc,
                    status.Server.Sha256Fingerprint,
                    status.Server.Subject,
                    status.Server.Issuer,
                    status.Server.NotBeforeUtc,
                    status.Server.NotAfterUtc,
                    status.Server.SerialNumber,
                    status.Server.DnsNames,
                    status.Server.IpAddresses,
                    CaPath),
                ApiJson.Options);
        });

        app.MapGet(CaPath, (HttpContext context) =>
        {
            string pem;
            string fingerprint;
            try
            {
                pem = store.ReadAuthorityCertificatePem();
                using X509Certificate2 certificate = CertificateLoader.LoadSingleCertificate(pem);
                fingerprint = CertificateInspection.GetFingerprint(certificate);
            }
            catch (CertificateException)
            {
                return Results.Json(
                    new ErrorEnvelope(new ErrorBody(
                        (int)ProtocolErrorCode.Internal,
                        "服务器尚未生成证书。")),
                    ApiJson.Options,
                    statusCode: StatusCodes.Status404NotFound);
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentDisposition =
                $"attachment; filename=\"nyandesk-ca-{ServerCertificateStore.ShortFingerprint(fingerprint)}.crt\"";
            return Results.Text(pem, "application/x-pem-file", Encoding.UTF8);
        });
    }
}
