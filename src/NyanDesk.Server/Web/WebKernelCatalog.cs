using System.Security.Cryptography;

namespace NyanDesk.Server.Web;

/// <summary>One browser kernel resource file.</summary>
/// <param name="Path">Relative path using forward slashes.</param>
/// <param name="Size">Byte length.</param>
/// <param name="Sha256">Lowercase hexadecimal SHA-256 digest.</param>
public sealed record WebKernelFile(string Path, long Size, string Sha256);

/// <summary>
/// Scans the browser kernel package directory once at startup. The files are
/// plain web-language resources; the Linux desktop host never loads them.
/// </summary>
public sealed class WebKernelCatalog
{
    private readonly string? _root;
    private readonly IReadOnlyList<WebKernelFile> _files;

    /// <summary>Creates the catalog from the configured or default kernel directory.</summary>
    public WebKernelCatalog(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _root = WebAssetPaths.ResolveWebKernelRoot(options);
        if (_root is null)
        {
            _files = [];
            return;
        }

        var files = new List<WebKernelFile>();
        foreach (string fullPath in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(_root, fullPath).Replace('\\', '/');
            var info = new FileInfo(fullPath);
            using FileStream stream = File.OpenRead(fullPath);
            string hash = Convert.ToHexStringLower(SHA256.HashData(stream));
            files.Add(new WebKernelFile(relative, info.Length, hash));
        }

        _files = [.. files.OrderBy(static file => file.Path, StringComparer.Ordinal)];
    }

    /// <summary>Whether a non-empty kernel package directory was found.</summary>
    public bool Available => _root is not null && _files.Count > 0;

    /// <summary>Kernel files ordered by relative path.</summary>
    public IReadOnlyList<WebKernelFile> Files => _files;

    /// <summary>Resolves a request path to a catalog file, rejecting traversal attempts.</summary>
    public string? ResolvePath(string relativePath)
    {
        if (_root is null || string.IsNullOrWhiteSpace(relativePath))
        {
            return null;
        }

        string normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0 || normalized.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        WebKernelFile? entry = _files.FirstOrDefault(
            file => string.Equals(file.Path, normalized, StringComparison.Ordinal));
        if (entry is null)
        {
            return null;
        }

        string fullPath = Path.GetFullPath(Path.Combine(_root, normalized.Replace('/', Path.DirectorySeparatorChar)));
        string rootPrefix = _root.EndsWith(Path.DirectorySeparatorChar)
            ? _root
            : _root + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(rootPrefix, StringComparison.Ordinal) && File.Exists(fullPath)
            ? fullPath
            : null;
    }
}
