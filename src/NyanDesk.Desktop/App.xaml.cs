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

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Environment = AppEnvironment.Parse(System.Environment.GetCommandLineArgs().Skip(1).ToArray());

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

        if (Environment.ConnectCode is not null)
        {
            State.SetPendingConnectCode(Environment.ConnectCode);
        }

        var window = new MainWindow();
        _window = window;
        window.Activate();

        if (Environment.StartMinimized && window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.Minimize();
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
