using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NyanDesk.Desktop.Services;

namespace NyanDesk.Desktop.Pages;

/// <summary>Devices page. Remote sessions arrive in M3; device codes remain the target identifier.</summary>
public sealed partial class DevicesPage : Page
{
    public DevicesPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed += OnAppStateChanged;
        UpdateBody();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed -= OnAppStateChanged;
    }

    private void OnAppStateChanged(object? sender, EventArgs e) => UpdateBody();

    private void UpdateBody()
    {
        EmptyBody.Text = App.State.ServerLogin is { IsLoggedIn: true } login
            ? string.Format(
                CultureInfo.CurrentCulture,
                Strings.Get("Devices_EmptyLoggedIn"),
                login.ServerHost ?? login.ServerUrl ?? string.Empty)
            : Strings.Get("Devices_EmptyNotLoggedIn");
    }
}
