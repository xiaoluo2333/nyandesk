using System.Runtime.InteropServices;
using NyanDesk.Kernel.Capture;

namespace NyanDesk.Kernel.Windows;

/// <summary>One Win32 monitor with its native handle for Windows capture APIs.</summary>
internal sealed record MonitorRecord(IntPtr Handle, DisplayDescriptor Display);

/// <summary>Enumerates Windows monitors through user32 so all sources share one layout model.</summary>
internal static class Win32DisplayEnumerator
{
    private const uint MonitorInfoPrimary = 0x00000001;

    private static readonly IntPtr PerMonitorAwareV2 = new(-4);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        IntPtr hdc,
        IntPtr clip,
        MonitorEnumProc callback,
        IntPtr data);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "EnumDisplayDevicesW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(
        string? device,
        uint deviceNumber,
        ref DisplayDevice deviceInfo,
        uint flags);

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;

        public uint StateFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceId;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    /// <summary>Returns attached monitors sorted with the primary output first, then by origin.</summary>
    public static IReadOnlyList<MonitorRecord> Enumerate(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var records = new List<MonitorRecord>();
        // Win32 monitor coordinates are virtualized in DPI-unaware processes; force
        // physical pixels for this thread so enumerated geometry matches the desktop.
        IntPtr previousDpiContext = IntPtr.Zero;
        try
        {
            previousDpiContext = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        }
        catch (EntryPointNotFoundException)
        {
        }

        try
        {
            var callback = new MonitorEnumProc((monitor, _, _, _) =>
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return false;
                }

                MonitorInfoEx info = new() { Size = Marshal.SizeOf<MonitorInfoEx>() };
                if (!GetMonitorInfo(monitor, ref info))
                {
                    return true;
                }

                string outputName = string.IsNullOrWhiteSpace(info.DeviceName) ? $"display-{records.Count}" : info.DeviceName;
                string adapterName = ResolveAdapterName(outputName);
                DisplayDescriptor display = new(
                    Index: (uint)records.Count,
                    OutputName: outputName,
                    AdapterName: adapterName,
                    Width: Math.Max(0, info.Monitor.Right - info.Monitor.Left),
                    Height: Math.Max(0, info.Monitor.Bottom - info.Monitor.Top),
                    Left: info.Monitor.Left,
                    Top: info.Monitor.Top,
                    IsPrimary: (info.Flags & MonitorInfoPrimary) != 0,
                    IsVirtual: false);
                records.Add(new MonitorRecord(monitor, display));
                return true;
            });

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            GC.KeepAlive(callback);
        }
        finally
        {
            if (previousDpiContext != IntPtr.Zero)
            {
                _ = SetThreadDpiAwarenessContext(previousDpiContext);
            }
        }

        // Re-index after sorting so callers can address displays deterministically.
        List<MonitorRecord> ordered = records
            .OrderByDescending(static record => record.Display.IsPrimary)
            .ThenBy(static record => record.Display.Left)
            .ThenBy(static record => record.Display.Top)
            .Select(static (record, index) => record with { Display = record.Display with { Index = (uint)index } })
            .ToList();
        return ordered;
    }

    private static string ResolveAdapterName(string outputName)
    {
        DisplayDevice device = new() { Size = Marshal.SizeOf<DisplayDevice>() };
        if (EnumDisplayDevices(outputName, 0, ref device, 0) && !string.IsNullOrWhiteSpace(device.DeviceString))
        {
            return device.DeviceString;
        }

        return "Windows Display";
    }
}
