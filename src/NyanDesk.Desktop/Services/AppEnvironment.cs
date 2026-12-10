namespace NyanDesk.Desktop.Services;

/// <summary>Command-line environment for the desktop shell.</summary>
public sealed class AppEnvironment
{
    private AppEnvironment(bool isDebug, bool startMinimized, string? activationArgument)
    {
        IsDebug = isDebug;
        StartMinimized = startMinimized;
        ActivationArgument = activationArgument;
    }

    /// <summary><c>--debug</c> was supplied; shows the Debug navigation page and badge.</summary>
    public bool IsDebug { get; }

    /// <summary><c>--minimized</c> or <c>--tray</c> was supplied.</summary>
    public bool StartMinimized { get; }

    /// <summary>Protocol activation URI, if any. Activations only bring the window forward.</summary>
    public string? ActivationArgument { get; }

    public static AppEnvironment Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        bool isDebug = false;
        bool startMinimized = false;
        string? activationArgument = null;

        foreach (string arg in args)
        {
            if (string.Equals(arg, "--debug", StringComparison.OrdinalIgnoreCase))
            {
                isDebug = true;
            }
            else if (string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(arg, "--tray", StringComparison.OrdinalIgnoreCase))
            {
                startMinimized = true;
            }
            else if (arg.StartsWith("nyandesk://", StringComparison.OrdinalIgnoreCase) ||
                     arg.StartsWith("xlrd://", StringComparison.OrdinalIgnoreCase))
            {
                activationArgument = arg;
            }
        }

        return new AppEnvironment(isDebug, startMinimized, activationArgument);
    }
}
