using NyanDesk.Core.Devices;
using NyanDesk.Ipc;

namespace NyanDesk.Service;

/// <summary>Maps the Core device identity to the IPC contract.</summary>
public sealed class ServiceIpcHandler : IIpcRequestHandler
{
    private readonly DeviceIdentityService _identityService;

    public ServiceIpcHandler(DeviceIdentityService identityService)
    {
        ArgumentNullException.ThrowIfNull(identityService);
        _identityService = identityService;
    }

    /// <inheritdoc />
    public async ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken)
    {
        DeviceIdentityInfo info = await _identityService.GetOrCreateAsync(cancellationToken).ConfigureAwait(false);
        return new IdentityResultPayload(
            info.DeviceCodeCompact,
            info.PublicKeyBase64,
            info.FingerprintHex,
            info.CollisionCounter);
    }
}
