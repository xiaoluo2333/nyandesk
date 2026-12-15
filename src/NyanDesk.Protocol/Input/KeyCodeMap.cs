namespace NyanDesk.Protocol.Input;

/// <summary>
/// Windows virtual-key codes used by the nd/1 input channel. Only keys that map
/// deterministically across Windows and browsers are listed; unknown names return
/// <see cref="VirtualKeys.None"/>.
/// </summary>
public static class VirtualKeys
{
    /// <summary>No key.</summary>
    public const uint None = 0;

    /// <summary>Backspace.</summary>
    public const uint Back = 0x08;

    /// <summary>Tab.</summary>
    public const uint Tab = 0x09;

    /// <summary>Enter.</summary>
    public const uint Return = 0x0D;

    /// <summary>Shift.</summary>
    public const uint Shift = 0x10;

    /// <summary>Control.</summary>
    public const uint Control = 0x11;

    /// <summary>Alt.</summary>
    public const uint Menu = 0x12;

    /// <summary>Pause.</summary>
    public const uint Pause = 0x13;

    /// <summary>Caps Lock.</summary>
    public const uint Capital = 0x14;

    /// <summary>Escape.</summary>
    public const uint Escape = 0x1B;

    /// <summary>Space.</summary>
    public const uint Space = 0x20;

    /// <summary>Page Up.</summary>
    public const uint Prior = 0x21;

    /// <summary>Page Down.</summary>
    public const uint Next = 0x22;

    /// <summary>End.</summary>
    public const uint End = 0x23;

    /// <summary>Home.</summary>
    public const uint Home = 0x24;

    /// <summary>Left arrow.</summary>
    public const uint Left = 0x25;

    /// <summary>Up arrow.</summary>
    public const uint Up = 0x26;

    /// <summary>Right arrow.</summary>
    public const uint Right = 0x27;

    /// <summary>Down arrow.</summary>
    public const uint Down = 0x28;

    /// <summary>Print Screen.</summary>
    public const uint Snapshot = 0x2C;

    /// <summary>Insert.</summary>
    public const uint Insert = 0x2D;

    /// <summary>Delete.</summary>
    public const uint Delete = 0x2E;

    /// <summary>Left Windows key.</summary>
    public const uint LeftWindows = 0x5B;

    /// <summary>Right Windows key.</summary>
    public const uint RightWindows = 0x5C;

    /// <summary>Application key.</summary>
    public const uint Apps = 0x5D;

    /// <summary>Numpad 0.</summary>
    public const uint NumPad0 = 0x60;

    /// <summary>Numpad 9.</summary>
    public const uint NumPad9 = 0x69;

    /// <summary>Multiply.</summary>
    public const uint Multiply = 0x6A;

    /// <summary>Add.</summary>
    public const uint Add = 0x6B;

    /// <summary>Subtract.</summary>
    public const uint Subtract = 0x6D;

    /// <summary>Decimal.</summary>
    public const uint Decimal = 0x6E;

    /// <summary>Divide.</summary>
    public const uint Divide = 0x6F;

    /// <summary>F1.</summary>
    public const uint F1 = 0x70;

    /// <summary>F5.</summary>
    public const uint F5 = 0x74;

    /// <summary>F24.</summary>
    public const uint F24 = 0x87;

    /// <summary>Num Lock.</summary>
    public const uint NumLock = 0x90;

    /// <summary>Scroll Lock.</summary>
    public const uint Scroll = 0x91;

    /// <summary>Left Shift.</summary>
    public const uint LeftShift = 0xA0;

    /// <summary>Right Shift.</summary>
    public const uint RightShift = 0xA1;

    /// <summary>Left Control.</summary>
    public const uint LeftControl = 0xA2;

    /// <summary>Right Control.</summary>
    public const uint RightControl = 0xA3;

    /// <summary>Left Alt.</summary>
    public const uint LeftMenu = 0xA4;

    /// <summary>Right Alt.</summary>
    public const uint RightMenu = 0xA5;

    /// <summary>OEM semicolon.</summary>
    public const uint OemSemicolon = 0xBA;

    /// <summary>OEM plus.</summary>
    public const uint OemPlus = 0xBB;

    /// <summary>OEM comma.</summary>
    public const uint OemComma = 0xBC;

    /// <summary>OEM minus.</summary>
    public const uint OemMinus = 0xBD;

    /// <summary>OEM period.</summary>
    public const uint OemPeriod = 0xBE;

    /// <summary>OEM question mark.</summary>
    public const uint OemQuestion = 0xBF;

    /// <summary>OEM tilde.</summary>
    public const uint OemTilde = 0xC0;

    /// <summary>OEM open bracket.</summary>
    public const uint OemOpenBrackets = 0xDB;

    /// <summary>OEM backslash.</summary>
    public const uint OemPipe = 0xDC;

    /// <summary>OEM close bracket.</summary>
    public const uint OemCloseBrackets = 0xDD;

    /// <summary>OEM quote.</summary>
    public const uint OemQuotes = 0xDE;
}

