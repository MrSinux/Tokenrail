namespace Tokenrail.Core;

/// <summary>
/// The sidebar's look: follow Windows, or always light, or always dark. Kept as a word in the
/// settings file, so a word this version doesn't know means "follow Windows" and never breaks it.
/// </summary>
public static class Appearance
{
    public const string Auto = "Auto", Light = "Light", Dark = "Dark";

    public static string Normalize(string? choice) =>
        string.Equals(choice?.Trim(), Light, StringComparison.OrdinalIgnoreCase) ? Light
        : string.Equals(choice?.Trim(), Dark, StringComparison.OrdinalIgnoreCase) ? Dark
        : Auto;

    public static bool IsDark(string? choice, bool windowsIsDark) =>
        Normalize(choice) switch { Light => false, Dark => true, _ => windowsIsDark };
}
