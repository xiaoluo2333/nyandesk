using System.Reflection;
using Npgsql;

namespace NyanDesk.Server.Storage;

/// <summary>
/// Applies embedded <c>Storage/Migrations/*.sql</c> scripts in filename order.
/// Each script runs in its own transaction and its name is recorded in
/// <c>nd_schema_migrations</c>, so a restart never replays applied migrations.
/// A session-level advisory lock serializes concurrent server starts.
/// </summary>
public sealed class PostgresMigrator
{
    private const long AdvisoryLockKey = 0x4E59_414E_4445_534B;
    private const string ResourcePrefix = "migrations/";

    private const string EnsureMigrationsTableSql = """
        create table if not exists nd_schema_migrations (
            version text primary key,
            applied_at timestamptz not null default now()
        );
        """;

    private readonly NpgsqlDataSource _dataSource;
    private readonly ILogger<PostgresMigrator> _logger;

    /// <summary>Creates a migrator over <paramref name="dataSource"/>.</summary>
    public PostgresMigrator(NpgsqlDataSource dataSource, ILogger<PostgresMigrator> logger)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(logger);
        _dataSource = dataSource;
        _logger = logger;
    }

    /// <summary>Applies pending migrations and returns the versions that ran.</summary>
    public async Task<IReadOnlyList<string>> MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await _dataSource
            .OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (NpgsqlCommand lockCommand = connection.CreateCommand())
        {
            lockCommand.CommandText = "select pg_advisory_lock(@key);";
            lockCommand.Parameters.AddWithValue("key", AdvisoryLockKey);
            await lockCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await using (NpgsqlCommand create = connection.CreateCommand())
            {
                create.CommandText = EnsureMigrationsTableSql;
                await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var applied = new List<string>();
            foreach ((string version, string sql) in LoadScripts())
            {
                if (await IsAppliedAsync(connection, version, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                await using var transaction = await connection
                    .BeginTransactionAsync(cancellationToken)
                    .ConfigureAwait(false);

                await using (NpgsqlCommand command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = sql;
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await using (NpgsqlCommand record = connection.CreateCommand())
                {
                    record.Transaction = transaction;
                    record.CommandText = "insert into nd_schema_migrations (version) values (@version);";
                    record.Parameters.AddWithValue("version", version);
                    await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                applied.Add(version);
                _logger.LogInformation("Applied storage migration {Version}.", version);
            }

            return applied;
        }
        finally
        {
            await using NpgsqlCommand unlock = connection.CreateCommand();
            unlock.CommandText = "select pg_advisory_unlock(@key);";
            unlock.Parameters.AddWithValue("key", AdvisoryLockKey);
            await unlock.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task<bool> IsAppliedAsync(
        NpgsqlConnection connection,
        string version,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText = "select 1 from nd_schema_migrations where version = @version;";
        command.Parameters.AddWithValue("version", version);
        object? result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is not null;
    }

    private static List<(string Version, string Sql)> LoadScripts()
    {
        Assembly assembly = typeof(PostgresMigrator).Assembly;
        var scripts = new List<(string Version, string Sql)>();

        foreach (string name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
                !name.EndsWith(".sql", StringComparison.Ordinal))
            {
                continue;
            }

            using Stream stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Missing embedded migration {name}.");
            using var reader = new StreamReader(stream);
            string version = name[ResourcePrefix.Length..^".sql".Length];
            scripts.Add((version, reader.ReadToEnd()));
        }

        scripts.Sort(static (left, right) => string.CompareOrdinal(left.Version, right.Version));
        if (scripts.Count == 0)
        {
            throw new InvalidOperationException("No embedded storage migrations were found.");
        }

        return scripts;
    }
}
