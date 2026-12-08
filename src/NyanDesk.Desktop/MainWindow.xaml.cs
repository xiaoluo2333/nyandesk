using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NyanDesk.Desktop.Pages;
using NyanDesk.Desktop.Services;
using Windows.Graphics;
using Windows.UI;

namespace NyanDesk.Desktop;

/// <summary>Main window with a WinUI 3 custom title bar and navigation shell.</summary>
public sealed partial class MainWindow : Window
{
    private static readonly SolidColorBrush OnlineBrush = new(Color.FromArgb(255, 0x3D, 0xDC, 0x97));
    private static readonly SolidColorBrush OfflineBrush = new(Color.FromArgb(255, 0xFF, 0x6B, 0x6B));
    private static readonly SolidColorBrush UnknownBrush = new(Color.FromArgb(255, 0xA7, 0xB0, 0xBD));

    public MainWindow()
    {
        InitializeComponent();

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

        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }
        else
        {
            RootGrid.Background = (Brush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"];
        }

        AppWindow.Changed += OnAppWindowChanged;
        RootGrid.Loaded += OnRootGridLoaded;
        Closed += OnWindowClosed;

        if (App.Environment.IsDebug)
        {
            DebugBadge.Visibility = Visibility.Visible;
            AddDebugNavigationItem();
        }

        App.State.Changed += OnAppStateChanged;
        UpdateTrayToolTip();

        NavView.SelectedItem = NavView.MenuItems[0];
        ContentFrame.Navigate(typeof(HomePage));
    }

    /// <summary>Handles a protocol activation forwarded from a second instance.</summary>
    public void HandleActivation(string? argument)
    {
        Activate();
        string? code = AppEnvironment.TryExtractCode(argument);
        if (code is not null)
        {
            App.State.SetPendingConnectCode(code);
        }

        NavView.SelectedItem = NavView.MenuItems[0];
        if (ContentFrame.CurrentSourcePageType != typeof(HomePage))
        {
            ContentFrame.Navigate(typeof(HomePage));
        }
        else if (ContentFrame.Content is HomePage home)
        {
            home.ConsumePendingCode();
        }

        if (AppWindow.Presenter is OverlappedPresenter presenter &&
            presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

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

    private void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        UpdateTitleBarInset();
        UpdateServiceStatusVisual();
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
        AppTitleBar.Padding = new Thickness(12, 0, Math.Max(0, rightInset), 0);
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

    private void AddDebugNavigationItem()
    {
        var item = new NavigationViewItem
        {
            Content = Strings.Get("Nav_Debug"),
            Tag = "debug",
            Icon = new FontIcon { Glyph = "\uEBE8" },
        };
        NavView.FooterMenuItems.Insert(0, item);
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        App.State.Changed -= OnAppStateChanged;
        AppWindow.Changed -= OnAppWindowChanged;
        RootGrid.Loaded -= OnRootGridLoaded;
    }
}
