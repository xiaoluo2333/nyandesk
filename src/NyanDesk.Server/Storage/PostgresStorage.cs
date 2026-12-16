using Npgsql;

namespace NyanDesk.Server.Storage;

/// <summary>
/// Owns the pooled <see cref="NpgsqlDataSource"/> shared by the PostgreSQL stores
/// and the migrator. Registered as a singleton so the pool is disposed with the host.
/// </summary>
public sealed class PostgresStorage : IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Creates the pooled data source for <paramref name="connectionString"/>.</summary>
    public PostgresStorage(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    /// <summary>Pooled data source used by every PostgreSQL store.</summary>
    public NpgsqlDataSource DataSource => _dataSource;

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();
}
