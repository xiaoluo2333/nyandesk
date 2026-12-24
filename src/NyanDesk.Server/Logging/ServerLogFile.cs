using System.Globalization;
using System.Text;
using NyanDesk.Server.Admin;

namespace NyanDesk.Server.Logging;

/// <summary>
/// Append-only plain-text server log file under the data directory. Every line is
/// flushed immediately and pushed to connected admin server-log pages.
/// </summary>
public sealed class ServerLogFile
{
    private const long MaxFileBytes = 4 * 1024 * 1024;

    private readonly string _filePath;
    private readonly AdminServerLogHub _hub;
    private readonly object _gate = new();

    /// <summary>Creates the log file writer.</summary>
    public ServerLogFile(string filePath, AdminServerLogHub hub)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(hub);
        _filePath = Path.GetFullPath(filePath);
        _hub = hub;
    }

    /// <summary>Absolute path of the server log file.</summary>
    public string FilePath => _filePath;

    /// <summary>Appends one log line (and optional exception) to the file and live hub.</summary>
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
                    ServerDataLayout.EnsureDirectory(directory);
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
                byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return;
            }
        }

        _hub.Publish(line);
    }

    /// <summary>Reads the most recent lines from the server log file in chronological order.</summary>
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
            LogLevel.Trace or LogLevel.Debug => "DBG",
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

/// <summary>ASP.NET Core logger provider that mirrors logs into <see cref="ServerLogFile"/>.</summary>
public sealed class ServerLogLoggerProvider : ILoggerProvider
{
    private readonly ServerLogFile _file;

    /// <summary>Creates the provider.</summary>
    public ServerLogLoggerProvider(ServerLogFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        _file = file;
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new ServerLogLogger(_file, categoryName);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private sealed class ServerLogLogger : ILogger
    {
        private readonly ServerLogFile _file;
        private readonly string _category;

        public ServerLogLogger(ServerLogFile file, string category)
        {
            _file = file;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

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

            string message = formatter(state, exception);
            _file.Append(DateTimeOffset.UtcNow, logLevel, _category, message, exception);
        }
    }
}
