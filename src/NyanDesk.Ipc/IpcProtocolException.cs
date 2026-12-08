namespace NyanDesk.Ipc;

/// <summary>Categories of local protocol violations. Values are safe to log.</summary>
public enum IpcProtocolError
{
    /// <summary>Frame magic did not match "ND".</summary>
    BadMagic,

    /// <summary>Frame version is not supported.</summary>
    UnsupportedVersion,

    /// <summary>Declared payload exceeds <see cref="IpcConstants.MaxPayloadSize"/>.</summary>
    PayloadTooLarge,

    /// <summary>The stream ended in the middle of a frame.</summary>
    Truncated,

    /// <summary>HMAC verification failed.</summary>
    AuthenticationFailed,

    /// <summary>Handshake message had an unexpected type or payload.</summary>
    InvalidHandshake,

    /// <summary>The peer returned a message type that does not match the request.</summary>
    UnexpectedResponse,
}

/// <summary>Raised when the local IPC peer violates the protocol.</summary>
public sealed class IpcProtocolException : Exception
{
    public IpcProtocolException()
    {
    }

    public IpcProtocolException(string message)
        : base(message)
    {
    }

    public IpcProtocolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public IpcProtocolException(IpcProtocolError error, string message)
        : base(message) => Error = error;

    public IpcProtocolException(IpcProtocolError error, string message, Exception innerException)
        : base(message, innerException) => Error = error;

    /// <summary>Protocol error category.</summary>
    public IpcProtocolError Error { get; }
}
