using System.Text.RegularExpressions;

namespace ClaudeUsageMeter.Core.Codex;

/// <summary>
/// Finds OpenAI's Codex CLI: a configured path first, then PATH, then the usual install locations,
/// then the copy bundled with the ChatGPT (Codex) editor extension, newest version first.
/// </summary>
public static partial class CodexLocator
{
    public static string? Locate(string? configuredPath = null)
    {
        foreach (var candidate in Candidates(configuredPath))
        {
            if (CliLocator.IsUsable(candidate)) return candidate;
        }
        return null;
    }

    public static IEnumerable<string> Candidates(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
            yield return Environment.ExpandEnvironmentVariables(configuredPath.Trim().Trim('"'));

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string cleanDir;
            try { cleanDir = Environment.ExpandEnvironmentVariables(dir.Trim('"')); }
            catch (Exception) { continue; }
            foreach (var name in new[] { "codex.exe", "codex.cmd" })
            {
                string full;
                try { full = Path.Combine(cleanDir, name); }
                catch (ArgumentException) { continue; }
                yield return full;
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(appData, "npm", "codex.cmd");                 // npm global install
        yield return Path.Combine(localAppData, "pnpm", "codex.cmd");
        yield return Path.Combine(home, "scoop", "shims", "codex.exe");

        foreach (var editorDir in new[] { ".vscode", ".vscode-insiders", ".cursor", ".windsurf", ".vscodium" })
        {
            foreach (var exe in BundledInExtensions(Path.Combine(home, editorDir, "extensions"))) yield return exe;
        }
    }

    /// <summary>codex.exe inside openai.chatgpt-* extension folders, newest version first.</summary>
    public static IEnumerable<string> BundledInExtensions(string extensionsRoot)
    {
        string[] dirs;
        try
        {
            if (!Directory.Exists(extensionsRoot)) yield break;
            dirs = Directory.GetDirectories(extensionsRoot, "openai.chatgpt-*");
        }
        catch (Exception) { yield break; }

        foreach (var dir in OrderByVersionDescending(dirs))
        {
            yield return Path.Combine(dir, "bin", "windows-x86_64", "codex.exe");
        }
    }

    [GeneratedRegex(@"openai\.chatgpt-(?<v>\d+(?:\.\d+){1,3})", RegexOptions.IgnoreCase)]
    private static partial Regex ExtensionVersion();

    public static IEnumerable<string> OrderByVersionDescending(IEnumerable<string> extensionDirs) =>
        extensionDirs
            .Select(d => (dir: d, ver: ParseVersion(Path.GetFileName(d.TrimEnd('\\', '/')))))
            .OrderByDescending(x => x.ver)
            .Select(x => x.dir);

    private static Version ParseVersion(string folderName)
    {
        var m = ExtensionVersion().Match(folderName);
        return m.Success && Version.TryParse(m.Groups["v"].Value, out var v) ? v : new Version(0, 0);
    }
}
