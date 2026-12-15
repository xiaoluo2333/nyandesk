using NyanDesk.Core.Devices;
using NyanDesk.Protocol.Input;
using NyanDesk.Protocol.Media;
using NyanDesk.Protocol.Security;
using NyanDesk.Protocol.Transport;

namespace NyanDesk.Protocol.Tests;

/// <summary>End-to-end encrypted session tests over the in-memory transport.</summary>
public sealed class SecureSessionTests
{
    [Fact]
    public async Task SessionEstablishesAndExchangesInputAndVideo()
    {
        DeviceIdentity controller = DeviceIdentity.Create();
        DeviceIdentity host = DeviceIdentity.Create();
        (LoopbackMessageTransport a, LoopbackMessageTransport b) = LoopbackMessageTransport.CreatePair();

        Task<SecureSession> controllerTask = SecureSessionHandshake.EstablishAsync(
            a, controller, isInitiator: true, expectedPeerPublicKey: host.PublicKey.ToArray());
        Task<SecureSession> hostTask = SecureSessionHandshake.EstablishAsync(
            b, host, isInitiator: false, expectedPeerPublicKey: controller.PublicKey.ToArray());

        await using SecureSession controllerSession = await controllerTask;
        await using SecureSession hostSession = await hostTask;

        Assert.Equal(controllerSession.SasCode, hostSession.SasCode);
        Assert.Matches("^[0-9]{6}$", controllerSession.SasCode);
        Assert.Equal(host.PublicKey.ToArray(), controllerSession.PeerPublicKey);
        Assert.Equal(controller.PublicKey.ToArray(), hostSession.PeerPublicKey);

        await controllerSession.SendInputAsync(
        [
            new InputEvent { Kind = InputEventKind.MouseMove, Flags = InputEventFlags.Absolute, X = 100, Y = 200 },
            new InputEvent { Kind = InputEventKind.Key, Flags = InputEventFlags.Pressed, KeyCode = VirtualKeys.F5 },
        ]);

        ProtocolFrame inputFrame = await hostSession.ReceiveAsync();
        Assert.Equal(FrameType.Input, inputFrame.Type);
        InputEvent[] input = InputEventCodec.Decode(inputFrame.Payload);
        Assert.Equal(2, input.Length);
        Assert.Equal(200, input[0].Y);
        Assert.Equal(VirtualKeys.F5, input[1].KeyCode);

        byte[] video = new byte[3000];
        Random.Shared.NextBytes(video);
        await hostSession.SendVideoAsync(7, video, VideoFrameFlags.Keyframe);
        await hostSession.SendCursorAsync(new CursorUpdate(1, 2, true, 3));

        var reassembler = new VideoFrameReassembler();
        byte[]? assembled = null;
        while (assembled is null)
        {
            ProtocolFrame frame = await controllerSession.ReceiveAsync();
            if (frame.Type == FrameType.Video)
            {
                assembled = reassembler.Add(frame.Payload);
            }
            else
            {
                Assert.Equal(FrameType.Cursor, frame.Type);
                Assert.Equal(new CursorUpdate(1, 2, true, 3), CursorUpdate.Decode(frame.Payload));
            }
        }

        Assert.Equal(video, assembled);
    }

    [Fact]
    public async Task SessionRejectsTamperedCiphertext()
    {
        (LoopbackMessageTransport a, LoopbackMessageTransport b) = LoopbackMessageTransport.CreatePair();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        Task<SecureSession> senderTask = SecureSessionHandshake.EstablishAsync(
            a, DeviceIdentity.Create(), isInitiator: true, cancellationToken: timeout.Token);
        Task<SecureSession> receiverTask = SecureSessionHandshake.EstablishAsync(
            b, DeviceIdentity.Create(), isInitiator: false, cancellationToken: timeout.Token);

        SecureSession sender = await senderTask;
        SecureSession receiver = await receiverTask;

        await using (sender)
        await using (receiver)
        {
            byte[] encrypted = EncodeWithChannel(sender, [1, 2, 3]);
            encrypted[^2] ^= 0x40;
            await a.SendAsync(encrypted);

            ProtocolException exception = await Assert.ThrowsAsync<ProtocolException>(
                async () => await receiver.ReceiveAsync());
            Assert.Equal(ProtocolErrorCode.AuthFailed, exception.Code);
        }
    }

    [Fact]
    public async Task SessionRejectsMismatchedPinnedIdentity()
    {
        (LoopbackMessageTransport a, LoopbackMessageTransport b) = LoopbackMessageTransport.CreatePair();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        Task<SecureSession> controller = SecureSessionHandshake.EstablishAsync(
            a,
            DeviceIdentity.Create(),
            isInitiator: true,
            expectedPeerPublicKey: DeviceIdentity.Create().PublicKey.ToArray(),
            cancellationToken: timeout.Token);
        Task<SecureSession> host = SecureSessionHandshake.EstablishAsync(
            b, DeviceIdentity.Create(), isInitiator: false, cancellationToken: timeout.Token);

        await Assert.ThrowsAsync<ProtocolException>(() => controller);
        await using SecureSession hostSession = await host;
        Assert.NotNull(hostSession.SasCode);
    }

    private static byte[] EncodeWithChannel(SecureSession session, byte[] payload)
    {
        System.Reflection.FieldInfo field = typeof(SecureSession).GetField(
            "_channel",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var channel = (SecureChannel)field.GetValue(session)!;
        return channel.Encrypt(FrameType.Input, payload);
    }
}
