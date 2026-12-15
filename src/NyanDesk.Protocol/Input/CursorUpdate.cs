using System.Buffers.Binary;

namespace NyanDesk.Protocol.Input;

/// <summary>Cursor position and shape metadata (Spec §17.9).</summary>
public sealed record CursorUpdate(ushort X, ushort Y, bool Visible, uint ShapeId)
{
    /// <summary>Encoded size: x(2) y(2) visible(1) shapeId(4).</summary>
    public const int EncodedSize = 9;

    /// <summary>Encodes the update.</summary>
    public byte[] Encode()
    {
        byte[] buffer = new byte[EncodedSize];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, X);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(2), Y);
        buffer[4] = Visible ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(5), ShapeId);
        return buffer;
    }

    /// <summary>Decodes an update.</summary>
    public static CursorUpdate Decode(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != EncodedSize)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Cursor update has an invalid length.");
        }

        return new CursorUpdate(
            BinaryPrimitives.ReadUInt16BigEndian(payload),
            BinaryPrimitives.ReadUInt16BigEndian(payload[2..]),
            payload[4] != 0,
            BinaryPrimitives.ReadUInt32BigEndian(payload[5..]));
    }
}

/// <summary>
/// Client-side cursor predictor: applies local pointer deltas immediately and
/// snaps to the host position when a correction arrives. Keeps movement smooth
/// without delaying the visible pointer (Spec §11.1).
/// </summary>
public sealed class CursorPredictor
{
    private double _x;
    private double _y;
    private ushort _lastServerX;
    private ushort _lastServerY;

    /// <summary>Predicted normalized X in the 0–65535 space.</summary>
    public double X => _x;

    /// <summary>Predicted normalized Y in the 0–65535 space.</summary>
    public double Y => _y;

    /// <summary>Last position confirmed by the host.</summary>
    public (ushort X, ushort Y) LastServerPosition => (_lastServerX, _lastServerY);

    /// <summary>Distance between the prediction and the last server correction.</summary>
    public double Error => Math.Sqrt(
        ((_x - _lastServerX) * (_x - _lastServerX)) + ((_y - _lastServerY) * (_y - _lastServerY)));

    /// <summary>Applies a relative delta in normalized units.</summary>
    public void ApplyMove(double deltaX, double deltaY)
    {
        _x = Math.Clamp(_x + deltaX, 0, ushort.MaxValue);
        _y = Math.Clamp(_y + deltaY, 0, ushort.MaxValue);
    }

    /// <summary>Applies an absolute host position, for example from a cursor event.</summary>
    public void ApplyCorrection(ushort x, ushort y)
    {
        _lastServerX = x;
        _lastServerY = y;
        _x = x;
        _y = y;
    }

    /// <summary>Resets the predictor.</summary>
    public void Reset()
    {
        _x = 0;
        _y = 0;
        _lastServerX = 0;
        _lastServerY = 0;
    }
}
