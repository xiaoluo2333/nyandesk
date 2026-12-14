using System.Net.Sockets;
using System.Runtime.Versioning;

namespace NyanDesk.Ipc;

/// <summary>
/// Unix domain socket listener. The socket lives in a private directory (0700, or
/// 0750 with a dedicated group) and is only readable/writable by the service
/// account (0600, or 0660 with the shared group). Peer credentials are read from
/// the kernel (<c>SO_PEERCRED</c>) so only root, the same user, or members of the
/// configured group may connect.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class UnixSocketListener : IpcChannelListener
{
    /// <summary>Environment variable with the numeric group id shared with clients.</summary>
    public const string GroupIdEnvironmentVariable = "NYANDESK_IPC_GROUP_ID";

    /// <summary>Environment variable with the group name shared with clients.</summary>
    public const string GroupNameEnvironmentVariable = "NYANDESK_IPC_GROUP";

    private readonly string _socketPath;
    private readonly Socket _socket;
    private readonly uint _allowedGroupId;
    private bool _disposed;

    public UnixSocketListener(string socketPath, Action<string>? log)
        : base(log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        _socketPath = Path.GetFullPath(socketPath);
        _allowedGroupId = ResolveGroupId();

        EnsureDirectory();
        RemoveStaleSocket();

        _socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            _socket.Bind(new UnixDomainSocketEndPoint(_socketPath));
            ApplySocketPermissions();
            _socket.Listen(IpcConstants.MaxInstances);
        }
        catch
        {
            _socket.Dispose();
            throw;
        }
    }

    public override async ValueTask<IpcChannelConnection> AcceptAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Socket accepted = await _socket.AcceptAsync(cancellationToken).ConfigureAwait(false);
        var stream = new NetworkStream(accepted, ownsSocket: true);
        bool hasCredentials = UnixPeerCredentials.TryGet(
            accepted.SafeHandle,
            out uint userId,
            out uint groupId,
            out int processId);

        if (!hasCredentials)
        {
            Log?.Invoke("ipc.reject.no_credentials");
            await stream.DisposeAsync().ConfigureAwait(false);
            throw new IOException("Peer credentials could not be read from the local socket.");
        }

        // Credentials were captured at accept time; the check itself runs after the
        // handshake to keep the same order as the Windows transport.
        return new IpcChannelConnection(
            stream,
            () =>
            {
                bool allowed = UnixPeerCredentials.IsAllowed(userId, groupId, processId, _allowedGroupId);
                Log?.Invoke(allowed ? "ipc.connection.identity_checked" : "ipc.reject.foreign_user");
                return allowed;
            },
            Log);
    }

    public override ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        _socket.Dispose();
        TryDeleteSocketFile();
        return ValueTask.CompletedTask;
    }

    private static uint ResolveGroupId()
    {
        string? value = Environment.GetEnvironmentVariable(GroupIdEnvironmentVariable);
        if (uint.TryParse(value, out uint groupId))
        {
            return groupId;
        }

        string? name = Environment.GetEnvironmentVariable(GroupNameEnvironmentVariable);
        return string.IsNullOrWhiteSpace(name) ? 0 : FindGroupId(name);
    }

    /// <summary>Resolves a group name from <c>/etc/group</c> without external processes.</summary>
    private static uint FindGroupId(string name)
    {
        try
        {
            foreach (string line in File.ReadLines("/etc/group"))
            {
                string[] fields = line.Split(':');
                if (fields.Length >= 3 &&
                    string.Equals(fields[0], name, StringComparison.Ordinal) &&
                    uint.TryParse(fields[2], out uint id))
                {
                    return id;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Falling back to owner-only permissions is safe.
        }

        return 0;
    }

    private void EnsureDirectory()
    {
        string? directory = Path.GetDirectoryName(_socketPath);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        UnixFileMode mode = _allowedGroupId == 0
            ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
              UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        File.SetUnixFileMode(directory, mode);

        if (_allowedGroupId != 0)
        {
            UnixIdentity.TrySetGroup(directory, _allowedGroupId);
        }
    }

    private void RemoveStaleSocket()
    {
        if (!File.Exists(_socketPath))
        {
            return;
        }

        if (IsLive(_socketPath))
        {
            throw new IOException("Another NyanDesk service instance is already listening on this socket.");
        }

        // A socket left behind by a crashed process makes bind() fail with EADDRINUSE.
        try
        {
            File.Delete(_socketPath);
            Log?.Invoke("ipc.socket.stale_removed");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("A stale IPC socket could not be removed.", ex);
        }
    }

    private static bool IsLive(string socketPath)
    {
        using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            probe.Connect(new UnixDomainSocketEndPoint(socketPath));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private void ApplySocketPermissions()
    {
        UnixFileMode mode = _allowedGroupId == 0
            ? UnixFileMode.UserRead | UnixFileMode.UserWrite
            : UnixFileMode.UserRead | UnixFileMode.UserWrite |
              UnixFileMode.GroupRead | UnixFileMode.GroupWrite;
        File.SetUnixFileMode(_socketPath, mode);

        if (_allowedGroupId != 0)
        {
            UnixIdentity.TrySetGroup(_socketPath, _allowedGroupId);
        }
    }

    private void TryDeleteSocketFile()
    {
        try
        {
            if (File.Exists(_socketPath))
            {
                File.Delete(_socketPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke("ipc.socket.cleanup_failed");
        }
    }
}
