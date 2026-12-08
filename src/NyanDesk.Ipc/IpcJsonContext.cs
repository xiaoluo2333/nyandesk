using System.Text.Json.Serialization;

namespace NyanDesk.Ipc;

/// <summary>Public identity returned to the desktop client.</summary>
public sealed record IdentityResultPayload(
    string DeviceCode,
    string PublicKey,
    string Fingerprint,
    uint CollisionCounter);

/// <summary>Structured error payload.</summary>
public sealed record IpcErrorPayload(string Code, string Message);

/// <summary>Source-generated JSON metadata for IPC payloads.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(IdentityResultPayload))]
[JsonSerializable(typeof(IpcErrorPayload))]
public partial class IpcJsonContext : JsonSerializerContext
{
}
