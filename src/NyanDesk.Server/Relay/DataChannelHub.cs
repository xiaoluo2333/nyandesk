using System.Net.WebSockets;
using NyanDesk.Server.Sessions;

namespace NyanDesk.Server.Relay;

/// <summary>
/// Forwards opaque nd/1 frames between the two sides of one session. Implementations
/// never parse frame contents.
/// </summary>
public interface IOpaqueFrameHub
{
    /// <summary>Attaches a peer for a session.</summary>
    RelayJoinResult Join(string sessionId, SessionRole role, WebSocket socket);

    /// <summary>Detaches a peer.</summary>
    void Leave(string sessionId, SessionRole role);

    /// <summary>Forwards one opaque message to the other side.</summary>
    Task<RelayForwardResult> ForwardAsync(
        string sessionId,
        SessionRole fromRole,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken);
}

/// <summary>Data-plane forwarding hub for the authenticated <c>/data</c> channel.</summary>
public sealed class DataChannelHub : IOpaqueFrameHub
{
    private readonly RelayHub _inner;

    /// <summary>Creates a hub with data-plane quotas (higher than relay quotas).</summary>
    public DataChannelHub(ServerOptions options)
    {
        _inner = new RelayHub(options with
        {
            RelayPerSessionBytesPerSecond = options.DataChannelBytesPerSecond,
            RelayMaxSessionDuration = options.SessionActiveTtl,
        });
    }

    /// <inheritdoc />
    public RelayJoinResult Join(string sessionId, SessionRole role, WebSocket socket) =>
        _inner.Join(sessionId, role, socket);

    /// <inheritdoc />
    public void Leave(string sessionId, SessionRole role) => _inner.Leave(sessionId, role);

    /// <inheritdoc />
    public Task<RelayForwardResult> ForwardAsync(
        string sessionId,
        SessionRole fromRole,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken) =>
        _inner.ForwardAsync(sessionId, fromRole, payload, cancellationToken);
}
