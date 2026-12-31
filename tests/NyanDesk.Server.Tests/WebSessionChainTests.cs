using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Server.Web;

namespace NyanDesk.Server.Tests;

/// <summary>Browser console session creation, signaling, relay forwarding and close flow.</summary>
public sealed class WebSessionChainTests
{
    private const string CsrfHeader = WebEndpoints.CsrfHeader;
    private const string CsrfValue = "1";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task WebSession_CreateSignalRouteRelayAndClose()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        (DeviceIdentity hostIdentity, string hostCode, string hostServerToken) =
            await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        string cookie = await LoginWebAsync(host.Client, "office-pc");

        DeviceIdentity browserIdentity = DeviceIdentity.Create();
        string browserCode = browserIdentity.DeviceCode.ToCompactString();
        string browserPublicKey = EncodeBase64Url(browserIdentity.PublicKey);

        using HttpResponseMessage created = await PostWebJsonAsync(
            host.Client,
            WebEndpoints.WebSessionsPath,
            cookie,
            new { hostDeviceCode = hostCode, permission = "control", controllerPublicKey = browserPublicKey });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement ticket = await created.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string sessionId = ticket.GetProperty("sessionId").GetString()!;
        string sessionToken = ticket.GetProperty("token").GetString()!;
        string signalToken = ticket.GetProperty("signalToken").GetString()!;
        Assert.Equal(browserCode, ticket.GetProperty("controllerDeviceCode").GetString());
        Assert.Equal(EncodeBase64Url(hostIdentity.PublicKey), ticket.GetProperty("hostPublicKey").GetString());
        Assert.Equal(0u, ticket.GetProperty("hostCollisionCounter").GetUInt32());
        Assert.Equal(0, ticket.GetProperty("state").GetInt32());

        using ClientWebSocket hostSignal = await TestProtocol.ConnectSignalAsync(host, hostServerToken, true, cts.Token);
        await TestProtocol.SendHelloAsync(hostSignal, hostCode, role: "host", cancellationToken: cts.Token);
        _ = await TestProtocol.ReceiveControlAsync(hostSignal, cts.Token);

        using ClientWebSocket webSignal = await TestProtocol.ConnectSignalAsync(host, signalToken, false, cts.Token);
        await TestProtocol.SendHelloAsync(webSignal, browserCode, role: "controller", cancellationToken: cts.Token);
        ControlMessage helloAck = await TestProtocol.ReceiveControlAsync(webSignal, cts.Token);
        Assert.Equal(ControlMessageTypes.SignalHelloAck, helloAck.Type);

