using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NyanDesk.Desktop.Services;
using NyanDesk.Ipc;

namespace NyanDesk.Desktop.Pages;

/// <summary>Settings page. Editing arrives with M3 security and M2 capture settings.</summary>
public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        PipeValue.Text = IpcConstants.ServicePipeName;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed += OnAppStateChanged;
        UpdateServiceStatus();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed -= OnAppStateChanged;
    }

    private void OnAppStateChanged(object? sender, EventArgs e) => UpdateServiceStatus();

    private void UpdateServiceStatus()
    {
        ServiceStatusValue.Text = App.State.ServiceStatus switch
        {
            ServiceStatus.Available => Strings.Get("Status_Available"),
            ServiceStatus.Unavailable => Strings.Get("Status_Unavailable"),
            _ => Strings.Get("Status_Unknown"),
        };
    }
}
