using System.Buffers.Binary;
using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using NyanDesk.Protocol;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Sessions;

namespace NyanDesk.Server.Signal;

/// <summary>
/// Serves a single authenticated signaling WebSocket. Every binary message carries
/// exactly one nd/1 frame; HELLO negotiates the session, PING/PONG keeps it alive,
/// <c>signal.peer</c> routes envelopes inside an approved session and anything else
/// is answered with an ERROR frame.
/// </summary>
public sealed class SignalConnection
{
    private const int ReceiveBufferSize = 8 * 1024;
    private const int MaxMessageBytes = ProtocolConstants.HeaderSize + ProtocolConstants.MaxControlPayload;

    private readonly WebSocket _socket;
    private readonly ServerToken _token;
    private readonly ServerOptions _options;
    private readonly SessionStore _sessions;
    private readonly SignalHub _hub;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private ulong _sessionId;
    private ulong _sequence;
    private Guid? _peerId;
    private string _role = "unknown";

    /// <summary>Creates a handler for an accepted socket.</summary>
    public SignalConnection(
        WebSocket socket,
        ServerToken token,
        ServerOptions options,
        SessionStore sessions,
        SignalHub hub,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(logger);
        _socket = socket;
        _token = token;
        _options = options;
        _sessions = sessions;
        _hub = hub;
        _logger = logger;
    }

