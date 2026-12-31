namespace NyanDesk.Server.Tls;

/// <summary>Sanitized metadata of the active server certificate (never includes keys).</summary>
public sealed record ServerTlsCertificateView(
    string ServerSubject,
    string ServerIssuer,
    string ServerFingerprint,
    string SerialNumber,
    DateTimeOffset NotBeforeUtc,
    DateTimeOffset NotAfterUtc,
    IReadOnlyList<string> DnsNames,
    IReadOnlyList<string> IpAddresses,
    IReadOnlyList<string> ChainFingerprints,
    bool ChainComplete,
    bool RootTrustedByOs);

/// <summary>Reserved ACME configuration exposed for documentation and future work.</summary>
public sealed record ServerAcmeReservedView(
    bool Enabled,
    string? Email,
    IReadOnlyList<string> Domains,
    string? DirectoryUrl,
    string? Challenge);

/// <summary>Browser trust guidance for the private CA used by the self-signed track.</summary>
public sealed record BrowserTrustGuideView(
    string CaDownloadPath,
    string? CaFingerprint);

/// <summary>Full TLS/port-80 settings and active certificate status.</summary>
public sealed record ServerTlsStatusView(
    string Mode,
    string Port80Policy,
    bool TlsActive,
    string CurrentHost,
    ServerTlsCertificateView? Certificate,
    bool SelfSignedAvailable,
    string? PrivateCaFingerprint,
    BrowserTrustGuideView BrowserTrust,
    ServerAcmeReservedView Acme,
    bool Port80Listening,
    DateTimeOffset? LastReloadAtUtc,
    string? LastError);

/// <summary>Result of a certificate mode/import change.</summary>
public sealed record ServerTlsActionResultView(
    ServerTlsStatusView Status,
    string Message,
    string? PreviousFingerprint,
    bool Reloaded);
