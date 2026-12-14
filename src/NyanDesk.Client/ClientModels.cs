using NyanDesk.Protocol;

namespace NyanDesk.Client;

/// <summary>Public health information returned by <c>GET /api/v1/health</c>.</summary>
public sealed record ServerHealth(
    string Product,
    string Version,
    string Protocol,
    DateTimeOffset ServerTimeUtc);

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
