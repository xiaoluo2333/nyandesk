using System.Globalization;
using System.Text;

namespace NyanDesk.Shell.Linux;

/// <summary>
/// Append-only host log file (<c>&lt;data&gt;/host.log</c>). The settings log tab
/// reads this file through the bridge instead of receiving IPC pushes.
/// </summary>
internal sealed class HostLogFile
{
    private const long MaxFileBytes = 4 * 1024 * 1024;

    private readonly string _filePath;
    private readonly object _gate = new();

    public HostLogFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public string FilePath => _filePath;

    public void Append(
        DateTimeOffset timestamp,
        LogLevel level,
        string category,
        string message,
        Exception? exception)
    {
        string line = FormatLine(timestamp, level, category, message, exception);
        lock (_gate)
        {
            try
            {
                string? directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                if (File.Exists(_filePath) && new FileInfo(_filePath).Length > MaxFileBytes)
                {
                    File.Move(_filePath, _filePath + ".1", overwrite: true);
                }

                var options = new FileStreamOptions
                {
                    Mode = FileMode.Append,
                    Access = FileAccess.Write,
                    Share = FileShare.ReadWrite,
                };
                using var stream = new FileStream(_filePath, options);
                byte[] bytes = Encoding.UTF8.GetBytes(line.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Logging must never break the host UI.
            }
        }
    }

    public IReadOnlyList<string> ReadRecent(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    return [];
                }

                string[] all = File.ReadAllLines(_filePath);
                if (all.Length <= limit)
                {
                    return all;
                }

                return [.. all[(all.Length - limit)..]];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    private static string FormatLine(
        DateTimeOffset timestamp,
        LogLevel level,
        string category,
        string message,
        Exception? exception)
    {
        string levelText = level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Critical => "CRT",
            _ => "INF",
        };

        var builder = new StringBuilder();
        builder.Append(timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
        builder.Append(" [").Append(levelText).Append("] ");
        builder.Append(category).Append(": ").Append(message);
        if (exception is not null)
        {
            builder.Append('\n').Append(exception);
        }

        return builder.ToString();
    }
}

/// <summary>Logger provider that mirrors host logs into <see cref="HostLogFile"/>.</summary>
internal sealed class HostLogLoggerProvider : ILoggerProvider
{
    private readonly HostLogFile _file;
    private readonly LogLevel _minimumLevel;

    public HostLogLoggerProvider(HostLogFile file, LogLevel minimumLevel)
    {
        _file = file;
        _minimumLevel = minimumLevel;
    }

    public ILogger CreateLogger(string categoryName) => new HostLogLogger(_file, _minimumLevel, categoryName);

    public void Dispose()
    {
    }

    private sealed class HostLogLogger : ILogger
    {
        private readonly HostLogFile _file;
        private readonly LogLevel _minimumLevel;
        private readonly string _category;

        public HostLogLogger(HostLogFile file, LogLevel minimumLevel, string category)
        {
            _file = file;
            _minimumLevel = minimumLevel;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && logLevel >= _minimumLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            _file.Append(DateTimeOffset.UtcNow, logLevel, _category, formatter(state, exception), exception);
        }
    }
}
