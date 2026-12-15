namespace NyanDesk.Protocol.Input;

/// <summary>
/// Tracks pressed keys and mouse buttons so a session can release everything on
/// disconnect or approval revocation (Spec §17.8).
/// </summary>
public sealed class InputStateTracker
{
    private readonly HashSet<uint> _pressedKeys = [];
    private uint _buttonMask;

    /// <summary>Keys currently held down.</summary>
    public IReadOnlyCollection<uint> PressedKeys => _pressedKeys;

    /// <summary>Mouse buttons currently held down.</summary>
    public uint Buttons => _buttonMask;

    /// <summary>Updates state from one event.</summary>
    public void Track(InputEvent inputEvent)
    {
        ArgumentNullException.ThrowIfNull(inputEvent);

        if (inputEvent.Kind == InputEventKind.Key)
        {
            if ((inputEvent.Flags & InputEventFlags.Pressed) != 0)
            {
                _pressedKeys.Add(inputEvent.KeyCode);
            }
            else
            {
                _pressedKeys.Remove(inputEvent.KeyCode);
            }
        }
        else if (inputEvent.Kind == InputEventKind.MouseButton)
        {
            _buttonMask = (inputEvent.Flags & InputEventFlags.Pressed) != 0
                ? _buttonMask | inputEvent.Buttons
                : _buttonMask & ~inputEvent.Buttons;
        }
        else if (inputEvent.Kind == InputEventKind.Touch &&
                 (inputEvent.Flags & InputEventFlags.TouchEnd) != 0)
        {
            _buttonMask &= ~inputEvent.Buttons;
        }
    }

    /// <summary>Builds key-up and button-up events for everything still held and clears state.</summary>
    public IReadOnlyList<InputEvent> ReleaseAll()
    {
        var events = new List<InputEvent>(_pressedKeys.Count + 1);

        foreach (uint key in _pressedKeys.Order())
        {
            events.Add(new InputEvent
            {
                Kind = InputEventKind.Key,
                Flags = InputEventFlags.None,
                KeyCode = key,
            });
        }

        if (_buttonMask != 0)
        {
            events.Add(new InputEvent
            {
                Kind = InputEventKind.MouseButton,
                Flags = InputEventFlags.None,
                Buttons = _buttonMask,
            });
        }

        _pressedKeys.Clear();
        _buttonMask = 0;
        return events;
    }

    /// <summary>Clears tracked state without producing events.</summary>
    public void Reset()
    {
        _pressedKeys.Clear();
        _buttonMask = 0;
    }
}

/// <summary>
/// Token bucket limiting input datagrams per session. The host drops excess events
/// and counts them instead of disconnecting (Spec §17.8).
/// </summary>
public sealed class InputRateLimiter
{
    private readonly double _eventsPerSecond;
    private readonly double _burst;
    private double _tokens;
    private long _lastTimestamp = long.MinValue;

    /// <summary>Creates a limiter.</summary>
    public InputRateLimiter(double eventsPerSecond = 4000, int burst = 256)
    {
        if (eventsPerSecond <= 0 || burst <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(eventsPerSecond));
        }

        _eventsPerSecond = eventsPerSecond;
        _burst = burst;
        _tokens = burst;
    }

    /// <summary>Number of events dropped so far.</summary>
    public long DroppedEvents { get; private set; }

    /// <summary>Attempts to spend <paramref name="count"/> tokens at <paramref name="timestamp"/>.</summary>
    public bool TryAcquire(int count, long? timestamp = null)
    {
        if (count <= 0)
        {
            return true;
        }

        long now = timestamp ?? System.Diagnostics.Stopwatch.GetTimestamp();
        if (_lastTimestamp == long.MinValue)
        {
            _lastTimestamp = now;
        }
        else
        {
            double elapsed = (now - _lastTimestamp) / (double)System.Diagnostics.Stopwatch.Frequency;
            _lastTimestamp = now;
            _tokens = Math.Min(_burst, _tokens + (elapsed * _eventsPerSecond));
        }

        if (_tokens < count)
        {
            DroppedEvents += count;
            return false;
        }

        _tokens -= count;
        return true;
    }
}
