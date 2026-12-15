using NyanDesk.Client;
using NyanDesk.Client.Transport;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Protocol.Input;
using NyanDesk.Protocol.Media;
using NyanDesk.Protocol.Security;
using Xunit.Abstractions;

namespace NyanDesk.Integration.Tests;

/// <summary>End-to-end E2EE sessions through the server data channel and the relay.</summary>
public sealed class DataChannelIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public DataChannelIntegrationTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task DataChannelCarriesEncryptedInputAndVideo()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        (SessionPair pair, SessionTicket ticket, SessionApproval approval) = await CreateApprovedSessionAsync(host);

        await using WebSocketMessageTransport controllerTransport =
            await pair.ControllerClient.ConnectDataAsync(ticket.SessionId, ticket.Token);
        await using WebSocketMessageTransport targetTransport =
            await pair.TargetClient.ConnectDataAsync(ticket.SessionId, approval.Token!);

        Task<SecureSession> controllerHandshake = SecureSessionHandshake.EstablishAsync(
            controllerTransport,
            pair.ControllerIdentity,
            isInitiator: true,
            expectedPeerPublicKey: pair.TargetIdentity.PublicKey.ToArray());
        Task<SecureSession> targetHandshake = SecureSessionHandshake.EstablishAsync(
            targetTransport,
            pair.TargetIdentity,
            isInitiator: false,
            expectedPeerPublicKey: pair.ControllerIdentity.PublicKey.ToArray());

        await using SecureSession controller = await controllerHandshake;
        await using SecureSession target = await targetHandshake;

        Assert.Equal(controller.SasCode, target.SasCode);
        Assert.Equal("websocket/data", controller.TransportKind);

        await controller.SendInputAsync(
        [
            new InputEvent { Kind = InputEventKind.Key, Flags = InputEventFlags.Pressed, KeyCode = VirtualKeys.F5 },
        ]);
        ProtocolFrame inputFrame = await target.ReceiveAsync();
        InputEvent decoded = Assert.Single(InputEventCodec.Decode(inputFrame.Payload));
        Assert.Equal(VirtualKeys.F5, decoded.KeyCode);

        byte[] frameBytes = new byte[2200];
        Random.Shared.NextBytes(frameBytes);
        await target.SendVideoAsync(5, frameBytes, VideoFrameFlags.Keyframe);

        var reassembler = new VideoFrameReassembler();
        byte[]? assembled = null;
        while (assembled is null)
        {
            assembled = reassembler.Add((await controller.ReceiveAsync()).Payload);
        }

        Assert.Equal(frameBytes, assembled);

        RemoteSession state = await pair.ControllerClient.GetSessionAsync(ticket.SessionId, ticket.Token);
        Assert.Equal(RemoteSessionState.Active, state.State);
    }

    [Fact]
    public async Task RelayCarriesTheSameEndToEndEncryptedSession()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        (SessionPair pair, SessionTicket ticket, SessionApproval approval) = await CreateApprovedSessionAsync(host);

        RelayTokenInfo controllerRelay = await pair.ControllerClient.GetRelayTokenAsync(ticket.SessionId, ticket.Token);
        RelayTokenInfo targetRelay = await pair.TargetClient.GetRelayTokenAsync(ticket.SessionId, approval.Token!);

        await using WebSocketMessageTransport controllerTransport =
            await pair.ControllerClient.ConnectRelayAsync(controllerRelay.Token);
        await using WebSocketMessageTransport targetTransport =
            await pair.TargetClient.ConnectRelayAsync(targetRelay.Token);

        Task<SecureSession> controllerHandshake = SecureSessionHandshake.EstablishAsync(
            controllerTransport,
            pair.ControllerIdentity,
            isInitiator: true,
            expectedPeerPublicKey: pair.TargetIdentity.PublicKey.ToArray());
        Task<SecureSession> targetHandshake = SecureSessionHandshake.EstablishAsync(
            targetTransport,
            pair.TargetIdentity,
            isInitiator: false,
            expectedPeerPublicKey: pair.ControllerIdentity.PublicKey.ToArray());

        await using SecureSession controller = await controllerHandshake;
        await using SecureSession target = await targetHandshake;

        Assert.Equal("websocket/relay", target.TransportKind);
        await controller.SendInputAsync(
        [
            new InputEvent { Kind = InputEventKind.Text, Text = "relay-喵" },
        ]);

        InputEvent received = Assert.Single(InputEventCodec.Decode((await target.ReceiveAsync()).Payload));
        Assert.Equal("relay-喵", received.Text);
    }

    private static async Task<(SessionPair Pair, SessionTicket Ticket, SessionApproval Approval)>
        CreateApprovedSessionAsync(ServerHost host)
    {
        (NyanDeskServerClient controllerClient, DeviceIdentity controllerIdentity) = host.CreateClientWithNewIdentity();
        (NyanDeskServerClient targetClient, DeviceIdentity targetIdentity) = host.CreateClientWithNewIdentity();

        string controllerCode = (await controllerClient.RegisterAsync("controller", "linux")).DeviceCode;
        string targetCode = (await targetClient.RegisterAsync("target", "windows")).DeviceCode;

        _ = await controllerClient.LoginWithServerKeyAsync(ServerHost.ServerKey, controllerCode);
        _ = await targetClient.LoginWithServerKeyAsync(ServerHost.ServerKey, targetCode);

        SessionTicket ticket = await controllerClient.CreateSessionAsync(targetCode, "control");
        SessionApproval approval = await targetClient.ApproveSessionAsync(ticket.SessionId, true);
        Assert.Equal(RemoteSessionState.Approved, approval.State);

        return (
            new SessionPair(controllerClient, targetClient, controllerIdentity, targetIdentity),
            ticket,
            approval);
    }

    private sealed record SessionPair(
        NyanDeskServerClient ControllerClient,
        NyanDeskServerClient TargetClient,
        DeviceIdentity ControllerIdentity,
        DeviceIdentity TargetIdentity);
}
