using NyanDesk.Core.Devices;
using NyanDesk.Ipc;

namespace NyanDesk.Desktop.Services;

/// <summary>The local service could not be reached or returned no identity.</summary>
public sealed class ServiceUnavailableException : Exception
{
    public ServiceUnavailableException()
    {
    }

    public ServiceUnavailableException(string message)
        : base(message)
    {
    }

    public ServiceUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Reads the public device identity from the local service over IPC.</summary>
public sealed class ServiceIdentityClient
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Queries the service, throwing <see cref="ServiceUnavailableException"/> on failure.</summary>
    public async Task<DeviceIdentityInfo> GetIdentityAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(
                IpcConstants.ServicePipeName,
                ConnectTimeout,
                cancellationToken).ConfigureAwait(false);

            IdentityResultPayload payload = await client.GetIdentityAsync(cancellationToken).ConfigureAwait(false);
            DeviceCode code = DeviceCode.Parse(payload.DeviceCode);
            return new DeviceIdentityInfo(
                code.Value,
                code.ToDisplayString(),
                code.ToCompactString(),
                payload.PublicKey,
                payload.Fingerprint,
                payload.CollisionCounter);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException
            or IpcRemoteException or IpcProtocolException or FormatException)
        {
            throw new ServiceUnavailableException("The NyanDesk service is unavailable.", ex);
        }
    }
}
