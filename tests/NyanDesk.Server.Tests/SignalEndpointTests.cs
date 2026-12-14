using System.Net;
using System.Net.WebSockets;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Server.Http;

namespace NyanDesk.Server.Tests;

public sealed class SignalEndpointTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Signal_WithInvalidToken_Returns401BeforeUpgrade()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();

        using HttpResponseMessage response = await host.Client.GetAsync(new Uri("/signal?token=not-a-token", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(response);
        Assert.Equal(1012, error.Error.Code);

        using HttpResponseMessage missing = await host.Client.GetAsync(new Uri("/signal", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
    }

    [Fact]
    public async Task Signal_Handshake_ReturnsHelloAck()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        (_, string deviceCode, string token) = await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        using ClientWebSocket socket = await TestProtocol.ConnectSignalAsync(host, token, useHeader: true, cts.Token);

        await TestProtocol.SendHelloAsync(socket, deviceCode, cancellationToken: cts.Token);
        ProtocolFrame ack = await TestProtocol.ReceiveFrameAsync(socket, cts.Token);

        Assert.Equal(FrameType.Hello, ack.Type);
        Assert.True(ack.Header.SessionId != 0, "hello_ack must carry an assigned session id");

        ControlMessage message = ControlMessageCodec.Deserialize(ack.Payload);
        Assert.Equal(ControlMessageTypes.SignalHelloAck, message.Type);

        SignalHelloAckPayload ackPayload = ControlMessageCodec.ReadPayload<SignalHelloAckPayload>(message);
        Assert.Equal(ProtocolConstants.VersionLabel, ackPayload.Protocol);
        Assert.Equal("0.0.0-test", ackPayload.ServerVersion);
        Assert.Equal(16, ackPayload.SessionId.Length);
        Assert.All(ackPayload.SessionId, character => Assert.True(Uri.IsHexDigit(character)));
    }

    [Fact]
    public async Task Signal_Ping_ReturnsPongWithSameNonce()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        (_, string deviceCode, string token) = await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        using ClientWebSocket socket = await TestProtocol.ConnectSignalAsync(host, token, useHeader: false, cts.Token);

        await TestProtocol.SendHelloAsync(socket, deviceCode, cancellationToken: cts.Token);
        await TestProtocol.ReceiveFrameAsync(socket, cts.Token);

        await TestProtocol.SendFrameAsync(
            socket,
            FrameType.Ping,
            ControlMessageCodec.Create(ControlMessageTypes.SignalPing, new SignalPingPayload(123456789L)),
            cts.Token);

        ProtocolFrame pong = await TestProtocol.ReceiveFrameAsync(socket, cts.Token);
        Assert.Equal(FrameType.Pong, pong.Type);

        ControlMessage message = ControlMessageCodec.Deserialize(pong.Payload);
        Assert.Equal(ControlMessageTypes.SignalPong, message.Type);

        SignalPongPayload pongPayload = ControlMessageCodec.ReadPayload<SignalPongPayload>(message);
        Assert.Equal(123456789L, pongPayload.Nonce);
        Assert.True(
            DateTimeOffset.UtcNow - pongPayload.ServerTimeUtc < TimeSpan.FromMinutes(1),
            "pong should carry the current server time");
    }

    [Fact]
    public async Task Signal_UnknownFrameType_ReturnsErrorAndKeepsConnection()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        (_, string deviceCode, string token) = await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        using ClientWebSocket socket = await TestProtocol.ConnectSignalAsync(host, token, useHeader: true, cts.Token);

        await TestProtocol.SendHelloAsync(socket, deviceCode, cancellationToken: cts.Token);
        await TestProtocol.ReceiveFrameAsync(socket, cts.Token);

        await TestProtocol.SendFrameAsync(
            socket,
            FrameType.Auth,
            ControlMessageCodec.Create("signal.unknown", new SignalPingPayload(1)),
            cts.Token);

        ProtocolFrame error = await TestProtocol.ReceiveFrameAsync(socket, cts.Token);
        Assert.Equal(FrameType.Error, error.Type);

        ControlMessage errorMessage = ControlMessageCodec.Deserialize(error.Payload);
        Assert.Equal(ControlMessageTypes.SignalError, errorMessage.Type);
        ErrorPayload errorPayload = ControlMessageCodec.ReadPayload<ErrorPayload>(errorMessage);
        Assert.Equal(1016, errorPayload.Code);
        Assert.Equal("unsupported frame type", errorPayload.Message);

        Assert.Equal(WebSocketState.Open, socket.State);

        await TestProtocol.SendFrameAsync(
            socket,
            FrameType.Ping,
            ControlMessageCodec.Create(ControlMessageTypes.SignalPing, new SignalPingPayload(42)),
            cts.Token);
        ProtocolFrame pong = await TestProtocol.ReceiveFrameAsync(socket, cts.Token);
        Assert.Equal(FrameType.Pong, pong.Type);
    }

    [Fact]
    public async Task Signal_ProtocolMismatch_ReturnsVersionMismatchAndCloses()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        (_, string deviceCode, string token) = await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        using ClientWebSocket socket = await TestProtocol.ConnectSignalAsync(host, token, useHeader: true, cts.Token);

        await TestProtocol.SendHelloAsync(socket, deviceCode, protocol: "nd/0", cancellationToken: cts.Token);

        ProtocolFrame error = await TestProtocol.ReceiveFrameAsync(socket, cts.Token);
        Assert.Equal(FrameType.Error, error.Type);
        ControlMessage message = ControlMessageCodec.Deserialize(error.Payload);
        Assert.Equal(1010, ControlMessageCodec.ReadPayload<ErrorPayload>(message).Code);

        Assert.NotNull(await WaitForCloseAsync(socket, cts.Token));
    }

    [Fact]
    public async Task Signal_DeviceCodeMismatch_ReturnsAuthFailedAndCloses()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        DeviceIdentity other = DeviceIdentity.Create();
        (_, _, string token) = await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        using ClientWebSocket socket = await TestProtocol.ConnectSignalAsync(host, token, useHeader: true, cts.Token);

        await TestProtocol.SendHelloAsync(socket, other.DeviceCode.ToCompactString(), cancellationToken: cts.Token);

        ProtocolFrame error = await TestProtocol.ReceiveFrameAsync(socket, cts.Token);
        Assert.Equal(FrameType.Error, error.Type);
        ControlMessage message = ControlMessageCodec.Deserialize(error.Payload);
        Assert.Equal(1012, ControlMessageCodec.ReadPayload<ErrorPayload>(message).Code);

        Assert.NotNull(await WaitForCloseAsync(socket, cts.Token));
    }

    [Fact]
    public async Task Signal_MalformedFrame_ReturnsErrorAndCloses()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        (_, _, string token) = await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        using ClientWebSocket socket = await TestProtocol.ConnectSignalAsync(host, token, useHeader: true, cts.Token);

        await socket.SendAsync(
            new ArraySegment<byte>([0x00, 0x01, 0x02, 0x03, 0x04]),
            WebSocketMessageType.Binary,
            endOfMessage: true,
            cts.Token);

        ProtocolFrame error = await TestProtocol.ReceiveFrameAsync(socket, cts.Token);
        Assert.Equal(FrameType.Error, error.Type);
        ControlMessage message = ControlMessageCodec.Deserialize(error.Payload);
        Assert.Equal(1016, ControlMessageCodec.ReadPayload<ErrorPayload>(message).Code);

        Assert.NotNull(await WaitForCloseAsync(socket, cts.Token));
    }

    private static async Task<WebSocketCloseStatus?> WaitForCloseAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[8 * 1024];
        while (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            WebSocketReceiveResult result = await socket
                .ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return result.CloseStatus;
            }
        }

        return null;
    }
}
