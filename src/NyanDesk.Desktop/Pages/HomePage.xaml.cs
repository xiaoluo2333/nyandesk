using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using NyanDesk.Core.Devices;
using NyanDesk.Desktop.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace NyanDesk.Desktop.Pages;

/// <summary>Home page: device code, QR, service status and connection entry points.</summary>
public sealed partial class HomePage : Page
{
    private readonly DispatcherQueueTimer _feedbackTimer;
    private DeviceIdentityInfo? _identity;
    private bool _isLoading;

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

    /// <summary>Applies a device code forwarded from protocol activation.</summary>
    public void ConsumePendingCode()
    {
        string? code = App.State.PendingConnectCode;
        if (code is null)
        {
            return;
        }

        ConnectCodeBox.Text = DeviceCode.TryParse(code, out DeviceCode parsed)
            ? parsed.ToDisplayString()
            : code;
        App.State.ClearPendingConnectCode();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed += OnAppStateChanged;
        ConsumePendingCode();
        await RefreshIdentityAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed -= OnAppStateChanged;
        _feedbackTimer.Stop();
    }

    private void OnAppStateChanged(object? sender, EventArgs e)
    {
        if (App.State.PendingConnectCode is not null)
        {
            ConsumePendingCode();
        }
    }

    private async Task RefreshIdentityAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        ShowLoading();
        try
        {
            DeviceIdentityInfo info = await App.IdentityClient.GetIdentityAsync();
            _identity = info;
            DeviceCodeText.Text = info.DeviceCodeDisplay;
            App.State.SetServiceStatus(ServiceStatus.Available);
            App.State.SetDeviceCodeDisplay(info.DeviceCodeDisplay);
            ServiceValueText.Text = Strings.Get("Status_Available");
            ShowIdentity();
        }
        catch (ServiceUnavailableException)
        {
            _identity = null;
            App.State.SetServiceStatus(ServiceStatus.Unavailable);
            App.State.SetDeviceCodeDisplay(null);
            ServiceValueText.Text = Strings.Get("Status_Unavailable");
            ShowUnavailable();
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
    }

    private void ShowUnavailable()
    {
        LoadingState.Visibility = Visibility.Collapsed;
        UnavailableState.Visibility = Visibility.Visible;
        IdentityState.Visibility = Visibility.Collapsed;
    }

    private void ShowIdentity()
    {
        LoadingState.Visibility = Visibility.Collapsed;
        UnavailableState.Visibility = Visibility.Collapsed;
        IdentityState.Visibility = Visibility.Visible;
    }

    private async void OnRetryClick(object sender, RoutedEventArgs e)
    {
        await RefreshIdentityAsync();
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

    private async void OnQrClick(object sender, RoutedEventArgs e)
    {
        if (_identity is null)
        {
            return;
        }

        byte[] publicKey = Convert.FromBase64String(_identity.PublicKeyBase64);
        DeviceQrPayload payload = DeviceQrPayload.FromPublicIdentity(
            DeviceCode.FromValue(_identity.DeviceCodeValue),
            publicKey);
        byte[] png = QrCodeService.CreatePng(payload.ToUriString());

        var image = new BitmapImage();
        using var stream = new InMemoryRandomAccessStream();
        using (Stream output = stream.AsStreamForWrite())
        {
            await output.WriteAsync(png);
            await output.FlushAsync();
        }

        stream.Seek(0);
        await image.SetSourceAsync(stream);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Strings.Get("Home_QrTitle"),
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new Image
                    {
                        Source = image,
                        Width = 260,
                        Height = 260,
                        Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
                    },
                    new TextBlock
                    {
                        Text = Strings.Get("Home_QrHint"),
                        TextWrapping = TextWrapping.Wrap,
                        Style = (Style)Application.Current.Resources["CaptionTextStyle"],
                    },
                },
            },
            CloseButtonText = Strings.Get("Home_Close"),
            DefaultButton = ContentDialogButton.Close,
        };

        await dialog.ShowAsync();
    }
}
