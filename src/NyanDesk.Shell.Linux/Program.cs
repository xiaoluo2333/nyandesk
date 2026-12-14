using Avalonia;
using Avalonia.Media;

namespace NyanDesk.Shell.Linux;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new FontManagerOptions
            {
                DefaultFamilyName = "Noto Sans CJK SC, Noto Sans, DejaVu Sans",
            })
            .LogToTrace();
}

/// <summary>Shared visual tokens so the Linux shell stays close to the Windows design.</summary>
internal static class ShellPalette
{
    public static readonly IBrush Background = new SolidColorBrush(Color.Parse("#0B0B10"));
    public static readonly IBrush Surface = new SolidColorBrush(Color.Parse("#16161F"));
    public static readonly IBrush SurfaceRaised = new SolidColorBrush(Color.Parse("#1E1E2A"));
    public static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#8B7CFF"));
    public static readonly IBrush TextPrimary = new SolidColorBrush(Color.Parse("#EDEDF5"));
    public static readonly IBrush TextMuted = new SolidColorBrush(Color.Parse("#9A9AB4"));
    public static readonly IBrush Success = new SolidColorBrush(Color.Parse("#5BD6A2"));
    public static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#F2C14E"));
    public static readonly IBrush Danger = new SolidColorBrush(Color.Parse("#F07178"));
}
