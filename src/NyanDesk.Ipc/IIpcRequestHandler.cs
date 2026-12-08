namespace NyanDesk.Ipc;

/// <summary>Handles authenticated requests on the service pipe.</summary>
public interface IIpcRequestHandler
{
    /// <summary>Returns the public device identity, or throws when it is unavailable.</summary>
    ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken);
}
