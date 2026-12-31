using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using NyanDesk.Client;
using NyanDesk.Core.Certificates;
using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Ipc;
using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Drivers;
using NyanDesk.Kernel.Input;

namespace NyanDesk.Shell.Linux;

/// <summary>Options for <see cref="HostBridge"/>.</summary>
public sealed record HostBridgeOptions
{
    /// <summary>Directory that contains the built web bundle (<c>index.html</c>).</summary>
    public required string WebRoot { get; init; }

    /// <summary>Product version reported to the UI.</summary>
    public required string Version { get; init; }

    /// <summary>Web bundle version reported to the UI.</summary>
    public string? UiVersion { get; init; }

    /// <summary>Loopback port; 0 lets the OS assign one.</summary>
    public int Port { get; init; }

    /// <summary>Enables verbose logging.</summary>
    public bool Debug { get; init; }

    /// <summary>Data directory for host logs; defaults to <see cref="ShellPaths.ResolveDataDirectory"/>.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>Optional IPC endpoint override; defaults to <see cref="IpcServerEndpoint.Resolve"/>.</summary>
    public IpcServerEndpoint? IpcEndpoint { get; init; }

    /// <summary>Whether the software headless compositor fallback is available at startup.</summary>
    public bool EnableHeadlessCompositor { get; init; } = true;

    /// <summary>Optional capture source override (diagnostics and tests).</summary>
    public IReadOnlyList<ICaptureSource>? CaptureSources { get; init; }

    /// <summary>Optional input backend override (diagnostics and tests).</summary>
    public IReadOnlyList<IInputInjectionBackend>? InputBackends { get; init; }

    /// <summary>Optional driver adapter override (diagnostics and tests).</summary>
    public IReadOnlyList<IOptionalDriverAdapter>? DriverAdapters { get; init; }
}

/// <summary>
/// Loopback HTTP bridge between the bundled web UI and the local service. It serves
/// the static bundle, injects a single-use bootstrap token, and translates a small
/// JSON API into IPC calls. Secrets stay in the service: the bridge never sees the
/// device private key or a plaintext server key.
/// </summary>
public sealed class HostBridge : IAsyncDisposable
{
    /// <summary>Path of the injected bootstrap script.</summary>
    public const string BootstrapPath = "/host/api/bootstrap.js";

    /// <summary>Base path of the bridge API.</summary>
    public const string ApiBase = "/host/api";

    /// <summary>Header that carries the loopback token.</summary>
    public const string TokenHeader = "X-NyanDesk-Host-Token";

    private const int MaxBodyBytes = 8 * 1024;
    private const int MaxCertificateBodyBytes = 64 * 1024;
    private const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
        "connect-src 'self'; font-src 'self'; object-src 'none'; base-uri 'none'; " +
        "form-action 'self'; frame-ancestors 'none'";

    private readonly WebApplication _app;
    private readonly HostBridgeOptions _options;
    private readonly HostLogFile _logFile;
    private readonly ILogger _logger;
    private readonly string _token;
    private readonly byte[] _tokenBytes;
    private readonly string _indexHtml;
    private readonly string _dataDirectory;
    private readonly ClientCertificateStore _certificateStore;
    private readonly CaptureSelection _captureSelection;
    private readonly InputBackendSelection _inputSelection;
    private readonly IReadOnlyList<DriverAdapterProbe> _driverProbes;

    private string _authority = string.Empty;

    private HostBridge(
        WebApplication app,
        HostBridgeOptions options,
        HostLogFile logFile,
        string token,
        CaptureSelection captureSelection,
        InputBackendSelection inputSelection,
        IReadOnlyList<DriverAdapterProbe> driverProbes)
    {
        _app = app;
        _options = options;
        _logFile = logFile;
        _logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("NyanDesk.Host");
        _token = token;
        _tokenBytes = Encoding.UTF8.GetBytes(token);
        _dataDirectory = options.DataDirectory ?? ShellPaths.ResolveDataDirectory();
        _certificateStore = new ClientCertificateStore(_dataDirectory);
        _captureSelection = captureSelection;
        _inputSelection = inputSelection;
        _driverProbes = driverProbes;
        _indexHtml = InjectBootstrap(
            File.ReadAllText(Path.Combine(options.WebRoot, "index.html")),
            $"{ApiBase}/bootstrap.js");
    }

    /// <summary>Base URL of the started bridge, e.g. <c>http://127.0.0.1:41234/</c>.</summary>
    public Uri Url { get; private set; } = new("http://127.0.0.1/");

    /// <summary>Starts the bridge; the caller owns the returned instance.</summary>
    public static async Task<HostBridge> StartAsync(
        HostBridgeOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.WebRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Version);

