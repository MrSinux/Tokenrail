using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClaudeUsageMeter.Core;

namespace ClaudeUsageMeter.Services;

public enum DisplayMode { TrayPopup, TaskbarStrip, Both, Sidebar }

public sealed class SidebarPlacement
{
    /// <summary>Monitor device name, e.g. \\.\DISPLAY1. Empty means the primary monitor.</summary>
    public string Monitor { get; set; } = "";
    /// <summary>"Right" or "Left".</summary>
    public string Edge { get; set; } = "Right";
    /// <summary>Where the pill sits along the edge: 0 top, 1 bottom, 0.5 (or anything out of range) the middle.</summary>
    public double Offset { get; set; } = -1;
    /// <summary>Tuck into a slim tab when the pointer isn't on it.</summary>
    public bool Tuck { get; set; } = true;
}

/// <summary>
/// Which sources show on the sidebar and how spend is measured. Keys are never stored here:
/// they live in Windows Credential Manager (see Core.Secrets).
/// </summary>
public sealed class ProviderSettings
{
    /// <summary>Show the ChatGPT plan ring (Codex 5-hour and weekly limits) when Codex is installed.</summary>
    public bool CodexPlanEnabled { get; set; } = true;
    /// <summary>Empty means auto-detect (PATH, npm, or the ChatGPT editor extension's copy).</summary>
    public string? CodexCliPath { get; set; }
    /// <summary>The period API spend is measured over; budgets are per this period.</summary>
    public Core.Spend.SpendPeriod SpendPeriod { get; set; } = Core.Spend.SpendPeriod.Month;
    /// <summary>Budget in USD per API source id ("anthropic-api", "openai-api"). Missing or 0 means no budget.</summary>
    public Dictionary<string, decimal> Budgets { get; set; } = [];
    /// <summary>Optional fixed rate to also show ringgit (RM per US dollar). Null shows dollars only.</summary>
    public decimal? MyrPerUsd { get; set; }

    public decimal? BudgetFor(string id) => Budgets.TryGetValue(id, out var b) && b > 0 ? b : null;

    public void Normalize()
    {
        Budgets = (Budgets ?? []).Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        if (MyrPerUsd is <= 0) MyrPerUsd = null;
        if (string.IsNullOrWhiteSpace(CodexCliPath)) CodexCliPath = null;
        if (!Enum.IsDefined(SpendPeriod)) SpendPeriod = Core.Spend.SpendPeriod.Month;
    }
}

public sealed class StripPlacement
{
    /// <summary>Monitor device name, e.g. \\.\DISPLAY1.</summary>
    public string Monitor { get; set; } = "";
    /// <summary>Left edge of the strip as a fraction of the taskbar length (0..1), so it survives resolution changes.</summary>
    public double Offset { get; set; } = -1;
}

public sealed class AppSettings
{
    public const int MinRefreshMinutes = 1, MaxRefreshMinutes = 15, DefaultRefreshMinutes = 2;

    /// <summary>2 = the sidebar release. Older files are moved onto the sidebar once.</summary>
    public const int CurrentVersion = 2;
    public int Version { get; set; }

    public int RefreshMinutes { get; set; } = DefaultRefreshMinutes;
    public DisplayMode DisplayMode { get; set; } = DisplayMode.Sidebar;
    public SidebarPlacement Sidebar { get; set; } = new();
    /// <summary>Block keys hidden on the taskbar strip. Hidden-list (not shown-list) so new blocks appear by default.</summary>
    public List<string> StripHiddenBlocks { get; set; } = [];
    public bool AlertsEnabled { get; set; } = true;
    public List<int> AlertThresholds { get; set; } = [80, 95];
    /// <summary>Empty means auto-detect.</summary>
    public string? CliPath { get; set; }
    public StripPlacement Strip { get; set; } = new();
    public ProviderSettings Providers { get; set; } = new();
    /// <summary>Highest alert threshold already shown per block key, per reset.</summary>
    public Dictionary<string, AlertMark> AlertsShown { get; set; } = [];

    public void Normalize()
    {
        RefreshMinutes = Math.Clamp(RefreshMinutes, MinRefreshMinutes, MaxRefreshMinutes);
        AlertThresholds = AlertThresholds.Where(t => t is > 0 and <= 100).Distinct().OrderBy(t => t).ToList();
        StripHiddenBlocks ??= [];
        AlertsShown ??= [];
        Strip ??= new StripPlacement();
        Sidebar ??= new SidebarPlacement();
        Providers ??= new ProviderSettings();
        Providers.Normalize();
        if (!string.Equals(Sidebar.Edge, "Left", StringComparison.OrdinalIgnoreCase)) Sidebar.Edge = "Right";
        if (string.IsNullOrWhiteSpace(CliPath)) CliPath = null;
        if (Version < CurrentVersion)
        {
            // The sidebar replaces the tray popup and taskbar strip.
            DisplayMode = DisplayMode.Sidebar;
            Version = CurrentVersion;
        }
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tokenrail");

    public static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>Claude Usage Meter 1.x kept its settings here. Read once, never written, so 1.x keeps working.</summary>
    private static string LegacyFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeUsageMeter", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            var source = File.Exists(FilePath) ? FilePath : File.Exists(LegacyFilePath) ? LegacyFilePath : null;
            if (source is not null)
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(source), Json) ?? new AppSettings();
                s.Normalize();
                if (source != FilePath) Save(s);
                return s;
            }
        }
        catch (Exception)
        {
            // A broken file shouldn't stop the app; keep a copy for diagnosis and start fresh.
            try { File.Copy(FilePath, FilePath + ".broken", overwrite: true); } catch (Exception) { }
        }
        var fresh = new AppSettings();
        fresh.Normalize();
        return fresh;
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception)
        {
            // Settings are a convenience; never crash over them.
        }
    }
}
