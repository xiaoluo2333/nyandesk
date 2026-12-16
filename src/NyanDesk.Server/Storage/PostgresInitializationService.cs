namespace NyanDesk.Server.Storage;

/// <summary>
/// Applies pending PostgreSQL migrations before the server starts listening, so
/// the first request never observes a half-created schema.
/// </summary>
public sealed class PostgresInitializationService : IHostedService
{
    private readonly PostgresMigrator _migrator;
    private readonly ILogger<PostgresInitializationService> _logger;

    /// <summary>Creates the startup task.</summary>
    public PostgresInitializationService(
        PostgresMigrator migrator,
        ILogger<PostgresInitializationService> logger)
    {
        ArgumentNullException.ThrowIfNull(migrator);
        ArgumentNullException.ThrowIfNull(logger);
        _migrator = migrator;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<string> applied = await _migrator.MigrateAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation(
            "PostgreSQL storage ready; {Count} migration(s) applied.",
            applied.Count);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
