using System.Runtime.InteropServices;

namespace NyanDesk.Desktop.Services;

/// <summary>One supported display resolution.</summary>
public readonly record struct DisplayMode(int Width, int Height)
{
    public double AspectRatio => Height > 0 ? Width / (double)Height : 0;

    public string Label => $"{Width} × {Height}";
}

/// <summary>Display resolution and DPI scale snapshot of the local device.</summary>
public sealed record DeviceDisplayInfo(
    bool Known,
    DisplayMode? Current,
    IReadOnlyList<DisplayMode> Modes,
    int ScalePercent)
{
    public static DeviceDisplayInfo Unknown { get; } = new(false, null, [], 0);
}

/// <summary>
/// Reads the primary display's physical current resolution, supported resolution list
/// and DPI scale through Win32 display APIs (the desktop process is PerMonitorV2).
/// </summary>
public sealed class DeviceDisplayService
{
    private const int EnumCurrentSettings = -1;
    private const int LogPixelsX = 88;
    private const int MaxModeEnumeration = 512;

    /// <summary>Queries the current primary display geometry.</summary>
    public DeviceDisplayInfo Query()
    {
        DisplayMode? current = null;
        var modes = new List<DisplayMode>();
        try
        {
            var currentMode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
            if (EnumDisplaySettingsW(null, EnumCurrentSettings, ref currentMode) &&
                currentMode.PelsWidth > 0 && currentMode.PelsHeight > 0)
            {
                current = new DisplayMode((int)currentMode.PelsWidth, (int)currentMode.PelsHeight);
            }

            if (current is not null)
            {
                for (int index = 0; index < MaxModeEnumeration; index++)
                {
                    var candidate = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
                    if (!EnumDisplaySettingsW(null, index, ref candidate))
                    {
                        break;
                    }

                    if (candidate.PelsWidth == 0 || candidate.PelsHeight == 0)
                    {
                        continue;
                    }

                    var mode = new DisplayMode((int)candidate.PelsWidth, (int)candidate.PelsHeight);
                    if (!modes.Contains(mode))
                    {
                        modes.Add(mode);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or MarshalDirectiveException)
        {
            current = null;
            modes.Clear();
        }

        if (current is null)
        {
            return DeviceDisplayInfo.Unknown;
        }

        if (!modes.Contains(current.Value))
        {
            modes.Add(current.Value);
        }

        modes.Sort(static (left, right) =>
            left.Width != right.Width ? right.Width.CompareTo(left.Width) : right.Height.CompareTo(left.Height));
        return new DeviceDisplayInfo(true, current, modes, ReadScalePercent());
    }

    private static int ReadScalePercent()
    {
        try
        {
            uint dpi = GetDpiForSystem();
            if (dpi >= 96)
            {
                return (int)Math.Round(dpi * 100.0 / 96.0);
            }
        }
        catch (EntryPointNotFoundException)
        {
        }
        catch (DllNotFoundException)
        {
        }

        try
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc != IntPtr.Zero)
            {
                int dpi = GetDeviceCaps(dc, LogPixelsX);
                ReleaseDC(IntPtr.Zero, dc);
                if (dpi >= 96)
                {
                    return (int)Math.Round(dpi * 100.0 / 96.0);
                }
            }
        }
        catch (EntryPointNotFoundException)
        {
        }
        catch (DllNotFoundException)
        {
        }

        return 100;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(string? deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int index);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;

        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }
}
