using System.Net.WebSockets;
using NyanDesk.Core.Certificates;
using NyanDesk.Protocol;
using NyanDesk.Protocol.Transport;

namespace NyanDesk.Client.Transport;

/// <summary>
/// WebSocket implementation of <see cref="IMessageTransport"/>. Used for the
/// authenticated <c>/data</c> channel and the zero-knowledge <c>/relay</c> fallback;
/// every WebSocket message carries exactly one E2EE nd/1 frame.
/// </summary>
public sealed class WebSocketMessageTransport : IMessageTransport
{
    private const int ReceiveBufferSize = 16 * 1024;

    private readonly ClientWebSocket _socket;
    private readonly string _kind;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private bool _disposed;

    private WebSocketMessageTransport(ClientWebSocket socket, string kind)
    {
        _socket = socket;
        _kind = kind;
    }

    /// <inheritdoc />
    public string Kind => _kind;

    /// <summary>Connects to a data or relay WebSocket endpoint.</summary>
    public static async Task<WebSocketMessageTransport> ConnectAsync(
        Uri uri,
        string kind = "websocket",
        TlsTrustContext? trust = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var socket = new ClientWebSocket();
        if (trust is not null)
        {
            socket.Options.RemoteCertificateValidationCallback = trust.Validate;
        }

        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        try
        {
            await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
            return new WebSocketMessageTransport(socket, kind);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (message.Length > RelayFrameLimit)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Transport message is too large.");
        }

        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_socket.State != WebSocketState.Open)
            {
                throw new ProtocolException(ProtocolErrorCode.DeviceOffline, "The WebSocket is closed.");
            }

            await _socket.SendAsync(message, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] buffer = new byte[ReceiveBufferSize];
        using var message = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await _socket
                .ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken)
                .ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "The data channel requires binary frames.");
            }

            message.Write(buffer, 0, result.Count);
            if (message.Length > RelayFrameLimit)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "The peer sent an oversized frame.");
            }

            if (result.EndOfMessage)
            {
                return message.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", timeout.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            _socket.Abort();
        }
        finally
        {
            _socket.Dispose();
            _sendGate.Dispose();
        }
    }

    private const int RelayFrameLimit = 1024 * 1024;
}
