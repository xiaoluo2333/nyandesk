using System.Collections.Concurrent;
using NyanDesk.Protocol;

namespace NyanDesk.Server.Signal;

/// <summary>
/// Registry of live signaling connections per device. The hub only routes opaque
/// control envelopes between devices that share a session; it never inspects
/// media or stores session content.
/// </summary>
public sealed class SignalHub
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Peer>> _peers =
        new(StringComparer.Ordinal);

    /// <summary>Registers a connection and returns its identifier.</summary>
    public Guid Register(string deviceCode, string role, Func<ControlMessage, Task> send)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceCode);
        ArgumentNullException.ThrowIfNull(send);

        Guid id = Guid.NewGuid();
        ConcurrentDictionary<Guid, Peer> peers =
            _peers.GetOrAdd(deviceCode, static _ => new ConcurrentDictionary<Guid, Peer>());
        peers[id] = new Peer(deviceCode, role, send);
        return id;
    }

    /// <summary>Removes a connection.</summary>
    public void Unregister(string deviceCode, Guid id)
    {
        if (_peers.TryGetValue(deviceCode, out ConcurrentDictionary<Guid, Peer>? peers))
        {
            peers.TryRemove(id, out _);
            if (peers.IsEmpty)
            {
                _peers.TryRemove(deviceCode, out _);
            }
        }
    }

    /// <summary>Whether the device has at least one live signaling connection.</summary>
    public bool IsOnline(string deviceCode) =>
        _peers.TryGetValue(deviceCode, out ConcurrentDictionary<Guid, Peer>? peers) && !peers.IsEmpty;

    /// <summary>Role of the first live connection, or <c>null</c> when offline.</summary>
    public string? GetRole(string deviceCode) =>
        _peers.TryGetValue(deviceCode, out ConcurrentDictionary<Guid, Peer>? peers) && !peers.IsEmpty
            ? peers.Values.First().Role
            : null;

    /// <summary>Delivers a control message to every connection of a device.</summary>
    public async Task<bool> SendAsync(string deviceCode, ControlMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!_peers.TryGetValue(deviceCode, out ConcurrentDictionary<Guid, Peer>? peers) || peers.IsEmpty)
        {
            return false;
        }

        bool delivered = false;
        foreach (Peer peer in peers.Values.ToArray())
        {
            try
            {
                await peer.Send(message).ConfigureAwait(false);
                delivered = true;
            }
            catch (Exception ex) when (ex is System.Net.WebSockets.WebSocketException or ObjectDisposedException)
            {
                // A dead connection is removed by its own receive loop.
            }
        }

        return delivered;
    }

    private sealed record Peer(string DeviceCode, string Role, Func<ControlMessage, Task> Send);
}
