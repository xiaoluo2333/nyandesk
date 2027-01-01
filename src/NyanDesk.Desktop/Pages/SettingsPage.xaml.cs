using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NyanDesk.Core.Certificates;
using NyanDesk.Core.Servers;
using NyanDesk.Desktop.Services;
using NyanDesk.Ipc;
using NyanDesk.Kernel.Capture;
using NyanDesk.Kernel.Drivers;
using NyanDesk.Kernel.Input;
using NyanDesk.Kernel.Windows;

namespace NyanDesk.Desktop.Pages;

/// <summary>
/// Settings page with three tabs: connection/certificates, on-disk log viewer and
/// diagnostics. The certificate card covers the private CA client trust store,
/// real TLS probing, server certificate track selection (self-signed / public IP /
/// public domain), public certificate import validation and the port-80 policy.
/// </summary>
public sealed partial class SettingsPage : Page
{
    private ClientCertificateStore? _certificateStore;
    private CertificateProbeService? _probeService;
    private readonly DispatcherQueueTimer _logTimer;
    private bool _updatingServerTls;
    private bool _updatingAppearance;
    private bool _logPaused;
    private bool _logsInitialized;
    private long _lastLogLength = -1;
    private string _activeTab = "connection";
    private ServerTlsStatusDto? _serverTlsStatus;

    public SettingsPage()
    {
        InitializeComponent();
        PipeValue.Text = ResolvePipeName();
        _logTimer = DispatcherQueue.CreateTimer();
        _logTimer.Interval = TimeSpan.FromSeconds(1);
        _logTimer.IsRepeating = true;
        _logTimer.Tick += (_, _) =>
        {
            if (_activeTab == "logs" && !_logPaused)
            {
                RefreshLogs();
            }
        };

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string tab && tab is "connection" or "logs" or "diagnostics")
        {
            _activeTab = tab;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed += OnAppStateChanged;
        ActualThemeChanged += OnPageActualThemeChanged;
        if (App.Shell is { } shell)
        {
            shell.AppearanceChanged += OnShellAppearanceChanged;
        }

        DebugBadge.Visibility = App.Environment.IsDebug || App.Environment.HasDebugCli
            ? Visibility.Visible
            : Visibility.Collapsed;
        LogDebugBadge.Visibility = App.Environment.HasDebugCli ? Visibility.Visible : Visibility.Collapsed;
        InitializeLogLevels();
        InitializeAppearance();
        UpdateAll();
        SelectTab(_activeTab);
        _ = RefreshCertificateAsync();
        _ = RefreshServerTlsAsync(showNotLoggedIn: false);
        InitializeDiagnostics();
        RefreshLogs();
        _logTimer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.State.Changed -= OnAppStateChanged;
        ActualThemeChanged -= OnPageActualThemeChanged;
        if (App.Shell is { } shell)
        {
            shell.AppearanceChanged -= OnShellAppearanceChanged;
        }

        _logTimer.Stop();
    }

    private void OnPageActualThemeChanged(FrameworkElement sender, object args)
    {
        UpdateTabVisuals();
        UpdateAppearanceStatus(saved: true);
    }

    private void OnAppStateChanged(object? sender, EventArgs e) => UpdateAll();

    private static string ResolvePipeName()
    {
        string? configured = Environment.GetEnvironmentVariable("NYANDESK_IPC_PIPE");
        return string.IsNullOrWhiteSpace(configured) ? IpcConstants.ServicePipeName : configured.Trim();
    }

    private static string ResolveCertificateDataDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable("NYANDESK_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "NyanDesk");
    }

    private ClientCertificateStore GetCertificateStore() =>
        _certificateStore ??= new ClientCertificateStore(ResolveCertificateDataDirectory());

    private CertificateProbeService GetProbeService() =>
        _probeService ??= new CertificateProbeService(ResolveCertificateDataDirectory());

    private void UpdateAll()
    {
        ServiceStatusValue.Text = App.State.ServiceStatus switch
        {
            ServiceStatus.Available => Strings.Get("Status_Available"),
            ServiceStatus.Unavailable => Strings.Get("Status_Unavailable"),
            _ => Strings.Get("Status_Unknown"),
        };
        DiagDeviceCode.Text = App.State.DeviceCodeDisplay ?? "—";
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
        if (string.IsNullOrWhiteSpace(TlsServerUrlBox.Text) && state.ServerUrl is { } url)
        {
            TlsServerUrlBox.Text = url;
        }

        if (string.IsNullOrWhiteSpace(CertProbeUrlBox.Text) && state.ServerUrl is { } probeUrl)
        {
            CertProbeUrlBox.Text = probeUrl;
        }
    }

    /* ------------------------------------------------------------------ tabs */

    private void OnConnectionTabClick(object sender, RoutedEventArgs e) => SelectTab("connection");

