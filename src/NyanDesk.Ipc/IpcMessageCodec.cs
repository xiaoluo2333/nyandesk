using System.Security.Cryptography;

namespace NyanDesk.Ipc;

/// <summary>
/// Reads and writes authenticated IPC frames. Handshake frames are handled by
/// <see cref="IpcHandshake"/> and never use this codec without a session key.
/// </summary>
public static class IpcMessageCodec
{
    /// <summary>Writes a frame with an HMAC-SHA256 tag covering the header and payload.</summary>
    public static async ValueTask WriteAsync(
        Stream stream,
        IpcMessageType type,
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> sessionKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (sessionKey.Length != IpcConstants.SessionKeySize)
        {
            throw new ArgumentException("Session key must be 32 bytes.", nameof(sessionKey));
        }

        if (payload.Length > IpcConstants.MaxPayloadSize)
        {
            throw new IpcProtocolException(
                IpcProtocolError.PayloadTooLarge,
                "Outgoing payload exceeds the local IPC limit.");
        }

        byte[] frame = new byte[IpcConstants.HeaderSize + payload.Length + IpcConstants.TagSize];
        IpcFrame.WriteHeader(frame, type, payload.Length);
        payload.Span.CopyTo(frame.AsSpan(IpcConstants.HeaderSize));
        int signedLength = IpcConstants.HeaderSize + payload.Length;
        HMACSHA256.HashData(
            sessionKey.Span,
            frame.AsSpan(0, signedLength),
            frame.AsSpan(signedLength, IpcConstants.TagSize));

        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and verifies one frame. Returns <c>null</c> on a clean end of stream
    /// before any header byte. Throws <see cref="IpcProtocolException"/> on framing
    /// or authentication failures.
    /// </summary>
    public static async ValueTask<IpcMessage?> ReadAsync(
        Stream stream,
        ReadOnlyMemory<byte> sessionKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (sessionKey.Length != IpcConstants.SessionKeySize)
        {
            throw new ArgumentException("Session key must be 32 bytes.", nameof(sessionKey));
        }

        byte[] header = new byte[IpcConstants.HeaderSize];
        if (!await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (!IpcFrame.TryReadHeader(header, out IpcMessageType type, out int payloadLength, out IpcProtocolError error))
        {
            throw new IpcProtocolException(error, "IPC frame header is invalid.");
        }

        int signedLength = IpcConstants.HeaderSize + payloadLength;
        byte[] frame = new byte[signedLength + IpcConstants.TagSize];
        header.CopyTo(frame, 0);
        if (!await ReadExactlyAsync(
                stream,
                frame.AsMemory(IpcConstants.HeaderSize),
                cancellationToken).ConfigureAwait(false))
        {
            throw new IpcProtocolException(IpcProtocolError.Truncated, "IPC frame ended before the payload.");
        }

        ReadOnlySpan<byte> expectedTag = frame.AsSpan(signedLength, IpcConstants.TagSize);
        Span<byte> actualTag = stackalloc byte[IpcConstants.TagSize];
        HMACSHA256.HashData(sessionKey.Span, frame.AsSpan(0, signedLength), actualTag);
        if (!CryptographicOperations.FixedTimeEquals(expectedTag, actualTag))
        {
            throw new IpcProtocolException(
                IpcProtocolError.AuthenticationFailed,
                "IPC frame authentication failed.");
        }

        byte[] payload = frame.AsSpan(IpcConstants.HeaderSize, payloadLength).ToArray();
        return new IpcMessage(type, payload);
    }

    /// <summary>Reads exactly <paramref name="buffer"/> bytes; false when the stream ended first.</summary>
    internal static async ValueTask<bool> ReadExactlyAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (total == 0)
                {
                    return false;
                }

                throw new IpcProtocolException(
                    IpcProtocolError.Truncated,
                    "IPC stream ended in the middle of a message.");
            }

            total += read;
        }

        return true;
    }
}
