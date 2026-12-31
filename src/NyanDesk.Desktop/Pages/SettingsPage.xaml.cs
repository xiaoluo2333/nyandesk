using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NyanDesk.Core.Certificates;
using NyanDesk.Core.Servers;
using NyanDesk.Desktop.Services;
using NyanDesk.Ipc;

namespace NyanDesk.Desktop.Pages;

/// <summary>
/// Settings page: server login, certificate/TLS trust and service status.
/// The Windows Root trust-store path is implemented with crypt32
/// CertAddCertificateContextToStore and must be verified on a Windows machine.
/// </summary>
public sealed partial class SettingsPage : Page
{
    private ClientCertificateStore? _certificateStore;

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
        _ = RefreshCertificateAsync();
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

    private ClientCertificateStore GetCertificateStore() =>
        _certificateStore ??= new ClientCertificateStore(ResolveCertificateDataDirectory());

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

    private async Task RefreshCertificateAsync()
    {
        try
        {
            ClientCertificateState state = GetCertificateStore().GetState();
            if (state.TrustedAuthority is { } authority)
            {
                CertStatusValue.Text = "已导入服务器 CA";
                CertFingerprintValue.Text = CertificateInspection.FormatFingerprint(authority.Sha256Fingerprint);
            }
            else if (state.GeneratedBundle is { } bundle)
            {
                CertStatusValue.Text = "未导入 CA；已生成本地证书包";
                CertFingerprintValue.Text = CertificateInspection.FormatFingerprint(bundle.Authority.Sha256Fingerprint);
            }
            else
            {
                CertStatusValue.Text = "未导入 CA";
                CertFingerprintValue.Text = "—";
            }

            CertPathValue.Text = state.TrustedAuthority is not null
                ? state.TrustStorePath
                : state.GeneratedDirectory;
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
            ClientCertificateState state = GetCertificateStore().GetState();
            CertStatusValue.Text = state.TrustedAuthority is not null ? "已导入服务器 CA" : "未导入 CA";
            CertFingerprintValue.Text = state.TrustedAuthority is not null
                ? CertificateInspection.FormatFingerprint(state.TrustedAuthority.Sha256Fingerprint)
                : state.GeneratedBundle is not null
                    ? CertificateInspection.FormatFingerprint(state.GeneratedBundle.Authority.Sha256Fingerprint)
                    : "—";
            CertPathValue.Text = state.TrustedAuthority is not null
                ? state.TrustStorePath
                : state.GeneratedDirectory;
            ShowCertMessage("已刷新指纹。", isError: false);
        }
        catch (Exception ex) when (ex is CertificateException or IOException or UnauthorizedAccessException)
        {
            ShowCertMessage(ex.Message, isError: true);
        }

        await Task.CompletedTask;
    }

    private async void OnCertExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            TrustedCertificateExport export = await GetCertificateStore().ExportAuthorityAsync();
            CertPathValue.Text = export.Path;
            ShowCertMessage("CA 已导出：" + export.Path, isError: false);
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

            ShowCertMessage(message, isError: !result.Installed);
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

    private void ShowCertMessage(string message, bool isError)
    {
        CertMessage.Text = isError ? "错误：" + message : message;
        CertMessage.Visibility = Visibility.Visible;
    }
}
