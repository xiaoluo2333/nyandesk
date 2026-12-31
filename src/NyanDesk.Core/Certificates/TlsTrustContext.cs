using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NyanDesk.Core.Certificates;

/// <summary>
/// TLS validation that trusts the configured private CA (via a custom root trust
/// chain) while never disabling certificate validation. Publicly trusted
/// certificates validated by the operating system remain accepted.
/// </summary>
public sealed class TlsTrustContext : IDisposable
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    private readonly X509Certificate2? _trustedAuthority;
    private readonly string? _trustedFingerprint;

    /// <summary>Creates a validation context with an optional trusted private CA.</summary>
    public TlsTrustContext(X509Certificate2? trustedAuthority)
    {
        _trustedAuthority = trustedAuthority;
        if (trustedAuthority is not null)
        {
            TrustedAuthority = CertificateInspection.Describe(trustedAuthority);
            _trustedFingerprint = TrustedAuthority.Sha256Fingerprint;
        }
    }

    /// <summary>Trusted private CA info, or <c>null</c> when none is imported.</summary>
    public CertificateSubjectInfo? TrustedAuthority { get; }

    /// <summary>Reason of the most recent rejected handshake.</summary>
    public string? LastFailureReason { get; private set; }

    /// <summary>Sanitized description of the certificate presented by the server.</summary>
    public CertificateSubjectInfo? LastPresentedCertificate { get; private set; }

    /// <summary>Returns whether <see cref="LastFailureReason"/> describes a TLS trust failure.</summary>
    public bool HasTrustFailure => !string.IsNullOrEmpty(LastFailureReason);

    /// <summary>Builds an HTTP handler that uses this trust context.</summary>
    public SocketsHttpHandler CreateHandler()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        handler.SslOptions.RemoteCertificateValidationCallback = Validate;
        return handler;
    }

    /// <summary>Creates an <see cref="HttpClient"/> that uses this trust context.</summary>
    public HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient(CreateHandler(), disposeHandler: true)
        {
            Timeout = timeout,
        };
        return client;
    }

    /// <summary>RemoteCertificateValidationCallback entry point used by HTTP and WebSocket stacks.</summary>
    public bool Validate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors) =>
        Validate(certificate, chain, sslPolicyErrors, targetHost: null, chainProvidedByRuntime: true);

    /// <summary>Validates a server certificate against the configured trust anchors.</summary>
    public bool Validate(
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors,
        string? targetHost = null,
        bool chainProvidedByRuntime = false)
    {
        if (certificate is null)
        {
            return Reject(CertificateError.CertificateExpired, "服务器未提供 TLS 证书。");
        }

        X509Certificate2? owned = null;
        X509Certificate2 serverCertificate;
        try
        {
            if (certificate is X509Certificate2 existing)
            {
                serverCertificate = existing;
            }
            else
            {
                owned = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
                serverCertificate = owned;
            }

            try
            {
                LastPresentedCertificate = CertificateInspection.Describe(serverCertificate);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                // Keep the failure message path below.
            }

            if (sslPolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            {
                return Reject(
                    CertificateError.InvalidRequest,
                    BuildHostMismatchMessage(serverCertificate, targetHost));
            }

            if (!string.IsNullOrWhiteSpace(targetHost) &&
                !CertificateHostnameMatches(serverCertificate, targetHost))
            {
                return Reject(
                    CertificateError.InvalidRequest,
                    BuildHostMismatchMessage(serverCertificate, targetHost));
            }

            if (sslPolicyErrors == SslPolicyErrors.None)
            {
                LastFailureReason = null;
                return true;
            }

            if (sslPolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable))
            {
                return Reject(CertificateError.InvalidRequest, "服务器未提供 TLS 证书。");
            }

            return ValidateWithPrivateAuthority(serverCertificate, chain, targetHost);
        }
        finally
        {
            owned?.Dispose();
        }
    }

    private bool ValidateWithPrivateAuthority(X509Certificate2 serverCertificate, X509Chain? runtimeChain, string? targetHost)
    {
        string serverShortFingerprint = Short(LastPresentedCertificate?.Sha256Fingerprint ?? CertificateInspection.GetFingerprint(serverCertificate));
        if (_trustedAuthority is null)
        {
            return Reject(
                CertificateError.NotFound,
                $"尚未导入服务器 CA 证书（服务器证书 SHA-256: {serverShortFingerprint}）。请在“设置 → 连接 → 证书”中导入服务器 CA。");
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        chain.ChainPolicy.VerificationTime = DateTime.UtcNow;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(_trustedAuthority);
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ServerAuthOid));

        if (runtimeChain is not null)
        {
            foreach (X509ChainElement element in runtimeChain.ChainElements)
            {
                if (!string.Equals(
                    CertificateInspection.GetFingerprint(element.Certificate),
                    _trustedFingerprint,
                    StringComparison.Ordinal))
                {
                    chain.ChainPolicy.ExtraStore.Add(element.Certificate);
                }
            }
        }

        bool built = chain.Build(serverCertificate);
        if (built && chain.ChainStatus.All(static status => status.Status == X509ChainStatusFlags.NoError))
        {
            LastFailureReason = null;
            return true;
        }

        X509ChainStatusFlags flags = X509ChainStatusFlags.NoError;
        foreach (X509ChainStatus status in chain.ChainStatus)
        {
            flags |= status.Status;
        }

        if ((flags & (X509ChainStatusFlags.NotTimeValid | X509ChainStatusFlags.NotTimeNested)) != 0)
        {
            return Reject(
                CertificateError.CertificateExpired,
                $"服务器证书已过期或尚未生效（服务器证书 SHA-256: {serverShortFingerprint}，有效期至 {FormatDate(serverCertificate.NotAfter)}）。请检查服务器时间或重新生成证书。");
        }

        if ((flags & X509ChainStatusFlags.NotValidForUsage) != 0)
        {
            return Reject(
                CertificateError.InvalidRequest,
                $"服务器证书用途不匹配（服务器证书 SHA-256: {serverShortFingerprint}）。请确认服务器证书包含 serverAuth 扩展密钥用法。");
        }

        string trustedShort = Short(_trustedFingerprint ?? string.Empty);
        if ((flags & (X509ChainStatusFlags.UntrustedRoot |
                      X509ChainStatusFlags.PartialChain |
                      X509ChainStatusFlags.NotSignatureValid |
                      X509ChainStatusFlags.InvalidBasicConstraints)) != 0)
        {
            return Reject(
                CertificateError.LeafNotIssuedByAuthority,
                $"服务器证书不受信任：当前证书与已导入 CA 不匹配，服务器可能已轮换证书（服务器证书 SHA-256: {serverShortFingerprint}，已导入 CA SHA-256: {trustedShort}）。请重新获取服务器 CA 并在“设置 → 连接 → 证书”中导入。");
        }

        return Reject(
            CertificateError.LeafNotIssuedByAuthority,
            $"服务器证书校验失败（{flags}，服务器证书 SHA-256: {serverShortFingerprint}，已导入 CA SHA-256: {trustedShort}）。请确认已导入正确的服务器 CA。");
    }

    private bool Reject(CertificateError error, string message)
    {
        _ = error;
        LastFailureReason = message;
        return false;
    }

    private string BuildHostMismatchMessage(X509Certificate2 certificate, string? targetHost)
    {
        IReadOnlyList<string> dns = CertificateInspection.GetSubjectAlternativeNames(certificate, dns: true);
        IReadOnlyList<string> ips = CertificateInspection.GetSubjectAlternativeNames(certificate, dns: false);
        var names = new List<string>(dns.Count + ips.Count);
        names.AddRange(dns);
        names.AddRange(ips);
        string sans = names.Count == 0 ? "无" : string.Join(", ", names);
        string host = string.IsNullOrWhiteSpace(targetHost) ? "目标地址" : targetHost;
        return $"服务器证书与地址不匹配（{host} 不在证书 SAN 中：{sans}）。请使用证书包含的主机名或 IP，或重新生成服务器证书。";
    }

    /// <summary>Checks whether a certificate SAN matches a DNS name or IP literal.</summary>
    public static bool CertificateHostnameMatches(X509Certificate2 certificate, string targetHost)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (string.IsNullOrWhiteSpace(targetHost))
        {
            return false;
        }

        string host = targetHost.Trim();
        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            host = host[1..^1];
        }

        if (IPAddress.TryParse(host, out IPAddress? targetIp))
        {
            foreach (string ip in CertificateInspection.GetSubjectAlternativeNames(certificate, dns: false))
            {
                if (IPAddress.TryParse(ip, out IPAddress? parsed) && parsed.Equals(targetIp))
                {
                    return true;
                }
            }

            return false;
        }

        IReadOnlyList<string> dnsNames = CertificateInspection.GetSubjectAlternativeNames(certificate, dns: true);
        foreach (string name in dnsNames)
        {
            if (DnsNameMatches(name, host))
            {
                return true;
            }
        }

        return false;
    }

    private static bool DnsNameMatches(string pattern, string host)
    {
        if (string.Equals(pattern, host, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!pattern.StartsWith("*.", StringComparison.Ordinal))
        {
            return false;
        }

        string suffix = pattern[2..];
        int dot = host.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0)
        {
            return false;
        }

        return string.Equals(host[(dot + 1)..], suffix, StringComparison.OrdinalIgnoreCase) &&
            !host[..dot].Contains('.', StringComparison.Ordinal);
    }

    private static string Short(string fingerprint) =>
        fingerprint.Length <= 16 ? fingerprint.ToLowerInvariant() : fingerprint[..16].ToLowerInvariant();

    private static string FormatDate(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public void Dispose() => _trustedAuthority?.Dispose();
}
