namespace NyanDesk.Core.Certificates;

/// <summary>Stable error codes surfaced by certificate operations.</summary>
public enum CertificateError
{
    None,
    AlreadyExists,
    NotFound,
    InvalidPem,
    InvalidPfx,
    WrongPassword,
    NoCertificateAuthority,
    NotCertificateAuthority,
    CertificateExpired,
    CertificateNotYetValid,
    LeafNotIssuedByAuthority,
    KeyMismatch,
    MissingPrivateKey,
    InvalidRequest,
    StoreFailure,
    SystemTrustUnavailable,
    NotServerCertificate,
    ChainIncomplete,
    ChainUntrusted,
    HostMismatch,
}

/// <summary>Certificate track selected for the server TLS listeners.</summary>
public enum ServerCertificateKind
{
    /// <summary>Local private CA certificate used by private links (default).</summary>
    SelfSigned,
    PublicIp,
    PublicDomain,
}

/// <summary>User-visible certificate error with a stable code and safe message.</summary>
public sealed class CertificateException : Exception
{
    /// <summary>Creates an error with a stable code.</summary>
    public CertificateException(CertificateError error, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Error = error;
    }

    /// <summary>Stable error code.</summary>
    public CertificateError Error { get; }
}

/// <summary>Inspected public fields of a certificate (never includes private material).</summary>
public sealed record CertificateSubjectInfo(
    string Subject,
    string Issuer,
    string SerialNumber,
    string Sha256Fingerprint,
    DateTimeOffset NotBeforeUtc,
    DateTimeOffset NotAfterUtc,
    bool IsCertificateAuthority,
    IReadOnlyList<string> DnsNames,
    IReadOnlyList<string> IpAddresses,
    string KeyAlgorithm);

/// <summary>Sanitized certificate state exposed to the settings UI and CLI.</summary>
public sealed record CertificateStatusInfo(
    CertificateSubjectInfo Authority,
    CertificateSubjectInfo Server);

/// <summary>PEM-encoded certificate material produced by the local CA.</summary>
public sealed record CertificateMaterial(
    string AuthorityCertificatePem,
    string? AuthorityPrivateKeyPem,
    string ServerCertificatePem,
    string ServerPrivateKeyPem,
    CertificateStatusInfo Status);

/// <summary>Options for generating a local self-signed CA and server certificate.</summary>
public sealed record CertificateGenerationOptions
{
    /// <summary>Optional DNS hostnames added to the server certificate SAN.</summary>
    public IReadOnlyList<string> HostNames { get; init; } = [];

    /// <summary>Optional IP addresses added to the server certificate SAN.</summary>
    public IReadOnlyList<string> IpAddresses { get; init; } = [];

    /// <summary>Include localhost, the machine name, loopback and local interface addresses.</summary>
    public bool IncludeLocalAddresses { get; init; } = true;

    /// <summary>Server certificate lifetime in days (Spec §26.8 default 90).</summary>
    public int LeafValidityDays { get; init; } = 90;

    /// <summary>CA certificate lifetime in years (Spec §26.8 default 10).</summary>
    public int AuthorityValidityYears { get; init; } = 10;

    /// <summary>Force generation even when a certificate bundle already exists.</summary>
    public bool Rotate { get; init; }
}

/// <summary>Result of importing or generating a server certificate bundle.</summary>
public sealed record ServerCertificateOperationResult(
    CertificateStatusInfo Status,
    string? PreviousAuthorityFingerprint,
    bool Rotated,
    string AuthorityCertificatePath,
    string ServerCertificatePath,
    string ServerPrivateKeyPath,
    string AuthorityDownloadPath);

/// <summary>Import request for a publicly trusted server certificate (IP or domain).</summary>
public sealed record PublicCertificateImportRequest(
    ServerCertificateKind Kind,
    string ExpectedHost,
    string? ChainPem = null,
    string? PrivateKeyPem = null,
    byte[]? Pfx = null,
    string? PfxPassword = null);

/// <summary>Validated public certificate bundle ready to persist for hot reload.</summary>
public sealed record PublicCertificateMaterial(
    string FullChainPem,
    string PrivateKeyPem,
    CertificateSubjectInfo Server,
    IReadOnlyList<CertificateSubjectInfo> Chain,
    bool RootTrustedByOs,
    ServerCertificateKind Kind);

/// <summary>Result of importing a CA into the client trust store.</summary>
public sealed record TrustImportResult(
    CertificateSubjectInfo Authority,
    string? PreviousAuthorityFingerprint,
    bool Replaced,
    string? LeafFingerprint,
    string Source);

/// <summary>Sanitized view of client certificate state.</summary>
public sealed record ClientCertificateState(
    CertificateSubjectInfo? TrustedAuthority,
    DateTimeOffset? TrustedAtUtc,
    string? TrustedSource,
    CertificateStatusInfo? GeneratedBundle,
    string TrustStorePath,
    string GeneratedDirectory,
    string ExportDirectory);

/// <summary>Exported CA certificate copy.</summary>
public sealed record TrustedCertificateExport(
    string Path,
    string Pem,
    string Fingerprint,
    string Source);

/// <summary>Result of installing/removing a CA in the operating system trust store.</summary>
public sealed record SystemTrustResult(
    bool Installed,
    bool RequiresElevation,
    string Platform,
    string Scope,
    string? Method,
    string? Message,
    IReadOnlyList<string> Commands,
    string? TargetPath);
