using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using NyanDesk.Core.Devices;
using NyanDesk.Desktop.Services;
using Windows.ApplicationModel.DataTransfer;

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

        string? tempPath = null;
        try
        {
            byte[] publicKey = Convert.FromBase64String(_identity.PublicKeyBase64);
            DeviceQrPayload payload = DeviceQrPayload.FromPublicIdentity(
                DeviceCode.FromValue(_identity.DeviceCodeValue),
                publicKey);
            byte[] png = QrCodeService.CreatePng(payload.ToUriString());
            if (png.Length < 8 || png[0] != 0x89 || png[1] != 0x50)
            {
                throw new InvalidDataException("Generated QR image is not a PNG.");
            }

            tempPath = Path.Combine(
                Path.GetTempPath(),
                "nyandesk-qr-" + Guid.NewGuid().ToString("N") + ".png");
            await File.WriteAllBytesAsync(tempPath, png);

            var image = new BitmapImage(new Uri(tempPath));
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(new Image
            {
                Source = image,
                Width = 260,
                Height = 260,
                Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
            });
            content.Children.Add(new TextBlock
            {
                Text = Strings.Get("Home_QrHint"),
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.7,
            });

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Strings.Get("Home_QrTitle"),
                Content = content,
                CloseButtonText = Strings.Get("Home_Close"),
                DefaultButton = ContentDialogButton.Close,
            };

            await dialog.ShowAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.LogDiagnostic("qr", ex);
            try
            {
                var errorDialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = Strings.Get("Home_QrTitle"),
                    Content = Strings.Get("Home_QrError"),
                    CloseButtonText = Strings.Get("Home_Close"),
                    DefaultButton = ContentDialogButton.Close,
                };
                await errorDialog.ShowAsync();
            }
            catch (Exception dialogException) when (dialogException is not OutOfMemoryException)
            {
                App.LogDiagnostic("qr.dialog", dialogException);
            }
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