        using HttpResponseMessage approved = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/approve",
            hostIdentity,
            new { approved = true }), cts.Token);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        JsonElement approval = await approved.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string hostSessionToken = approval.GetProperty("token").GetString()!;

        await TestProtocol.SendFrameAsync(
            webSignal,
            FrameType.Signal,
            ControlMessageCodec.Create(
                ControlMessageTypes.SignalPeer,
                new SignalPeerPayload(
                    "session.request",
                    JsonSerializer.SerializeToElement(new { sessionId }),
                    hostCode,
                    null,
                    sessionId)),
            cts.Token);
        ControlMessage request = await TestProtocol.ReceiveControlAsync(hostSignal, cts.Token);
        SignalPeerPayload requestPayload = ControlMessageCodec.ReadPayload<SignalPeerPayload>(request);
        Assert.Equal("session.request", requestPayload.Kind);
        Assert.Equal(browserCode, requestPayload.FromDeviceCode);

        await TestProtocol.SendFrameAsync(
            hostSignal,
            FrameType.Signal,
            ControlMessageCodec.Create(
                ControlMessageTypes.SignalPeer,
                new SignalPeerPayload(
                    "session.accept",
                    JsonSerializer.SerializeToElement(new { sessionId, webrtc = false }),
                    browserCode,
                    null,
                    sessionId)),
            cts.Token);
        ControlMessage accepted = await TestProtocol.ReceiveControlAsync(webSignal, cts.Token);
        SignalPeerPayload acceptedPayload = ControlMessageCodec.ReadPayload<SignalPeerPayload>(accepted);
        Assert.Equal("session.accept", acceptedPayload.Kind);
        Assert.Equal(hostCode, acceptedPayload.FromDeviceCode);

        using var candidatesRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/candidates")
        {
            Content = JsonContent.Create(new
            {
                candidates = new[]
                {
                    new { type = "host", address = "192.168.1.20", port = 50000, priority = 100u, foundation = "web" },
                },
            }),
        };
        candidatesRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage candidates = await host.Client.SendAsync(candidatesRequest, cts.Token);
        Assert.Equal(HttpStatusCode.NoContent, candidates.StatusCode);

        using var iceRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/sessions/{sessionId}/ice");
        iceRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage ice = await host.Client.SendAsync(iceRequest, cts.Token);
        Assert.Equal(HttpStatusCode.OK, ice.StatusCode);
        JsonElement iceBody = await ice.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string webRelayToken = iceBody.GetProperty("relayToken").GetString()!;
        Assert.False(string.IsNullOrEmpty(webRelayToken));

        using var hostRelayTokenRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/v1/relay/token?sessionId=" + sessionId);
        hostRelayTokenRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hostSessionToken);
        using HttpResponseMessage hostRelayTokenResponse =
            await host.Client.SendAsync(hostRelayTokenRequest, cts.Token);
        Assert.Equal(HttpStatusCode.OK, hostRelayTokenResponse.StatusCode);
        JsonElement hostRelayBody =
            await hostRelayTokenResponse.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string hostRelayToken = hostRelayBody.GetProperty("token").GetString()!;

        using ClientWebSocket webRelay = await ConnectRelayAsync(host, webRelayToken, cts.Token);
        using ClientWebSocket hostRelay = await ConnectRelayAsync(host, hostRelayToken, cts.Token);
        byte[] ciphertext = [0xde, 0xad, 0xbe, 0xef, 0x01, 0x02];
        await webRelay.SendAsync(
            new ArraySegment<byte>(ciphertext),
            WebSocketMessageType.Binary,
            endOfMessage: true,
            cts.Token);
        byte[] buffer = new byte[64];
        WebSocketReceiveResult received = await hostRelay.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
        Assert.Equal(WebSocketMessageType.Binary, received.MessageType);
        Assert.Equal(ciphertext, buffer.AsSpan(0, received.Count).ToArray());

        using var closeRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/close");
        closeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage closed = await host.Client.SendAsync(closeRequest, cts.Token);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

        using var statusRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/sessions/{sessionId}");
        statusRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage status = await host.Client.SendAsync(statusRequest, cts.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, status.StatusCode);
    }

    [Fact]
    public async Task WebSession_RejectedStateIsObservableAndCannotRelay()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);

        (DeviceIdentity hostIdentity, string hostCode, _) =
            await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);
        string cookie = await LoginWebAsync(host.Client, "office-pc");
        DeviceIdentity browserIdentity = DeviceIdentity.Create();

        using HttpResponseMessage created = await PostWebJsonAsync(
            host.Client,
            WebEndpoints.WebSessionsPath,
            cookie,
            new
            {
                hostDeviceCode = hostCode,
                permission = "control",
                controllerPublicKey = EncodeBase64Url(browserIdentity.PublicKey),
            });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement ticket = await created.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        string sessionId = ticket.GetProperty("sessionId").GetString()!;
        string sessionToken = ticket.GetProperty("token").GetString()!;

        using HttpResponseMessage rejected = await host.Client.SendAsync(TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/approve",
            hostIdentity,
            new { approved = false }), cts.Token);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        JsonElement rejection = await rejected.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        Assert.Equal(3, rejection.GetProperty("state").GetInt32());

        using var statusRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/sessions/{sessionId}");
        statusRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage status = await host.Client.SendAsync(statusRequest, cts.Token);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        JsonElement view = await status.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        Assert.Equal(3, view.GetProperty("state").GetInt32());

        using var relayTokenRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/v1/relay/token?sessionId=" + sessionId);
        relayTokenRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage relayToken = await host.Client.SendAsync(relayTokenRequest, cts.Token);
        Assert.Equal(HttpStatusCode.Conflict, relayToken.StatusCode);

        using var closeRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/sessions/{sessionId}/close");
        closeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage closed = await host.Client.SendAsync(closeRequest, cts.Token);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

        using var afterCloseRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/sessions/{sessionId}");
        afterCloseRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        using HttpResponseMessage afterClose = await host.Client.SendAsync(afterCloseRequest, cts.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, afterClose.StatusCode);
    }

    [Fact]
    public async Task WebSessionEndpoints_RequireCookieCsrfAndValidKey()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        using var cts = new CancellationTokenSource(TestTimeout);
        (_, string hostCode, _) = await TestProtocol.CreateLoggedInDeviceAsync(host, cts.Token);

        DeviceIdentity browserIdentity = DeviceIdentity.Create();
        string browserPublicKey = EncodeBase64Url(browserIdentity.PublicKey);
        string cookie = await LoginWebAsync(host.Client, "office-pc");

        using var noCookieRequest = new HttpRequestMessage(HttpMethod.Post, WebEndpoints.WebSessionsPath)
        {
            Content = JsonContent.Create(new
            {
                hostDeviceCode = hostCode,
                permission = "control",
                controllerPublicKey = browserPublicKey,
            }),
        };
        noCookieRequest.Headers.Add(CsrfHeader, CsrfValue);
        using HttpResponseMessage noCookie = await host.Client.SendAsync(noCookieRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, noCookie.StatusCode);

        using HttpResponseMessage noCsrf = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Post,
            WebEndpoints.WebSessionsPath,
            cookie,
            new { hostDeviceCode = hostCode, permission = "control", controllerPublicKey = browserPublicKey },
            includeCsrf: false);
        Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);

        using HttpResponseMessage badKey = await PostWebJsonAsync(
            host.Client,
            WebEndpoints.WebSessionsPath,
            cookie,
            new { hostDeviceCode = hostCode, permission = "control", controllerPublicKey = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, badKey.StatusCode);

        using HttpResponseMessage unknownHost = await PostWebJsonAsync(
            host.Client,
            WebEndpoints.WebSessionsPath,
            cookie,
            new { hostDeviceCode = "123456789", permission = "control", controllerPublicKey = browserPublicKey });
        Assert.Equal(HttpStatusCode.NotFound, unknownHost.StatusCode);

        DeviceIdentity registered = DeviceIdentity.Create();
        using HttpResponseMessage registration = await TestProtocol.RegisterAsync(host.Client, registered);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        using HttpResponseMessage collision = await PostWebJsonAsync(
            host.Client,
            WebEndpoints.WebSessionsPath,
            cookie,
            new
            {
                hostDeviceCode = hostCode,
                permission = "control",
                controllerPublicKey = EncodeBase64Url(registered.PublicKey),
            });
        Assert.Equal(HttpStatusCode.Conflict, collision.StatusCode);

        using var signalNoCookieRequest = new HttpRequestMessage(HttpMethod.Post, WebEndpoints.WebSignalTokenPath)
        {
            Content = JsonContent.Create(new { publicKey = browserPublicKey }),
        };
        signalNoCookieRequest.Headers.Add(CsrfHeader, CsrfValue);
        using HttpResponseMessage signalNoCookie = await host.Client.SendAsync(signalNoCookieRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, signalNoCookie.StatusCode);

        using HttpResponseMessage signalToken = await PostWebJsonAsync(
            host.Client,
            WebEndpoints.WebSignalTokenPath,
            cookie,
            new { publicKey = browserPublicKey });
        Assert.Equal(HttpStatusCode.OK, signalToken.StatusCode);
        JsonElement body = await signalToken.Content.ReadFromJsonAsync<JsonElement>(TestProtocol.Json);
        Assert.Equal(browserIdentity.DeviceCode.ToCompactString(), body.GetProperty("deviceCode").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("token").GetString()));
    }

    private static async Task<string> LoginWebAsync(HttpClient client, string deviceName)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, WebEndpoints.WebLoginPath)
        {
            Content = JsonContent.Create(new { deviceName, serverKey = ServerTestHost.TestServerKey }),
        };
        request.Headers.Add(CsrfHeader, CsrfValue);
        using HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values));
        string setCookie = Assert.Single(
            values,
            value => value.Contains(WebEndpoints.SessionCookieName + "=", StringComparison.Ordinal));
        return setCookie.Split(';', 2)[0];
    }

    private static Task<HttpResponseMessage> PostWebJsonAsync(
        HttpClient client,
        string path,
        string cookie,
        object body) =>
        SendWithCookieAsync(client, HttpMethod.Post, path, cookie, body, includeCsrf: true);

    private static Task<HttpResponseMessage> SendWithCookieAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string cookie,
        object? body,
        bool includeCsrf)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (includeCsrf)
        {
            request.Headers.Add(CsrfHeader, CsrfValue);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    private static async Task<ClientWebSocket> ConnectRelayAsync(
        ServerTestHost host,
        string relayToken,
        CancellationToken cancellationToken)
    {
        string uri = host.BaseAddress.Replace("http://", "ws://", StringComparison.Ordinal) +
            "/relay?token=" + Uri.EscapeDataString(relayToken);
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(uri), cancellationToken);
        return socket;
    }

    private static string EncodeBase64Url(ReadOnlySpan<byte> data)
    {
        string base64 = Convert.ToBase64String(data);
        return base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
