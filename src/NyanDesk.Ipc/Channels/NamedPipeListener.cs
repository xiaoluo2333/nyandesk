using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NyanDesk.Ipc;

/// <summary>
/// Windows named-pipe listener. The pipe ACL grants local authenticated users and
/// administrators read/write access and explicitly denies network logons.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class NamedPipeListener : IpcChannelListener
{
    private readonly string _pipeName;
    private readonly object _sync = new();
    private NamedPipeServerStream? _current;
    private bool _disposed;

    public NamedPipeListener(string pipeName, Action<string>? log)
        : base(log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        _pipeName = pipeName;
        _current = CreateServer();
    }

    public override async ValueTask<IpcChannelConnection> AcceptAsync(CancellationToken cancellationToken)
    {
        NamedPipeServerStream server;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            // A null instance means a previous attempt to create the next pipe
            // instance failed; stop accepting instead of spinning on errors.
            server = _current ?? throw new ObjectDisposedException(nameof(NamedPipeListener));
        }

        await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

        // Prepare the next instance. A failure here must not drop the connection
        // that was just accepted; it only stops subsequent accepts.
        lock (_sync)
        {
            if (!_disposed)
            {
                try
                {
                    _current = CreateServer();
                }
                catch (IOException)
                {
                    _current = null;
                    Log?.Invoke("ipc.accept.create_failed");
                }
                catch (UnauthorizedAccessException)
                {
                    _current = null;
                    Log?.Invoke("ipc.accept.create_denied");
                }
            }
            else
            {
                _current = null;
            }
        }

        return new IpcChannelConnection(server, () => HasLocalIdentity(server), Log);
    }

    public override ValueTask DisposeAsync()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            _current?.Dispose();
            _current = null;
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Requires that the client has written at least one byte before this call
    /// (Windows returns ERROR_CANNOT_IMPERSONATE otherwise). The handshake runs
    /// first, so no secret is exchanged before the check.
    /// </summary>
    private static bool HasLocalIdentity(NamedPipeServerStream server)
    {
        try
        {
            string? user = server.GetImpersonationUserName();
            return !string.IsNullOrEmpty(user);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private NamedPipeServerStream CreateServer()
    {
        return NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.InOut,
            IpcConstants.MaxInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 64 * 1024,
            outBufferSize: 64 * 1024,
            CreatePipeSecurity());
    }

    private static PipeSecurity CreatePipeSecurity()
    {
        var security = new PipeSecurity();

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Deny));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        // Only the service account may create additional instances of the pipe;
        // otherwise a local user could impersonate the service endpoint.
        using var currentIdentity = WindowsIdentity.GetCurrent();
        if (currentIdentity.User is not null)
        {
            security.AddAccessRule(new PipeAccessRule(
                currentIdentity.User,
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }

        return security;
    }
}
