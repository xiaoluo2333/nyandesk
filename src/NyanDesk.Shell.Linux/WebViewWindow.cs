using System.Runtime.InteropServices;

namespace NyanDesk.Shell.Linux;

/// <summary>
/// Native GTK 3 window that hosts WebKit2GTK. The Linux shell deliberately keeps no
/// managed UI toolkit: the window only points WebKit at the loopback bridge, and the
/// interface itself is the shared web bundle.
/// </summary>
internal static class WebViewWindow
{
    private const string GtkLibrary = "gtk-3";
    private const string GObjectLibrary = "gobject-2.0";
    private const string WebKitLibrary = "webkit2gtk";

    private static readonly SignalHandler DestroyHandler = OnDestroy;
    private static int _resolverInstalled;

    /// <summary>Describes why a created window is unavailable, if any.</summary>
    public static bool TryRun(string url, string title, out string error)
    {
        error = string.Empty;
        if (!OperatingSystem.IsLinux())
        {
            error = "原生 WebView 窗口只在 Linux 上可用。";
            return false;
        }

        try
        {
            EnsureResolver();
            RunCore(url, title);
            return true;
        }
        catch (DllNotFoundException ex)
        {
            error = $"缺少 GTK3/WebKit2GTK 运行库（{ex.Message}）。可安装 libgtk-3-0 与 libwebkit2gtk-4.1-0。";
            return false;
        }
        catch (EntryPointNotFoundException ex)
        {
            error = $"GTK3/WebKit2GTK 版本不匹配（{ex.Message}）。";
            return false;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void RunCore(string url, string title)
    {
        // gtk_init_check returns 0 instead of terminating when no display is reachable,
        // so a headless session can fall back to the browser console.
        IntPtr argvArray = Marshal.AllocHGlobal(IntPtr.Size);
        IntPtr argv = Marshal.AllocHGlobal(IntPtr.Size);
        int argc = 0;
        int initialized;
        try
        {
            Marshal.WriteIntPtr(argvArray, IntPtr.Zero);
            Marshal.WriteIntPtr(argv, argvArray);
            initialized = Gtk.InitCheck(ref argc, argv);
        }
        finally
        {
            Marshal.FreeHGlobal(argv);
            Marshal.FreeHGlobal(argvArray);
        }

        if (initialized == 0)
        {
            throw new InvalidOperationException("无法连接到显示服务器（DISPLAY / WAYLAND_DISPLAY 不可用）。");
        }

        IntPtr window = Gtk.WindowNew(topLevel: 0);
        Gtk.WindowSetTitle(window, title);
        Gtk.WindowSetDefaultSize(window, 1120, 800);

        IntPtr view = WebKit.WebViewNew();
        // Mark requests from the desktop WebView so the server-side admin console can
        // reject them in code (the host also blocks /admin locally).
        IntPtr settings = WebKit.WebViewGetSettings(view);
        if (settings != IntPtr.Zero)
        {
            WebKit.SettingsSetUserAgent(settings, "NyanDeskHost/1.0 (Linux WebKitGTK)");
        }

        Gtk.ContainerAdd(window, view);
        GObject.SignalConnectData(
            window,
            "destroy",
            Marshal.GetFunctionPointerForDelegate(DestroyHandler),
            IntPtr.Zero,
            IntPtr.Zero,
            0);

        Gtk.WidgetShowAll(window);
        WebKit.WebViewLoadUri(view, url);
        Gtk.RunEventLoop();
    }

    private static void OnDestroy(IntPtr instance, IntPtr data) => Gtk.QuitEventLoop();

    private static void EnsureResolver()
    {
        if (Interlocked.Exchange(ref _resolverInstalled, 1) == 1)
        {
            return;
        }

        NativeLibrary.SetDllImportResolver(typeof(WebViewWindow).Assembly, Resolve);
    }

    private static IntPtr Resolve(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath) =>
        libraryName switch
        {
            GtkLibrary => Load("libgtk-3.so.0"),
            GObjectLibrary => Load("libgobject-2.0.so.0"),
            WebKitLibrary => Load("libwebkit2gtk-4.1.so.0", "libwebkit2gtk-4.0.so.0"),
            _ => IntPtr.Zero,
        };

    private static IntPtr Load(params string[] candidates)
    {
        foreach (string candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, out IntPtr handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SignalHandler(IntPtr instance, IntPtr data);

    private static class Gtk
    {
        [DllImport(GtkLibrary, EntryPoint = "gtk_init_check", ExactSpelling = true)]
        internal static extern int InitCheck(ref int argc, IntPtr argv);

        [DllImport(GtkLibrary, EntryPoint = "gtk_window_new", ExactSpelling = true)]
        internal static extern IntPtr WindowNew(int topLevel);

        [DllImport(GtkLibrary, EntryPoint = "gtk_window_set_title", ExactSpelling = true)]
        internal static extern void WindowSetTitle(IntPtr window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);

        [DllImport(GtkLibrary, EntryPoint = "gtk_window_set_default_size", ExactSpelling = true)]
        internal static extern void WindowSetDefaultSize(IntPtr window, int width, int height);

        [DllImport(GtkLibrary, EntryPoint = "gtk_container_add", ExactSpelling = true)]
        internal static extern void ContainerAdd(IntPtr container, IntPtr widget);

        [DllImport(GtkLibrary, EntryPoint = "gtk_widget_show_all", ExactSpelling = true)]
        internal static extern void WidgetShowAll(IntPtr widget);

        [DllImport(GtkLibrary, EntryPoint = "gtk_main", ExactSpelling = true)]
        internal static extern void RunEventLoop();

        [DllImport(GtkLibrary, EntryPoint = "gtk_main_quit", ExactSpelling = true)]
        internal static extern void QuitEventLoop();
    }

    private static class GObject
    {
        [DllImport(GObjectLibrary, EntryPoint = "g_signal_connect_data", ExactSpelling = true)]
        internal static extern ulong SignalConnectData(
            IntPtr instance,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string detailedSignal,
            IntPtr handler,
            IntPtr data,
            IntPtr destroyData,
            int connectFlags);
    }

    private static class WebKit
    {
        [DllImport(WebKitLibrary, EntryPoint = "webkit_web_view_new", ExactSpelling = true)]
        internal static extern IntPtr WebViewNew();

        [DllImport(WebKitLibrary, EntryPoint = "webkit_web_view_load_uri", ExactSpelling = true)]
        internal static extern void WebViewLoadUri(IntPtr webView, [MarshalAs(UnmanagedType.LPUTF8Str)] string uri);

        [DllImport(WebKitLibrary, EntryPoint = "webkit_web_view_get_settings", ExactSpelling = true)]
        internal static extern IntPtr WebViewGetSettings(IntPtr webView);

        [DllImport(WebKitLibrary, EntryPoint = "webkit_settings_set_user_agent", ExactSpelling = true)]
        internal static extern void SettingsSetUserAgent(
            IntPtr settings,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string userAgent);
    }
}
