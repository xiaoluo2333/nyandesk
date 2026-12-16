namespace NyanDesk.Server.Storage;

/// <summary>
/// Chooses the persistence backend. PostgreSQL is used when a connection string
/// is configured; otherwise the server falls back to the JSON files described by
/// <see cref="ServerDataLayout"/> so a developer machine needs no database.
/// </summary>
public sealed record StorageOptions
{
    /// <summary>Environment variable holding a PostgreSQL connection string.</summary>
    public const string PostgresEnvironmentVariable = "NYANDESK_POSTGRES";

    /// <summary>Environment variable forcing <c>postgres</c> or <c>json</c>.</summary>
    public const string BackendEnvironmentVariable = "NYANDESK_STORAGE";

    /// <summary>Connection string, or <c>null</c> for JSON files.</summary>
    public string? PostgresConnectionString { get; init; }

    /// <summary>True when the PostgreSQL backend is selected.</summary>
    public bool UsesPostgres => !string.IsNullOrWhiteSpace(PostgresConnectionString);

    /// <summary>JSON file backend; the default.</summary>
    public static StorageOptions Json { get; } = new();

    /// <summary>Creates PostgreSQL options for <paramref name="connectionString"/>.</summary>
    public static StorageOptions Postgres(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new StorageOptions { PostgresConnectionString = connectionString.Trim() };
    }

    /// <summary>
    /// Resolves the backend from <c>NYANDESK_STORAGE</c> and
    /// <c>NYANDESK_POSTGRES</c>. Asking for <c>postgres</c> without a connection
    /// string fails fast instead of silently falling back.
    /// </summary>
    public static StorageOptions FromEnvironment()
    {
        string? backend = Environment.GetEnvironmentVariable(BackendEnvironmentVariable);
        string? connectionString = Environment.GetEnvironmentVariable(PostgresEnvironmentVariable);

        bool wantsPostgres = string.Equals(backend, "postgres", StringComparison.OrdinalIgnoreCase);
        bool wantsJson = string.Equals(backend, "json", StringComparison.OrdinalIgnoreCase);

        if (wantsJson)
        {
            return Json;
        }

        if (wantsPostgres && string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"{BackendEnvironmentVariable}=postgres requires {PostgresEnvironmentVariable} to be set.");
        }

        return string.IsNullOrWhiteSpace(connectionString) ? Json : Postgres(connectionString);
    }
}
