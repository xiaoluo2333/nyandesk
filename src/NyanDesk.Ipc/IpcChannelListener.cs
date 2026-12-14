namespace NyanDesk.Ipc;

/// <summary>
/// One accepted local connection: the byte stream plus the platform-specific
/// check that the peer belongs to an account allowed to talk to the service.
/// The stream owns the underlying pipe/socket and closes it on dispose.
/// </summary>
internal sealed class IpcChannelConnection
{
    public IpcChannelConnection(Stream stream, Func<bool> validatePeer, Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(validatePeer);
        Stream = stream;
        ValidatePeer = validatePeer;
        Log = log;
    }

    /// <summary>Connected stream used by the handshake and the frame codec.</summary>
    public Stream Stream { get; }

    /// <summary>Returns whether the peer identity is acceptable.</summary>
    public Func<bool> ValidatePeer { get; }

    /// <summary>Optional diagnostic sink; never receives secrets.</summary>
    public Action<string>? Log { get; }
}

/// <summary>
/// Platform transport used by <see cref="IpcServer"/>. Implementations only deal
/// with accepting connections; framing, handshake and dispatch stay shared.
/// </summary>
internal abstract class IpcChannelListener : IAsyncDisposable
{
    protected IpcChannelListener(Action<string>? log)
    {
        Log = log;
    }

    protected Action<string>? Log { get; }

    /// <summary>Creates the listener for <paramref name="endpoint"/> and binds it immediately.</summary>
    public static IpcChannelListener Create(IpcServerEndpoint endpoint, Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        if (endpoint.UnixSocketPath is null)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Named pipes are only available on Windows.");
            }

            return new NamedPipeListener(endpoint.Name, log);
        }

        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Unix domain sockets are not available on Windows.");
        }

        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("Only Linux is supported for Unix domain socket IPC.");
        }

        return new UnixSocketListener(endpoint.UnixSocketPath, log);
    }

    /// <summary>Waits for the next connection. Throws on cancellation or listener disposal.</summary>
    public abstract ValueTask<IpcChannelConnection> AcceptAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract ValueTask DisposeAsync();
}
