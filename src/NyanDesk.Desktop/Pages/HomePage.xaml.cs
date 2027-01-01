using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Desktop.Services;
using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Windows;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace NyanDesk.Desktop.Pages;

/// <summary>Home page: device preview at the actual display resolution, device code and server-key login.</summary>
public sealed partial class HomePage : Page
{
    private readonly DispatcherQueueTimer _feedbackTimer;
    private readonly DeviceDisplayService _displayService = new();
    private DeviceIdentityInfo? _identity;
    private DeviceDisplayInfo _display = DeviceDisplayInfo.Unknown;
    private IReadOnlyList<DisplayMode> _modes = [];
    private DisplayMode? _selectedMode;
    private bool _isLoading;
    private bool _isLoginBusy;
    private bool _previewBusy;
    private bool _initializedPreview;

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
        if (!_initializedPreview)
        {
            _initializedPreview = true;
            InitializePreview();
        }

        await RefreshAsync();
        if (PreviewImage.Source is null && !_previewBusy)
        {
            await RefreshPreviewAsync();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _feedbackTimer.Stop();
    }

    private void InitializePreview()
    {
        _display = _displayService.Query();
        _modes = _display.Modes;
        DisplayInfoText.Text = _display is { Known: true, Current: { } current }
            ? $"当前 {current.Label} · 缩放 {_display.ScalePercent}%"
            : "分辨率未知";

        ResolutionBox.Items.Clear();
        if (!_display.Known)
        {
            ResolutionBox.IsEnabled = false;
            UpdatePreviewLayout();
            return;
        }

        int selectedIndex = 0;
        for (int index = 0; index < _modes.Count; index++)
        {
            DisplayMode mode = _modes[index];
            string suffix = _display.Current is { } currentMode && currentMode == mode ? "（当前）" : string.Empty;
            var item = new ComboBoxItem { Content = mode.Label + suffix, Tag = mode };
            ResolutionBox.Items.Add(item);
            if (mode == _display.Current)
            {
                selectedIndex = index;
            }
        }

        if (App.Environment.DebugResolution is { } debugResolution)
        {
            for (int index = 0; index < _modes.Count; index++)
            {
                if (_modes[index].Width == debugResolution.Width && _modes[index].Height == debugResolution.Height)
                {
                    selectedIndex = index;
                    break;
                }
            }
        }

        if (_modes.Count > 0)
        {
            ResolutionBox.SelectedIndex = selectedIndex;
            _selectedMode = _modes[selectedIndex];
        }

        UpdatePreviewLayout();
    }

    private void OnResolutionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResolutionBox.SelectedItem is ComboBoxItem { Tag: DisplayMode mode })
        {
            _selectedMode = mode;
            UpdatePreviewLayout();
        }
    }

    private void UpdatePreviewLayout()
    {
        double aspect = _selectedMode?.AspectRatio ?? 0;
        if (aspect <= 0)
        {
            PreviewFrame.Width = 480;
            PreviewFrame.Height = 300;
            return;
        }

        const double maxHeight = 320;
        const double maxWidth = 760;
        double height = maxHeight;
        double width = height * aspect;
        if (width > maxWidth)
        {
            width = maxWidth;
            height = width / aspect;
        }

        PreviewFrame.Width = width;
        PreviewFrame.Height = height;
    }

    private async void OnPreviewRefreshClick(object sender, RoutedEventArgs e)
    {
        await RefreshPreviewAsync();
    }

    private async Task RefreshPreviewAsync()
    {
        if (_previewBusy)
        {
            return;
        }

        _previewBusy = true;
        PreviewRefreshButton.IsEnabled = false;
        PreviewStatusText.Text = "采集中…";
        try
        {
            bool headlessEnabled = CaptureSourceCatalog.IsHeadlessEnabled(
                Environment.GetEnvironmentVariable(CaptureSourceCatalog.HeadlessEnvironmentVariable));
            IReadOnlyList<ICaptureSource> sources = WindowsKernelCatalog.CreateCaptureSources(headlessEnabled);
            CaptureSelection selection = CaptureSourceSelector.Select(sources);
            CaptureProbeResult? selectedProbe = selection.Selected;
            ICaptureSource? selectedSource = selectedProbe is null
                ? null
                : sources.FirstOrDefault(source =>
                    string.Equals(source.Id, selectedProbe.SourceId, StringComparison.Ordinal));
            if (selectedProbe is null || selectedSource is null)
            {
                PreviewPlaceholder.Text = selection.StatusDetail ?? selection.StatusLabel;
                PreviewPlaceholder.Visibility = Visibility.Visible;
                PreviewStatusText.Text = selection.StatusLabel;
                FileLog.Warn("预览不可用：" + selection.StatusLabel);
                return;
            }

            CaptureFrameResult result = selectedSource.CaptureFrame(0);
            if (!result.Success || result.Frame is null)
            {
                string reason = CaptureReasonText.Describe(result.Reason);
                string detail = string.IsNullOrWhiteSpace(result.Detail) ? reason : $"{reason}：{result.Detail}";
                PreviewPlaceholder.Text = $"{selectedProbe.Label}：{detail}";
                PreviewPlaceholder.Visibility = Visibility.Visible;
                PreviewImage.Source = null;
                PreviewStatusText.Text = reason;
                FileLog.Warn($"预览失败：{selectedProbe.SourceId} {reason} {result.Detail}");
                return;
            }

            CapturedFrame frame = result.Frame;
            PreviewImage.Source = await CreateImageAsync(frame);
            PreviewPlaceholder.Visibility = Visibility.Collapsed;
            PreviewStatusText.Text = $"{selectedProbe.Label} · {frame.Width} × {frame.Height}";
            FileLog.Info($"已获取桌面预览：{selectedProbe.SourceId} {frame.Width}x{frame.Height} bytes={frame.Pixels.Length}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            PreviewPlaceholder.Text = "采集失败：" + ex.GetType().Name;
            PreviewPlaceholder.Visibility = Visibility.Visible;
            PreviewStatusText.Text = "采集失败";
            FileLog.Warn($"预览异常：{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _previewBusy = false;
            PreviewRefreshButton.IsEnabled = true;
        }
    }

    private static async Task<BitmapImage> CreateImageAsync(CapturedFrame frame)
    {
        int width = frame.Width;
        int height = frame.Height;
        int rowBytes = width * 4;
        byte[] pixels = frame.Pixels.ToArray();
        if (frame.Stride != rowBytes)
        {
            byte[] packed = new byte[rowBytes * height];
            for (int row = 0; row < height; row++)
            {
                System.Buffer.BlockCopy(pixels, row * frame.Stride, packed, row * rowBytes, rowBytes);
            }

            pixels = packed;
        }

        IBuffer buffer = CryptographicBuffer.CreateFromByteArray(pixels);
        using var softwareBitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        softwareBitmap.CopyFromBuffer(buffer);
        using var stream = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(softwareBitmap);
        await encoder.FlushAsync();
        stream.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        return image;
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
            App.SessionServerKey = serverKey;
            ServerKeyBox.Password = string.Empty;
            ApplyLoginState(state);
            FileLog.Info("服务器密钥登录已保存。");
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
            App.SessionServerKey = null;
            ApplyLoginState(state);
            FileLog.Info("已退出服务器登录。");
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
