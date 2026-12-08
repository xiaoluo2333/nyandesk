namespace NyanDesk.Ipc;

/// <summary>Raised when the local service returns a structured error payload.</summary>
public sealed class IpcRemoteException : Exception
{
    public IpcRemoteException()
    {
    }

    public IpcRemoteException(string message)
        : base(message)
    {
    }

    public IpcRemoteException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public IpcRemoteException(string code, string message)
        : base(message) => Code = code;

    /// <summary>Stable error code from the service, safe for diagnostics.</summary>
    public string Code { get; } = string.Empty;
}
