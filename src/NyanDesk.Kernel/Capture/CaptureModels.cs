using System.Globalization;

namespace NyanDesk.Kernel.Capture;

/// <summary>One desktop output exposed by a capture source in the unified layout.</summary>
public sealed record DisplayDescriptor(
    uint Index,
    string OutputName,
    string AdapterName,
    int Width,
    int Height,
    int Left,
    int Top,
    bool IsPrimary,
    bool IsVirtual)
{
    /// <summary>Human-readable resolution label.</summary>
    public string ResolutionLabel => string.Create(
        CultureInfo.InvariantCulture,
        $"{Width} × {Height}");

    /// <summary>Checks the basic geometry fields.</summary>
    public bool HasValidGeometry => Width > 0 && Height > 0;
}

/// <summary>Pluggable capture implementation family.</summary>
public enum CaptureSourceKind
{
    /// <summary>DXGI Desktop Duplication (Windows).</summary>
    DxgiDesktopDuplication = 0,

    /// <summary>Windows.Graphics.Capture (Windows).</summary>
    WindowsGraphicsCapture = 1,

    /// <summary>Optional virtual display driver adapter (user-installed).</summary>
    VirtualDisplay = 2,

    /// <summary>Software headless compositor used when no physical display exists.</summary>
    HeadlessCompositor = 3,
}

/// <summary>Explicit failure reasons; capture paths never expose raw exceptions to callers.</summary>
public enum CaptureFailureReason
{
    None = 0,
    NoDisplays = 1,
    PlatformUnsupported = 2,
    ComponentUnavailable = 3,
    DriverNotInstalled = 4,
    DeviceError = 5,
    Unsupported = 6,
    AccessLost = 7,
    Timeout = 8,
    InvalidDisplay = 9,
    PermissionDenied = 10,
    InitializationFailed = 11,
}

/// <summary>Chinese diagnostic text for capture failure reasons.</summary>
public static class CaptureReasonText
{
    /// <summary>Stable human-readable description of a failure reason.</summary>
    public static string Describe(CaptureFailureReason reason) => reason switch
    {
        CaptureFailureReason.None => "正常",
        CaptureFailureReason.NoDisplays => "未检测到显示器",
        CaptureFailureReason.PlatformUnsupported => "当前平台不支持该采集源",
        CaptureFailureReason.ComponentUnavailable => "采集组件不可用",
        CaptureFailureReason.DriverNotInstalled => "未检测到可选驱动组件",
        CaptureFailureReason.DeviceError => "采集设备错误",
        CaptureFailureReason.Unsupported => "该采集方式不受支持",
        CaptureFailureReason.AccessLost => "显示输出已切换",
        CaptureFailureReason.Timeout => "采集超时",
        CaptureFailureReason.InvalidDisplay => "显示器编号无效",
        CaptureFailureReason.PermissionDenied => "没有采集权限",
        CaptureFailureReason.InitializationFailed => "采集初始化失败",
        _ => "未知采集错误",
    };

    /// <summary>Human-readable label of a capture source kind.</summary>
    public static string DescribeKind(CaptureSourceKind kind) => kind switch
    {
        CaptureSourceKind.DxgiDesktopDuplication => "DXGI 桌面复制",
        CaptureSourceKind.WindowsGraphicsCapture => "Windows.Graphics.Capture",
        CaptureSourceKind.VirtualDisplay => "虚拟显示器",
        CaptureSourceKind.HeadlessCompositor => "Headless 合成器",
        _ => kind.ToString(),
    };
}

/// <summary>Result of probing one capture source.</summary>
public sealed record CaptureProbeResult(
    CaptureSourceKind Kind,
    string SourceId,
    string Label,
    bool Available,
    CaptureFailureReason Reason,
    string? Detail,
    IReadOnlyList<DisplayDescriptor> Displays)
{
    /// <summary>Creates a successful probe result.</summary>
    public static CaptureProbeResult Ready(
        CaptureSourceKind kind,
        string sourceId,
        string label,
        IReadOnlyList<DisplayDescriptor> displays,
        string? detail = null) =>
        new(kind, sourceId, label, Available: true, CaptureFailureReason.None, detail, displays ?? []);

    /// <summary>Creates an explicit unavailable probe result.</summary>
    public static CaptureProbeResult Unavailable(
        CaptureSourceKind kind,
        string sourceId,
        string label,
        CaptureFailureReason reason,
        string? detail = null) =>
        new(
            kind,
            sourceId,
            label,
            Available: false,
            reason == CaptureFailureReason.None ? CaptureFailureReason.InitializationFailed : reason,
            detail,
            []);

    /// <summary>Converts an unexpected exception into a structured probe failure.</summary>
    public static CaptureProbeResult FromException(
        CaptureSourceKind kind,
        string sourceId,
        string label,
        Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Unavailable(
            kind,
            sourceId,
            label,
            CaptureFailureReason.InitializationFailed,
            $"探测异常：{exception.GetType().Name}：{SafeMessage(exception)}");
    }

    public static string SafeMessage(Exception exception)
    {
        string message = exception.Message.ReplaceLineEndings(" ").Trim();
        if (message.Length == 0)
        {
            return "无详细信息";
        }

        return message.Length <= 200 ? message : message[..200] + "…";
    }
}

/// <summary>One BGRA8 frame produced by a capture source.</summary>
public sealed record CapturedFrame(
    CaptureSourceKind SourceKind,
    uint DisplayIndex,
    int Width,
    int Height,
    int Stride,
    string PixelFormat,
    ReadOnlyMemory<byte> Pixels,
    DateTimeOffset CapturedAtUtc);

/// <summary>Result of capturing one frame; failures are explicit and never throw.</summary>
public sealed record CaptureFrameResult(
    CaptureSourceKind SourceKind,
    bool Success,
    CaptureFailureReason Reason,
    string? Detail,
    CapturedFrame? Frame)
{
    /// <summary>Creates a successful frame result.</summary>
    public static CaptureFrameResult Ok(CapturedFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return new CaptureFrameResult(frame.SourceKind, true, CaptureFailureReason.None, null, frame);
    }

    /// <summary>Creates an explicit failure result.</summary>
    public static CaptureFrameResult Failed(
        CaptureSourceKind kind,
        CaptureFailureReason reason,
        string? detail = null) =>
        new(
            kind,
            false,
            reason == CaptureFailureReason.None ? CaptureFailureReason.DeviceError : reason,
            detail,
            null);
}

/// <summary>Pluggable desktop capture source. Higher layers only see positions, resolution, frames and reasons.</summary>
public interface ICaptureSource
{
    /// <summary>Implementation family.</summary>
    CaptureSourceKind Kind { get; }

    /// <summary>Stable identifier used by diagnostics and tests.</summary>
    string Id { get; }

    /// <summary>Human-readable label.</summary>
    string Label { get; }

    /// <summary>Probes availability and enumerates outputs; never throws.</summary>
    CaptureProbeResult Probe(CancellationToken cancellationToken = default);

    /// <summary>Captures one frame from <paramref name="displayIndex"/>; failures are returned, not thrown.</summary>
    CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default);
}
