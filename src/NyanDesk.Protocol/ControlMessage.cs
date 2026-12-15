using System.Text.Json;
using System.Text.Json.Serialization;

namespace NyanDesk.Protocol;

/// <summary>
/// JSON control message carried inside a single nd/1 frame. The envelope keeps a
/// stable shape so new message types can be added without breaking peers.
/// </summary>
public sealed record ControlMessage
{
    /// <summary>Message type, for example <c>signal.hello</c>.</summary>
    public required string Type { get; init; }

    /// <summary>Optional request identifier echoed by the reply.</summary>
    public string? Id { get; init; }

    /// <summary>Identifier of the message this one replies to.</summary>
    public string? ReplyTo { get; init; }

    /// <summary>Sender clock in UTC; informational only.</summary>
    public DateTimeOffset SentAt { get; init; }

    /// <summary>Type-specific payload.</summary>
    public JsonElement Payload { get; init; }
}

/// <summary>Well-known control message type names.</summary>
public static class ControlMessageTypes
{
    /// <summary>Client introduces itself after the WebSocket is authenticated.</summary>
    public const string SignalHello = "signal.hello";

    /// <summary>Server accepted the client.</summary>
    public const string SignalHelloAck = "signal.hello_ack";

    /// <summary>Heartbeat request.</summary>
    public const string SignalPing = "signal.ping";

    /// <summary>Heartbeat response.</summary>
    public const string SignalPong = "signal.pong";

    /// <summary>Peer-to-peer signaling envelope routed by the server within a session.</summary>
    public const string SignalPeer = "signal.peer";

    /// <summary>Server notice that a host came online or went offline.</summary>
    public const string SignalPresence = "signal.presence";

    /// <summary>Error reply; carries <see cref="ErrorPayload"/>.</summary>
    public const string SignalError = "signal.error";
}

/// <summary>Serialization helpers for control messages.</summary>
public static class ControlMessageCodec
{
    /// <summary>Options used for all control JSON on the wire.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 16,
    };

    /// <summary>Creates a message with a typed payload.</summary>
    public static ControlMessage Create<T>(string type, T payload, string? id = null, string? replyTo = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        return new ControlMessage
        {
            Type = type,
            Id = id,
            ReplyTo = replyTo,
            SentAt = DateTimeOffset.UtcNow,
            Payload = JsonSerializer.SerializeToElement(payload, Options),
        };
    }

    /// <summary>Serializes a message to UTF-8 JSON.</summary>
    public static byte[] Serialize(ControlMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return JsonSerializer.SerializeToUtf8Bytes(message, Options);
    }

    /// <summary>Deserializes a control message and validates basic invariants.</summary>
    public static ControlMessage Deserialize(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > ProtocolConstants.MaxJsonMessageBytes)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Control message is too large.");
        }

        ControlMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<ControlMessage>(payload, Options);
        }
        catch (JsonException ex)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Control message JSON is malformed.", ex);
        }

        if (message is null || string.IsNullOrWhiteSpace(message.Type))
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Control message has no type.");
        }

        return message;
    }

    /// <summary>Reads the payload as <typeparamref name="T"/>.</summary>
    public static T ReadPayload<T>(ControlMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        T? value;
        try
        {
            value = message.Payload.Deserialize<T>(Options);
        }
        catch (JsonException ex)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Control payload is malformed.", ex);
        }

        return value ?? throw new ProtocolException(ProtocolErrorCode.Internal, "Control payload is empty.");
    }
}

/// <summary>Payload for <see cref="ControlMessageTypes.SignalHello"/>.</summary>
public sealed record SignalHelloPayload(
    [property: JsonRequired] string Protocol,
    [property: JsonRequired] string DeviceCode,
    [property: JsonRequired] string Role,
    [property: JsonRequired] string PublicKeyBase64);

/// <summary>Payload for <see cref="ControlMessageTypes.SignalHelloAck"/>.</summary>
public sealed record SignalHelloAckPayload(
    [property: JsonRequired] string Protocol,
    [property: JsonRequired] string SessionId,
    [property: JsonRequired] string ServerVersion,
    [property: JsonRequired] DateTimeOffset ServerTimeUtc);

/// <summary>Payload for ping messages.</summary>
public sealed record SignalPingPayload([property: JsonRequired] long Nonce);

/// <summary>Payload for pong messages.</summary>
public sealed record SignalPongPayload(
    [property: JsonRequired] long Nonce,
    [property: JsonRequired] DateTimeOffset ServerTimeUtc);

/// <summary>Payload for error replies.</summary>
public sealed record ErrorPayload(
    [property: JsonRequired] int Code,
    [property: JsonRequired] string Message,
    string? DiagnosticId);

/// <summary>
/// Payload for <see cref="ControlMessageTypes.SignalPeer"/>. The controller sends
/// <see cref="TargetDeviceCode"/>; the server rewrites it into
/// <see cref="FromDeviceCode"/> for the receiver.
/// </summary>
public sealed record SignalPeerPayload(
    [property: JsonRequired] string Kind,
    [property: JsonRequired] JsonElement Body,
    string? TargetDeviceCode,
    string? FromDeviceCode,
    string? SessionId);

/// <summary>Payload for <see cref="ControlMessageTypes.SignalPresence"/>.</summary>
public sealed record SignalPresencePayload(
    [property: JsonRequired] string DeviceCode,
    [property: JsonRequired] bool Online,
    [property: JsonRequired] string Role);

