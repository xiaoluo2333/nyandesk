using System.Reflection;
using NyanDesk.Server.Storage;

namespace NyanDesk.Server;

/// <summary>Configuration for <see cref="NyanDeskServer.Build"/>.</summary>
public sealed record ServerOptions
{
    /// <summary>Version reported when no assembly informational version is available.</summary>
    public const string DefaultVersion = "0.0.0-dev";

    /// <summary>Default listen address used by <see cref="Program"/>.</summary>
    public const string DefaultUrl = "http://127.0.0.1:8787";

    /// <summary>
    /// Directory holding <c>devices.json</c>, <c>.xlkey</c> and <c>master.key</c>.
    /// Defaults to <c>NYANDESK_SERVER_DATA_DIR</c>, then the XDG data home.
    /// </summary>
    public string DataDirectory { get; init; } = ServerDataLayout.ResolveDefault();

    /// <summary>Version string advertised by the health endpoint and HELLO ack.</summary>
    public string Version { get; init; } = ResolveVersion();

    /// <summary>
    /// Persistence backend. Defaults to the JSON files in
    /// <see cref="DataDirectory"/> and switches to PostgreSQL when
    /// <c>NYANDESK_POSTGRES</c> is set.
    /// </summary>
    public StorageOptions Storage { get; init; } = StorageOptions.FromEnvironment();

    /// <summary>Listen URLs; tests use <c>http://127.0.0.1:0</c> to bind an ephemeral port.</summary>
    public IReadOnlyList<string> Urls { get; init; } = [DefaultUrl];

    /// <summary>Directory containing the shared web UI bundle (<c>index.html</c>); resolved from the output tree when omitted.</summary>
    public string? WebRoot { get; init; }

    /// <summary>Directory containing the versioned browser kernel package; resolved from the output tree when omitted.</summary>
    public string? WebKernelRoot { get; init; }

    /// <summary>Absolute lifetime of a web console session; never sliding.</summary>
    public TimeSpan WebSessionTtl { get; init; } = TimeSpan.FromHours(4);

    /// <summary>Device name accepted for web login while the server has no registered devices.</summary>
    public string WebBootstrapDeviceName { get; init; } = "xiaoluo114514QAQ";

    /// <summary>Optional fixed hidden admin entry code; production leaves this null so every start generates one.</summary>
    public string? AdminEntryCode { get; init; }

    /// <summary>Absolute lifetime of a hidden admin console session.</summary>
    public TimeSpan AdminSessionTtl { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Lifetime of an opaque signaling token.</summary>
    public TimeSpan TokenTtl { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Accepted skew for device request timestamps.</summary>
    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Failed server-key logins allowed per IP and device code inside <see cref="FailureWindow"/>.</summary>
    public int MaxLoginFailures { get; init; } = 5;

    /// <summary>Window used by the login failure rate limiter.</summary>
    public TimeSpan FailureWindow { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Idle timeout of a signaling connection.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Lifetime of a session awaiting host approval.</summary>
    public TimeSpan SessionPendingTtl { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Maximum lifetime of an approved or active session.</summary>
    public TimeSpan SessionActiveTtl { get; init; } = TimeSpan.FromHours(12);

    /// <summary>Lifetime of a relay access token.</summary>
    public TimeSpan RelayTokenTtl { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Public relay URL advertised to peers; empty disables relay advertisement.</summary>
    public string? RelayUrl { get; init; }

    /// <summary>Per-session relay bandwidth quota in bytes per second (default 100 Mbps).</summary>
    public double RelayPerSessionBytesPerSecond { get; init; } = 100_000_000d / 8d;

    /// <summary>Maximum relay session duration.</summary>
    public TimeSpan RelayMaxSessionDuration { get; init; } = TimeSpan.FromHours(12);

    /// <summary>Per-session data-channel quota in bytes per second (default 200 Mbps).</summary>
    public double DataChannelBytesPerSecond { get; init; } = 200_000_000d / 8d;

    /// <summary>
    /// Plaintext server key installed on first start. Used by tests to install a
    /// deterministic key; production runs leave this <c>null</c> so a random
    /// 114-character key is generated and printed once.
    /// </summary>
    public string? ServerKey { get; init; }

    private static string ResolveVersion()
    {
        string? informational = typeof(ServerOptions).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (string.IsNullOrWhiteSpace(informational))
        {
            return DefaultVersion;
        }

        int metadataSeparator = informational.IndexOf('+', StringComparison.Ordinal);
        return metadataSeparator > 0 ? informational[..metadataSeparator] : informational;
    }
}
