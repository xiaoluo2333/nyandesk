namespace NyanDesk.Kernel.Capture;

/// <summary>Static capture source that reports a fixed outcome; used for platform stubs and tests.</summary>
public sealed class StaticCaptureSource : ICaptureSource
{
    private readonly CaptureProbeResult _probe;

    /// <summary>Creates a static source from a probe result.</summary>
    public StaticCaptureSource(CaptureSourceKind kind, string id, string label, bool available,
        CaptureFailureReason reason, string? detail, IReadOnlyList<DisplayDescriptor>? displays = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Kind = kind;
        Id = id;
        Label = label;
        _probe = new CaptureProbeResult(kind, id, label, available, reason, detail, displays ?? []);
    }

    /// <summary>Creates an unavailable source for a platform-specific implementation.</summary>
    public static StaticCaptureSource Unavailable(
        CaptureSourceKind kind,
        string id,
        string label,
        CaptureFailureReason reason,
        string detail) =>
        new(kind, id, label, false, reason, detail);

    /// <inheritdoc />
    public CaptureSourceKind Kind { get; }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public string Label { get; }

    /// <inheritdoc />
    public CaptureProbeResult Probe(CancellationToken cancellationToken = default) => _probe;

    /// <inheritdoc />
    public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default) =>
        _probe.Available
            ? CaptureFrameResult.Failed(Kind, CaptureFailureReason.Unsupported, $"静态采集源 {Label} 不输出帧")
            : CaptureFrameResult.Failed(
                Kind,
                _probe.Reason,
                _probe.Detail ?? CaptureReasonText.Describe(_probe.Reason));
}

/// <summary>Options for the software headless compositor fallback.</summary>
public sealed record HeadlessCompositorOptions
{
    /// <summary>Synthetic frame width in pixels.</summary>
    public int Width { get; init; } = 1280;

    /// <summary>Synthetic frame height in pixels.</summary>
    public int Height { get; init; } = 720;

    /// <summary>When false the source reports an explicit unavailable reason instead of a synthetic frame.</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// Headless compositor capture source: produces a deterministic BGRA frame when no
/// physical display is attached. It is software only and never installs a driver.
/// </summary>
public sealed class HeadlessCompositorCaptureSource : ICaptureSource
{
    /// <summary>Stable source identifier.</summary>
    public const string StableId = "headless";

    /// <summary>Stable display label.</summary>
    public const string StableLabel = "Headless 合成器";

    private readonly HeadlessCompositorOptions _options;

    /// <summary>Creates the source with default 1280×720 output.</summary>
    public HeadlessCompositorCaptureSource(HeadlessCompositorOptions? options = null) =>
        _options = options ?? new HeadlessCompositorOptions();

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.HeadlessCompositor;

    /// <inheritdoc />
    public string Id => StableId;

    /// <inheritdoc />
    public string Label => StableLabel;

    /// <inheritdoc />
    public CaptureProbeResult Probe(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return CaptureProbeResult.Unavailable(
                Kind,
                Id,
                Label,
                CaptureFailureReason.ComponentUnavailable,
                "Headless 合成器已禁用");
        }

        if (_options.Width < 320 || _options.Height < 200)
        {
            return CaptureProbeResult.Unavailable(
                Kind,
                Id,
                Label,
                CaptureFailureReason.InitializationFailed,
                "Headless 合成器分辨率无效");
        }

        DisplayDescriptor display = new(
            Index: 0,
            OutputName: "headless-0",
            AdapterName: "NyanDesk Headless Compositor",
            Width: _options.Width,
            Height: _options.Height,
            Left: 0,
            Top: 0,
            IsPrimary: true,
            IsVirtual: true);
        return CaptureProbeResult.Ready(
            Kind,
            Id,
            Label,
            [display],
            $"软件合成帧源（{display.ResolutionLabel}），不依赖物理显示器");
    }

    /// <inheritdoc />
    public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.Timeout, "采集已取消");
        }

        if (!_options.Enabled)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.ComponentUnavailable, "Headless 合成器已禁用");
        }

        if (displayIndex != 0)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.InvalidDisplay, "显示器编号无效");
        }

        if (_options.Width < 320 || _options.Height < 200)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.InitializationFailed, "Headless 合成器分辨率无效");
        }

        int width = _options.Width;
        int height = _options.Height;
        int stride = width * 4;
        byte[] pixels = new byte[checked(stride * height)];

        // Deterministic calm gradient with a thin grid so the placeholder remains distinguishable.
        for (int y = 0; y < height; y++)
        {
            int rowOffset = y * stride;
            byte green = (byte)(28 + (y * 36 / Math.Max(1, height - 1)));
            bool gridRow = y % 60 == 0;
            for (int x = 0; x < width; x++)
            {
                int offset = rowOffset + (x * 4);
                bool grid = gridRow || x % 60 == 0;
                byte blue = grid ? (byte)92 : (byte)(58 + (x * 26 / Math.Max(1, width - 1)));
                pixels[offset] = grid ? (byte)54 : (byte)32;
                pixels[offset + 1] = grid ? (byte)64 : green;
                pixels[offset + 2] = blue;
                pixels[offset + 3] = 255;
            }
        }

        CapturedFrame frame = new(
            Kind,
            displayIndex,
            width,
            height,
            stride,
            "BGRA8",
            pixels,
            DateTimeOffset.UtcNow);
        return CaptureFrameResult.Ok(frame);
    }
}

