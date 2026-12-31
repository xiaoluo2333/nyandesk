using System.Runtime.InteropServices;
using NyanDesk.Kernel.Capture;

namespace NyanDesk.Shell.Linux;

internal static class Program
{
    public static int Main(string[] args)
    {
        ShellOptions options;
        try
        {
            options = ShellOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            ShellOptions.PrintUsage();
            return 2;
        }

        if (options.ShowHelp)
        {
            ShellOptions.PrintUsage();
            return 0;
        }

        string webRoot;
        string version;
        try
        {
            webRoot = ShellPaths.ResolveWebRoot(options.WebRoot);
            version = ShellPaths.ResolveVersion(options.Version);
        }
        catch (FileNotFoundException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }

        HostBridge? bridge = null;
        try
        {
            bridge = HostBridge.StartAsync(new HostBridgeOptions
            {
                WebRoot = webRoot,
                Version = version,
                UiVersion = version,
                Port = options.Port,
                Debug = options.Debug,
                DataDirectory = ShellPaths.ResolveDataDirectory(),
                EnableHeadlessCompositor = CaptureSourceCatalog.IsHeadlessEnabled(
                    Environment.GetEnvironmentVariable(CaptureSourceCatalog.HeadlessEnvironmentVariable)),
            }).GetAwaiter().GetResult();

            string url = bridge.Url.ToString();
            if (options.PrintUrl)
            {
                Console.WriteLine(url);
            }
            else
            {
                Console.WriteLine($"NyanDesk 喵桌 · 宿主 {version}");
                Console.WriteLine($"界面地址：{url}");
                Console.WriteLine($"前端资源：{webRoot}");
            }

            if (!options.NoWindow)
            {
                if (WebViewWindow.TryRun(url, "NyanDesk 喵桌", out string error))
                {
                    return 0;
                }

                Console.Error.WriteLine($"未能创建原生 WebView 窗口：{error}");
                Console.Error.WriteLine("回退为浏览器模式：在浏览器打开上面的地址即可使用同一套界面。");
            }

            if (!options.PrintUrl)
            {
                Console.WriteLine("按 Ctrl+C 退出。");
            }

            WaitForShutdown();
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine($"启动失败：{ex.Message}");
            return 1;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"启动失败：{ex.Message}");
            return 1;
        }
        finally
        {
            bridge?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5));
        }
    }

    private static void WaitForShutdown()
    {
        using var stop = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            stop.Set();
        };

        using PosixSignalRegistration? terminate = OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()
            ? RegisterTerminate(stop)
            : null;

        stop.Wait();

        static PosixSignalRegistration RegisterTerminate(ManualResetEventSlim stop) =>
            PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                stop.Set();
            });
    }
}
