using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Web;

namespace NyanDesk.Server.Tests;

public sealed class WebConsoleTests
{
    private const string CsrfHeader = WebEndpoints.CsrfHeader;
    private const string CsrfValue = "1";

    [Fact]
    public async Task App_ServesSharedIndexAndAssets()
    {
        ServerOptions options = CreateWebOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage index = await host.Client.GetAsync("/app/");
        string html = await index.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        Assert.Contains("NyanDesk Web Test", html, StringComparison.Ordinal);
        Assert.Equal("DENY", index.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-store", index.Headers.GetValues("Cache-Control").Single());
        Assert.Contains("Content-Security-Policy", index.Headers.Select(pair => pair.Key), StringComparer.OrdinalIgnoreCase);

        using HttpResponseMessage asset = await host.Client.GetAsync("/app/assets/app.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Contains("console.log", await asset.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task KernelManifest_ListsVersionedResources()
    {
        ServerOptions options = CreateWebOptions(out _) with { Version = "0.4.2-alpha-test" };
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage response = await host.Client.GetAsync(WebEndpoints.KernelManifestPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        WebKernelManifestResponse? manifest = await response.Content
            .ReadFromJsonAsync<WebKernelManifestResponse>(TestProtocol.Json);
        Assert.NotNull(manifest);
        Assert.Equal("0.4.2-alpha-test", manifest!.Version);
        Assert.Equal(2, manifest.Files.Count);

        WebKernelFileResponse kernel = Assert.Single(manifest.Files, file => file.Path == "kernel.js");
        Assert.Equal("/app/kernel/0.4.2-alpha-test/kernel.js", kernel.Url);
        Assert.True(kernel.Size > 0);
        Assert.Equal(64, kernel.Sha256.Length);

        using HttpResponseMessage kernelResponse = await host.Client.GetAsync(kernel.Url);
        Assert.Equal(HttpStatusCode.OK, kernelResponse.StatusCode);
        Assert.Contains("describeKernel", await kernelResponse.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using HttpResponseMessage stale = await host.Client.GetAsync("/app/kernel/0.4.1-old/kernel.js");
        Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
    }

    [Fact]
    public async Task WebLogin_RequiresCsrfHeaderAndRejectsUniformly()
    {
        ServerOptions options = CreateWebOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage missingHeader = await host.Client.PostAsJsonAsync(
            WebEndpoints.WebLoginPath,
            new { deviceName = options.WebBootstrapDeviceName, serverKey = ServerTestHost.TestServerKey });
        Assert.Equal(HttpStatusCode.Forbidden, missingHeader.StatusCode);

        using HttpResponseMessage evilOrigin = await PostLoginAsync(
            host.Client,
            options.WebBootstrapDeviceName,
            ServerTestHost.TestServerKey,
            origin: "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, evilOrigin.StatusCode);

        using HttpResponseMessage wrongKey = await PostLoginAsync(
            host.Client,
            options.WebBootstrapDeviceName,
            "wrong-key-wrong-key-wrong-key-wrong-key-wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKey.StatusCode);
        WebErrorEnvelope wrongKeyError = await ReadWebErrorAsync(wrongKey);

        using HttpResponseMessage wrongName = await PostLoginAsync(
            host.Client,
            "not-the-bootstrap-name",
            ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongName.StatusCode);
        WebErrorEnvelope wrongNameError = await ReadWebErrorAsync(wrongName);

        Assert.Equal("login_failed", wrongKeyError.Error.Code);
        Assert.Equal(wrongKeyError.Error.Message, wrongNameError.Error.Message);
    }

    [Fact]
    public async Task WebLogin_BootstrapNameStopsWorkingAfterFirstDevice()
    {
        ServerOptions options = CreateWebOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage fallback = await PostLoginAsync(
            host.Client,
            options.WebBootstrapDeviceName,
            ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.OK, fallback.StatusCode);
        Assert.True(HasSessionCookie(fallback));

        DeviceIdentity identity = DeviceIdentity.Create();
        using HttpResponseMessage registration = await TestProtocol.RegisterAsync(host.Client, identity);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        using HttpResponseMessage bootstrapAfterRegistration = await PostLoginAsync(
            host.Client,
            options.WebBootstrapDeviceName,
            ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.Unauthorized, bootstrapAfterRegistration.StatusCode);

        using HttpResponseMessage deviceLogin = await PostLoginAsync(
            host.Client,
            "office-pc",
            ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.OK, deviceLogin.StatusCode);
        WebLoginResponse? login = await deviceLogin.Content.ReadFromJsonAsync<WebLoginResponse>(TestProtocol.Json);
        Assert.NotNull(login);
        Assert.Equal("office-pc", login!.DeviceName);
        Assert.Equal(options.Version, login.ServerVersion);
        TimeSpan ttl = login.ExpiresAtUtc - DateTime.UtcNow;
        Assert.InRange(ttl, TimeSpan.FromHours(3.9), TimeSpan.FromHours(4.1));
    }

    [Fact]
    public async Task WebSession_DevicesAndLogoutFlow()
    {
        ServerOptions options = CreateWebOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        DeviceIdentity identity = DeviceIdentity.Create();
        using HttpResponseMessage registration = await TestProtocol.RegisterAsync(host.Client, identity);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        using HttpResponseMessage login = await PostLoginAsync(
            host.Client,
            "office-pc",
            ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        string cookie = ReadSessionCookiePair(login);

        using HttpResponseMessage session = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            WebEndpoints.SessionPath,
            cookie);
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        WebSessionResponse? sessionBody = await session.Content
            .ReadFromJsonAsync<WebSessionResponse>(TestProtocol.Json);
        Assert.NotNull(sessionBody);
        Assert.True(sessionBody!.Authenticated);
        Assert.Equal("office-pc", sessionBody.DeviceName);

        using HttpResponseMessage devices = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            WebEndpoints.DevicesPath,
            cookie);
        Assert.Equal(HttpStatusCode.OK, devices.StatusCode);
        WebDeviceListResponse? deviceBody = await devices.Content
            .ReadFromJsonAsync<WebDeviceListResponse>(TestProtocol.Json);
        Assert.NotNull(deviceBody);
        Assert.Equal(1, deviceBody!.Count);
        WebDeviceSummary device = Assert.Single(deviceBody.Devices);
        Assert.Equal(identity.DeviceCode.ToDisplayString(), device.DeviceCodeDisplay);
        Assert.Equal("office-pc", device.DeviceName);

        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, WebEndpoints.WebLogoutPath);
        logoutRequest.Headers.TryAddWithoutValidation("Cookie", cookie);
        logoutRequest.Headers.Add(CsrfHeader, CsrfValue);
        using HttpResponseMessage logout = await host.Client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using HttpResponseMessage sessionAfterLogout = await SendWithCookieAsync(
            host.Client,
            HttpMethod.Get,
            WebEndpoints.SessionPath,
            cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionAfterLogout.StatusCode);

        using HttpResponseMessage devicesWithoutCookie = await host.Client.GetAsync(WebEndpoints.DevicesPath);
        Assert.Equal(HttpStatusCode.Unauthorized, devicesWithoutCookie.StatusCode);
    }

    [Fact]
    public async Task WebLogin_AfterFiveFailures_IsRateLimited()
    {
        ServerOptions options = CreateWebOptions(out _);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            using HttpResponseMessage failure = await PostLoginAsync(
                host.Client,
                options.WebBootstrapDeviceName,
                "wrong-key-wrong-key-wrong-key-wrong-key-wrong");
            Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
        }

        using HttpResponseMessage blocked = await PostLoginAsync(
            host.Client,
            options.WebBootstrapDeviceName,
            ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        WebErrorEnvelope error = await ReadWebErrorAsync(blocked);
        Assert.Equal("rate_limited", error.Error.Code);
    }

    private static ServerOptions CreateWebOptions(out string tempRoot)
    {
        tempRoot = ServerTestHost.CreateTempDirectory();
        string webRoot = Path.Combine(tempRoot, "web");
        string kernelRoot = Path.Combine(tempRoot, "web-kernel");
        Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
        Directory.CreateDirectory(kernelRoot);
        File.WriteAllText(
            Path.Combine(webRoot, "index.html"),
            "<!doctype html><html><head><title>NyanDesk Web Test</title></head><body><div id=\"app\"></div></body></html>");
        File.WriteAllText(Path.Combine(webRoot, "assets", "app.js"), "console.log('nyandesk');");
        File.WriteAllText(
            Path.Combine(kernelRoot, "kernel.js"),
            "export function describeKernel(){return {runtime:'browser'};}");
        File.WriteAllText(Path.Combine(kernelRoot, "kernel.json"), "{\"apiVersion\":1}");

        return ServerTestHost.CreateOptions(tempRoot) with
        {
            WebRoot = webRoot,
            WebKernelRoot = kernelRoot,
        };
    }

    private static Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client,
        string deviceName,
        string serverKey,
        string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, WebEndpoints.WebLoginPath)
        {
            Content = JsonContent.Create(new { deviceName, serverKey }),
        };
        request.Headers.Add(CsrfHeader, CsrfValue);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SendWithCookieAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string cookie)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request);
    }

    private static bool HasSessionCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values) &&
        values.Any(value => value.Contains(WebEndpoints.SessionCookieName + "=", StringComparison.Ordinal));

    private static string ReadSessionCookiePair(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values));
        string setCookie = Assert.Single(
            values,
            value => value.Contains(WebEndpoints.SessionCookieName + "=", StringComparison.Ordinal));
        Assert.Contains("HttpOnly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SameSite=Strict", setCookie, StringComparison.OrdinalIgnoreCase);
        return setCookie.Split(';', 2)[0];
    }

    private static async Task<WebErrorEnvelope> ReadWebErrorAsync(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        WebErrorEnvelope? body = JsonSerializer.Deserialize<WebErrorEnvelope>(text, TestProtocol.Json);
        Assert.NotNull(body);
        return body!;
    }
}