        string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(HostBridge).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });

        string dataDirectory = options.DataDirectory ?? ShellPaths.ResolveDataDirectory();
        var logFile = new HostLogFile(ShellPaths.GetHostLogFilePath(dataDirectory));
        // --debug raises the host to ALL levels (Trace/Debug included) for both the
        // console and the file read by the settings log tab.
        LogLevel minimumLevel = options.Debug ? LogLevel.Trace : LogLevel.Information;

        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(minimumLevel);
        builder.Logging.AddProvider(new HostLogLoggerProvider(logFile, minimumLevel));
        builder.Logging.AddSimpleConsole(console => console.SingleLine = true);

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Listen(IPAddress.Loopback, options.Port);
        });

        WebApplication app = builder.Build();

        // Probe capture sources, input backends and optional driver adapters once at
        // startup. Every failure is converted into an explicit reason before the UI sees it.
        IReadOnlyList<ICaptureSource> captureSources =
            options.CaptureSources ?? CaptureSourceCatalog.CreateDefaultSources(options.EnableHeadlessCompositor);
        CaptureSelection captureSelection = CaptureSourceSelector.Select(captureSources, cancellationToken);
        IReadOnlyList<IInputInjectionBackend> inputBackends =
            options.InputBackends ?? InputBackendCatalog.CreateDefaultBackends();
        InputBackendSelection inputSelection = InputBackendSelector.Select(inputBackends);
        IReadOnlyList<IOptionalDriverAdapter> driverAdapters =
            options.DriverAdapters ?? OptionalDriverCatalog.CreateDefaultAdapters();
        IReadOnlyList<DriverAdapterProbe> driverProbes = OptionalDriverCatalog.ProbeAll(driverAdapters);

        var bridge = new HostBridge(app, options, logFile, token, captureSelection, inputSelection, driverProbes);
        bridge.MapEndpoints();

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        bridge.ResolveUrl();
        bridge._logger.LogInformation(
            "Host bridge listening on {Url} (webRoot={WebRoot}, debug={Debug}, log={LogFile}).",
            bridge.Url,
            options.WebRoot,
            options.Debug,
            logFile.FilePath);
        bridge._logger.LogInformation(
            "Capture selection: state={State}; source={Source}; detail={Detail}; probes={Probes}.",
            ToCode(captureSelection.Availability),
            captureSelection.Selected?.SourceId ?? "none",
            captureSelection.StatusDetail ?? "-",
            string.Join(
                ", ",
                captureSelection.Probes.Select(static probe =>
                    $"{probe.SourceId}={probe.Available}:{ToCode(probe.Reason)}")));
        bridge._logger.LogInformation(
            "Input backend selection: available={Available}; backend={Backend}; detail={Detail}.",
            inputSelection.HasBackend,
            inputSelection.Selected?.BackendId ?? "none",
            inputSelection.StatusDetail ?? "-");
        bridge._logger.LogInformation(
            "Optional driver adapters: {Adapters}; bundledInInstaller=false.",
            string.Join(
                ", ",
                driverProbes.Select(static probe => $"{probe.AdapterId}={ToCode(probe.State)}")));
        return bridge;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    private void ResolveUrl()
    {
        string? address = _app.Services.GetRequiredService<IServer>()?
            .Features.Get<IServerAddressesFeature>()?
            .Addresses
            .FirstOrDefault();

        address ??= _app.Urls.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(address) || !Uri.TryCreate(address, UriKind.Absolute, out Uri? url))
        {
            throw new InvalidOperationException("The loopback bridge did not report a listen address.");
        }

        Url = new Uri(url.GetLeftPart(UriPartial.Authority) + "/");
        _authority = url.Authority;
    }

    private void MapEndpoints()
    {
        _app.Use(async (context, next) =>
        {
            IHeaderDictionary headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Frame-Options"] = "DENY";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers["Cross-Origin-Embedder-Policy"] = "require-corp";

            // The hidden admin console is browser-only. The Linux shell must never
            // expose it, even if someone crafts a loopback URL by hand.
            if (context.Request.Path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase))
            {
                headers["Cache-Control"] = "no-store";
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(
                    new { error = new { code = "forbidden", message = "Linux 桌面壳禁止访问管理后台。" } },
                    context.RequestAborted).ConfigureAwait(false);
                return;
            }

            long started = Stopwatch.GetTimestamp();
            await next(context).ConfigureAwait(false);
            double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            _logger.LogDebug(
                "HTTP {Method} {Path} -> {StatusCode} ({ElapsedMs:F1} ms)",
                context.Request.Method,
                context.Request.Path,
                context.Response.StatusCode,
                elapsedMs);
        });

        var fileProvider = new PhysicalFileProvider(_options.WebRoot);
        _app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = fileProvider,
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
            OnPrepareResponse = static context =>
            {
                context.Context.Response.Headers["Cache-Control"] = "no-cache";
            },
        });

        _app.MapGet("/", ServeIndex);
        _app.MapGet("/index.html", ServeIndex);
        _app.MapGet("/host/api/bootstrap.js", ServeBootstrap);
        _app.MapGet($"{ApiBase}/status", (Delegate)HandleStatusAsync);
        _app.MapPost($"{ApiBase}/server/health", (Delegate)HandleHealthAsync);
        _app.MapPost($"{ApiBase}/login", (Delegate)HandleLoginAsync);
        _app.MapPost($"{ApiBase}/logout", (Delegate)HandleLogoutAsync);
        _app.MapGet($"{ApiBase}/logs", (Delegate)HandleLogsAsync);
        _app.MapPost($"{ApiBase}/open-external", (Delegate)HandleOpenExternalAsync);
        _app.MapGet($"{ApiBase}/certificate", (Delegate)HandleCertificateStateAsync);
        _app.MapPost($"{ApiBase}/certificate/generate", (Delegate)HandleCertificateGenerateAsync);
        _app.MapPost($"{ApiBase}/certificate/import", (Delegate)HandleCertificateImportAsync);
        _app.MapPost($"{ApiBase}/certificate/export", (Delegate)HandleCertificateExportAsync);
        _app.MapPost($"{ApiBase}/certificate/probe", (Delegate)HandleCertificateProbeAsync);
        _app.MapPost($"{ApiBase}/certificate/trust/install", (Delegate)HandleCertificateTrustInstallAsync);
    }

    private static string InjectBootstrap(string html, string scriptPath)
    {
        int head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        string tag = $"    <script src=\"{scriptPath}\"></script>\n  ";
        return head < 0 ? tag + html : string.Concat(html.AsSpan(0, head), tag, html.AsSpan(head));
    }

    private IResult ServeIndex(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: false) is { } rejection)
        {
            return rejection;
        }

        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["Content-Security-Policy"] = ContentSecurityPolicy;
        context.Response.ContentType = "text/html; charset=utf-8";
        return Results.Text(_indexHtml, "text/html; charset=utf-8");
    }

    private IResult ServeBootstrap(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: false) is { } rejection)
        {
            return rejection;
        }

        string payload = JsonSerializer.Serialize(
            new HostBootstrapView(
                "host",
                _token,
                _options.Version,
                _options.UiVersion ?? _options.Version,
                ApiBase),
            HostBridgeJsonContext.Default.HostBootstrapView);

        context.Response.Headers["Cache-Control"] = "no-store";
        return Results.Text(
            $"window.__NYANDESK_HOST__ = Object.freeze({payload});\n",
            "text/javascript; charset=utf-8");
    }

    private async Task<IResult> HandleStatusAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        return Json(await BuildStatusAsync(context.RequestAborted).ConfigureAwait(false),
            HostBridgeJsonContext.Default.HostStatusView);
    }

    private async Task<HostStatusView> BuildStatusAsync(CancellationToken cancellationToken)
    {
        var app = new HostAppView(
            _options.Version,
            OperatingSystem.IsWindows() ? "windows" : "linux",
            _options.UiVersion ?? _options.Version,
            _options.DataDirectory ?? ShellPaths.ResolveDataDirectory(),
            ShellPaths.ResolveIpcAddress(),
            _options.WebRoot,
            Environment.MachineName,
            _options.Debug);

        HostServiceView service;
        var login = new HostLoginView(false, null, null, null, null);

        try
        {
            await using IpcClientConnection connection = await ConnectAsync(cancellationToken).ConfigureAwait(false);
            IdentityResultPayload identity = await connection.GetIdentityAsync(cancellationToken).ConfigureAwait(false);

            HostDeviceView device = MapIdentity(identity);
            service = new HostServiceView(true, null, device);

            ServerLoginStatePayload state = await connection
                .GetServerLoginStateAsync(cancellationToken)
                .ConfigureAwait(false);
            login = MapLogin(state);
        }
        catch (Exception ex) when (IsServiceFailure(ex))
        {
            service = new HostServiceView(false, DescribeServiceFailure(ex), null);
        }

        return new HostStatusView(app, service, login, null, BuildCaptureView());
    }

    private HostCaptureView BuildCaptureView()
    {
        IReadOnlyList<HostDisplayView> displays = _captureSelection.Selected is null
            ? []
            : _captureSelection.Selected.Displays.Select(MapDisplay).ToList();
        HostCaptureSourceView? selected = _captureSelection.Selected is null
            ? null
            : MapCaptureSource(_captureSelection.Selected);
        IReadOnlyList<HostCaptureSourceView> sources = _captureSelection.Probes
            .Select(MapCaptureSource)
            .ToList();
        int physicalDisplays = displays.Count(static display => !display.Virtual);

        HostInputView input = BuildInputView();
        HostDriversView drivers = new(
            DriverPolicy.BundledInInstaller,
            DriverPolicy.RequiresUserInstall,
            DriverPolicy.LicensePolicyText,
            _driverProbes.Select(static probe => new HostDriverAdapterView(
                probe.AdapterId,
                ToCode(probe.Kind),
                probe.DisplayName,
                ToCode(probe.State),
                probe.Detail,
                probe.BundledInInstaller,
                probe.RequiresUserInstall,
                probe.LicensePolicy)).ToList());

        return new HostCaptureView(
            ToCode(_captureSelection.Availability),
            _captureSelection.StatusLabel,
            _captureSelection.Availability == CaptureAvailability.Ready
                ? null
                : ToCode(_captureSelection.FailureReason),
            _captureSelection.StatusDetail,
            selected,
            sources,
            physicalDisplays,
            displays,
            input,
            drivers,
            WindowsVerificationPending: true);
    }

    private HostInputView BuildInputView()
    {
        HostInputBackendView? selected = _inputSelection.Selected is null
            ? null
            : MapInputBackend(_inputSelection.Selected);
        IReadOnlyList<HostInputBackendView> backends = _inputSelection.Probes
            .Select(MapInputBackend)
            .ToList();
        return new HostInputView(
            _inputSelection.HasBackend,
            _inputSelection.StatusLabel,
            _inputSelection.HasBackend ? null : ToCode(_inputSelection.FailureReason),
            _inputSelection.StatusDetail,
            selected,
            backends,
            WindowsVerificationPending: true);
    }

    private static HostDisplayView MapDisplay(DisplayDescriptor display) => new(
        display.Index,
        display.OutputName,
        display.AdapterName,
        display.Width,
        display.Height,
        display.Left,
        display.Top,
        display.IsPrimary,
        display.IsVirtual);

    private static HostCaptureSourceView MapCaptureSource(CaptureProbeResult probe) => new(
        ToCode(probe.Kind),
        probe.SourceId,
        probe.Label,
        probe.Available,
        ToCode(probe.Reason),
        CaptureReasonText.Describe(probe.Reason),
        probe.Detail,
        probe.Displays.Count,
        probe.Displays.Select(MapDisplay).ToList(),
        IsWindowsVerificationPending(probe.Kind));

    private static HostInputBackendView MapInputBackend(InputBackendProbe probe) => new(
        ToCode(probe.Kind),
        probe.BackendId,
        probe.Label,
        probe.Available,
        ToCode(probe.Reason),
        InputReasonText.Describe(probe.Reason),
        probe.Detail,
        IsWindowsVerificationPending(probe.Kind));

    private static bool IsWindowsVerificationPending(CaptureSourceKind kind) =>
        kind is CaptureSourceKind.DxgiDesktopDuplication or CaptureSourceKind.WindowsGraphicsCapture;

    private static bool IsWindowsVerificationPending(InputBackendKind kind) =>
        kind is InputBackendKind.SendInput or InputBackendKind.VirtualHidDriver;

    private static string ToCode<T>(T value)
        where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    private async Task<IResult> HandleHealthAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        HostHealthRequest? body = await ReadBodyAsync(context, HostBridgeJsonContext.Default.HostHealthRequest)
            .ConfigureAwait(false);
        if (body?.Url is null)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "缺少服务器地址。");
        }

        ServerEndpointError endpointError = ServerEndpoint.Validate(body.Url, out Uri? endpoint);
        if (endpointError != ServerEndpointError.None || endpoint is null)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_url", DescribeEndpointError(endpointError));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        TlsTrustContext trust;
        try
        {
            trust = _certificateStore.CreateTrustContext();
        }
        catch (CertificateException ex)
        {
            return Json(new HostHealthView(
                endpoint.ToString(),
                false,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                ex.Message),
                HostBridgeJsonContext.Default.HostHealthView);
        }

        using (trust)
        {
            try
            {
                using var identity = new DeviceIdentityService(new EphemeralIdentityStore());
                await using var client = new NyanDeskServerClient(endpoint, identity, httpClient: null, trust);
                ServerHealth health = await client.GetHealthAsync(timeout.Token).ConfigureAwait(false);
                return Json(new HostHealthView(
                    endpoint.ToString(),
                    true,
                    health.Product,
                    health.Version,
                    health.Protocol,
                    health.ServerTimeUtc,
                    health.DataPlaneTransport,
                    health.QuicSupported,
                    health.DataPlane?.QuicReason,
                    null),
                    HostBridgeJsonContext.Default.HostHealthView);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException
                or ServerRequestException or JsonException)
            {
                string message = trust.HasTrustFailure
                    ? trust.LastFailureReason!
                    : DescribeProbeFailure(ex);
                return Json(new HostHealthView(
                    endpoint.ToString(),
                    false,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    message),
                    HostBridgeJsonContext.Default.HostHealthView);
            }
        }
    }

    private async Task<IResult> HandleLoginAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        HostLoginRequest? body = await ReadBodyAsync(context, HostBridgeJsonContext.Default.HostLoginRequest)
            .ConfigureAwait(false);
        if (body?.Url is null || string.IsNullOrWhiteSpace(body.ServerKey))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "服务器地址与服务器密钥均为必填。");
        }

        ServerEndpointError endpointError = ServerEndpoint.Validate(body.Url, out Uri? endpoint);
        if (endpointError != ServerEndpointError.None || endpoint is null)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_url", DescribeEndpointError(endpointError));
        }

        if (ServerKeyPolicy.Validate(body.ServerKey) != ServerKeyValidationError.None)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_server_key", "服务器密钥格式不符合要求。");
        }

        try
        {
            await using IpcClientConnection connection = await ConnectAsync(context.RequestAborted)
                .ConfigureAwait(false);
            ServerLoginStatePayload state = await connection
                .ServerKeyLoginAsync(endpoint.ToString(), body.ServerKey, context.RequestAborted)
                .ConfigureAwait(false);
            _logger.LogInformation("Server login saved for {Host}.", endpoint.Host);
            return Json(MapLogin(state), HostBridgeJsonContext.Default.HostLoginView);
        }
        catch (Exception ex) when (IsServiceFailure(ex))
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "service_unavailable", DescribeServiceFailure(ex));
        }
        catch (IpcRemoteException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "login_rejected", ex.Message);
        }
    }

    private async Task<IResult> HandleLogoutAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        try
        {
            await using IpcClientConnection connection = await ConnectAsync(context.RequestAborted)
                .ConfigureAwait(false);
            ServerLoginStatePayload state = await connection
                .ServerLogoutAsync(context.RequestAborted)
                .ConfigureAwait(false);
            _logger.LogInformation("Server login cleared.");
            return Json(MapLogin(state), HostBridgeJsonContext.Default.HostLoginView);
        }
        catch (Exception ex) when (IsServiceFailure(ex))
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "service_unavailable", DescribeServiceFailure(ex));
        }
    }

    private IResult HandleLogsAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        int limit = 200;
        if (int.TryParse(context.Request.Query["limit"], out int parsedLimit))
        {
            limit = Math.Clamp(parsedLimit, 1, 1000);
        }

        IReadOnlyList<string> lines = _logFile.ReadRecent(limit);
        return Json(
            new HostLogsView(true, _logFile.FilePath, lines.Count, lines, _options.Debug),
            HostBridgeJsonContext.Default.HostLogsView);
    }

    private async Task<IResult> HandleOpenExternalAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        HostOpenExternalRequest? body = await ReadBodyAsync(context, HostBridgeJsonContext.Default.HostOpenExternalRequest)
            .ConfigureAwait(false);
        if (body?.Url is null ||
            !Uri.TryCreate(body.Url, UriKind.Absolute, out Uri? target) ||
            (target.Scheme != Uri.UriSchemeHttps && target.Scheme != Uri.UriSchemeHttp))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_url", "只允许打开 http 或 https 链接。");
        }

        if (target.AbsolutePath.StartsWith("/admin", StringComparison.OrdinalIgnoreCase))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "Linux 桌面壳禁止打开管理后台。");
        }

        if (!OperatingSystem.IsWindows())
        {
            using Process process = Process.Start(new ProcessStartInfo("xdg-open")
            {
                UseShellExecute = false,
                ArgumentList = { target.ToString() },
            }) ?? throw new InvalidOperationException("xdg-open could not be started.");
        }
        else
        {
            using Process process = Process.Start(new ProcessStartInfo(target.ToString())
            {
                UseShellExecute = true,
            }) ?? throw new InvalidOperationException("The system browser could not be started.");
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return Json(new HostOpenExternalView(true), HostBridgeJsonContext.Default.HostOpenExternalView);
    }

    private IResult HandleCertificateStateAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        try
        {
            return Json(BuildCertificateState(), HostBridgeJsonContext.Default.HostCertificateStateView);
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }
    }

    private async Task<IResult> HandleCertificateGenerateAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        HostCertificateGenerateRequest? body = await ReadBodyAsync(
            context,
            HostBridgeJsonContext.Default.HostCertificateGenerateRequest,
            MaxCertificateBodyBytes).ConfigureAwait(false);
        string? hostname = body?.Hostname?.Trim();
        var options = new CertificateGenerationOptions
        {
            HostNames = string.IsNullOrWhiteSpace(hostname) ? [] : [hostname],
            IncludeLocalAddresses = true,
            Rotate = body?.Rotate ?? true,
        };

        try
        {
            await _certificateStore.GenerateAsync(options, context.RequestAborted).ConfigureAwait(false);
            HostCertificateStateView view = BuildCertificateState();
            _logger.LogInformation(
                "Certificate bundle generated: CA SHA-256 {CaFingerprint}; server SHA-256 {ServerFingerprint}.",
                view.GeneratedBundle?.AuthorityFingerprint,
                view.GeneratedBundle?.ServerFingerprint);
            return Json(
                new HostCertificateActionResultView(view, "已生成本地 CA 与服务器证书。", null, false),
                HostBridgeJsonContext.Default.HostCertificateActionResultView);
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }
    }

    private async Task<IResult> HandleCertificateImportAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        HostCertificateImportRequest? body = await ReadBodyAsync(
            context,
            HostBridgeJsonContext.Default.HostCertificateImportRequest,
            MaxCertificateBodyBytes).ConfigureAwait(false);
        if (body?.ContentBase64 is null || string.IsNullOrWhiteSpace(body.ContentBase64))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "请选择 PEM 或 PFX 证书文件。");
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(body.ContentBase64);
        }
        catch (FormatException)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "证书文件内容无效。");
        }

        try
        {
            TrustImportResult result = await _certificateStore
                .ImportAsync(data, body.FileName ?? "certificate.pem", body.Password, context.RequestAborted)
                .ConfigureAwait(false);
            HostCertificateStateView view = BuildCertificateState();
            string message = result.Replaced
                ? $"已替换信任根（旧 CA {ShortFingerprint(result.PreviousAuthorityFingerprint)} → 新 CA {ShortFingerprint(result.Authority.Sha256Fingerprint)}）。"
                : "已导入服务器 CA。";
            _logger.LogInformation(
                "Client certificate imported: CA SHA-256 {CaFingerprint}; replaced {Replaced}.",
                result.Authority.Sha256Fingerprint,
                result.Replaced);
            return Json(
                new HostCertificateActionResultView(view, message, result.PreviousAuthorityFingerprint, result.Replaced),
                HostBridgeJsonContext.Default.HostCertificateActionResultView);
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }
    }

    private async Task<IResult> HandleCertificateExportAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        HostCertificateExportRequest? body = await ReadBodyAsync(
            context,
            HostBridgeJsonContext.Default.HostCertificateExportRequest,
            MaxCertificateBodyBytes).ConfigureAwait(false);
        try
        {
            TrustedCertificateExport export = await _certificateStore
                .ExportAuthorityAsync(body?.OutPath, context.RequestAborted)
                .ConfigureAwait(false);
            _logger.LogInformation(
                "CA certificate exported: source {Source}; SHA-256 {Fingerprint}; path {Path}.",
                export.Source,
                export.Fingerprint,
                export.Path);
            string message = string.Equals(export.Source, "generated", StringComparison.Ordinal)
                ? "尚未导入信任根，已导出本地生成的 CA。"
                : "已导出受信任的 CA 证书。";
            return Json(
                new HostCertificateExportView(export.Path, export.Fingerprint, export.Source, export.Pem, message),
                HostBridgeJsonContext.Default.HostCertificateExportView);
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }
    }

    private async Task<IResult> HandleCertificateProbeAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        HostCertificateProbeRequest? body = await ReadBodyAsync(
            context,
            HostBridgeJsonContext.Default.HostCertificateProbeRequest,
            MaxCertificateBodyBytes).ConfigureAwait(false);
        if (body?.Url is null)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_request", "缺少服务器地址。");
        }

        ServerEndpointError endpointError = ServerEndpoint.Validate(body.Url, out Uri? endpoint);
        if (endpointError != ServerEndpointError.None || endpoint is null)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_url", DescribeEndpointError(endpointError));
        }

        TlsTrustContext trust;
        try
        {
            trust = _certificateStore.CreateTrustContext();
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }

        using (trust)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                using var identity = new DeviceIdentityService(new EphemeralIdentityStore());
                await using var client = new NyanDeskServerClient(endpoint, identity, httpClient: null, trust);
                ServerCertificateInfo info = await client.GetCertificateInfoAsync(timeout.Token).ConfigureAwait(false);
                bool caMatches = trust.TrustedAuthority is not null &&
                    string.Equals(
                        trust.TrustedAuthority.Sha256Fingerprint,
                        info.CaFingerprint,
                        StringComparison.Ordinal);
                return Json(
                    new HostCertificateProbeView(
                        endpoint.ToString(),
                        true,
                        true,
                        caMatches,
                        new HostServerCertificateView(
                            info.CaFingerprint,
                            info.CaSubject,
                            info.ServerFingerprint,
                            info.ServerSubject,
                            info.ServerIssuer,
                            info.ServerNotBeforeUtc,
                            info.ServerNotAfterUtc,
                            info.SerialNumber,
                            info.DnsNames,
                            info.IpAddresses,
                            info.CaDownloadPath),
                        trust.LastPresentedCertificate is null ? null : MapCertificateInfo(trust.LastPresentedCertificate),
                        trust.TrustedAuthority?.Sha256Fingerprint,
                        info.CaFingerprint,
                        null),
                    HostBridgeJsonContext.Default.HostCertificateProbeView);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException
                or ServerRequestException or JsonException)
            {
                string error = trust.HasTrustFailure ? trust.LastFailureReason! : DescribeProbeFailure(ex);
                return Json(
                    new HostCertificateProbeView(
                        endpoint.ToString(),
                        false,
                        false,
                        false,
                        null,
                        trust.LastPresentedCertificate is null ? null : MapCertificateInfo(trust.LastPresentedCertificate),
                        trust.TrustedAuthority?.Sha256Fingerprint,
                        null,
                        error),
                    HostBridgeJsonContext.Default.HostCertificateProbeView);
            }
        }
    }

    private async Task<IResult> HandleCertificateTrustInstallAsync(HttpContext context)
    {
        if (RejectUntrusted(context, requireToken: true) is { } rejection)
        {
            return rejection;
        }

        try
        {
            TrustedCertificateExport export = await _certificateStore
                .ExportAuthorityAsync(null, context.RequestAborted)
                .ConfigureAwait(false);
            SystemTrustResult result = await SystemTrustInstaller
                .InstallAsync(export.Pem, export.Fingerprint, export.Path, context.RequestAborted)
                .ConfigureAwait(false);
            _logger.LogInformation(
                "System trust install requested: installed {Installed}; scope {Scope}; method {Method}.",
                result.Installed,
                result.Scope,
                result.Method ?? "none");
            return Json(
                new HostTrustInstallView(
                    result.Installed,
                    result.RequiresElevation,
                    result.Platform,
                    result.Scope,
                    result.Method,
                    result.Message,
                    result.Commands,
                    result.TargetPath),
                HostBridgeJsonContext.Default.HostTrustInstallView);
        }
        catch (CertificateException ex)
        {
            return Error(StatusCodes.Status400BadRequest, "certificate_error", ex.Message);
        }
    }

    private HostCertificateStateView BuildCertificateState()
    {
        ClientCertificateState state = _certificateStore.GetState();
        HostCertificateBundleView? bundle = null;
        if (state.GeneratedBundle is not null)
        {
            CertificateSubjectInfo server = state.GeneratedBundle.Server;
            bundle = new HostCertificateBundleView(
                Path.Combine(_certificateStore.GeneratedDirectory, ServerCertificateStore.AuthorityCertificateFileName),
                Path.Combine(_certificateStore.GeneratedDirectory, ServerCertificateStore.AuthorityKeyFileName),
                Path.Combine(_certificateStore.GeneratedDirectory, ServerCertificateStore.ServerCertificateFileName),
                Path.Combine(_certificateStore.GeneratedDirectory, ServerCertificateStore.ServerKeyFileName),
                state.GeneratedBundle.Authority.Sha256Fingerprint,
                server.Sha256Fingerprint,
                server.Subject,
                FormatSans(server));
        }

        return new HostCertificateStateView(
            state.TrustedAuthority is not null,
            state.TrustedAuthority is null ? null : MapCertificateInfo(state.TrustedAuthority),
            state.TrustedAtUtc,
            state.TrustedSource,
            bundle is not null,
            bundle,
            state.TrustStorePath,
            state.GeneratedDirectory,
            state.ExportDirectory,
            OperatingSystem.IsWindows() ? "windows" : "linux",
            true);
    }

    private static HostCertificateInfoView MapCertificateInfo(CertificateSubjectInfo info) =>
        new(
            info.Subject,
            info.Issuer,
            info.SerialNumber,
            info.Sha256Fingerprint,
            info.NotBeforeUtc,
            info.NotAfterUtc,
            info.IsCertificateAuthority,
            info.DnsNames,
            info.IpAddresses,
            info.KeyAlgorithm);

    private static string FormatSans(CertificateSubjectInfo info)
    {
        var parts = new List<string>(info.DnsNames.Count + info.IpAddresses.Count);
        parts.AddRange(info.DnsNames.Select(static name => "DNS:" + name));
        parts.AddRange(info.IpAddresses.Select(static ip => ip.Contains(':') ? "IP:[" + ip + "]" : "IP:" + ip));
        return parts.Count == 0 ? "无" : string.Join(", ", parts);
    }

    private static string ShortFingerprint(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return "—";
        }

        return fingerprint.Length <= 16 ? fingerprint.ToLowerInvariant() : fingerprint[..16].ToLowerInvariant();
    }

    private async Task<byte[]> ReadRawBodyAsync(HttpContext context, int maxBytes = MaxBodyBytes)
    {
        if (context.Request.ContentLength is > MaxBodyBytes && maxBytes == MaxBodyBytes)
        {
            return [];
        }

        if (context.Request.ContentLength is > MaxCertificateBodyBytes)
        {
            return [];
        }

        using var buffer = new MemoryStream();
        await context.Request.Body.CopyToAsync(buffer, context.RequestAborted).ConfigureAwait(false);
        return buffer.Length > maxBytes ? [] : buffer.ToArray();
    }

    private async Task<T?> ReadBodyAsync<T>(
        HttpContext context,
        JsonTypeInfo<T> typeInfo,
        int maxBytes = MaxBodyBytes)
    {
        byte[] raw = await ReadRawBodyAsync(context, maxBytes).ConfigureAwait(false);
        if (raw.Length == 0)
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize(raw, typeInfo);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private IResult? RejectUntrusted(HttpContext context, bool requireToken)
    {
        if (!IsTrustedOrigin(context))
        {
            return Error(StatusCodes.Status403Forbidden, "forbidden", "请求来源不受信任。");
        }

        if (requireToken && !HasValidToken(context))
        {
            return Error(StatusCodes.Status401Unauthorized, "unauthorized", "宿主令牌无效。");
        }

        return null;
    }

    private bool IsTrustedOrigin(HttpContext context)
    {
        string host = context.Request.Host.Value ?? string.Empty;
        if (!string.Equals(host, _authority, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? origin = context.Request.Headers["Origin"];
        if (!string.IsNullOrEmpty(origin) &&
            !string.Equals(origin, $"{Url.Scheme}://{_authority}", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? fetchSite = context.Request.Headers["Sec-Fetch-Site"];
        if (!string.IsNullOrEmpty(fetchSite) &&
            !string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fetchSite, "none", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private bool HasValidToken(HttpContext context)
    {
        string? token = context.Request.Headers[TokenHeader];
        return !string.IsNullOrEmpty(token) &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), _tokenBytes);
    }

    private Task<IpcClientConnection> ConnectAsync(CancellationToken cancellationToken) =>
        IpcClientConnection.ConnectAsync(
            _options.IpcEndpoint ?? IpcServerEndpoint.Resolve(),
            TimeSpan.FromSeconds(3),
            cancellationToken);

    private static HostDeviceView MapIdentity(IdentityResultPayload identity)
    {
        string display = identity.DeviceCode;
        if (DeviceCode.TryParse(identity.DeviceCode, out DeviceCode code))
        {
            display = code.ToDisplayString();
        }

        return new HostDeviceView(
            identity.DeviceCode,
            display,
            identity.Fingerprint,
            identity.CollisionCounter);
    }

    private static HostLoginView MapLogin(ServerLoginStatePayload state) =>
        new(state.IsLoggedIn, state.ServerUrl, state.KeyMasked, state.KeyFingerprint, state.LoggedInAtUtc);

    private static bool IsServiceFailure(Exception ex) =>
        ex is TimeoutException or IOException or System.Net.Sockets.SocketException
            or UnauthorizedAccessException or IpcProtocolException or PlatformNotSupportedException
            or OperationCanceledException;

    private static string DescribeServiceFailure(Exception ex) => ex switch
    {
        TimeoutException => "连接本地服务超时。请确认 NyanDesk.Service 正在运行。",
        OperationCanceledException => "本地服务请求已取消。",
        IOException or System.Net.Sockets.SocketException => "本地服务未运行或套接字不可用。",
        PlatformNotSupportedException => "当前平台不支持本地 IPC。",
        _ => $"本地服务不可用：{ex.GetType().Name}",
    };

    private static string DescribeProbeFailure(Exception ex) => ex switch
    {
        TaskCanceledException or OperationCanceledException => "健康检查超时。",
        HttpRequestException => "无法连接到服务器。",
        JsonException => "服务器返回了无法解析的响应。",
        _ => ex.Message,
    };

    private static string DescribeEndpointError(ServerEndpointError error) => error switch
    {
        ServerEndpointError.Empty => "服务器地址为空。",
        ServerEndpointError.Invalid => "服务器地址格式无效。",
        ServerEndpointError.UnsupportedScheme => "只支持 https，或本机回环地址的 http。",
        ServerEndpointError.UserInfoNotAllowed => "服务器地址不能包含用户名或密码。",
        ServerEndpointError.QueryOrFragmentNotAllowed => "服务器地址不能包含查询参数或片段。",
        _ => "服务器地址无效。",
    };

    private static IResult Json<T>(T value, JsonTypeInfo<T> typeInfo) =>
        Results.Json(value, typeInfo, statusCode: StatusCodes.Status200OK);

    private static IResult Error(int statusCode, string code, string message) =>
        Results.Json(
            new HostErrorEnvelope(new HostErrorView(code, message)),
            HostBridgeJsonContext.Default.HostErrorEnvelope,
            statusCode: statusCode);
}
