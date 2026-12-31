using System.Runtime.InteropServices;
using NyanDesk.Kernel.Input;
using NyanDesk.Protocol.Input;

namespace NyanDesk.Kernel.Windows;

/// <summary>
/// Existing Win32 SendInput input backend. It maps protocol input events to
/// mouse/keyboard INPUT records; unsupported event kinds return an explicit
/// failure instead of being silently dropped. Pending Windows verification.
/// </summary>
public sealed class SendInputInjectionBackend : IInputInjectionBackend
{
    /// <summary>Stable backend identifier.</summary>
    public const string StableId = "sendinput";

    /// <summary>Stable label.</summary>
    public const string StableLabel = "SendInput";

    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;

    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventRightDown = 0x0008;
    private const uint MouseEventRightUp = 0x0010;
    private const uint MouseEventMiddleDown = 0x0020;
    private const uint MouseEventMiddleUp = 0x0040;
    private const uint MouseEventXDown = 0x0080;
    private const uint MouseEventXUp = 0x0100;
    private const uint MouseEventWheel = 0x0800;
    private const uint MouseEventHorizontalWheel = 0x1000;
    private const uint MouseEventVirtualDesk = 0x4000;
    private const uint MouseEventAbsolute = 0x8000;

    private const uint KeyEventExtendedKey = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventUnicode = 0x0004;

    /// <inheritdoc />
    public InputBackendKind Kind => InputBackendKind.SendInput;

    /// <inheritdoc />
    public string Id => StableId;

    /// <inheritdoc />
    public string Label => StableLabel;

