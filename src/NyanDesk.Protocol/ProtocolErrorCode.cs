namespace NyanDesk.Protocol;

/// <summary>Error codes from Spec §17.14.</summary>
public enum ProtocolErrorCode
{
    /// <summary>No error. Never sent on the wire.</summary>
    None = 0,

    /// <summary>Invalid device code or verification code.</summary>
    InvalidCode = 1001,

    /// <summary>Temporary verification code expired.</summary>
    CodeExpired = 1002,

    /// <summary>Too many attempts.</summary>
    RateLimited = 1003,

    /// <summary>Target device is offline.</summary>
    DeviceOffline = 1004,

    /// <summary>Approval denied or insufficient permission.</summary>
    PermissionDenied = 1005,

    /// <summary>No common codec.</summary>
    UnsupportedCodec = 1006,

    /// <summary>Capture failed.</summary>
    CaptureFailed = 1007,

    /// <summary>Secure desktop control not authorized.</summary>
    SecureDesktopDenied = 1008,

    /// <summary>Relay at capacity.</summary>
    RelayFull = 1009,

    /// <summary>Incompatible protocol version.</summary>
    VersionMismatch = 1010,

    /// <summary>Replay or sequence anomaly detected.</summary>
    ReplayDetected = 1011,

    /// <summary>Authentication failed.</summary>
    AuthFailed = 1012,

    /// <summary>Session timed out.</summary>
    SessionTimeout = 1013,

    /// <summary>File rejected.</summary>
    FileRejected = 1014,

    /// <summary>Clipboard payload too large.</summary>
    ClipboardTooLarge = 1015,

    /// <summary>Internal server error.</summary>
    Internal = 1016,

    /// <summary>Host has no usable display.</summary>
    NoDisplay = 1017,
}

/// <summary>Exception carrying a protocol error code.</summary>
public sealed class ProtocolException : Exception
{
    /// <summary>Creates an exception for <paramref name="code"/>.</summary>
    public ProtocolException(ProtocolErrorCode code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>Machine-readable error code.</summary>
    public ProtocolErrorCode Code { get; }

    /// <summary>Numeric code used on the wire.</summary>
    public int NumericCode => (int)Code;
}
