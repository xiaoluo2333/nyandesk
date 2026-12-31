using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Drivers;
using NyanDesk.Kernel.Input;
using NyanDesk.Kernel.Windows;

namespace NyanDesk.Agent;

/// <summary>
/// Placeholder for the future user-session agent. It does not start a capture
/// loop or inject input yet, but it exposes the Windows capture/input kernel
/// probes so source selection and degradation reasons can be verified on a
/// Windows machine.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (HasFlag(args, "--describe") || HasFlag(args, "--probe-kernel"))
        {
            PrintDescriptor();
            return 0;
        }

        PrintUsage();
        return 0;
    }

    private static void PrintDescriptor()
    {
        bool headlessEnabled = CaptureSourceCatalog.IsHeadlessEnabled(
            Environment.GetEnvironmentVariable(CaptureSourceCatalog.HeadlessEnvironmentVariable));
        IReadOnlyList<ICaptureSource> captureSources = WindowsKernelCatalog.CreateCaptureSources(headlessEnabled);
        CaptureSelection capture = CaptureSourceSelector.Select(captureSources);
        InputBackendSelection input = InputBackendSelector.Select(WindowsKernelCatalog.CreateInputBackends());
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
    }

    private static string ToCode(CaptureAvailability availability) => availability switch
    {
        CaptureAvailability.Ready => "ready",
        CaptureAvailability.HeadlessFrames => "headless_frames",
        _ => "no_frames",
    };

    private static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.Agent (kernel probe placeholder)");
        Console.WriteLine("采集与输入内核接口探测；不启动采集循环，不安装驱动，不由服务启动。");
        Console.WriteLine("用法: NyanDesk.Agent.exe --describe | --probe-kernel | --help");
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(argument => string.Equals(argument, flag, StringComparison.OrdinalIgnoreCase));
}
