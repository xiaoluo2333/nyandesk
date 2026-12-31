using NyanDesk.Core.Certificates;

namespace NyanDesk.Server;

/// <summary>
/// Command-line entry point for the NyanDesk control-plane server.
/// </summary>
public static class Program
{
    /// <summary>Environment variable holding a comma-separated listen URL list.</summary>
    public const string UrlsEnvironmentVariable = "NYANDESK_SERVER_URLS";

    /// <summary>Subcommand that manages the encrypted server key.</summary>
    public const string SecretCommand = "secret";

    /// <summary>Runs the server until shutdown.</summary>
    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], SecretCommand, StringComparison.Ordinal))
        {
            return await RunSecretAsync(args[1..]).ConfigureAwait(false);
        }

        if (args.Length > 0 && string.Equals(args[0], CertificateCli.Command, StringComparison.Ordinal))
        {
            return await CertificateCli.RunAsync(args[1..]).ConfigureAwait(false);
        }

        CommandLine commandLine;
        try
        {
            commandLine = Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            PrintUsage();
            return 2;
        }

        if (commandLine.ShowHelp)
        {
            PrintUsage();
            return 0;
        }

        try
        {
            await using WebApplication app = NyanDeskServer.Build(commandLine.Options);
            await app.StartAsync().ConfigureAwait(false);

            ILogger logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("NyanDesk.Server");
            foreach (string url in app.Urls)
            {
                logger.LogInformation("NyanDesk server listening on {Url}", url);
            }

            logger.LogInformation(
                "Data directory: {DataDirectory}; version {Version}.",
                commandLine.Options.DataDirectory,
                commandLine.Options.Version);

            await app.WaitForShutdownAsync().ConfigureAwait(false);
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Access to the data directory was denied.");
            return 4;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine("The NyanDesk server could not start: " + ex.Message);
            return 3;
        }
        catch (CertificateException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    /// <summary>Implements <c>NyanDesk.Server secret reset</c>.</summary>
    private static async Task<int> RunSecretAsync(string[] args)
    {
        if (args.Length == 0)
        {
            PrintSecretUsage();
            return 2;
        }

        if (args[0] is "--help" or "-h")
        {
            PrintSecretUsage();
            return 0;
        }

        if (!string.Equals(args[0], "reset", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Unknown secret command: {args[0]}");
            PrintSecretUsage();
            return 2;
        }

        string dataDirectory = ServerDataLayout.ResolveDefault();
        for (int i = 1; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--data-dir", StringComparison.Ordinal))
            {
                if (i + 1 >= args.Length)
                {
                    Console.Error.WriteLine("--data-dir requires a path.");
                    return 2;
                }

                dataDirectory = Path.GetFullPath(args[++i]);
            }
            else
            {
                Console.Error.WriteLine($"Unknown argument: {args[i]}");
                PrintSecretUsage();
                return 2;
            }
        }

        try
        {
            Crypto.XlKeyContent content = await Crypto.XlKeyStore
                .ResetAsync(dataDirectory)
                .ConfigureAwait(false);

            Console.Out.WriteLine("================================================================");
            Console.Out.WriteLine(" NyanDesk server key reset - shown once, store it securely now");
            Console.Out.WriteLine(" " + content.ServerKey);
            Console.Out.WriteLine(" Fingerprint: " + content.Fingerprint);
            Console.Out.WriteLine(" Data directory: " + dataDirectory);
            Console.Out.WriteLine(" Restart the server to load the new key.");
            Console.Out.WriteLine("================================================================");
            Console.Out.Flush();
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Access to the data directory was denied.");
            return 4;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine("The server key could not be reset: " + ex.Message);
            return 3;
        }
    }

    private static void PrintSecretUsage()
    {
        Console.WriteLine("NyanDesk.Server secret");
        Console.WriteLine("用法:");
        Console.WriteLine("  NyanDesk.Server secret reset [--data-dir <路径>]");
        Console.WriteLine("说明: 删除 .xlkey 与旧版 admin-key.json，生成新的服务器密钥并仅打印一次。");
    }

    private static CommandLine Parse(string[] args)
    {
        string? dataDirectory = null;
        string? urls = Environment.GetEnvironmentVariable(UrlsEnvironmentVariable);
        string? version = null;
        bool showHelp = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data-dir":
                    if (i + 1 >= args.Length)
                    {
                        throw new ArgumentException("--data-dir requires a path.");
                    }

                    dataDirectory = Path.GetFullPath(args[++i]);
                    break;

                case "--urls":
                    if (i + 1 >= args.Length)
                    {
                        throw new ArgumentException("--urls requires a comma-separated URL list.");
                    }

                    urls = args[++i];
                    break;

                case "--version":
                    if (i + 1 >= args.Length)
                    {
                        throw new ArgumentException("--version requires a value.");
                    }

                    version = args[++i];
                    break;

                case "--help":
                case "-h":
                    showHelp = true;
                    break;

                default:
                    throw new ArgumentException($"Unknown argument: {args[i]}");
            }
        }

        string[] listenUrls = string.IsNullOrWhiteSpace(urls)
            ? [ServerOptions.DefaultUrl]
            : urls.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (listenUrls.Length == 0)
        {
            throw new ArgumentException("At least one listen URL is required.");
        }

        var options = new ServerOptions
        {
            DataDirectory = dataDirectory ?? ServerDataLayout.ResolveDefault(),
            Urls = listenUrls,
        };

        if (!string.IsNullOrWhiteSpace(version))
        {
            options = options with { Version = version };
        }

        return new CommandLine(options, showHelp);
    }

    private static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.Server");
        Console.WriteLine("用法:");
        Console.WriteLine("  NyanDesk.Server [--data-dir <路径>] [--urls <url[,url]>] [--version <版本>]");
        Console.WriteLine("  NyanDesk.Server secret reset [--data-dir <路径>]");
        Console.WriteLine("  NyanDesk.Server cert <generate|rotate|import|show|export-ca|install-trust> [选项]");
        Console.WriteLine("  NyanDesk.Server --help");
        Console.WriteLine("说明: 首次启动会生成 114 字符服务器密钥（加密保存于 .xlkey）并仅打印一次。");
        Console.WriteLine("      HTTPS 监听需先运行 `NyanDesk.Server cert generate` 生成自签 CA 与服务器证书。");
        Console.WriteLine("      数据目录可用 " + ServerDataLayout.DataDirectoryEnvironmentVariable + " 覆盖。");
    }

    private sealed record CommandLine(ServerOptions Options, bool ShowHelp);
}
