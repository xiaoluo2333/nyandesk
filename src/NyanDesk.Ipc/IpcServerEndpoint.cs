namespace NyanDesk.Ipc;

/// <summary>
/// Platform-neutral address of the local service channel. Windows uses a named
/// pipe; Unix-like systems use a Unix domain socket at a private path.
/// </summary>
public sealed record IpcServerEndpoint
{
    private IpcServerEndpoint(string name, string? unixSocketPath)
    {
        Name = name;
        UnixSocketPath = unixSocketPath;
    }

    /// <summary>Logical pipe/socket name.</summary>
    public string Name { get; }

    /// <summary>Absolute Unix socket path, or <c>null</c> for a named pipe.</summary>
    public string? UnixSocketPath { get; }

    /// <summary>Creates a Windows named-pipe endpoint.</summary>
    public static IpcServerEndpoint ForNamedPipe(string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        return new IpcServerEndpoint(pipeName, unixSocketPath: null);
    }

    /// <summary>Creates a Unix domain socket endpoint.</summary>
    public static IpcServerEndpoint ForUnixSocket(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        return new IpcServerEndpoint(Path.GetFileNameWithoutExtension(socketPath), Path.GetFullPath(socketPath));
    }

    /// <summary>Resolves the default endpoint for the current operating system.</summary>
    public static IpcServerEndpoint Resolve(string name = IpcConstants.ServicePipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (OperatingSystem.IsWindows())
        {
            string? configuredPipe = Environment.GetEnvironmentVariable("NYANDESK_IPC_PIPE");
            return ForNamedPipe(string.IsNullOrWhiteSpace(configuredPipe) ? name : configuredPipe.Trim());
        }

        return ForUnixSocket(GetDefaultUnixSocketPath(name));
    }

    /// <summary>
    /// Default Unix socket path. Honors <c>NYANDESK_IPC_SOCKET</c>; otherwise uses
    /// <c>/run/nyandesk</c> when running privileged or when a socket already exists
    /// there, then <c>$XDG_RUNTIME_DIR/nyandesk</c>, then a per-user directory under
    /// the system temp path.
    /// </summary>
    public static string GetDefaultUnixSocketPath(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        string? configured = Environment.GetEnvironmentVariable("NYANDESK_IPC_SOCKET");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        string fileName = SanitizeFileName(name) + ".sock";
        if (Environment.GetEnvironmentVariable("NYANDESK_RUNTIME_DIR") is { Length: > 0 } runtimeDir)
        {
            return Path.Combine(runtimeDir, fileName);
        }

        // Clients running as an ordinary user must reach the system service socket,
        // so an existing file wins over the per-user fallback.
        string systemPath = Path.Combine("/run/nyandesk", fileName);
        if (UnixIdentity.IsEffectiveRoot() || File.Exists(systemPath))
        {
            return systemPath;
        }

        string? xdgRuntime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(xdgRuntime) && Directory.Exists(xdgRuntime))
        {
            return Path.Combine(xdgRuntime, "nyandesk", fileName);
        }

        return Path.Combine(Path.GetTempPath(), $"nyandesk-{UnixIdentity.GetEffectiveUserId()}", fileName);
    }

    private static string SanitizeFileName(string name)
    {
        Span<char> buffer = stackalloc char[name.Length];
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            buffer[i] = char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-';
        }

        return new string(buffer);
    }
}
