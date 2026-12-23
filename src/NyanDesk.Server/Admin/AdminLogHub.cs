using System.Threading.Channels;
using NyanDesk.Server.Storage;

namespace NyanDesk.Server.Admin;

/// <summary>
/// Fan-out hub for live admin audit log streaming. Subscribers exist only while
/// an admin log page WebSocket is connected; when the last one leaves the hub is
/// idle and no background tailing task remains.
/// </summary>
public sealed class AdminLogHub
{
    private readonly object _sync = new();
    private readonly HashSet<Channel<AuditEvent>> _subscribers = [];
    private readonly ILogger<AdminLogHub> _logger;

    /// <summary>Creates the hub.</summary>
    public AdminLogHub(ILogger<AdminLogHub> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <summary>Number of currently connected admin log WebSockets.</summary>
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

    /// <summary>True when no admin log page is connected.</summary>
    public bool IsIdle => SubscriberCount == 0;

    /// <summary>Registers a new live log subscriber.</summary>
    public AdminLogSubscription Subscribe()
    {
        var channel = Channel.CreateBounded<AuditEvent>(new BoundedChannelOptions(512)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        lock (_sync)
        {
            _subscribers.Add(channel);
        }

        return new AdminLogSubscription(this, channel);
    }

    /// <summary>Pushes one newly written audit event to every connected log page.</summary>
    public void Publish(AuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        Channel<AuditEvent>[] snapshot;
        lock (_sync)
        {
            snapshot = [.. _subscribers];
        }

        foreach (Channel<AuditEvent> channel in snapshot)
        {
            channel.Writer.TryWrite(auditEvent);
        }
    }

    internal void Unsubscribe(Channel<AuditEvent> channel)
    {
        bool becameIdle;
        lock (_sync)
        {
            _subscribers.Remove(channel);
            becameIdle = _subscribers.Count == 0;
        }

        if (becameIdle)
        {
            _logger.LogDebug("Admin log stream has no connected pages; live push is idle.");
        }
    }
}

/// <summary>Subscription handle that removes itself from the hub when disposed.</summary>
public sealed class AdminLogSubscription : IDisposable
{
    private readonly AdminLogHub _hub;
    private readonly Channel<AuditEvent> _channel;
    private int _disposed;

    internal AdminLogSubscription(AdminLogHub hub, Channel<AuditEvent> channel)
    {
        _hub = hub;
        _channel = channel;
    }

    /// <summary>Reader yielding audit events in write order.</summary>
    public ChannelReader<AuditEvent> Reader => _channel.Reader;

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
