using Microsoft.UI.Xaml;

namespace NyanDesk.Desktop.Services;

/// <summary>User-selectable appearance mode for the desktop shell.</summary>
public enum AppearanceMode
{
    /// <summary>Follow the Windows app theme and react live when it changes.</summary>
    System = 0,

    /// <summary>Always use the light theme.</summary>
    Light = 1,

    /// <summary>Always use the dark theme.</summary>
    Dark = 2,
}

/// <summary>
/// Persists the appearance preference to <c>%LOCALAPPDATA%\NyanDesk\appearance.txt</c>
/// and maps it to WinUI's native <see cref="ElementTheme"/>, so light/dark switching
/// is handled by the framework instead of custom color overrides. The default is the
/// light baseline skin; follow-system and dark remain available in Settings.
/// </summary>
public static class AppearanceSettings
{
    private static readonly object Sync = new();

    /// <summary>Per-user appearance preference file.</summary>
    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NyanDesk",
        "appearance.txt");

    /// <summary>Preference loaded at startup (or last saved in this process).</summary>
    public static AppearanceMode Mode { get; private set; } = AppearanceMode.Light;

    /// <summary>Reads the persisted preference; falls back to the light baseline when missing or invalid.</summary>
    public static AppearanceMode Load()
    {
        lock (Sync)
        {
            Mode = AppearanceMode.Light;
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string text = File.ReadAllText(SettingsPath).Trim();
                    if (Enum.TryParse(text, ignoreCase: true, out AppearanceMode parsed) && Enum.IsDefined(parsed))
                    {
                        Mode = parsed;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Mode = AppearanceMode.Light;
            }

            return Mode;
        }
    }

    /// <summary>Persists the preference and remembers it as the current mode.</summary>
    public static bool Save(AppearanceMode mode)
    {
        lock (Sync)
        {
            Mode = mode;
            try
            {
                string? directory = Path.GetDirectoryName(SettingsPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(SettingsPath, mode.ToString().ToLowerInvariant());
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                FileLog.Warn($"外观设置写入失败：{ex.Message}");
                return false;
            }
        }
    }

    /// <summary>Maps the preference to WinUI's native theme enum (<c>Default</c> follows the system).</summary>
    public static ElementTheme ToElementTheme(AppearanceMode mode) => mode switch
    {
        AppearanceMode.Light => ElementTheme.Light,
        AppearanceMode.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// <summary>Chinese label for the preference, used in logs and status text.</summary>
    public static string Label(AppearanceMode mode) => mode switch
    {
        AppearanceMode.Light => "浅色",
        AppearanceMode.Dark => "深色",
        _ => "跟随系统",
    };
}