    private void OnLogsTabClick(object sender, RoutedEventArgs e) => SelectTab("logs");

    private void OnDiagnosticsTabClick(object sender, RoutedEventArgs e) => SelectTab("diagnostics");

    private void SelectTab(string tab)
    {
        _activeTab = tab;
        ConnectionPanel.Visibility = tab == "connection" ? Visibility.Visible : Visibility.Collapsed;
        LogsPanel.Visibility = tab == "logs" ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPanel.Visibility = tab == "diagnostics" ? Visibility.Visible : Visibility.Collapsed;
        UpdateTabVisuals();
        if (tab == "logs")
        {
            RefreshLogs();
        }
        else if (tab == "diagnostics")
        {
            InitializeDiagnostics();
        }
        else
        {
            _ = RefreshServerTlsAsync(showNotLoggedIn: false);
        }
    }

    private void UpdateTabVisuals()
    {
        ElementTheme theme = ActualTheme;
        Brush accent = Skin.Brush("AccentBrush", theme);
        Brush normal = Skin.Brush("TextSoftBrush", theme);
        ApplyTabVisual(ConnectionTabButton, "connection", accent, normal);
        ApplyTabVisual(LogsTabButton, "logs", accent, normal);
        ApplyTabVisual(DiagnosticsTabButton, "diagnostics", accent, normal);
    }

