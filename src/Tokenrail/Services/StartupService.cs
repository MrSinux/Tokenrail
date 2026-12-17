using Tokenrail.Core;
using Microsoft.Win32;

namespace Tokenrail.Services;

/// <summary>"Start with Windows" through the per-user Run key (no admin needed).</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Tokenrail";
    /// <summary>Claude Usage Meter 1.x's value. Tokenrail takes it over on its first plain launch.</summary>
    private const string LegacyValueName = "ClaudeUsageMeter";

    private static string ExePath => Environment.ProcessPath ?? "";

    private static string? Registered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) as string;
    }

    public static bool IsEnabled()
    {
        try
        {
            return AutostartEntry.Matches(Registered(), ExePath);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled) key.SetValue(ValueName, AutostartEntry.CommandFor(ExePath));
            else if (key.GetValue(ValueName) is not null) key.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// If Start with Windows is on but registered for another path (the exe was moved, or a newer
    /// copy was saved somewhere else), point it at this exe. Claude Usage Meter 1.x's entry moves
    /// over to Tokenrail's. Does nothing when it is off.
    /// </summary>
    public static void FollowCurrentExe()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            var plan = AutostartEntry.Migrate(key.GetValue(ValueName) as string, key.GetValue(LegacyValueName) as string, Environment.ProcessPath);
            if (plan.Write is { } command) key.SetValue(ValueName, command);
            if (plan.RemoveLegacy) key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
        }
        catch (Exception)
        {
            // Not critical: the menu shows Start with Windows as off and the user can turn it on.
        }
    }
}
