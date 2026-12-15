using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using NyanDesk.Core.Devices;

namespace NyanDesk.Server.Tests;

/// <summary>Relay zero-knowledge forwarding, token binding and quota tests.</summary>
public sealed class RelayTests
{
    [Fact]
    public async Task RelayForwardsOpaqueCiphertextBetweenPeers()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        (string sessionId, string controllerToken, string hostToken) = await CreateApprovedSessionAsync(host);

        string controllerRelayToken = await GetRelayTokenAsync(host, sessionId, controllerToken);
        string hostRelayToken = await GetRelayTokenAsync(host, sessionId, hostToken);

        using ClientWebSocket controller = await ConnectRelayAsync(host, controllerRelayToken);
        using ClientWebSocket hostSocket = await ConnectRelayAsync(host, hostRelayToken);

        byte[] ciphertext = new byte[512];
        Random.Shared.NextBytes(ciphertext);

        await controller.SendAsync(ciphertext, WebSocketMessageType.Binary, true, CancellationToken.None);
        byte[] received = await ReceiveBinaryAsync(hostSocket);

        Assert.Equal(ciphertext, received);

        byte[] reply = "opaque-reply"u8.ToArray();
        await hostSocket.SendAsync(reply, WebSocketMessageType.Binary, true, CancellationToken.None);
        Assert.Equal(reply, await ReceiveBinaryAsync(controller));
    }

    [Fact]
    public async Task RelayRejectsTokenFromAnotherSession()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        (string sessionId, string controllerToken, string hostToken) = await CreateApprovedSessionAsync(host);
        (string otherSessionId, string otherControllerToken, _) = await CreateApprovedSessionAsync(host);

        string relayToken = await GetRelayTokenAsync(host, sessionId, controllerToken);
        using ClientWebSocket controller = await ConnectRelayAsync(host, relayToken);

        using var wrongSession = new ClientWebSocket();
        Uri uri = BuildRelayUri(host, await GetRelayTokenAsync(host, otherSessionId, otherControllerToken));
        await wrongSession.ConnectAsync(uri, CancellationToken.None);

        // Both sockets belong to different sessions, so nothing is forwarded.
        byte[] payload = [1, 2, 3];
        await controller.SendAsync(payload, WebSocketMessageType.Binary, true, CancellationToken.None);

        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            byte[] buffer = new byte[16];
            await wrongSession.ReceiveAsync(buffer, timeout.Token);
        });

        Assert.NotEqual(sessionId, otherSessionId);
    }

    [Fact]
    public async Task RelayEnforcesBandwidthQuota()
    {
        string directory = ServerTestHost.CreateTempDirectory();
        ServerOptions options = ServerTestHost.CreateOptions(directory) with
        {
            RelayUrl = "https://relay.example/relay",
            RelayPerSessionBytesPerSecond = 8,
        };

        await using ServerTestHost host = await ServerTestHost.StartAsync(options);
        (string sessionId, string controllerToken, string hostToken) = await CreateApprovedSessionAsync(host);
        using ClientWebSocket controller = await ConnectRelayAsync(host, await GetRelayTokenAsync(host, sessionId, controllerToken));
        using ClientWebSocket hostSocket = await ConnectRelayAsync(host, await GetRelayTokenAsync(host, sessionId, hostToken));

        byte[] payload = new byte[128];
        await controller.SendAsync(payload, WebSocketMessageType.Binary, true, CancellationToken.None);

        byte[] buffer = new byte[16];
        WebSocketReceiveResult result = await controller.ReceiveAsync(buffer, CancellationToken.None);
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, result.CloseStatus);
    }

    private static async Task<(string SessionId, string ControllerToken, string HostToken)> CreateApprovedSessionAsync(
        ServerTestHost host)
    {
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

        using HttpResponseMessage approved = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/approve",
            target,
            new { approved = true }));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        JsonElement approval = await approved.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        return (sessionId, controllerToken, approval.GetProperty("token").GetString()!);
    }

    private static async Task<string> GetRelayTokenAsync(ServerTestHost host, string sessionId, string sessionToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/relay/token?sessionId={Uri.EscapeDataString(sessionId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);

        using HttpResponseMessage response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        return body.GetProperty("token").GetString()!;
    }

    private static async Task<ClientWebSocket> ConnectRelayAsync(ServerTestHost host, string token)
    {
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(BuildRelayUri(host, token), CancellationToken.None);
        return socket;
    }

    private static Uri BuildRelayUri(ServerTestHost host, string token) =>
        new(string.Concat(
            host.BaseAddress.Replace("http://", "ws://", StringComparison.Ordinal),
            "/relay?token=",
            Uri.EscapeDataString(token)));

    private static async Task<byte[]> ReceiveBinaryAsync(ClientWebSocket socket)
    {
        byte[] buffer = new byte[8192];
        using var message = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, CancellationToken.None);
            Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return message.ToArray();
            }
        }
    }
}