    /// <inheritdoc />
    public InputBackendProbe Probe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return InputBackendProbe.Unavailable(
                Kind,
                Id,
                Label,
                InputFailureReason.PlatformUnsupported,
                "仅 Windows 支持 SendInput");
        }

        return InputBackendProbe.Ready(Kind, Id, Label, "Win32 SendInput（待 Windows 验收）");
    }

    /// <inheritdoc />
    public InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);

        if (!OperatingSystem.IsWindows())
        {
            return InputInjectionResult.Failed(Kind, InputFailureReason.PlatformUnsupported, "仅 Windows 支持 SendInput");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return InputInjectionResult.Failed(Kind, InputFailureReason.InitializationFailed, "输入注入已取消");
        }

        if (events.Count == 0)
        {
            return InputInjectionResult.Ok(Kind, 0);
        }

        var inputs = new List<INPUT>(events.Count * 2);
        foreach (InputEvent inputEvent in events)
        {
            InputFailureReason error = AppendEvent(inputEvent, inputs);
            if (error != InputFailureReason.None)
            {
                return InputInjectionResult.Failed(
                    Kind,
                    error,
                    $"输入事件 {inputEvent.Kind} 无法映射到 SendInput");
            }
        }

        if (inputs.Count == 0)
        {
            return InputInjectionResult.Ok(Kind, events.Count);
        }

        INPUT[] buffer = [.. inputs];
        uint sent = SendInput((uint)buffer.Length, buffer, Marshal.SizeOf<INPUT>());
        if (sent != (uint)buffer.Length)
        {
            int win32 = Marshal.GetLastWin32Error();
            return InputInjectionResult.Failed(
                Kind,
                InputFailureReason.DeviceError,
                $"SendInput 注入不完整（{sent}/{buffer.Length}，Win32 错误 {win32}）");
        }

        return InputInjectionResult.Ok(Kind, events.Count);
    }

    private static InputFailureReason AppendEvent(InputEvent inputEvent, List<INPUT> inputs)
    {
        bool pressed = (inputEvent.Flags & InputEventFlags.Pressed) != 0;
        switch (inputEvent.Kind)
        {
            case InputEventKind.MouseMove:
                inputs.Add(MouseInput(new MOUSEINPUT
                {
                    dx = (inputEvent.Flags & InputEventFlags.Absolute) != 0
                        ? inputEvent.X
                        : unchecked((short)inputEvent.X),
                    dy = (inputEvent.Flags & InputEventFlags.Absolute) != 0
                        ? inputEvent.Y
                        : unchecked((short)inputEvent.Y),
                    dwFlags = MouseEventMove | ((inputEvent.Flags & InputEventFlags.Absolute) != 0
                        ? MouseEventAbsolute | MouseEventVirtualDesk
                        : 0),
                }));
                return InputFailureReason.None;

            case InputEventKind.MouseButton:
                return AppendMouseButtons(inputEvent.Buttons, pressed, inputs);

            case InputEventKind.Wheel:
                if (inputEvent.WheelVertical != 0)
                {
                    inputs.Add(MouseInput(new MOUSEINPUT
                    {
                        mouseData = unchecked((uint)inputEvent.WheelVertical),
                        dwFlags = MouseEventWheel,
                    }));
                }

                if (inputEvent.WheelHorizontal != 0)
                {
                    inputs.Add(MouseInput(new MOUSEINPUT
                    {
                        mouseData = unchecked((uint)inputEvent.WheelHorizontal),
                        dwFlags = MouseEventHorizontalWheel,
                    }));
                }

                return InputFailureReason.None;

            case InputEventKind.Key:
                if (inputEvent.KeyCode == 0 || inputEvent.KeyCode > ushort.MaxValue)
                {
                    return InputFailureReason.InvalidEvent;
                }

                inputs.Add(KeyboardInput(new KEYBDINPUT
                {
                    wVk = (ushort)inputEvent.KeyCode,
                    dwFlags = pressed ? 0u : KeyEventKeyUp,
                }));
                return InputFailureReason.None;

            case InputEventKind.Text:
                if (string.IsNullOrEmpty(inputEvent.Text))
                {
                    return InputFailureReason.InvalidEvent;
                }

                foreach (char character in inputEvent.Text)
                {
                    inputs.Add(KeyboardInput(new KEYBDINPUT
                    {
                        wScan = character,
                        dwFlags = KeyEventUnicode,
                    }));
                    inputs.Add(KeyboardInput(new KEYBDINPUT
                    {
                        wScan = character,
                        dwFlags = KeyEventUnicode | KeyEventKeyUp,
                    }));
                }

                return InputFailureReason.None;

            case InputEventKind.Touch:
            case InputEventKind.GamepadMap:
                return InputFailureReason.InvalidEvent;

            default:
                return InputFailureReason.InvalidEvent;
        }
    }

    private static InputFailureReason AppendMouseButtons(uint buttons, bool pressed, List<INPUT> inputs)
    {
        if (buttons == 0)
        {
            return InputFailureReason.InvalidEvent;
        }

        if ((buttons & 0x1u) != 0)
        {
            inputs.Add(MouseInput(new MOUSEINPUT { dwFlags = pressed ? MouseEventLeftDown : MouseEventLeftUp }));
        }

        if ((buttons & 0x2u) != 0)
        {
            inputs.Add(MouseInput(new MOUSEINPUT { dwFlags = pressed ? MouseEventRightDown : MouseEventRightUp }));
        }

        if ((buttons & 0x4u) != 0)
        {
            inputs.Add(MouseInput(new MOUSEINPUT { dwFlags = pressed ? MouseEventMiddleDown : MouseEventMiddleUp }));
        }

        if ((buttons & 0x8u) != 0)
        {
            inputs.Add(MouseInput(new MOUSEINPUT
            {
                mouseData = 1,
                dwFlags = pressed ? MouseEventXDown : MouseEventXUp,
            }));
        }

        if ((buttons & 0x10u) != 0)
        {
            inputs.Add(MouseInput(new MOUSEINPUT
            {
                mouseData = 2,
                dwFlags = pressed ? MouseEventXDown : MouseEventXUp,
            }));
        }

        return InputFailureReason.None;
    }

    private static INPUT MouseInput(MOUSEINPUT mouse) => new() { Type = InputMouse, Mouse = mouse };

    private static INPUT KeyboardInput(KEYBDINPUT keyboard) => new() { Type = InputKeyboard, Keyboard = keyboard };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint numberOfInputs, [In] INPUT[] inputs, int sizeOfInput);

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(8)]
        public MOUSEINPUT Mouse;

        [FieldOffset(8)]
        public KEYBDINPUT Keyboard;

        [FieldOffset(8)]
        public HARDWAREINPUT Hardware;
    }
}
