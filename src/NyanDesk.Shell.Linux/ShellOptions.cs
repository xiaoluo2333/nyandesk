namespace NyanDesk.Shell.Linux;

/// <summary>Command-line options of the Linux desktop host.</summary>
internal sealed record ShellOptions
{
    /// <summary>Port for the loopback bridge; 0 lets the OS pick a free port.</summary>
    public int Port { get; init; }

    /// <summary>Skips the native window and only serves the web UI over loopback.</summary>
    public bool NoWindow { get; init; }

    /// <summary>Prints the loopback URL on stdout and nothing else.</summary>
    public bool PrintUrl { get; init; }

    /// <summary>Enables verbose Kestrel logging.</summary>
    public bool Debug { get; init; }

    /// <summary>Overrides the directory that contains the built web bundle.</summary>
    public string? WebRoot { get; init; }

    /// <summary>Overrides the product version reported to the UI.</summary>
    public string? Version { get; init; }

    /// <summary>Whether <c>--help</c> was requested.</summary>
    public bool ShowHelp { get; init; }

    public static ShellOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new ShellOptions();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--no-window":
                    options = options with { NoWindow = true };
                    break;
                case "--print-url":
                    options = options with { PrintUrl = true };
                    break;
                case "--debug":
                    options = options with { Debug = true };
                    break;
                case "--port":
                    options = options with { Port = ParsePort(RequireValue(args, ref i, "--port")) };
                    break;
                case "--web-root":
                    options = options with { WebRoot = RequireValue(args, ref i, "--web-root") };
                    break;
                case "--version":
                    options = options with { Version = RequireValue(args, ref i, "--version") };
                    break;
                case "-h":
                case "--help":
                    options = options with { ShowHelp = true };
                    break;
                default:
                    throw new ArgumentException($"Unknown argument: {args[i]}");
            }
        }

        return options;
    }

    public static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.Shell.Linux");
        Console.WriteLine("用法:");
        Console.WriteLine("  NyanDesk.Shell.Linux [--no-window] [--port <端口>] [--web-root <目录>] [--version <版本>] [--debug] [--print-url]");
        Console.WriteLine("说明: 宿主在 127.0.0.1 上以随机端口提供打包好的 Web UI，并用 WebKitGTK 原生窗口显示。");
        Console.WriteLine("      本地服务未运行时界面仍可打开，只显示离线状态。");
    }

    private static string RequireValue(string[] args, ref int index, string name)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"{name} requires a value.");
        }

        index++;
        return args[index];
    }

    private static int ParsePort(string text)
    {
        if (!int.TryParse(text, out int port) || port is < 0 or > 65535)
        {
            throw new ArgumentException($"Invalid port: {text}");
        }

        return port;
    }
}
