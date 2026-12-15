using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Server.Http;

namespace NyanDesk.Server.Tests;

/// <summary>Session creation, approval, candidate exchange and signaling routing tests.</summary>
public sealed class SessionEndpointsTests
{
    [Fact]
    public async Task CreateSessionRejectsUnknownHost()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        (DeviceIdentity controller, string controllerCode, _) = await TestProtocol.CreateLoggedInDeviceAsync(host);

        using HttpResponseMessage response = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            "/api/v1/sessions",
            controller,
            new { hostDeviceCode = "123456789", permission = "control", controllerDeviceCode = controllerCode }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(response);
        Assert.Equal((int)ProtocolErrorCode.DeviceOffline, error.Error.Code);
    }

    [Fact]
    public async Task SessionLifecycleExchangesCandidatesAndRelayToken()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        ServerOptions options = ServerTestHost.CreateOptions(directory) with
        {
            RelayUrl = "https://relay.example/relay",
        };

        await using ServerTestHost host = await ServerTestHost.StartAsync(options);
        (DeviceIdentity controller, string controllerCode, _) = await TestProtocol.CreateLoggedInDeviceAsync(host);
        (DeviceIdentity target, string targetCode, _) = await TestProtocol.CreateLoggedInDeviceAsync(host);

        using HttpResponseMessage created = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            "/api/v1/sessions",
            controller,
            new { hostDeviceCode = targetCode, permission = "control", controllerDeviceCode = controllerCode }));

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement ticket = await created.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string sessionId = ticket.GetProperty("sessionId").GetString()!;
        string controllerToken = ticket.GetProperty("token").GetString()!;
        Assert.Equal(0, ticket.GetProperty("state").GetInt32());
        Assert.False(ticket.GetProperty("hostOnline").GetBoolean());

        using HttpResponseMessage approved = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/approve",
            target,
            new { approved = true }));

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        JsonElement approval = await approved.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string hostToken = approval.GetProperty("token").GetString()!;
        Assert.Equal(1, approval.GetProperty("state").GetInt32());

        host.Client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", controllerToken);

        using HttpResponseMessage status = await host.Client.GetAsync($"/api/v1/sessions/{sessionId}");
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        JsonElement view = await status.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        Assert.Equal(1, view.GetProperty("state").GetInt32());

        var controllerCandidates = new[]
        {
            new { type = "host", address = "192.168.1.10", port = 50000, priority = 100u, foundation = "c1" },
        };
        using HttpResponseMessage added = await host.Client.PostAsJsonAsync(
            $"/api/v1/sessions/{sessionId}/candidates",
            new { candidates = controllerCandidates },
            TestProtocol.Json);
        Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);

        host.Client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", hostToken);
        var hostCandidates = new[]
        {
            new { type = "srflx", address = "203.0.113.5", port = 443, priority = 90u, foundation = "h1" },
        };
        using HttpResponseMessage addedHost = await host.Client.PostAsJsonAsync(
            $"/api/v1/sessions/{sessionId}/candidates",
            new { candidates = hostCandidates },
            TestProtocol.Json);
        Assert.Equal(HttpStatusCode.NoContent, addedHost.StatusCode);

        using HttpResponseMessage ice = await host.Client.GetAsync($"/api/v1/sessions/{sessionId}/ice");
        Assert.Equal(HttpStatusCode.OK, ice.StatusCode);
        JsonElement iceBody = await ice.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        Assert.Equal("https://relay.example/relay", iceBody.GetProperty("relayUrl").GetString());
        Assert.Equal(1, iceBody.GetProperty("hostCandidates").GetArrayLength());
        Assert.Equal(1, iceBody.GetProperty("controllerCandidates").GetArrayLength());
        Assert.False(string.IsNullOrEmpty(iceBody.GetProperty("relayToken").GetString()));

        using HttpResponseMessage relayToken = await host.Client.PostAsync("/api/v1/relay/token?sessionId=" + sessionId, null);
        Assert.Equal(HttpStatusCode.OK, relayToken.StatusCode);
        JsonElement relayBody = await relayToken.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        Assert.False(string.IsNullOrEmpty(relayBody.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task SignalPeerIsRoutedOnlyInsideASharedSession()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        (DeviceIdentity controller, string controllerCode, string controllerToken) =
            await TestProtocol.CreateLoggedInDeviceAsync(host);
        (DeviceIdentity target, string targetCode, string targetToken) =
            await TestProtocol.CreateLoggedInDeviceAsync(host);

        using ClientWebSocket controllerSocket = await TestProtocol.ConnectSignalAsync(host, controllerToken, true);
        await TestProtocol.SendHelloAsync(controllerSocket, controllerCode, role: "controller");
        _ = await TestProtocol.ReceiveControlAsync(controllerSocket);

        using ClientWebSocket hostSocket = await TestProtocol.ConnectSignalAsync(host, targetToken, true);
        await TestProtocol.SendHelloAsync(hostSocket, targetCode, role: "host");
        _ = await TestProtocol.ReceiveControlAsync(hostSocket);

        await TestProtocol.SendFrameAsync(
            controllerSocket,
            FrameType.Signal,
            ControlMessageCodec.Create(
                ControlMessageTypes.SignalPeer,
                new SignalPeerPayload("offer", JsonSerializer.SerializeToElement(new { sdp = "x" }),
                    targetCode, null, null)));
        ControlMessage rejected = await TestProtocol.ReceiveControlAsync(controllerSocket);
        ErrorPayload rejectedPayload = ControlMessageCodec.ReadPayload<ErrorPayload>(rejected);
        Assert.Equal((int)ProtocolErrorCode.PermissionDenied, rejectedPayload.Code);

        using HttpResponseMessage created = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            "/api/v1/sessions",
            controller,
            new { hostDeviceCode = targetCode, permission = "control", controllerDeviceCode = controllerCode }));
        JsonElement ticket = await created.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string sessionId = ticket.GetProperty("sessionId").GetString()!;

        using HttpResponseMessage approved = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/approve",
            target,
            new { approved = true }));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        await TestProtocol.SendFrameAsync(
            controllerSocket,
            FrameType.Signal,
            ControlMessageCodec.Create(
                ControlMessageTypes.SignalPeer,
                new SignalPeerPayload("offer", JsonSerializer.SerializeToElement(new { sdp = "v=0" }),
                    targetCode, null, sessionId)));

        ControlMessage delivered = await TestProtocol.ReceiveControlAsync(hostSocket);
        SignalPeerPayload peer = SignalPeerPayloadReader(delivered);
        Assert.Equal(ControlMessageTypes.SignalPeer, delivered.Type);
        Assert.Equal("offer", peer.Kind);
        Assert.Equal(controllerCode, peer.FromDeviceCode);
        Assert.Equal("v=0", peer.Body.GetProperty("sdp").GetString());
    }

    [Fact]
    public async Task CandidatesRequireMatchingSessionToken()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        (DeviceIdentity controller, string controllerCode, _) = await TestProtocol.CreateLoggedInDeviceAsync(host);
        (DeviceIdentity target, string targetCode, string targetToken) = await TestProtocol.CreateLoggedInDeviceAsync(host);

        using HttpResponseMessage created = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            "/api/v1/sessions",
            controller,
            new { hostDeviceCode = targetCode, permission = "view", controllerDeviceCode = controllerCode }));
        JsonElement ticket = await created.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string sessionId = ticket.GetProperty("sessionId").GetString()!;

        host.Client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", targetToken);
        var candidates = new[] { new { type = "host", address = "10.0.0.1", port = 1234, priority = 1u } };
        using HttpResponseMessage response = await host.Client.PostAsJsonAsync(
            $"/api/v1/sessions/{sessionId}/candidates",
            new { candidates },
            TestProtocol.Json);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static SignalPeerPayload SignalPeerPayloadReader(ControlMessage message) =>
        ControlMessageCodec.ReadPayload<SignalPeerPayload>(message);
}
