using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Input;
using NyanDesk.Protocol.Input;

namespace NyanDesk.Kernel.Drivers;

/// <summary>Optional driver component kinds; none of these are bundled in the main installer.</summary>
public enum OptionalDriverKind
{
    /// <summary>Virtual display driver adapter (user installed).</summary>
    VirtualDisplay = 0,

    /// <summary>Virtual input/HID driver adapter (user installed).</summary>
    VirtualInput = 1,
}

/// <summary>Availability of an optional driver adapter.</summary>
public enum DriverAdapterState
{
    NotInstalled = 0,
    Available = 1,
    UnsupportedPlatform = 2,
    DetectionFailed = 3,
}

/// <summary>Structured probe result of a thin optional driver adapter.</summary>
public sealed record DriverAdapterProbe(
    string AdapterId,
    OptionalDriverKind Kind,
    string DisplayName,
    DriverAdapterState State,
    string? Detail,
    bool BundledInInstaller,
    bool RequiresUserInstall,
    string LicensePolicy)
{
    /// <summary>Whether the optional component is usable.</summary>
    public bool IsAvailable => State == DriverAdapterState.Available;
}

/// <summary>Thin adapter point for a user-installed driver component.</summary>
public interface IOptionalDriverAdapter
{
    /// <summary>Stable adapter identifier.</summary>
    string Id { get; }

    /// <summary>Driver component kind.</summary>
    OptionalDriverKind Kind { get; }

    /// <summary>Human-readable component name.</summary>
    string DisplayName { get; }

    /// <summary>Probes whether the optional component is installed; never throws.</summary>
    DriverAdapterProbe Probe();
}

/// <summary>Thin adapter for a user-installed virtual display driver.</summary>
public interface IVirtualDisplayDriverAdapter : IOptionalDriverAdapter
{
    /// <summary>Enumerates outputs exposed by the virtual display driver.</summary>
    CaptureProbeResult ProbeDisplays(CancellationToken cancellationToken = default);

    /// <summary>Captures one frame from a virtual output.</summary>
    CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default);
}

/// <summary>Thin adapter for a user-installed virtual input driver.</summary>
public interface IVirtualInputDriverAdapter : IOptionalDriverAdapter
{
    /// <summary>Injects input events through the driver adapter.</summary>
    InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default);
}

/// <summary>Thin adapter for a future privileged input service.</summary>
public interface IPrivilegedInputServiceAdapter : IOptionalDriverAdapter
{
    /// <summary>Injects input events through the privileged service.</summary>
    InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default);
}

/// <summary>Policy constants for optional driver components.</summary>
public static class DriverPolicy
{
    /// <summary>The main installer never bundles kernel drivers.</summary>
    public const bool BundledInInstaller = false;

    /// <summary>Drivers are optional and installed by the user separately.</summary>
    public const bool RequiresUserInstall = true;

    /// <summary>Permissive licenses are acceptable; GPL/AGPL code is never copied.</summary>
    public const string LicensePolicyText =
        "仅接入 MIT/BSD/Apache-2.0 等宽松许可组件；GPL/AGPL 仅参考思路不复制代码；驱动不随主安装包分发";

    /// <summary>Default explanation when no virtual display driver is present.</summary>
    public const string VirtualDisplayNotInstalledDetail =
        "未检测到虚拟显示驱动（可选组件，未随主安装包提供，由用户自行安装）";

    /// <summary>Default explanation when no virtual input driver is present.</summary>
    public const string VirtualInputNotInstalledDetail =
        "未检测到虚拟输入驱动（可选组件，未随主安装包提供，由用户自行安装）";

    /// <summary>Explanation while the privileged service adapter is not wired.</summary>
    public const string PrivilegedServiceUnavailableDetail =
        "特权输入服务尚未接入（M5），当前不使用内核驱动";
}

