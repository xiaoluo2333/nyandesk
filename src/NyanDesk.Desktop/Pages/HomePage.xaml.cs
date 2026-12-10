using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Desktop.Services;
using Windows.ApplicationModel.DataTransfer;

namespace NyanDesk.Desktop.Pages;

/// <summary>Home page: device code, server-key login and service status.</summary>
public sealed partial class HomePage : Page
{
    private readonly DispatcherQueueTimer _feedbackTimer;
    private DeviceIdentityInfo? _identity;
    private bool _isLoading;
    private bool _isLoginBusy;

    public HomePage()
    {
        InitializeComponent();

        _feedbackTimer = DispatcherQueue.CreateTimer();
        _feedbackTimer.Interval = TimeSpan.FromSeconds(2);
        _feedbackTimer.IsRepeating = false;
        _feedbackTimer.Tick += (_, _) => CopyFeedback.Visibility = Visibility.Collapsed;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _feedbackTimer.Stop();
    }

    private async Task RefreshAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        ShowLoading();
        HideLoginError();
        try
        {
            DeviceIdentityInfo info = await App.IdentityClient.GetIdentityAsync();
            _identity = info;
            DeviceCodeText.Text = info.DeviceCodeDisplay;
            App.State.SetServiceStatus(ServiceStatus.Available);
            App.State.SetDeviceCodeDisplay(info.DeviceCodeDisplay);
            ServiceValueText.Text = Strings.Get("Status_Available");
            ShowIdentity();

            try
            {
                ServerLoginState state = await App.IdentityClient.GetServerLoginStateAsync();
                ApplyLoginState(state);
            }
            catch (ServiceLoginException)
            {
                ApplyLoginState(state: null);
                ShowLoginError(Strings.Get("Home_LoginStateError"));
            }
        }
        catch (ServiceUnavailableException)
        {
            _identity = null;
            App.State.SetServiceStatus(ServiceStatus.Unavailable);
            App.State.SetDeviceCodeDisplay(null);
            App.State.SetServerLogin(null);
            ServiceValueText.Text = Strings.Get("Status_Unavailable");
            ShowUnavailable();
            ApplyLoginState(state: null);
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void ShowLoading()
    {
        LoadingState.Visibility = Visibility.Visible;
        UnavailableState.Visibility = Visibility.Collapsed;
        IdentityState.Visibility = Visibility.Collapsed;
        LoginButton.IsEnabled = false;
    }

    private void ShowUnavailable()
    {
        LoadingState.Visibility = Visibility.Collapsed;
        UnavailableState.Visibility = Visibility.Visible;
        IdentityState.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Visible;
        LoggedInPanel.Visibility = Visibility.Collapsed;
        LoginButton.IsEnabled = false;
        ServerValueText.Text = Strings.Get("Status_Unknown");
    }

    private void ShowIdentity()
    {
        LoadingState.Visibility = Visibility.Collapsed;
        UnavailableState.Visibility = Visibility.Collapsed;
        IdentityState.Visibility = Visibility.Visible;
        LoginButton.IsEnabled = true;
    }

    private void ApplyLoginState(ServerLoginState? state)
    {
        App.State.SetServerLogin(state);

        if (state is { IsLoggedIn: true })
        {
            LoginPanel.Visibility = Visibility.Collapsed;
            LoggedInPanel.Visibility = Visibility.Visible;
            LoggedInServerValue.Text = state.ServerHost ?? state.ServerUrl ?? string.Empty;
            LoggedInKeyValue.Text = state.KeyMasked ?? string.Empty;
            LoggedInFingerprintValue.Text = state.KeyFingerprintHex ?? string.Empty;
            LoggedInAtValue.Text = state.LoggedInAtUtc is { } loggedInAt
                ? loggedInAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                : string.Empty;
            ServerValueText.Text = state.ServerHost ?? string.Empty;
            return;
        }

        LoginPanel.Visibility = Visibility.Visible;
        LoggedInPanel.Visibility = Visibility.Collapsed;
        LoggedInServerValue.Text = string.Empty;
        LoggedInKeyValue.Text = string.Empty;
        LoggedInFingerprintValue.Text = string.Empty;
        LoggedInAtValue.Text = string.Empty;
        ServerValueText.Text = Strings.Get("Status_NotLoggedIn");
        LoginButton.IsEnabled = App.State.ServiceStatus == ServiceStatus.Available && !_isLoginBusy;
    }

    private async void OnRetryClick(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (_identity is null)
        {
            return;
        }

        var package = new DataPackage();
        package.SetText(_identity.DeviceCodeDisplay);
        Clipboard.SetContent(package);
        Clipboard.Flush();

        CopyFeedback.Text = Strings.Get("Home_Copied");
        CopyFeedback.Visibility = Visibility.Visible;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private async void OnLoginClick(object sender, RoutedEventArgs e)
    {
        if (_isLoginBusy)
        {
            return;
        }

        HideLoginError();
        string serverUrl = ServerUrlBox.Text.Trim();
        string serverKey = ServerKeyBox.Password;

        if (ServerEndpoint.Validate(serverUrl, out _) != ServerEndpointError.None)
        {
            ShowLoginError(Strings.Get("Home_LoginInvalidUrl"));
            return;
        }

        if (ServerKeyPolicy.Validate(serverKey) != ServerKeyValidationError.None)
        {
            ShowLoginError(Strings.Get("Home_LoginInvalidKey"));
            return;
        }

        SetLoginBusy(true);
        try
        {
            ServerLoginState state = await App.IdentityClient.LoginAsync(serverUrl, serverKey);
            ServerKeyBox.Password = string.Empty;
            ApplyLoginState(state);
        }
        catch (ServiceLoginException ex)
        {
            ShowLoginError(MapLoginError(ex.Code));
        }
        catch (ServiceUnavailableException)
        {
            App.State.SetServiceStatus(ServiceStatus.Unavailable);
            ServiceValueText.Text = Strings.Get("Status_Unavailable");
            ShowLoginError(Strings.Get("Home_LoginServiceUnavailable"));
        }
        finally
        {
            SetLoginBusy(false);
        }
    }

    private async void OnLogoutClick(object sender, RoutedEventArgs e)
    {
        if (_isLoginBusy)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Strings.Get("Home_LogoutConfirmTitle"),
            Content = Strings.Get("Home_LogoutConfirmBody"),
            PrimaryButtonText = Strings.Get("Home_LogoutConfirmPrimary"),
            CloseButtonText = Strings.Get("Home_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        SetLoginBusy(true);
        try
        {
            ServerLoginState state = await App.IdentityClient.LogoutAsync();
            ApplyLoginState(state);
        }
        catch (ServiceLoginException ex)
        {
            ShowLoginError(MapLoginError(ex.Code));
        }
        catch (ServiceUnavailableException)
        {
            ShowLoginError(Strings.Get("Home_LoginServiceUnavailable"));
        }
        finally
        {
            SetLoginBusy(false);
        }
    }

    private void SetLoginBusy(bool busy)
    {
        _isLoginBusy = busy;
        LoginButton.IsEnabled = !busy && App.State.ServiceStatus == ServiceStatus.Available;
        LoginProgress.IsActive = busy;
        LoginProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        LogoutButton.IsEnabled = !busy;
    }

    private void ShowLoginError(string message)
    {
        LoginError.Text = message;
        LoginError.Visibility = Visibility.Visible;
    }

    private void HideLoginError()
    {
        LoginError.Text = string.Empty;
        LoginError.Visibility = Visibility.Collapsed;
    }

    private static string MapLoginError(string code) =>
        code switch
        {
            "server_url_invalid" => Strings.Get("Home_LoginInvalidUrl"),
            "server_key_invalid" => Strings.Get("Home_LoginInvalidKey"),
            "identity_unavailable" => Strings.Get("Home_LoginIdentityUnavailable"),
            _ => Strings.Get("Home_LoginFailed"),
        };
}