/// <summary>Maps portable key names (browser <c>KeyboardEvent.key</c>/<c>code</c>) to virtual keys.</summary>
public static class KeyCodeMap
{
    private static readonly Dictionary<string, uint> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = VirtualKeys.Back,
        ["Tab"] = VirtualKeys.Tab,
        ["Enter"] = VirtualKeys.Return,
        ["Escape"] = VirtualKeys.Escape,
        ["Esc"] = VirtualKeys.Escape,
        ["Space"] = VirtualKeys.Space,
        ["PageUp"] = VirtualKeys.Prior,
        ["PageDown"] = VirtualKeys.Next,
        ["End"] = VirtualKeys.End,
        ["Home"] = VirtualKeys.Home,
        ["ArrowLeft"] = VirtualKeys.Left,
        ["Left"] = VirtualKeys.Left,
        ["ArrowUp"] = VirtualKeys.Up,
        ["Up"] = VirtualKeys.Up,
        ["ArrowRight"] = VirtualKeys.Right,
        ["Right"] = VirtualKeys.Right,
        ["ArrowDown"] = VirtualKeys.Down,
        ["Down"] = VirtualKeys.Down,
        ["Insert"] = VirtualKeys.Insert,
        ["Delete"] = VirtualKeys.Delete,
        ["PrintScreen"] = VirtualKeys.Snapshot,
        ["Pause"] = VirtualKeys.Pause,
        ["CapsLock"] = VirtualKeys.Capital,
        ["NumLock"] = VirtualKeys.NumLock,
        ["ScrollLock"] = VirtualKeys.Scroll,
        ["ShiftLeft"] = VirtualKeys.LeftShift,
        ["ShiftRight"] = VirtualKeys.RightShift,
        ["ControlLeft"] = VirtualKeys.LeftControl,
        ["ControlRight"] = VirtualKeys.RightControl,
        ["AltLeft"] = VirtualKeys.LeftMenu,
        ["AltRight"] = VirtualKeys.RightMenu,
        ["MetaLeft"] = VirtualKeys.LeftWindows,
        ["MetaRight"] = VirtualKeys.RightWindows,
        ["Semicolon"] = VirtualKeys.OemSemicolon,
        ["Equal"] = VirtualKeys.OemPlus,
        ["Comma"] = VirtualKeys.OemComma,
        ["Minus"] = VirtualKeys.OemMinus,
        ["Period"] = VirtualKeys.OemPeriod,
        ["Slash"] = VirtualKeys.OemQuestion,
        ["Backquote"] = VirtualKeys.OemTilde,
        ["BracketLeft"] = VirtualKeys.OemOpenBrackets,
        ["Backslash"] = VirtualKeys.OemPipe,
        ["BracketRight"] = VirtualKeys.OemCloseBrackets,
        ["Quote"] = VirtualKeys.OemQuotes,
    };

    /// <summary>Resolves a key name; returns <see cref="VirtualKeys.None"/> when unknown.</summary>
    public static uint FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return VirtualKeys.None;
        }

        string trimmed = name.Trim();

        if (Named.TryGetValue(trimmed, out uint named))
        {
            return named;
        }

        if (trimmed.Length == 1)
        {
            return FromCharacter(trimmed[0]);
        }

        // "KeyA" (browser KeyboardEvent.code) and "Digit1".
        if (trimmed.Length == 4 && trimmed.StartsWith("Key", StringComparison.OrdinalIgnoreCase))
        {
            return FromCharacter(trimmed[3]);
        }

        if (trimmed.Length == 6 && trimmed.StartsWith("Digit", StringComparison.OrdinalIgnoreCase) &&
            char.IsAsciiDigit(trimmed[5]))
        {
            return (uint)('0' + (trimmed[5] - '0'));
        }

        if (trimmed.Length is 2 or 3 && (trimmed[0] is 'F' or 'f') &&
            int.TryParse(trimmed.AsSpan(1), out int function) && function is >= 1 and <= 24)
        {
            return VirtualKeys.F1 + (uint)(function - 1);
        }

        return VirtualKeys.None;
    }

    /// <summary>Maps a single character to a virtual key.</summary>
    public static uint FromCharacter(char value)
    {
        if (value is >= 'a' and <= 'z')
        {
            return (uint)char.ToUpperInvariant(value);
        }

        if (value is >= 'A' and <= 'Z')
        {
            return value;
        }

        if (value is >= '0' and <= '9')
        {
            return value;
        }

        return value switch
        {
            ' ' => VirtualKeys.Space,
            ';' => VirtualKeys.OemSemicolon,
            '=' => VirtualKeys.OemPlus,
            ',' => VirtualKeys.OemComma,
            '-' => VirtualKeys.OemMinus,
            '.' => VirtualKeys.OemPeriod,
            '/' => VirtualKeys.OemQuestion,
            '`' => VirtualKeys.OemTilde,
            '[' => VirtualKeys.OemOpenBrackets,
            '\\' => VirtualKeys.OemPipe,
            ']' => VirtualKeys.OemCloseBrackets,
            '\'' => VirtualKeys.OemQuotes,
            '\n' => VirtualKeys.Return,
            '\t' => VirtualKeys.Tab,
            _ => VirtualKeys.None,
        };
    }
}
