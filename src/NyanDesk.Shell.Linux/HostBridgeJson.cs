using System.Text.Json.Serialization;

namespace NyanDesk.Shell.Linux;

/// <summary>Injected <c>window.__NYANDESK_HOST__</c> bootstrap document.</summary>
public sealed record HostBootstrapView(
    string Mode,
    string Token,
    string Version,
    string UiVersion,
    string ApiBase);

/// <summary>App block of <c>GET /host/api/status</c>.</summary>
public sealed record HostAppView(
    string Version,
    string Platform,
    string UiVersion,
    string DataDirectory,
    string SocketPath,
    string WebRoot,
    string HostName,
    bool Debug);

/// <summary>Recent lines of the host log file read by the settings log tab.</summary>
public sealed record HostLogsView(
    bool Available,
    string Path,
    int Count,
    IReadOnlyList<string> Lines,
    bool Debug);

/// <summary>Public device identity, mirrored from the IPC identity payload.</summary>
public sealed record HostDeviceView(
    string DeviceCode,
    string DeviceCodeDisplay,
    string Fingerprint,
    uint CollisionCounter);

/// <summary>Local service reachability and identity.</summary>
public sealed record HostServiceView(bool Connected, string? Error, HostDeviceView? Identity);

/// <summary>Sanitized server login state; the key itself never leaves the service.</summary>
public sealed record HostLoginView(
    bool LoggedIn,
    string? ServerUrl,
    string? KeyMasked,
    string? KeyFingerprint,
    DateTimeOffset? UpdatedAtUtc);

/// <summary>Server health probe result.</summary>
public sealed record HostHealthView(
    string Url,
    bool Reachable,
    string? Product,
    string? Version,
    string? Protocol,
    DateTimeOffset? ServerTimeUtc,
    string? DataPlaneTransport,
    bool? QuicSupported,
    string? QuicReason,
    string? Error);

/// <summary>One display output in the unified capture layout.</summary>
public sealed record HostDisplayView(
    uint Index,
    string OutputName,
    string AdapterName,
    int Width,
    int Height,
    int Left,
    int Top,
    bool Primary,
    bool Virtual);

/// <summary>Probe result of one capture source (including unavailable platform sources).</summary>
public sealed record HostCaptureSourceView(
    string Kind,
    string SourceId,
    string Label,
    bool Available,
    string Reason,
    string ReasonText,
    string? Detail,
    int DisplayCount,
    IReadOnlyList<HostDisplayView> Displays,
    bool WindowsVerificationPending);

/// <summary>Probe result of one input injection backend.</summary>
public sealed record HostInputBackendView(
    string Kind,
    string BackendId,
    string Label,
    bool Available,
    string Reason,
    string ReasonText,
    string? Detail,
    bool WindowsVerificationPending);

/// <summary>Input backend selection and reasons.</summary>
public sealed record HostInputView(
    bool Available,
    string Label,
    string? ReasonCode,
    string? ReasonText,
    HostInputBackendView? Selected,
    IReadOnlyList<HostInputBackendView> Backends,
    bool WindowsVerificationPending);

/// <summary>Optional driver adapter status; drivers are never bundled with the installer.</summary>
public sealed record HostDriverAdapterView(
    string AdapterId,
    string Kind,
    string DisplayName,
    string State,
    string? Detail,
    bool BundledInInstaller,
    bool RequiresUserInstall,
    string LicensePolicy);

/// <summary>Aggregated optional driver policy and probes.</summary>
public sealed record HostDriversView(
    bool BundledInInstaller,
    bool RequiresUserInstall,
    string LicensePolicy,
    IReadOnlyList<HostDriverAdapterView> Adapters);

/// <summary>Startup capture/input availability and no-display degradation state.</summary>
public sealed record HostCaptureView(
    string State,
    string Label,
    string? ReasonCode,
    string? ReasonText,
    HostCaptureSourceView? Selected,
    IReadOnlyList<HostCaptureSourceView> Sources,
    int PhysicalDisplayCount,
    IReadOnlyList<HostDisplayView> Displays,
    HostInputView Input,
    HostDriversView Drivers,
    bool WindowsVerificationPending);

/// <summary>Full status document consumed by the web UI.</summary>
public sealed record HostStatusView(
    HostAppView App,
    HostServiceView Service,
    HostLoginView Login,
    HostHealthView? Health,
    HostCaptureView Capture);

/// <summary>Structured error shared by every bridge endpoint.</summary>
public sealed record HostErrorView(string Code, string Message);

/// <summary>Error envelope: <c>{"error":{"code":"…","message":"…"}}</c>.</summary>
public sealed record HostErrorEnvelope(HostErrorView Error);

/// <summary>Request body of <c>POST /host/api/server/health</c>.</summary>
public sealed record HostHealthRequest(string? Url);

/// <summary>Request body of <c>POST /host/api/login</c>.</summary>
public sealed record HostLoginRequest(string? Url, string? ServerKey);

