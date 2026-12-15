using System.Threading.Channels;

namespace NyanDesk.Protocol.Transport;

/// <summary>
/// Message-oriented transport for nd/1 frames. Implementations preserve message
/// boundaries (QUIC stream framing, WebSocket messages or in-memory queues) and do
/// not interpret payloads.
/// </summary>
public interface IMessageTransport : IAsyncDisposable
{
    /// <summary>Human-readable transport label used in logs and diagnostics.</summary>
    string Kind { get; }

    /// <summary>Sends exactly one message.</summary>
    ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default);

    /// <summary>Receives one message, or <c>null</c> when the peer closed the transport.</summary>
    ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken = default);
}

/// <summary>In-memory paired transport used by tests and local session probes.</summary>
public sealed class LoopbackMessageTransport : IMessageTransport
{
    private const int Capacity = 64;

    private readonly ChannelReader<byte[]> _inbound;
    private readonly ChannelWriter<byte[]> _outbound;
    private readonly string _kind;
    private int _disposed;

    private LoopbackMessageTransport(ChannelReader<byte[]> inbound, ChannelWriter<byte[]> outbound, string kind)
    {
        _inbound = inbound;
        _outbound = outbound;
        _kind = kind;
    }

    /// <inheritdoc />
    public string Kind => _kind;

    /// <summary>Creates two connected endpoints.</summary>
    public static (LoopbackMessageTransport A, LoopbackMessageTransport B) CreatePair()
    {
        var aToB = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        var bToA = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

        return (
            new LoopbackMessageTransport(aToB.Reader, bToA.Writer, "loopback/a"),
            new LoopbackMessageTransport(bToA.Reader, aToB.Writer, "loopback/b"));
    }

    /// <inheritdoc />
    public ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (message.Length > ProtocolConstants.MaxEncodablePayload)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Transport message is too large.");
        }

        return _outbound.WriteAsync(message.ToArray(), cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        try
        {
            return await _inbound.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        _outbound.TryComplete();
        return ValueTask.CompletedTask;
    }
}
