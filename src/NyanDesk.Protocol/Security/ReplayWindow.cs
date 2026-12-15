namespace NyanDesk.Protocol.Security;

/// <summary>
/// Sliding replay window over 64-bit sequence numbers (Spec §13.3, 1024 packets).
/// A packet is accepted when its sequence is newer than the highest accepted one
/// or falls inside the window and has not been seen before.
/// </summary>
public sealed class ReplayWindow
{
    /// <summary>Default window size in packets.</summary>
    public const int DefaultSize = 1024;

    private readonly ulong[] _bits;
    private readonly int _size;
    private ulong _highest;
    private bool _hasValue;

    /// <summary>Creates a window holding <paramref name="size"/> sequence numbers.</summary>
    public ReplayWindow(int size = DefaultSize)
    {
        if (size <= 0 || size > 64 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "The window size must be between 1 and 65536.");
        }

        _size = size;
        _bits = new ulong[(size + 63) / 64];
    }

    /// <summary>Window size in packets.</summary>
    public int Size => _size;

    /// <summary>Highest accepted sequence, or 0 before the first packet.</summary>
    public ulong Highest => _highest;

    /// <summary>Tests whether <paramref name="sequence"/> would be accepted without recording it.</summary>
    public bool WouldAccept(ulong sequence)
    {
        if (!_hasValue || sequence > _highest)
        {
            return true;
        }

        ulong distance = _highest - sequence;
        return distance < (ulong)_size && !IsSet((int)distance);
    }

    /// <summary>
    /// Tests and records <paramref name="sequence"/>. Returns <c>false</c> when the
    /// packet is a duplicate or too old.
    /// </summary>
    public bool TryAccept(ulong sequence)
    {
        if (!_hasValue)
        {
            _hasValue = true;
            _highest = sequence;
            SetBit(0);
            return true;
        }

        if (sequence > _highest)
        {
            ulong shift = sequence - _highest;
            if (shift >= (ulong)_size)
            {
                Array.Clear(_bits);
            }
            else
            {
                ShiftLeft((int)shift);
            }

            _highest = sequence;
            SetBit(0);
            return true;
        }

        ulong distance = _highest - sequence;
        if (distance >= (ulong)_size)
        {
            return false;
        }

        int index = (int)distance;
        if (IsSet(index))
        {
            return false;
        }

        SetBit(index);
        return true;
    }

    /// <summary>Clears the window; used when a new key epoch starts.</summary>
    public void Reset()
    {
        Array.Clear(_bits);
        _highest = 0;
        _hasValue = false;
    }

    private bool IsSet(int index) => (_bits[index >> 6] & (1UL << (index & 63))) != 0;

    private void SetBit(int index) => _bits[index >> 6] |= 1UL << (index & 63);

    private void ShiftLeft(int shift)
    {
        int wordShift = shift >> 6;
        int bitShift = shift & 63;

        if (wordShift >= _bits.Length)
        {
            Array.Clear(_bits);
            return;
        }

        if (bitShift == 0)
        {
            for (int i = _bits.Length - 1; i >= 0; i--)
            {
                int source = i - wordShift;
                _bits[i] = source >= 0 ? _bits[source] : 0;
            }

            return;
        }

        for (int i = _bits.Length - 1; i >= 0; i--)
        {
            int source = i - wordShift;
            ulong low = source >= 0 ? _bits[source] : 0;
            ulong high = source - 1 >= 0 ? _bits[source - 1] : 0;
            _bits[i] = (low << bitShift) | (high >> (64 - bitShift));
        }
    }
}
