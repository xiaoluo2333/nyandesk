namespace NyanDesk.Core.Servers;

/// <summary>Failure categories for server-key login.</summary>
public enum ServerLoginError
{
    InvalidServerUrl,
    InvalidServerKey,
    IdentityUnavailable,
    StoreFailure,
    NotLoggedIn,
}

/// <summary>A server-key login request was rejected or could not be persisted.</summary>
public sealed class ServerLoginException : Exception
{
    public ServerLoginException(ServerLoginError error, string message)
        : base(message)
    {
        Error = error;
    }

    public ServerLoginException(ServerLoginError error, string message, Exception innerException)
        : base(message, innerException)
    {
        Error = error;
    }

    public ServerLoginError Error { get; }
}