/// <summary>Default thin virtual display adapter: reports an explicit not-installed reason.</summary>
public class VirtualDisplayDriverAdapter : IOptionalDriverAdapter
{
    /// <summary>Stable adapter identifier.</summary>
    public const string StableId = "virtual-display-adapter";

    /// <inheritdoc />
    public virtual string Id => StableId;

    /// <inheritdoc />
    public OptionalDriverKind Kind => OptionalDriverKind.VirtualDisplay;

    /// <inheritdoc />
    public virtual string DisplayName => "虚拟显示驱动适配";

    /// <inheritdoc />
    public virtual DriverAdapterProbe Probe() => new(
        Id,
        Kind,
        DisplayName,
        DriverAdapterState.NotInstalled,
        DriverPolicy.VirtualDisplayNotInstalledDetail,
        DriverPolicy.BundledInInstaller,
        DriverPolicy.RequiresUserInstall,
        DriverPolicy.LicensePolicyText);
}

/// <summary>Default thin virtual input adapter: reports an explicit not-installed reason.</summary>
public class VirtualInputDriverAdapter : IOptionalDriverAdapter
{
    /// <summary>Stable adapter identifier.</summary>
    public const string StableId = "virtual-input-adapter";

    /// <inheritdoc />
    public virtual string Id => StableId;

    /// <inheritdoc />
    public OptionalDriverKind Kind => OptionalDriverKind.VirtualInput;

    /// <inheritdoc />
    public virtual string DisplayName => "虚拟输入驱动适配";

    /// <inheritdoc />
    public virtual DriverAdapterProbe Probe() => new(
        Id,
        Kind,
        DisplayName,
        DriverAdapterState.NotInstalled,
        DriverPolicy.VirtualInputNotInstalledDetail,
        DriverPolicy.BundledInInstaller,
        DriverPolicy.RequiresUserInstall,
        DriverPolicy.LicensePolicyText);
}

/// <summary>Ordered optional driver adapter discovery.</summary>
public static class OptionalDriverCatalog
{
    /// <summary>Creates the default optional adapters (no driver bundled).</summary>
    public static IReadOnlyList<IOptionalDriverAdapter> CreateDefaultAdapters() =>
    [
        new VirtualDisplayDriverAdapter(),
        new VirtualInputDriverAdapter(),
    ];

    /// <summary>Probes adapters, converting exceptions into explicit detection failures.</summary>
    public static IReadOnlyList<DriverAdapterProbe> ProbeAll(IEnumerable<IOptionalDriverAdapter> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        var probes = new List<DriverAdapterProbe>();
        foreach (IOptionalDriverAdapter adapter in adapters)
        {
            try
            {
                DriverAdapterProbe probe = adapter.Probe() ?? new DriverAdapterProbe(
                    adapter.Id,
                    adapter.Kind,
                    adapter.DisplayName,
                    DriverAdapterState.DetectionFailed,
                    "适配器未返回探测结果",
                    DriverPolicy.BundledInInstaller,
                    DriverPolicy.RequiresUserInstall,
                    DriverPolicy.LicensePolicyText);
                probes.Add(probe with
                {
                    AdapterId = adapter.Id,
                    Kind = adapter.Kind,
                    DisplayName = adapter.DisplayName,
                });
            }
            catch (Exception ex)
            {
                probes.Add(new DriverAdapterProbe(
                    adapter.Id,
                    adapter.Kind,
                    adapter.DisplayName,
                    DriverAdapterState.DetectionFailed,
                    $"适配器探测异常：{ex.GetType().Name}：{SafeMessage(ex)}",
                    DriverPolicy.BundledInInstaller,
                    DriverPolicy.RequiresUserInstall,
                    DriverPolicy.LicensePolicyText));
            }
        }

        return probes;
    }

    private static string SafeMessage(Exception exception)
    {
        string message = exception.Message.ReplaceLineEndings(" ").Trim();
        return message.Length <= 200 ? message : message[..200] + "…";
    }
}
