using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Admin;
using NyanDesk.Server.Web;

namespace NyanDesk.Server.Tests;

public sealed class AdminConsoleTests
{
    private const string AdminCode = "test-admin-code";
    private const string AdminPath = "/admin/safe-" + AdminCode;
    private const string CsrfHeader = WebEndpoints.CsrfHeader;

    [Fact]
    public async Task HiddenEntry_IsNotAdvertised_AndWrongCodeIs404()
    {
        ServerOptions options = CreateAdminOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage health = await host.Client.GetAsync("/api/v1/health");
        string healthText = await health.Content.ReadAsStringAsync();
        Assert.DoesNotContain("admin", healthText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AdminCode, healthText, StringComparison.Ordinal);

        using HttpResponseMessage app = await host.Client.GetAsync("/app/");
        string appHtml = await app.Content.ReadAsStringAsync();
        Assert.DoesNotContain("admin", appHtml, StringComparison.OrdinalIgnoreCase);

        using HttpResponseMessage root = await host.Client.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.NotFound, root.StatusCode);

        using HttpResponseMessage wrong = await host.Client.GetAsync("/admin/safe-wrong-code/");
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);

        using HttpResponseMessage page = await host.Client.GetAsync(AdminPath + "/");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Admin Test Page", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using HttpResponseMessage asset = await host.Client.GetAsync(AdminPath + "/assets/admin.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
    }

    [Fact]
    public async Task AdminLogin_UsesServerKey_AndSessionLifecycle()
    {
        ServerOptions options = CreateAdminOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage noCsrf = await host.Client.PostAsJsonAsync(
            AdminPath + "/api/login",
            new { serverKey = ServerTestHost.TestServerKey });
        Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);

        using HttpResponseMessage wrongKey = await PostAdminLoginAsync(host.Client, "wrong-key");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKey.StatusCode);

        using HttpResponseMessage login = await PostAdminLoginAsync(host.Client, ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        string cookie = ReadCookiePair(login);

        using HttpResponseMessage session = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/session",
            cookie);
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);

        using HttpResponseMessage logout = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Post,
            AdminPath + "/api/logout",
            cookie,
            csrf: true);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using HttpResponseMessage afterLogout = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/session",
            cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task HostClientAndCrossOrigin_AreRejectedFromAdmin()
    {
        ServerOptions options = CreateAdminOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using var hostPageRequest = new HttpRequestMessage(HttpMethod.Get, AdminPath + "/");
        hostPageRequest.Headers.TryAddWithoutValidation("User-Agent", "NyanDeskHost/1.0 (Linux WebKitGTK)");
        using HttpResponseMessage hostPage = await host.Client.SendAsync(hostPageRequest);
        Assert.Equal(HttpStatusCode.Forbidden, hostPage.StatusCode);

        using var hostLogin = new HttpRequestMessage(HttpMethod.Post, AdminPath + "/api/login")
        {
            Content = JsonContent.Create(new { serverKey = ServerTestHost.TestServerKey }),
        };
        hostLogin.Headers.Add(CsrfHeader, "1");
        hostLogin.Headers.Add(AdminEndpoints.HostClientHeader, "1");
        using HttpResponseMessage hostLoginResponse = await host.Client.SendAsync(hostLogin);
        Assert.Equal(HttpStatusCode.Forbidden, hostLoginResponse.StatusCode);

        using var crossOrigin = new HttpRequestMessage(HttpMethod.Post, AdminPath + "/api/login")
        {
            Content = JsonContent.Create(new { serverKey = ServerTestHost.TestServerKey }),
        };
        crossOrigin.Headers.Add(CsrfHeader, "1");
        crossOrigin.Headers.Add("Origin", "https://evil.example");
        using HttpResponseMessage crossOriginResponse = await host.Client.SendAsync(crossOrigin);
        Assert.Equal(HttpStatusCode.Forbidden, crossOriginResponse.StatusCode);
    }

    [Fact]
    public async Task AdminDevices_ReturnsRegisteredDevices()
    {
        ServerOptions options = CreateAdminOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        DeviceIdentity identity = DeviceIdentity.Create();
        using HttpResponseMessage registration = await TestProtocol.RegisterAsync(host.Client, identity);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        using HttpResponseMessage login = await PostAdminLoginAsync(host.Client, ServerTestHost.TestServerKey);
        string cookie = ReadCookiePair(login);

        using HttpResponseMessage devices = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/devices",
            cookie);
        Assert.Equal(HttpStatusCode.OK, devices.StatusCode);
        WebDeviceListResponse? body = await devices.Content
            .ReadFromJsonAsync<WebDeviceListResponse>(TestProtocol.Json);
        Assert.NotNull(body);
        Assert.Equal(1, body!.Count);
        Assert.Equal(identity.DeviceCode.ToDisplayString(), body.Devices[0].DeviceCodeDisplay);
    }

    [Fact]
    public async Task AdminKeyReset_RotatesKey_AndRevokesWebSessions()
    {
        ServerOptions options = CreateAdminOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        // Web login needs the CSRF header.
        using var webLoginRequest = new HttpRequestMessage(HttpMethod.Post, WebEndpoints.WebLoginPath)
        {
            Content = JsonContent.Create(new
            {
                deviceName = options.WebBootstrapDeviceName,
                serverKey = ServerTestHost.TestServerKey,
            }),
        };
        webLoginRequest.Headers.Add(CsrfHeader, "1");
        using HttpResponseMessage webLoginResponse = await host.Client.SendAsync(webLoginRequest);
        Assert.Equal(HttpStatusCode.OK, webLoginResponse.StatusCode);
        string webCookie = ReadCookiePair(webLoginResponse, WebEndpoints.SessionCookieName);

        using HttpResponseMessage adminLogin = await PostAdminLoginAsync(host.Client, ServerTestHost.TestServerKey);
        string adminCookie = ReadCookiePair(adminLogin);

        using HttpResponseMessage reset = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Post,
            AdminPath + "/api/keys/reset",
            adminCookie,
            csrf: true);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        AdminKeyResetResponse? rotated = await reset.Content
            .ReadFromJsonAsync<AdminKeyResetResponse>(TestProtocol.Json);
        Assert.NotNull(rotated);
        Assert.NotEqual(ServerTestHost.TestServerKey, rotated!.ServerKey);
        Assert.Equal(114, rotated.ServerKey.Length);
        Assert.Equal(64, rotated.Fingerprint.Length);
        string newAdminCookie = ReadCookiePair(reset);

        using HttpResponseMessage webSessionAfter = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            WebEndpoints.SessionPath,
            webCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, webSessionAfter.StatusCode);

        using HttpResponseMessage oldAdminSession = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/session",
            adminCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, oldAdminSession.StatusCode);

        using HttpResponseMessage newAdminSession = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/session",
            newAdminCookie);
        Assert.Equal(HttpStatusCode.OK, newAdminSession.StatusCode);

        using HttpResponseMessage oldKeyLogin = await PostAdminLoginAsync(host.Client, ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.Unauthorized, oldKeyLogin.StatusCode);

        using HttpResponseMessage newKeyLogin = await PostAdminLoginAsync(host.Client, rotated.ServerKey);
        Assert.Equal(HttpStatusCode.OK, newKeyLogin.StatusCode);

        using HttpResponseMessage audit = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/audit?limit=50",
            newAdminCookie);
        string auditText = await audit.Content.ReadAsStringAsync();
        Assert.Contains("admin.key_reset", auditText, StringComparison.Ordinal);
        Assert.DoesNotContain(rotated.ServerKey, auditText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdminAudit_IsQueryOnly_AndServerLogsStreamSeparately()
    {
        ServerOptions options = CreateAdminOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);
        AdminServerLogHub hub = host.App.Services.GetRequiredService<AdminServerLogHub>();

        using HttpResponseMessage login = await PostAdminLoginAsync(host.Client, ServerTestHost.TestServerKey);
        string cookie = ReadCookiePair(login);
        Assert.True(hub.IsIdle);

        using HttpResponseMessage audit = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/audit?limit=20&kind=admin.login",
            cookie);
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        AdminAuditResponse? auditBody = await audit.Content
            .ReadFromJsonAsync<AdminAuditResponse>(TestProtocol.Json);
        Assert.NotNull(auditBody);
        Assert.Single(auditBody!.Events);
        Assert.Equal("admin.login.succeeded", auditBody.Events[0].Kind);

        // The old audit WebSocket endpoint is gone; audit stays a pure query page.
        using HttpResponseMessage oldAuditSocket = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/logs/ws",
            cookie);
        Assert.Equal(HttpStatusCode.NotFound, oldAuditSocket.StatusCode);

        string logFilePath = ServerDataLayout.GetServerLogFilePath(host.DataDirectory);
        Assert.True(File.Exists(logFilePath));
        using HttpResponseMessage serverLogs = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            AdminPath + "/api/server-logs?limit=50",
            cookie);
        Assert.Equal(HttpStatusCode.OK, serverLogs.StatusCode);
        AdminServerLogResponse? logBody = await serverLogs.Content
            .ReadFromJsonAsync<AdminServerLogResponse>(TestProtocol.Json);
        Assert.NotNull(logBody);
        Assert.True(logBody!.Count > 0);
        Assert.Contains(logBody.Lines, line => line.Contains("Admin session created.", StringComparison.Ordinal));

        string wsUri = host.BaseAddress.Replace("http://", "ws://", StringComparison.Ordinal) +
            AdminPath + "/api/server-logs/ws";
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Cookie", cookie);
        await socket.ConnectAsync(new Uri(wsUri), CancellationToken.None);

        string ready = await ReceiveTextAsync(socket);
        Assert.Contains("\"ready\"", ready, StringComparison.Ordinal);
        Assert.Equal(1, hub.SubscriberCount);

        string probe = "server-log-push-probe-" + Guid.NewGuid().ToString("N");
        ILogger logger = host.App.Services.GetRequiredService<ILoggerFactory>().CreateLogger("NyanDesk.Test");
        logger.LogInformation("{Probe}", probe);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        string pushed = await ReceiveTextAsync(socket, timeout.Token);
        Assert.Contains("\"log\"", pushed, StringComparison.Ordinal);
        Assert.Contains(probe, pushed, StringComparison.Ordinal);
        Assert.Contains(probe, await File.ReadAllTextAsync(logFilePath), StringComparison.Ordinal);

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        await WaitUntilAsync(() => hub.IsIdle, TimeSpan.FromSeconds(5));
        Assert.Equal(0, hub.SubscriberCount);
    }

    private static ServerOptions CreateAdminOptions(out string tempRoot)
    {
        tempRoot = ServerTestHost.CreateTempDirectory();
        string webRoot = Path.Combine(tempRoot, "web");
        string kernelRoot = Path.Combine(tempRoot, "web-kernel");
        Directory.CreateDirectory(Path.Combine(webRoot, "admin", "assets"));
        Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
        Directory.CreateDirectory(kernelRoot);
        File.WriteAllText(
            Path.Combine(webRoot, "index.html"),
            "<!doctype html><html><head><title>NyanDesk</title></head><body><div id=\"app\"></div></body></html>");
        File.WriteAllText(Path.Combine(webRoot, "assets", "app.js"), "console.log('app');");
        File.WriteAllText(
            Path.Combine(webRoot, "admin", "index.html"),
            "<!doctype html><html><head><title>Admin Test Page</title></head><body><div id=\"app\"></div></body></html>");
        File.WriteAllText(Path.Combine(webRoot, "admin", "assets", "admin.js"), "console.log('admin');");
        File.WriteAllText(
            Path.Combine(kernelRoot, "kernel.js"),
            "export function describeKernel(){return {runtime:'browser'};}");
        File.WriteAllText(Path.Combine(kernelRoot, "kernel.json"), "{\"apiVersion\":1}");

        return ServerTestHost.CreateOptions(tempRoot) with
        {
            WebRoot = webRoot,
            WebKernelRoot = kernelRoot,
            AdminEntryCode = AdminCode,
        };
    }

    private static Task<HttpResponseMessage> PostAdminLoginAsync(HttpClient client, string serverKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, AdminPath + "/api/login")
        {
            Content = JsonContent.Create(new { serverKey }),
        };
        request.Headers.Add(CsrfHeader, "1");
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SendWithCookieAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string cookie,
        bool csrf = false)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf)
        {
            request.Headers.Add(CsrfHeader, "1");
        }
        return client.SendAsync(request);
    }

    private static string ReadCookiePair(
        HttpResponseMessage response,
        string cookieName = AdminEndpoints.SessionCookieName)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values));
        string setCookie = Assert.Single(
            values,
            value => value.Contains(cookieName + "=", StringComparison.Ordinal));
        Assert.Contains("HttpOnly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SameSite=Strict", setCookie, StringComparison.OrdinalIgnoreCase);
        return setCookie.Split(';', 2)[0];
    }

    private static async Task<string> ReceiveTextAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken = default)
    {
        byte[] buffer = new byte[16 * 1024];
        using var stream = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await socket
                .ReceiveAsync(buffer, cancellationToken)
                .ConfigureAwait(false);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            stream.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }
            await Task.Delay(25).ConfigureAwait(false);
        }

        Assert.True(condition(), "Condition was not reached in time.");
    }
}
