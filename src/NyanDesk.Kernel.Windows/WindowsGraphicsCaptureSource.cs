using System.Runtime.InteropServices;
using NyanDesk.Kernel.Capture;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WinRT;

namespace NyanDesk.Kernel.Windows;

/// <summary>
/// Windows.Graphics.Capture capture source (Windows 10 1903+). It enumerates
/// monitors through user32, captures one frame from a monitor through a free-threaded
/// frame pool and converts the surface to tightly packed BGRA8. The implementation
/// is compiled for Windows and must be verified on a Windows machine.
/// </summary>
public sealed class WindowsGraphicsCaptureSource : ICaptureSource
{
    /// <summary>Stable source identifier.</summary>
    public const string StableId = "wgc";

    /// <summary>Stable label.</summary>
    public const string StableLabel = "Windows.Graphics.Capture";

    private const uint D3D11CreateDeviceBgraSupport = 0x20;
    private const int D3D11DriverTypeHardware = 1;
    private const int D3D11DriverTypeWarp = 5;
    private const uint D3D11SdkVersion = 7;
    private const uint D3D11FeatureLevel11_0 = 0xb000;
    private const int CaptureTimeoutMs = 5000;

    private static readonly Guid IidDxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IidGraphicsCaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.WindowsGraphicsCapture;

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
                "仅 Windows 支持 Windows.Graphics.Capture");
        }

        try
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return CaptureProbeResult.Unavailable(Kind, Id, Label, CaptureFailureReason.Timeout, "WGC 探测已取消");
            }

            if (!GraphicsCaptureSession.IsSupported())
            {
                return CaptureProbeResult.Unavailable(
                    Kind,
                    Id,
                    Label,
                    CaptureFailureReason.Unsupported,
                    "当前 Windows 版本或图形会话不支持 Windows.Graphics.Capture");
            }

            IReadOnlyList<MonitorRecord> monitors = Win32DisplayEnumerator.Enumerate(cancellationToken);
            if (monitors.Count == 0)
            {
                return CaptureProbeResult.Unavailable(
                    Kind,
                    Id,
                    Label,
                    CaptureFailureReason.NoDisplays,
                    "未检测到已连接的显示器");
            }

            return CaptureProbeResult.Ready(
                Kind,
                Id,
                Label,
                monitors.Select(static monitor => monitor.Display).ToList(),
                "Windows.Graphics.Capture（待 Windows 验收）");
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
                "仅 Windows 支持 Windows.Graphics.Capture");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.Timeout, "WGC 采集已取消");
        }

        try
        {
            IReadOnlyList<MonitorRecord> monitors = Win32DisplayEnumerator.Enumerate(cancellationToken);
            if (monitors.Count == 0)
            {
                return CaptureFrameResult.Failed(Kind, CaptureFailureReason.NoDisplays, "未检测到已连接的显示器");
            }

            if (displayIndex >= monitors.Count)
            {
                return CaptureFrameResult.Failed(Kind, CaptureFailureReason.InvalidDisplay, "显示器编号无效");
            }

            return CaptureSingleFrameAsync(monitors[(int)displayIndex].Handle, displayIndex, cancellationToken)
                .GetAwaiter()
                .GetResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CaptureFrameResult.Failed(Kind, CaptureFailureReason.Timeout, "WGC 采集已取消");
        }
        catch (Exception ex)
        {
            return CaptureFrameResult.Failed(
                Kind,
                CaptureFailureReason.DeviceError,
                $"WGC 采集异常：{ex.GetType().Name}：{CaptureProbeResult.SafeMessage(ex)}");
        }
    }

    private static async Task<CaptureFrameResult> CaptureSingleFrameAsync(
        IntPtr monitorHandle,
        uint displayIndex,
        CancellationToken cancellationToken)
    {
        IntPtr d3dDevice = IntPtr.Zero;
        IntPtr d3dContext = IntPtr.Zero;
        IntPtr dxgiDevice = IntPtr.Zero;
        IntPtr graphicsDevice = IntPtr.Zero;
        Direct3D11CaptureFramePool? framePool = null;
        GraphicsCaptureSession? session = null;

        try
        {
            int hr = CreateDevice(out d3dDevice, out d3dContext);
            if (hr < 0 || d3dDevice == IntPtr.Zero)
            {
                return CaptureFrameResult.Failed(
                    CaptureSourceKind.WindowsGraphicsCapture,
                    CaptureFailureReason.DeviceError,
                    $"无法创建 D3D11 设备（HRESULT 0x{hr:X8}）");
            }

            hr = Marshal.QueryInterface(d3dDevice, in IidDxgiDevice, out dxgiDevice);
            if (hr < 0 || dxgiDevice == IntPtr.Zero)
            {
                return CaptureFrameResult.Failed(
                    CaptureSourceKind.WindowsGraphicsCapture,
                    CaptureFailureReason.DeviceError,
                    $"无法获取 IDXGIDevice（HRESULT 0x{hr:X8}）");
            }

            hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out graphicsDevice);
            if (hr < 0 || graphicsDevice == IntPtr.Zero)
            {
                return CaptureFrameResult.Failed(
                    CaptureSourceKind.WindowsGraphicsCapture,
                    CaptureFailureReason.DeviceError,
                    $"无法创建 WinRT Direct3D 设备（HRESULT 0x{hr:X8}）");
            }

            IDirect3DDevice device = MarshalInspectable<IDirect3DDevice>.FromAbi(graphicsDevice);

            IObjectReference factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
            IGraphicsCaptureItemInterop interop = factory.AsInterface<IGraphicsCaptureItemInterop>();
            IntPtr itemPointer = interop.CreateForMonitor(monitorHandle, in IidGraphicsCaptureItem);
            if (itemPointer == IntPtr.Zero)
            {
                return CaptureFrameResult.Failed(
                    CaptureSourceKind.WindowsGraphicsCapture,
                    CaptureFailureReason.DeviceError,
                    "无法为显示器创建 WGC 捕获项");
            }

            GraphicsCaptureItem item = MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPointer);
            SizeInt32 size = item.Size;
            if (size.Width <= 0 || size.Height <= 0)
            {
                return CaptureFrameResult.Failed(
                    CaptureSourceKind.WindowsGraphicsCapture,
                    CaptureFailureReason.DeviceError,
                    "WGC 捕获项尺寸无效");
            }

            framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                device,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                2,
                size);

            var frameReady = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            framePool.FrameArrived += async (pool, _) =>
            {
                try
                {
                    using Direct3D11CaptureFrame? frame = pool.TryGetNextFrame();
                    if (frame is null)
                    {
                        frameReady.TrySetResult([]);
                        return;
                    }

                    byte[] pixels = await CopySurfaceAsync(frame.Surface);
                    frameReady.TrySetResult(pixels);
                }
                catch (Exception ex)
                {
                    frameReady.TrySetException(ex);
                }
            };

            session = framePool.CreateCaptureSession(item);
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                session.IsCursorCaptureEnabled = false;
            }

            session.StartCapture();

            Task<byte[]> completed = await Task.WhenAny(
                frameReady.Task,
                Task.Delay(CaptureTimeoutMs, cancellationToken)).ConfigureAwait(false) == frameReady.Task
                ? frameReady.Task
                : throw new TimeoutException("WGC 首帧超时");

            byte[] pixels = await completed.ConfigureAwait(false);
            int width = size.Width;
            int height = size.Height;
            int stride = width * 4;
            if (pixels.Length != stride * height)
            {
                return CaptureFrameResult.Failed(
                    CaptureSourceKind.WindowsGraphicsCapture,
                    CaptureFailureReason.DeviceError,
                    $"WGC 帧尺寸不匹配：{pixels.Length} 字节");
            }

            CapturedFrame captured = new(
                CaptureSourceKind.WindowsGraphicsCapture,
                displayIndex,
                width,
                height,
                stride,
                "BGRA8",
                pixels,
                DateTimeOffset.UtcNow);
            return CaptureFrameResult.Ok(captured);
        }
        catch (TimeoutException)
        {
            return CaptureFrameResult.Failed(
                CaptureSourceKind.WindowsGraphicsCapture,
                CaptureFailureReason.Timeout,
                "WGC 采集超时");
        }
        finally
        {
            session?.Dispose();
            framePool?.Dispose();
            if (graphicsDevice != IntPtr.Zero)
            {
                // The managed projection owns its own reference; release our temporary ABI pointer once.
                Marshal.Release(graphicsDevice);
            }

            if (dxgiDevice != IntPtr.Zero)
            {
                Marshal.Release(dxgiDevice);
            }

            if (d3dContext != IntPtr.Zero)
            {
                Marshal.Release(d3dContext);
            }

            if (d3dDevice != IntPtr.Zero)
            {
                Marshal.Release(d3dDevice);
            }
        }
    }

    private static async Task<byte[]> CopySurfaceAsync(IDirect3DSurface surface)
    {
        using SoftwareBitmap bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface);
        SoftwareBitmap source = bitmap;
        SoftwareBitmap? converted = null;
        try
        {
            if (source.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
            {
                converted = SoftwareBitmap.Convert(source, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                source = converted;
            }

            int byteCount = checked(source.PixelWidth * source.PixelHeight * 4);
            var buffer = new global::Windows.Storage.Streams.Buffer((uint)byteCount);
            source.CopyToBuffer(buffer);
            using DataReader reader = DataReader.FromBuffer(buffer);
            byte[] bytes = new byte[byteCount];
            reader.ReadBytes(bytes);
            return bytes;
        }
        finally
        {
            converted?.Dispose();
        }
    }

    private static int CreateDevice(out IntPtr device, out IntPtr context)
    {
        uint featureLevel = D3D11FeatureLevel11_0;
        int hr = D3D11CreateDevice(
            IntPtr.Zero,
            D3D11DriverTypeHardware,
            IntPtr.Zero,
            D3D11CreateDeviceBgraSupport,
            ref featureLevel,
            1,
            D3D11SdkVersion,
            out device,
            out _,
            out context);
        if (hr >= 0 && device != IntPtr.Zero)
        {
            return hr;
        }

        featureLevel = D3D11FeatureLevel11_0;
        return D3D11CreateDevice(
            IntPtr.Zero,
            D3D11DriverTypeWarp,
            IntPtr.Zero,
            D3D11CreateDeviceBgraSupport,
            ref featureLevel,
            1,
            D3D11SdkVersion,
            out device,
            out _,
            out context);
    }

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr window, in Guid iid);

        IntPtr CreateForMonitor(IntPtr monitor, in Guid iid);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        ref uint featureLevel,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr device,
        out uint achievedFeatureLevel,
        out IntPtr immediateContext);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
}
