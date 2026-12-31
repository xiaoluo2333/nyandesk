using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NyanDesk.Core.Certificates;

namespace NyanDesk.Server;

/// <summary>
/// <c>NyanDesk.Server cert</c> subcommands: generate/rotate/import/show/export-ca/install-trust.
/// Private key material is only written to 0600 files and is never printed or logged.
/// </summary>
internal static class CertificateCli
{
    public const string Command = "cert";
    private const string DefaultPasswordEnvironmentVariable = "NYANDESK_CERT_PASSWORD";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintUsage();
            return args.Length == 0 ? 2 : 0;
        }

        string subcommand = args[0];
        if (subcommand is not ("generate" or "rotate" or "import" or "show" or "export-ca" or "install-trust"))
        {
            Console.Error.WriteLine($"未知 cert 子命令：{subcommand}");
            PrintUsage();
            return 2;
        }

        CertCliOptions options;
        try
        {
            options = ParseOptions(subcommand, args[1..]);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            PrintUsage();
            return 2;
        }

        try
        {
            return await ExecuteAsync(subcommand, options).ConfigureAwait(false);
        }
        catch (CertificateException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("访问数据目录或系统信任目录被拒绝。");
            return 4;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine("证书操作失败：" + ex.Message);
            return 3;
        }
        catch (CryptographicException)
        {
            Console.Error.WriteLine("证书解析或密钥校验失败。");
            return 3;
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    private static async Task<int> ExecuteAsync(string subcommand, CertCliOptions options)
    {
        var store = new ServerCertificateStore(options.DataDirectory);
        switch (subcommand)
        {
            case "generate":
            case "rotate":
            {
                var generation = new CertificateGenerationOptions
                {
                    HostNames = options.HostNames,
                    IpAddresses = options.IpAddresses,
                    IncludeLocalAddresses = true,
                    Rotate = subcommand == "rotate" || options.Force,
                };
                ServerCertificateOperationResult result = await store.GenerateAsync(generation)
                    .ConfigureAwait(false);
                await PrintCertificateResultAsync(store, result).ConfigureAwait(false);
                if (result.Rotated)
                {
                    Console.WriteLine("证书已轮换：服务器重启后生效；已导入旧 CA 的客户端需重新导入新的 CA 证书。");
                }

                return 0;
            }
            case "import":
            {
                ServerCertificateImportRequest request = BuildImportRequest(options);
                ServerCertificateOperationResult result = await store.ImportAsync(request).ConfigureAwait(false);
                await PrintCertificateResultAsync(store, result).ConfigureAwait(false);
                if (result.Rotated)
                {
                    Console.WriteLine("CA 已更换：服务器重启后生效；已导入旧 CA 的客户端需重新导入新的 CA 证书。");
                }

                return 0;
            }
            case "show":
            {
                CertificateStatusInfo status = store.TryGetStatus()
                    ?? throw new CertificateException(CertificateError.NotFound, "尚未生成服务器证书。");
                Console.WriteLine("CA 证书: " + store.AuthorityCertificatePath);
                Console.WriteLine("CA SHA-256: " + status.Authority.Sha256Fingerprint);
                Console.WriteLine("CA 主体: " + status.Authority.Subject);
                Console.WriteLine("CA 有效期: " + FormatDate(status.Authority.NotBeforeUtc) + " ~ " +
                    FormatDate(status.Authority.NotAfterUtc));
                Console.WriteLine("服务器证书: " + store.ServerCertificatePath);
                Console.WriteLine("服务器证书 SHA-256: " + status.Server.Sha256Fingerprint);
                Console.WriteLine("服务器主体: " + status.Server.Subject);
                Console.WriteLine("颁发者: " + status.Server.Issuer);
                Console.WriteLine("服务器有效期: " + FormatDate(status.Server.NotBeforeUtc) + " ~ " +
                    FormatDate(status.Server.NotAfterUtc));
                Console.WriteLine("SAN: " + FormatSans(status.Server));
                Console.WriteLine("CA 下载路径: " + ServerCertificateStore.AuthorityDownloadPath +
                    "（随 HTTPS 服务提供）");
                Console.WriteLine("CA 本地导出: " + store.AuthorityCertificatePath);
                return 0;
            }
            case "export-ca":
            {
                string path = await store.ExportAuthorityAsync(options.OutPath).ConfigureAwait(false);
                Console.WriteLine("CA 证书已导出: " + path);
                return 0;
            }
            case "install-trust":
            {
                string pem = store.ReadAuthorityCertificatePem();
                using X509Certificate2 certificate = CertificateLoader.LoadSingleCertificate(pem);
                string fingerprint = CertificateInspection.GetFingerprint(certificate);
                string exportPath = await store.ExportAuthorityAsync().ConfigureAwait(false);
                SystemTrustResult result = await SystemTrustInstaller
                    .InstallAsync(pem, fingerprint, exportPath)
                    .ConfigureAwait(false);
                Console.WriteLine(result.Message ?? string.Empty);
                if (result.Installed)
                {
                    Console.WriteLine("方式: " + (result.Method ?? "未知"));
                    Console.WriteLine("范围: " + result.Scope);
                    if (result.TargetPath is not null)
                    {
                        Console.WriteLine("目标: " + result.TargetPath);
                    }

                    return 0;
                }

                foreach (string command in result.Commands)
                {
                    Console.WriteLine("  " + command);
                }

                return 1;
            }
            default:
                return 2;
        }
    }

    private static ServerCertificateImportRequest BuildImportRequest(CertCliOptions options)
    {
        bool hasPfx = !string.IsNullOrWhiteSpace(options.PfxPath);
        bool hasPem = !string.IsNullOrWhiteSpace(options.CaPath);
        if (hasPfx == hasPem)
        {
            throw new ArgumentException("cert import 需要 --pfx <文件> 或 --ca <PEM>（可配合 --cert/--key）。");
        }

        if (hasPfx)
        {
            if (!string.IsNullOrWhiteSpace(options.CertPath) ||
                !string.IsNullOrWhiteSpace(options.KeyPath) ||
                !string.IsNullOrWhiteSpace(options.OutPath))
            {
                throw new ArgumentException("--pfx 不能与 --ca/--cert/--key 同时使用。");
            }

            byte[] pfx = File.ReadAllBytes(Path.GetFullPath(options.PfxPath!));
            string? password = ResolvePassword(options);
            return new ServerCertificateImportRequest(Pfx: pfx, PfxPassword: password);
        }

        string caPem = ReadText(options.CaPath!);
        string? certPem = string.IsNullOrWhiteSpace(options.CertPath) ? null : ReadText(options.CertPath);
        string? keyPem = string.IsNullOrWhiteSpace(options.KeyPath) ? null : ReadText(options.KeyPath);
        return new ServerCertificateImportRequest(
            AuthorityCertificatePem: caPem,
            ServerCertificatePem: certPem,
            ServerPrivateKeyPem: keyPem);
    }

    private static string? ResolvePassword(CertCliOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.PasswordFile))
        {
            if (!string.IsNullOrWhiteSpace(options.PasswordEnv))
            {
                throw new ArgumentException("--password-file 与 --password-env 不能同时使用。");
            }

            return File.ReadAllText(Path.GetFullPath(options.PasswordFile)).TrimEnd('\r', '\n');
        }

        string variable = string.IsNullOrWhiteSpace(options.PasswordEnv)
            ? DefaultPasswordEnvironmentVariable
            : options.PasswordEnv;
        string? value = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(options.PasswordEnv) && value is null)
        {
            throw new InvalidOperationException($"环境变量 {variable} 未设置。");
        }

        return value;
    }

    private static async Task PrintCertificateResultAsync(
        ServerCertificateStore store,
        ServerCertificateOperationResult result)
    {
        string exportPath = await store.ExportAuthorityAsync().ConfigureAwait(false);
        Console.WriteLine("CA 证书: " + result.AuthorityCertificatePath);
        Console.WriteLine("CA SHA-256: " + result.Status.Authority.Sha256Fingerprint);
        Console.WriteLine("CA 导出路径: " + exportPath);
        Console.WriteLine("CA 下载路径: " + result.AuthorityDownloadPath + "（随 HTTPS 服务提供）");
        Console.WriteLine("服务器证书: " + result.ServerCertificatePath);
        Console.WriteLine("服务器证书 SHA-256: " + result.Status.Server.Sha256Fingerprint);
        Console.WriteLine("服务器私钥: " + result.ServerPrivateKeyPath + "（权限 0600）");
        Console.WriteLine("SAN: " + FormatSans(result.Status.Server));
        Console.WriteLine(
            "有效期: " + FormatDate(result.Status.Server.NotBeforeUtc) + " ~ " +
            FormatDate(result.Status.Server.NotAfterUtc));
        if (!string.IsNullOrEmpty(result.PreviousAuthorityFingerprint) &&
            !string.Equals(result.PreviousAuthorityFingerprint, result.Status.Authority.Sha256Fingerprint, StringComparison.Ordinal))
        {
            Console.WriteLine("旧 CA SHA-256: " + result.PreviousAuthorityFingerprint);
        }
    }

    private static string FormatSans(CertificateSubjectInfo info)
    {
        var parts = new List<string>(info.DnsNames.Count + info.IpAddresses.Count);
        parts.AddRange(info.DnsNames.Select(static name => "DNS:" + name));
        parts.AddRange(info.IpAddresses.Select(static ip => ip.Contains(':') ? "IP:[" + ip + "]" : "IP:" + ip));
        return parts.Count == 0 ? "无" : string.Join(", ", parts);
    }

    private static string FormatDate(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string ReadText(string path)
    {
        string full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new CertificateException(CertificateError.NotFound, "文件不存在：" + full);
        }

        return File.ReadAllText(full);
    }

    private static CertCliOptions ParseOptions(string subcommand, string[] args)
    {
        var options = new CertCliOptions();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data-dir":
                    options.DataDirectory = Path.GetFullPath(RequireValue(args, ref i, "--data-dir"));
                    break;
                case "--hostname":
                    RequireSubcommand(subcommand, args[i], "generate", "rotate");
                    options.HostNames.Add(RequireValue(args, ref i, "--hostname"));
                    break;
                case "--ip":
                    RequireSubcommand(subcommand, args[i], "generate", "rotate");
                    options.IpAddresses.Add(RequireValue(args, ref i, "--ip"));
                    break;
                case "--force":
                    RequireSubcommand(subcommand, args[i], "generate");
                    options.Force = true;
                    break;
                case "--ca":
                    RequireSubcommand(subcommand, args[i], "import");
                    options.CaPath = RequireValue(args, ref i, "--ca");
                    break;
                case "--cert":
                    RequireSubcommand(subcommand, args[i], "import");
                    options.CertPath = RequireValue(args, ref i, "--cert");
                    break;
                case "--key":
                    RequireSubcommand(subcommand, args[i], "import");
                    options.KeyPath = RequireValue(args, ref i, "--key");
                    break;
                case "--pfx":
                    RequireSubcommand(subcommand, args[i], "import");
                    options.PfxPath = RequireValue(args, ref i, "--pfx");
                    break;
                case "--password-env":
                    RequireSubcommand(subcommand, args[i], "import");
                    options.PasswordEnv = RequireValue(args, ref i, "--password-env");
                    break;
                case "--password-file":
                    RequireSubcommand(subcommand, args[i], "import");
                    options.PasswordFile = RequireValue(args, ref i, "--password-file");
                    break;
                case "--out":
                    RequireSubcommand(subcommand, args[i], "export-ca");
                    options.OutPath = RequireValue(args, ref i, "--out");
                    break;
                default:
                    throw new ArgumentException($"未知参数：{args[i]}");
            }
        }

        return options;
    }

    private static void RequireSubcommand(string subcommand, string argument, params string[] allowed)
    {
        if (!allowed.Contains(subcommand, StringComparer.Ordinal))
        {
            throw new ArgumentException($"{argument} 仅适用于 cert {string.Join("/", allowed)}。");
        }
    }

    private static string RequireValue(string[] args, ref int index, string name)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"{name} 需要一个值。");
        }

        index++;
        return args[index];
    }

    private static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.Server cert");
        Console.WriteLine("用法:");
        Console.WriteLine("  NyanDesk.Server cert generate [--data-dir <路径>] [--hostname <主机名>]... [--ip <IP>]... [--force]");
        Console.WriteLine("  NyanDesk.Server cert rotate   [--data-dir <路径>] [--hostname <主机名>]... [--ip <IP>]...");
        Console.WriteLine("  NyanDesk.Server cert import   [--data-dir <路径>] --ca <PEM> --cert <PEM> --key <PEM>");
        Console.WriteLine("  NyanDesk.Server cert import   [--data-dir <路径>] --pfx <PFX> [--password-env <变量名> | --password-file <文件>]");
        Console.WriteLine("  NyanDesk.Server cert show     [--data-dir <路径>]");
        Console.WriteLine("  NyanDesk.Server cert export-ca [--data-dir <路径>] [--out <路径>]");
        Console.WriteLine("  NyanDesk.Server cert install-trust [--data-dir <路径>]");
        Console.WriteLine("说明: 生成自签 CA 与服务器证书（SAN 覆盖本机 IP、回环及可配置主机名）；");
        Console.WriteLine("      私钥写入 0600 文件且绝不打印；PFX 口令只从环境变量或文件读取。");
    }

    private sealed class CertCliOptions
    {
        public string DataDirectory { get; set; } = ServerDataLayout.ResolveDefault();

        public List<string> HostNames { get; } = [];

        public List<string> IpAddresses { get; } = [];

        public bool Force { get; set; }

        public string? CaPath { get; set; }

        public string? CertPath { get; set; }

        public string? KeyPath { get; set; }

        public string? PfxPath { get; set; }

        public string? PasswordEnv { get; set; }

        public string? PasswordFile { get; set; }

        public string? OutPath { get; set; }
    }
}
