namespace NyanDesk.Ipc;

/// <summary>Stable error codes returned by the service over IPC.</summary>
public static class IpcErrorCodes
{
    /// <summary>Device identity could not be loaded or created.</summary>
    public const string IdentityUnavailable = "identity_unavailable";

    /// <summary>The request type is not supported by this service version.</summary>
    public const string UnsupportedMessage = "unsupported_message";

    /// <summary>The payload could not be parsed.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>Unexpected internal failure.</summary>
    public const string InternalError = "internal_error";
}
