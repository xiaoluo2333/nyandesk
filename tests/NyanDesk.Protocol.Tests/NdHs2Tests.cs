using System.Text;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol.Security;

namespace NyanDesk.Protocol.Tests;

/// <summary>ND-HS/2 handshake, secure channel, replay protection and rekey tests.</summary>
public sealed class NdHs2Tests
{
    private static readonly NdHs2Options FastRekey = new()
    {
        MaxPacketsPerKey = 2,
        KeyLifetime = TimeSpan.FromMinutes(10),
    };

    [Fact]
    public void HandshakeCompletesAndSasMatches()
    {
        var clientIdentity = DeviceIdentity.Create();
        var serverIdentity = DeviceIdentity.Create();

        using NdHs2Handshake client = NdHs2Handshake.CreateInitiator(clientIdentity);
        using NdHs2Handshake server = NdHs2Handshake.CreateResponder(serverIdentity);

        byte[] hello = client.Start();
        NdHs2StepResult serverHello = server.Accept(hello);
        Assert.Single(serverHello.Outbound);
        Assert.Equal(NdHs2State.AwaitingClientAuth, server.State);

        NdHs2StepResult clientAuth = client.Accept(serverHello.Outbound[0]);
        Assert.Equal(2, clientAuth.Outbound.Count);
        Assert.Equal(NdHs2State.AwaitingServerFinished, client.State);

        NdHs2StepResult serverOnAuth = server.Accept(clientAuth.Outbound[0]);
        Assert.Empty(serverOnAuth.Outbound);
        Assert.Equal(NdHs2State.AwaitingClientFinished, server.State);

        NdHs2StepResult serverFinished = server.Accept(clientAuth.Outbound[1]);
        Assert.True(serverFinished.Completed);
        Assert.Single(serverFinished.Outbound);
        Assert.Equal(NdHs2State.Complete, server.State);

        NdHs2StepResult clientDone = client.Accept(serverFinished.Outbound[0]);
        Assert.True(clientDone.Completed);
        Assert.Empty(clientDone.Outbound);
        Assert.Equal(NdHs2State.Complete, client.State);

        Assert.NotNull(client.SasCode);
        Assert.NotNull(server.SasCode);
        Assert.Equal(client.SasCode, server.SasCode);
        Assert.Matches("^[0-9]{6}$", client.SasCode!);

        Assert.Equal(serverIdentity.PublicKey.ToArray(), client.PeerPublicKey);
        Assert.Equal(clientIdentity.PublicKey.ToArray(), server.PeerPublicKey);
        Assert.NotNull(client.Channel);
        Assert.NotNull(server.Channel);
    }

    [Fact]
    public void SecureChannelRoundTripsAndAuthenticatesHeader()
    {
        (NdHs2Handshake client, NdHs2Handshake server) = CompleteHandshake();
        using (client)
        using (server)
        {
            SecureChannel sender = client.Channel!;
            SecureChannel receiver = server.Channel!;

            byte[] payload = Encoding.UTF8.GetBytes("hello host");
            byte[] frame = sender.Encrypt(FrameType.Input, payload, sessionId: 42, streamId: 7);

            Assert.True(receiver.TryDecrypt(frame, out ProtocolFrame? decoded, out ProtocolErrorCode error));
            Assert.Equal(ProtocolErrorCode.None, error);
            Assert.NotNull(decoded);
            Assert.Equal(FrameType.Input, decoded!.Type);
            Assert.Equal(payload, decoded.Payload);
            Assert.Equal(42UL, decoded.Header.SessionId);
            Assert.Equal(7U, decoded.Header.StreamId);

            byte[] tampered = sender.Encrypt(FrameType.Input, payload, sessionId: 42, streamId: 7);
            tampered[^1] ^= 0xFF;
            Assert.False(receiver.TryDecrypt(tampered, out _, out ProtocolErrorCode tagError));
            Assert.Equal(ProtocolErrorCode.AuthFailed, tagError);

            byte[] headerTampered = sender.Encrypt(FrameType.Input, payload, sessionId: 42, streamId: 7);
            headerTampered[3] = (byte)FrameType.Video;
            Assert.False(receiver.TryDecrypt(headerTampered, out _, out ProtocolErrorCode headerError));
            Assert.Equal(ProtocolErrorCode.AuthFailed, headerError);
        }
    }

    [Fact]
    public void ReplayIsRejected()
    {
        (NdHs2Handshake client, NdHs2Handshake server) = CompleteHandshake();
        using (client)
        using (server)
        {
            byte[] frame = client.Channel!.Encrypt(FrameType.Ping, [1, 2, 3]);
            Assert.True(server.Channel!.TryDecrypt(frame, out _, out _));
            Assert.False(server.Channel!.TryDecrypt(frame, out _, out ProtocolErrorCode error));
            Assert.Equal(ProtocolErrorCode.ReplayDetected, error);
        }
    }

