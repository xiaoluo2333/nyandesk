using System.Security.Cryptography;

namespace NyanDesk.Server.Admin;

/// <summary>
/// Random hidden admin entry generated on every server start. The safe code is
/// exposed only through the server log; no API or frontend page lists it.
/// </summary>
public sealed class AdminEntry
{
    /// <summary>Fixed prefix of the hidden path.</summary>
    public const string PathPrefix = "/admin/safe-";

    /// <summary>Creates the entry from <see cref="ServerOptions.AdminEntryCode"/> or a fresh CSPRNG code.</summary>
    public AdminEntry(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string? configured = options.AdminEntryCode;
        Code = string.IsNullOrWhiteSpace(configured)
            ? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))
            : configured.Trim();
        Path = PathPrefix + Code;
    }

    /// <summary>The random safe code (without the <c>safe-</c> prefix).</summary>
    public string Code { get; }

    /// <summary>Full hidden base path, e.g. <c>/admin/safe-0123abcdef</c>.</summary>
    public string Path { get; }

    /// <summary>Returns true when <paramref name="path"/> is the entry itself or below it.</summary>
    public bool Matches(PathString path) =>
        path.Equals(Path, StringComparison.Ordinal) ||
        path.StartsWithSegments(Path, StringComparison.Ordinal);
}

/// <summary>Writes the hidden entry to the server log once at startup.</summary>
public sealed class AdminEntryAnnouncementService : IHostedService
{
    private readonly AdminEntry _entry;
    private readonly ILogger<AdminEntryAnnouncementService> _logger;

    /// <summary>Creates the announcement service.</summary>
    public AdminEntryAnnouncementService(AdminEntry entry, ILogger<AdminEntryAnnouncementService> logger)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(logger);
        _entry = entry;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogWarning("Admin console entry: {Path}", _entry.Path);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
