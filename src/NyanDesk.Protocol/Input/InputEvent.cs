using System.Buffers.Binary;
using System.Text;

namespace NyanDesk.Protocol.Input;

/// <summary>Input event kinds from Spec §17.8.</summary>
public enum InputEventKind : byte
{
    /// <summary>Absolute or relative pointer movement.</summary>
    MouseMove = 1,

    /// <summary>Mouse button transition.</summary>
    MouseButton = 2,

    /// <summary>Wheel scroll.</summary>
    Wheel = 3,

    /// <summary>Keyboard key transition.</summary>
    Key = 4,

    /// <summary>Unicode text injection.</summary>
    Text = 5,

    /// <summary>Touch contact.</summary>
    Touch = 6,

    /// <summary>Gamepad state mapped to keyboard/mouse.</summary>
    GamepadMap = 7,
}

/// <summary>Input event flags.</summary>
[Flags]
public enum InputEventFlags : byte
{
    /// <summary>No flags.</summary>
    None = 0,

    /// <summary>Coordinates are absolute (0–65535) rather than relative.</summary>
    Absolute = 1,

    /// <summary>Button or key is pressed; otherwise released.</summary>
    Pressed = 2,

    /// <summary>Auto-repeat key event.</summary>
    Repeat = 4,

    /// <summary>Touch contact ended.</summary>
    TouchEnd = 8,
}

/// <summary>One input event (Spec §17.8). Coordinates use the 0–65535 normalized space.</summary>
public sealed record InputEvent
{
    /// <summary>Event kind.</summary>
    public required InputEventKind Kind { get; init; }

    /// <summary>Event flags.</summary>
    public InputEventFlags Flags { get; init; }

    /// <summary>Normalized X coordinate or relative delta.</summary>
    public ushort X { get; init; }

    /// <summary>Normalized Y coordinate or relative delta.</summary>
    public ushort Y { get; init; }

    /// <summary>Horizontal wheel delta as a signed 16-bit value.</summary>
    public short WheelHorizontal { get; init; }

    /// <summary>Vertical wheel delta as a signed 16-bit value.</summary>
    public short WheelVertical { get; init; }

    /// <summary>Mouse button bitmask.</summary>
    public uint Buttons { get; init; }

    /// <summary>Virtual key code or scan code.</summary>
    public uint KeyCode { get; init; }

    /// <summary>Modifier bitmask (Ctrl/Alt/Shift/Win).</summary>
    public uint Modifiers { get; init; }

    /// <summary>Unicode text for <see cref="InputEventKind.Text"/>.</summary>
    public string? Text { get; init; }
}

/// <summary>
/// Binary codec for input datagrams: one count byte followed by fixed 26-byte
/// records plus UTF-8 text. At most 64 events per datagram (Spec §17.8).
/// </summary>
public static class InputEventCodec
{
    /// <summary>Maximum events per datagram.</summary>
    public const int MaxEvents = 64;

    /// <summary>Maximum UTF-8 text payload per event.</summary>
    public const int MaxTextBytes = 64;

    private const int RecordSize = 26;

    /// <summary>Encodes events into a datagram payload.</summary>
    public static byte[] Encode(ReadOnlySpan<InputEvent> events)
    {
        if (events.Length == 0 || events.Length > MaxEvents)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, $"Input datagrams must carry 1–{MaxEvents} events.");
        }

        byte[][] texts = new byte[events.Length][];
        int size = 1;
        for (int i = 0; i < events.Length; i++)
        {
            string? text = events[i].Text;
            texts[i] = text is null ? [] : Encoding.UTF8.GetBytes(text);
            if (texts[i].Length > MaxTextBytes)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "Input text exceeds 64 bytes.");
            }

            size += RecordSize + texts[i].Length;
        }

        byte[] buffer = new byte[size];
        buffer[0] = (byte)events.Length;
        int offset = 1;
        for (int i = 0; i < events.Length; i++)
        {
            InputEvent item = events[i];
            buffer[offset] = (byte)item.Kind;
            buffer[offset + 1] = (byte)item.Flags;
            BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset + 2), item.X);
            BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset + 4), item.Y);
            BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(offset + 6), item.WheelHorizontal);
            BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(offset + 8), item.WheelVertical);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset + 10), item.Buttons);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset + 14), item.KeyCode);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset + 18), item.Modifiers);
            BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset + 22), (ushort)texts[i].Length);
            BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset + 24), 0);
            texts[i].CopyTo(buffer.AsSpan(offset + RecordSize));
            offset += RecordSize + texts[i].Length;
        }

        return buffer;
    }

    /// <summary>Decodes a datagram payload; malformed input is rejected.</summary>
    public static InputEvent[] Decode(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 1)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Input datagram is empty.");
        }

        int count = payload[0];
        if (count is 0 or > MaxEvents)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Input datagram event count is invalid.");
        }

        var events = new InputEvent[count];
        int offset = 1;
        for (int i = 0; i < count; i++)
        {
            if (offset + RecordSize > payload.Length)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "Input datagram is truncated.");
            }

            int textLength = BinaryPrimitives.ReadUInt16BigEndian(payload[(offset + 22)..]);
            if (textLength > MaxTextBytes || offset + RecordSize + textLength > payload.Length)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "Input text length is invalid.");
            }

            var kind = (InputEventKind)payload[offset];
            if (kind is < InputEventKind.MouseMove or > InputEventKind.GamepadMap)
            {
                throw new ProtocolException(ProtocolErrorCode.Internal, "Unknown input event kind.");
            }

            string? text = textLength == 0
                ? null
                : Encoding.UTF8.GetString(payload.Slice(offset + RecordSize, textLength));

            events[i] = new InputEvent
            {
                Kind = kind,
                Flags = (InputEventFlags)payload[offset + 1],
                X = BinaryPrimitives.ReadUInt16BigEndian(payload[(offset + 2)..]),
                Y = BinaryPrimitives.ReadUInt16BigEndian(payload[(offset + 4)..]),
                WheelHorizontal = BinaryPrimitives.ReadInt16BigEndian(payload[(offset + 6)..]),
                WheelVertical = BinaryPrimitives.ReadInt16BigEndian(payload[(offset + 8)..]),
                Buttons = BinaryPrimitives.ReadUInt32BigEndian(payload[(offset + 10)..]),
                KeyCode = BinaryPrimitives.ReadUInt32BigEndian(payload[(offset + 14)..]),
                Modifiers = BinaryPrimitives.ReadUInt32BigEndian(payload[(offset + 18)..]),
                Text = text,
            };

            offset += RecordSize + textLength;
        }

        if (offset != payload.Length)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Input datagram has trailing bytes.");
        }

        return events;
    }
}
