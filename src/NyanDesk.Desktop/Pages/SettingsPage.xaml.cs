using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NyanDesk.Core.Servers;
using NyanDesk.Desktop.Services;
using NyanDesk.Ipc;

namespace NyanDesk.Desktop.Pages;

/// <summary>Settings page: server login, security and service status.</summary>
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
        UpdateAll();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed -= OnAppStateChanged;
    }

    private void OnAppStateChanged(object? sender, EventArgs e) => UpdateAll();

    private void UpdateAll()
    {
        ServiceStatusValue.Text = App.State.ServiceStatus switch
        {
            ServiceStatus.Available => Strings.Get("Status_Available"),
            ServiceStatus.Unavailable => Strings.Get("Status_Unavailable"),
            _ => Strings.Get("Status_Unknown"),
        };

        UpdateServer(App.State.ServerLogin);
    }

    private void UpdateServer(ServerLoginState? state)
    {
        if (state is not { IsLoggedIn: true })
        {
            ServerStatusValue.Text = Strings.Get("Status_NotLoggedIn");
            ServerHostValue.Text = "—";
            ServerKeyValue.Text = "—";
            ServerFingerprintValue.Text = "—";
            return;
        }

        ServerStatusValue.Text = Strings.Get("Status_LoggedIn");
        ServerHostValue.Text = state.ServerHost ?? state.ServerUrl ?? "—";
        ServerKeyValue.Text = state.KeyMasked ?? "—";
        ServerFingerprintValue.Text = state.KeyFingerprintHex ?? "—";
    }
}
