using System.Reflection;
using NyanDesk.Ipc;

namespace NyanDesk.Shell.Linux;

/// <summary>
/// Filesystem and version discovery for the host. The host never owns device
/// secrets (the service does), so it only needs the web bundle and the socket path.
/// </summary>
internal static class ShellPaths
{
    /// <summary>Environment variable that overrides the web bundle directory.</summary>
    public const string WebRootEnvironmentVariable = "NYANDESK_WEB_ROOT";

    /// <summary>Environment variable shared with the service for the data root.</summary>
    public const string DataRootEnvironmentVariable = "NYANDESK_DATA_DIR";

    /// <summary>File name of the host log read by the settings log tab.</summary>
    public const string HostLogFileName = "host.log";

    private const string FallbackVersion = "0.0.0-dev";

    /// <summary>Full path of the host log file inside <paramref name="dataDirectory"/>.</summary>
    public static string GetHostLogFilePath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(dataDirectory, HostLogFileName);
    }

    /// <summary>
    /// Resolves the directory that contains <c>index.html</c>: explicit option,
    /// environment variable, the deployed <c>web/</c> folder next to the binary, or
    /// <c>web/dist</c> for in-repo development runs.
    /// </summary>
    public static string ResolveWebRoot(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return RequireIndex(configured);
        }

        string? fromEnvironment = Environment.GetEnvironmentVariable(WebRootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return RequireIndex(fromEnvironment);
        }

        foreach (string candidate in EnumerateCandidates())
        {
            if (File.Exists(Path.Combine(candidate, "index.html")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "打包好的 Web UI 未找到。先运行 build/web_build.sh，或用 --web-root 指定目录（需包含 index.html）。");
    }

    private static IEnumerable<string> EnumerateCandidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "web");

        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            yield return Path.Combine(current.FullName, "web", "dist");
            yield return Path.Combine(current.FullName, "web");
        }

        yield return Path.Combine(Directory.GetCurrentDirectory(), "web", "dist");
    }

    private static string RequireIndex(string directory)
    {
        string full = Path.GetFullPath(directory);
        if (!File.Exists(Path.Combine(full, "index.html")))
        {
            throw new FileNotFoundException($"目录中缺少 index.html：{full}");
        }

        return full;
    }

    /// <summary>Data root shared with the service; used for display only.</summary>
    public static string ResolveDataDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable(DataRootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "NyanDesk");
        }

        if (Environment.IsPrivilegedProcess)
        {
            return "/var/lib/nyandesk";
        }

        string? xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return !string.IsNullOrWhiteSpace(xdgData)
            ? Path.Combine(xdgData, "nyandesk")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share",
                "nyandesk");
    }

    /// <summary>Unix socket the service listens on, or the named pipe label on Windows.</summary>
    public static string ResolveIpcAddress()
    {
        IpcServerEndpoint endpoint = IpcServerEndpoint.Resolve();
        return endpoint.UnixSocketPath ?? $"\\\\.\\pipe\\{endpoint.Name}";
    }

    /// <summary>Product version from <c>--version</c>, the assembly, or a fallback.</summary>
    public static string ResolveVersion(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        string? informational = typeof(ShellOptions).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
        {
            return FallbackVersion;
        }

        int metadata = informational.IndexOf('+', StringComparison.Ordinal);
        return metadata > 0 ? informational[..metadata] : informational;
    }
}
