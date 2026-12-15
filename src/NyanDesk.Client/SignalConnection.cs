using System.Net.WebSockets;
using NyanDesk.Protocol;

namespace NyanDesk.Client;

/// <summary>
/// Authenticated signaling channel. Each WebSocket binary message carries exactly
/// one nd/1 frame; control payloads are JSON envelopes. Reads are not thread-safe:
/// use a single receive loop per connection.
/// </summary>
public sealed class SignalConnection : IAsyncDisposable
{
    private const int ReceiveBufferSize = 16 * 1024;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly ClientWebSocket _socket;
    private readonly byte[] _buffer = new byte[ReceiveBufferSize];
    private ulong _sequence;
    private bool _disposed;

    internal SignalConnection(ClientWebSocket socket, string token)
    {
        _socket = socket;
        Token = token;
    }

    /// <summary>Session token used to authorize the channel. Never log it.</summary>
    public string Token { get; }

    /// <summary>Session identifier assigned by the server during the handshake.</summary>
    public string SessionId { get; private set; } = string.Empty;

    /// <summary>Protocol version negotiated during the handshake.</summary>
    public string Protocol { get; private set; } = string.Empty;

    /// <summary>Server protocol version acknowledged during the handshake.</summary>
    public string ServerVersion { get; private set; } = string.Empty;

    /// <summary>Next outgoing sequence number.</summary>
    public ulong OutgoingSequence => _sequence;

    /// <summary>State of the underlying socket.</summary>
    public WebSocketState State => _socket.State;

    internal async Task HandshakeAsync(
        string deviceCode,
        string role,
        string publicKeyBase64,
        CancellationToken cancellationToken)
    {
        var hello = ControlMessageCodec.Create(
            ControlMessageTypes.SignalHello,
            new SignalHelloPayload(
                ProtocolConstants.VersionLabel,
                deviceCode,
                role,
                publicKeyBase64));
        await SendAsync(FrameType.Hello, hello, cancellationToken).ConfigureAwait(false);

        ControlMessage reply;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(DefaultTimeout);
            reply = await ReceiveAsync(timeout.Token).ConfigureAwait(false);
        }

        if (reply.Type != ControlMessageTypes.SignalHelloAck)
        {
            throw new ProtocolException(
                ProtocolErrorCode.AuthFailed,
                $"Expected {ControlMessageTypes.SignalHelloAck} but received {reply.Type}.");
        }

        SignalHelloAckPayload ack = ControlMessageCodec.ReadPayload<SignalHelloAckPayload>(reply);
        if (!string.Equals(ack.Protocol, ProtocolConstants.VersionLabel, StringComparison.Ordinal))
        {
            throw new ProtocolException(
                ProtocolErrorCode.VersionMismatch,
                $"Server speaks {ack.Protocol}, client requires {ProtocolConstants.VersionLabel}.");
        }

        SessionId = ack.SessionId;
        Protocol = ack.Protocol;
        ServerVersion = ack.ServerVersion;
    }

    /// <summary>Sends one control message as an nd/1 frame.</summary>
    public async Task SendAsync(FrameType type, ControlMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] payload = ControlMessageCodec.Serialize(message);
        if (payload.Length > ProtocolConstants.MaxControlPayload)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Control message exceeds the payload limit.");
        }

        byte[] frame = ProtocolFrameCodec.Encode(
            type,
            payload,
            sessionId: ParseSessionId(),
            sequence: _sequence++);
        await _socket
            .SendAsync(frame, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Receives the next control message, throwing on error frames.</summary>
    public async Task<ControlMessage> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        ProtocolFrame frame = await ReceiveFrameAsync(cancellationToken).ConfigureAwait(false);
        ControlMessage message = ControlMessageCodec.Deserialize(frame.Payload);

        if (frame.Type == FrameType.Error || message.Type == ControlMessageTypes.SignalError)
        {
            ErrorPayload error = ControlMessageCodec.ReadPayload<ErrorPayload>(message);
            throw new ServerRequestException(
                Enum.IsDefined(typeof(ProtocolErrorCode), error.Code)
                    ? (ProtocolErrorCode)error.Code
                    : ProtocolErrorCode.Internal,
                error.Message,
                diagnosticId: error.DiagnosticId);
        }

        return message;
    }

    /// <summary>
    /// Routes a signaling envelope to another device that shares a session. The
    /// server only forwards opaque bodies; media keys never transit the server.
    /// </summary>
    public Task SendPeerAsync(
        string targetDeviceCode,
        string kind,
        object body,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDeviceCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(body);

        var payload = new SignalPeerPayload(
            kind,
            System.Text.Json.JsonSerializer.SerializeToElement(body, ControlMessageCodec.Options),
            targetDeviceCode,
            null,
            sessionId);

        return SendAsync(
            FrameType.Signal,
            ControlMessageCodec.Create(ControlMessageTypes.SignalPeer, payload),
            cancellationToken);
    }

    /// <summary>Reads a routed peer envelope, or returns <c>null</c> for other messages.</summary>
    public static SignalPeerPayload? ReadPeer(ControlMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.Type == ControlMessageTypes.SignalPeer
            ? ControlMessageCodec.ReadPayload<SignalPeerPayload>(message)
            : null;
    }

    /// <summary>Sends a ping and waits for the matching pong.</summary>
    public async Task<SignalPongPayload> PingAsync(CancellationToken cancellationToken = default)
    {
        long nonce = Random.Shared.NextInt64();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DefaultTimeout);

        await SendAsync(
            FrameType.Ping,
            ControlMessageCodec.Create(ControlMessageTypes.SignalPing, new SignalPingPayload(nonce)),
            timeout.Token).ConfigureAwait(false);

        while (true)
        {
            ControlMessage reply = await ReceiveAsync(timeout.Token).ConfigureAwait(false);
            if (reply.Type == ControlMessageTypes.SignalPong &&
                ControlMessageCodec.ReadPayload<SignalPongPayload>(reply).Nonce == nonce)
            {
                return ControlMessageCodec.ReadPayload<SignalPongPayload>(reply);
            }
        }
    }

    /// <summary>Closes the channel gracefully.</summary>
    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (_socket.State == WebSocketState.Open)
        {
            try
            {
                await _socket
                    .CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (WebSocketException)
            {
                // Closing an already-broken socket is not worth surfacing.
            }
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        _socket.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<ProtocolFrame> ReceiveFrameAsync(CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(_buffer, cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new ProtocolException(
                    ProtocolErrorCode.DeviceOffline,
                    "The server closed the signaling channel.");
            }

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "Expected a binary frame.");
            }

            buffer.Write(_buffer, 0, result.Count);
            if (buffer.Length > ProtocolFrameHeader.Size + ProtocolConstants.MaxControlPayload)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "Incoming frame is too large.");
            }
        }
        while (!result.EndOfMessage);

        return ProtocolFrameCodec.Decode(buffer.ToArray());
    }

    private ulong ParseSessionId() =>
        string.IsNullOrEmpty(SessionId) ? 0 : Convert.ToUInt64(SessionId, 16);
}
