using System.Windows;
using Microsoft.Win32;
using Tokenrail.Core;

namespace Tokenrail.Services;

/// <summary>
/// Light or dark. The sidebar, its menu and the About window use what you picked in Settings (Auto
/// follows Windows' mode for apps). The tray icon always follows the taskbar it sits on.
/// </summary>
public sealed class ThemeService
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private string _choice = Appearance.Auto;
    private bool _applied;

    /// <summary>What everything of ours is drawn in.</summary>
    public bool Dark { get; private set; } = true;
    public bool TaskbarDark { get; private set; } = true;

    public event Action? Changed;

    /// <summary>Dev/screenshot override: "light" or "dark", whatever Windows and Settings say.</summary>
    public string? Override { get; set; }

    /// <summary>Windows' own modes, for apps and for the taskbar. --check puts its own in.</summary>
    internal Func<(bool AppsDark, bool TaskbarDark)> WindowsModes { get; set; } =
        () => (!ReadFlag("AppsUseLightTheme", false), !ReadFlag("SystemUsesLightTheme", false));

    /// <summary>Auto, Light or Dark: from Settings, or tried out while Settings are open.</summary>
    public void Use(string? choice)
    {
        _choice = Appearance.Normalize(choice);
        Refresh();
    }

    public void Refresh()
    {
        var (appsDark, taskbarDark) = WindowsModes();
        var dark = Appearance.IsDark(Override ?? _choice, appsDark);
        if (Override is not null) taskbarDark = dark;
        if (_applied && dark == Dark && taskbarDark == TaskbarDark) return;
        if (!_applied || dark != Dark) Apply(dark);
        _applied = true;
        Dark = dark;
        TaskbarDark = taskbarDark;
        Changed?.Invoke();
    }

    private static bool ReadFlag(string name, bool fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(name) is int v ? v != 0 : fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private static void Apply(bool dark)
    {
        var uri = new Uri(dark ? "Themes/Colors.Dark.xaml" : "Themes/Colors.Light.xaml", UriKind.Relative);
        var dicts = Application.Current.Resources.MergedDictionaries;
        var colors = new ResourceDictionary { Source = uri };
        if (dicts.Count > 0 && dicts[0].Source?.OriginalString.StartsWith("Themes/Colors.", StringComparison.Ordinal) == true)
            dicts[0] = colors;
        else
            dicts.Insert(0, colors);
    }
}
