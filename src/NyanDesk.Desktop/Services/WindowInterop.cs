using System.Runtime.InteropServices;

namespace NyanDesk.Desktop.Services;

/// <summary>Snapshot of window placement flags used as the per-launch acceptance check.</summary>
public sealed record WindowSelfCheck(
    long ExStyle,
    bool HasNoActivate,
    bool HasToolWindow,
    bool IsTopMost,
    int Left,
    int Top,
    int Right,
    int Bottom,
    bool IsForeground,
    bool IsIconic,
    bool IsVisible);

/// <summary>
/// Win32 window helpers used for unattended debug launches. Background windows are
/// shown without activation, never take focus, are never topmost, keep the normal
/// z-order and keep the taskbar entry (no <c>WS_EX_TOOLWINDOW</c>); minimizing would
/// stop rendering, so the window stays visible.
/// </summary>
public static class WindowInterop
{
    public const int GwlExStyle = -20;
    public const long WsExTopMost = 0x00000008L;
    public const long WsExToolWindow = 0x00000080L;
    public const long WsExNoActivate = 0x08000000L;
    public const int SwShowNoActivate = 4;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    /// <summary>
    /// Shows an already created window without activating it: adds
    /// <c>WS_EX_NOACTIVATE</c> only (normal taskbar entry and normal z-order are
    /// preserved), then shows it non-minimized with <c>SW_SHOWNOACTIVATE</c>.
    /// </summary>
    public static void ShowInBackground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        long exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle |= WsExNoActivate;
        exStyle &= ~WsExTopMost;
        exStyle &= ~WsExToolWindow;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle));
        ShowWindow(hwnd, SwShowNoActivate);
    }

    /// <summary>Reads the extended style, rectangle and foreground ownership for assertions.</summary>
    public static WindowSelfCheck Inspect(IntPtr hwnd)
    {
        long exStyle = hwnd == IntPtr.Zero ? 0 : GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        GetWindowRect(hwnd, out NativeRect rect);
        IntPtr foreground = GetForegroundWindow();
        return new WindowSelfCheck(
            exStyle,
            (exStyle & WsExNoActivate) != 0,
            (exStyle & WsExToolWindow) != 0,
            (exStyle & WsExTopMost) != 0,
            rect.Left,
            rect.Top,
            rect.Right,
            rect.Bottom,
            foreground == hwnd,
            IsIconic(hwnd),
            IsWindowVisible(hwnd));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
