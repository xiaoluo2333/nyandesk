using System.Globalization;
using System.Text;

namespace NyanDesk.Desktop.Services;

/// <summary>Log severity written to the on-disk desktop log.</summary>
public enum LogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
}

/// <summary>
/// File logger for the desktop shell. Lines are appended to
/// <c>%LOCALAPPDATA%\NyanDesk\logs\desktop.log</c> (override the folder with
/// <c>NYANDESK_LOG_DIR</c>, the rotation threshold with <c>NYANDESK_LOG_MAX_BYTES</c>).
/// When debugcli is active every level (including Debug/Trace) is forced on and the
/// Settings · 日志 tab shows that override; otherwise the default level is Information.
/// </summary>
public static class FileLog
{
    private const long DefaultMaxBytes = 1024 * 1024;
    private const int MaxRotatedFiles = 20;
    private static readonly object Sync = new();
    private static long _maxBytes = DefaultMaxBytes;

    /// <summary>Directory that holds the desktop log files.</summary>
    public static string LogDirectory
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable("NYANDESK_LOG_DIR");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return Path.GetFullPath(configured);
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NyanDesk",
                "logs");
        }
    }

    /// <summary>Active log file (rotated copies use <c>desktop-yyyyMMdd-HHmmss-fff.log</c>).</summary>
    public static string ActiveLogPath => Path.Combine(LogDirectory, "desktop.log");

    /// <summary>Lowest level that is written.</summary>
    public static LogLevel EffectiveLevel { get; private set; } = LogLevel.Information;

    /// <summary>True when debugcli forced all levels on.</summary>
    public static bool LevelOverriddenByDebugCli { get; private set; }

    /// <summary>Display label for the effective level shown in Settings · 日志.</summary>
    public static string EffectiveLevelLabel => LevelOverriddenByDebugCli ? "ALL" : "Information";

    /// <summary>Applies the level policy for this launch.</summary>
    public static void Configure(bool debugCli)
    {
        LevelOverriddenByDebugCli = debugCli;
        EffectiveLevel = debugCli ? LogLevel.Trace : LogLevel.Information;
        _maxBytes = ReadMaxBytes();
    }

    public static void Trace(string message) => Write(LogLevel.Trace, message);

    public static void Debug(string message) => Write(LogLevel.Debug, message);

    public static void Info(string message) => Write(LogLevel.Information, message);

    public static void Warn(string message) => Write(LogLevel.Warning, message);

    public static void Error(string message) => Write(LogLevel.Error, message);

    /// <summary>Formats and appends one line; failures never propagate to callers.</summary>
    public static void Write(LogLevel level, string message)
    {
        if (level < EffectiveLevel)
        {
            return;
        }

        string singleLine = (message ?? string.Empty).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " | ", StringComparison.Ordinal);
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{LevelText(level)}] {singleLine}{Environment.NewLine}");
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDirectory);
                RotateIfNeeded();
                File.AppendAllText(ActiveLogPath, line, Encoding.UTF8);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string LevelText(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRACE",
        LogLevel.Debug => "DEBUG",
        LogLevel.Information => "INFO",
        LogLevel.Warning => "WARN",
        LogLevel.Error => "ERROR",
        _ => "INFO",
    };

    private static void RotateIfNeeded()
    {
        if (!File.Exists(ActiveLogPath))
        {
            return;
        }

        long length = new FileInfo(ActiveLogPath).Length;
        if (length < _maxBytes)
        {
            return;
        }

        string rotated = Path.Combine(LogDirectory, $"desktop-{DateTime.Now:yyyyMMdd-HHmmss-fff}.log");
        File.Move(ActiveLogPath, rotated, overwrite: true);
        PruneRotated();
    }

    private static void PruneRotated()
    {
        try
        {
            string[] files = Directory.GetFiles(LogDirectory, "desktop-*.log");
            if (files.Length <= MaxRotatedFiles)
            {
                return;
            }

            Array.Sort(files, (left, right) => File.GetLastWriteTimeUtc(right).CompareTo(File.GetLastWriteTimeUtc(left)));
            for (int i = MaxRotatedFiles; i < files.Length; i++)
            {
                File.Delete(files[i]);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static long ReadMaxBytes()
    {
        string? configured = Environment.GetEnvironmentVariable("NYANDESK_LOG_MAX_BYTES");
        return long.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) && value >= 1024
            ? value
            : DefaultMaxBytes;
    }
}
