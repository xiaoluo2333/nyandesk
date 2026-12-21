using System.Security.Cryptography;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Devices;
using Npgsql;
using NpgsqlTypes;

namespace NyanDesk.Server.Storage;

/// <summary>
/// PostgreSQL implementation of <see cref="IDeviceStore"/>. Every statement is
/// parameterized; the device code is the primary key so concurrent registrations
/// cannot create duplicates.
/// </summary>
public sealed class PostgresDeviceStore : IDeviceStore
{
    private const string InsertSql = """
        insert into nd_devices (
            device_code, public_key, fingerprint, collision_counter,
            device_name, platform, registered_at)
        values (
            @device_code, @public_key, @fingerprint, @collision_counter,
            @device_name, @platform, @registered_at)
        on conflict (device_code) do nothing;
        """;

    private const string SelectSql = """
        select device_code, public_key, fingerprint, collision_counter,
               device_name, platform, registered_at
        from nd_devices
        where device_code = @device_code;
        """;

    private const string ListSql = """
        select device_code, public_key, fingerprint, collision_counter,
               device_name, platform, registered_at
        from nd_devices
        order by device_code;
        """;

    private readonly NpgsqlDataSource _dataSource;
    private readonly ILogger<PostgresDeviceStore> _logger;

    /// <summary>Creates a store over <paramref name="dataSource"/>.</summary>
    public PostgresDeviceStore(NpgsqlDataSource dataSource, ILogger<PostgresDeviceStore> logger)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(logger);
        _dataSource = dataSource;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<DeviceRecord?> FindAsync(
        string deviceCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceCode);

        await using NpgsqlCommand command = _dataSource.CreateCommand(SelectSql);
        command.Parameters.AddWithValue("device_code", deviceCode);

        await using NpgsqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRecord(reader) : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeviceRecord>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using NpgsqlCommand command = _dataSource.CreateCommand(ListSql);
        await using NpgsqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        var records = new List<DeviceRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            records.Add(ReadRecord(reader));
        }

        return records;
    }

    /// <inheritdoc />
    public async Task<DeviceRegistrationResult> RegisterAsync(
        ReadOnlyMemory<byte> publicKey,
        uint collisionCounter,
        string deviceName,
        string platform,
        CancellationToken cancellationToken = default)
    {
        if (publicKey.Length != DeviceIdentity.PublicKeySize)
        {
            throw new ArgumentException("The public key must be 32 bytes.", nameof(publicKey));
        }

        string encodedKey = Base64Url.Encode(publicKey.Span);
        string compactCode = DeviceCode.Derive(publicKey.Span, collisionCounter).ToCompactString();
        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(publicKey.Span));

        // PostgreSQL timestamptz keeps microseconds, so truncate before returning
        // the created record; readers then observe exactly what was stored.
        DateTimeOffset now = TruncateToMicroseconds(DateTimeOffset.UtcNow);

        await using NpgsqlCommand insert = _dataSource.CreateCommand(InsertSql);
        insert.Parameters.AddWithValue("device_code", compactCode);
        insert.Parameters.AddWithValue("public_key", encodedKey);
        insert.Parameters.AddWithValue("fingerprint", fingerprint);
        insert.Parameters.Add(new NpgsqlParameter("collision_counter", NpgsqlDbType.Bigint)
        {
            Value = (long)collisionCounter,
        });
        insert.Parameters.AddWithValue("device_name", deviceName);
        insert.Parameters.AddWithValue("platform", platform);
        insert.Parameters.Add(new NpgsqlParameter("registered_at", NpgsqlDbType.TimestampTz)
        {
            Value = now.UtcDateTime,
        });

        int inserted = await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (inserted == 1)
        {
            _logger.LogInformation("Registered device {DeviceCode}.", compactCode);
            return new DeviceRegistrationResult(
                DeviceRegistrationStatus.Created,
                new DeviceRecord
                {
                    DeviceCode = compactCode,
                    PublicKey = encodedKey,
                    Fingerprint = fingerprint,
                    CollisionCounter = collisionCounter,
                    DeviceName = deviceName,
                    Platform = platform,
                    RegisteredAtUtc = now,
                });
        }

        DeviceRecord? existing = await FindAsync(compactCode, cancellationToken).ConfigureAwait(false);
        if (existing is not null && string.Equals(existing.PublicKey, encodedKey, StringComparison.Ordinal))
        {
            return new DeviceRegistrationResult(DeviceRegistrationStatus.Existing, existing);
        }

        _logger.LogInformation("Rejected registration for device code {DeviceCode}: key collision.", compactCode);
        return new DeviceRegistrationResult(DeviceRegistrationStatus.Collision, null);
    }

    private static DeviceRecord ReadRecord(NpgsqlDataReader reader) => new()
    {
        DeviceCode = reader.GetString(0),
        PublicKey = reader.GetString(1),
        Fingerprint = reader.GetString(2),
        CollisionCounter = (uint)reader.GetInt64(3),
        DeviceName = reader.GetString(4),
        Platform = reader.GetString(5),
        RegisteredAtUtc = new DateTimeOffset(reader.GetDateTime(6).ToUniversalTime()),
    };

    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value)
    {
        long ticks = value.UtcTicks;
        return new DateTimeOffset(ticks - (ticks % 10), TimeSpan.Zero);
    }
}
