namespace NyanDesk.Ipc;

/// <summary>Handles authenticated requests on the service pipe.</summary>
public interface IIpcRequestHandler
{
    /// <summary>Returns the public device identity, or throws when it is unavailable.</summary>
    ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken);

    /// <summary>Returns the current sanitized server login state.</summary>
    ValueTask<ServerLoginStatePayload> GetServerLoginStateAsync(CancellationToken cancellationToken);

    /// <summary>Validates and persists a server-key login.</summary>
    ValueTask<ServerLoginStatePayload> ServerKeyLoginAsync(
        ServerLoginRequestPayload request,
        CancellationToken cancellationToken);

    /// <summary>Removes the stored server key.</summary>
    ValueTask<ServerLoginStatePayload> ServerLogoutAsync(CancellationToken cancellationToken);

    /// <summary>Executes a server TLS management operation with the stored server credential.</summary>
    ValueTask<ServerTlsResultPayload> ServerTlsAsync(
        ServerTlsRequestPayload request,
        CancellationToken cancellationToken);
}
