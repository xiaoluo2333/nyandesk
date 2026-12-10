using NyanDesk.Core.Servers;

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

    /// <summary>Last known display form of this device's 9-digit code, if available.</summary>
    public string? DeviceCodeDisplay { get; private set; }

    /// <summary>Sanitized server login state, if it has been loaded.</summary>
    public ServerLoginState? ServerLogin { get; private set; }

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

    public void SetServerLogin(ServerLoginState? state)
    {
        if (Equals(ServerLogin, state))
        {
            return;
        }

        ServerLogin = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
