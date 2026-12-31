using NyanDesk.Kernel.Capture;

namespace NyanDesk.Kernel.Windows;

/// <summary>
/// DXGI Desktop Duplication capture source (Windows). Display enumeration and
/// frame capture are delegated to the thin native NyanDesk.Capture library so
/// the managed host only sees the unified capture contract. The implementation
/// is compiled for Windows and must be verified on a Windows machine.
/// </summary>
public sealed class DxgiDesktopDuplicationCaptureSource : ICaptureSource
{
    /// <summary>Stable source identifier.</summary>
    public const string StableId = "dxgi";

    /// <summary>Stable label.</summary>
    public const string StableLabel = "DXGI 桌面复制";

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.DxgiDesktopDuplication;

    /// <inheritdoc />
    public string Id => StableId;

    /// <inheritdoc />
    public string Label => StableLabel;

    /// <inheritdoc />
    public CaptureProbeResult Probe(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return CaptureProbeResult.Unavailable(
                Kind,
                Id,
                Label,
                CaptureFailureReason.PlatformUnsupported,
                "仅 Windows 支持 DXGI 桌面复制");
        }

        try
        {
            NativeCaptureLibrary? library = NativeCaptureLibrary.TryGet();
            if (library is null)
            {
                return CaptureProbeResult.Unavailable(
                    Kind,
                    Id,
                    Label,
                    CaptureFailureReason.ComponentUnavailable,
                    "原生采集库 NyanDesk.Capture 未加载（待 Windows 验收）");
            }

            CaptureProbeResult probe = library.EnumerateDisplays(cancellationToken);
            return probe with { Kind = Kind, SourceId = Id, Label = Label };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CaptureProbeResult.Unavailable(Kind, Id, Label, CaptureFailureReason.Timeout, "DXGI 枚举已取消");
        }
        catch (Exception ex)
        {
            return CaptureProbeResult.FromException(Kind, Id, Label, ex);
        }
    }

    /// <inheritdoc />
    public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return CaptureFrameResult.Failed(
                Kind,
                CaptureFailureReason.PlatformUnsupported,
                "仅 Windows 支持 DXGI 桌面复制");
        }

        try
        {
            NativeCaptureLibrary? library = NativeCaptureLibrary.TryGet();
            if (library is null)
            {
                return CaptureFrameResult.Failed(
                    Kind,
                    CaptureFailureReason.ComponentUnavailable,
                    "原生采集库 NyanDesk.Capture 未加载（待 Windows 验收）");
            }

            CaptureFrameResult result = library.CaptureFrame(displayIndex, cancellationToken);
            return result with { SourceKind = Kind };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.Timeout, "DXGI 采集已取消");
        }
        catch (Exception ex)
        {
            return CaptureFrameResult.Failed(
                Kind,
                CaptureFailureReason.DeviceError,
                $"DXGI 采集异常：{ex.GetType().Name}：{CaptureProbeResult.SafeMessage(ex)}");
        }
    }
}
