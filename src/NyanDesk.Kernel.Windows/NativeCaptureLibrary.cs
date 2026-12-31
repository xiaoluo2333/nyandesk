using System.Runtime.InteropServices;
using NyanDesk.Kernel.Capture;

namespace NyanDesk.Kernel.Windows;

/// <summary>Managed bridge to the optional NyanDesk.Capture native library (DXGI Desktop Duplication).</summary>
internal sealed class NativeCaptureLibrary
{
    private const string LibraryName = "NyanDesk.Capture.dll";

    private const int NativeStatusOk = 0;
    private const int NativeStatusNoDisplays = 1;
    private const int NativeStatusInvalidDisplay = 2;
    private const int NativeStatusTimeout = 3;
    private const int NativeStatusAccessLost = 4;
    private const int NativeStatusUnsupported = 5;
    private const int NativeStatusDeviceError = 6;

    private static readonly Lazy<NativeCaptureLibrary?> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly EnumerateDelegate _enumerate;
    private readonly FrameDelegate _frame;
    private readonly FreeDelegate _free;

    private NativeCaptureLibrary(IntPtr handle)
    {
        _enumerate = Marshal.GetDelegateForFunctionPointer<EnumerateDelegate>(
            NativeLibrary.GetExport(handle, "nyandesk_capture_enumerate"));
        _frame = Marshal.GetDelegateForFunctionPointer<FrameDelegate>(
            NativeLibrary.GetExport(handle, "nyandesk_capture_frame"));
        _free = Marshal.GetDelegateForFunctionPointer<FreeDelegate>(
            NativeLibrary.GetExport(handle, "nyandesk_capture_free"));
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumerateDelegate(
        IntPtr records,
        int capacity,
        out int count);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FrameDelegate(
        uint displayIndex,
        out IntPtr data,
        out uint width,
        out uint height,
        out uint stride,
        out uint byteCount);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void FreeDelegate(IntPtr data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeDisplayRecord
    {
        public uint Index;

        public int Width;

        public int Height;

        public int Left;

        public int Top;

        public int Primary;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string AdapterName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string OutputName;
    }

    /// <summary>Loads the native capture DLL from the application directory, or returns null.</summary>
    public static NativeCaptureLibrary? TryGet() => Shared.Value;

    private static NativeCaptureLibrary? Load()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        foreach (string candidate in EnumerateCandidates())
        {
            if (NativeLibrary.TryLoad(candidate, typeof(NativeCaptureLibrary).Assembly, null, out IntPtr handle))
            {
                try
                {
                    return new NativeCaptureLibrary(handle);
                }
                catch (EntryPointNotFoundException)
                {
                    // A stale or incomplete library must not break probing; report it as unavailable.
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> EnumerateCandidates()
    {
        yield return LibraryName;
        yield return Path.Combine(AppContext.BaseDirectory, LibraryName);
        yield return Path.Combine(AppContext.BaseDirectory, "native", LibraryName);
    }

    /// <summary>Enumerates displays through the native DXGI implementation.</summary>
    public CaptureProbeResult EnumerateDisplays(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return CaptureProbeResult.Unavailable(
                CaptureSourceKind.DxgiDesktopDuplication,
                DxgiDesktopDuplicationCaptureSource.StableId,
                DxgiDesktopDuplicationCaptureSource.StableLabel,
                CaptureFailureReason.Timeout,
                "DXGI 枚举已取消");
        }

        const int capacity = 16;
        int recordSize = Marshal.SizeOf<NativeDisplayRecord>();
        IntPtr buffer = Marshal.AllocHGlobal(recordSize * capacity);
        try
        {
            int status = _enumerate(buffer, capacity, out int count);
            if (status != NativeStatusOk)
            {
                return CaptureProbeResult.Unavailable(
                    CaptureSourceKind.DxgiDesktopDuplication,
                    DxgiDesktopDuplicationCaptureSource.StableId,
                    DxgiDesktopDuplicationCaptureSource.StableLabel,
                    MapStatus(status),
                    DescribeStatus(status, "DXGI 显示器枚举失败"));
            }

            if (count <= 0)
            {
                return CaptureProbeResult.Unavailable(
                    CaptureSourceKind.DxgiDesktopDuplication,
                    DxgiDesktopDuplicationCaptureSource.StableId,
                    DxgiDesktopDuplicationCaptureSource.StableLabel,
                    CaptureFailureReason.NoDisplays,
                    "未检测到已连接的显示器");
            }

            int usable = Math.Min(count, capacity);
            var displays = new List<DisplayDescriptor>(usable);
            for (int i = 0; i < usable; i++)
            {
                NativeDisplayRecord record = Marshal.PtrToStructure<NativeDisplayRecord>(
                    buffer + (i * recordSize));
                displays.Add(new DisplayDescriptor(
                    record.Index,
                    record.OutputName ?? string.Empty,
                    record.AdapterName ?? string.Empty,
                    record.Width,
                    record.Height,
                    record.Left,
                    record.Top,
                    record.Primary != 0,
                    IsVirtual: false));
            }

            return CaptureProbeResult.Ready(
                CaptureSourceKind.DxgiDesktopDuplication,
                DxgiDesktopDuplicationCaptureSource.StableId,
                DxgiDesktopDuplicationCaptureSource.StableLabel,
                displays,
                "DXGI Desktop Duplication（待 Windows 验收）");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Captures one BGRA frame through the native DXGI implementation.</summary>
    public CaptureFrameResult CaptureFrame(uint displayIndex, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return CaptureFrameResult.Failed(
                CaptureSourceKind.DxgiDesktopDuplication,
                CaptureFailureReason.Timeout,
                "DXGI 采集已取消");
        }

        int status = _frame(displayIndex, out IntPtr data, out uint width, out uint height, out uint stride, out uint byteCount);
        if (status != NativeStatusOk)
        {
            return CaptureFrameResult.Failed(
                CaptureSourceKind.DxgiDesktopDuplication,
                MapStatus(status),
                DescribeStatus(status, "DXGI 采集失败"));
        }

        try
        {
            if (data == IntPtr.Zero || width == 0 || height == 0 || byteCount == 0)
            {
                return CaptureFrameResult.Failed(
                    CaptureSourceKind.DxgiDesktopDuplication,
                    CaptureFailureReason.DeviceError,
                    "DXGI 返回了空帧");
            }

            byte[] pixels = new byte[byteCount];
            Marshal.Copy(data, pixels, 0, pixels.Length);
            CapturedFrame frame = new(
                CaptureSourceKind.DxgiDesktopDuplication,
                displayIndex,
                (int)width,
                (int)height,
                (int)stride,
                "BGRA8",
                pixels,
                DateTimeOffset.UtcNow);
            return CaptureFrameResult.Ok(frame);
        }
        finally
        {
            if (data != IntPtr.Zero)
            {
                _free(data);
            }
        }
    }

    private static CaptureFailureReason MapStatus(int status) => status switch
    {
        NativeStatusOk => CaptureFailureReason.None,
        NativeStatusNoDisplays => CaptureFailureReason.NoDisplays,
        NativeStatusInvalidDisplay => CaptureFailureReason.InvalidDisplay,
        NativeStatusTimeout => CaptureFailureReason.Timeout,
        NativeStatusAccessLost => CaptureFailureReason.AccessLost,
        NativeStatusUnsupported => CaptureFailureReason.Unsupported,
        _ => CaptureFailureReason.DeviceError,
    };

    private static string DescribeStatus(int status, string fallback) => status switch
    {
        NativeStatusNoDisplays => "未检测到已连接的显示器",
        NativeStatusInvalidDisplay => "显示器编号无效",
        NativeStatusTimeout => "采集超时",
        NativeStatusAccessLost => "显示输出已切换，需要重新采集",
        NativeStatusUnsupported => "当前环境不支持 DXGI 桌面复制",
        _ => $"{fallback}（状态码 {status}）",
    };
}
