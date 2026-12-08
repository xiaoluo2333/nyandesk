using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NyanDesk.Ipc.Tests;

public sealed class IpcMessageCodecTests
{
    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(IpcConstants.SessionKeySize);

    [Fact]
    public async Task WriteAndRead_RoundTripsPayload()
    {
        byte[] key = NewKey();
        byte[] payload = "hello-nyan"u8.ToArray();
        using var stream = new MemoryStream();

        await IpcMessageCodec.WriteAsync(stream, IpcMessageType.GetIdentity, payload, key, CancellationToken.None);
        stream.Position = 0;
        IpcMessage? message = await IpcMessageCodec.ReadAsync(stream, key, CancellationToken.None);

        Assert.NotNull(message);
        Assert.Equal(IpcMessageType.GetIdentity, message.Type);
        Assert.Equal(payload, message.Payload);
    }

    [Fact]
    public async Task ReadAsync_ReturnsNullOnCleanEof()
    {
        using var stream = new MemoryStream();
        IpcMessage? message = await IpcMessageCodec.ReadAsync(stream, NewKey(), CancellationToken.None);
        Assert.Null(message);
    }

    [Fact]
    public async Task ReadAsync_RejectsTamperedTag()
    {
        byte[] key = NewKey();
        using var stream = new MemoryStream();
        await IpcMessageCodec.WriteAsync(stream, IpcMessageType.Ping, new byte[] { 1, 2, 3 }, key, CancellationToken.None);
        byte[] bytes = stream.ToArray();
        bytes[^1] ^= 0xFF;

        var readStream = new MemoryStream(bytes);
        IpcProtocolException ex = await Assert.ThrowsAsync<IpcProtocolException>(
            async () => await IpcMessageCodec.ReadAsync(readStream, key, CancellationToken.None));
        Assert.Equal(IpcProtocolError.AuthenticationFailed, ex.Error);
    }

    [Fact]
    public async Task ReadAsync_RejectsTamperedPayload()
    {
        byte[] key = NewKey();
        using var stream = new MemoryStream();
        await IpcMessageCodec.WriteAsync(stream, IpcMessageType.Ping, new byte[] { 1, 2, 3 }, key, CancellationToken.None);
        byte[] bytes = stream.ToArray();
        bytes[IpcConstants.HeaderSize] ^= 0x01;

        IpcProtocolException ex = await Assert.ThrowsAsync<IpcProtocolException>(
            async () => await IpcMessageCodec.ReadAsync(new MemoryStream(bytes), key, CancellationToken.None));
        Assert.Equal(IpcProtocolError.AuthenticationFailed, ex.Error);
    }

    [Fact]
    public async Task ReadAsync_RejectsWrongKey()
    {
        byte[] key = NewKey();
        using var stream = new MemoryStream();
        await IpcMessageCodec.WriteAsync(stream, IpcMessageType.Ping, ReadOnlyMemory<byte>.Empty, key, CancellationToken.None);
        stream.Position = 0;

        IpcProtocolException ex = await Assert.ThrowsAsync<IpcProtocolException>(
            async () => await IpcMessageCodec.ReadAsync(stream, NewKey(), CancellationToken.None));
        Assert.Equal(IpcProtocolError.AuthenticationFailed, ex.Error);
    }

    [Fact]
    public async Task ReadAsync_RejectsTruncatedFrame()
    {
        byte[] key = NewKey();
        using var stream = new MemoryStream();
        await IpcMessageCodec.WriteAsync(stream, IpcMessageType.Ping, new byte[] { 1, 2, 3 }, key, CancellationToken.None);
        byte[] bytes = stream.ToArray();

        IpcProtocolException ex = await Assert.ThrowsAsync<IpcProtocolException>(
            async () => await IpcMessageCodec.ReadAsync(
                new MemoryStream(bytes.AsSpan(0, bytes.Length - 4).ToArray()),
                key,
                CancellationToken.None));
        Assert.Equal(IpcProtocolError.Truncated, ex.Error);
    }

    [Fact]
    public async Task ReadAsync_RejectsOversizedDeclaration()
    {
        byte[] header = new byte[IpcConstants.HeaderSize];
        IpcFrame.WriteHeader(header, IpcMessageType.Ping, 0);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), IpcConstants.MaxPayloadSize + 1u);

        IpcProtocolException ex = await Assert.ThrowsAsync<IpcProtocolException>(
            async () => await IpcMessageCodec.ReadAsync(new MemoryStream(header), NewKey(), CancellationToken.None));
        Assert.Equal(IpcProtocolError.PayloadTooLarge, ex.Error);
    }

    [Fact]
    public async Task WriteAsync_RejectsOversizedPayload()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<IpcProtocolException>(
            async () => await IpcMessageCodec.WriteAsync(
                stream,
                IpcMessageType.Ping,
                new byte[IpcConstants.MaxPayloadSize + 1],
                NewKey(),
                CancellationToken.None));
    }

    [Fact]
    public async Task WriteAsync_RejectsInvalidKeyLength()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<ArgumentException>(
            async () => await IpcMessageCodec.WriteAsync(
                stream,
                IpcMessageType.Ping,
                ReadOnlyMemory<byte>.Empty,
                new byte[16],
                CancellationToken.None));
    }

    [Fact]
    public void DeriveSessionKey_IsDeterministicAndNonceDependent()
    {
        byte[] clientNonce = RandomNumberGenerator.GetBytes(IpcConstants.NonceSize);
        byte[] serverNonce = RandomNumberGenerator.GetBytes(IpcConstants.NonceSize);

        byte[] first = IpcHandshake.DeriveSessionKey(clientNonce, serverNonce);
        byte[] second = IpcHandshake.DeriveSessionKey(clientNonce, serverNonce);
        byte[] other = IpcHandshake.DeriveSessionKey(serverNonce, clientNonce);

        Assert.Equal(IpcConstants.SessionKeySize, first.Length);
        Assert.Equal(first, second);
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void DeriveSessionKey_RejectsWrongNonceLength()
    {
        Assert.Throws<ArgumentException>(() =>
            IpcHandshake.DeriveSessionKey(new byte[15], new byte[16]));
        Assert.Throws<ArgumentException>(() =>
            IpcHandshake.DeriveSessionKey(new byte[16], new byte[17]));
    }

    [Fact]
    public void Payloads_RoundTripJson()
    {
        var identity = new IdentityResultPayload("123456789", "cHVibGlj", "abc", 2);
        byte[] json = IpcPayloads.CreateIdentity(identity);
        IdentityResultPayload? parsed = System.Text.Json.JsonSerializer.Deserialize(
            json,
            IpcJsonContext.Default.IdentityResultPayload);
        Assert.Equal(identity, parsed);

        byte[] errorJson = IpcPayloads.CreateError(IpcErrorCodes.IdentityUnavailable, "unavailable");
        IpcErrorPayload? error = System.Text.Json.JsonSerializer.Deserialize(
            errorJson,
            IpcJsonContext.Default.IpcErrorPayload);
        Assert.NotNull(error);
        Assert.Equal(IpcErrorCodes.IdentityUnavailable, error.Code);
    }
}
