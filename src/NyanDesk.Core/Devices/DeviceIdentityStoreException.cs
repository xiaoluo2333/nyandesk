namespace NyanDesk.Core.Devices;

/// <summary>Raised when the stored device identity cannot be read or trusted.</summary>
public sealed class DeviceIdentityStoreException : Exception
{
    public DeviceIdentityStoreException()
    {
    }

    public DeviceIdentityStoreException(string message)
        : base(message)
    {
    }

    public DeviceIdentityStoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
