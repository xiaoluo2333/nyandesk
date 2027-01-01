using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace NyanDesk.Desktop.Services;

/// <summary>
/// Resolves tokens from the recovered WinUI skin (App.xaml theme dictionaries) for the
/// element's effective theme. XAML uses <c>{ThemeResource ...}</c>; code-behind uses this
/// helper so both follow the native <see cref="ElementTheme"/> switch.
/// </summary>
public static class Skin
{
    /// <summary>Looks up a brush token (e.g. <c>AccentBrush</c>) for <paramref name="theme"/>.</summary>
    public static Brush Brush(string key, ElementTheme theme)
    {
        string dictionaryKey = theme == ElementTheme.Dark ? "Default" : "Light";
        var dictionary = (ResourceDictionary)Application.Current.Resources.ThemeDictionaries[dictionaryKey];
        return (Brush)dictionary[key];
    }
}
