using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NyanDesk.Ipc;
using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Drivers;
using NyanDesk.Kernel.Input;
using NyanDesk.Protocol.Input;
using NyanDesk.Shell.Linux;

namespace NyanDesk.Shell.Tests;

/// <summary>
/// Verifies the startup capture/input probing contract exposed to the web UI,
/// including the two no-display degradation states and explicit failure reasons.
/// </summary>
public sealed class CaptureBridgeTests
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ncb-" + Guid.NewGuid().ToString("N")[..12]);

    private static async Task InitializeWebRootAsync(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "web", "assets"));
        await File.WriteAllTextAsync(
            Path.Combine(root, "web", "index.html"),
            "<!doctype html><html><head><title>NyanDesk</title></head><body><div id=\"app\"></div></body></html>");
    }

    private async Task<string> PrepareWebRootAsync(string name)
    {
        string root = Path.Combine(_root, name);
        await InitializeWebRootAsync(root);
        return Path.Combine(root, "web");
    }

    [Fact]
    public async Task Status_DefaultSourcesReportHeadlessDegradationAndExplicitReasons()
    {
        await using ProbeSession session = await StartAsync(new HostBridgeOptions
        {
            WebRoot = await PrepareWebRootAsync("default"),
            Version = "0.4.9-alpha-test",
            Port = 0,
            DataDirectory = Path.Combine(_root, "data-default"),
            IpcEndpoint = NewEndpoint("default"),
        });

        (HttpStatusCode status, JsonElement body) = await session.SendAsync(HttpMethod.Get, "/host/api/status");
        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement capture = body.GetProperty("capture");
        Assert.Equal("headless_frames", capture.GetProperty("state").GetString());
        Assert.Equal("无显示器，仅画面", capture.GetProperty("label").GetString());
        Assert.Equal("no_displays", capture.GetProperty("reasonCode").GetString());
        Assert.Contains(
            "未检测到物理显示器",
            capture.GetProperty("reasonText").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(0, capture.GetProperty("physicalDisplayCount").GetInt32());
        Assert.True(capture.GetProperty("windowsVerificationPending").GetBoolean());
        Assert.Equal("headless", capture.GetProperty("selected").GetProperty("sourceId").GetString());

        JsonElement sources = capture.GetProperty("sources");
        Assert.Equal(4, sources.GetArrayLength());
        Assert.Equal(
            ["dxgi", "wgc", "virtual-display", "headless"],
            sources.EnumerateArray().Select(item => item.GetProperty("sourceId").GetString() ?? string.Empty).ToArray());
        Assert.Equal("platform_unsupported", sources[0].GetProperty("reason").GetString());
        Assert.True(sources[0].GetProperty("windowsVerificationPending").GetBoolean());
        Assert.Equal("platform_unsupported", sources[1].GetProperty("reason").GetString());
        Assert.True(sources[1].GetProperty("windowsVerificationPending").GetBoolean());
        Assert.Equal("driver_not_installed", sources[2].GetProperty("reason").GetString());
        Assert.Contains("可选组件", sources[2].GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.True(sources[3].GetProperty("available").GetBoolean());

        JsonElement input = capture.GetProperty("input");
        Assert.False(input.GetProperty("available").GetBoolean());
        Assert.Equal("输入不可用", input.GetProperty("label").GetString());
        Assert.Contains("SendInput", input.GetProperty("reasonText").GetString(), StringComparison.Ordinal);
        Assert.Equal(3, input.GetProperty("backends").GetArrayLength());

        JsonElement drivers = capture.GetProperty("drivers");
        Assert.False(drivers.GetProperty("bundledInInstaller").GetBoolean());
        Assert.True(drivers.GetProperty("requiresUserInstall").GetBoolean());
        Assert.Equal(2, drivers.GetProperty("adapters").GetArrayLength());
        Assert.All(
            drivers.GetProperty("adapters").EnumerateArray(),
            adapter =>
            {
                Assert.Equal("not_installed", adapter.GetProperty("state").GetString());
                Assert.False(adapter.GetProperty("bundledInInstaller").GetBoolean());
            });
    }

    [Fact]
    public async Task Status_PhysicalSourceInjectedOverrideReportsReadyWithLayout()
    {
        var source = new StaticCaptureSource(
            CaptureSourceKind.DxgiDesktopDuplication,
            "dxgi",
            "DXGI 桌面复制",
            available: true,
            CaptureFailureReason.None,
            "DXGI Desktop Duplication（待 Windows 验收）",
            [
                new DisplayDescriptor(0, "\\\\.\\DISPLAY1", "AMD Radeon", 2560, 1600, 0, 0, true, false),
                new DisplayDescriptor(1, "\\\\.\\DISPLAY2", "AMD Radeon", 1920, 1080, 2560, 0, false, false),
            ]);
        var recorded = new List<InputEvent>();
        var input = new StaticInputBackend(
            InputBackendKind.SendInput,
            "sendinput",
            "SendInput",
            available: true,
            InputFailureReason.None,
            "Win32 SendInput（待 Windows 验收）",
            recorded);

        await using ProbeSession session = await StartAsync(new HostBridgeOptions
        {
            WebRoot = await PrepareWebRootAsync("ready"),
            Version = "0.4.9-alpha-test",
            Port = 0,
            DataDirectory = Path.Combine(_root, "data-ready"),
            IpcEndpoint = NewEndpoint("ready"),
            CaptureSources = [source],
            InputBackends = [input],
        });

        (HttpStatusCode status, JsonElement body) = await session.SendAsync(HttpMethod.Get, "/host/api/status");
        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement capture = body.GetProperty("capture");
        Assert.Equal("ready", capture.GetProperty("state").GetString());
        Assert.Equal("画面源正常", capture.GetProperty("label").GetString());
        Assert.Equal(2, capture.GetProperty("physicalDisplayCount").GetInt32());
        Assert.Equal(2560, capture.GetProperty("displays")[0].GetProperty("width").GetInt32());
        Assert.Equal(2560, capture.GetProperty("displays")[1].GetProperty("left").GetInt32());
        Assert.True(capture.GetProperty("displays")[0].GetProperty("primary").GetBoolean());

        JsonElement inputView = capture.GetProperty("input");
        Assert.True(inputView.GetProperty("available").GetBoolean());
        Assert.Equal("sendinput", inputView.GetProperty("selected").GetProperty("backendId").GetString());
        Assert.True(inputView.GetProperty("selected").GetProperty("windowsVerificationPending").GetBoolean());
    }

    [Fact]
    public async Task Status_HeadlessDisabledReportsNoFramesAndReasons()
    {
        await using ProbeSession session = await StartAsync(new HostBridgeOptions
        {
            WebRoot = await PrepareWebRootAsync("noframes"),
            Version = "0.4.9-alpha-test",
            Port = 0,
            DataDirectory = Path.Combine(_root, "data-noframes"),
            IpcEndpoint = NewEndpoint("noframes"),
            EnableHeadlessCompositor = false,
        });

        (HttpStatusCode status, JsonElement body) = await session.SendAsync(HttpMethod.Get, "/host/api/status");
        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement capture = body.GetProperty("capture");
        Assert.Equal("no_frames", capture.GetProperty("state").GetString());
        Assert.Equal("无可用画面", capture.GetProperty("label").GetString());
        Assert.Equal("platform_unsupported", capture.GetProperty("reasonCode").GetString());
        string detail = capture.GetProperty("reasonText").GetString() ?? string.Empty;
        Assert.Contains("Headless 合成器已禁用", detail, StringComparison.Ordinal);
        Assert.Contains("DXGI 桌面复制", detail, StringComparison.Ordinal);
        Assert.False(capture.TryGetProperty("selected", out _));
    }

    [Fact]
    public async Task Status_ProbeExceptionsBecomeStructuredReasonsNotServerErrors()
    {
        await using ProbeSession session = await StartAsync(new HostBridgeOptions
        {
            WebRoot = await PrepareWebRootAsync("broken"),
            Version = "0.4.9-alpha-test",
            Port = 0,
            DataDirectory = Path.Combine(_root, "data-broken"),
            IpcEndpoint = NewEndpoint("broken"),
            CaptureSources = [new ThrowingCaptureSource()],
            InputBackends = [new ThrowingInputBackend()],
            DriverAdapters = [new ThrowingDriverAdapter()],
        });

        (HttpStatusCode status, JsonElement body) = await session.SendAsync(HttpMethod.Get, "/host/api/status");
        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement capture = body.GetProperty("capture");
        Assert.Equal("no_frames", capture.GetProperty("state").GetString());
        Assert.Equal("无可用画面", capture.GetProperty("label").GetString());
        Assert.Equal("initialization_failed", capture.GetProperty("reasonCode").GetString());
        Assert.Contains("探测异常", capture.GetProperty("reasonText").GetString(), StringComparison.Ordinal);
        JsonElement probe = capture.GetProperty("sources")[0];
        Assert.Equal("initialization_failed", probe.GetProperty("reason").GetString());
        Assert.Contains("probe exploded", probe.GetProperty("detail").GetString(), StringComparison.Ordinal);

        JsonElement input = capture.GetProperty("input");
        Assert.False(input.GetProperty("available").GetBoolean());
        Assert.Equal("initialization_failed", input.GetProperty("reasonCode").GetString());
        JsonElement adapter = capture.GetProperty("drivers").GetProperty("adapters")[0];
        Assert.Equal("detection_failed", adapter.GetProperty("state").GetString());
        Assert.Contains("driver probe failed", adapter.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    private async Task<ProbeSession> StartAsync(HostBridgeOptions options)
    {
        HostBridge bridge = await HostBridge.StartAsync(options);
        using var client = new HttpClient { BaseAddress = bridge.Url };
        string bootstrap = await client.GetStringAsync(HostBridge.BootstrapPath);
        string token = Regex.Match(bootstrap, "\"token\":\"([0-9a-f]{64})\"").Groups[1].Value;
        return new ProbeSession(bridge, token, _root);
    }

    private IpcServerEndpoint NewEndpoint(string name)
    {
        string id = name + "-" + Guid.NewGuid().ToString("N")[..8];
        return OperatingSystem.IsWindows()
            ? IpcServerEndpoint.ForNamedPipe("NyanDesk.CaptureBridge.Tests." + id)
            : IpcServerEndpoint.ForUnixSocket(Path.Combine(_root, id + ".sock"));
    }

    private sealed class ProbeSession : IAsyncDisposable
    {
        private readonly HostBridge _bridge;
        private readonly HttpClient _client;
        private readonly string _root;
        private readonly string _token;

        public ProbeSession(HostBridge bridge, string token, string root)
        {
            _bridge = bridge;
            _token = token;
            _root = root;
            _client = new HttpClient { BaseAddress = bridge.Url };
        }

        public async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
            HttpMethod method,
            string path,
            string? json = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add(HostBridge.TokenHeader, _token);
            if (json is not null)
            {
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            using HttpResponseMessage response = await _client.SendAsync(request);
            string text = await response.Content.ReadAsStringAsync();
            return (response.StatusCode, JsonDocument.Parse(text).RootElement.Clone());
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _bridge.DisposeAsync();
            if (Directory.Exists(_root))
            {
                try
                {
                    Directory.Delete(_root, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private sealed class ThrowingCaptureSource : ICaptureSource
    {
        public CaptureSourceKind Kind => CaptureSourceKind.DxgiDesktopDuplication;

        public string Id => "throwing-capture";

        public string Label => "Throwing Capture";

        public CaptureProbeResult Probe(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("probe exploded");

        public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("capture exploded");
    }

    private sealed class ThrowingInputBackend : IInputInjectionBackend
    {
        public InputBackendKind Kind => InputBackendKind.SendInput;

        public string Id => "throwing-input";

        public string Label => "Throwing Input";

        public InputBackendProbe Probe() => throw new InvalidOperationException("input probe exploded");

        public InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("inject exploded");
    }

    private sealed class ThrowingDriverAdapter : IOptionalDriverAdapter
    {
        public string Id => "throwing-driver";

        public OptionalDriverKind Kind => OptionalDriverKind.VirtualDisplay;

        public string DisplayName => "Throwing Driver";

        public DriverAdapterProbe Probe() => throw new InvalidOperationException("driver probe failed");
    }
}
