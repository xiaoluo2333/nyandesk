using System.Buffers.Binary;

namespace NyanDesk.Ipc;

/// <summary>Encodes and decodes the fixed 8-byte local IPC frame header.</summary>
public static class IpcFrame
{
    /// <summary>Writes a header into <paramref name="destination"/>.</summary>
    public static void WriteHeader(Span<byte> destination, IpcMessageType type, int payloadLength)
    {
        if (destination.Length < IpcConstants.HeaderSize)
        {
            throw new ArgumentException("Destination is smaller than the IPC header.", nameof(destination));
        }

        if (payloadLength < 0 || payloadLength > IpcConstants.MaxPayloadSize)
        {
            throw new ArgumentOutOfRangeException(nameof(payloadLength));
        }

        BinaryPrimitives.WriteUInt16BigEndian(destination, IpcConstants.Magic);
        destination[2] = IpcConstants.Version;
        destination[3] = (byte)type;
        BinaryPrimitives.WriteUInt32BigEndian(destination[4..], (uint)payloadLength);
    }

    /// <summary>Parses a header. Returns <c>false</c> with a classified error for invalid input.</summary>
    public static bool TryReadHeader(
        ReadOnlySpan<byte> header,
        out IpcMessageType type,
        out int payloadLength,
        out IpcProtocolError error)
    {
        type = default;
        payloadLength = 0;
        error = default;

        if (header.Length < IpcConstants.HeaderSize)
        {
            error = IpcProtocolError.Truncated;
            return false;
        }

        if (BinaryPrimitives.ReadUInt16BigEndian(header) != IpcConstants.Magic)
        {
            error = IpcProtocolError.BadMagic;
            return false;
        }

        if (header[2] != IpcConstants.Version)
        {
            error = IpcProtocolError.UnsupportedVersion;
            return false;
        }

        uint declared = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        if (declared > IpcConstants.MaxPayloadSize)
        {
            error = IpcProtocolError.PayloadTooLarge;
            return false;
        }

        type = (IpcMessageType)header[3];
        payloadLength = (int)declared;
        return true;
    }
}
