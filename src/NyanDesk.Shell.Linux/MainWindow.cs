using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using NyanDesk.Client;
using NyanDesk.Core.Devices;
using NyanDesk.Ipc;

namespace NyanDesk.Shell.Linux;

/// <summary>
/// Linux desktop shell preview. It only presents state: identity and login data come
/// from the local service over the Unix socket, and server reachability is probed
/// with the shared client library.
/// </summary>
public sealed class MainWindow : Window
{
    private const string DefaultServerUrl = "http://127.0.0.1:5080";

    private readonly TextBlock _serviceStatus;
    private readonly TextBlock _deviceCode;
    private readonly TextBlock _deviceDetail;
    private readonly TextBlock _loginStatus;
    private readonly TextBlock _serverStatus;
    private readonly TextBox _serverUrl;
    private readonly TextBox _serverKey;
    private readonly TextBox _log;
    private readonly Button _loginButton;
    private readonly Button _logoutButton;

    public MainWindow()
    {
        Title = "NyanDesk 喵桌";
        Width = 940;
        Height = 760;
        MinWidth = 720;
        MinHeight = 600;
        Background = ShellPalette.Background;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://NyanDesk.Shell.Linux/Assets/NyanDesk.png")));
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            // The window must still open if the asset bundle is trimmed.
        }

