namespace NyanDesk.Core.Servers;

/// <summary>Stores the single server login record for this machine.</summary>
public interface IServerLoginStateStore
{
    /// <summary>Loads the record, or <c>null</c> when no server is configured.</summary>
    Task<ServerLoginRecord?> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Persists the record atomically.</summary>
    Task SaveAsync(ServerLoginRecord record, CancellationToken cancellationToken = default);

    /// <summary>Removes the record; missing state is not an error.</summary>
    Task ClearAsync(CancellationToken cancellationToken = default);
}
