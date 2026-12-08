namespace NyanDesk.Ipc;

/// <summary>Message types carried on the local service pipe.</summary>
public enum IpcMessageType : byte
{
    /// <summary>Client nonce (handshake, unauthenticated).</summary>
    Hello = 0x01,

    /// <summary>Server nonce (handshake, unauthenticated).</summary>
    HelloAck = 0x02,

    /// <summary>Request the public device identity.</summary>
    GetIdentity = 0x10,

    /// <summary>Identity response (JSON payload).</summary>
    IdentityResult = 0x11,

    /// <summary>Liveness request.</summary>
    Ping = 0x12,

    /// <summary>Liveness response.</summary>
    Pong = 0x13,

    /// <summary>Error response (JSON payload).</summary>
    Error = 0x7F,
}
