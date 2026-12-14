namespace NyanDesk.Server;

/// <summary>
/// Command-line entry point for the NyanDesk control-plane server.
/// </summary>
public static class Program
{
    /// <summary>Environment variable holding a comma-separated listen URL list.</summary>
    public const string UrlsEnvironmentVariable = "NYANDESK_SERVER_URLS";

    /// <summary>Runs the server until shutdown.</summary>
    public static async Task<int> Main(string[] args)
    {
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
        Console.WriteLine("  NyanDesk.Server --help");
        Console.WriteLine("说明: 首次启动会生成 114 字符服务器密钥并仅打印一次；后续启动不再打印。");
        Console.WriteLine("      数据目录可用 " + ServerDataLayout.DataDirectoryEnvironmentVariable + " 覆盖。");
    }

    private sealed record CommandLine(ServerOptions Options, bool ShowHelp);
}
