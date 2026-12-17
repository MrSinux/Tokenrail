namespace Tokenrail.Core;

/// <summary>
/// The value stored in the per-user Run key for "Start with Windows", and the rule that keeps it
/// pointing at the exe that is actually running when the app is moved or replaced by a newer copy.
/// </summary>
public static class AutostartEntry
{
    /// <summary>The Run key command for an exe: its full path, quoted.</summary>
    public static string CommandFor(string exePath) => $"\"{exePath}\"";

    /// <summary>True if the registered command already starts this exe.</summary>
    public static bool Matches(string? registered, string exePath)
    {
        if (string.IsNullOrWhiteSpace(registered)) return false;
        var path = registered.Trim();
        if (path.Length >= 2 && path[0] == '"')
        {
            var end = path.IndexOf('"', 1);
            path = end > 0 ? path[1..end] : path.Trim('"');
        }
        try
        {
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return string.Equals(path, exePath, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// The command to write so that an enabled autostart follows this exe, or null to leave the
    /// Run key alone: when autostart is off (no value), when it already points here, or when this
    /// process isn't the app's own exe (for example <c>dotnet Tokenrail.dll</c>).
    /// </summary>
    public static string? Repair(string? registered, string? exePath)
    {
        if (string.IsNullOrWhiteSpace(registered) || string.IsNullOrWhiteSpace(exePath)) return null;
        if (!IsAppExe(exePath)) return null;
        return Matches(registered, exePath) ? null : CommandFor(exePath);
    }

    /// <summary>What to do with the Run key on a plain launch.</summary>
    /// <param name="Write">The command to store under Tokenrail's value, or null to leave it.</param>
    /// <param name="RemoveLegacy">Delete Claude Usage Meter 1.x's value.</param>
    public sealed record Plan(string? Write, bool RemoveLegacy);

    /// <summary>
    /// Tokenrail replaces Claude Usage Meter 1.x. If 1.x started with Windows, Tokenrail does now
    /// instead, and 1.x's entry goes, so only one of them starts. An entry that doesn't start a
    /// ClaudeUsageMeter.exe isn't 1.x's and is left alone. Then the usual rule: an enabled entry
    /// follows this exe.
    /// </summary>
    public static Plan Migrate(string? registered, string? legacy, string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !IsAppExe(exePath)) return new(null, false);
        var fromV1 = !string.IsNullOrWhiteSpace(legacy) &&
                     string.Equals(Path.GetFileNameWithoutExtension(ExeOf(legacy)), "ClaudeUsageMeter", StringComparison.OrdinalIgnoreCase);
        var enabled = !string.IsNullOrWhiteSpace(registered) || fromV1;
        var write = enabled && !Matches(registered, exePath) ? CommandFor(exePath) : null;
        return new(write, fromV1);
    }

    private static bool IsAppExe(string exePath) =>
        string.Equals(Path.GetFileNameWithoutExtension(exePath), "Tokenrail", StringComparison.OrdinalIgnoreCase);

    /// <summary>The exe path in a Run key command, without quotes or arguments.</summary>
    private static string ExeOf(string command)
    {
        var path = command.Trim();
        if (path.Length >= 2 && path[0] == '"')
        {
            var end = path.IndexOf('"', 1);
            return end > 0 ? path[1..end] : path.Trim('"');
        }
        var exe = path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? path[..(exe + 4)] : path;
    }
}
