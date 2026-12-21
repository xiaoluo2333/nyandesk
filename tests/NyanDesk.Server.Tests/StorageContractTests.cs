using Microsoft.Extensions.Logging.Abstractions;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Devices;
using NyanDesk.Server.Storage;
using Npgsql;

namespace NyanDesk.Server.Tests;

/// <summary>
/// Contract tests shared by the JSON and PostgreSQL backends. The PostgreSQL
/// cases only run when <c>NYANDESK_TEST_POSTGRES</c> points at a database the
/// test run may create schemas in; without it they return early so a developer
/// machine needs no database server.
/// </summary>
public sealed class StorageContractTests
{
    private const string PostgresEnvironmentVariable = "NYANDESK_TEST_POSTGRES";

    [Fact]
    public async Task JsonDeviceStore_RegistersAndFindsDevice()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            using var store = new DeviceRegistry(
                Path.Combine(directory, "devices.json"),
                NullLogger<DeviceRegistry>.Instance);

            await AssertDeviceContractAsync(store);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task JsonAuditStore_AppendsNewestFirstAndRestrictsPermissions()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "audit.jsonl");
            using var store = new JsonAuditStore(path);

            await AssertAuditContractAsync(store);

            if (!OperatingSystem.IsWindows())
            {
                UnixFileMode mode = File.GetUnixFileMode(path);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task PostgresDeviceStore_RegistersAndFindsDevice()
    {
        if (!IsPostgresConfigured)
        {
            return;
        }

        await using PostgresSchema schema = await PostgresSchema.CreateAsync();
        var store = new PostgresDeviceStore(
            schema.Storage.DataSource,
            NullLogger<PostgresDeviceStore>.Instance);

        await AssertDeviceContractAsync(store);
    }

    [Fact]
    public async Task PostgresAuditStore_AppendsNewestFirst()
    {
        if (!IsPostgresConfigured)
        {
            return;
        }

        await using PostgresSchema schema = await PostgresSchema.CreateAsync();
        var store = new PostgresAuditStore(schema.Storage.DataSource);

        await AssertAuditContractAsync(store);
    }

    [Fact]
    public async Task PostgresMigrator_IsIdempotent()
    {
        if (!IsPostgresConfigured)
        {
            return;
        }

        await using PostgresSchema schema = await PostgresSchema.CreateAsync();

        var migrator = new PostgresMigrator(
            schema.Storage.DataSource,
            NullLogger<PostgresMigrator>.Instance);
        IReadOnlyList<string> reapplied = await migrator.MigrateAsync();

        Assert.Empty(reapplied);
    }

    [Fact]
    public async Task JsonAuditStore_ToleratesMissingFile()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        try
        {
            using var store = new JsonAuditStore(Path.Combine(directory, "audit.jsonl"));
            Assert.Empty(await store.ReadRecentAsync(10));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static bool IsPostgresConfigured =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresEnvironmentVariable));

    private static async Task AssertDeviceContractAsync(IDeviceStore store)
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string code = identity.DeviceCode.ToCompactString();

        Assert.Null(await store.FindAsync(code));

        DeviceRegistrationResult created = await store.RegisterAsync(
            identity.PublicKey.ToArray(),
            identity.CollisionCounter,
            "contract-pc",
            "linux");

        Assert.Equal(DeviceRegistrationStatus.Created, created.Status);
        Assert.NotNull(created.Record);
        Assert.Equal(code, created.Record!.DeviceCode);
        Assert.Equal("contract-pc", created.Record.DeviceName);
        Assert.Equal(64, created.Record.Fingerprint.Length);

        DeviceRecord? found = await store.FindAsync(code);
        Assert.NotNull(found);
        Assert.Equal(created.Record.PublicKey, found!.PublicKey);
        Assert.Equal(created.Record.CollisionCounter, found.CollisionCounter);
        Assert.Equal(created.Record.RegisteredAtUtc, found.RegisteredAtUtc);

        IReadOnlyList<DeviceRecord> listed = await store.ListAsync();
        Assert.Single(listed);
        Assert.Equal(code, listed[0].DeviceCode);
        Assert.Equal("contract-pc", listed[0].DeviceName);

        DeviceRegistrationResult repeated = await store.RegisterAsync(
            identity.PublicKey.ToArray(),
            identity.CollisionCounter,
            "renamed-pc",
            "windows");

        Assert.Equal(DeviceRegistrationStatus.Existing, repeated.Status);
        Assert.Equal("contract-pc", repeated.Record!.DeviceName);
        Assert.Equal(found.RegisteredAtUtc, repeated.Record.RegisteredAtUtc);
    }

    private static async Task AssertAuditContractAsync(IAuditStore store)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await store.WriteAsync(new AuditEvent(
            AuditKinds.SessionCreated, now, "0123456789abcdef", "123456789", "view"));
        await store.WriteAsync(new AuditEvent(
            AuditKinds.SessionApproved, now.AddSeconds(1), "0123456789abcdef", "987654321"));
        await store.WriteAsync(new AuditEvent(
            AuditKinds.RelayJoined, now.AddSeconds(2), "0123456789abcdef", "987654321", "Host"));

        IReadOnlyList<AuditEvent> recent = await store.ReadRecentAsync(2);
        Assert.Equal(2, recent.Count);
        Assert.Equal(AuditKinds.RelayJoined, recent[0].Kind);
        Assert.Equal("Host", recent[0].Detail);
        Assert.Equal(AuditKinds.SessionApproved, recent[1].Kind);
        Assert.Null(recent[1].Detail);

        IReadOnlyList<AuditEvent> all = await store.ReadRecentAsync(10);
        Assert.Equal(3, all.Count);
        Assert.Equal(AuditKinds.SessionCreated, all[2].Kind);
        Assert.Equal("view", all[2].Detail);
    }

    /// <summary>
    /// Isolates each PostgreSQL test in its own schema, applies the real
    /// migrations and drops the schema afterwards.
    /// </summary>
    private sealed class PostgresSchema : IAsyncDisposable
    {
        private readonly NpgsqlDataSource _admin;
        private readonly string _schema;

        private PostgresSchema(NpgsqlDataSource admin, string schema, PostgresStorage storage)
        {
            _admin = admin;
            _schema = schema;
            Storage = storage;
        }

        public PostgresStorage Storage { get; }

        public static async Task<PostgresSchema> CreateAsync()
        {
            string connectionString =
                Environment.GetEnvironmentVariable(PostgresEnvironmentVariable)!;
            string schema = "nyandesk_test_" + Guid.NewGuid().ToString("N");

            NpgsqlDataSource admin = NpgsqlDataSource.Create(connectionString);
            await using (NpgsqlCommand create = admin.CreateCommand())
            {
                create.CommandText = $"create schema \"{schema}\";";
                await create.ExecuteNonQueryAsync();
            }

            var builder = new NpgsqlConnectionStringBuilder(connectionString)
            {
                SearchPath = schema,
            };

            var storage = new PostgresStorage(builder.ConnectionString);
            var migrator = new PostgresMigrator(
                storage.DataSource,
                NullLogger<PostgresMigrator>.Instance);
            IReadOnlyList<string> applied = await migrator.MigrateAsync();
            Assert.Contains("0001_initial", applied);

            return new PostgresSchema(admin, schema, storage);
        }

        public async ValueTask DisposeAsync()
        {
            await Storage.DisposeAsync();
            await using (NpgsqlCommand drop = _admin.CreateCommand())
            {
                drop.CommandText = $"drop schema if exists \"{_schema}\" cascade;";
                await drop.ExecuteNonQueryAsync();
            }

            await _admin.DisposeAsync();
        }
    }
}
