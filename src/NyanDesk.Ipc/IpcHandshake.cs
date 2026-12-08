using System.Security.Cryptography;

namespace NyanDesk.Ipc;

/// <summary>
/// Unauthenticated nonce exchange followed by HKDF-SHA256 session key derivation.
/// Hello/HelloAck are the only frames without an HMAC tag.
/// </summary>
public static class IpcHandshake
{
    private static ReadOnlySpan<byte> HkdfSalt => "NyanDesk/IPC/v1"u8;

    private static ReadOnlySpan<byte> HkdfInfo => "session-key"u8;

    /// <summary>Client side: sends Hello and validates HelloAck.</summary>
    public static async Task<byte[]> ConnectClientAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] clientNonce = RandomNumberGenerator.GetBytes(IpcConstants.NonceSize);
        await WritePlainAsync(stream, IpcMessageType.Hello, clientNonce, cancellationToken).ConfigureAwait(false);

        IpcMessage? ack = await ReadPlainAsync(stream, cancellationToken).ConfigureAwait(false);
        if (ack is null || ack.Type != IpcMessageType.HelloAck || ack.Payload.Length != IpcConstants.NonceSize)
        {
            throw new IpcProtocolException(
                IpcProtocolError.InvalidHandshake,
                "Server handshake response is invalid.");
        }

        return DeriveSessionKey(clientNonce, ack.Payload);
    }

    /// <summary>Server side: validates Hello and answers with HelloAck.</summary>
    public static async Task<byte[]> AcceptServerAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        IpcMessage? hello = await ReadPlainAsync(stream, cancellationToken).ConfigureAwait(false);
        if (hello is null || hello.Type != IpcMessageType.Hello || hello.Payload.Length != IpcConstants.NonceSize)
        {
            throw new IpcProtocolException(
                IpcProtocolError.InvalidHandshake,
                "Client handshake request is invalid.");
        }

        byte[] serverNonce = RandomNumberGenerator.GetBytes(IpcConstants.NonceSize);
        await WritePlainAsync(stream, IpcMessageType.HelloAck, serverNonce, cancellationToken).ConfigureAwait(false);

        return DeriveSessionKey(hello.Payload, serverNonce);
    }

    /// <summary>Derives the 32-byte IPC session key from both 16-byte nonces.</summary>
    public static byte[] DeriveSessionKey(ReadOnlySpan<byte> clientNonce, ReadOnlySpan<byte> serverNonce)
    {
        if (clientNonce.Length != IpcConstants.NonceSize || serverNonce.Length != IpcConstants.NonceSize)
        {
            throw new ArgumentException($"Nonces must be {IpcConstants.NonceSize} bytes each.");
        }

        Span<byte> input = stackalloc byte[IpcConstants.NonceSize * 2];
        clientNonce.CopyTo(input);
        serverNonce.CopyTo(input[IpcConstants.NonceSize..]);

        byte[] key = new byte[IpcConstants.SessionKeySize];
        HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            input,
            key,
            HkdfSalt,
            HkdfInfo);
        CryptographicOperations.ZeroMemory(input);
        return key;
    }

    private static async Task WritePlainAsync(
        Stream stream,
        IpcMessageType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        IpcFrame.WriteHeader(header, type, payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IpcMessage?> ReadPlainAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        if (!await IpcMessageCodec.ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (!IpcFrame.TryReadHeader(header, out IpcMessageType type, out int payloadLength, out IpcProtocolError error))
        {
            throw new IpcProtocolException(error, "IPC handshake header is invalid.");
        }

        byte[] payload = new byte[payloadLength];
        if (!await IpcMessageCodec.ReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false))
        {
            throw new IpcProtocolException(
                IpcProtocolError.Truncated,
                "IPC handshake ended before the payload.");
        }

        return new IpcMessage(type, payload);
    }
}
