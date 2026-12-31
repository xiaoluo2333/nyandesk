using NyanDesk.Kernel.Drivers;
using NyanDesk.Kernel.Input;
using NyanDesk.Protocol.Input;

namespace NyanDesk.Kernel.Tests;

public sealed class InputAndDriverTests
{
    private sealed class ThrowingBackend : IInputInjectionBackend
    {
        public InputBackendKind Kind => InputBackendKind.SendInput;

        public string Id => "throwing";

        public string Label => "Throwing";

        public InputBackendProbe Probe() => throw new InvalidOperationException("probe exploded");

        public InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("inject exploded");
    }

    [Fact]
    public void InputSelector_SelectsFirstAvailableAndConvertsExceptions()
    {
        var recorded = new List<InputEvent>();
        IInputInjectionBackend[] backends =
        [
            new ThrowingBackend(),
            new StaticInputBackend(
                InputBackendKind.SendInput,
                "sendinput",
                "SendInput",
                available: true,
                InputFailureReason.None,
                "Win32 SendInput",
                recorded),
            new StaticInputBackend(
                InputBackendKind.VirtualHidDriver,
                "virtual-hid",
                "虚拟 HID",
                available: true,
                InputFailureReason.None,
                "driver"),
        ];

        InputBackendSelection selection = InputBackendSelector.Select(backends);
        Assert.True(selection.HasBackend);
        Assert.Equal("sendinput", selection.Selected?.BackendId);
        Assert.Equal(InputFailureReason.InitializationFailed, selection.Probes[0].Reason);
        Assert.Contains("探测异常", selection.Probes[0].Detail, StringComparison.Ordinal);
        Assert.Equal(3, selection.Probes.Count);

        InputEvent key = new() { Kind = InputEventKind.Key, Flags = InputEventFlags.Pressed, KeyCode = 0x41 };
        InputInjectionResult result = InputBackendSelector.Inject(selection, backends, [key]);
        Assert.True(result.Success);
        Assert.Equal(1, result.InjectedEvents);
        Assert.Equal(InputBackendKind.SendInput, result.Kind);
        Assert.Single(recorded);
    }

    [Fact]
    public void InputCatalog_WithoutPlatformBackendsReportsExplicitReasonsAndNoThrow()
    {
        IReadOnlyList<IInputInjectionBackend> backends = InputBackendCatalog.CreateDefaultBackends();
        InputBackendSelection selection = InputBackendSelector.Select(backends);

        Assert.False(selection.HasBackend);
        Assert.Equal("输入不可用", selection.StatusLabel);
        Assert.Equal(InputFailureReason.PlatformUnsupported, selection.FailureReason);
        Assert.Equal(
            ["sendinput", "virtual-hid", "privileged-service"],
            selection.Probes.Select(probe => probe.BackendId).ToArray());
        Assert.Contains("SendInput", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Contains("虚拟 HID", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Contains("特权服务", selection.StatusDetail, StringComparison.Ordinal);

        InputInjectionResult result = InputBackendSelector.Inject(
            selection,
            backends,
            [new InputEvent { Kind = InputEventKind.Key, KeyCode = 0x41 }]);
        Assert.False(result.Success);
        Assert.Equal(InputFailureReason.PlatformUnsupported, result.Reason);
        Assert.NotNull(result.Detail);
    }

    [Fact]
    public void AdapterInputBackend_ReportsUnavailableAdapterThenUsesThinAdapter()
    {
        var unavailable = new AdapterInputBackend(
            InputBackendKind.VirtualHidDriver,
            "virtual-hid",
            "虚拟 HID",
            probeAdapter: null,
            injectAdapter: null,
            InputFailureReason.DriverNotInstalled,
            DriverPolicy.VirtualInputNotInstalledDetail);
        Assert.False(unavailable.Probe().Available);
        Assert.Equal(InputFailureReason.DriverNotInstalled, unavailable.Probe().Reason);
        Assert.False(unavailable.Inject([new InputEvent { Kind = InputEventKind.Key }]).Success);

        var available = new AdapterInputBackend(
            InputBackendKind.VirtualHidDriver,
            "virtual-hid",
            "虚拟 HID",
            probeAdapter: () => InputBackendProbe.Ready(
                InputBackendKind.VirtualHidDriver,
                "virtual-hid",
                "虚拟 HID",
                "adapter online"),
            injectAdapter: (events, _) => InputInjectionResult.Ok(InputBackendKind.VirtualHidDriver, events.Count),
            InputFailureReason.DriverNotInstalled,
            DriverPolicy.VirtualInputNotInstalledDetail);
        InputBackendProbe probe = available.Probe();
        Assert.True(probe.Available);
        Assert.Equal("adapter online", probe.Detail);
        InputInjectionResult injected = available.Inject([new InputEvent { Kind = InputEventKind.Key }]);
        Assert.True(injected.Success);
        Assert.Equal(1, injected.InjectedEvents);
    }

    [Fact]
    public void DriverCatalog_ReportsOptionalNotBundledAndConvertsDetectionFailures()
    {
        IReadOnlyList<DriverAdapterProbe> probes = OptionalDriverCatalog.ProbeAll(
            OptionalDriverCatalog.CreateDefaultAdapters());

        Assert.Equal(2, probes.Count);
        Assert.All(probes, probe =>
        {
            Assert.False(probe.BundledInInstaller);
            Assert.True(probe.RequiresUserInstall);
            Assert.Equal(DriverAdapterState.NotInstalled, probe.State);
            Assert.Contains("可选组件", probe.Detail, StringComparison.Ordinal);
            Assert.Contains("GPL/AGPL", probe.LicensePolicy, StringComparison.Ordinal);
            Assert.Contains("不复制", probe.LicensePolicy, StringComparison.Ordinal);
        });
        Assert.Equal(
            [OptionalDriverKind.VirtualDisplay, OptionalDriverKind.VirtualInput],
            probes.Select(probe => probe.Kind).ToArray());
        Assert.False(DriverPolicy.BundledInInstaller);
        Assert.True(DriverPolicy.RequiresUserInstall);

        var throwing = new ThrowingDriverAdapter();
        DriverAdapterProbe failed = Assert.Single(OptionalDriverCatalog.ProbeAll([throwing]));
        Assert.Equal(DriverAdapterState.DetectionFailed, failed.State);
        Assert.Contains("探测异常", failed.Detail, StringComparison.Ordinal);
        Assert.False(failed.BundledInInstaller);
    }

    private sealed class ThrowingDriverAdapter : IOptionalDriverAdapter
    {
        public string Id => "throwing-driver";

        public OptionalDriverKind Kind => OptionalDriverKind.VirtualDisplay;

        public string DisplayName => "Throwing Driver";

        public DriverAdapterProbe Probe() => throw new InvalidOperationException("driver probe failed");
    }
}
