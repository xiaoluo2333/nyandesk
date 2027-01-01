using System.Text.Json;
using NyanDesk.Core.Certificates;
using NyanDesk.Core.Servers;

namespace NyanDesk.Desktop.Services;

/// <summary>Result of a real TLS probe against the server certificate endpoint.</summary>
public sealed record CertificateProbeOutcome(
    string Url,
    bool Reachable,
    bool Trusted,
    bool CaMatches,
    string? ServerFingerprint,
    string? ServerCaFingerprint,
    string? TrustedCaFingerprint,
    string? Issuer,
    string? Subject,
    IReadOnlyList<string> DnsNames,
    IReadOnlyList<string> IpAddresses,
    DateTimeOffset? NotAfterUtc,
    string? PresentedFingerprint,
    string? Error);

/// <summary>
/// Performs a real HTTPS GET to <c>/api/v1/certificate</c> using
/// <see cref="TlsTrustContext"/> (private CA custom root + hostname validation).
/// Certificate validation is never disabled; failures surface the reason and the
/// fingerprint presented by the server when available.
/// </summary>
public sealed class CertificateProbeService
{
    private readonly ClientCertificateStore _store;

    public CertificateProbeService(string dataDirectory)
    {
        _store = new ClientCertificateStore(dataDirectory);
    }

    public async Task<CertificateProbeOutcome> ProbeAsync(string serverUrl, CancellationToken cancellationToken = default)
    {
        if (ServerEndpoint.Validate(serverUrl, out Uri? endpoint) != ServerEndpointError.None || endpoint is null)
        {
            return Failure(serverUrl, "服务器地址无效。");
        }

        if (!string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return Failure(serverUrl, "证书指纹探测需要 HTTPS 地址。");
        }

        TlsTrustContext trust;
        try
        {
            trust = _store.CreateTrustContext();
        }
        catch (CertificateException ex)
        {
            return Failure(serverUrl, ex.Message);
        }

        using (trust)
        using (var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AllowAutoRedirect = false,
            UseCookies = false,
        })
        {
            string host = endpoint.Host;
            handler.SslOptions.RemoteCertificateValidationCallback =
                (_, certificate, chain, errors) => trust.Validate(
                    certificate,
                    chain,
                    errors,
                    targetHost: host,
                    chainProvidedByRuntime: true);
            using var client = new HttpClient(handler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromSeconds(15),
            };

            try
            {
                Uri target = new(endpoint, "/api/v1/certificate");
                using HttpResponseMessage response = await client.GetAsync(target, cancellationToken).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return Failure(
                        serverUrl,
                        $"服务器返回 HTTP {(int)response.StatusCode}。",
                        trust.LastPresentedCertificate?.Sha256Fingerprint);
                }

                return ParseSuccess(serverUrl, body, trust);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Failure(serverUrl, trust.LastFailureReason ?? "连接服务器超时。",
                    trust.LastPresentedCertificate?.Sha256Fingerprint);
            }
            catch (HttpRequestException ex)
            {
                string message = trust.LastFailureReason
                    ?? (ex.InnerException is not null ? ex.InnerException.Message : ex.Message);
                return Failure(serverUrl, message, trust.LastPresentedCertificate?.Sha256Fingerprint);
            }
        }
    }

    private static CertificateProbeOutcome ParseSuccess(string url, string body, TlsTrustContext trust)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            string serverFingerprint = GetString(root, "serverFingerprint") ?? string.Empty;
            string caFingerprint = GetString(root, "caFingerprint") ?? string.Empty;
            string trusted = trust.TrustedAuthority?.Sha256Fingerprint ?? string.Empty;
            bool caMatches = !string.IsNullOrEmpty(caFingerprint) &&
                string.Equals(Normalize(caFingerprint), Normalize(trusted), StringComparison.Ordinal);
            var dns = GetStringArray(root, "dnsNames");
            var ips = GetStringArray(root, "ipAddresses");
            DateTimeOffset? notAfter = null;
            if (root.TryGetProperty("serverNotAfterUtc", out JsonElement expiry) &&
                expiry.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(expiry.GetString(), out DateTimeOffset parsed))
            {
                notAfter = parsed;
            }

            return new CertificateProbeOutcome(
                url,
                Reachable: true,
                Trusted: true,
                CaMatches: caMatches,
                ServerFingerprint: serverFingerprint,
                ServerCaFingerprint: caFingerprint,
                TrustedCaFingerprint: trusted,
                Issuer: GetString(root, "serverIssuer"),
                Subject: GetString(root, "serverSubject"),
                DnsNames: dns,
                IpAddresses: ips,
                NotAfterUtc: notAfter,
                PresentedFingerprint: trust.LastPresentedCertificate?.Sha256Fingerprint,
                Error: null);
        }
        catch (JsonException)
        {
            return Failure(url, "服务器证书信息解析失败。", trust.LastPresentedCertificate?.Sha256Fingerprint);
        }
    }

    private static CertificateProbeOutcome Failure(string url, string error, string? presented = null) =>
        new(
            url,
            Reachable: false,
            Trusted: false,
            CaMatches: false,
            ServerFingerprint: null,
            ServerCaFingerprint: null,
            TrustedCaFingerprint: null,
            Issuer: null,
            Subject: null,
            DnsNames: [],
            IpAddresses: [],
            NotAfterUtc: null,
            PresentedFingerprint: presented,
            Error: error);

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static IReadOnlyList<string> GetStringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. value.EnumerateArray()
            .Where(static item => item.ValueKind == JsonValueKind.String)
            .Select(static item => item.GetString() ?? string.Empty)
            .Where(static item => item.Length > 0)];
    }

    private static string Normalize(string fingerprint) =>
        fingerprint.Replace(":", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();
}
