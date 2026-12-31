using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Drivers;
using NyanDesk.Kernel.Input;

namespace NyanDesk.Kernel.Windows;

/// <summary>Ordered Windows capture source composition.</summary>
public static class WindowsCaptureCatalog
{
    /// <summary>
    /// Builds the ordered Windows source list: DXGI Desktop Duplication,
    /// Windows.Graphics.Capture, optional virtual display driver, headless compositor.
    /// </summary>
    public static IReadOnlyList<ICaptureSource> CreateDefaultSources(bool enableHeadless = true) =>
    [
        new DxgiDesktopDuplicationCaptureSource(),
        new WindowsGraphicsCaptureSource(),
        new VirtualDisplayCaptureSource(),
        new HeadlessCompositorCaptureSource(new HeadlessCompositorOptions { Enabled = enableHeadless }),
    ];
}

/// <summary>Ordered Windows input backend composition.</summary>
public static class WindowsInputCatalog
{
    /// <summary>
    /// Builds the ordered Windows backend list: SendInput, optional virtual HID
    /// driver adapter, future privileged service adapter.
    /// </summary>
    public static IReadOnlyList<IInputInjectionBackend> CreateDefaultBackends() =>
    [
        new SendInputInjectionBackend(),
        new AdapterInputBackend(
            InputBackendKind.VirtualHidDriver,
            "virtual-hid",
            InputReasonText.DescribeKind(InputBackendKind.VirtualHidDriver),
            probeAdapter: null,
            injectAdapter: null,
            InputFailureReason.DriverNotInstalled,
            DriverPolicy.VirtualInputNotInstalledDetail),
        new AdapterInputBackend(
            InputBackendKind.PrivilegedService,
            "privileged-service",
            InputReasonText.DescribeKind(InputBackendKind.PrivilegedService),
            probeAdapter: null,
            injectAdapter: null,
            InputFailureReason.PrivilegedServiceUnavailable,
            DriverPolicy.PrivilegedServiceUnavailableDetail),
    ];
}

/// <summary>Windows kernel composition root (all drivers remain optional and user-installed).</summary>
public static class WindowsKernelCatalog
{
    /// <summary>Default Windows capture sources.</summary>
    public static IReadOnlyList<ICaptureSource> CreateCaptureSources(bool enableHeadless = true) =>
        WindowsCaptureCatalog.CreateDefaultSources(enableHeadless);

    /// <summary>Default Windows input backends.</summary>
    public static IReadOnlyList<IInputInjectionBackend> CreateInputBackends() =>
        WindowsInputCatalog.CreateDefaultBackends();

    /// <summary>Default optional driver adapters (none bundled).</summary>
    public static IReadOnlyList<IOptionalDriverAdapter> CreateDriverAdapters() =>
        OptionalDriverCatalog.CreateDefaultAdapters();
}
