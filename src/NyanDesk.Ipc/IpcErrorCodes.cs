namespace NyanDesk.Ipc;

/// <summary>Stable error codes returned by the service over IPC.</summary>
public static class IpcErrorCodes
{
    /// <summary>Device identity could not be loaded or created.</summary>
    public const string IdentityUnavailable = "identity_unavailable";

    /// <summary>The server URL is missing, malformed or uses a disallowed scheme.</summary>
    public const string ServerUrlInvalid = "server_url_invalid";

    /// <summary>The server key is missing or violates the key policy.</summary>
    public const string ServerKeyInvalid = "server_key_invalid";

    /// <summary>The server login state could not be loaded, saved or cleared.</summary>
    public const string ServerLoginUnavailable = "server_login_unavailable";

    /// <summary>The request type is not supported by this service version.</summary>
    public const string UnsupportedMessage = "unsupported_message";

    /// <summary>The payload could not be parsed.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>Unexpected internal failure.</summary>
    public const string InternalError = "internal_error";
}
