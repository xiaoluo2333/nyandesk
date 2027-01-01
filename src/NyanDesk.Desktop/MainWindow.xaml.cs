using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NyanDesk.Desktop.Pages;
using NyanDesk.Desktop.Services;
using Windows.Graphics;
using Windows.UI;
using Ellipse = Microsoft.UI.Xaml.Shapes.Ellipse;

namespace NyanDesk.Desktop;

/// <summary>
/// Main window implementing the recovered WinUI skin: 204 px white sidebar with hairline
/// border, 48 px draggable title bar with brand mark and service state, flat canvas
/// content host, and the native appearance switch (light / dark / follow system).
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly SolidColorBrush OnlineBrush = new(Color.FromArgb(255, 0x16, 0xA3, 0x4A));
    private static readonly SolidColorBrush OfflineBrush = new(Color.FromArgb(255, 0xDC, 0x26, 0x26));
    private static readonly SolidColorBrush UnknownBrush = new(Color.FromArgb(255, 0x9A, 0xA2, 0xAE));
    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);
    private readonly Dictionary<string, SidebarItem> _sidebarItems = new(StringComparer.Ordinal);
    private readonly IntPtr _handle;
    private string _currentTag = "home";

    /// <summary>Native window handle.</summary>
    public IntPtr Handle => _handle;

    /// <summary>Root visual used for in-app frame capture (debug only).</summary>
    public FrameworkElement CaptureRoot => RootGrid;

    /// <summary>Raised when the requested or effective appearance theme changes.</summary>
    public event EventHandler? AppearanceChanged;

    /// <summary>Effective theme currently rendered by WinUI for the window content.</summary>
    public ElementTheme EffectiveTheme => RootGrid.ActualTheme;

    /// <summary>Shows the window without activation (background debug launches only).</summary>
    public void ShowInBackground() => WindowInterop.ShowInBackground(_handle);

    /// <summary>
    /// Applies the appearance mode through WinUI's native <see cref="FrameworkElement.RequestedTheme"/>.
    /// <see cref="ElementTheme.Default"/> follows the system theme and reacts live to system changes.
    /// </summary>
    public void ApplyAppearance(AppearanceMode mode)
    {
        ElementTheme theme = AppearanceSettings.ToElementTheme(mode);
        if (RootGrid.RequestedTheme != theme)
        {
            RootGrid.RequestedTheme = theme;
        }

        UpdateTitleBarTheme();
        UpdateSidebarVisuals();
        FileLog.Info($"外观模式已应用：{AppearanceSettings.Label(mode)}（RequestedTheme={theme}）");
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Captures the app's own rendered frame as PNG (in-app capture, no OS screenshot).</summary>
    public async Task<byte[]?> CaptureDebugSnapshotAsync()
    {
        var completion = new TaskCompletionSource<byte[]?>();
        if (!DispatcherQueue.TryEnqueue(() => _ = CaptureDebugSnapshotCoreAsync(completion)))
        {
            return null;
        }

        return await completion.Task;
    }

    private async Task CaptureDebugSnapshotCoreAsync(TaskCompletionSource<byte[]?> completion)
    {
        try
        {
            completion.TrySetResult(await InAppCapture.CapturePngAsync(RootGrid));
        }
#pragma warning disable CA1031 // Diagnostics snapshot must report failure instead of crashing.
        catch (Exception)
#pragma warning restore CA1031
        {
            completion.TrySetResult(null);
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);

        AppWindow.Title = "NyanDesk";
        AppWindow.Resize(new SizeInt32(1280, 800));

        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
            AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }
        else
        {
            // Fallback: keep the system title bar and hide the in-content brand row.
            AppTitleBar.Visibility = Visibility.Collapsed;
            RootGrid.RowDefinitions[0].Height = new GridLength(0);
        }

        BuildSidebar();
        RootGrid.Loaded += OnRootGridLoaded;
        RootGrid.ActualThemeChanged += OnRootActualThemeChanged;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnWindowClosed;
        ApplyAppearance(AppearanceSettings.Load());

        if (App.Environment.IsDebug)
        {
            DebugBadge.Visibility = Visibility.Visible;
        }

        App.State.Changed += OnAppStateChanged;
        UpdateTrayToolTip();

        string initialPage = App.Environment.InitialPage?.Trim().ToLowerInvariant() ?? "home";
        if (initialPage is "settings" or "logs" or "diagnostics")
        {
            Navigate("settings", initialPage);
        }
        else
        {
            Navigate("home", null);
        }
    }

    /// <summary>Handles a protocol activation forwarded from a second instance.</summary>
    public void HandleActivation(string? argument)
    {
        Activate();
        Navigate("home", null);
        if (AppWindow.Presenter is OverlappedPresenter presenter &&
            presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }
    }

    private void BuildSidebar()
    {
        AddSidebarItem(SidebarNav, "home", "首页", "\uE80F");
        AddSidebarItem(SidebarNav, "devices", "设备", "\uE975");
        AddSidebarItem(SidebarNav, "settings", "设置", "\uE713");
        if (App.Environment.IsDebug)
        {
            AddSidebarItem(SidebarFooter, "debug", Strings.Get("Nav_Debug"), "\uEBE8");
        }

        AddSidebarItem(SidebarFooter, "about", "关于", "\uE946");
    }

    private void AddSidebarItem(Panel parent, string tag, string label, string glyph)
    {
        var dot = new Ellipse
        {
            Width = 5,
            Height = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 16,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(dot);
        content.Children.Add(icon);
        content.Children.Add(text);

        var button = new Button
        {
            Style = (Style)Application.Current.Resources["NyanButtonStyle"],
            Height = 32,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0),
            Background = TransparentBrush,
            BorderBrush = TransparentBrush,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = content,
        };
        AutomationProperties.SetName(button, label);

        var item = new SidebarItem(tag, button, dot, icon, text);
        button.Click += (_, _) => Navigate(tag, null);
        button.PointerEntered += (_, _) =>
        {
            item.Hover = true;
            UpdateSidebarItemVisual(item);
        };
        button.PointerExited += (_, _) =>
        {
            item.Hover = false;
            UpdateSidebarItemVisual(item);
        };

        _sidebarItems[tag] = item;
        parent.Children.Add(button);
    }

    private void Navigate(string tag, string? settingsTab)
    {
        if (!_sidebarItems.ContainsKey(tag))
        {
            tag = "home";
        }

        _currentTag = tag;
        if (tag == "settings" && settingsTab is "logs" or "diagnostics")
        {
            ContentFrame.Navigate(typeof(SettingsPage), settingsTab);
        }
        else
        {
            Type pageType = tag switch
            {
                "devices" => typeof(DevicesPage),
                "settings" => typeof(SettingsPage),
                "about" => typeof(AboutPage),
                "debug" => typeof(DebugPage),
                _ => typeof(HomePage),
            };

            if (ContentFrame.CurrentSourcePageType != pageType)
            {
                ContentFrame.Navigate(pageType);
            }
        }

        UpdateSidebarVisuals();
    }

    private void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        UpdateTitleBarInset();
        UpdateServiceStatusVisual();
        UpdateSidebarVisuals();
    }

    private void OnRootActualThemeChanged(FrameworkElement sender, object args)
    {
        UpdateTitleBarTheme();
        UpdateSidebarVisuals();
        FileLog.Debug($"外观实际主题变化：{sender.ActualTheme}");
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Keeps the custom title bar caption buttons legible under the effective theme.</summary>
    private void UpdateTitleBarTheme()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        AppWindowTitleBar bar = AppWindow.TitleBar;
        if (RootGrid.ActualTheme == ElementTheme.Dark)
        {
            bar.ButtonForegroundColor = Color.FromArgb(255, 0xC3, 0xCA, 0xD5);
            bar.ButtonInactiveForegroundColor = Color.FromArgb(255, 0x67, 0x71, 0x81);
            bar.ButtonHoverBackgroundColor = Color.FromArgb(255, 0x1B, 0x22, 0x2B);
            bar.ButtonHoverForegroundColor = Color.FromArgb(255, 0xE6, 0xEA, 0xF0);
            bar.ButtonPressedBackgroundColor = Color.FromArgb(255, 0x22, 0x2A, 0x35);
            bar.ButtonPressedForegroundColor = Color.FromArgb(255, 0xE6, 0xEA, 0xF0);
        }
        else
        {
            bar.ButtonForegroundColor = Color.FromArgb(255, 0x3C, 0x44, 0x50);
            bar.ButtonInactiveForegroundColor = Color.FromArgb(255, 0x9A, 0xA2, 0xAE);
            bar.ButtonHoverBackgroundColor = Color.FromArgb(255, 0xF7, 0xF8, 0xFA);
            bar.ButtonHoverForegroundColor = Color.FromArgb(255, 0x12, 0x16, 0x1D);
            bar.ButtonPressedBackgroundColor = Color.FromArgb(255, 0xEC, 0xEE, 0xF1);
            bar.ButtonPressedForegroundColor = Color.FromArgb(255, 0x12, 0x16, 0x1D);
        }
    }

    private void UpdateSidebarVisuals()
    {
        foreach (SidebarItem item in _sidebarItems.Values)
        {
            UpdateSidebarItemVisual(item);
        }
    }

    private void UpdateSidebarItemVisual(SidebarItem item)
    {
        ElementTheme theme = RootGrid.ActualTheme;
        bool selected = string.Equals(item.Tag, _currentTag, StringComparison.Ordinal);
        Brush accent = Skin.Brush("AccentBrush", theme);
        item.Dot.Fill = accent;
        item.Dot.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        item.Icon.Foreground = selected ? accent : Skin.Brush("MutedBrush", theme);
        item.Label.Foreground = selected ? accent : Skin.Brush("TextSoftBrush", theme);
        item.Label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Medium;
        item.Button.Background = item.Hover && !selected
            ? Skin.Brush("SurfaceHoverBrush", theme)
            : TransparentBrush;
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args) => UpdateTitleBarInset();

    private void UpdateTitleBarInset()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        double rightInset = AppWindow.TitleBar.RightInset / scale;
        AppTitleBar.Padding = new Thickness(0, 0, Math.Max(0, rightInset), 0);
    }

    private void OnAppStateChanged(object? sender, EventArgs e)
    {
        UpdateServiceStatusVisual();
        UpdateTrayToolTip();
    }

    private void UpdateTrayToolTip()
    {
        TrayIcon.ToolTipText = App.State.DeviceCodeDisplay is { } code
            ? $"NyanDesk · {code}"
            : "NyanDesk";
    }

    private void OnTrayOpenClick(object sender, RoutedEventArgs e)
    {
        Activate();
        if (AppWindow.Presenter is OverlappedPresenter presenter &&
            presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }
    }

    private void OnTrayCopyCodeClick(object sender, RoutedEventArgs e)
    {
        if (App.State.DeviceCodeDisplay is not { } code)
        {
            return;
        }

        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(code);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
    }

    private void OnTrayExitClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateServiceStatusVisual()
    {
        switch (App.State.ServiceStatus)
        {
            case ServiceStatus.Available:
                ServiceDot.Fill = OnlineBrush;
                ServiceStatusText.Text = Strings.Get("TitleBar_ServiceOnline");
                break;

            case ServiceStatus.Unavailable:
                ServiceDot.Fill = OfflineBrush;
                ServiceStatusText.Text = Strings.Get("TitleBar_ServiceOffline");
                break;

            default:
                ServiceDot.Fill = UnknownBrush;
                ServiceStatusText.Text = Strings.Get("TitleBar_ServiceUnknown");
                break;
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        App.State.Changed -= OnAppStateChanged;
        AppWindow.Changed -= OnAppWindowChanged;
        RootGrid.Loaded -= OnRootGridLoaded;
        RootGrid.ActualThemeChanged -= OnRootActualThemeChanged;
    }

    private sealed class SidebarItem(string tag, Button button, Ellipse dot, FontIcon icon, TextBlock label)
    {
        public string Tag { get; } = tag;

        public Button Button { get; } = button;

        public Ellipse Dot { get; } = dot;

        public FontIcon Icon { get; } = icon;

        public TextBlock Label { get; } = label;

        public bool Hover { get; set; }
    }
}
