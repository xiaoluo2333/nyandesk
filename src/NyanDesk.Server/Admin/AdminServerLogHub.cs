using System.Threading.Channels;

namespace NyanDesk.Server.Admin;

/// <summary>
/// Fan-out hub for the admin "server logs" page. Subscribers exist only while a
/// server-log WebSocket is connected; when the last page disconnects the hub is
/// idle and no background tailing task remains.
/// </summary>
public sealed class AdminServerLogHub
{
    private readonly object _sync = new();
    private readonly HashSet<Channel<string>> _subscribers = [];

    /// <summary>Number of currently connected server-log WebSockets.</summary>
    public int SubscriberCount
    {
        get
        {
            lock (_sync)
            {
                return _subscribers.Count;
            }
        }
    }

    /// <summary>True when no server-log page is connected.</summary>
    public bool IsIdle => SubscriberCount == 0;

    /// <summary>Registers a new live server-log subscriber.</summary>
    public AdminServerLogSubscription Subscribe()
    {
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(1024)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        lock (_sync)
        {
            _subscribers.Add(channel);
        }

        return new AdminServerLogSubscription(this, channel);
    }

    /// <summary>Pushes one newly written server log line to every connected page.</summary>
    public void Publish(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        Channel<string>[] snapshot;
        lock (_sync)
        {
            snapshot = [.. _subscribers];
        }

        foreach (Channel<string> channel in snapshot)
        {
            channel.Writer.TryWrite(line);
        }
    }

    internal void Unsubscribe(Channel<string> channel)
    {
        lock (_sync)
        {
            _subscribers.Remove(channel);
        }
    }
}

/// <summary>Subscription handle that removes itself from the hub when disposed.</summary>
public sealed class AdminServerLogSubscription : IDisposable
{
    private readonly AdminServerLogHub _hub;
    private readonly Channel<string> _channel;
    private int _disposed;

    internal AdminServerLogSubscription(AdminServerLogHub hub, Channel<string> channel)
    {
        _hub = hub;
        _channel = channel;
    }

    /// <summary>Reader yielding server log lines in write order.</summary>
    public ChannelReader<string> Reader => _channel.Reader;

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _channel.Writer.TryComplete();
        _hub.Unsubscribe(_channel);
    }
}
