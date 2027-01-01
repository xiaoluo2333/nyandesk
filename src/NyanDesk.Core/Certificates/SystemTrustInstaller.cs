using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace NyanDesk.Core.Certificates;

/// <summary>
/// Installs the private CA into the operating system trust store:
/// Linux uses <c>/usr/local/share/ca-certificates</c> +
/// <c>update-ca-certificates</c> (falling back to <c>trust anchor</c>);
/// Windows uses crypt32 <c>CertAddCertificateContextToStore</c> into the Root store.
/// Failures always return executable guidance instead of failing silently.
/// </summary>
public static class SystemTrustInstaller
{
    private const string LinuxTrustDirectory = "/usr/local/share/ca-certificates";

    /// <summary>Installs the CA certificate into the OS trust store.</summary>
    public static async Task<SystemTrustResult> InstallAsync(
        string authorityPem,
        string authorityFingerprint,
        string exportedCertificatePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorityPem);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorityFingerprint);

        if (OperatingSystem.IsWindows())
        {
            return InstallWindows(authorityPem, authorityFingerprint, exportedCertificatePath);
        }

        if (OperatingSystem.IsLinux())
        {
            return await InstallLinuxAsync(authorityPem, authorityFingerprint, exportedCertificatePath, cancellationToken)
                .ConfigureAwait(false);
        }

        string path = exportedCertificatePath ?? string.Empty;
        return new SystemTrustResult(
            Installed: false,
            RequiresElevation: true,
            Platform: RuntimeInformation.RuntimeIdentifier,
            Scope: "unsupported",
            Method: null,
            Message: "当前平台不支持自动安装系统信任根，请手动导入 CA 证书。",
            Commands: string.IsNullOrWhiteSpace(path) ? [] : [$"请将 {path} 导入系统受信任根证书存储"],
            TargetPath: null);
    }

    private static async Task<SystemTrustResult> InstallLinuxAsync(
        string authorityPem,
        string authorityFingerprint,
        string exportedCertificatePath,
        CancellationToken cancellationToken)
    {
        string shortFingerprint = ShortFingerprint(authorityFingerprint);
        string target = Path.Combine(LinuxTrustDirectory, $"nyandesk-ca-{shortFingerprint}.crt");
        string exported = !string.IsNullOrWhiteSpace(exportedCertificatePath)
            ? exportedCertificatePath
            : target;
        string[] elevationCommands =
        [
            $"sudo install -D -m 0644 {ShellQuote(exported)} {ShellQuote(target)}",
            "sudo update-ca-certificates",
            $"# 若系统未安装 update-ca-certificates：sudo trust anchor --store {ShellQuote(target)}",
        ];

        if (!Environment.IsPrivilegedProcess)
        {
            return new SystemTrustResult(
                Installed: false,
                RequiresElevation: true,
                Platform: "linux",
                Scope: "system",
                Method: null,
                Message: "安装系统信任根需要管理员权限。请执行下方命令，或在浏览器中手动导入 CA。",
                Commands: elevationCommands,
                TargetPath: target);
        }

        try
        {
            CertificateFile.EnsureDirectory(LinuxTrustDirectory);
            await CertificateFile
                .WritePublicAsync(target, Encoding.UTF8.GetBytes(authorityPem), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SystemTrustResult(
                Installed: false,
                RequiresElevation: true,
                Platform: "linux",
                Scope: "system",
                Method: null,
                Message: $"无法写入系统信任目录（{ex.Message}）。请手动执行下方命令。",
                Commands: elevationCommands,
                TargetPath: target);
        }

        ProcessOutcome update = await RunAsync(["update-ca-certificates"], cancellationToken).ConfigureAwait(false);
        if (update.Started && update.ExitCode == 0)
        {
            return new SystemTrustResult(
                Installed: true,
                RequiresElevation: false,
                Platform: "linux",
                Scope: "system",
                Method: "update-ca-certificates",
                Message: "已安装到系统信任根目录。",
                Commands: [],
                TargetPath: target);
        }

        ProcessOutcome trust = await RunAsync(["trust", "anchor", "--store", target], cancellationToken)
            .ConfigureAwait(false);
        if (trust.Started && trust.ExitCode == 0)
        {
            return new SystemTrustResult(
                Installed: true,
                RequiresElevation: false,
                Platform: "linux",
                Scope: "system",
                Method: "trust anchor",
                Message: "已通过 p11-kit trust anchor 安装信任根。",
                Commands: [],
                TargetPath: target);
        }

        string detail = BuildProcessFailureDetail(update, trust);
        return new SystemTrustResult(
            Installed: false,
            RequiresElevation: true,
            Platform: "linux",
            Scope: "system",
            Method: null,
            Message: $"系统信任根更新失败：{detail} 请手动执行下方命令，或安装 ca-certificates / p11-kit 后重试。",
            Commands: elevationCommands,
            TargetPath: target);
    }

    [SupportedOSPlatform("windows")]
    private static SystemTrustResult InstallWindows(
        string authorityPem,
        string authorityFingerprint,
        string exportedCertificatePath)
    {
        string exported = exportedCertificatePath ?? string.Empty;
        string command = string.IsNullOrWhiteSpace(exported)
            ? "certutil -addstore -f Root <CA证书文件路径>"
            : $"certutil -addstore -f Root \"{exported}\"";

        byte[] raw;
        try
        {
            using X509Certificate2 certificate = CertificateLoader.LoadSingleCertificate(authorityPem);
            raw = certificate.RawData;
        }
        catch (Exception ex) when (ex is CryptographicException or CertificateException)
        {
            return new SystemTrustResult(
                false,
                true,
                "windows",
                "root",
                null,
                "无法解析 CA 证书，未写入 Windows Root 证书存储。",
                [command],
                null);
        }

        string machineStore = "LocalMachine\\Root";
        string userStore = "CurrentUser\\Root";
        bool machineAdded = TryAddCertificateToWindowsRoot(raw, localMachine: true, out int machineError);
        if (machineAdded && VerifyCertificateInWindowsRoot(raw, localMachine: true))
        {
            return new SystemTrustResult(
                Installed: true,
                RequiresElevation: false,
                Platform: "windows",
                Scope: "local-machine",
                Method: $"CertAddCertificateContextToStore ({machineStore})",
                Message: "已安装到本机 Root 证书存储，并已通过证书存储枚举确认。",
                Commands: [],
                TargetPath: exported.Length == 0 ? null : exported);
        }

        bool userAdded = TryAddCertificateToWindowsRoot(raw, localMachine: false, out int userError);
        if (userAdded && VerifyCertificateInWindowsRoot(raw, localMachine: false))
        {
            return new SystemTrustResult(
                Installed: true,
                RequiresElevation: true,
                Platform: "windows",
                Scope: "current-user",
                Method: $"CertAddCertificateContextToStore ({userStore})",
                Message: "已安装到当前用户 Root 证书存储，并已通过证书存储枚举确认；如需全机信任，请以管理员身份重新安装。",
                Commands: [command],
                TargetPath: exported.Length == 0 ? null : exported);
        }

        string verification = machineAdded || userAdded
            ? "写入后未在证书存储中枚举到该 CA，安装未生效。"
            : "写入 Windows Root 证书存储失败。";
        return new SystemTrustResult(
            Installed: false,
            RequiresElevation: true,
            Platform: "windows",
            Scope: "root",
            Method: null,
            Message: $"{verification}（Win32 错误 {machineError}/{userError}）。请以管理员身份运行，或手动执行下方命令。",
            Commands: [command],
            TargetPath: exported.Length == 0 ? null : exported);
    }

    [SupportedOSPlatform("windows")]
    private static bool VerifyCertificateInWindowsRoot(byte[] rawCertificate, bool localMachine)
    {
        try
        {
            using X509Certificate2 certificate = X509CertificateLoader.LoadCertificate(rawCertificate);
            using var store = new X509Store(
                StoreName.Root,
                localMachine ? StoreLocation.LocalMachine : StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            return store.Certificates.Find(
                X509FindType.FindByThumbprint,
                certificate.Thumbprint,
                validOnly: false).Count > 0;
        }
        catch (Exception ex) when (ex is CryptographicException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryAddCertificateToWindowsRoot(byte[] rawCertificate, bool localMachine, out int error)
    {
        const uint encoding = 0x00010001; // X509_ASN_ENCODING | PKCS_7_ASN_ENCODING
        const uint openExisting = 0x00004000;
        const uint addReplaceExisting = 3;
        uint scope = localMachine ? 0x00020000u : 0x00010000u; // LOCAL_MACHINE / CURRENT_USER

        IntPtr store = CertOpenStore(
            (IntPtr)10, // CERT_STORE_PROV_SYSTEM_W
            encoding,
            IntPtr.Zero,
            scope | openExisting,
            "Root");
        if (store == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        try
        {
            IntPtr context = CertCreateCertificateContext(encoding, rawCertificate, (uint)rawCertificate.Length);
            if (context == IntPtr.Zero)
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }

            try
            {
                if (!CertAddCertificateContextToStore(store, context, addReplaceExisting, out IntPtr added))
                {
                    error = Marshal.GetLastWin32Error();
                    return false;
                }

                if (added != IntPtr.Zero)
                {
                    _ = CertFreeCertificateContext(added);
                }

                error = 0;
                return true;
            }
            finally
            {
                _ = CertFreeCertificateContext(context);
            }
        }
        finally
        {
            _ = CertCloseStore(store, 0);
        }
    }

    private static async Task<ProcessOutcome> RunAsync(
        IReadOnlyList<string> command,
        CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo(command[0])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            for (int i = 1; i < command.Count; i++)
            {
                startInfo.ArgumentList.Add(command[i]);
            }

            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return new ProcessOutcome(false, -1, string.Empty, string.Empty);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            return new ProcessOutcome(true, process.ExitCode, stdout, stderr);
        }
        catch (Win32Exception)
        {
            return new ProcessOutcome(false, -1, string.Empty, string.Empty);
        }
        catch (OperationCanceledException)
        {
            return new ProcessOutcome(true, -1, string.Empty, "命令执行超时");
        }
    }

    private static string BuildProcessFailureDetail(ProcessOutcome update, ProcessOutcome trust)
    {
        var parts = new List<string>(2);
        if (!update.Started)
        {
            parts.Add("未找到 update-ca-certificates");
        }
        else
        {
            string detail = FirstLine(update.Error, update.Output);
            parts.Add($"update-ca-certificates 退出码 {update.ExitCode}{(detail.Length > 0 ? "：" + detail : string.Empty)}");
        }

        if (trust.Started && trust.ExitCode != 0)
        {
            string detail = FirstLine(trust.Error, trust.Output);
            parts.Add($"trust anchor 退出码 {trust.ExitCode}{(detail.Length > 0 ? "：" + detail : string.Empty)}");
        }
        else if (!trust.Started)
        {
            parts.Add("未找到 trust 命令");
        }

        return string.Join("；", parts) + "。";
    }

    private static string FirstLine(string primary, string fallback)
    {
        string value = !string.IsNullOrWhiteSpace(primary) ? primary : fallback;
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string line = value.Split('\n')[0].Trim();
        return line.Length <= 160 ? line : line[..160];
    }

    private static string ShortFingerprint(string fingerprint)
    {
        string normalized = fingerprint.Replace(":", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        return normalized.Length <= 8 ? normalized : normalized[..8];
    }

    private static string ShellQuote(string value) =>
        "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private sealed record ProcessOutcome(bool Started, int ExitCode, string Output, string Error);

    [DllImport("crypt32.dll", EntryPoint = "CertOpenStore", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CertOpenStore(
        IntPtr lpszStoreProvider,
        uint dwEncodingType,
        IntPtr hCryptProv,
        uint dwFlags,
        string pvPara);

    [DllImport("crypt32.dll", EntryPoint = "CertCreateCertificateContext", SetLastError = true)]
    private static extern IntPtr CertCreateCertificateContext(
        uint dwCertEncodingType,
        [In] byte[] pbCertEncoded,
        uint cbCertEncoded);

    [DllImport("crypt32.dll", EntryPoint = "CertAddCertificateContextToStore", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CertAddCertificateContextToStore(
        IntPtr hCertStore,
        IntPtr pCertContext,
        uint dwAddDisposition,
        out IntPtr ppStoreContext);

    [DllImport("crypt32.dll", EntryPoint = "CertFreeCertificateContext", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CertFreeCertificateContext(IntPtr pCertContext);

    [DllImport("crypt32.dll", EntryPoint = "CertCloseStore", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CertCloseStore(IntPtr hCertStore, uint dwFlags);
}
