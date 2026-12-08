namespace NyanDesk.Desktop.Services;

/// <summary>Availability of the local NyanDesk service.</summary>
public enum ServiceStatus
{
    Unknown,
    Available,
    Unavailable,
}

/// <summary>Shared UI state for the desktop shell (UI thread only).</summary>
public sealed class AppState
{
    /// <summary>Raised when any observable state changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Last known service availability.</summary>
    public ServiceStatus ServiceStatus { get; private set; } = ServiceStatus.Unknown;

    /// <summary>Device code supplied through protocol activation, if valid.</summary>
    public string? PendingConnectCode { get; private set; }

    /// <summary>Last known display form of this device's code, if available.</summary>
    public string? DeviceCodeDisplay { get; private set; }

    public void SetServiceStatus(ServiceStatus status)
    {
        if (ServiceStatus == status)
        {
            return;
        }

        ServiceStatus = status;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetDeviceCodeDisplay(string? code)
    {
        if (string.Equals(DeviceCodeDisplay, code, StringComparison.Ordinal))
        {
            return;
        }

        DeviceCodeDisplay = code;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetPendingConnectCode(string? code)
    {
        PendingConnectCode = code;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearPendingConnectCode()
    {
        PendingConnectCode = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
