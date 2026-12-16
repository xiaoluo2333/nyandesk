using Npgsql;
using NpgsqlTypes;

namespace NyanDesk.Server.Storage;

/// <summary>PostgreSQL audit sink used by sessions and the relay.</summary>
public sealed class PostgresAuditStore : IAuditStore
{
    private const string InsertSql = """
        insert into nd_audit_events (occurred_at, kind, session_id, device_code, detail)
        values (@occurred_at, @kind, @session_id, @device_code, @detail);
        """;

    private const string SelectSql = """
        select occurred_at, kind, session_id, device_code, detail
        from nd_audit_events
        order by id desc
        limit @limit;
        """;

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Creates a store over <paramref name="dataSource"/>.</summary>
    public PostgresAuditStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        await using NpgsqlCommand command = _dataSource.CreateCommand(InsertSql);
        command.Parameters.Add(new NpgsqlParameter("occurred_at", NpgsqlDbType.TimestampTz)
        {
            Value = auditEvent.OccurredAtUtc.UtcDateTime,
        });
        command.Parameters.AddWithValue("kind", auditEvent.Kind);
        command.Parameters.Add(new NpgsqlParameter("session_id", NpgsqlDbType.Text)
        {
            Value = (object?)auditEvent.SessionId ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("device_code", NpgsqlDbType.Text)
        {
            Value = (object?)auditEvent.DeviceCode ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("detail", NpgsqlDbType.Text)
        {
            Value = (object?)auditEvent.Detail ?? DBNull.Value,
        });

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditEvent>> ReadRecentAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        await using NpgsqlCommand command = _dataSource.CreateCommand(SelectSql);
        command.Parameters.Add(new NpgsqlParameter("limit", NpgsqlDbType.Integer) { Value = limit });

        var events = new List<AuditEvent>();
        await using NpgsqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(new AuditEvent(
                reader.GetString(1),
                new DateTimeOffset(reader.GetDateTime(0).ToUniversalTime()),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return events;
    }
}
