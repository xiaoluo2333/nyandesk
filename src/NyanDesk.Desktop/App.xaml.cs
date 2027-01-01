using Microsoft.UI.Xaml;
using NyanDesk.Desktop.Services;

namespace NyanDesk.Desktop;

/// <summary>WinUI 3 application entry point.</summary>
public partial class App : Application
{
    private Window? _window;
    private SingleInstanceService? _singleInstance;

    public App()
    {
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) => LogCrash(eventArgs.ExceptionObject as Exception);
        InitializeComponent();
    }

    /// <summary>Shared UI state.</summary>
    public static AppState State { get; } = new();

    /// <summary>Parsed command-line environment.</summary>
    public static AppEnvironment Environment { get; private set; } = AppEnvironment.Parse([]);

    /// <summary>Client used to query the local service.</summary>
    public static ServiceIdentityClient IdentityClient { get; } = new();

    /// <summary>Server key entered on the home page for the current process lifetime only.</summary>
    public static string? SessionServerKey { get; set; }

    /// <summary>Main shell window once it has been created.</summary>
    public static MainWindow? Shell => (Application.Current as App)?._window as MainWindow;

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        string[] rawArguments = System.Environment.GetCommandLineArgs().Skip(1).ToArray();
        Environment = AppEnvironment.Parse(rawArguments);
        FileLog.Configure(Environment.HasDebugCli);
        FileLog.Info(
            $"启动 mode={(Environment.HasDebugCli ? "debugcli" : Environment.Background ? "background" : "normal")} " +
            $"args={string.Join(' ', rawArguments)}");

        if (!Environment.NoSingleInstance)
        {
            SingleInstanceService? singleInstance = SingleInstanceService.TryAcquire();
            if (singleInstance is null)
            {
                SingleInstanceService.SignalExisting(Environment.ActivationArgument);
                // The activation request has been forwarded; this process must not keep running.
                System.Environment.Exit(0);
                return;
            }

            _singleInstance = singleInstance;
            singleInstance.ActivationReceived += OnActivationReceived;
            singleInstance.Start();
        }

        var window = new MainWindow();
        _window = window;
        if (Environment.Background)
        {
            // Unattended debug launch: never activate, never steal focus, never minimize.
            window.ShowInBackground();
        }
        else
        {
            window.Activate();
        }

        if (Environment.StartMinimized && !Environment.Background &&
            window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.Minimize();
        }

        _ = RunDebugAutomationAsync(window);
    }

    private async Task RunDebugAutomationAsync(MainWindow window)
    {
        if (Environment.DebugLogBurst > 0)
        {
            int count = Environment.DebugLogBurst;
            _ = Task.Run(() =>
            {
                for (int i = 0; i < count; i++)
                {
                    LogLevel level = (LogLevel)(i % 5);
                    FileLog.Write(level, $"debugcli burst line {i + 1}/{count}");
                }
            });
        }

        if (Environment.HasDebugCli)
        {
            await Task.Delay(500);
            LogWindowSelfCheck(window);
        }

        if (Environment.DebugSnapshotPath is { } snapshotPath)
        {
            await Task.Delay(1800);
            byte[]? png = await window.CaptureDebugSnapshotAsync();
            if (png is { Length: > 0 })
            {
                try
                {
                    string fullPath = Path.GetFullPath(snapshotPath);
                    string? directory = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    await File.WriteAllBytesAsync(fullPath, png);
                    FileLog.Info("snapshot saved " + fullPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    FileLog.Warn("snapshot write failed: " + ex.Message);
                }
            }
            else
            {
                FileLog.Warn("snapshot capture failed");
            }

            Exit();
        }
    }

    private void OnActivationReceived(string? argument)
    {
        _window?.DispatcherQueue.TryEnqueue(() =>
        {
            if (_window is MainWindow mainWindow)
            {
                mainWindow.HandleActivation(argument);
            }
            else
            {
                _window?.Activate();
            }
        });
    }

    /// <summary>
    /// Per-launch acceptance check: logs GWL_EXSTYLE, asserts WS_EX_TOPMOST is absent,
    /// prints GetWindowRect and whether the window equals GetForegroundWindow.
    /// </summary>
    private static void LogWindowSelfCheck(MainWindow window)
    {
        WindowSelfCheck check = WindowInterop.Inspect(window.Handle);
        string line = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"selfcheck exstyle=0x{check.ExStyle:X8} ws_ex_noactivate={check.HasNoActivate} ws_ex_toolwindow={check.HasToolWindow} " +
            $"ws_ex_topmost={check.IsTopMost} topmost_assert={(check.IsTopMost ? "FAIL" : "OK")} " +
            $"rect={check.Left},{check.Top},{check.Right},{check.Bottom} foreground_equals_window={check.IsForeground} " +
            $"iconic={check.IsIconic} visible={check.IsVisible}");
        FileLog.Info(line);
        Console.WriteLine(line);
    }

    /// <summary>Writes a diagnostic exception to the local crash log (no secrets).</summary>
    public static void LogDiagnostic(string category, Exception exception) =>
        LogText($"[{category}] {exception}");

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception);
    }

    private static void LogCrash(Exception? exception) =>
        LogText(exception?.ToString() ?? "unknown exception");

    private static void LogText(string text)
    {
        try
        {
            string directory = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                "NyanDesk",
                "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, "desktop-crash.log"),
                $"[{DateTimeOffset.Now:O}] {text}{System.Environment.NewLine}");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