    private void ApplyTabVisual(Button button, string tab, Brush accent, Brush normal)
    {
        bool active = string.Equals(_activeTab, tab, StringComparison.Ordinal);
        button.Foreground = active ? accent : normal;
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /* ------------------------------------------------------------------ client certificate card */

    private async Task RefreshCertificateAsync()
    {
        try
        {
            ClientCertificateState state = GetCertificateStore().GetState();
            if (state.TrustedAuthority is { } authority)
            {
                CertStatusValue.Text = "已导入服务器 CA";
                CertFingerprintValue.Text = CertificateInspection.FormatFingerprint(authority.Sha256Fingerprint);
                CertPathValue.Text = state.TrustStorePath;
                CertTrustGuideText.Text =
                    $"私有 CA 指纹：{CertificateInspection.FormatFingerprint(authority.Sha256Fingerprint)}。" +
                    "将导出的 CA 安装到系统受信任根（Windows：LocalMachine\\Root 或 CurrentUser\\Root），" +
                    "或在首次访问时手动信任一次。";
            }
            else if (state.GeneratedBundle is { } bundle)
            {
                CertStatusValue.Text = "未导入 CA；已生成本地证书包";
                CertFingerprintValue.Text = CertificateInspection.FormatFingerprint(bundle.Authority.Sha256Fingerprint);
                CertPathValue.Text = state.GeneratedDirectory;
                CertTrustGuideText.Text =
                    $"本地生成 CA 指纹：{CertificateInspection.FormatFingerprint(bundle.Authority.Sha256Fingerprint)}。" +
                    "导出 CA 后安装到系统受信任根，或在首次访问时手动信任一次。";
            }
            else
            {
                CertStatusValue.Text = "未导入 CA";
                CertFingerprintValue.Text = "—";
                CertPathValue.Text = state.GeneratedDirectory;
                CertTrustGuideText.Text = "导入服务器 CA 或生成本地 CA 后，可导出 CA 并安装到系统受信任根。";
            }
        }
        catch (Exception ex) when (ex is CertificateException or IOException or UnauthorizedAccessException)
        {
            ShowCertMessage(ex.Message, isError: true);
        }

        await Task.CompletedTask;
    }

    private async void OnCertGenerateClick(object sender, RoutedEventArgs e)
    {
        CertGenerateButton.IsEnabled = false;
        try
        {
            string? hostname = CertHostBox.Text.Trim();
            var options = new CertificateGenerationOptions
            {
                HostNames = string.IsNullOrWhiteSpace(hostname) ? [] : [hostname],
                IncludeLocalAddresses = true,
            };
            await GetCertificateStore().GenerateAsync(options);
            await RefreshCertificateAsync();
            ShowCertMessage("已生成本地 CA 与服务器证书（私钥 0600/受限 ACL）。", isError: false);
            FileLog.Info("已生成本地证书包。");
        }
        catch (Exception ex) when (ex is CertificateException or IOException or UnauthorizedAccessException)
        {
            ShowCertMessage(ex.Message, isError: true);
        }
        finally
        {
            CertGenerateButton.IsEnabled = true;
        }
    }

    private async void OnCertImportClick(object sender, RoutedEventArgs e)
    {
        string path = CertImportPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowCertMessage("请输入 PEM 或 PFX 证书文件路径。", isError: true);
            return;
        }

        CertImportButton.IsEnabled = false;
        string password = CertImportPasswordBox.Password;
        try
        {
            byte[] data = await File.ReadAllBytesAsync(path);
            string fileName = Path.GetFileName(path);
            TrustImportResult result = await GetCertificateStore().ImportAsync(
                data,
                fileName,
                string.IsNullOrEmpty(password) ? null : password);
            await RefreshCertificateAsync();
            ShowCertMessage(
                result.Replaced
                    ? $"已替换信任根（新 CA 指纹 {CertificateInspection.FormatFingerprint(result.Authority.Sha256Fingerprint)}）。"
                    : "已导入服务器 CA。",
                isError: false);
            FileLog.Info("已导入客户端信任根。");
        }
        catch (CertificateException ex)
        {
            ShowCertMessage(ex.Message, isError: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowCertMessage("读取证书文件失败：" + ex.Message, isError: true);
        }
        finally
        {
            CertImportPasswordBox.Password = string.Empty;
            CertImportButton.IsEnabled = true;
        }
    }

    private async void OnCertViewClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshCertificateAsync();
            ShowCertMessage("已刷新本地 CA 指纹。", isError: false);
        }
        catch (Exception ex) when (ex is CertificateException or IOException or UnauthorizedAccessException)
        {
            ShowCertMessage(ex.Message, isError: true);
        }
    }

    private async void OnCertExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            TrustedCertificateExport export = await GetCertificateStore().ExportAuthorityAsync();
            CertPathValue.Text = export.Path;
            ShowCertMessage("CA 已导出：" + export.Path, isError: false);
            FileLog.Info("已导出 CA 证书。");
        }
        catch (CertificateException ex)
        {
            ShowCertMessage(ex.Message, isError: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowCertMessage("导出 CA 失败：" + ex.Message, isError: true);
        }
    }

    private async void OnCertTrustClick(object sender, RoutedEventArgs e)
    {
        CertTrustButton.IsEnabled = false;
        try
        {
            ClientCertificateStore store = GetCertificateStore();
            TrustedCertificateExport export = await store.ExportAuthorityAsync();
            SystemTrustResult result = await SystemTrustInstaller.InstallAsync(
                export.Pem,
                export.Fingerprint,
                export.Path);
            string message = result.Message ?? (result.Installed ? "已安装系统信任根。" : "安装失败。");
            if (!result.Installed && result.Commands.Count > 0)
            {
                message += Environment.NewLine + string.Join(Environment.NewLine, result.Commands);
            }

            string presence = DescribeWindowsStorePresence(export.Pem, result.Scope);
            CertTrustResultText.Text = message + (presence.Length > 0 ? Environment.NewLine + presence : string.Empty);
            ShowCertMessage(message, isError: !result.Installed);
            FileLog.Info(
                $"安装系统信任根：installed={result.Installed} scope={result.Scope} method={result.Method ?? "none"}");
        }
        catch (CertificateException ex)
        {
            ShowCertMessage(ex.Message, isError: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowCertMessage("安装系统信任根失败：" + ex.Message, isError: true);
        }
        finally
        {
            CertTrustButton.IsEnabled = true;
        }
    }

    private static string DescribeWindowsStorePresence(string pem, string scope)
    {
        if (!OperatingSystem.IsWindows())
        {
            return string.Empty;
        }

        try
        {
            using X509Certificate2 certificate = CertificateLoader.LoadSingleCertificate(pem);
            string currentUser = CheckStore(certificate.Thumbprint, StoreLocation.CurrentUser);
            string localMachine = CheckStore(certificate.Thumbprint, StoreLocation.LocalMachine);
            return $"存储枚举：LocalMachine\\Root={localMachine}；CurrentUser\\Root={currentUser}（范围：{scope}）";
        }
        catch (Exception ex) when (ex is CertificateException or System.Security.Cryptography.CryptographicException)
        {
            return string.Empty;
        }
    }

    private static string CheckStore(string thumbprint, StoreLocation location)
    {
        try
        {
            using var store = new X509Store(StoreName.Root, location);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            bool found = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false).Count > 0;
            return found ? "已找到" : "未找到";
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or UnauthorizedAccessException)
        {
            return "不可读取";
        }
    }

    private async void OnCertProbeClick(object sender, RoutedEventArgs e)
    {
        string url = CertProbeUrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            ShowCertMessage("请输入服务器 HTTPS 地址。", isError: true);
            return;
        }

        CertProbeButton.IsEnabled = false;
        CertProbeResultText.Text = "探测中…";
        try
        {
            CertificateProbeOutcome outcome = await GetProbeService().ProbeAsync(url);
            if (outcome.Reachable)
            {
                string sans = FormatSans(outcome.DnsNames, outcome.IpAddresses);
                string expiry = outcome.NotAfterUtc is { } notAfter
                    ? notAfter.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                    : "—";
                CertProbeResultText.Text = string.Join(
                    Environment.NewLine,
                    $"服务器证书指纹：{CertificateInspection.FormatFingerprint(outcome.ServerFingerprint ?? string.Empty)}",
                    $"CA 指纹：{CertificateInspection.FormatFingerprint(outcome.ServerCaFingerprint ?? string.Empty)}",
                    $"与已导入 CA 匹配：{(outcome.CaMatches ? "是" : "否")}",
                    $"SAN：{sans}",
                    $"有效期至：{expiry}");
                FileLog.Info($"服务器证书探测成功：{url} caMatches={outcome.CaMatches}");
            }
            else
            {
                var builder = new StringBuilder();
                builder.Append("探测失败：").Append(outcome.Error ?? "未知原因");
                if (!string.IsNullOrEmpty(outcome.PresentedFingerprint))
                {
                    builder.AppendLine();
                    builder.Append("服务器呈现证书指纹：")
                        .Append(CertificateInspection.FormatFingerprint(outcome.PresentedFingerprint));
                }

                CertProbeResultText.Text = builder.ToString();
                FileLog.Warn($"服务器证书探测失败：{outcome.Error}");
            }
        }
        catch (Exception ex) when (ex is CertificateException or IOException or UnauthorizedAccessException)
        {
            CertProbeResultText.Text = "探测失败：" + ex.Message;
        }
        finally
        {
            CertProbeButton.IsEnabled = true;
        }
    }

    private void ShowCertMessage(string message, bool isError)
    {
        CertMessage.Text = isError ? "错误：" + message : message;
        CertMessage.Visibility = Visibility.Visible;
    }

    /* ------------------------------------------------------------------ server TLS settings */

    private async void OnTlsLoadClick(object sender, RoutedEventArgs e)
    {
        string url = TlsServerUrlBox.Text.Trim();
        string key = TlsServerKeyBox.Password;
        if (string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(App.SessionServerKey))
        {
            key = App.SessionServerKey;
        }

        if (ServerEndpoint.Validate(url, out _) != ServerEndpointError.None)
        {
            ShowServerTlsMessage("服务器地址无效。", isError: true);
            return;
        }

        if (ServerKeyPolicy.Validate(key) != ServerKeyValidationError.None)
        {
            ShowServerTlsMessage("请输入有效的服务器密钥。", isError: true);
            return;
        }

        TlsLoadButton.IsEnabled = false;
        try
        {
            ServerLoginState state = await App.IdentityClient.LoginAsync(url, key);
            App.SessionServerKey = key;
            App.State.SetServerLogin(state);
            TlsServerKeyBox.Password = string.Empty;
            if (string.IsNullOrWhiteSpace(CertProbeUrlBox.Text))
            {
                CertProbeUrlBox.Text = state.ServerUrl ?? url;
            }

            await RefreshServerTlsAsync(showNotLoggedIn: true);
            FileLog.Info("服务器证书设置已加载。");
        }
        catch (ServiceLoginException ex)
        {
            ShowServerTlsMessage("登录失败：" + ex.Message, isError: true);
        }
        catch (ServiceUnavailableException)
        {
            ShowServerTlsMessage("本地服务不可用。", isError: true);
        }
        finally
        {
            TlsLoadButton.IsEnabled = true;
        }
    }

    private async Task RefreshServerTlsAsync(bool showNotLoggedIn)
    {
        try
        {
            ServerTlsResultPayload result = await App.IdentityClient.ServerTlsAsync(
                new ServerTlsRequestPayload("status"));
            if (result.Success)
            {
                ServerTlsStatusDto? status = ServerTlsJson.ParseStatus(result.Body);
                if (status is not null)
                {
                    ApplyServerTlsStatus(status);
                    return;
                }

                ShowServerTlsMessage("服务器返回的 TLS 状态无法解析。", isError: true);
                return;
            }

            if (result.ErrorCode == "not_logged_in")
            {
                if (showNotLoggedIn)
                {
                    ShowServerTlsMessage(result.ErrorMessage ?? "请先登录服务器。", isError: true);
                }

                return;
            }

            ShowServerTlsMessage(result.ErrorMessage ?? "读取服务器证书设置失败。", isError: true);
        }
        catch (ServiceLoginException ex)
        {
            if (showNotLoggedIn)
            {
                ShowServerTlsMessage(ex.Message, isError: true);
            }
        }
        catch (ServiceUnavailableException)
        {
            if (showNotLoggedIn)
            {
                ShowServerTlsMessage("本地服务不可用。", isError: true);
            }
        }
    }

    private void ApplyServerTlsStatus(ServerTlsStatusDto status)
    {
        _serverTlsStatus = status;
        _updatingServerTls = true;
        try
        {
            CertModeSelfSigned.IsChecked = status.Mode == "self_signed";
            CertModePublicIp.IsChecked = status.Mode == "public_ip";
            CertModePublicDomain.IsChecked = status.Mode == "public_domain";
            Port80Redirect.IsChecked = status.Port80Policy == "redirect";
            Port80Off.IsChecked = status.Port80Policy == "off";
        }
        finally
        {
            _updatingServerTls = false;
        }

        ServerTlsHostText.Text = string.IsNullOrWhiteSpace(status.CurrentHost) ? "—" : status.CurrentHost;
        if (status.Certificate is { } certificate)
        {
            ServerCertFingerprintText.Text = CertificateInspection.FormatFingerprint(certificate.ServerFingerprint);
            ServerCertIssuerText.Text = certificate.ServerIssuer;
            ServerCertSanText.Text = FormatSans(certificate.DnsNames, certificate.IpAddresses);
            ServerCertChainText.Text = DescribeChainTrust(status, certificate);
            ServerCertExpiryText.Text = certificate.NotAfterUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
        else
        {
            ServerCertFingerprintText.Text = "—";
            ServerCertIssuerText.Text = "—";
            ServerCertSanText.Text = "—";
            ServerCertChainText.Text = "—";
            ServerCertExpiryText.Text = "—";
        }

        Port80HintText.Text = status.Port80Policy == "off"
            ? status.Port80Listening ? "80 端口已关闭，重启后不再监听。" : "未监听 80 端口。"
            : status.Port80Listening ? "80 端口仅返回 301 跳转到 HTTPS，不处理业务请求。" : "80 端口未监听，重启后生效。";

        PublicImportPanel.Visibility = status.Mode == "self_signed" ? Visibility.Collapsed : Visibility.Visible;
        if (status.Mode != "self_signed")
        {
            PublicImportHint.Text = status.Mode == "public_ip"
                ? "Let's Encrypt 不为 IP 签发证书，仅支持导入与校验。"
                : "仅支持导入与校验；ACME 自动签发未实现。";
        }

        if (!string.IsNullOrEmpty(status.LastError))
        {
            ShowServerTlsMessage(status.LastError, isError: true);
        }
        else
        {
            ServerTlsMessage.Text = string.Empty;
            ServerTlsMessage.Visibility = Visibility.Collapsed;
        }
    }

    private static string DescribeChainTrust(ServerTlsStatusDto status, ServerTlsCertificateDto certificate)
    {
        if (status.Mode == "self_signed")
        {
            return "自签私有 CA";
        }

        int levels = certificate.ChainFingerprints.Count;
        if (!certificate.ChainComplete || levels == 0)
        {
            return "证书链不完整";
        }

        return certificate.RootTrustedByOs
            ? $"{levels} 级 · 系统信任根"
            : $"{levels} 级 · 含根证书（系统未信任）";
    }

    private void OnServerCertModeChecked(object sender, RoutedEventArgs e)
    {
        if (_updatingServerTls || sender is not RadioButton { IsChecked: true } radio)
        {
            return;
        }

        if (ReferenceEquals(radio, CertModeSelfSigned))
        {
            _ = ExecuteServerTlsAsync(new ServerTlsRequestPayload("mode", Mode: "self_signed"), "已切换为自签证书。");
            PublicImportPanel.Visibility = Visibility.Collapsed;
            return;
        }

        bool isIp = ReferenceEquals(radio, CertModePublicIp);
        PublicImportPanel.Visibility = Visibility.Visible;
        PublicImportHint.Text = isIp
            ? "Let's Encrypt 不为 IP 签发证书，仅支持导入与校验。"
            : "仅支持导入与校验；ACME 自动签发未实现。";
        ShowServerTlsMessage("选择公开证书后，请在下方导入证书链与私钥（或 PFX）。", isError: false);
    }

    private async void OnPublicCertImportClick(object sender, RoutedEventArgs e)
    {
        string certPath = PublicCertPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(certPath))
        {
            ShowPublicImportMessage("请填写证书链文件路径。", isError: true);
            return;
        }

        string mode = CertModePublicIp.IsChecked == true ? "public_ip" : "public_domain";
        PublicImportButton.IsEnabled = false;
        string password = PublicPfxPasswordBox.Password;
        try
        {
            byte[] certBytes = await File.ReadAllBytesAsync(certPath);
            string? keyBase64 = null;
            string? keyName = null;
            string keyPath = PublicKeyPathBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(keyPath))
            {
                keyBase64 = Convert.ToBase64String(await File.ReadAllBytesAsync(keyPath));
                keyName = Path.GetFileName(keyPath);
            }

            var request = new ServerTlsRequestPayload(
                "import",
                Mode: mode,
                FileName: Path.GetFileName(certPath),
                ContentBase64: Convert.ToBase64String(certBytes),
                PrivateKeyFileName: keyName,
                PrivateKeyContentBase64: keyBase64,
                Password: string.IsNullOrEmpty(password) ? null : password);
            ServerTlsResultPayload result = await App.IdentityClient.ServerTlsAsync(request);
            if (result.Success)
            {
                ServerTlsActionResultDto? action = ServerTlsJson.ParseActionResult(result.Body);
                if (action is not null)
                {
                    ApplyServerTlsStatus(action.Status);
                    ShowPublicImportMessage(action.Message, isError: false);
                    ShowServerTlsMessage(action.Message, isError: false);
                    FileLog.Info($"公开证书导入成功：mode={action.Status.Mode} reloaded={action.Reloaded}");
                }
                else
                {
                    ShowPublicImportMessage("服务器返回结果无法解析。", isError: true);
                }
            }
            else
            {
                string message = result.ErrorMessage ?? "公开证书导入失败。";
                ShowPublicImportMessage(message, isError: true);
                ShowServerTlsMessage(message, isError: true);
                FileLog.Warn("公开证书导入被拒绝：" + message);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowPublicImportMessage("读取证书文件失败：" + ex.Message, isError: true);
        }
        catch (ServiceLoginException ex)
        {
            ShowPublicImportMessage(ex.Message, isError: true);
        }
        catch (ServiceUnavailableException)
        {
            ShowPublicImportMessage("本地服务不可用。", isError: true);
        }
        finally
        {
            PublicPfxPasswordBox.Password = string.Empty;
            PublicImportButton.IsEnabled = true;
        }
    }

    private void OnPort80PolicyChecked(object sender, RoutedEventArgs e)
    {
        if (_updatingServerTls || sender is not RadioButton { IsChecked: true } radio)
        {
            return;
        }

        string policy = ReferenceEquals(radio, Port80Off) ? "off" : "redirect";
        _ = ExecuteServerTlsAsync(new ServerTlsRequestPayload("port80", Policy: policy), null);
    }

    private async Task ExecuteServerTlsAsync(ServerTlsRequestPayload request, string? successMessage)
    {
        try
        {
            ServerTlsResultPayload result = await App.IdentityClient.ServerTlsAsync(request);
            if (!result.Success)
            {
                ShowServerTlsMessage(result.ErrorMessage ?? "操作失败。", isError: true);
                _ = RefreshServerTlsAsync(showNotLoggedIn: false);
                return;
            }

            ServerTlsActionResultDto? action = ServerTlsJson.ParseActionResult(result.Body);
            if (action?.Status is not null)
            {
                ApplyServerTlsStatus(action.Status);
                ShowServerTlsMessage(action.Message ?? successMessage ?? "已更新。", isError: false);
            }
            else
            {
                ServerTlsStatusDto? status = ServerTlsJson.ParseStatus(result.Body);
                if (status is not null)
                {
                    ApplyServerTlsStatus(status);
                }

                if (!string.IsNullOrWhiteSpace(successMessage))
                {
                    ShowServerTlsMessage(successMessage, isError: false);
                }
            }

            FileLog.Info($"服务器 TLS 操作：{request.Operation} 成功。");
        }
        catch (ServiceLoginException ex)
        {
            ShowServerTlsMessage(ex.Message, isError: true);
        }
        catch (ServiceUnavailableException)
        {
            ShowServerTlsMessage("本地服务不可用。", isError: true);
        }
    }

    private void ShowServerTlsMessage(string message, bool isError)
    {
        ServerTlsMessage.Text = isError ? "错误：" + message : message;
        ServerTlsMessage.Visibility = Visibility.Visible;
    }

    private void ShowPublicImportMessage(string message, bool isError)
    {
        PublicImportMessage.Text = isError ? "错误：" + message : message;
        PublicImportMessage.Visibility = Visibility.Visible;
    }

    /* ------------------------------------------------------------------ appearance */

    private void InitializeAppearance()
    {
        _updatingAppearance = true;
        try
        {
            ThemeSystemRadio.IsChecked = AppearanceSettings.Mode == AppearanceMode.System;
            ThemeLightRadio.IsChecked = AppearanceSettings.Mode == AppearanceMode.Light;
            ThemeDarkRadio.IsChecked = AppearanceSettings.Mode == AppearanceMode.Dark;
        }
        finally
        {
            _updatingAppearance = false;
        }

        UpdateAppearanceStatus(saved: true);
    }

    private void OnShellAppearanceChanged(object? sender, EventArgs e)
    {
        UpdateAppearanceStatus(saved: true);
        UpdateTabVisuals();
    }

    private void OnAppearanceModeChecked(object sender, RoutedEventArgs e)
    {
        if (_updatingAppearance || sender is not RadioButton { IsChecked: true } radio ||
            radio.Tag is not string tag || !Enum.TryParse(tag, ignoreCase: true, out AppearanceMode mode))
        {
            return;
        }

        bool saved = AppearanceSettings.Save(mode);
        App.Shell?.ApplyAppearance(mode);
        FileLog.Info($"外观模式切换为：{AppearanceSettings.Label(mode)} saved={saved}");
        UpdateAppearanceStatus(saved);
    }

    private void UpdateAppearanceStatus(bool saved)
    {
        ElementTheme effective = App.Shell?.EffectiveTheme ?? ElementTheme.Default;
        string effectiveText = effective switch
        {
            ElementTheme.Dark => "深色",
            ElementTheme.Light => "浅色",
            _ => "默认",
        };
        AppearanceStatusText.Text = saved
            ? $"生效主题：{AppearanceSettings.Label(AppearanceSettings.Mode)}（当前渲染：{effectiveText}）"
            : $"生效主题：{AppearanceSettings.Label(AppearanceSettings.Mode)}（当前渲染：{effectiveText}）· 写入设置文件失败，仅本次运行生效";
    }

    /* ------------------------------------------------------------------ logs tab */

    private void InitializeLogLevels()
    {
        if (_logsInitialized)
        {
            return;
        }

        _logsInitialized = true;
        foreach (string level in new[] { "ALL", "TRACE", "DEBUG", "INFO", "WARN", "ERROR" })
        {
            LogLevelBox.Items.Add(level);
        }

        LogLevelBox.SelectedIndex = 0;
    }

    private void OnLogLevelChanged(object sender, SelectionChangedEventArgs e) => RefreshLogs();

    private void OnLogRefreshClick(object sender, RoutedEventArgs e) => RefreshLogs();

    private void OnLogPauseClick(object sender, RoutedEventArgs e)
    {
        _logPaused = !_logPaused;
        LogPauseButton.Content = _logPaused ? "继续" : "暂停";
        if (!_logPaused)
        {
            RefreshLogs();
        }
    }

    private void OnLogClearClick(object sender, RoutedEventArgs e)
    {
        LogLinesText.Text = string.Empty;
        _lastLogLength = -1;
    }

    private void RefreshLogs()
    {
        string path = FileLog.ActiveLogPath;
        string? selected = LogLevelBox.SelectedItem as string ?? "ALL";
        try
        {
            if (!File.Exists(path))
            {
                LogLinesText.Text = string.Empty;
                LogStatusText.Text = $"{path} · 等级 {FileLog.EffectiveLevelLabel} · 暂无日志";
                return;
            }

            long length = new FileInfo(path).Length;
            if (length == _lastLogLength && !string.IsNullOrEmpty(LogLinesText.Text))
            {
                UpdateLogStatus(path, selected);
                return;
            }

            _lastLogLength = length;
            var lines = new List<string>();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                while (reader.ReadLine() is { } line)
                {
                    if (MatchesLevel(line, selected))
                    {
                        lines.Add(line);
                    }
                }
            }

            if (lines.Count > 1000)
            {
                lines = lines.GetRange(lines.Count - 1000, 1000);
            }

            LogLinesText.Text = lines.Count == 0 ? "(无匹配日志)" : string.Join(Environment.NewLine, lines);
            UpdateLogStatus(path, selected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogStatusText.Text = $"{path} · 读取失败：{ex.Message}";
        }
    }

    private void UpdateLogStatus(string path, string selected)
    {
        string overrideText = FileLog.LevelOverriddenByDebugCli ? "（由 debugcli 覆盖）" : string.Empty;
        LogStatusText.Text = $"{path} · 等级 {FileLog.EffectiveLevelLabel}{overrideText} · 过滤 {selected}";
        LogDebugBadge.Visibility = FileLog.LevelOverriddenByDebugCli ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool MatchesLevel(string line, string selected)
    {
        if (selected == "ALL")
        {
            return true;
        }

        string tag = "[" + selected + "]";
        return line.Contains(tag, StringComparison.Ordinal);
    }

    /* ------------------------------------------------------------------ diagnostics tab */

    private void InitializeDiagnostics()
    {
        DiagVersion.Text = AppInfo.Version + " · " + AppInfo.InformationalVersion;
        DiagDataDir.Text = ResolveCertificateDataDirectory();
        DiagDebugMode.Text = App.Environment.IsDebug || App.Environment.HasDebugCli ? "开启" : "关闭";
        try
        {
            ClientCertificateState state = GetCertificateStore().GetState();
            DiagTrustedCa.Text = state.TrustedAuthority is { } authority
                ? CertificateInspection.FormatFingerprint(authority.Sha256Fingerprint)
                : "未导入";
            DiagTrustStorePath.Text = state.TrustStorePath;
        }
        catch (Exception ex) when (ex is CertificateException or IOException or UnauthorizedAccessException)
        {
            DiagTrustedCa.Text = "读取失败";
            DiagTrustStorePath.Text = ex.Message;
        }

        bool headlessEnabled = CaptureSourceCatalog.IsHeadlessEnabled(
            Environment.GetEnvironmentVariable(CaptureSourceCatalog.HeadlessEnvironmentVariable));
        IReadOnlyList<ICaptureSource> sources = WindowsKernelCatalog.CreateCaptureSources(headlessEnabled);
        CaptureSelection capture = CaptureSourceSelector.Select(sources);
        IReadOnlyList<IInputInjectionBackend> inputBackends = WindowsKernelCatalog.CreateInputBackends();
        InputBackendSelection input = InputBackendSelector.Select(inputBackends);
        IReadOnlyList<DriverAdapterProbe> drivers = OptionalDriverCatalog.ProbeAll(
            WindowsKernelCatalog.CreateDriverAdapters());

        DiagCaptureState.Text = capture.StatusLabel;
        DiagCaptureSource.Text = capture.Selected is { } selected
            ? $"{selected.Label}（{selected.SourceId}）"
            : "无";
        DisplayDescriptor? primary = capture.Selected?.Displays.FirstOrDefault(static display => display.IsPrimary)
            ?? capture.Selected?.Displays.FirstOrDefault();
        DiagDisplays.Text = capture.Selected is null || capture.Selected.Displays.Count == 0
            ? "未检测到显示器"
            : string.Join(
                Environment.NewLine,
                capture.Selected.Displays.Select(static display =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{display.Index} {display.OutputName} {display.Width}×{display.Height} @ {display.Left},{display.Top}" +
                        $"{(display.IsPrimary ? " 主屏" : string.Empty)} · {display.AdapterName}")));
        DiagInput.Text = input.Selected is { } selectedInput
            ? $"{selectedInput.Label}（{selectedInput.BackendId}）"
            : $"{input.StatusLabel}：{input.StatusDetail}";
        DiagDrivers.Text = DriverPolicy.BundledInInstaller
            ? "已捆绑"
            : "未捆绑（可选，由用户自行安装）";
        DiagCaptureReason.Text = capture.StatusDetail ?? "无";

        var sourceLines = new List<string>();
        foreach (CaptureProbeResult probe in capture.Probes)
        {
            bool windowsSource = probe.SourceId is "dxgi" or "wgc";
            string verification = windowsSource
                ? probe.Available ? "Windows 已验证" : $"Windows 验证失败：{CaptureReasonText.Describe(probe.Reason)}"
                : probe.Available ? "可用" : "不可用";
            string detail = string.IsNullOrWhiteSpace(probe.Detail) ? string.Empty : $" · {probe.Detail}";
            string displays = probe.Displays.Count == 0
                ? string.Empty
                : " · " + string.Join(", ", probe.Displays.Select(static d => $"{d.Width}×{d.Height}@{d.Left},{d.Top}"));
            sourceLines.Add($"{probe.Label}（{probe.SourceId}）：{verification}{detail}{displays}");
        }

        DiagSourceList.Text = "采集源：" + Environment.NewLine + string.Join(Environment.NewLine, sourceLines);

        var inputLines = new List<string>();
        foreach (InputBackendProbe probe in input.Probes)
        {
            bool windowsBackend = probe.BackendId == "sendinput";
            string verification = windowsBackend
                ? probe.Available ? "Windows 已验证" : $"Windows 验证失败：{InputReasonText.Describe(probe.Reason)}"
                : probe.Available ? "可用" : "不可用";
            string detail = string.IsNullOrWhiteSpace(probe.Detail) ? string.Empty : $" · {probe.Detail}";
            inputLines.Add($"{probe.Label}（{probe.BackendId}）：{verification}{detail}");
        }

        DiagInputList.Text = "输入后端：" + Environment.NewLine + string.Join(Environment.NewLine, inputLines);

        bool windowsSourcesOk = capture.Probes.Where(static p => p.SourceId is "dxgi" or "wgc").All(static p => p.Available);
        bool windowsInputOk = input.Probes.Where(static p => p.BackendId == "sendinput").All(static p => p.Available);
        if (windowsSourcesOk && windowsInputOk)
        {
            DiagKernelBadge.Text = "Windows 已验证";
            DiagKernelBadge.Foreground = Skin.Brush("SuccessBrush", ActualTheme);
        }
        else
        {
            DiagKernelBadge.Text = "Windows 验证部分失败";
            DiagKernelBadge.Foreground = Skin.Brush("DangerBrush", ActualTheme);
        }

        FileLog.Debug(
            $"诊断探测：capture={capture.Availability} source={capture.Selected?.SourceId ?? "none"} " +
            $"input={input.Selected?.BackendId ?? "none"} primary={primary?.OutputName ?? "none"}");
    }

    private static string FormatSans(IReadOnlyList<string> dnsNames, IReadOnlyList<string> ipAddresses)
    {
        var names = new List<string>(dnsNames.Count + ipAddresses.Count);
        names.AddRange(dnsNames);
        names.AddRange(ipAddresses);
        return names.Count == 0 ? "无" : string.Join(", ", names);
    }
}
