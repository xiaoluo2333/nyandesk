using System.Globalization;

namespace NyanDesk.Desktop.Services;

/// <summary>
/// Code-side UI strings. XAML text uses <c>x:Uid</c> + Resources.resw; this table
/// mirrors the subset needed from code because the WinAppSDK ResourceLoader is
/// not usable in unpackaged mode on the current Windows App SDK build.
/// Keep keys in sync with <c>Strings/zh-CN/Resources.resw</c> and
/// <c>Strings/en-US/Resources.resw</c>.
/// </summary>
public static class Strings
{
    private static readonly Dictionary<string, (string Chinese, string English)> Table =
        new(StringComparer.Ordinal)
        {
            ["Nav_Debug"] = ("调试", "Debug"),
            ["TitleBar_ServiceOnline"] = ("服务已连接", "Service connected"),
            ["TitleBar_ServiceOffline"] = ("服务不可用", "Service unavailable"),
            ["TitleBar_ServiceUnknown"] = ("服务状态未知", "Service status unknown"),
            ["Status_Available"] = ("正在运行", "Running"),
            ["Status_Unavailable"] = ("不可用", "Unavailable"),
            ["Status_Unknown"] = ("未知", "Unknown"),
            ["Home_Copied"] = ("已复制设备码", "Device code copied"),
            ["Home_QrTitle"] = ("设备二维码", "Device QR code"),
            ["Home_QrError"] = ("无法生成二维码，请重试。", "Could not generate the QR code. Please try again."),
            ["Home_QrHint"] = (
                "用主控端扫描。二维码只包含设备码、公钥与指纹，不含私钥。",
                "Scan with a controller app. The QR code contains only the device code, public key and fingerprint."),
            ["Home_Close"] = ("关闭", "Close"),
            ["Debug_Copied"] = ("已复制", "Copied"),
        };

    public static string Get(string key)
    {
        if (!Table.TryGetValue(key, out (string Chinese, string English) value))
        {
            return key;
        }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? value.English
            : value.Chinese;
    }
}
