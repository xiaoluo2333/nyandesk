using System.Text;
using System.Text.Json;

namespace NyanDesk.Server.Storage;

/// <summary>
/// Append-only JSON-lines audit log used when no PostgreSQL database is
/// configured. Every record is one line so a crash can at worst truncate the
/// last event.
/// </summary>
public sealed class JsonAuditStore : IAuditStore, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    /// <summary>Creates a store writing to <paramref name="filePath"/>.</summary>
    public JsonAuditStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    /// <inheritdoc />
    public async Task WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        ObjectDisposedException.ThrowIf(_disposed, this);

        string line = JsonSerializer.Serialize(auditEvent, SerializerOptions);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                ServerDataLayout.EnsureDirectory(directory);
            }

            bool created = !File.Exists(_filePath);
            var options = new FileStreamOptions
            {
                Mode = FileMode.Append,
                Access = FileAccess.Write,
                Share = FileShare.Read,
                Options = FileOptions.Asynchronous,
            };

            await using (var stream = new FileStream(_filePath, options))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (created && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    _filePath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditEvent>> ReadRecentAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!File.Exists(_filePath))
        {
            return [];
        }

        var events = new List<AuditEvent>();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (string line in await File.ReadAllLinesAsync(_filePath, cancellationToken).ConfigureAwait(false))
            {
                if (line.Length == 0)
                {
                    continue;
                }

                try
                {
                    AuditEvent? parsed = JsonSerializer.Deserialize<AuditEvent>(line, SerializerOptions);
                    if (parsed is not null)
                    {
                        events.Add(parsed);
                    }
                }
                catch (JsonException)
                {
                    // A torn final line is ignored rather than failing the read.
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        events.Reverse();
        return events.Count <= limit ? events : [.. events.Take(limit)];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }
}
