namespace NyanDesk.Server.Web;

/// <summary>Resolves the shared web bundle and browser kernel package directories.</summary>
internal static class WebAssetPaths
{
    /// <summary>Environment override for the web bundle directory.</summary>
    public const string WebRootEnvironmentVariable = "NYANDESK_SERVER_WEB_ROOT";

    /// <summary>Environment override for the browser kernel package directory.</summary>
    public const string WebKernelRootEnvironmentVariable = "NYANDESK_SERVER_WEB_KERNEL_ROOT";

    /// <summary>Finds the directory that contains <c>index.html</c>, or <c>null</c> when not built.</summary>
    public static string? ResolveWebRoot(ServerOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.WebRoot))
        {
            return Path.GetFullPath(options.WebRoot);
        }

        string? configured = Environment.GetEnvironmentVariable(WebRootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        foreach (string candidate in EnumerateCandidates("web"))
        {
            if (File.Exists(Path.Combine(candidate, "index.html")))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    /// <summary>Finds the directory that contains the browser kernel files, or <c>null</c>.</summary>
    public static string? ResolveWebKernelRoot(ServerOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.WebKernelRoot))
        {
            return Path.GetFullPath(options.WebKernelRoot);
        }

        string? configured = Environment.GetEnvironmentVariable(WebKernelRootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        foreach (string candidate in EnumerateCandidates("web-kernel"))
        {
            if (Directory.Exists(candidate) && Directory.EnumerateFiles(candidate).Any())
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private static IEnumerable<string> EnumerateCandidates(string name)
    {
        yield return Path.Combine(AppContext.BaseDirectory, name);

        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            yield return Path.Combine(current.FullName, name, "dist");
            yield return Path.Combine(current.FullName, name);
        }

        yield return Path.Combine(Directory.GetCurrentDirectory(), name, "dist");
        yield return Path.Combine(Directory.GetCurrentDirectory(), name);
    }
}
