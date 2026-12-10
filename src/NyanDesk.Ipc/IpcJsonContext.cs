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

/// <summary>Structured error payload.</summary>
public sealed record IpcErrorPayload(string Code, string Message);

/// <summary>Source-generated JSON metadata for IPC payloads.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(IdentityResultPayload))]
[JsonSerializable(typeof(ServerLoginRequestPayload))]
[JsonSerializable(typeof(ServerLoginStatePayload))]
[JsonSerializable(typeof(IpcErrorPayload))]
public partial class IpcJsonContext : JsonSerializerContext
{
}