    /// <summary>Runs the receive loop until the peer disconnects, idles out or misbehaves.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            while (_socket.State == WebSocketState.Open)
            {
                idleCts.CancelAfter(_options.IdleTimeout);

                InboundMessage? message;
                try
                {
                    message = await ReceiveAsync(idleCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogInformation(
                        "Signaling connection for device {DeviceCode} closed after {IdleTimeout} of inactivity.",
                        _token.DeviceCode,
                        _options.IdleTimeout);
                    _socket.Abort();
                    return;
                }

                if (message is null)
                {
                    return;
                }

                if (!await HandleMessageAsync(message, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (WebSocketException ex)
        {
            _logger.LogDebug(ex, "Signaling connection for device {DeviceCode} ended unexpectedly.", _token.DeviceCode);
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("Signaling connection for device {DeviceCode} was cancelled.", _token.DeviceCode);
        }
        finally
        {
            if (_peerId is { } peerId)
            {
                _hub.Unregister(_token.DeviceCode, peerId);
                _peerId = null;
            }
        }
    }

    private async Task<bool> HandleMessageAsync(InboundMessage message, CancellationToken cancellationToken)
    {
        if (message.Type != WebSocketMessageType.Binary || message.TooLarge)
        {
            _logger.LogInformation("Rejected a non-binary or oversized signaling message.");
            await SendErrorAndCloseAsync(
                ProtocolErrorCode.Internal,
                "malformed frame",
                WebSocketCloseStatus.InvalidPayloadData,
                cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (!ProtocolFrameCodec.TryDecode(message.Payload, out ProtocolFrame? frame, out ProtocolErrorCode decodeError) ||
            frame is null)
        {
            _logger.LogInformation("Rejected a malformed signaling frame ({ErrorCode}).", decodeError);
            await SendErrorAndCloseAsync(
                ProtocolErrorCode.Internal,
                "malformed frame",
                WebSocketCloseStatus.InvalidPayloadData,
                cancellationToken).ConfigureAwait(false);
            return false;
        }

        switch (frame.Type)
        {
            case FrameType.Hello:
                return await HandleHelloAsync(frame, cancellationToken).ConfigureAwait(false);

            case FrameType.Ping:
                return await HandlePingAsync(frame, cancellationToken).ConfigureAwait(false);

            case FrameType.Pong:
                return true;

            case FrameType.Signal:
                return await HandlePeerAsync(frame, cancellationToken).ConfigureAwait(false);

            case FrameType.Disconnect:
                _logger.LogInformation("Device {DeviceCode} requested disconnect.", _token.DeviceCode);
                await CloseAsync(WebSocketCloseStatus.NormalClosure, "disconnect", cancellationToken).ConfigureAwait(false);
                return false;

            case FrameType.Error:
                _logger.LogInformation("Device {DeviceCode} reported a protocol error.", _token.DeviceCode);
                return true;

            default:
                await SendAsync(
                    FrameType.Error,
                    ControlMessageCodec.Create(
                        ControlMessageTypes.SignalError,
                        new ErrorPayload((int)ProtocolErrorCode.Internal, "unsupported frame type", null)),
                    cancellationToken).ConfigureAwait(false);
                return true;
        }
    }

    private async Task<bool> HandleHelloAsync(ProtocolFrame frame, CancellationToken cancellationToken)
    {
        ControlMessage? message = TryReadControlMessage(frame);
        SignalHelloPayload? hello = message is null || message.Type != ControlMessageTypes.SignalHello
            ? null
            : TryReadPayload<SignalHelloPayload>(message);

        if (hello is null)
        {
            await SendErrorAndCloseAsync(
                ProtocolErrorCode.Internal,
                "malformed frame",
                WebSocketCloseStatus.InvalidPayloadData,
                cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (!string.Equals(hello.Protocol, ProtocolConstants.VersionLabel, StringComparison.Ordinal))
        {
            _logger.LogInformation("Device {DeviceCode} requested an unsupported protocol version.", _token.DeviceCode);
            await SendErrorAndCloseAsync(
                ProtocolErrorCode.VersionMismatch,
                "incompatible protocol version",
                WebSocketCloseStatus.ProtocolError,
                cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (!string.Equals(hello.DeviceCode, _token.DeviceCode, StringComparison.Ordinal))
        {
            _logger.LogWarning("Signaling HELLO device code does not match the token binding.");
            await SendErrorAndCloseAsync(
                ProtocolErrorCode.AuthFailed,
                "authentication failed",
                WebSocketCloseStatus.PolicyViolation,
                cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (_sessionId == 0)
        {
            _sessionId = CreateSessionId();
        }

        _role = hello.Role;
        if (_peerId is null)
        {
            _peerId = _hub.Register(_token.DeviceCode, hello.Role, SendControlAsync);
        }

        string sessionId = _sessionId.ToString("x16", CultureInfo.InvariantCulture);
        await SendAsync(
            FrameType.Hello,
            ControlMessageCodec.Create(
                ControlMessageTypes.SignalHelloAck,
                new SignalHelloAckPayload(ProtocolConstants.VersionLabel, sessionId, _options.Version, ServerTime.UtcNow)),
            cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Signaling session {SessionId} established for device {DeviceCode} with role {Role}.",
            sessionId,
            _token.DeviceCode,
            _role);
        return true;
    }

    private async Task<bool> HandlePingAsync(ProtocolFrame frame, CancellationToken cancellationToken)
    {
        ControlMessage? message = TryReadControlMessage(frame);
        SignalPingPayload? ping = message is null || message.Type != ControlMessageTypes.SignalPing
            ? null
            : TryReadPayload<SignalPingPayload>(message);

        if (ping is null)
        {
            await SendErrorAndCloseAsync(
                ProtocolErrorCode.Internal,
                "malformed frame",
                WebSocketCloseStatus.InvalidPayloadData,
                cancellationToken).ConfigureAwait(false);
            return false;
        }

        await SendAsync(
            FrameType.Pong,
            ControlMessageCodec.Create(
                ControlMessageTypes.SignalPong,
                new SignalPongPayload(ping.Nonce, ServerTime.UtcNow)),
            cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> HandlePeerAsync(ProtocolFrame frame, CancellationToken cancellationToken)
    {
        ControlMessage? message = TryReadControlMessage(frame);
        SignalPeerPayload? peer = message is null || message.Type != ControlMessageTypes.SignalPeer
            ? null
            : TryReadPayload<SignalPeerPayload>(message);

        if (peer is null || string.IsNullOrWhiteSpace(peer.Kind) || string.IsNullOrWhiteSpace(peer.TargetDeviceCode))
        {
            await SendErrorAndCloseAsync(
                ProtocolErrorCode.Internal,
                "malformed signaling envelope",
                WebSocketCloseStatus.InvalidPayloadData,
                cancellationToken).ConfigureAwait(false);
            return false;
        }

        string target = peer.TargetDeviceCode;
        if (string.Equals(target, _token.DeviceCode, StringComparison.Ordinal))
        {
            await SendAsync(
                FrameType.Error,
                ControlMessageCodec.Create(
                    ControlMessageTypes.SignalError,
                    new ErrorPayload((int)ProtocolErrorCode.Internal, "cannot route to self", null)),
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        DateTimeOffset now = ServerTime.UtcNow;
        if (!_sessions.HasPair(_token.DeviceCode, target, now))
        {
            _logger.LogInformation(
                "Rejected signaling route from {Source} to {Target}: no shared session.",
                _token.DeviceCode,
                target);
            await SendAsync(
                FrameType.Error,
                ControlMessageCodec.Create(
                    ControlMessageTypes.SignalError,
                    new ErrorPayload((int)ProtocolErrorCode.PermissionDenied, "no shared session", null)),
                cancellationToken).ConfigureAwait(false);
            return true;
        }

        var delivered = ControlMessageCodec.Create(
            ControlMessageTypes.SignalPeer,
            new SignalPeerPayload(peer.Kind, peer.Body, null, _token.DeviceCode, peer.SessionId));

        if (!await _hub.SendAsync(target, delivered).ConfigureAwait(false))
        {
            await SendAsync(
                FrameType.Error,
                ControlMessageCodec.Create(
                    ControlMessageTypes.SignalError,
                    new ErrorPayload((int)ProtocolErrorCode.DeviceOffline, "target device is offline", null)),
                cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private static ControlMessage? TryReadControlMessage(ProtocolFrame frame)    {
        try
        {
            return ControlMessageCodec.Deserialize(frame.Payload);
        }
        catch (ProtocolException)
        {
            return null;
        }
    }

    private static T? TryReadPayload<T>(ControlMessage message)
        where T : class
    {
        try
        {
            return ControlMessageCodec.ReadPayload<T>(message);
        }
        catch (ProtocolException)
        {
            return null;
        }
    }

    private static ulong CreateSessionId()
    {
        ulong value = BinaryPrimitives.ReadUInt64BigEndian(RandomNumberGenerator.GetBytes(8));
        return value == 0 ? 1UL : value;
    }

    private async Task SendErrorAndCloseAsync(
        ProtocolErrorCode code,
        string description,
        WebSocketCloseStatus closeStatus,
        CancellationToken cancellationToken)
    {
        await SendAsync(
            FrameType.Error,
            ControlMessageCodec.Create(
                ControlMessageTypes.SignalError,
                new ErrorPayload((int)code, description, null)),
            cancellationToken).ConfigureAwait(false);

        await CloseAsync(closeStatus, description, cancellationToken).ConfigureAwait(false);
    }

    private async Task SendAsync(FrameType type, ControlMessage message, CancellationToken cancellationToken)
    {
        if (_socket.State != WebSocketState.Open)
        {
            return;
        }

        byte[] payload = ControlMessageCodec.Serialize(message);
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_socket.State != WebSocketState.Open)
            {
                return;
            }

            _sequence++;
            byte[] frame = ProtocolFrameCodec.Encode(type, payload, _sessionId, _sequence);
            await _socket
                .SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    /// <summary>Pushes a server-originated control message to this connection.</summary>
    internal Task SendControlAsync(ControlMessage message) =>
        SendAsync(FrameType.Signal, message, CancellationToken.None);

    private async Task CloseAsync(
        WebSocketCloseStatus status,
        string description,
        CancellationToken cancellationToken)
    {
        if (_socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        using var closeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        closeCts.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            await _socket.CloseOutputAsync(status, description, closeCts.Token).ConfigureAwait(false);
        }
        catch (WebSocketException ex)
        {
            _logger.LogDebug(ex, "Closing the signaling socket failed.");
        }
        catch (OperationCanceledException)
        {
            _socket.Abort();
        }
    }

    private async Task<InboundMessage?> ReceiveAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[ReceiveBufferSize];
        using var message = new MemoryStream();

        while (true)
        {
            WebSocketReceiveResult result = await _socket
                .ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken)
                .ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (_socket.State == WebSocketState.CloseReceived)
                {
                    await _socket
                        .CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None)
                        .ConfigureAwait(false);
                }

                return null;
            }

            if (message.Length + result.Count > MaxMessageBytes)
            {
                return new InboundMessage(result.MessageType, [], TooLarge: true);
            }

            message.Write(buffer, 0, result.Count);

            if (result.EndOfMessage)
            {
                return new InboundMessage(result.MessageType, message.ToArray(), TooLarge: false);
            }
        }
    }

    private sealed record InboundMessage(WebSocketMessageType Type, byte[] Payload, bool TooLarge);
}
