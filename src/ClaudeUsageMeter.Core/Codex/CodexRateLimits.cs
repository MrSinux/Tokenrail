using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClaudeUsageMeter.Core.Codex;

/// <summary>
/// Turns Codex's account/rateLimits/read answer into usage blocks. Windows are named by their
/// length (300 minutes = 5-hour, 10080 = weekly), never by their slot, because the slots
/// ("primary", "secondary") don't fix which window is which.
/// These are the ChatGPT plan's Codex limits, not ChatGPT chat-message limits (those have no API).
/// </summary>
public static partial class CodexRateLimits
{
    public static UsageSnapshot Interpret(CodexRpcResult rpc, DateTimeOffset now)
    {
        if (rpc.TimedOut)
            return Fail(UsageStatus.Timeout, now, "Codex didn't answer in time. Will try again at the next refresh.");

        if (rpc.ResultJson is null)
        {
            // The JSON-RPC error decides; stderr (which can hold routine log lines) only when there is none.
            var text = (string.IsNullOrWhiteSpace(rpc.ErrorMessage) ? rpc.StdErrTail : rpc.ErrorMessage).Trim();
            if (SignedOutHint().IsMatch(text))
                return Fail(UsageStatus.LoggedOut, now, "Codex isn't signed in with ChatGPT. Sign in from the ChatGPT extension in VS Code, or run codex login.");
            if (OfflineHint().IsMatch(text))
                return Fail(UsageStatus.Offline, now, "Can't reach ChatGPT right now. Check your connection.");
            if (text.Contains("usageUnavailable", StringComparison.OrdinalIgnoreCase))
                return Fail(UsageStatus.Error, now, "Codex couldn't read the limits right now. Will try again at the next refresh.");
            return Fail(UsageStatus.Error, now, text.Length == 0 ? "Codex gave no answer." : $"Codex said: \"{Short(text, 140)}\"");
        }

        try
        {
            using var doc = JsonDocument.Parse(rpc.ResultJson);
            return FromResult(doc.RootElement, now);
        }
        catch (JsonException)
        {
            return Fail(UsageStatus.FormatChanged, now, "Couldn't read Codex's answer.");
        }
    }

    /// <summary>Pure parse of the result object. Public for tests.</summary>
    public static UsageSnapshot FromResult(JsonElement result, DateTimeOffset now)
    {
        // Prefer the "codex" entry of rateLimitsByLimitId, fall back to rateLimits.
        JsonElement limits = default;
        if (result.TryGetProperty("rateLimitsByLimitId", out var byId) && byId.ValueKind == JsonValueKind.Object &&
            byId.TryGetProperty("codex", out var codex) && codex.ValueKind == JsonValueKind.Object)
            limits = codex;
        else if (result.TryGetProperty("rateLimits", out var rl) && rl.ValueKind == JsonValueKind.Object)
            limits = rl;
        if (limits.ValueKind != JsonValueKind.Object)
            return Fail(UsageStatus.FormatChanged, now, "Codex answered, but without any limits.");

        var windows = new List<(int Minutes, double Percent, DateTimeOffset? ResetsAt)>();
        foreach (var slot in new[] { "primary", "secondary", "tertiary" })
        {
            if (!limits.TryGetProperty(slot, out var w) || w.ValueKind != JsonValueKind.Object) continue;
            if (!w.TryGetProperty("usedPercent", out var p) || p.ValueKind != JsonValueKind.Number) continue;
            var minutes = w.TryGetProperty("windowDurationMins", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : 0;
            DateTimeOffset? resets = w.TryGetProperty("resetsAt", out var r) && r.ValueKind == JsonValueKind.Number
                ? DateTimeOffset.FromUnixTimeSeconds(r.GetInt64())
                : null;
            windows.Add((minutes, Math.Clamp(p.GetDouble(), 0, 100), resets));
        }
        if (windows.Count == 0)
            return Fail(UsageStatus.FormatChanged, now, "Codex answered, but without any limits.");

        var blocks = new List<UsageBlock>();
        foreach (var w in windows.OrderBy(w => w.Minutes <= 0 ? int.MaxValue : w.Minutes))
        {
            var label = LabelFor(w.Minutes);
            var n = 2;
            while (blocks.Any(b => b.Label == label)) label = $"{LabelFor(w.Minutes)} ({n++})";
            var resetText = w.ResetsAt is { } at ? at.ToLocalTime().ToString("MMM d, h:mmtt", CultureInfo.InvariantCulture).ToLowerInvariant() : "";
            blocks.Add(new UsageBlock(label, w.Percent, resetText, w.ResetsAt));
        }

        var plan = limits.TryGetProperty("planType", out var pt) && pt.ValueKind == JsonValueKind.String ? PlanName(pt.GetString()) : null;
        return new UsageSnapshot(UsageStatus.Ok, blocks, now, PlanName: plan);
    }

    /// <summary>"5-hour limit", "Weekly limit", "Daily limit", "3-day limit", "90-minute limit".</summary>
    public static string LabelFor(int minutes) => minutes switch
    {
        10080 => "Weekly limit",
        1440 => "Daily limit",
        <= 0 => "Limit",
        _ when minutes % 1440 == 0 => $"{minutes / 1440}-day limit",
        _ when minutes % 60 == 0 => $"{minutes / 60}-hour limit",
        _ => $"{minutes}-minute limit",
    };

    /// <summary>"plus" to "ChatGPT Plus".</summary>
    public static string? PlanName(string? planType)
    {
        if (string.IsNullOrWhiteSpace(planType)) return null;
        var t = planType.Trim().Replace('_', ' ');
        return "ChatGPT " + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant());
    }

