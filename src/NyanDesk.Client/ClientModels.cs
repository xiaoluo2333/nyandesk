using NyanDesk.Protocol;

namespace NyanDesk.Client;

/// <summary>Public health information returned by <c>GET /api/v1/health</c>.</summary>
public sealed record ServerHealth(
    string Product,
    string Version,
    string Protocol,
    DateTimeOffset ServerTimeUtc,
    DataPlaneHealth? DataPlane = null)
{
    /// <summary>Transport clients should use for the data plane today.</summary>
    public string DataPlaneTransport => DataPlane?.Transport ?? "websocket";

    /// <summary>Whether the server platform can terminate QUIC.</summary>
    public bool QuicSupported => DataPlane?.QuicSupported ?? false;
}

/// <summary>Data-plane capabilities advertised by the server.</summary>
/// <param name="Transport">Transport clients should use today.</param>
/// <param name="QuicSupported">Whether the platform QUIC stack is usable.</param>
/// <param name="QuicReason">MsQuic label, or why QUIC is unavailable.</param>
public sealed record DataPlaneHealth(string Transport, bool QuicSupported, string QuicReason);

/// <summary>Public certificate metadata returned by <c>GET /api/v1/certificate</c>.</summary>
public sealed record ServerCertificateInfo(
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

/// <summary>Result of a device registration.</summary>
public sealed record DeviceRegistration(
    string DeviceCode,
    string DeviceCodeDisplay,
    string Fingerprint,
    DateTimeOffset RegisteredAtUtc);

/// <summary>Short-lived server session returned by the server-key login.</summary>
public sealed record ServerSession(
    string Token,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset ServerTimeUtc,
    string ServerVersion)
{
    /// <summary>Returns whether the token is still usable at <paramref name="now"/>.</summary>
    public bool IsValidAt(DateTimeOffset now) => now < ExpiresAtUtc;
}

/// <summary>Client-side view of a remote session state (numbers match the server).</summary>
public enum RemoteSessionState
{
    /// <summary>Waiting for host approval.</summary>
    Pending = 0,

    /// <summary>Approved; peers may connect.</summary>
    Approved = 1,

    /// <summary>E2EE data channel active.</summary>
    Active = 2,

    /// <summary>Rejected by the host.</summary>
    Rejected = 3,

    /// <summary>Closed.</summary>
    Closed = 4,

    /// <summary>Expired.</summary>
    Expired = 5,
}

/// <summary>Connectivity candidate exchanged through signaling.</summary>
public sealed record IceCandidate(string Type, string Address, int Port, uint Priority, string? Foundation);

/// <summary>Session state returned by <c>GET /api/v1/sessions/{id}</c>.</summary>
public sealed record RemoteSession(
    string SessionId,
    string ControllerDeviceCode,
    string HostDeviceCode,
    string Permission,
    RemoteSessionState State,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    bool HostOnline,
    IReadOnlyList<IceCandidate> ControllerCandidates,
    IReadOnlyList<IceCandidate> HostCandidates);

/// <summary>Session created by <c>POST /api/v1/sessions</c>.</summary>
public sealed record SessionTicket(
    string SessionId,
    RemoteSessionState State,
    string Token,
    DateTimeOffset ExpiresAtUtc,
    bool HostOnline,
    DateTimeOffset ServerTimeUtc);

/// <summary>Result of host approval.</summary>
public sealed record SessionApproval(
    string SessionId,
    RemoteSessionState State,
    string? Token,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset ServerTimeUtc);

/// <summary>ICE information and short-lived relay credentials.</summary>
public sealed record SessionIceInfo(
    string SessionId,
    RemoteSessionState State,
    string? RelayUrl,
    string? RelayToken,
    DateTimeOffset? RelayTokenExpiresAtUtc,
    IReadOnlyList<IceCandidate> ControllerCandidates,
    IReadOnlyList<IceCandidate> HostCandidates);

/// <summary>Relay access token minted by <c>POST /api/v1/relay/token</c>.</summary>
public sealed record RelayTokenInfo(string Token, string? RelayUrl, DateTimeOffset ExpiresAtUtc);

/// <summary>Error returned by the server as <c>{"error":{"code":…}}</c>.</summary>
public sealed class ServerRequestException : Exception
{
    /// <summary>Creates an exception for a protocol error code.</summary>
    public ServerRequestException(
        ProtocolErrorCode code,
        string message,
        int httpStatusCode = 0,
        string? diagnosticId = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        HttpStatusCode = httpStatusCode;
        DiagnosticId = diagnosticId;
    }

    /// <summary>Protocol error code from Spec §17.14.</summary>
    public ProtocolErrorCode Code { get; }

    /// <summary>HTTP status code, or 0 when the failure happened before a response.</summary>
    public int HttpStatusCode { get; }

    /// <summary>Optional diagnostic identifier for support.</summary>
    public string? DiagnosticId { get; }
}