        _serviceStatus = CreateStatus("正在连接本地服务…", ShellPalette.TextMuted);
        _deviceCode = new TextBlock
        {
            Text = "— — — — — — — — —",
            FontSize = 34,
            FontWeight = FontWeight.SemiBold,
            FontFamily = new FontFamily("DejaVu Sans Mono, monospace"),
            Foreground = ShellPalette.TextPrimary,
        };
        _deviceDetail = CreateMuted("设备码由服务进程持有，壳层只做展示。");
        _loginStatus = CreateMuted("未登录服务器");
        _serverStatus = CreateStatus("尚未检查服务器", ShellPalette.TextMuted);
        _serverUrl = new TextBox { Text = DefaultServerUrl, PlaceholderText = "https://desk.example.com" };
        _serverKey = new TextBox
        {
            PasswordChar = '●',
            PlaceholderText = "114 位服务器密钥",
            MaxLength = 114,
        };
        _log = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 156,
            Background = ShellPalette.SurfaceRaised,
            Foreground = ShellPalette.TextMuted,
            FontFamily = new FontFamily("DejaVu Sans Mono, monospace"),
            FontSize = 12,
        };

        var refresh = new Button { Content = "刷新本地状态" };
        refresh.Click += async (_, _) => await RefreshLocalAsync().ConfigureAwait(true);

        var check = new Button { Content = "检查服务器", Background = ShellPalette.SurfaceRaised };
        check.Click += async (_, _) => await CheckServerAsync().ConfigureAwait(true);

        _loginButton = new Button { Content = "登录服务器", Background = ShellPalette.Accent };
        _loginButton.Click += async (_, _) => await LoginAsync().ConfigureAwait(true);

        _logoutButton = new Button { Content = "登出", Background = ShellPalette.SurfaceRaised };
        _logoutButton.Click += async (_, _) => await LogoutAsync().ConfigureAwait(true);

        Content = BuildLayout(refresh, check);
        Opened += async (_, _) =>
        {
            await RefreshLocalAsync().ConfigureAwait(true);
            await CheckServerAsync().ConfigureAwait(true);
        };
    }

    private Control BuildLayout(Button refresh, Button check)
    {
        var header = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(32, 20, 32, 8),
            Children =
            {
                new TextBlock
                {
                    Text = "NyanDesk 喵桌",
                    FontSize = 26,
                    FontWeight = FontWeight.Bold,
                    Foreground = ShellPalette.TextPrimary,
                },
                CreateMuted("Linux 桌面壳 · 平台适配预览（WinUI 3 仅 Windows，此处为 Avalonia 壳）"),
            },
        };

        var footer = new TextBlock
        {
            Text = "需人工验收：SAS 六位码人工比对、Wayland 窗口置顶、托盘常驻、Linux 采集预览。未验证功能不会在 UI 中禁用。",
            Foreground = ShellPalette.Warning,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(32, 8, 32, 22),
        };

        var localCard = CreateCard(
            "本地服务（Unix 域套接字）",
            new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    _serviceStatus,
                    _deviceCode,
                    _deviceDetail,
                    refresh,
                },
            });

        var serverCard = CreateCard(
            "云端服务器",
            new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    _serverUrl,
                    _serverKey,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children = { check, _loginButton, _logoutButton },
                    },
                    _serverStatus,
                    _loginStatus,
                },
            });

        var notesCard = CreateCard(
            "事件与说明",
            new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    _log,
                    CreateMuted("登录由本地服务校验并保存（密钥仅回显掩码）；与云端在线校验标记为「需人工验收」。"),
                },
            });

        var body = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(32, 6, 32, 12),
            Children = { localCard, serverCard, notesCard },
        };

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = body });
        return root;
    }

    private async Task RefreshLocalAsync()
    {
        try
        {
            await using IpcClientConnection connection = await IpcClientConnection.ConnectAsync(
                IpcServerEndpoint.Resolve(),
                TimeSpan.FromSeconds(3)).ConfigureAwait(true);

            IdentityResultPayload identity = await connection.GetIdentityAsync().ConfigureAwait(true);
            DeviceCode code = DeviceCode.Parse(identity.DeviceCode);
            _deviceCode.Text = code.ToDisplayString();
            _deviceDetail.Text = $"公钥指纹 {Shorten(identity.Fingerprint)} · 碰撞计数 {identity.CollisionCounter}";
            SetStatus(_serviceStatus, "本地服务已连接", ShellPalette.Success);

            ServerLoginStatePayload state = await connection.GetServerLoginStateAsync().ConfigureAwait(true);
            ApplyLoginState(state);
            AppendLog("已从本地服务读取设备码与登录状态。");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or SocketException
            or UnauthorizedAccessException or IpcRemoteException or IpcProtocolException
            or PlatformNotSupportedException)
        {
            _deviceCode.Text = "— — — — — — — — —";
            _deviceDetail.Text = "未连接。先运行：NyanDesk.Service --console";
            SetStatus(_serviceStatus, "本地服务未运行", ShellPalette.Danger);
            AppendLog($"本地服务不可用：{ex.GetType().Name}");
        }
    }

    private async Task CheckServerAsync()
    {
        Uri? baseAddress = ParseServerUri();
        if (baseAddress is null)
        {
            return;
        }

        SetStatus(_serverStatus, "正在检查…", ShellPalette.TextMuted);
        try
        {
            using var identity = new DeviceIdentityService(new EphemeralIdentityStore());
            await using var client = new NyanDeskServerClient(baseAddress, identity);
            ServerHealth health = await client.GetHealthAsync().ConfigureAwait(true);
            SetStatus(
                _serverStatus,
                $"服务器可用 · {health.Product} {health.Version} · {health.Protocol}",
                ShellPalette.Success);
            string quic = health.QuicSupported
                ? "QUIC 可用（当前仍走 WebSocket 数据面）"
                : $"QUIC 不可用（{health.DataPlane?.QuicReason}）";
            AppendLog($"健康检查成功：{baseAddress} · 服务器时间 {health.ServerTimeUtc:u}");
            AppendLog($"数据面 {health.DataPlaneTransport} · {quic}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
            or ServerRequestException or UriFormatException)
        {
            SetStatus(_serverStatus, "服务器不可达", ShellPalette.Danger);
            AppendLog($"健康检查失败：{ex.Message}");
        }
    }

    private async Task LoginAsync()
    {
        Uri? baseAddress = ParseServerUri();
        if (baseAddress is null)
        {
            return;
        }

        string key = _serverKey.Text ?? string.Empty;
        if (key.Length != 114)
        {
            SetStatus(_serverStatus, "服务器密钥必须为 114 个字符", ShellPalette.Warning);
            return;
        }

        try
        {
            await using IpcClientConnection connection = await IpcClientConnection.ConnectAsync(
                IpcServerEndpoint.Resolve(),
                TimeSpan.FromSeconds(3)).ConfigureAwait(true);
            ServerLoginStatePayload state = await connection
                .ServerKeyLoginAsync(baseAddress.ToString(), key)
                .ConfigureAwait(true);
            ApplyLoginState(state);
            _serverKey.Text = string.Empty;
            SetStatus(_serverStatus, "登录信息已保存（本地校验）", ShellPalette.Success);
            AppendLog($"登录信息已保存：{state.ServerUrl}（掩码 {state.KeyMasked}）。");
        }
        catch (IpcRemoteException ex)
        {
            SetStatus(_serverStatus, $"登录被拒绝：{ex.Code}", ShellPalette.Danger);
            AppendLog($"登录失败：{ex.Code} / {ex.Message}");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or SocketException
            or IpcProtocolException)
        {
            SetStatus(_serverStatus, "本地服务不可用，无法保存登录", ShellPalette.Danger);
            AppendLog($"登录失败：{ex.GetType().Name}");
        }
    }

    private async Task LogoutAsync()
    {
        try
        {
            await using IpcClientConnection connection = await IpcClientConnection.ConnectAsync(
                IpcServerEndpoint.Resolve(),
                TimeSpan.FromSeconds(3)).ConfigureAwait(true);
            ServerLoginStatePayload state = await connection.ServerLogoutAsync().ConfigureAwait(true);
            ApplyLoginState(state);
            SetStatus(_serverStatus, "已登出服务器", ShellPalette.TextMuted);
            AppendLog("已登出服务器登录态。");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or SocketException
            or IpcRemoteException or IpcProtocolException)
        {
            AppendLog($"登出失败：{ex.GetType().Name}");
        }
    }

    private void ApplyLoginState(ServerLoginStatePayload state)
    {
        if (state.IsLoggedIn)
        {
            _loginStatus.Text = $"已登录 {state.ServerUrl} · 密钥 {state.KeyMasked}";
            _loginStatus.Foreground = ShellPalette.Success;
            _loginButton.IsEnabled = true;
            _logoutButton.IsEnabled = true;
        }
        else
        {
            _loginStatus.Text = "未登录服务器";
            _loginStatus.Foreground = ShellPalette.TextMuted;
            _loginButton.IsEnabled = true;
            _logoutButton.IsEnabled = false;
        }
    }

    private Uri? ParseServerUri()
    {
        string raw = (_serverUrl.Text ?? string.Empty).Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            SetStatus(_serverStatus, "服务器地址无效", ShellPalette.Warning);
            return null;
        }

        return uri;
    }

    private void AppendLog(string message)
    {
        string line = $"[{DateTimeOffset.Now:HH:mm:ss}] {message}";
        _log.Text = string.IsNullOrEmpty(_log.Text) ? line : _log.Text + Environment.NewLine + line;
    }

    private static string Shorten(string value) =>
        value.Length <= 16 ? value : string.Concat(value.AsSpan(0, 16), "…");

    private static TextBlock CreateMuted(string text) => new()
    {
        Text = text,
        Foreground = ShellPalette.TextMuted,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
    };

    private static TextBlock CreateStatus(string text, IBrush brush) => new()
    {
        Text = "● " + text,
        Foreground = brush,
        FontSize = 13,
        FontWeight = FontWeight.Medium,
    };

    private static void SetStatus(TextBlock target, string text, IBrush brush)
    {
        target.Text = "● " + text;
        target.Foreground = brush;
    }

    private static Border CreateCard(string title, Control body) => new()
    {
        Background = ShellPalette.Surface,
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(20, 14, 20, 16),
        Child = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    Foreground = ShellPalette.TextPrimary,
                    FontSize = 15,
                    FontWeight = FontWeight.SemiBold,
                },
                body,
            },
        },
    };

    private sealed class EphemeralIdentityStore : IDeviceIdentityStore
    {
        private DeviceIdentity? _identity;

        public Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_identity);

        public Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
        {
            _identity = identity;
            return Task.CompletedTask;
        }
    }
}
