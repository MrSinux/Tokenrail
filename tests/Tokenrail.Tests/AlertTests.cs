using Tokenrail.Core;
using Tokenrail.Core.Spend;

namespace Tokenrail.Tests;

public class AlertTests
{
    private static readonly DateTimeOffset Reset1 = new(2026, 11, 12, 1, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset Reset2 = Reset1.AddDays(7);
    private static readonly int[] Thresholds = [80, 95];

    private static UsageBlock Week(double pct, DateTimeOffset? reset = null) =>
        new("Current week (all models)", pct, "", reset ?? Reset1);

    [Fact]
    public void Below_thresholds_no_alert()
    {
        var shown = new Dictionary<string, AlertMark>();
        Assert.Empty(AlertService.Evaluate([Week(79.9)], Thresholds, shown));
    }

    [Fact]
    public void Each_threshold_fires_once_per_reset()
    {
        var shown = new Dictionary<string, AlertMark>();
        var a = Assert.Single(AlertService.Evaluate([Week(81)], Thresholds, shown));
        Assert.Equal(80, a.Threshold);
        Assert.Empty(AlertService.Evaluate([Week(83)], Thresholds, shown));
        var b = Assert.Single(AlertService.Evaluate([Week(96)], Thresholds, shown));
        Assert.Equal(95, b.Threshold);
        Assert.Empty(AlertService.Evaluate([Week(99)], Thresholds, shown));
    }

    [Fact]
    public void Jumping_past_both_gives_one_alert_for_the_higher()
    {
        var shown = new Dictionary<string, AlertMark>();
        var a = Assert.Single(AlertService.Evaluate([Week(97)], Thresholds, shown));
        Assert.Equal(95, a.Threshold);
        Assert.Empty(AlertService.Evaluate([Week(97)], Thresholds, shown));
    }

    [Fact]
    public void New_reset_period_rearms()
    {
        var shown = new Dictionary<string, AlertMark>();
        Assert.Single(AlertService.Evaluate([Week(85, Reset1)], Thresholds, shown));
        // Small drift in the reset time is the same period.
        Assert.Empty(AlertService.Evaluate([Week(86, Reset1.AddMinutes(1))], Thresholds, shown));
        // Next week, usage climbs past 80 again.
        Assert.Single(AlertService.Evaluate([Week(82, Reset2)], Thresholds, shown));
    }

    [Fact]
    public void Dropping_below_rearms_even_without_reset_time()
    {
        var shown = new Dictionary<string, AlertMark>();
        Assert.Single(AlertService.Evaluate([new UsageBlock("X", 90, "", null)], Thresholds, shown));
        Assert.Empty(AlertService.Evaluate([new UsageBlock("X", 5, "", null)], Thresholds, shown));
        Assert.Single(AlertService.Evaluate([new UsageBlock("X", 81, "", null)], Thresholds, shown));
    }

    [Fact]
    public void Blocks_are_tracked_separately()
    {
        var shown = new Dictionary<string, AlertMark>();
        var alerts = AlertService.Evaluate([Week(81), new UsageBlock("Current week (Fable)", 96, "", Reset1)], Thresholds, shown);
        Assert.Equal(2, alerts.Count);
    }

    [Fact]
    public void Other_plans_keep_their_own_bookkeeping()
    {
        var shown = new Dictionary<string, AlertMark>();
        var limit = new UsageBlock("Weekly limit", 85, "", Reset1);
        Assert.Single(AlertService.Evaluate([limit], Thresholds, shown));
        // Same label from Codex: a different limit, so it alerts too, under its own key.
        var codex = Assert.Single(AlertService.Evaluate([limit], Thresholds, shown, keyPrefix: "codex:"));
        Assert.Equal("codex:weekly limit", codex.BlockKey);
        Assert.Empty(AlertService.Evaluate([limit], Thresholds, shown, keyPrefix: "codex:"));
        // Claude's keys stay as 1.x stored them, so alerts already shown aren't repeated after the update.
        Assert.Contains("weekly limit", shown.Keys);
    }

    private static readonly DateTimeOffset December = new(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void Spend_alerts_against_the_budget_once_per_month()
    {
        var shown = new Dictionary<string, AlertMark>();
        AlertSubject Spent(decimal usd, DateTimeOffset from) =>
            SpendAlerts.Subject("openai-api", "OpenAI API", new SpendReading(usd, null, from, null), 10m, SpendPeriod.Month);

        Assert.Empty(AlertService.Check([Spent(7.99m, December)], Thresholds, shown));
        var a = Assert.Single(AlertService.Check([Spent(8.12m, December)], Thresholds, shown));
        Assert.Equal(80, a.Threshold);
        Assert.Equal(81.2, a.Percent, 3);
        Assert.Equal("spend:openai-api", a.BlockKey);
        Assert.Equal(December.AddMonths(1), a.ResetsAt);
        Assert.Empty(AlertService.Check([Spent(9m, December)], Thresholds, shown));
        // Over budget is still one alert, for the top threshold.
        Assert.Equal(95, Assert.Single(AlertService.Check([Spent(12m, December)], Thresholds, shown)).Threshold);
        // January: a new period, so 80% alerts again.
        Assert.Single(AlertService.Check([Spent(8.5m, December.AddMonths(1))], Thresholds, shown));
    }

    [Fact]
    public void Spend_periods_end_at_midnight_or_the_first()
    {
        Assert.Equal(December.AddMonths(1), SpendPeriods.End(SpendPeriod.Month, December));
        var today = new DateTimeOffset(2026, 12, 17, 0, 0, 0, TimeSpan.FromHours(8));
        Assert.Equal(today.AddDays(1), SpendPeriods.End(SpendPeriod.Today, today));
    }

    [Fact]
    public void Alert_text_names_the_plan_and_the_reset()
    {
        var now = new DateTimeOffset(2026, 12, 17, 18, 0, 0, TimeSpan.FromHours(8));
        var claude = AlertText.Plan("Claude", new Alert("k", "Current week (all models)", 80, 82.4, now.AddHours(7).AddMinutes(12)), now);
        Assert.Equal("Claude plan at 82%", claude.Title);
        Assert.Equal("Current week (all models) resets in 7h 12m.", claude.Body);

        var codex = AlertText.Plan("ChatGPT", new Alert("codex:k", "5-hour limit", 95, 96, now.AddMinutes(40)), now, tool: "Codex");
        Assert.Equal("ChatGPT plan at 96%", codex.Title);
        Assert.Equal("Codex 5-hour limit resets in 40m.", codex.Body);
        var weekly = AlertText.Plan("ChatGPT", new Alert("codex:w", "Weekly limit", 80, 80, null), now, tool: "Codex");
        Assert.Equal("Codex weekly limit.", weekly.Body);

        var spend = AlertText.Spend("Anthropic API", new Alert("spend:anthropic-api", "Anthropic API", 80, 81.2, null), 8.12m, 10m, SpendPeriod.Month);
        Assert.Equal("Anthropic API at 81% of budget", spend.Title);
        Assert.Equal("$8.12 of your $10 budget spent this month.", spend.Body);
        var today = AlertText.Spend("OpenAI API", new Alert("spend:openai-api", "OpenAI API", 95, 100, null), 2.5m, 2.5m, SpendPeriod.Today);
        Assert.Equal("$2.50 of your $2.50 budget spent today.", today.Body);

        foreach (var text in new[] { claude, codex, weekly, spend, today })
            Assert.DoesNotContain("—", text.Title + text.Body);
    }
}
