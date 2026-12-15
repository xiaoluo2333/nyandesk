using System.Buffers.Binary;

namespace NyanDesk.Protocol.Media;

/// <summary>Video frame flag bits from Spec §17.6.</summary>
[Flags]
public enum VideoFrameFlags : ushort
{
    /// <summary>No flags.</summary>
    None = 0,

    /// <summary>Keyframe / IDR.</summary>
    Keyframe = 1,

    /// <summary>4:4:4 chroma.</summary>
    Chroma444 = 2,

    /// <summary>4:2:2 chroma.</summary>
    Chroma422 = 4,

    /// <summary>10-bit samples.</summary>
    TenBit = 8,

    /// <summary>HDR (PQ/HLG).</summary>
    Hdr = 16,

    /// <summary>Fragment starts a frame.</summary>
    FragmentStart = 32,

    /// <summary>Fragment ends a frame.</summary>
    FragmentEnd = 64,
}

/// <summary>
/// Splits encoded video frames into datagram-sized fragments and reassembles them
/// with a 200 ms deadline (Spec §17.6). A fragment payload stays at or below
/// 1024 bytes so the encrypted datagram fits the 1200-byte path MTU.
/// </summary>
public static class VideoFrameCodec
{
    /// <summary>Maximum encoded bytes carried by one fragment.</summary>
    public const int MaxFragmentPayload = 1024;

    /// <summary>Fragment header size in bytes.</summary>
    public const int HeaderSize = 18;

    /// <summary>Maximum reassembled frame size (16 MiB, Spec §17.1).</summary>
    public const int MaxFrameSize = 16 * 1024 * 1024;

    /// <summary>Time after which an incomplete frame is dropped.</summary>
    public static TimeSpan ReassemblyTimeout => TimeSpan.FromMilliseconds(200);

    /// <summary>Splits <paramref name="frame"/> into fragments ready for encryption.</summary>
    public static IReadOnlyList<byte[]> Fragment(ulong frameId, ReadOnlySpan<byte> frame, ushort frameFlags = 0)
    {
        if (frame.Length == 0 || frame.Length > MaxFrameSize)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Video frame size is outside 1 byte–16 MiB.");
        }

        int count = (frame.Length + MaxFragmentPayload - 1) / MaxFragmentPayload;
        if (count > ushort.MaxValue)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Video frame needs too many fragments.");
        }

        var fragments = new List<byte[]>(count);
        for (int index = 0; index < count; index++)
        {
            int offset = index * MaxFragmentPayload;
            int length = Math.Min(MaxFragmentPayload, frame.Length - offset);
            byte[] fragment = new byte[HeaderSize + length];

            BinaryPrimitives.WriteUInt64BigEndian(fragment, frameId);
            BinaryPrimitives.WriteUInt16BigEndian(fragment.AsSpan(8), (ushort)index);
            BinaryPrimitives.WriteUInt16BigEndian(fragment.AsSpan(10), (ushort)count);
            BinaryPrimitives.WriteUInt32BigEndian(fragment.AsSpan(12), (uint)frame.Length);

            ushort flags = frameFlags;
            if (index == 0)
            {
                flags |= (ushort)VideoFrameFlags.FragmentStart;
            }

            if (index == count - 1)
            {
                flags |= (ushort)VideoFrameFlags.FragmentEnd;
            }

            BinaryPrimitives.WriteUInt16BigEndian(fragment.AsSpan(16), flags);
            frame.Slice(offset, length).CopyTo(fragment.AsSpan(HeaderSize));
            fragments.Add(fragment);
        }

        return fragments;
    }

    /// <summary>Parses a fragment header without copying the payload.</summary>
    public static bool TryReadHeader(
        ReadOnlySpan<byte> fragment,
        out ulong frameId,
        out ushort index,
        out ushort count,
        out uint frameSize,
        out ushort flags)
    {
        frameId = 0;
        index = 0;
        count = 0;
        frameSize = 0;
        flags = 0;

        if (fragment.Length < HeaderSize || fragment.Length > HeaderSize + MaxFragmentPayload)
        {
            return false;
        }

        frameId = BinaryPrimitives.ReadUInt64BigEndian(fragment);
        index = BinaryPrimitives.ReadUInt16BigEndian(fragment[8..]);
        count = BinaryPrimitives.ReadUInt16BigEndian(fragment[10..]);
        frameSize = BinaryPrimitives.ReadUInt32BigEndian(fragment[12..]);
        flags = BinaryPrimitives.ReadUInt16BigEndian(fragment[16..]);

        return count != 0 && index < count && frameSize is > 0 and <= MaxFrameSize;
    }
}

/// <summary>Reassembles video frames from fragments and enforces the 200 ms deadline.</summary>
public sealed class VideoFrameReassembler
{
    private readonly Dictionary<ulong, PendingFrame> _pending = [];
    private readonly Func<long> _clock;

    /// <summary>Creates a reassembler using millisecond timestamps.</summary>
    public VideoFrameReassembler(Func<long>? clock = null)
    {
        _clock = clock ?? (() => Environment.TickCount64);
    }

    /// <summary>Frames abandoned because they were incomplete after the timeout.</summary>
    public int DroppedFrames { get; private set; }

    /// <summary>Adds a fragment and returns the complete frame when the last piece arrives.</summary>
    public byte[]? Add(ReadOnlySpan<byte> fragment)
    {
        if (!VideoFrameCodec.TryReadHeader(fragment, out ulong frameId, out ushort index, out ushort count,
                out uint frameSize, out _))
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Malformed video fragment.");
        }

        PruneExpired();
        long now = _clock();

        if (!_pending.TryGetValue(frameId, out PendingFrame? pending))
        {
            pending = new PendingFrame(frameSize, count, now);
            _pending[frameId] = pending;
        }
        else if (pending.FrameSize != frameSize || pending.Count != count)
        {
            _pending.Remove(frameId);
            throw new ProtocolException(ProtocolErrorCode.Internal, "Video fragment metadata mismatch.");
        }

        pending.LastSeen = now;
        if (pending.Parts[index] is null)
        {
            pending.Parts[index] = fragment[VideoFrameCodec.HeaderSize..].ToArray();
            pending.Received++;
            pending.ReceivedBytes += fragment.Length - VideoFrameCodec.HeaderSize;
        }

        if (pending.Received != count)
        {
            return null;
        }

        _pending.Remove(frameId);
        byte[] frame = new byte[frameSize];
        int offset = 0;
        for (int i = 0; i < count; i++)
        {
            byte[] part = pending.Parts[i]!;
            part.CopyTo(frame, offset);
            offset += part.Length;
        }

        return offset == frameSize ? frame : null;
    }

    private void PruneExpired()
    {
        long now = _clock();
        var expired = new List<ulong>();
        foreach ((ulong frameId, PendingFrame pending) in _pending)
        {
            if (now - pending.FirstSeen > VideoFrameCodec.ReassemblyTimeout.TotalMilliseconds)
            {
                expired.Add(frameId);
            }
        }

        foreach (ulong frameId in expired)
        {
            _pending.Remove(frameId);
            DroppedFrames++;
        }
    }

    private sealed class PendingFrame
    {
        public PendingFrame(uint frameSize, ushort count, long now)
        {
            FrameSize = frameSize;
            Count = count;
            Parts = new byte[count][];
            FirstSeen = now;
            LastSeen = now;
        }

        public uint FrameSize { get; }

        public ushort Count { get; }

        public byte[]?[] Parts { get; }

        public int Received { get; set; }

        public int ReceivedBytes { get; set; }

        public long FirstSeen { get; }

        public long LastSeen { get; set; }
    }
}