/// <summary>Request body of <c>POST /host/api/open-external</c>.</summary>
public sealed record HostOpenExternalRequest(string? Url);

/// <summary>Result of <c>POST /host/api/open-external</c>.</summary>
public sealed record HostOpenExternalView(bool Opened);

/// <summary>Sanitized public certificate fields shown in the settings certificate tab.</summary>
public sealed record HostCertificateInfoView(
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

/// <summary>Paths and fingerprints of the locally generated certificate bundle.</summary>
public sealed record HostCertificateBundleView(
    string AuthorityCertificatePath,
    string AuthorityKeyPath,
    string ServerCertificatePath,
    string ServerPrivateKeyPath,
    string AuthorityFingerprint,
    string ServerFingerprint,
    string Subject,
    string Sans);

/// <summary>Client certificate state (trusted CA and generated bundle).</summary>
public sealed record HostCertificateStateView(
    bool HasTrustedAuthority,
    HostCertificateInfoView? TrustedAuthority,
    DateTimeOffset? TrustedAtUtc,
    string? TrustedSource,
    bool HasGeneratedBundle,
    HostCertificateBundleView? GeneratedBundle,
    string TrustStorePath,
    string GeneratedDirectory,
    string ExportDirectory,
    string Platform,
    bool WindowsVerificationPending);

/// <summary>Request body of <c>POST /host/api/certificate/generate</c>.</summary>
public sealed record HostCertificateGenerateRequest(string? Hostname, bool? Rotate);

/// <summary>Request body of <c>POST /host/api/certificate/import</c>.</summary>
public sealed record HostCertificateImportRequest(string? FileName, string? ContentBase64, string? Password);

/// <summary>Result of a certificate generate/import action.</summary>
public sealed record HostCertificateActionResultView(
    HostCertificateStateView State,
    string Message,
    string? PreviousFingerprint,
    bool Replaced);

/// <summary>Request body of <c>POST /host/api/certificate/export</c>.</summary>
public sealed record HostCertificateExportRequest(string? OutPath);

/// <summary>Result of exporting the CA certificate.</summary>
public sealed record HostCertificateExportView(
    string Path,
    string Fingerprint,
    string Source,
    string Pem,
    string Message);

/// <summary>Request body of <c>POST /host/api/certificate/probe</c>.</summary>
public sealed record HostCertificateProbeRequest(string? Url);

/// <summary>Server certificate metadata returned by the probe.</summary>
public sealed record HostServerCertificateView(
    string CaFingerprint,
    string CaSubject,
    string ServerFingerprint,
    string ServerSubject,
    string ServerIssuer,
    DateTimeOffset ServerNotBeforeUtc,
    DateTimeOffset ServerNotAfterUtc,
    string SerialNumber,
    IReadOnlyList<string> DnsNames,
    IReadOnlyList<string> IpAddresses,
    string CaDownloadPath);

/// <summary>Result of probing a server's TLS certificate through the trusted CA.</summary>
public sealed record HostCertificateProbeView(
    string Url,
    bool Reachable,
    bool Trusted,
    bool CaMatches,
    HostServerCertificateView? ServerCertificate,
    HostCertificateInfoView? PresentedCertificate,
    string? TrustedCaFingerprint,
    string? ServerCaFingerprint,
    string? Error);

/// <summary>Result of installing the CA into the system trust store.</summary>
public sealed record HostTrustInstallView(
    bool Installed,
    bool RequiresElevation,
    string Platform,
    string Scope,
    string? Method,
    string? Message,
    IReadOnlyList<string> Commands,
    string? TargetPath);

/// <summary>Source-generated JSON for the loopback bridge.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HostStatusView))]
[JsonSerializable(typeof(HostCaptureView))]
[JsonSerializable(typeof(HostBootstrapView))]
[JsonSerializable(typeof(HostLogsView))]
[JsonSerializable(typeof(HostHealthView))]
[JsonSerializable(typeof(HostLoginView))]
[JsonSerializable(typeof(HostErrorEnvelope))]
[JsonSerializable(typeof(HostHealthRequest))]
[JsonSerializable(typeof(HostLoginRequest))]
[JsonSerializable(typeof(HostOpenExternalRequest))]
[JsonSerializable(typeof(HostOpenExternalView))]
[JsonSerializable(typeof(HostCertificateStateView))]
[JsonSerializable(typeof(HostCertificateGenerateRequest))]
[JsonSerializable(typeof(HostCertificateImportRequest))]
[JsonSerializable(typeof(HostCertificateActionResultView))]
[JsonSerializable(typeof(HostCertificateExportRequest))]
[JsonSerializable(typeof(HostCertificateExportView))]
[JsonSerializable(typeof(HostCertificateProbeRequest))]
[JsonSerializable(typeof(HostCertificateProbeView))]
[JsonSerializable(typeof(HostTrustInstallView))]
public partial class HostBridgeJsonContext : JsonSerializerContext
{
}
