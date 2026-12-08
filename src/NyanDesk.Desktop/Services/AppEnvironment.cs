using NyanDesk.Core.Devices;

namespace NyanDesk.Desktop.Services;

/// <summary>Command-line environment for the desktop shell.</summary>
public sealed class AppEnvironment
{
    private AppEnvironment(bool isDebug, bool startMinimized, string? activationArgument, string? connectCode)
    {
        IsDebug = isDebug;
        StartMinimized = startMinimized;
        ActivationArgument = activationArgument;
        ConnectCode = connectCode;
    }

    /// <summary><c>--debug</c> was supplied; shows the Debug navigation page and badge.</summary>
    public bool IsDebug { get; }

    /// <summary><c>--minimized</c> or <c>--tray</c> was supplied.</summary>
    public bool StartMinimized { get; }

    /// <summary>Protocol activation URI, if any.</summary>
    public string? ActivationArgument { get; }

    /// <summary>Validated 9-digit device code extracted from the activation URI.</summary>
    public string? ConnectCode { get; }

    public static AppEnvironment Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        bool isDebug = false;
        bool startMinimized = false;
        string? activationArgument = null;
        string? connectCode = null;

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
                connectCode = TryExtractCode(arg);
            }
        }

        return new AppEnvironment(isDebug, startMinimized, activationArgument, connectCode);
    }

    /// <summary>Extracts a valid device code from a <c>nyandesk://connect?code=...</c> URI.</summary>
    public static string? TryExtractCode(string? uriText)
    {
        if (string.IsNullOrWhiteSpace(uriText) ||
            !Uri.TryCreate(uriText.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return null;
        }

        if (!string.Equals(uri.Scheme, "nyandesk", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, "xlrd", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        foreach (string pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = pair.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            string key = Uri.UnescapeDataString(pair[..separator]);
            if (!string.Equals(key, "code", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string value = Uri.UnescapeDataString(pair[(separator + 1)..]);
            return DeviceCode.TryParse(value, out DeviceCode code) ? code.ToCompactString() : null;
        }

        return null;
    }
}
