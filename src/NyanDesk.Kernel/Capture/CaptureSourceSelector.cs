using System.Globalization;

namespace NyanDesk.Kernel.Capture;

/// <summary>Consolidated capture availability used by the UI and session setup.</summary>
public enum CaptureAvailability
{
    /// <summary>A physical display is available through the selected source.</summary>
    Ready = 0,

    /// <summary>No physical display exists, but a virtual/headless source produces frames.</summary>
    HeadlessFrames = 1,

    /// <summary>No source can produce frames; the reason explains why.</summary>
    NoFrames = 2,
}

/// <summary>Result of ordered capture source probing at startup.</summary>
public sealed record CaptureSelection(
    CaptureAvailability Availability,
    CaptureProbeResult? Selected,
    IReadOnlyList<CaptureProbeResult> Probes,
    CaptureFailureReason FailureReason,
    string? FailureDetail)
{
    /// <summary>Whether any source can output frames.</summary>
    public bool HasFrames => Availability != CaptureAvailability.NoFrames;

    /// <summary>Whether the selected source exposes a physical display.</summary>
    public bool HasPhysicalDisplay =>
        Selected is not null && Selected.Displays.Any(static display => !display.IsVirtual);

    /// <summary>Status label shown in the UI.</summary>
    public string StatusLabel => Availability switch
    {
        CaptureAvailability.Ready => "画面源正常",
        CaptureAvailability.HeadlessFrames => "无显示器，仅画面",
        _ => "无可用画面",
    };

    /// <summary>Explicit reason text for degraded states.</summary>
    public string? StatusDetail => Availability switch
    {
        CaptureAvailability.Ready => null,
        CaptureAvailability.HeadlessFrames =>
            FailureDetail ?? "未检测到物理显示器；使用软件合成画面",
        _ => FailureDetail ?? CaptureReasonText.Describe(FailureReason),
    };

    /// <summary>Finds a display by index in the selected source.</summary>
    public DisplayDescriptor? FindDisplay(uint index) =>
        Selected?.Displays.FirstOrDefault(display => display.Index == index);
}

/// <summary>Probes capture sources in order and selects the first available one.</summary>
public static class CaptureSourceSelector
{
    /// <summary>Runs every probe, converts exceptions to explicit reasons, and selects in list order.</summary>
    public static CaptureSelection Select(
        IEnumerable<ICaptureSource> sources,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var probes = new List<CaptureProbeResult>();
        CaptureProbeResult? selected = null;

        foreach (ICaptureSource source in sources)
        {
            CaptureProbeResult probe = ProbeSafely(source, cancellationToken);
            probes.Add(probe);
            if (selected is null && probe.Available)
            {
                selected = probe;
            }
        }

        if (selected is null)
        {
            CaptureFailureReason reason = AggregateReason(probes);
            string detail = DescribeFailures(probes);
            return new CaptureSelection(
                CaptureAvailability.NoFrames,
                null,
                probes,
                reason,
                detail);
        }

        if (selected.Displays.Any(static display => !display.IsVirtual))
        {
            return new CaptureSelection(
                CaptureAvailability.Ready,
                selected,
                probes,
                CaptureFailureReason.None,
                null);
        }

        DisplayDescriptor? virtualDisplay = selected.Displays.FirstOrDefault();
        string headlessDetail = virtualDisplay is null
            ? $"未检测到物理显示器；{selected.Label} 可用但未返回显示输出"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"未检测到物理显示器；使用 {selected.Label}（{virtualDisplay.ResolutionLabel} 软件画面）");
        return new CaptureSelection(
            CaptureAvailability.HeadlessFrames,
            selected,
            probes,
            CaptureFailureReason.NoDisplays,
            headlessDetail);
    }

    private static CaptureProbeResult ProbeSafely(ICaptureSource source, CancellationToken cancellationToken)
    {
        try
        {
            CaptureProbeResult probe = source.Probe(cancellationToken)
                ?? CaptureProbeResult.Unavailable(
                    source.Kind,
                    source.Id,
                    source.Label,
                    CaptureFailureReason.InitializationFailed,
                    "采集源未返回探测结果");
            return probe with { Kind = source.Kind, SourceId = source.Id, Label = source.Label };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CaptureProbeResult.Unavailable(
                source.Kind,
                source.Id,
                source.Label,
                CaptureFailureReason.Timeout,
                "采集源探测已取消");
        }
        catch (Exception ex)
        {
            return CaptureProbeResult.FromException(source.Kind, source.Id, source.Label, ex);
        }
    }

    private static CaptureFailureReason AggregateReason(IReadOnlyList<CaptureProbeResult> probes)
    {
        if (probes.Count == 0)
        {
            return CaptureFailureReason.InitializationFailed;
        }

        if (probes.Any(static probe => probe.Reason == CaptureFailureReason.NoDisplays))
        {
            return CaptureFailureReason.NoDisplays;
        }

        foreach (CaptureProbeResult probe in probes)
        {
            if (probe.Reason != CaptureFailureReason.None)
            {
                return probe.Reason;
            }
        }

        return CaptureFailureReason.InitializationFailed;
    }

    private static string DescribeFailures(IReadOnlyList<CaptureProbeResult> probes)
    {
        if (probes.Count == 0)
        {
            return "未配置任何采集源";
        }

        return string.Join(
            "；",
            probes.Select(static probe =>
            {
                string reason = !string.IsNullOrWhiteSpace(probe.Detail)
                    ? probe.Detail
                    : CaptureReasonText.Describe(probe.Reason);
                return $"{probe.Label}：{reason}";
            }));
    }
}
