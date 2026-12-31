using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace NyanDesk.Core.Certificates;

/// <summary>
/// Validates imported public server certificates: key/certificate pairing, chain
/// completeness and SAN coverage for the host currently used to reach the server.
/// </summary>
public static class PublicCertificateValidator
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>Validates a PEM/PFX import request for a public server certificate.</summary>
    public static PublicCertificateMaterial Validate(
        PublicCertificateImportRequest request,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Kind == ServerCertificateKind.SelfSigned)
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "自签证书由本地 CA 生成，不使用公开证书导入。");
        }

        bool hasPfx = request.Pfx is { Length: > 0 };
        bool hasPem = !string.IsNullOrWhiteSpace(request.ChainPem);
        if (hasPfx == hasPem)
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "请提供证书链 PEM 与私钥，或提供 PFX 文件。");
        }

        if (hasPfx)
        {
            return ValidatePfx(request, now);
        }

        return ValidatePem(
            request.ChainPem!,
            request.PrivateKeyPem,
            request.Kind,
            request.ExpectedHost,
            validateHost: true,
            now);
    }

    /// <summary>Re-validates stored public certificate material (without host coverage).</summary>
    public static PublicCertificateMaterial ValidateStored(
        string fullChainPem,
        string privateKeyPem,
        DateTimeOffset? now = null) =>
        ValidatePem(
            fullChainPem,
            privateKeyPem,
            ServerCertificateKind.PublicDomain,
            expectedHost: string.Empty,
            validateHost: false,
            now);

    private static PublicCertificateMaterial ValidatePfx(PublicCertificateImportRequest request, DateTimeOffset? now)
    {
        IReadOnlyList<X509Certificate2> certificates = CertificateLoader.LoadPfx(request.Pfx!, request.PfxPassword);
        try
        {
            X509Certificate2? leaf = certificates.FirstOrDefault(certificate =>
                !CertificateInspection.IsCertificateAuthority(certificate));
            if (leaf is null)
            {
                throw new CertificateException(
                    CertificateError.NotServerCertificate,
                    "提供的证书是 CA 证书，需要服务器叶子证书。");
            }

            if (!leaf.HasPrivateKey)
            {
                throw new CertificateException(
                    CertificateError.MissingPrivateKey,
                    "PFX 中没有带私钥的服务器证书。");
            }

            string keyPem = CertificateLoader.ExportPrivateKeyPem(leaf);
            string leafPem = leaf.ExportCertificatePem();
            IReadOnlyList<X509Certificate2> chain = [.. certificates.Where(certificate =>
                !ReferenceEquals(certificate, leaf))];
            return BuildMaterial(leaf, leafPem, keyPem, chain, request.Kind, request.ExpectedHost, validateHost: true, now);
        }
        finally
        {
            foreach (X509Certificate2 certificate in certificates)
            {
                certificate.Dispose();
            }
        }
    }

    private static PublicCertificateMaterial ValidatePem(
        string chainPem,
        string? privateKeyPem,
        ServerCertificateKind kind,
        string expectedHost,
        bool validateHost,
        DateTimeOffset? now)
    {
        IReadOnlyList<X509Certificate2> certificates = CertificateLoader.LoadCertificatesFromPem(chainPem);
        try
        {
            X509Certificate2? leaf = certificates.FirstOrDefault(certificate =>
                !CertificateInspection.IsCertificateAuthority(certificate));
            if (leaf is null)
            {
                throw new CertificateException(
                    CertificateError.NotServerCertificate,
                    "提供的证书是 CA 证书，需要服务器叶子证书。");
            }

            string? keyPem = string.IsNullOrWhiteSpace(privateKeyPem)
                ? CertificateLoader.TryExtractPrivateKeyPem(chainPem)
                : privateKeyPem;
            if (string.IsNullOrWhiteSpace(keyPem))
            {
                throw new CertificateException(
                    CertificateError.MissingPrivateKey,
                    "未提供服务器证书私钥。");
            }

            string leafPem = leaf.ExportCertificatePem();
            string normalizedKeyPem;
            using (X509Certificate2 paired = CertificateLoader.LoadCertificateWithPrivateKey(leafPem, keyPem))
            {
                normalizedKeyPem = CertificateLoader.ExportPrivateKeyPem(paired);
            }

            IReadOnlyList<X509Certificate2> chain = [.. certificates.Where(certificate =>
                !ReferenceEquals(certificate, leaf))];
            return BuildMaterial(leaf, leafPem, normalizedKeyPem, chain, kind, expectedHost, validateHost, now);
        }
        finally
        {
            foreach (X509Certificate2 certificate in certificates)
            {
                certificate.Dispose();
            }
        }
    }

    private static PublicCertificateMaterial BuildMaterial(
        X509Certificate2 leaf,
        string leafPem,
        string keyPem,
        IReadOnlyList<X509Certificate2> providedChain,
        ServerCertificateKind kind,
        string expectedHost,
        bool validateHost,
        DateTimeOffset? now)
    {
        DateTimeOffset current = now ?? DateTimeOffset.UtcNow;
        CertificateError validity = CertificateInspection.CheckValidity(leaf, current);
        if (validity == CertificateError.CertificateExpired)
        {
            throw new CertificateException(CertificateError.CertificateExpired, "服务器证书已过期。");
        }

        if (validity == CertificateError.CertificateNotYetValid)
        {
            throw new CertificateException(CertificateError.CertificateNotYetValid, "服务器证书尚未生效。");
        }

        if (!CertificateInspection.HasServerAuthenticationEku(leaf))
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "服务器证书缺少 serverAuth 扩展密钥用法。");
        }

        string leafFingerprint = CertificateInspection.GetFingerprint(leaf);
        var dedupedChain = new List<X509Certificate2>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { leafFingerprint };
        foreach (X509Certificate2 certificate in providedChain)
        {
            if (seen.Add(CertificateInspection.GetFingerprint(certificate)))
            {
                dedupedChain.Add(certificate);
            }
        }

        if (dedupedChain.Count == 0)
        {
            throw new CertificateException(
                CertificateError.ChainIncomplete,
                "证书链不完整：仅提供了服务器证书，缺少中间证书或根证书。");
        }

        ChainOutcome outcome = TryBuildChain(leaf, dedupedChain, customRoots: null, current);
        if (!outcome.Success)
        {
            List<X509Certificate2> embeddedRoots = [.. dedupedChain.Where(CertificateInspection.IsSelfSignedRootCa)];
            if (embeddedRoots.Count > 0)
            {
                outcome = TryBuildChain(leaf, dedupedChain, embeddedRoots, current);
            }
        }

        if (!outcome.Success)
        {
            throw MapChainFailure(outcome.Flags, dedupedChain.Count);
        }

        if (validateHost)
        {
            ValidateHostCoverage(leaf, kind, expectedHost);
        }

        var providedFingerprints = new HashSet<string>(
            dedupedChain.Select(CertificateInspection.GetFingerprint),
            StringComparer.Ordinal);
        var fullChain = new StringBuilder();
        fullChain.Append(leafPem.TrimEnd()).Append('\n');
        foreach (ChainLink link in outcome.Links.Skip(1))
        {
            if (providedFingerprints.Contains(link.Info.Sha256Fingerprint))
            {
                fullChain.Append(link.Pem.TrimEnd()).Append('\n');
            }
        }

        IReadOnlyList<CertificateSubjectInfo> chainInfo = outcome.Links.Skip(1).Select(static link => link.Info).ToList();
        return new PublicCertificateMaterial(
            fullChain.ToString(),
            keyPem.TrimEnd() + "\n",
            outcome.Links[0].Info,
            chainInfo,
            RootTrustedByOs: outcome.TrustedByOs,
            kind);
    }

    private static void ValidateHostCoverage(
        X509Certificate2 leaf,
        ServerCertificateKind kind,
        string expectedHost)
    {
        string host = NormalizeHost(expectedHost);
        if (string.IsNullOrEmpty(host))
        {
            throw new CertificateException(CertificateError.HostMismatch, "无法确定当前访问的主机名或 IP。");
        }

        bool isIp = IPAddress.TryParse(host, out _);
        if (kind == ServerCertificateKind.PublicIp && !isIp)
        {
            throw new CertificateException(
                CertificateError.HostMismatch,
                $"IP 版证书需通过 IP 地址访问，当前用 {host} 访问");
        }

        if (kind == ServerCertificateKind.PublicDomain && isIp)
        {
            throw new CertificateException(
                CertificateError.HostMismatch,
                $"域名版证书需通过域名访问，当前用 {host} 访问");
        }

        if (TlsTrustContext.CertificateHostnameMatches(leaf, host))
        {
            return;
        }

        IReadOnlyList<string> dnsNames = CertificateInspection.GetSubjectAlternativeNames(leaf, dns: true);
        IReadOnlyList<string> ipAddresses = CertificateInspection.GetSubjectAlternativeNames(leaf, dns: false);
        List<string> covered = [.. dnsNames, .. ipAddresses];
        string coveredText = covered.Count == 0 ? "无 SAN" : string.Join(", ", covered);
        throw new CertificateException(
            CertificateError.HostMismatch,
            $"证书只覆盖 {coveredText}，当前用 {host} 访问");
    }

    private static string NormalizeHost(string raw)
    {
        string host = raw.Trim();
        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            host = host[1..^1];
        }

        if (!IPAddress.TryParse(host, out _))
        {
            int colon = host.LastIndexOf(':');
            if (colon > 0 && host.IndexOf(':') == colon)
            {
                host = host[..colon];
            }
        }

        return host.TrimEnd('.').Trim();
    }

    private static ChainOutcome TryBuildChain(
        X509Certificate2 leaf,
        IReadOnlyList<X509Certificate2> providedChain,
        IReadOnlyList<X509Certificate2>? customRoots,
        DateTimeOffset now)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        chain.ChainPolicy.VerificationTime = now.UtcDateTime;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ServerAuthOid));
        if (customRoots is not null)
        {
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            foreach (X509Certificate2 root in customRoots)
            {
                chain.ChainPolicy.CustomTrustStore.Add(root);
            }
        }

        foreach (X509Certificate2 certificate in providedChain)
        {
            chain.ChainPolicy.ExtraStore.Add(certificate);
        }

        bool built = chain.Build(leaf);
        X509ChainStatusFlags flags = X509ChainStatusFlags.NoError;
        foreach (X509ChainStatus status in chain.ChainStatus)
        {
            flags |= status.Status;
        }

        var links = new List<ChainLink>();
        foreach (X509ChainElement element in chain.ChainElements)
        {
            X509Certificate2 certificate = element.Certificate;
            links.Add(new ChainLink(
                certificate.ExportCertificatePem(),
                CertificateInspection.Describe(certificate)));
        }

        bool success = built && flags == X509ChainStatusFlags.NoError && links.Count >= 2;
        return new ChainOutcome(success, customRoots is null && success, links, flags);
    }

    private static CertificateException MapChainFailure(X509ChainStatusFlags flags, int providedCount)
    {
        if ((flags & (X509ChainStatusFlags.NotTimeValid | X509ChainStatusFlags.NotTimeNested)) != 0)
        {
            return new CertificateException(
                CertificateError.CertificateExpired,
                "证书链中存在已过期或尚未生效的证书。");
        }

        if (flags.HasFlag(X509ChainStatusFlags.PartialChain) || providedCount <= 0)
        {
            return new CertificateException(
                CertificateError.ChainIncomplete,
                "证书链不完整：缺少中间证书，无法链接到根证书。");
        }

        if (flags.HasFlag(X509ChainStatusFlags.UntrustedRoot))
        {
            return new CertificateException(
                CertificateError.ChainUntrusted,
                "证书链不完整或不受信任：根证书不在系统信任库中，请提供包含根证书的完整证书链。");
        }

        return new CertificateException(
            CertificateError.ChainIncomplete,
            $"证书链校验失败：{flags}。请导入完整的证书链（叶子证书与中间证书）。");
    }

    private sealed record ChainLink(string Pem, CertificateSubjectInfo Info);

    private sealed record ChainOutcome(
        bool Success,
        bool TrustedByOs,
        IReadOnlyList<ChainLink> Links,
        X509ChainStatusFlags Flags);
}