    [GeneratedRegex(@"auth|sign ?in|log ?in|not logged|unauthori[sz]ed|\b401\b|credential", RegexOptions.IgnoreCase)]
    private static partial Regex SignedOutHint();

    [GeneratedRegex(@"network|offline|timed? ?out|connect|dns|getaddrinfo|unreachable", RegexOptions.IgnoreCase)]
    private static partial Regex OfflineHint();

    private static UsageSnapshot Fail(UsageStatus status, DateTimeOffset now, string reason) => new(status, [], now, reason);

    private static string Short(string s, int max)
    {
        var line = s.Split('\n')[0].Trim();
        return line.Length <= max ? line : line[..(max - 3)].TrimEnd() + "...";
    }
}

/// <summary>Reads the ChatGPT plan's Codex limits through the Codex CLI. Polled like Claude Code's /usage.</summary>
public sealed class CodexPlanReader : IPlanReader
{
    public string? ConfiguredCliPath { get; set; }
    public TimeSpan Timeout { get; set; } = CodexAppServer.DefaultTimeout;

    /// <summary>Screenshot/demo mode: interpret these results in turn instead of running the CLI.</summary>
    public IReadOnlyList<CodexRpcResult>? DemoResults { get; set; }
    private int _demoIndex;

    public string? LastCliPath { get; private set; }

    public async Task<UsageSnapshot> ReadAsync(CancellationToken cancel = default)
    {
        if (DemoResults is { Count: > 0 } demo)
            return CodexRateLimits.Interpret(demo[_demoIndex++ % demo.Count], DateTimeOffset.Now);

        var cli = CodexLocator.Locate(ConfiguredCliPath);
        LastCliPath = cli;
        if (cli is null)
            return new UsageSnapshot(UsageStatus.CliNotFound, [], DateTimeOffset.Now,
                "Codex wasn't found. Install the ChatGPT extension for VS Code or the Codex CLI, then sign in with ChatGPT.");
        try
        {
            var rpc = await CodexAppServer.ReadRateLimitsAsync(cli, Timeout, cancel).ConfigureAwait(false);
            return CodexRateLimits.Interpret(rpc, DateTimeOffset.Now);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ClaudeCli.IsStartFailure(ex))
        {
            return new UsageSnapshot(UsageStatus.CliNotFound, [], DateTimeOffset.Now, $"Couldn't start Codex ({ex.Message.Trim()}).");
        }
        catch (Exception ex)
        {
            return new UsageSnapshot(UsageStatus.Error, [], DateTimeOffset.Now, $"Running Codex failed ({ex.Message.Trim()}).");
        }
    }
}
