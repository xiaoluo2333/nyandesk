using System.Globalization;

namespace NyanDesk.Server;

/// <summary>
/// Filesystem layout for server-owned state. The directory is private to the
/// service account (0700 on Unix) and every file is written with mode 0600 using
/// a temp-file-then-rename sequence so a crash never leaves a partial document.
/// </summary>
public static class ServerDataLayout
{
    /// <summary>Environment variable that overrides the data directory.</summary>
    public const string DataDirectoryEnvironmentVariable = "NYANDESK_SERVER_DATA_DIR";

    /// <summary>Directory name used below the XDG data home.</summary>
    public const string DirectoryName = "nyandesk-server";

    /// <summary>File name of the registered device registry.</summary>
    public const string DevicesFileName = "devices.json";

    /// <summary>File name of the legacy Argon2id server-key record, removed by <c>secret reset</c>.</summary>
    public const string AdminKeyFileName = "admin-key.json";

    /// <summary>File name of the append-only audit log used without PostgreSQL.</summary>
    public const string AuditFileName = "audit.jsonl";

    /// <summary>File name of the plain-text server log streamed to the hidden admin console.</summary>
    public const string ServerLogFileName = "server.log";

    private const UnixFileMode PrivateDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Resolves the default data directory: <c>NYANDESK_SERVER_DATA_DIR</c>, else
    /// <c>$XDG_DATA_HOME/nyandesk-server</c>, else <c>~/.local/share/nyandesk-server</c>.
    /// </summary>
    public static string ResolveDefault()
    {
        string? configured = Environment.GetEnvironmentVariable(DataDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        string? xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgDataHome))
        {
            return Path.Combine(xdgDataHome, DirectoryName);
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local",
            "share",
            DirectoryName);
    }

    /// <summary>Full path of the device registry file.</summary>
    public static string GetDevicesFilePath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(dataDirectory, DevicesFileName);
    }

    /// <summary>Full path of the server key file.</summary>
    public static string GetAdminKeyFilePath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(dataDirectory, AdminKeyFileName);
    }

    /// <summary>Full path of the JSON-lines audit log.</summary>
    public static string GetAuditFilePath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(dataDirectory, AuditFileName);
    }

    /// <summary>Full path of the plain-text server log.</summary>
    public static string GetServerLogFilePath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(dataDirectory, ServerLogFileName);
    }

    /// <summary>Creates <paramref name="dataDirectory"/> and restricts it to the current account.</summary>
    public static void EnsureDirectory(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        Directory.CreateDirectory(dataDirectory);

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(dataDirectory, PrivateDirectoryMode);
    }

    /// <summary>Writes <paramref name="content"/> atomically to <paramref name="path"/>.</summary>
    public static async Task WriteFileAtomicAsync(
        string path,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string? directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
        {
            throw new ArgumentException("The path must include a directory.", nameof(path));
        }

        EnsureDirectory(directory);

        string temporaryPath = Path.Combine(
            directory,
            Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture) + ".tmp");

        try
        {
            var streamOptions = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
            };

            await using (var stream = new FileStream(temporaryPath, streamOptions))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporaryPath, PrivateFileMode);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
