using System.Text.Json;

namespace NyanDesk.Ipc;

/// <summary>Serializes typed IPC payloads with the source-generated context.</summary>
public static class IpcPayloads
{
    /// <summary>Creates an identity result payload.</summary>
    public static byte[] CreateIdentity(IdentityResultPayload payload) =>
        JsonSerializer.SerializeToUtf8Bytes(payload, IpcJsonContext.Default.IdentityResultPayload);

    /// <summary>Creates a sanitized server login state payload.</summary>
    public static byte[] CreateServerLoginState(ServerLoginStatePayload payload) =>
        JsonSerializer.SerializeToUtf8Bytes(payload, IpcJsonContext.Default.ServerLoginStatePayload);

    /// <summary>Creates a server TLS management result payload.</summary>
    public static byte[] CreateServerTlsResult(ServerTlsResultPayload payload) =>
        JsonSerializer.SerializeToUtf8Bytes(payload, IpcJsonContext.Default.ServerTlsResultPayload);

    /// <summary>Creates an error payload.</summary>
    public static byte[] CreateError(string code, string message) =>
        JsonSerializer.SerializeToUtf8Bytes(new IpcErrorPayload(code, message), IpcJsonContext.Default.IpcErrorPayload);
}
