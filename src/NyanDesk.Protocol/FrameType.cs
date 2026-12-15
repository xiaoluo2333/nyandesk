namespace NyanDesk.Protocol;

/// <summary>Frame types from Spec §17.4. Unknown values must be answered with <c>ERROR</c>.</summary>
public enum FrameType : byte
{
    /// <summary>Version, capability and nonce exchange.</summary>
    Hello = 0x01,

    /// <summary>Authentication proof.</summary>
    Auth = 0x02,

    /// <summary>Authentication accepted.</summary>
    AuthOk = 0x03,

    /// <summary>Authentication rejected (uniform, no detail).</summary>
    AuthFail = 0x04,

    /// <summary>Capability list.</summary>
    Caps = 0x05,

    /// <summary>Monitor list.</summary>
    Monitors = 0x06,

    /// <summary>Monitor selection.</summary>
    SelectMonitor = 0x07,

    /// <summary>Quality/bitrate/frame-rate request.</summary>
    Quality = 0x08,

    /// <summary>Keyframe request.</summary>
    KeyframeRequest = 0x09,

    /// <summary>Video frame fragment.</summary>
    Video = 0x10,

    /// <summary>Audio frame fragment.</summary>
    Audio = 0x11,

    /// <summary>Cursor shape or position.</summary>
    Cursor = 0x12,

    /// <summary>Input event.</summary>
    Input = 0x13,

    /// <summary>Clipboard metadata.</summary>
    ClipboardOffer = 0x20,

    /// <summary>Clipboard content.</summary>
    ClipboardData = 0x21,

    /// <summary>Clipboard acknowledgement.</summary>
    ClipboardAck = 0x22,

    /// <summary>File offer.</summary>
    FileOffer = 0x30,

    /// <summary>File accept/reject.</summary>
    FileAccept = 0x31,

    /// <summary>File chunk.</summary>
    FileChunk = 0x32,

    /// <summary>File transfer completed.</summary>
    FileDone = 0x33,

    /// <summary>File transfer cancelled.</summary>
    FileCancel = 0x34,

    /// <summary>Permission request.</summary>
    PermissionRequest = 0x40,

    /// <summary>Permission result.</summary>
    PermissionResult = 0x41,

    /// <summary>Receive statistics.</summary>
    Stats = 0x50,

    /// <summary>Heartbeat.</summary>
    Ping = 0x51,

    /// <summary>Heartbeat response.</summary>
    Pong = 0x52,

    /// <summary>Graceful disconnect.</summary>
    Disconnect = 0x60,

    /// <summary>ND-HS/2 key update carried on the reliable control stream (M3 extension).</summary>
    Rekey = 0x61,

    /// <summary>Control-plane signaling envelope routed to a session peer (M3 extension).</summary>
    Signal = 0x62,

    /// <summary>Error frame.</summary>
    Error = 0x7F,
}
