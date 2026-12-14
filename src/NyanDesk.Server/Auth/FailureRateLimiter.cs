using System.Collections.Concurrent;

namespace NyanDesk.Server.Auth;

/// <summary>
/// Fixed-window failure limiter keyed by client IP and device code. Five failed
/// logins inside five minutes block further attempts with HTTP 429.
/// </summary>
public sealed class FailureRateLimiter
{
    private readonly int _maxFailures;
    private readonly TimeSpan _window;
    private readonly ConcurrentDictionary<string, FailureWindow> _windows = new(StringComparer.Ordinal);

    /// <summary>Creates a limiter using <see cref="ServerOptions.MaxLoginFailures"/> and the failure window.</summary>
    public FailureRateLimiter(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _maxFailures = options.MaxLoginFailures;
        _window = options.FailureWindow;
    }

    /// <summary>Returns whether further attempts for <paramref name="key"/> are blocked.</summary>
    public bool IsBlocked(string key, DateTimeOffset now)
    {
        if (!_windows.TryGetValue(key, out FailureWindow? window))
        {
            return false;
        }

        lock (window.Sync)
        {
            if (now - window.Start >= _window)
            {
                _windows.TryRemove(new KeyValuePair<string, FailureWindow>(key, window));
                return false;
            }

            return window.Count >= _maxFailures;
        }
    }

    /// <summary>Counts one failure for <paramref name="key"/>.</summary>
    public void RecordFailure(string key, DateTimeOffset now)
    {
        FailureWindow window = _windows.GetOrAdd(key, static (_, start) => new FailureWindow(start), now);
        lock (window.Sync)
        {
            if (now - window.Start >= _window)
            {
                window.Start = now;
                window.Count = 0;
            }

            window.Count++;
        }
    }

    /// <summary>Clears the failure history for <paramref name="key"/> after a success.</summary>
    public void Reset(string key) => _windows.TryRemove(key, out _);

    private sealed class FailureWindow(DateTimeOffset start)
    {
        public object Sync { get; } = new();

        public DateTimeOffset Start { get; set; } = start;

        public int Count { get; set; }
    }
}
