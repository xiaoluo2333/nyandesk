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

/// <summary>Full status document consumed by the web UI.</summary>
public sealed record HostStatusView(
    HostAppView App,
    HostServiceView Service,
    HostLoginView Login,
    HostHealthView? Health);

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

/// <summary>Source-generated JSON for the loopback bridge.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HostStatusView))]
[JsonSerializable(typeof(HostBootstrapView))]
[JsonSerializable(typeof(HostLogsView))]
[JsonSerializable(typeof(HostHealthView))]
[JsonSerializable(typeof(HostLoginView))]
[JsonSerializable(typeof(HostErrorEnvelope))]
[JsonSerializable(typeof(HostHealthRequest))]
[JsonSerializable(typeof(HostLoginRequest))]
[JsonSerializable(typeof(HostOpenExternalRequest))]
[JsonSerializable(typeof(HostOpenExternalView))]
public partial class HostBridgeJsonContext : JsonSerializerContext
{
}
