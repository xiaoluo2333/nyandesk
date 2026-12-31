using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Drivers;

namespace NyanDesk.Kernel.Tests;

public sealed class CaptureSourceTests
{
    private static DisplayDescriptor Display(uint index, bool isVirtual = false, bool primary = true) =>
        new(index, $"out-{index}", "Adapter", 1920, 1080, (int)(index * 1920), 0, primary, isVirtual);

    private sealed class ScriptedSource : ICaptureSource
    {
        private readonly Func<CaptureProbeResult> _probe;

        public ScriptedSource(CaptureSourceKind kind, string id, Func<CaptureProbeResult> probe)
        {
            Kind = kind;
            Id = id;
            Label = CaptureReasonText.DescribeKind(kind);
            _probe = probe;
        }

        public CaptureSourceKind Kind { get; }

        public string Id { get; }

        public string Label { get; }

        public int ProbeCalls { get; private set; }

        public CaptureProbeResult Probe(CancellationToken cancellationToken = default)
        {
            ProbeCalls++;
            return _probe();
        }

        public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default) =>
            CaptureFrameResult.Failed(Kind, CaptureFailureReason.Unsupported, "scripted");
    }

    [Fact]
    public void Select_PicksFirstAvailableSourceInOrderAndKeepsRejectedReasons()
    {
        var first = new ScriptedSource(CaptureSourceKind.DxgiDesktopDuplication, "first", () =>
            CaptureProbeResult.Unavailable(
                CaptureSourceKind.DxgiDesktopDuplication,
                "first",
                "DXGI",
                CaptureFailureReason.NoDisplays,
                "未接显示器"));
        var second = new ScriptedSource(CaptureSourceKind.WindowsGraphicsCapture, "second", () =>
            CaptureProbeResult.Ready(
                CaptureSourceKind.WindowsGraphicsCapture,
                "second",
                "WGC",
                [Display(0)]));
        var third = new ScriptedSource(CaptureSourceKind.HeadlessCompositor, "third", () =>
            CaptureProbeResult.Ready(
                CaptureSourceKind.HeadlessCompositor,
                "third",
                "Headless",
                [Display(0, isVirtual: true)]));

        CaptureSelection selection = CaptureSourceSelector.Select([first, second, third]);

        Assert.Equal(CaptureAvailability.Ready, selection.Availability);
        Assert.Equal("second", selection.Selected?.SourceId);
        Assert.Equal("画面源正常", selection.StatusLabel);
        Assert.Null(selection.StatusDetail);
        Assert.Equal(3, selection.Probes.Count);
        Assert.Equal(CaptureFailureReason.NoDisplays, selection.Probes[0].Reason);
        Assert.Equal("未接显示器", selection.Probes[0].Detail);
        Assert.True(selection.HasPhysicalDisplay);
        Assert.Equal(1, first.ProbeCalls);
        Assert.Equal(1, second.ProbeCalls);
        Assert.Equal(1, third.ProbeCalls);
    }

    [Fact]
    public void Select_ConvertsProbeExceptionsToExplicitReasonInsteadOfThrowing()
    {
        var broken = new ScriptedSource(CaptureSourceKind.DxgiDesktopDuplication, "dxgi", () =>
            throw new InvalidOperationException("adapter vanished"));
        var empty = new ScriptedSource(CaptureSourceKind.WindowsGraphicsCapture, "wgc", () =>
            CaptureProbeResult.Unavailable(
                CaptureSourceKind.WindowsGraphicsCapture,
                "wgc",
                "WGC",
                CaptureFailureReason.PlatformUnsupported,
                "仅 Windows 支持"));

        CaptureSelection selection = CaptureSourceSelector.Select([broken, empty]);

        Assert.Equal(CaptureAvailability.NoFrames, selection.Availability);
        Assert.Equal("无可用画面", selection.StatusLabel);
        Assert.Null(selection.Selected);
        Assert.Equal(CaptureFailureReason.InitializationFailed, selection.Probes[0].Reason);
        Assert.Contains("探测异常", selection.Probes[0].Detail, StringComparison.Ordinal);
        Assert.Contains("adapter vanished", selection.Probes[0].Detail, StringComparison.Ordinal);
        Assert.Equal("无可用画面", selection.StatusLabel);
        Assert.Contains("DXGI 桌面复制", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Contains("Windows.Graphics.Capture", selection.StatusDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void Select_HeadlessOnlyReportsExactDegradedLabelAndReason()
    {
        IReadOnlyList<ICaptureSource> sources = CaptureSourceCatalog.CreateDefaultSources(enableHeadless: true);
        CaptureSelection selection = CaptureSourceSelector.Select(sources);

        Assert.Equal(CaptureAvailability.HeadlessFrames, selection.Availability);
        Assert.Equal(HeadlessCompositorCaptureSource.StableId, selection.Selected?.SourceId);
        Assert.Equal("无显示器，仅画面", selection.StatusLabel);
        Assert.Contains("未检测到物理显示器", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Contains("Headless 合成器", selection.StatusDetail, StringComparison.Ordinal);
        Assert.False(selection.HasPhysicalDisplay);
        Assert.True(selection.HasFrames);
        Assert.Equal(
            ["dxgi", "wgc", "virtual-display", "headless"],
            selection.Probes.Select(probe => probe.SourceId).ToArray());
        Assert.Equal(CaptureFailureReason.PlatformUnsupported, selection.Probes[0].Reason);
        Assert.Equal(CaptureFailureReason.PlatformUnsupported, selection.Probes[1].Reason);
        Assert.Equal(CaptureFailureReason.DriverNotInstalled, selection.Probes[2].Reason);
    }

    [Fact]
    public void Select_DisablingHeadlessReportsNoFramesWithAllReasons()
    {
        IReadOnlyList<ICaptureSource> sources = CaptureSourceCatalog.CreateDefaultSources(enableHeadless: false);
        CaptureSelection selection = CaptureSourceSelector.Select(sources);

        Assert.Equal(CaptureAvailability.NoFrames, selection.Availability);
        Assert.Equal("无可用画面", selection.StatusLabel);
        Assert.Null(selection.Selected);
        Assert.Equal(CaptureFailureReason.PlatformUnsupported, selection.FailureReason);
        Assert.Contains("Headless 合成器：Headless 合成器已禁用", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Contains("虚拟显示器", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Contains("DXGI 桌面复制", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Contains("Windows.Graphics.Capture", selection.StatusDetail, StringComparison.Ordinal);
        Assert.Equal(CaptureFailureReason.ComponentUnavailable, selection.Probes[3].Reason);
    }

    [Fact]
    public void Select_NoSourcesReportsExplicitInitializationFailure()
    {
        CaptureSelection selection = CaptureSourceSelector.Select([]);

        Assert.Equal(CaptureAvailability.NoFrames, selection.Availability);
        Assert.Equal(CaptureFailureReason.InitializationFailed, selection.FailureReason);
        Assert.Equal("未配置任何采集源", selection.StatusDetail);
        Assert.Empty(selection.Probes);
    }

    [Fact]
    public void HeadlessCompositor_ProducesBgraFrameAndRejectsInvalidRequests()
    {
        var source = new HeadlessCompositorCaptureSource(new HeadlessCompositorOptions
        {
            Width = 640,
            Height = 360,
        });

        CaptureProbeResult probe = source.Probe();
        Assert.True(probe.Available);
        DisplayDescriptor display = Assert.Single(probe.Displays);
        Assert.True(display.IsVirtual);
        Assert.True(display.IsPrimary);
        Assert.Equal(640, display.Width);
        Assert.Equal(360, display.Height);

        CaptureFrameResult frameResult = source.CaptureFrame(0);
        Assert.True(frameResult.Success);
        CapturedFrame frame = Assert.IsType<CapturedFrame>(frameResult.Frame);
        Assert.Equal("BGRA8", frame.PixelFormat);
        Assert.Equal(640, frame.Width);
        Assert.Equal(360, frame.Height);
        Assert.Equal(640 * 4, frame.Stride);
        Assert.Equal(640 * 360 * 4, frame.Pixels.Length);
        Assert.Equal(255, frame.Pixels.Span[3]);

        CaptureFrameResult invalid = source.CaptureFrame(2);
        Assert.False(invalid.Success);
        Assert.Equal(CaptureFailureReason.InvalidDisplay, invalid.Reason);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        CaptureFrameResult cancelledResult = source.CaptureFrame(0, cancelled.Token);
        Assert.False(cancelledResult.Success);
        Assert.Equal(CaptureFailureReason.Timeout, cancelledResult.Reason);
    }

    [Fact]
    public void VirtualDisplaySource_ReportsDriverNotInstalledThenUsesAdapter()
    {
        var missing = new VirtualDisplayCaptureSource();
        CaptureProbeResult missingProbe = missing.Probe();
        Assert.False(missingProbe.Available);
        Assert.Equal(CaptureFailureReason.DriverNotInstalled, missingProbe.Reason);
        Assert.Contains("可选组件", missingProbe.Detail, StringComparison.Ordinal);
        CaptureFrameResult missingFrame = missing.CaptureFrame(0);
        Assert.False(missingFrame.Success);
        Assert.Equal(CaptureFailureReason.DriverNotInstalled, missingFrame.Reason);

        var adapter = new FakeVirtualDisplayAdapter();
        var source = new VirtualDisplayCaptureSource(adapter);
        CaptureProbeResult probe = source.Probe();
        Assert.True(probe.Available);
        Assert.Equal(CaptureSourceKind.VirtualDisplay, probe.Kind);
        Assert.True(Assert.Single(probe.Displays).IsVirtual);

        CaptureFrameResult frame = source.CaptureFrame(0);
        Assert.True(frame.Success);
        Assert.Equal(CaptureSourceKind.VirtualDisplay, frame.SourceKind);
        Assert.Equal(4, frame.Frame?.Pixels.Length);
    }

    [Fact]
    public void HeadlessSwitchParser_DisablesOnlyExplicitFalseValues()
    {
        Assert.True(CaptureSourceCatalog.IsHeadlessEnabled(null));
        Assert.True(CaptureSourceCatalog.IsHeadlessEnabled("1"));
        Assert.True(CaptureSourceCatalog.IsHeadlessEnabled("on"));
        Assert.False(CaptureSourceCatalog.IsHeadlessEnabled("0"));
        Assert.False(CaptureSourceCatalog.IsHeadlessEnabled("false"));
        Assert.False(CaptureSourceCatalog.IsHeadlessEnabled("OFF"));
        Assert.False(CaptureSourceCatalog.IsHeadlessEnabled("no"));
    }

    private sealed class FakeVirtualDisplayAdapter : IVirtualDisplayDriverAdapter
    {
        public string Id => "fake-virtual-display";

        public OptionalDriverKind Kind => OptionalDriverKind.VirtualDisplay;

        public string DisplayName => "Fake Virtual Display";

        public DriverAdapterProbe Probe() => new(
            Id,
            Kind,
            DisplayName,
            DriverAdapterState.Available,
            "已检测到测试虚拟显示驱动",
            DriverPolicy.BundledInInstaller,
            DriverPolicy.RequiresUserInstall,
            DriverPolicy.LicensePolicyText);

        public CaptureProbeResult ProbeDisplays(CancellationToken cancellationToken = default) =>
            CaptureProbeResult.Ready(
                CaptureSourceKind.VirtualDisplay,
                "virtual",
                "Fake",
                [new DisplayDescriptor(0, "virtual-0", "Fake", 800, 600, 0, 0, true, true)]);

        public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default) =>
            CaptureFrameResult.Ok(new CapturedFrame(
                CaptureSourceKind.VirtualDisplay,
                displayIndex,
                1,
                1,
                4,
                "BGRA8",
                new byte[] { 1, 2, 3, 255 },
                DateTimeOffset.UtcNow));
    }
}