    [Fact]
    public void OutOfOrderFramesInsideWindowAreAccepted()
    {
        (NdHs2Handshake client, NdHs2Handshake server) = CompleteHandshake();
        using (client)
        using (server)
        {
            byte[][] frames = [.. Enumerable.Range(0, 5).Select(i => client.Channel!.Encrypt(FrameType.Input, [(byte)i]))];

            Assert.True(server.Channel!.TryDecrypt(frames[4], out _, out _));
            Assert.True(server.Channel!.TryDecrypt(frames[1], out ProtocolFrame? second, out _));
            Assert.Equal([(byte)1], second!.Payload);
            Assert.False(server.Channel!.TryDecrypt(frames[4], out _, out ProtocolErrorCode duplicate));
            Assert.Equal(ProtocolErrorCode.ReplayDetected, duplicate);
        }
    }

    [Fact]
    public void TamperedServerHelloIsRejected()
    {
        var client = DeviceIdentity.Create();
        var server = DeviceIdentity.Create();

        using NdHs2Handshake initiator = NdHs2Handshake.CreateInitiator(client);
        using NdHs2Handshake responder = NdHs2Handshake.CreateResponder(server);

        byte[] hello = initiator.Start();
        byte[] serverHello = responder.Accept(hello).Outbound[0];
        byte[] tampered = (byte[])serverHello.Clone();
        tampered[^1] ^= 0x01;

        ProtocolException exception = Assert.Throws<ProtocolException>(() => initiator.Accept(tampered));
        Assert.Equal(ProtocolErrorCode.AuthFailed, exception.Code);
        Assert.Equal(NdHs2State.Failed, initiator.State);
    }

    [Fact]
    public void RekeyRotatesKeysAndKeepsInFlightFramesReadable()
    {
        (NdHs2Handshake client, NdHs2Handshake server) = CompleteHandshake();
        using (client)
        using (server)
        {
            SecureChannel clientChannel = client.Channel!;
            SecureChannel serverChannel = server.Channel!;

            byte[] inFlight = clientChannel.Encrypt(FrameType.Input, [9, 9, 9]);

            byte[] request = SessionRekey.CreateRequest(out X25519EphemeralKey clientKey);
            using (clientKey)
            {
                byte[] response = SessionRekey.AcceptRequest(serverChannel, request, out X25519EphemeralKey serverKey);
                using (serverKey)
                {
                    byte[] confirm = SessionRekey.CompleteInitiator(clientChannel, clientKey, response);
                    Assert.True(SessionRekey.IsConfirmation(confirm));

                    Assert.Equal(1, clientChannel.KeyEpoch);
                    Assert.Equal(1, serverChannel.KeyEpoch);
                }
            }

            byte[] frame = clientChannel.Encrypt(FrameType.Video, [4, 5, 6]);
            Assert.True(serverChannel.TryDecrypt(frame, out ProtocolFrame? decoded, out ProtocolErrorCode error));
            Assert.Equal(ProtocolErrorCode.None, error);
            Assert.Equal([4, 5, 6], decoded!.Payload);

            Assert.True(serverChannel.TryDecrypt(inFlight, out ProtocolFrame? old, out ProtocolErrorCode oldError), oldError.ToString());
            Assert.Equal([9, 9, 9], old!.Payload);
        }
    }

    [Fact]
    public void NeedsRekeyTracksPacketBudget()
    {
        var client = DeviceIdentity.Create();
        var server = DeviceIdentity.Create();

        using NdHs2Handshake initiator = NdHs2Handshake.CreateInitiator(client, FastRekey);
        using NdHs2Handshake responder = NdHs2Handshake.CreateResponder(server, FastRekey);
        Exchange(initiator, responder);

        Assert.False(initiator.Channel!.NeedsRekey);
        initiator.Channel!.Encrypt(FrameType.Ping, [1]);
        initiator.Channel!.Encrypt(FrameType.Ping, [2]);
        Assert.True(initiator.Channel!.NeedsRekey);
    }

    private static (NdHs2Handshake Client, NdHs2Handshake Server) CompleteHandshake()
    {
        NdHs2Handshake client = NdHs2Handshake.CreateInitiator(DeviceIdentity.Create());
        NdHs2Handshake server = NdHs2Handshake.CreateResponder(DeviceIdentity.Create());
        Exchange(client, server);
        return (client, server);
    }

    private static void Exchange(NdHs2Handshake client, NdHs2Handshake server)
    {
        byte[] hello = client.Start();
        byte[] serverHello = server.Accept(hello).Outbound[0];
        IReadOnlyList<byte[]> clientMessages = client.Accept(serverHello).Outbound;
        server.Accept(clientMessages[0]);
        byte[] serverFinished = server.Accept(clientMessages[1]).Outbound[0];
        client.Accept(serverFinished);
    }
}
