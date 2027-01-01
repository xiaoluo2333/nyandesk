namespace NyanDesk.Desktop.Services;

/// <summary>Command-line environment for the desktop shell.</summary>
public sealed class AppEnvironment
{
    private AppEnvironment(
        bool isDebug,
        bool startMinimized,
        string? activationArgument,
        bool background,
        bool noSingleInstance,
        string? initialPage,
        string? debugSnapshotPath,
        bool hasDebugCli,
        int debugLogBurst,
        (int Width, int Height)? debugResolution)
    {
        IsDebug = isDebug;
        StartMinimized = startMinimized;
        ActivationArgument = activationArgument;
        Background = background;
        NoSingleInstance = noSingleInstance;
        InitialPage = initialPage;
        DebugSnapshotPath = debugSnapshotPath;
        HasDebugCli = hasDebugCli;
        DebugLogBurst = debugLogBurst;
        DebugResolution = debugResolution;
    }

    /// <summary><c>--debug</c> was supplied; shows the Debug navigation page and badge.</summary>
    public bool IsDebug { get; }

    /// <summary><c>--minimized</c> or <c>--tray</c> was supplied.</summary>
    public bool StartMinimized { get; }

    /// <summary>Protocol activation URI, if any. Activations only bring the window forward.</summary>
    public string? ActivationArgument { get; }

    /// <summary>
    /// <c>--background</c>: show the window without activation (<c>WS_EX_NOACTIVATE</c>),
    /// never minimized, never foreground, never topmost, keeping the taskbar entry.
    /// </summary>
    public bool Background { get; }

    /// <summary>Debug/background launches skip the single-instance guard so test instances can coexist.</summary>
    public bool NoSingleInstance { get; }

    /// <summary>Initial route for debugging, e.g. <c>home</c>, <c>settings</c>, <c>logs</c>, <c>diagnostics</c>.</summary>
    public string? InitialPage { get; }

    /// <summary><c>--debugcli snapshot=&lt;path.png&gt;</c>: capture one in-app frame and exit.</summary>
    public string? DebugSnapshotPath { get; }

    /// <summary>
    /// True when the process was started with <c>--debugcli</c>. Forces the file log
    /// level to ALL (Debug/Trace included) and enables the startup window self-check.
    /// </summary>
    public bool HasDebugCli { get; }

    /// <summary><c>--debugcli log=&lt;count&gt;</c>: write count synthetic log lines at startup.</summary>
    public int DebugLogBurst { get; }

    /// <summary><c>--resolution=&lt;W&gt;x&lt;H&gt;</c>: preselect a supported preview resolution.</summary>
    public (int Width, int Height)? DebugResolution { get; }

    public static AppEnvironment Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        bool isDebug = false;
        bool startMinimized = false;
        string? activationArgument = null;
        bool background = false;
        bool noSingleInstance = false;
        string? initialPage = null;
        string? snapshotPath = null;
        bool hasDebugCli = false;
        int logBurst = 0;
        (int Width, int Height)? debugResolution = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--debug", StringComparison.OrdinalIgnoreCase))
            {
                isDebug = true;
            }
            else if (string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(arg, "--tray", StringComparison.OrdinalIgnoreCase))
            {
                startMinimized = true;
            }
            else if (string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase))
            {
                background = true;
                noSingleInstance = true;
            }
            else if (string.Equals(arg, "--debug-instance", StringComparison.OrdinalIgnoreCase))
            {
                noSingleInstance = true;
            }
            else if (arg.StartsWith("nyandesk://", StringComparison.OrdinalIgnoreCase) ||
                     arg.StartsWith("xlrd://", StringComparison.OrdinalIgnoreCase))
            {
                activationArgument = arg;
            }
            else if (TryReadValue(args, ref i, "--page", out string? page))
            {
                initialPage = string.IsNullOrWhiteSpace(page) ? null : page;
            }
            else if (TryReadValue(args, ref i, "--resolution", out string? resolution))
            {
                string[] parts = (resolution ?? string.Empty).Split('x', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 &&
                    int.TryParse(parts[0], out int width) && width > 0 &&
                    int.TryParse(parts[1], out int height) && height > 0)
                {
                    debugResolution = (width, height);
                }
            }
            else if (string.Equals(arg, "--debugcli", StringComparison.OrdinalIgnoreCase))
            {
                noSingleInstance = true;
                hasDebugCli = true;
                if (i + 1 < args.Count)
                {
                    string command = args[i + 1];
                    if (command.StartsWith("snapshot=", StringComparison.OrdinalIgnoreCase))
                    {
                        snapshotPath = command["snapshot=".Length..];
                        i++;
                    }
                    else if (command.StartsWith("log=", StringComparison.OrdinalIgnoreCase) &&
                             int.TryParse(command["log=".Length..], out int lines) &&
                             lines is > 0 and <= 5000)
                    {
                        logBurst = lines;
                        i++;
                    }
                    else if (command.StartsWith("page=", StringComparison.OrdinalIgnoreCase))
                    {
                        initialPage = command["page=".Length..];
                        i++;
                    }
                }
            }
        }

        return new AppEnvironment(
            isDebug,
            startMinimized,
            activationArgument,
            background,
            noSingleInstance,
            initialPage,
            snapshotPath,
            hasDebugCli,
            logBurst,
            debugResolution);
    }

    private static bool TryReadValue(IReadOnlyList<string> args, ref int index, string name, out string? value)
    {
        string arg = args[index];
        if (arg.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
        {
            value = arg[(name.Length + 1)..];
            return true;
        }

        if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase) && index + 1 < args.Count)
        {
            value = args[++index];
            return true;
        }

        value = null;
        return false;
    }
}
