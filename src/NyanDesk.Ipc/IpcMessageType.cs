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

    /// <summary>Request the current server login state.</summary>
    GetServerLoginState = 0x20,

    /// <summary>Server login state response (JSON payload).</summary>
    ServerLoginState = 0x21,

    /// <summary>Log in with a server URL and server key (JSON payload).</summary>
    ServerKeyLogin = 0x22,

    /// <summary>Remove the stored server key.</summary>
    ServerLogout = 0x23,

    /// <summary>Server TLS management request (JSON payload, authenticated local pipe).</summary>
    ServerTlsRequest = 0x30,

    /// <summary>Server TLS management result (JSON payload).</summary>
    ServerTlsResult = 0x31,

    /// <summary>Error response (JSON payload).</summary>
    Error = 0x7F,
}
