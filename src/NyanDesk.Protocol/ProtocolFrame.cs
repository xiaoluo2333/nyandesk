using System.Buffers.Binary;

namespace NyanDesk.Protocol;

/// <summary>
/// Common nd/1 frame header (Spec §17.3). All multi-byte fields are big-endian.
/// Layout: magic(2) version(1) type(1) flags(2) headerLen(1) payloadLen(3)
/// sessionId(8) sequence(8) timestampUs(8) streamId(4) reserved(4).
/// </summary>
public readonly record struct ProtocolFrameHeader
{
    /// <summary>Fixed header size in bytes.</summary>
    public const int Size = ProtocolConstants.HeaderSize;

    /// <summary>Frame type.</summary>
    public required FrameType Type { get; init; }

    /// <summary>Flag bits; unknown bits must be ignored by receivers.</summary>
    public ushort Flags { get; init; }

    /// <summary>Logical session identifier; 0 before a session exists.</summary>
    public ulong SessionId { get; init; }

    /// <summary>Monotonic per-direction sequence number.</summary>
    public ulong Sequence { get; init; }

    /// <summary>Monotonic clock in microseconds.</summary>
    public ulong TimestampMicroseconds { get; init; }

    /// <summary>Logical stream identifier.</summary>
    public uint StreamId { get; init; }

    /// <summary>Payload length encoded in the header.</summary>
    public uint PayloadLength { get; init; }

    /// <summary>Writes the header into <paramref name="destination"/>.</summary>
    public void WriteTo(Span<byte> destination)
    {
        if (destination.Length < Size)
        {
            throw new ArgumentException($"The destination must be at least {Size} bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt16BigEndian(destination, ProtocolConstants.Magic);
        destination[2] = ProtocolConstants.Version;
        destination[3] = (byte)Type;
        BinaryPrimitives.WriteUInt16BigEndian(destination[4..], Flags);
        destination[6] = Size;
        destination[7] = (byte)(PayloadLength >> 16);
        destination[8] = (byte)(PayloadLength >> 8);
        destination[9] = (byte)PayloadLength;
        BinaryPrimitives.WriteUInt64BigEndian(destination[10..], SessionId);
        BinaryPrimitives.WriteUInt64BigEndian(destination[18..], Sequence);
        BinaryPrimitives.WriteUInt64BigEndian(destination[26..], TimestampMicroseconds);
        BinaryPrimitives.WriteUInt32BigEndian(destination[34..], StreamId);
        BinaryPrimitives.WriteUInt32BigEndian(destination[38..], 0);
    }

    /// <summary>
    /// Parses a header. Returns <c>false</c> with a protocol error code when the
    /// frame is malformed or its version is unsupported.
    /// </summary>
    public static bool TryRead(
        ReadOnlySpan<byte> source,
        out ProtocolFrameHeader header,
        out ProtocolErrorCode error)
    {
        header = default;
        error = ProtocolErrorCode.Internal;

        if (source.Length < Size)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt16BigEndian(source) != ProtocolConstants.Magic)
        {
            return false;
        }

        if (source[2] != ProtocolConstants.Version)
        {
            error = ProtocolErrorCode.VersionMismatch;
            return false;
        }

        int headerLength = source[6];
        if (headerLength != Size)
        {
            // Extension headers are not defined in the first protocol revision.
            return false;
        }

        uint payloadLength = (uint)((source[7] << 16) | (source[8] << 8) | source[9]);
        if (payloadLength > ProtocolConstants.MaxEncodablePayload)
        {
            return false;
        }

        if (source.Length < headerLength || source.Length < headerLength + payloadLength)
        {
            return false;
        }

        header = new ProtocolFrameHeader
        {
            Type = (FrameType)source[3],
            Flags = BinaryPrimitives.ReadUInt16BigEndian(source[4..]),
            PayloadLength = payloadLength,
            SessionId = BinaryPrimitives.ReadUInt64BigEndian(source[10..]),
            Sequence = BinaryPrimitives.ReadUInt64BigEndian(source[18..]),
            TimestampMicroseconds = BinaryPrimitives.ReadUInt64BigEndian(source[26..]),
            StreamId = BinaryPrimitives.ReadUInt32BigEndian(source[34..]),
        };

        error = ProtocolErrorCode.None;
        return true;
    }

    /// <summary>Returns the total encoded size of a frame with <paramref name="payloadLength"/> bytes.</summary>
    public static int GetTotalLength(int payloadLength) => Size + payloadLength;
}

/// <summary>A decoded nd/1 frame with its payload copied out of the transport buffer.</summary>
public sealed record ProtocolFrame(ProtocolFrameHeader Header, byte[] Payload)
{
    /// <summary>Frame type shortcut.</summary>
    public FrameType Type => Header.Type;
}

/// <summary>Encodes and decodes single nd/1 frames carried as one message per transport unit.</summary>
public static class ProtocolFrameCodec
{
    /// <summary>Encodes a frame into a new array.</summary>
    public static byte[] Encode(
        FrameType type,
        ReadOnlySpan<byte> payload,
        ulong sessionId = 0,
        ulong sequence = 0,
        uint streamId = 0,
        ushort flags = 0,
        ulong? timestampMicroseconds = null)
    {
        if (payload.Length > ProtocolConstants.MaxEncodablePayload)
        {
            throw new ProtocolException(
                ProtocolErrorCode.Internal,
                $"Payload exceeds the maximum encodable size ({ProtocolConstants.MaxEncodablePayload} bytes).");
        }

        byte[] frame = new byte[ProtocolFrameHeader.Size + payload.Length];
        var header = new ProtocolFrameHeader
        {
            Type = type,
            Flags = flags,
            SessionId = sessionId,
            Sequence = sequence,
            TimestampMicroseconds = timestampMicroseconds ?? ProtocolClock.MonotonicMicroseconds(),
            StreamId = streamId,
            PayloadLength = (uint)payload.Length,
        };
        header.WriteTo(frame);
        payload.CopyTo(frame.AsSpan(ProtocolFrameHeader.Size));
        return frame;
    }

    /// <summary>Decodes exactly one frame; trailing bytes are rejected.</summary>
    public static ProtocolFrame Decode(ReadOnlyMemory<byte> message)
    {
        if (message.Length < ProtocolFrameHeader.Size)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Frame is shorter than the header.");
        }

        if (!ProtocolFrameHeader.TryRead(message.Span, out ProtocolFrameHeader header, out ProtocolErrorCode error))
        {
            throw new ProtocolException(error, "Frame header is invalid.");
        }

        int expected = ProtocolFrameHeader.Size + (int)header.PayloadLength;
        if (message.Length != expected)
        {
            throw new ProtocolException(
                ProtocolErrorCode.Internal,
                $"Frame length mismatch: expected {expected}, received {message.Length}.");
        }

        return new ProtocolFrame(header, message[ProtocolFrameHeader.Size..].ToArray());
    }

    /// <summary>Attempts to decode a frame without throwing.</summary>
    public static bool TryDecode(
        ReadOnlyMemory<byte> message,
        out ProtocolFrame? frame,
        out ProtocolErrorCode error)
    {
        frame = null;
        error = ProtocolErrorCode.Internal;
        if (message.Length < ProtocolFrameHeader.Size ||
            !ProtocolFrameHeader.TryRead(message.Span, out ProtocolFrameHeader header, out error))
        {
            return false;
        }

        int expected = ProtocolFrameHeader.Size + (int)header.PayloadLength;
        if (message.Length != expected)
        {
            return false;
        }

        frame = new ProtocolFrame(header, message[ProtocolFrameHeader.Size..].ToArray());
        return true;
    }
}

/// <summary>Monotonic microsecond clock used for frame timestamps.</summary>
public static class ProtocolClock
{
    private static readonly long StartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>Microseconds elapsed since process start.</summary>
    public static ulong MonotonicMicroseconds()
    {
        long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - StartTimestamp;
        double microseconds = elapsed * (1_000_000.0 / System.Diagnostics.Stopwatch.Frequency);
        return (ulong)microseconds;
    }
}
