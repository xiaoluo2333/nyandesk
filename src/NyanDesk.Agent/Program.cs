using System.Globalization;
using System.Runtime.InteropServices;
using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Drivers;
using NyanDesk.Kernel.Input;
using NyanDesk.Kernel.Windows;
using NyanDesk.Protocol.Input;

namespace NyanDesk.Agent;

/// <summary>
/// Kernel probe and acceptance CLI for the Windows capture/input implementations.
/// It does not run a capture loop or install drivers; commands return structured
/// status lines so real-machine acceptance can be recorded without raw exceptions.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (HasFlag(args, "--describe"))
        {
            PrintDescriptor(verbose: false);
            return 0;
        }

        if (HasFlag(args, "--probe-kernel"))
        {
            PrintDescriptor(verbose: true);
            return 0;
        }

        if (TryReadCapture(args, out string? sourceId, out uint displayIndex, out string? outputPath))
        {
            return RunCapture(sourceId!, displayIndex, outputPath!);
        }

        if (HasFlag(args, "--input-probe"))
        {
            return RunInputProbe();
        }

        PrintUsage();
        return 0;
    }

    private static void PrintDescriptor(bool verbose)
    {
        bool headlessEnabled = CaptureSourceCatalog.IsHeadlessEnabled(
            Environment.GetEnvironmentVariable(CaptureSourceCatalog.HeadlessEnvironmentVariable));
        IReadOnlyList<ICaptureSource> captureSources = WindowsKernelCatalog.CreateCaptureSources(headlessEnabled);
        CaptureSelection capture = CaptureSourceSelector.Select(captureSources);
        IReadOnlyList<IInputInjectionBackend> inputBackends = WindowsKernelCatalog.CreateInputBackends();
        InputBackendSelection input = InputBackendSelector.Select(inputBackends);
        IReadOnlyList<DriverAdapterProbe> drivers = OptionalDriverCatalog.ProbeAll(
            WindowsKernelCatalog.CreateDriverAdapters());

        Console.WriteLine("name=NyanDesk.Agent");
        Console.WriteLine("milestone=M2-kernel-interfaces");
        Console.WriteLine("captureSources=" + string.Join(",", captureSources.Select(static source => source.Id)));
        Console.WriteLine("captureState=" + ToCode(capture.Availability));
        Console.WriteLine("captureSource=" + (capture.Selected?.SourceId ?? "none"));
        Console.WriteLine("captureDetail=" + (capture.StatusDetail ?? "none"));
        Console.WriteLine("inputBackend=" + (input.Selected?.BackendId ?? "none"));
        Console.WriteLine("inputState=" + input.StatusLabel);
        Console.WriteLine("driverAdapters=" + string.Join(",", drivers.Select(static driver => driver.AdapterId)));
        Console.WriteLine("driversBundled=" + (DriverPolicy.BundledInInstaller ? "true" : "false"));
        Console.WriteLine("driversUserInstalled=" + (DriverPolicy.RequiresUserInstall ? "true" : "false"));
        Console.WriteLine("uiAccess=deferred");
        Console.WriteLine("autoStart=false");
        Console.WriteLine("implemented=false");

        if (!verbose)
        {
            return;
        }

        foreach (CaptureProbeResult probe in capture.Probes)
        {
            string displays = probe.Displays.Count == 0
                ? "none"
                : string.Join('|', probe.Displays.Select(FormatDisplay));
            Console.WriteLine(
                $"source={probe.SourceId} available={(probe.Available ? "true" : "false")} " +
                $"reason={ToCode(probe.Reason)} detail=\"{probe.Detail ?? string.Empty}\" displays={displays}");
        }

        foreach (InputBackendProbe probe in input.Probes)
        {
            Console.WriteLine(
                $"input={probe.BackendId} available={(probe.Available ? "true" : "false")} " +
                $"reason={ToCode(probe.Reason)} detail=\"{probe.Detail ?? string.Empty}\"");
        }

        foreach (DriverAdapterProbe driver in drivers)
        {
            Console.WriteLine(
                $"driver={driver.AdapterId} state={ToCode(driver.State)} bundled={driver.BundledInInstaller.ToString().ToLowerInvariant()} " +
                $"detail=\"{driver.Detail ?? string.Empty}\"");
        }
    }

    private static int RunCapture(string sourceId, uint displayIndex, string outputPath)
    {
        bool headlessEnabled = CaptureSourceCatalog.IsHeadlessEnabled(
            Environment.GetEnvironmentVariable(CaptureSourceCatalog.HeadlessEnvironmentVariable));
        ICaptureSource? source = WindowsKernelCatalog
            .CreateCaptureSources(headlessEnabled)
            .FirstOrDefault(candidate => string.Equals(candidate.Id, sourceId, StringComparison.OrdinalIgnoreCase));
        if (source is null)
        {
            Console.WriteLine($"capture=failed source={sourceId} reason=invalid_source detail=\"未知采集源\"");
            return 1;
        }

        CaptureProbeResult probe = source.Probe();
        if (!probe.Available)
        {
            Console.WriteLine(
                $"capture=unavailable source={source.Id} reason={ToCode(probe.Reason)} detail=\"{probe.Detail ?? string.Empty}\"");
            return 1;
        }

        DisplayDescriptor? display = probe.Displays.FirstOrDefault(candidate => candidate.Index == displayIndex);
        if (display is null)
        {
            Console.WriteLine(
                $"capture=failed source={source.Id} reason=invalid_display detail=\"显示器编号 {displayIndex} 不在枚举结果中\"");
            return 1;
        }

        CaptureFrameResult result = source.CaptureFrame(displayIndex);
        if (!result.Success || result.Frame is null)
        {
            Console.WriteLine(
                $"capture=failed source={source.Id} reason={ToCode(result.Reason)} detail=\"{result.Detail ?? string.Empty}\"");
            return 1;
        }

        CapturedFrame frame = result.Frame;
        try
        {
            string fullPath = Path.GetFullPath(outputPath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            WriteBmp(fullPath, frame);
            Console.WriteLine(
                $"capture=ok source={source.Id} display={displayIndex} width={frame.Width} height={frame.Height} " +
                $"stride={frame.Stride} bytes={frame.Pixels.Length} file=\"{fullPath}\"");
            Console.WriteLine("display=" + FormatDisplay(display));
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.WriteLine(
                $"capture=failed source={source.Id} reason=io_error detail=\"{ex.GetType().Name}: {ex.Message}\"");
            return 1;
        }
    }

    private static int RunInputProbe()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("input_probe=failed reason=platform_unsupported detail=\"仅 Windows 支持 SendInput\"");
            return 1;
        }

        var backend = new SendInputInjectionBackend();
        InputBackendProbe probe = backend.Probe();
        if (!probe.Available)
        {
            Console.WriteLine(
                $"input_probe=failed reason={ToCode(probe.Reason)} detail=\"{probe.Detail ?? string.Empty}\"");
            return 1;
        }

        if (!GetCursorPos(out Point before))
        {
            int error = Marshal.GetLastWin32Error();
            Console.WriteLine($"input_probe=failed reason=device_error detail=\"GetCursorPos 失败（Win32 {error}）\"");
            return 1;
        }

        int width = Math.Max(1, GetSystemMetrics(0));
        int delta = before.X > width / 2 ? -8 : 8;
        InputInjectionResult move = backend.Inject(
        [
            new InputEvent
            {
                Kind = InputEventKind.MouseMove,
                X = unchecked((ushort)delta),
                Y = 0,
            },
        ]);
        Thread.Sleep(80);
        GetCursorPos(out Point moved);

        InputInjectionResult restore = backend.Inject(
        [
            new InputEvent
            {
                Kind = InputEventKind.MouseMove,
                X = unchecked((ushort)(-delta)),
                Y = 0,
            },
        ]);
        Thread.Sleep(80);
        GetCursorPos(out Point after);

        InputInjectionResult shiftDown = backend.Inject(
        [
            new InputEvent
            {
                Kind = InputEventKind.Key,
                Flags = InputEventFlags.Pressed,
                KeyCode = 0x10,
            },
        ]);
        InputInjectionResult shiftUp = backend.Inject(
        [
            new InputEvent
            {
                Kind = InputEventKind.Key,
                KeyCode = 0x10,
            },
        ]);

        bool movedOk = moved.X != before.X || moved.Y != before.Y;
        bool restoredOk = after.X == before.X && after.Y == before.Y;
        bool shiftOk = shiftDown.Success && shiftUp.Success;
        bool ok = move.Success && restore.Success && movedOk && restoredOk && shiftOk;
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"input_probe={(ok ? "ok" : "failed")} backend={backend.Id} before={before.X},{before.Y} " +
                $"moved={moved.X},{moved.Y} after={after.X},{after.Y} moved_ok={movedOk.ToString().ToLowerInvariant()} " +
                $"restored={restoredOk.ToString().ToLowerInvariant()} shift_inject={shiftOk.ToString().ToLowerInvariant()} " +
                $"move_result={move.Reason}/{restore.Reason} detail=\"{move.Detail ?? restore.Detail ?? shiftDown.Detail ?? string.Empty}\""));
        return ok ? 0 : 1;
    }

    private static void WriteBmp(string path, CapturedFrame frame)
    {
        const int headerSize = 14 + 40;
        int width = frame.Width;
        int height = frame.Height;
        int rowBytes = width * 4;
        byte[] pixels = frame.Pixels.ToArray();
        if (frame.Stride != rowBytes)
        {
            byte[] packed = new byte[rowBytes * height];
            for (int row = 0; row < height; row++)
            {
                Buffer.BlockCopy(pixels, row * frame.Stride, packed, row * rowBytes, rowBytes);
            }

            pixels = packed;
        }

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write(headerSize + pixels.Length);
        writer.Write(0);
        writer.Write(headerSize);
        writer.Write(40);
        writer.Write(width);
        writer.Write(height);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write(pixels.Length);
        writer.Write(2835);
        writer.Write(2835);
        writer.Write(0);
        writer.Write(0);
        // Bottom-up rows for BI_RGB; alpha is ignored by most viewers.
        for (int row = height - 1; row >= 0; row--)
        {
            writer.Write(pixels, row * rowBytes, rowBytes);
        }
    }

    private static string FormatDisplay(DisplayDescriptor display) => string.Create(
        CultureInfo.InvariantCulture,
        $"{display.Index}:{display.OutputName}:{display.Width}x{display.Height}@{display.Left},{display.Top}" +
        $":primary={display.IsPrimary.ToString().ToLowerInvariant()}:adapter=\"{display.AdapterName}\"");

    private static bool TryReadCapture(
        string[] args,
        out string? sourceId,
        out uint displayIndex,
        out string? outputPath)
    {
        sourceId = null;
        displayIndex = 0;
        outputPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], "--capture", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (i + 3 >= args.Length)
            {
                return false;
            }

            sourceId = args[i + 1];
            if (!uint.TryParse(args[i + 2], NumberStyles.None, CultureInfo.InvariantCulture, out displayIndex))
            {
                return false;
            }

            outputPath = args[i + 3];
            return true;
        }

        return false;
    }

    private static string ToCode(CaptureFailureReason reason) => reason switch
    {
        CaptureFailureReason.None => "none",
        CaptureFailureReason.NoDisplays => "no_displays",
        CaptureFailureReason.PlatformUnsupported => "platform_unsupported",
        CaptureFailureReason.ComponentUnavailable => "component_unavailable",
        CaptureFailureReason.DriverNotInstalled => "driver_not_installed",
        CaptureFailureReason.DeviceError => "device_error",
        CaptureFailureReason.Unsupported => "unsupported",
        CaptureFailureReason.AccessLost => "access_lost",
        CaptureFailureReason.Timeout => "timeout",
        CaptureFailureReason.InvalidDisplay => "invalid_display",
        CaptureFailureReason.PermissionDenied => "permission_denied",
        CaptureFailureReason.InitializationFailed => "initialization_failed",
        _ => "unknown",
    };

    private static string ToCode(InputFailureReason reason) => reason switch
    {
        InputFailureReason.None => "none",
        InputFailureReason.PlatformUnsupported => "platform_unsupported",
        InputFailureReason.ComponentUnavailable => "component_unavailable",
        InputFailureReason.DriverNotInstalled => "driver_not_installed",
        InputFailureReason.PrivilegedServiceUnavailable => "privileged_service_unavailable",
        InputFailureReason.PermissionDenied => "permission_denied",
        InputFailureReason.InvalidEvent => "invalid_event",
        InputFailureReason.DeviceError => "device_error",
        InputFailureReason.InitializationFailed => "initialization_failed",
        _ => "unknown",
    };

    private static string ToCode(DriverAdapterState state) => state switch
    {
        DriverAdapterState.Available => "available",
        DriverAdapterState.NotInstalled => "not_installed",
        DriverAdapterState.UnsupportedPlatform => "unsupported_platform",
        DriverAdapterState.DetectionFailed => "detection_failed",
        _ => "unknown",
    };

    private static string ToCode(CaptureAvailability availability) => availability switch
    {
        CaptureAvailability.Ready => "ready",
        CaptureAvailability.HeadlessFrames => "headless_frames",
        _ => "no_frames",
    };

    private static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.Agent (kernel probe)");
        Console.WriteLine("采集与输入内核探测；不启动采集循环，不安装驱动，不由服务启动。");
        Console.WriteLine("用法:");
        Console.WriteLine("  NyanDesk.Agent.exe --describe | --probe-kernel");
        Console.WriteLine("  NyanDesk.Agent.exe --capture <dxgi|wgc> <displayIndex> <output.bmp>");
        Console.WriteLine("  NyanDesk.Agent.exe --input-probe");
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(argument => string.Equals(argument, flag, StringComparison.OrdinalIgnoreCase));

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
