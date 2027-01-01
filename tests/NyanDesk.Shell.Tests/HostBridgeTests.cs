using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NyanDesk.Ipc;
using NyanDesk.Shell.Linux;

namespace NyanDesk.Shell.Tests;

/// <summary>
/// Exercises the loopback bridge as the bundled web UI would: static bundle, injected
/// bootstrap token, trusted-origin checks and the JSON contract consumed by the UI.
/// </summary>
public sealed class HostBridgeTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nyandesk-host-tests-" + Guid.NewGuid().ToString("N"));
    private HostBridge _bridge = null!;
    private HttpClient _client = null!;
    private string _token = string.Empty;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_root, "assets"));
        await File.WriteAllTextAsync(
            Path.Combine(_root, "index.html"),
            "<!doctype html><html><head><title>NyanDesk</title></head><body><div id=\"app\"></div></body></html>");
        await File.WriteAllTextAsync(Path.Combine(_root, "assets", "app.js"), "console.log('nyandesk');");

        // Keep the status endpoint deterministically offline: point IPC at a path/pipe that
        // cannot exist so the test never depends on a running service.
        _bridge = await HostBridge.StartAsync(new HostBridgeOptions
        {
            WebRoot = _root,
            Version = "0.4.1-alpha-test",
            Port = 0,
            DataDirectory = _root,
            IpcEndpoint = NewEndpoint("missing"),
        });

        _client = new HttpClient { BaseAddress = _bridge.Url };

        string bootstrap = await _client.GetStringAsync(HostBridge.BootstrapPath);
        Match match = Regex.Match(bootstrap, "\"token\":\"([0-9a-f]{64})\"");
        Assert.True(match.Success, "The bootstrap script must expose a 32-byte token.");
        _token = match.Groups[1].Value;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _bridge.DisposeAsync();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private IpcServerEndpoint NewEndpoint(string name)
    {
        string id = name + "-" + Guid.NewGuid().ToString("N");
        return OperatingSystem.IsWindows()
            ? IpcServerEndpoint.ForNamedPipe("NyanDesk.Shell.Tests." + id)
            : IpcServerEndpoint.ForUnixSocket(Path.Combine(_root, id + ".sock"));
    }

    [Fact]
    public async Task Index_InjectsBootstrapScriptAndSecurityHeaders()
    {
        using HttpResponseMessage response = await _client.GetAsync("/");
        string html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(HostBridge.BootstrapPath, html, StringComparison.Ordinal);
        Assert.Contains("Content-Security-Policy", response.Headers.Select(pair => pair.Key), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-store", response.Headers.GetValues("Cache-Control").Single());
    }

    [Fact]
    public async Task Bootstrap_ExposesHostModeAndApiBase()
    {
        string bootstrap = await _client.GetStringAsync(HostBridge.BootstrapPath);

        Assert.Contains("\"mode\":\"host\"", bootstrap, StringComparison.Ordinal);
        Assert.Contains("\"apiBase\":\"/host/api\"", bootstrap, StringComparison.Ordinal);
        Assert.Contains("\"version\":\"0.4.1-alpha-test\"", bootstrap, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaticAssets_AreServedFromTheBundle()
    {
        string script = await _client.GetStringAsync("/assets/app.js");

        Assert.Contains("nyandesk", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_RequiresHostToken()
    {
        (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/host/api/status", withToken: false);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("unauthorized", body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Status_RejectsWrongToken()
    {
        (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, "/host/api/status", token: new string('0', 64));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Status_ReportsAppInfoAndOfflineService()
    {
        (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/host/api/status");

        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement app = body.GetProperty("app");
        Assert.Equal("0.4.1-alpha-test", app.GetProperty("version").GetString());
        Assert.Equal(
            OperatingSystem.IsWindows() ? "windows" : "linux",
            app.GetProperty("platform").GetString());
        Assert.Equal(_root, app.GetProperty("webRoot").GetString());

        JsonElement service = body.GetProperty("service");
        Assert.False(service.GetProperty("connected").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(service.GetProperty("error").GetString()));

        JsonElement login = body.GetProperty("login");
        Assert.False(login.GetProperty("loggedIn").GetBoolean());
    }

    [Fact]
    public async Task Status_MapsIdentityAndLoginFromLocalService()
    {
        await WithStubServiceAsync(async handler =>
        {
            (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/host/api/status");

            Assert.Equal(HttpStatusCode.OK, status);
            JsonElement service = body.GetProperty("service");
            Assert.True(service.GetProperty("connected").GetBoolean());
            JsonElement identity = service.GetProperty("identity");
            Assert.Equal("123456789", identity.GetProperty("deviceCode").GetString());
            Assert.Equal("123-456-789", identity.GetProperty("deviceCodeDisplay").GetString());
            Assert.Equal(2u, identity.GetProperty("collisionCounter").GetUInt32());

            JsonElement login = body.GetProperty("login");
            Assert.True(login.GetProperty("loggedIn").GetBoolean());
            Assert.Equal("https://desk.example.com/", login.GetProperty("serverUrl").GetString());
            Assert.Equal("abcd****wxyz", login.GetProperty("keyMasked").GetString());
            Assert.Equal("fingerprint", login.GetProperty("keyFingerprint").GetString());
            Assert.Equal(0, handler.LoginCalls);
        });
    }

    [Fact]
    public async Task Login_WithService_NeverEchoesServerKey()
    {
        await WithStubServiceAsync(async handler =>
        {
            const string key = "0123456789abcdef0123456789ABCDEF";
            (HttpStatusCode status, JsonElement body) = await SendAsync(
                HttpMethod.Post,
                "/host/api/login",
                JsonSerializer.Serialize(new { url = "https://desk.example.com", serverKey = key }));

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.True(body.GetProperty("loggedIn").GetBoolean());
            Assert.Equal("abcd****wxyz", body.GetProperty("keyMasked").GetString());
            Assert.DoesNotContain(key, body.GetRawText(), StringComparison.Ordinal);
            Assert.Equal(1, handler.LoginCalls);
            Assert.Equal(key, handler.LastServerKey);
        });
    }

    [Fact]
    public async Task AdminRoutes_AreForbiddenInDesktopHost()
    {
        using HttpResponseMessage page = await _client.GetAsync("/admin/safe-anything/");
        Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        Assert.Contains("forbidden", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/admin/safe-anything/api/login")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        using HttpResponseMessage api = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);
    }

    [Fact]
    public async Task CrossOriginRequests_AreRejected()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/host/api/status");
        request.Headers.Add(HostBridge.TokenHeader, _token);
        request.Headers.Add("Origin", "https://evil.example");
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        using HttpResponseMessage response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("ftp://desk.example.com")]
    [InlineData("http://desk.example.com")]
    [InlineData("https://user:pass@desk.example.com")]
    public async Task Login_RejectsInvalidServerUrl(string url)
    {
        (HttpStatusCode status, JsonElement body) = await SendAsync(
            HttpMethod.Post,
            "/host/api/login",
            JsonSerializer.Serialize(new { url, serverKey = new string('k', 114) }));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_url", body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Login_RejectsShortServerKey()
    {
        (HttpStatusCode status, JsonElement body) = await SendAsync(
            HttpMethod.Post,
            "/host/api/login",
            JsonSerializer.Serialize(new { url = "https://desk.example.com", serverKey = "short" }));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_server_key", body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Health_RejectsInvalidUrl()
    {
        (HttpStatusCode status, JsonElement body) = await SendAsync(
            HttpMethod.Post,
            "/host/api/server/health",
            JsonSerializer.Serialize(new { url = "file:///etc/passwd" }));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_url", body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task OpenExternal_RejectsNonHttpSchemes()
    {
        (HttpStatusCode status, JsonElement body) = await SendAsync(
            HttpMethod.Post,
            "/host/api/open-external",
            JsonSerializer.Serialize(new { url = "file:///etc/passwd" }));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_url", body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Logs_ReadHostLogFileAndRequireToken()
    {
        (HttpStatusCode unauthorized, _) = await SendAsync(HttpMethod.Get, "/host/api/logs", withToken: false);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized);

        (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/host/api/logs?limit=50");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("available").GetBoolean());
        Assert.True(body.GetProperty("count").GetInt32() > 0);
        Assert.Contains(
            body.GetProperty("lines").EnumerateArray().Select(item => item.GetString()),
            line => line != null && line.Contains("Host bridge listening", StringComparison.Ordinal));
        string path = body.GetProperty("path").GetString() ?? string.Empty;
        Assert.StartsWith(_root, Path.GetFullPath(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DebugFlag_ReportsDebugAndWritesDebugLogLines()
    {
        await using var bridge = await HostBridge.StartAsync(new HostBridgeOptions
        {
            WebRoot = _root,
            Version = "0.4.1-alpha-test",
            Port = 0,
            DataDirectory = _root,
            Debug = true,
            IpcEndpoint = NewEndpoint("d"),
        });
        using var client = new HttpClient { BaseAddress = bridge.Url };
        string bootstrap = await client.GetStringAsync(HostBridge.BootstrapPath);
        string token = Regex.Match(bootstrap, "\"token\":\"([0-9a-f]{64})\"").Groups[1].Value;

        using var request = new HttpRequestMessage(HttpMethod.Get, "/host/api/status");
        request.Headers.Add(HostBridge.TokenHeader, token);
        using HttpResponseMessage status = await client.SendAsync(request);
        string statusText = await status.Content.ReadAsStringAsync();
        Assert.True(status.IsSuccessStatusCode, $"{status.StatusCode}: {statusText}");
        JsonElement statusBody = JsonDocument.Parse(statusText).RootElement;
        Assert.True(statusBody.GetProperty("app").GetProperty("debug").GetBoolean());

        using var logsRequest = new HttpRequestMessage(HttpMethod.Get, "/host/api/logs?limit=200");
        logsRequest.Headers.Add(HostBridge.TokenHeader, token);
        using HttpResponseMessage logs = await client.SendAsync(logsRequest);
        JsonElement logsBody = JsonDocument.Parse(await logs.Content.ReadAsStringAsync()).RootElement;
        Assert.True(logsBody.GetProperty("debug").GetBoolean());
        Assert.Contains(
            logsBody.GetProperty("lines").EnumerateArray().Select(item => item.GetString()),
            line => line != null && line.Contains("[DBG]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Login_WithoutService_ReturnsServiceUnavailable()
    {
        (HttpStatusCode status, JsonElement body) = await SendAsync(
            HttpMethod.Post,
            "/host/api/login",
            JsonSerializer.Serialize(new { url = "https://desk.example.com", serverKey = new string('k', 114) }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("service_unavailable", body.GetProperty("error").GetProperty("code").GetString());
    }

    private async Task WithStubServiceAsync(Func<StubIpcHandler, Task> test)
    {
        IpcServerEndpoint endpoint = NewEndpoint("service");
        var handler = new StubIpcHandler();
        await using var server = new IpcServer(endpoint, handler);
        server.Start();

        await using var bridge = await HostBridge.StartAsync(new HostBridgeOptions
        {
            WebRoot = _root,
            Version = "0.4.1-alpha-test",
            Port = 0,
            DataDirectory = _root,
            IpcEndpoint = endpoint,
        });

        using var client = new HttpClient { BaseAddress = bridge.Url };
        string bootstrap = await client.GetStringAsync(HostBridge.BootstrapPath);
        string token = Regex.Match(bootstrap, "\"token\":\"([0-9a-f]{64})\"").Groups[1].Value;

        HttpClient previousClient = _client;
        string previousToken = _token;
        _client = client;
        _token = token;
        try
        {
            await test(handler);
        }
        finally
        {
            _client = previousClient;
            _token = previousToken;
        }
    }

    private sealed class StubIpcHandler : IIpcRequestHandler
    {
        public int LoginCalls { get; private set; }

        public string? LastServerKey { get; private set; }

        public ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new IdentityResultPayload("123456789", "public-key", "fingerprint", 2));

        public ValueTask<ServerLoginStatePayload> GetServerLoginStateAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(LoggedInState());

        public ValueTask<ServerLoginStatePayload> ServerKeyLoginAsync(
            ServerLoginRequestPayload request,
            CancellationToken cancellationToken)
        {
            LoginCalls++;
            LastServerKey = request.ServerKey;
            return ValueTask.FromResult(LoggedInState());
        }

        public ValueTask<ServerLoginStatePayload> ServerLogoutAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ServerLoginStatePayload(false, null, null, null, null, null, "fingerprint"));

        public ValueTask<ServerTlsResultPayload> ServerTlsAsync(
            ServerTlsRequestPayload request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ServerTlsResultPayload(false, 0, string.Empty, "unsupported", "stub"));

        private static ServerLoginStatePayload LoggedInState() => new(
            true,
            "https://desk.example.com/",
            "desk.example.com",
            "abcd****wxyz",
            "fingerprint",
            new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
            "fingerprint");
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpMethod method,
        string path,
        string? json = null,
        string? token = null,
        bool withToken = true)
    {
        using var request = new HttpRequestMessage(method, path);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (withToken)
        {
            request.Headers.Add(HostBridge.TokenHeader, token ?? _token);
        }

        using HttpResponseMessage response = await _client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, JsonDocument.Parse(text).RootElement.Clone());
    }
}
