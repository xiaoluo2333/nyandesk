namespace NyanDesk.Desktop.Services;

/// <summary>
/// Code-side UI strings. XAML text uses <c>x:Uid</c> + Resources.resw; this table
/// mirrors the subset needed from code because the WinAppSDK ResourceLoader is
/// not usable in unpackaged mode on the current Windows App SDK build.
/// Keep keys in sync with <c>Strings/zh-Hans/Resources.resw</c>.
/// </summary>
public static class Strings
{
    private static readonly Dictionary<string, string> Table = new(StringComparer.Ordinal)
    {
        ["Nav_Debug"] = "调试",
        ["TitleBar_ServiceOnline"] = "服务已连接",
        ["TitleBar_ServiceOffline"] = "服务不可用",
        ["TitleBar_ServiceUnknown"] = "服务状态未知",
        ["Status_Available"] = "正在运行",
        ["Status_Unavailable"] = "不可用",
        ["Status_Unknown"] = "未知",
        ["Status_NotLoggedIn"] = "未登录",
        ["Status_LoggedIn"] = "已登录",
        ["Home_Copied"] = "已复制设备码",
        ["Home_Cancel"] = "取消",
        ["Home_LoginStateError"] = "无法读取服务器登录状态，请重试。",
        ["Home_LoginInvalidUrl"] = "请输入有效的服务器地址（HTTPS；本机调试可使用 http://127.0.0.1）。",
        ["Home_LoginInvalidKey"] = "服务器密钥格式无效：需 32–256 个可打印 ASCII 字符，不含空格。",
        ["Home_LoginServiceUnavailable"] = "无法连接 NyanDesk 服务，请确认服务正在运行。",
        ["Home_LoginIdentityUnavailable"] = "设备身份不可用，无法完成登录。",
        ["Home_LoginFailed"] = "服务器密钥登录失败，请重试。",
        ["Home_LogoutConfirmTitle"] = "退出服务器登录",
        ["Home_LogoutConfirmBody"] = "将删除本机保存的服务器密钥。设备码与设备私钥不受影响。",
        ["Home_LogoutConfirmPrimary"] = "退出登录",
        ["Devices_EmptyNotLoggedIn"] = "请先在首页使用服务器密钥登录。远程连接仍使用 9 位设备码。",
        ["Devices_EmptyLoggedIn"] = "已登录 {0}。设备列表将在 M3 随传输与会话一起提供；远程连接仍使用 9 位设备码。",
        ["Debug_Copied"] = "已复制",
    };

    public static string Get(string key) => Table.TryGetValue(key, out string? value) ? value : key;
}
