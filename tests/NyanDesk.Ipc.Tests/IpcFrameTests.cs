using System.Buffers.Binary;

namespace NyanDesk.Ipc.Tests;

public sealed class IpcFrameTests
{
    [Fact]
    public void WriteAndReadHeader_RoundTrips()
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        IpcFrame.WriteHeader(header, IpcMessageType.IdentityResult, 1234);

        Assert.True(IpcFrame.TryReadHeader(header, out IpcMessageType type, out int length, out _));
        Assert.Equal(IpcMessageType.IdentityResult, type);
        Assert.Equal(1234, length);
    }

    [Fact]
    public void WriteHeader_WritesBigEndianFields()
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        IpcFrame.WriteHeader(header, IpcMessageType.Ping, 0x00010203);

        Assert.Equal(0x4E, header[0]);
        Assert.Equal(0x44, header[1]);
        Assert.Equal(1, header[2]);
        Assert.Equal((byte)IpcMessageType.Ping, header[3]);
        Assert.Equal(0x00010203u, BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)));
    }

    [Fact]
    public void TryReadHeader_RejectsBadMagic()
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        IpcFrame.WriteHeader(header, IpcMessageType.Ping, 0);
        header[0] = (byte)'X';

        Assert.False(IpcFrame.TryReadHeader(header, out _, out _, out IpcProtocolError error));
        Assert.Equal(IpcProtocolError.BadMagic, error);
    }

    [Fact]
    public void TryReadHeader_RejectsUnsupportedVersion()
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        IpcFrame.WriteHeader(header, IpcMessageType.Ping, 0);
        header[2] = 2;

        Assert.False(IpcFrame.TryReadHeader(header, out _, out _, out IpcProtocolError error));
        Assert.Equal(IpcProtocolError.UnsupportedVersion, error);
    }

    [Fact]
    public void TryReadHeader_RejectsPayloadTooLarge()
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        IpcFrame.WriteHeader(header, IpcMessageType.Ping, 0);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), IpcConstants.MaxPayloadSize + 1u);

        Assert.False(IpcFrame.TryReadHeader(header, out _, out _, out IpcProtocolError error));
        Assert.Equal(IpcProtocolError.PayloadTooLarge, error);
    }

    [Fact]
    public void TryReadHeader_RejectsTruncatedHeader()
    {
        Assert.False(IpcFrame.TryReadHeader(new byte[7], out _, out _, out IpcProtocolError error));
        Assert.Equal(IpcProtocolError.Truncated, error);
    }

    [Fact]
    public void WriteHeader_RejectsInvalidPayloadLengths()
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        Assert.Throws<ArgumentOutOfRangeException>(() => IpcFrame.WriteHeader(header, IpcMessageType.Ping, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            IpcFrame.WriteHeader(header, IpcMessageType.Ping, IpcConstants.MaxPayloadSize + 1));
    }

    [Fact]
    public void WriteHeader_RejectsSmallDestination()
    {
        Assert.Throws<ArgumentException>(() => IpcFrame.WriteHeader(new byte[7], IpcMessageType.Ping, 0));
    }
}
