using NyanDesk.Protocol.Input;

namespace NyanDesk.Kernel.Input;

/// <summary>Pluggable input injection backend family.</summary>
public enum InputBackendKind
{
    /// <summary>Existing Win32 SendInput backend (Windows).</summary>
    SendInput = 0,

    /// <summary>Future virtual HID driver adapter (user installed).</summary>
    VirtualHidDriver = 1,

    /// <summary>Future privileged input service adapter.</summary>
    PrivilegedService = 2,
}

/// <summary>Explicit input injection failure reasons.</summary>
public enum InputFailureReason
{
    None = 0,
    PlatformUnsupported = 1,
    ComponentUnavailable = 2,
    DriverNotInstalled = 3,
    PrivilegedServiceUnavailable = 4,
    PermissionDenied = 5,
    InvalidEvent = 6,
    DeviceError = 7,
    InitializationFailed = 8,
}

/// <summary>Chinese diagnostic text for input failures.</summary>
public static class InputReasonText
{
    /// <summary>Stable human-readable description of a failure reason.</summary>
    public static string Describe(InputFailureReason reason) => reason switch
    {
        InputFailureReason.None => "正常",
        InputFailureReason.PlatformUnsupported => "当前平台不支持该输入后端",
        InputFailureReason.ComponentUnavailable => "输入后端不可用",
        InputFailureReason.DriverNotInstalled => "未检测到可选驱动组件",
        InputFailureReason.PrivilegedServiceUnavailable => "特权输入服务不可用",
        InputFailureReason.PermissionDenied => "没有输入注入权限",
        InputFailureReason.InvalidEvent => "输入事件不受支持",
        InputFailureReason.DeviceError => "输入设备错误",
        InputFailureReason.InitializationFailed => "输入后端初始化失败",
        _ => "未知输入错误",
    };

    /// <summary>Human-readable label of a backend kind.</summary>
    public static string DescribeKind(InputBackendKind kind) => kind switch
    {
        InputBackendKind.SendInput => "SendInput",
        InputBackendKind.VirtualHidDriver => "虚拟 HID 驱动",
        InputBackendKind.PrivilegedService => "特权服务",
        _ => kind.ToString(),
    };
}

/// <summary>Result of probing one input backend.</summary>
public sealed record InputBackendProbe(
    InputBackendKind Kind,
    string BackendId,
    string Label,
    bool Available,
    InputFailureReason Reason,
    string? Detail)
{
    /// <summary>Creates an available backend probe.</summary>
    public static InputBackendProbe Ready(InputBackendKind kind, string backendId, string label, string? detail = null) =>
        new(kind, backendId, label, Available: true, InputFailureReason.None, detail);

    /// <summary>Creates an explicit unavailable backend probe.</summary>
    public static InputBackendProbe Unavailable(
        InputBackendKind kind,
        string backendId,
        string label,
        InputFailureReason reason,
        string? detail = null) =>
        new(
            kind,
            backendId,
            label,
            Available: false,
            reason == InputFailureReason.None ? InputFailureReason.InitializationFailed : reason,
            detail);

    /// <summary>Converts an unexpected exception into a structured probe failure.</summary>
    public static InputBackendProbe FromException(
        InputBackendKind kind,
        string backendId,
        string label,
        Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        string message = exception.Message.ReplaceLineEndings(" ").Trim();
        if (message.Length > 200)
        {
            message = message[..200] + "…";
        }

        return Unavailable(
            kind,
            backendId,
            label,
            InputFailureReason.InitializationFailed,
            $"探测异常：{exception.GetType().Name}：{(message.Length == 0 ? "无详细信息" : message)}");
    }
}

/// <summary>Result of injecting input events through a backend.</summary>
public sealed record InputInjectionResult(
    InputBackendKind Kind,
    bool Success,
    InputFailureReason Reason,
    string? Detail,
    int InjectedEvents)
{
    /// <summary>Creates a successful injection result.</summary>
    public static InputInjectionResult Ok(InputBackendKind kind, int injectedEvents) =>
        new(kind, true, InputFailureReason.None, null, injectedEvents);

    /// <summary>Creates an explicit failure result.</summary>
    public static InputInjectionResult Failed(
        InputBackendKind kind,
        InputFailureReason reason,
        string? detail = null) =>
        new(
            kind,
            false,
            reason == InputFailureReason.None ? InputFailureReason.DeviceError : reason,
            detail,
            0);
}

/// <summary>Pluggable input injection backend; replacing it never changes callers.</summary>
public interface IInputInjectionBackend
{
    /// <summary>Backend family.</summary>
    InputBackendKind Kind { get; }

    /// <summary>Stable identifier.</summary>
    string Id { get; }

    /// <summary>Human-readable label.</summary>
    string Label { get; }

    /// <summary>Probes availability; never throws.</summary>
    InputBackendProbe Probe();

    /// <summary>Injects events; failures are returned, not thrown.</summary>
    InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default);
}

/// <summary>Static backend used for platform placeholders and tests.</summary>
public sealed class StaticInputBackend : IInputInjectionBackend
{
    private readonly InputBackendProbe _probe;
    private readonly List<InputEvent>? _events;

    /// <summary>Creates a static backend; available backends accept events.</summary>
    public StaticInputBackend(
        InputBackendKind kind,
        string id,
        string label,
        bool available,
        InputFailureReason reason,
        string? detail,
        List<InputEvent>? recordInto = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Kind = kind;
        Id = id;
        Label = label;
        _probe = new InputBackendProbe(kind, id, label, available, reason, detail);
        _events = recordInto;
    }

    /// <inheritdoc />
    public InputBackendKind Kind { get; }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public string Label { get; }

    /// <inheritdoc />
    public InputBackendProbe Probe() => _probe;

    /// <inheritdoc />
    public InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (!_probe.Available)
        {
            return InputInjectionResult.Failed(Kind, _probe.Reason, _probe.Detail);
        }

        _events?.AddRange(events);
        return InputInjectionResult.Ok(Kind, events.Count);
    }
}
