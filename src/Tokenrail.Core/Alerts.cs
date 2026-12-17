using System.Globalization;
using Tokenrail.Core.Spend;

namespace Tokenrail.Core;

public sealed class AlertMark
{
    public int Threshold { get; set; }
    /// <summary>The reset the alert belongs to; a new reset re-arms the alert.</summary>
    public DateTimeOffset? ResetsAt { get; set; }
}

/// <summary>Anything an alert can watch: a plan limit, or API spend against its budget.</summary>
/// <param name="Key">Stable bookkeeping key, unique across providers ("codex:weekly limit", "spend:openai-api").</param>
/// <param name="ResetsAt">When the limit or spend period starts over; a new one re-arms the alerts.</param>
public sealed record AlertSubject(string Key, string Label, double Percent, DateTimeOffset? ResetsAt);

public sealed record Alert(string BlockKey, string Label, int Threshold, double Percent, DateTimeOffset? ResetsAt);

/// <summary>
/// Decides when to notify: at most once per limit, per threshold, per reset period. Crossing two
/// thresholds between refreshes produces one alert for the higher one. Pure logic; the caller shows it.
/// </summary>
public static class AlertService
{
    /// <summary>Plan limits. Claude's blocks keep their plain keys; other plans pass a prefix such as "codex:".</summary>
    public static List<Alert> Evaluate(IReadOnlyList<UsageBlock> blocks, IReadOnlyList<int> thresholds, Dictionary<string, AlertMark> shown, string keyPrefix = "") =>
        Check(blocks.Select(b => new AlertSubject(keyPrefix + b.Key, b.Label, b.Percent, b.ResetsAt)).ToList(), thresholds, shown);

    public static List<Alert> Check(IReadOnlyList<AlertSubject> subjects, IReadOnlyList<int> thresholds, Dictionary<string, AlertMark> shown)
    {
        var alerts = new List<Alert>();
        if (thresholds.Count == 0) return alerts;
        var lowest = thresholds.Min();

        foreach (var b in subjects)
        {
            shown.TryGetValue(b.Key, out var mark);

            // A new reset period (the reset time moved on), or usage fell back below every threshold: re-arm.
            if (mark is not null && (IsNewPeriod(mark.ResetsAt, b.ResetsAt) || b.Percent < lowest))
            {
                shown.Remove(b.Key);
                mark = null;
            }

            var crossed = thresholds.Where(t => b.Percent >= t).DefaultIfEmpty(0).Max();
            if (crossed == 0) continue;
            if (mark is not null && mark.Threshold >= crossed) continue;

            shown[b.Key] = new AlertMark { Threshold = crossed, ResetsAt = b.ResetsAt };
            alerts.Add(new Alert(b.Key, b.Label, crossed, b.Percent, b.ResetsAt));
        }
        return alerts;
    }

    /// <summary>Reset times drift by a minute between reads; only a jump of an hour or more is a new period.</summary>
    private static bool IsNewPeriod(DateTimeOffset? before, DateTimeOffset? now) =>
        before is { } a && now is { } b && (b - a).Duration() > TimeSpan.FromHours(1);
}

public static class SpendAlerts
{
    /// <summary>Spend as a share of its budget, resetting when the spend period ends.</summary>
    public static AlertSubject Subject(string sourceId, string displayName, SpendReading reading, decimal budget, SpendPeriod period) =>
        new("spend:" + sourceId, displayName, budget > 0 ? (double)(reading.SpentUsd / budget * 100m) : 0,
            SpendPeriods.End(period, reading.From));
}

/// <summary>The words of an alert notification. No em dashes, no keys, nothing but the numbers.</summary>
public static class AlertText
{
    /// <param name="plan">"Claude" or "ChatGPT".</param>
    /// <param name="tool">The tool the limit belongs to, when it isn't the plan's own name ("Codex").</param>
    public static (string Title, string Body) Plan(string plan, Alert a, DateTimeOffset now, string? tool = null)
    {
        var title = $"{plan} plan at {Math.Round(a.Percent).ToString(CultureInfo.InvariantCulture)}%";
        var label = tool is null ? a.Label : $"{tool} {LowerFirst(a.Label)}";
        var body = label + (a.ResetsAt is { } at ? $" resets in {Countdown.Format(at - now)}." : ".");
        return (title, body);
    }

    public static (string Title, string Body) Spend(string displayName, Alert a, decimal spentUsd, decimal budgetUsd, SpendPeriod period)
    {
        var title = $"{displayName} at {Math.Round(a.Percent).ToString(CultureInfo.InvariantCulture)}% of budget";
        var when = period == SpendPeriod.Today ? "today" : "this month";
        return (title, $"{Usd(spentUsd)} of your {Usd(budgetUsd)} budget spent {when}.");
    }

    /// <summary>"$8.12", or "$10" for whole dollars.</summary>
    public static string Usd(decimal amount) =>
        "$" + (amount == Math.Round(amount) ? amount.ToString("0", CultureInfo.InvariantCulture) : amount.ToString("0.00", CultureInfo.InvariantCulture));

    private static string LowerFirst(string s) =>
        s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;
}
