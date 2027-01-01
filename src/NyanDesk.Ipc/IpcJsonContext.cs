using System.Text.Json.Serialization;

namespace NyanDesk.Ipc;

/// <summary>Public identity returned to the desktop client.</summary>
public sealed record IdentityResultPayload(
    string DeviceCode,
    string PublicKey,
    string Fingerprint,
    uint CollisionCounter);

/// <summary>Server-key login request sent to the service.</summary>
public sealed record ServerLoginRequestPayload(string ServerUrl, string ServerKey);

/// <summary>Sanitized server login state returned to the desktop client.</summary>
public sealed record ServerLoginStatePayload(
    bool IsLoggedIn,
    string? ServerUrl,
    string? ServerHost,
    string? KeyMasked,
    string? KeyFingerprint,
    DateTimeOffset? LoggedInAtUtc,
    string DeviceFingerprint);

/// <summary>Server TLS management request sent to the service (never includes the server key).</summary>
public sealed record ServerTlsRequestPayload(
    string Operation,
    string? Mode = null,
    string? FileName = null,
    string? ContentBase64 = null,
    string? PrivateKeyFileName = null,
    string? PrivateKeyContentBase64 = null,
    string? Password = null,
    string? Policy = null);

/// <summary>Sanitized server TLS management response returned by the service.</summary>
public sealed record ServerTlsResultPayload(
    bool Success,
    int StatusCode,
    string Body,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>Structured error payload.</summary>
public sealed record IpcErrorPayload(string Code, string Message);

/// <summary>Source-generated JSON metadata for IPC payloads.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(IdentityResultPayload))]
[JsonSerializable(typeof(ServerLoginRequestPayload))]
[JsonSerializable(typeof(ServerLoginStatePayload))]
[JsonSerializable(typeof(ServerTlsRequestPayload))]
[JsonSerializable(typeof(ServerTlsResultPayload))]
[JsonSerializable(typeof(IpcErrorPayload))]
public partial class IpcJsonContext : JsonSerializerContext
{
}