/// <summary>
/// Optional user-installed virtual display driver adapter. The main installer never
/// bundles a driver; when no adapter is present the source reports an explicit reason.
/// </summary>
public sealed class VirtualDisplayCaptureSource : ICaptureSource
{
    /// <summary>Stable source identifier.</summary>
    public const string StableId = "virtual-display";

    /// <summary>Stable label.</summary>
    public const string StableLabel = "虚拟显示器";

    private readonly Drivers.IVirtualDisplayDriverAdapter? _adapter;

    /// <summary>Creates the source; <paramref name="adapter"/> is supplied only when the user installed a driver.</summary>
    public VirtualDisplayCaptureSource(Drivers.IVirtualDisplayDriverAdapter? adapter = null) =>
        _adapter = adapter;

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.VirtualDisplay;

    /// <inheritdoc />
    public string Id => StableId;

    /// <inheritdoc />
    public string Label => StableLabel;

    /// <inheritdoc />
    public CaptureProbeResult Probe(CancellationToken cancellationToken = default)
    {
        if (_adapter is null)
        {
            return CaptureProbeResult.Unavailable(
                Kind,
                Id,
                Label,
                CaptureFailureReason.DriverNotInstalled,
                Drivers.DriverPolicy.VirtualDisplayNotInstalledDetail);
        }

        try
        {
            Drivers.DriverAdapterProbe adapterProbe = _adapter.Probe();
            if (!adapterProbe.IsAvailable)
            {
                CaptureFailureReason reason = adapterProbe.State switch
                {
                    Drivers.DriverAdapterState.UnsupportedPlatform => CaptureFailureReason.PlatformUnsupported,
                    Drivers.DriverAdapterState.DetectionFailed => CaptureFailureReason.InitializationFailed,
                    _ => CaptureFailureReason.DriverNotInstalled,
                };
                return CaptureProbeResult.Unavailable(
                    Kind,
                    Id,
                    Label,
                    reason,
                    adapterProbe.Detail ?? Drivers.DriverPolicy.VirtualDisplayNotInstalledDetail);
            }

            CaptureProbeResult probe = _adapter.ProbeDisplays(cancellationToken);
            return probe with { Kind = Kind, SourceId = Id, Label = Label };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CaptureProbeResult.Unavailable(Kind, Id, Label, CaptureFailureReason.Timeout, "虚拟显示器探测已取消");
        }
        catch (Exception ex)
        {
            return CaptureProbeResult.FromException(Kind, Id, Label, ex);
        }
    }

    /// <inheritdoc />
    public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default)
    {
        if (_adapter is null)
        {
            return CaptureFrameResult.Failed(
                Kind,
                CaptureFailureReason.DriverNotInstalled,
                Drivers.DriverPolicy.VirtualDisplayNotInstalledDetail);
        }

        try
        {
            CaptureFrameResult result = _adapter.CaptureFrame(displayIndex, cancellationToken);
            return result with { SourceKind = Kind };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.Timeout, "虚拟显示器采集已取消");
        }
        catch (Exception ex)
        {
            return CaptureFrameResult.Failed(
                Kind,
                CaptureFailureReason.DeviceError,
                $"虚拟显示器采集异常：{ex.GetType().Name}：{CaptureProbeResult.SafeMessage(ex)}");
        }
    }
}

/// <summary>Default capture source order for the shared kernel (platform stubs report explicit reasons).</summary>
public static class CaptureSourceCatalog
{
    /// <summary>Environment switch that disables the software headless compositor.</summary>
    public const string HeadlessEnvironmentVariable = "NYANDESK_HEADLESS";

    /// <summary>
    /// Builds the ordered default source list: DXGI Desktop Duplication,
    /// Windows.Graphics.Capture, optional virtual display driver, headless compositor.
    /// </summary>
    public static IReadOnlyList<ICaptureSource> CreateDefaultSources(bool enableHeadless = true) =>
    [
        StaticCaptureSource.Unavailable(
            CaptureSourceKind.DxgiDesktopDuplication,
            "dxgi",
            CaptureReasonText.DescribeKind(CaptureSourceKind.DxgiDesktopDuplication),
            CaptureFailureReason.PlatformUnsupported,
            "仅 Windows 支持 DXGI 桌面复制（Windows 实现已编写，待 Windows 验收）"),
        StaticCaptureSource.Unavailable(
            CaptureSourceKind.WindowsGraphicsCapture,
            "wgc",
            CaptureReasonText.DescribeKind(CaptureSourceKind.WindowsGraphicsCapture),
            CaptureFailureReason.PlatformUnsupported,
            "仅 Windows 支持 Windows.Graphics.Capture（Windows 实现已编写，待 Windows 验收）"),
        new VirtualDisplayCaptureSource(),
        new HeadlessCompositorCaptureSource(new HeadlessCompositorOptions { Enabled = enableHeadless }),
    ];

    /// <summary>Parses the headless environment switch; anything other than 0/false/off keeps it enabled.</summary>
    public static bool IsHeadlessEnabled(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        string normalized = value.Trim();
        return !(normalized.Equals("0", StringComparison.Ordinal) ||
            normalized.Equals("false", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("off", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("no", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Returns the byte pattern length expected for a BGRA frame.</summary>
    public static long ExpectedBgraBytes(int width, int height) => (long)width * height * 4;
}
