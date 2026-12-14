using System.Buffers.Binary;
using System.Text;

namespace NyanDesk.Protocol.Tests;

public sealed class ProtocolFrameTests
{
    [Fact]
    public void Encode_ThenDecode_RoundTripsHeaderAndPayload()
    {
        byte[] payload = Encoding.UTF8.GetBytes("hello nd/1");
        byte[] frame = ProtocolFrameCodec.Encode(
            FrameType.Hello,
            payload,
            sessionId: 0x0102030405060708,
            sequence: 42,
            streamId: 7,
            flags: 0b101,
            timestampMicroseconds: 123456789);

        Assert.Equal(ProtocolFrameHeader.Size + payload.Length, frame.Length);

        ProtocolFrame decoded = ProtocolFrameCodec.Decode(frame);

        Assert.Equal(FrameType.Hello, decoded.Type);
        Assert.Equal(0x0102030405060708UL, decoded.Header.SessionId);
        Assert.Equal(42UL, decoded.Header.Sequence);
        Assert.Equal(7U, decoded.Header.StreamId);
        Assert.Equal((ushort)0b101, decoded.Header.Flags);
        Assert.Equal(123456789UL, decoded.Header.TimestampMicroseconds);
        Assert.Equal(payload, decoded.Payload);

        // Magic and version live in the first three bytes, big-endian on the wire.
        Assert.Equal(ProtocolConstants.Magic, BinaryPrimitives.ReadUInt16BigEndian(frame));
        Assert.Equal(ProtocolConstants.Version, frame[2]);
    }

    [Fact]
    public void TryRead_RejectsWrongMagic()
    {
        byte[] frame = ProtocolFrameCodec.Encode(FrameType.Ping, ReadOnlySpan<byte>.Empty);
        frame[0] = 0x00;

        Assert.False(ProtocolFrameHeader.TryRead(frame, out _, out ProtocolErrorCode error));
        Assert.Equal(ProtocolErrorCode.Internal, error);
    }

    [Fact]
    public void TryRead_ReportsVersionMismatch()
    {
        byte[] frame = ProtocolFrameCodec.Encode(FrameType.Ping, ReadOnlySpan<byte>.Empty);
        frame[2] = 99;

        Assert.False(ProtocolFrameHeader.TryRead(frame, out _, out ProtocolErrorCode error));
        Assert.Equal(ProtocolErrorCode.VersionMismatch, error);
    }

    [Fact]
    public void Decode_RejectsTruncatedFrame()
    {
        byte[] frame = ProtocolFrameCodec.Encode(FrameType.Ping, new byte[] { 1, 2, 3 });

        Assert.Throws<ProtocolException>(() => ProtocolFrameCodec.Decode(frame.AsMemory(0, frame.Length - 1)));
    }

    [Fact]
    public void Decode_RejectsTrailingBytes()
    {
        byte[] frame = ProtocolFrameCodec.Encode(FrameType.Ping, ReadOnlySpan<byte>.Empty);
        byte[] padded = [.. frame, 0x00];

        Assert.Throws<ProtocolException>(() => ProtocolFrameCodec.Decode(padded));
    }

    [Fact]
    public void Decode_RejectsHeaderOnlyFrameWithPayloadLength()
    {
        byte[] frame = ProtocolFrameCodec.Encode(FrameType.Ping, new byte[5]);
        frame[9] = 9; // claim a longer payload than the buffer holds

        Assert.Throws<ProtocolException>(() => ProtocolFrameCodec.Decode(frame));
    }

    [Fact]
    public void Encode_RejectsOversizedPayload()
    {
        Assert.Throws<ProtocolException>(() =>
            ProtocolFrameCodec.Encode(FrameType.Video, new byte[ProtocolConstants.MaxEncodablePayload + 1]));
    }

    [Theory]
    [InlineData(FrameType.Hello, 0x01)]
    [InlineData(FrameType.Auth, 0x02)]
    [InlineData(FrameType.AuthOk, 0x03)]
    [InlineData(FrameType.AuthFail, 0x04)]
    [InlineData(FrameType.Ping, 0x51)]
    [InlineData(FrameType.Pong, 0x52)]
    [InlineData(FrameType.Disconnect, 0x60)]
    [InlineData(FrameType.Error, 0x7F)]
    public void FrameType_NumericValuesMatchSpec(FrameType type, byte expected)
    {
        Assert.Equal(expected, (byte)type);
    }
}
