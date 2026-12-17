using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using ClaudeUsageMeter.Core;
using ClaudeUsageMeter.Core.Spend;
using ClaudeUsageMeter.Rendering;
using ClaudeUsageMeter.Services;

namespace ClaudeUsageMeter.ViewModels;

/// <summary>One ring on the sidebar: a plan (several limits) or a paid API (spend against a budget).</summary>
public sealed class RailItem : Observable
{
    public static readonly Color AmberColor = Color.FromRgb(0xF7, 0xB1, 0x2E);
    public static readonly Color RedColor = Color.FromRgb(0xFF, 0x5F, 0x66);
    private static readonly Brush NoDataDot = Frozen(new SolidColorBrush(Color.FromArgb(0x80, 0xF4, 0xF6, 0xFB)));

    public RailItem(string key, string title, string logoKey, Color accent)
    {
        Key = key;
        Title = title;
        Logo = ProviderLogos.Geometry(logoKey);
        LogoBrush = ProviderLogos.Brush(logoKey);
        Accent = accent;
        AccentBrush = new SolidColorBrush(accent);
        AccentBrush.Freeze();
    }

    public string Key { get; }
    public string Title { get; }
    public Geometry? Logo { get; }
    public Brush LogoBrush { get; }
    public Color Accent { get; }
    public SolidColorBrush AccentBrush { get; }

    /// <summary>What the card's refresh button does for this item.</summary>
    public Func<Task>? Refresh { get; set; }

    private string _subtitle = "";
    public string Subtitle { get => _subtitle; set => Set(ref _subtitle, value); }

    // ---- Ring ----
    private double[] _ringValues = [];
    private Color[] _ringColors = [];
    private string _headline = "";
    private UsageLevel _level;
    private bool _stale;
    private Brush _dotBrush = Brushes.Gray;

    public double[] RingValues
    {
        get => _ringValues;
        private set { if (!_ringValues.SequenceEqual(value)) Set(ref _ringValues, value); }
    }
    public Color[] RingColors
    {
        get => _ringColors;
        private set { if (!_ringColors.SequenceEqual(value)) Set(ref _ringColors, value); }
    }
    /// <summary>The number under the ring: the highest of its limits, or the share of the budget spent.</summary>
    public string HeadlineText { get => _headline; private set => Set(ref _headline, value); }
    public UsageLevel Level { get => _level; private set => Set(ref _level, value); }
    public bool IsStale { get => _stale; private set => Set(ref _stale, value); }
    /// <summary>Colour of this item's dot on the tucked tab.</summary>
    public Brush DotBrush { get => _dotBrush; private set => Set(ref _dotBrush, value); }

    private bool _pinned, _active;
    public bool IsPinned { get => _pinned; set => Set(ref _pinned, value); }
    /// <summary>The card is showing this item.</summary>
    public bool IsActive { get => _active; set => Set(ref _active, value); }

    // ---- Plan items (limits read from a CLI) ----
    public MeterViewModel? Meter { get; private set; }
    public bool IsPlan => Meter is not null;
    private Func<string>? _planSubtitle;

    // ---- Money items (API spend) ----
    private string _spent = "", _left = "", _leftLabel = "Left", _detail = "", _updated = "";
    private string _problemTitle = "", _problemReason = "";
    private double _fraction;
    private bool _hasMoneyData, _hasMoneyProblem;
    public bool IsMoney { get; private set; }
    public string SpentText { get => _spent; private set => Set(ref _spent, value); }
    public string LeftText { get => _left; private set => Set(ref _left, value); }
    /// <summary>"Left" with a budget, "Budget" without one.</summary>
    public string LeftLabel { get => _leftLabel; private set => Set(ref _leftLabel, value); }
    public string DetailText { get => _detail; private set => Set(ref _detail, value); }
    public double Fraction { get => _fraction; private set => Set(ref _fraction, value); }
    public bool HasMoneyData { get => _hasMoneyData; private set => Set(ref _hasMoneyData, value); }
    public bool HasMoneyProblem { get => _hasMoneyProblem; private set => Set(ref _hasMoneyProblem, value); }
    public string MoneyProblemTitle { get => _problemTitle; private set => Set(ref _problemTitle, value); }
    public string MoneyProblemReason { get => _problemReason; private set => Set(ref _problemReason, value); }
    /// <summary>"Updated 3 min ago" for API items.</summary>
    public string MoneyUpdatedText { get => _updated; private set => Set(ref _updated, value); }
    private bool _keyProblem;
    /// <summary>The provider turned the key down: the card offers to change it in Settings.</summary>
    public bool HasKeyProblem { get => _keyProblem; private set => Set(ref _keyProblem, value); }

    /// <summary>Follow the plan limits a meter reads (Claude Code's /usage, Codex's rate limits).</summary>
    public void BindPlan(MeterViewModel meter, Func<string>? subtitle = null)
    {
        Meter = meter;
        _planSubtitle = subtitle;
        Refresh = () => meter.Service.RefreshAsync();
        meter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MeterViewModel.HasData) or nameof(MeterViewModel.IsLoading) or nameof(MeterViewModel.IsStale))
                RecomputePlan();
        };
        meter.Blocks.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (BlockViewModel b in e.NewItems) b.PropertyChanged += OnBlockChanged;
            if (e.Action == NotifyCollectionChangedAction.Reset)
                foreach (var b in meter.Blocks) { b.PropertyChanged -= OnBlockChanged; b.PropertyChanged += OnBlockChanged; }
            RecomputePlan();
        };
        foreach (var b in meter.Blocks) b.PropertyChanged += OnBlockChanged;
        RecomputePlan();
    }

    private void OnBlockChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BlockViewModel.Percent) or nameof(BlockViewModel.Level) or nameof(BlockViewModel.IsStale))
            RecomputePlan();
    }

    private void RecomputePlan()
    {
        if (Meter is not { } m) return;
        var blocks = m.HasData ? m.Blocks.ToList() : [];
        Subtitle = _planSubtitle?.Invoke() ?? "Plan limits";
        IsStale = m.IsStale;
        if (blocks.Count == 0)
        {
            RingValues = [];
            RingColors = [];
            HeadlineText = m.IsLoading ? "..." : "--";
            Level = UsageLevel.Calm;
            DotBrush = NoDataDot;
            return;
        }
        var rings = blocks.Take(3).ToList();
        RingValues = rings.Select(b => b.Fraction).ToArray();
        // Concentric rings fade inward so they read as separate limits.
        RingColors = rings.Select((b, i) => ColorFor(b.Level, i)).ToArray();
        var top = blocks.MaxBy(b => b.Percent)!;
        HeadlineText = top.PercentText;
        Level = top.Level;
        SetDot(ColorFor(top.Level, 0));
    }

    /// <summary>Follow an API source's spend, measured against an optional budget.</summary>
    public void BindSpend(SpendService service, Func<decimal?> budget, Func<decimal?> myrPerUsd)
    {
        IsMoney = true;
        Refresh = () => service.RefreshAsync();
        void Apply()
        {
            var s = service.State;
            var period = SpendPeriods.Label(service.Period);
            if (s.Reading is { } r)
            {
                SetMoney(r.SpentUsd, budget(), period, r.Tokens, myrPerUsd());
                IsStale = s.IsStale;
            }
            else if (s.LastAttempt is null)
            {
                SetMoneyWaiting(period);
            }
            else
            {
                SetMoneyProblem(period, ProblemTitle(s.Status), s.Reason ?? "");
            }
            HasKeyProblem = s.Reading is null && s.Status is SpendStatus.Unauthorized or SpendStatus.Forbidden;
            var now = DateTimeOffset.Now;
            var asOf = s.Reading?.DataAsOf is { } d ? "  ·  data as of " + Formats.Time(d.ToLocalTime()) : "";
            MoneyUpdatedText = s.DataTime is { } t ? "Updated " + Formats.Ago(t, now) + (s.IsStale ? ". Couldn't refresh: " + s.Reason : asOf)
                : s.LastAttempt is { } a ? "Checked " + Formats.Ago(a, now) : "Reading spend...";
        }
        service.StateChanged += Apply;
        Apply();
    }

    private static string ProblemTitle(SpendStatus status) => status switch
    {
        SpendStatus.Unauthorized => "Key rejected",
        SpendStatus.Forbidden => "Not an Admin key",
        SpendStatus.NoKey => "No key yet",
        SpendStatus.Offline => "Offline",
        SpendStatus.Timeout => "No answer",
        SpendStatus.RateLimited => "Slowed down",
        SpendStatus.FormatChanged => "Couldn't read spend",
        _ => "Couldn't refresh",
    };

    /// <summary>Spend for a period, against a budget when there is one.</summary>
    public void SetMoney(decimal spent, decimal? budget, string period, long? tokens, decimal? myrPerUsd = null)
    {
        IsMoney = true;
        HasMoneyData = true;
        HasMoneyProblem = false;
        Subtitle = period;
        SpentText = Money(spent);
        var details = new List<string>();
        if (tokens is { } t) details.Add(SpendPeriods.Tokens(t) + " tokens");
        if (myrPerUsd is { } rate) details.Add("RM " + (spent * rate).ToString("0.00", CultureInfo.InvariantCulture));

        if (budget is { } b and > 0)
        {
            var fraction = (double)(spent / b);
            Fraction = Math.Clamp(fraction, 0, 1);
            var percent = Math.Round(fraction * 100);
            Level = UsageLevels.FromPercent(percent);
            RingValues = [Fraction];
            RingColors = [ColorFor(Level, 0)];
            HeadlineText = percent.ToString(CultureInfo.InvariantCulture) + "%";
            LeftText = Money(Math.Max(0, b - spent));
            LeftLabel = "Left";
            details.Add("budget " + Money(b));
            SetDot(ColorFor(Level, 0));
        }
        else
        {
            // No budget: show what was spent, never a made-up share.
            Fraction = 0;
            Level = UsageLevel.Calm;
            RingValues = [];
            RingColors = [];
            HeadlineText = CompactMoney(spent);
            LeftText = "None";
            LeftLabel = "Budget";
            SetDot(ColorFor(UsageLevel.Calm, 1));
        }
        DetailText = string.Join("  ·  ", details);
    }

    private void SetMoneyWaiting(string period)
    {
        Subtitle = period;
        HasMoneyData = false;
        HasMoneyProblem = false;
        RingValues = [];
        RingColors = [];
        HeadlineText = "...";
        Level = UsageLevel.Calm;
        IsStale = false;
        DotBrush = NoDataDot;
    }

    private void SetMoneyProblem(string period, string title, string reason)
    {
        Subtitle = period;
        HasMoneyData = false;
        HasMoneyProblem = true;
        MoneyProblemTitle = title;
        MoneyProblemReason = reason;
        RingValues = [];
        RingColors = [];
        HeadlineText = "--";
        Level = UsageLevel.Calm;
        IsStale = false;
        DotBrush = NoDataDot;
    }

    private Color ColorFor(UsageLevel level, int depth)
    {
        var c = level switch { UsageLevel.Red => RedColor, UsageLevel.Amber => AmberColor, _ => Accent };
        var alpha = depth switch { 0 => 255, 1 => 205, _ => 160 };
        return Color.FromArgb((byte)alpha, c.R, c.G, c.B);
    }

    private static string Money(decimal v) => "$" + v.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Fits under a ring: "$2.44", "$41", "$1.2k".</summary>
    private static string CompactMoney(decimal v) => v switch
    {
        < 10 => "$" + v.ToString("0.00", CultureInfo.InvariantCulture),
        < 1000 => "$" + Math.Round(v).ToString(CultureInfo.InvariantCulture),
        _ => "$" + (v / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k",
    };

    /// <summary>A new brush only when the colour changes, so the 10-second ticks don't redraw the tab.</summary>
    private void SetDot(Color c)
    {
        if (_dotBrush is SolidColorBrush s && s.Color == c && !ReferenceEquals(_dotBrush, NoDataDot)) return;
        DotBrush = Frozen(new SolidColorBrush(c));
    }

    private static Brush Frozen(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}

/// <summary>Everything the sidebar shows, in a fixed order: plans first, then API spend.</summary>
public sealed class RailViewModel
{
    public const string ClaudePlanKey = "claude-plan", CodexPlanKey = "codex-plan";
    private static readonly string[] Order = [ClaudePlanKey, CodexPlanKey, "anthropic-api", "openai-api", "openrouter"];

    public RailViewModel(MeterViewModel meter)
    {
        Meter = meter;
        var plan = new RailItem(ClaudePlanKey, "Claude plan", "claude", Color.FromRgb(0xE0, 0x84, 0x66));
        plan.BindPlan(meter);
        Items.Add(plan);
    }

    public MeterViewModel Meter { get; }
    public ObservableCollection<RailItem> Items { get; } = [];

    /// <summary>The ChatGPT plan's Codex limits, or null to remove the ring.</summary>
    public void SetCodex(MeterViewModel? codex)
    {
        Remove(CodexPlanKey);
        if (codex is null) return;
        var item = new RailItem(CodexPlanKey, "ChatGPT plan", "openai", Color.FromRgb(0x5E, 0xD6, 0xA0));
        // The title already says ChatGPT: "Plus  ·  Codex limits" fits the card.
        item.BindPlan(codex, () => ShortPlan(codex.Service.PlanName) + "Codex limits");
        Insert(item);
    }

    private static string ShortPlan(string? plan)
    {
        if (string.IsNullOrWhiteSpace(plan)) return "";
        var p = plan.StartsWith("ChatGPT ", StringComparison.OrdinalIgnoreCase) ? plan[8..] : plan;
        return p + "  ·  ";
    }

    /// <summary>An API source's spend ring, shown only while a key is stored.</summary>
    public void SetSpend(SpendService service, bool show, Func<decimal?> budget, Func<decimal?> myrPerUsd)
    {
        var id = service.Source.Id;
        if (!show) { Remove(id); return; }
        if (Items.Any(i => i.Key == id)) return;
        var (title, logo, accent) = id switch
        {
            "anthropic-api" => ("Anthropic API", "anthropic", Color.FromRgb(0xD4, 0xA2, 0x7F)),
            "openai-api" => ("OpenAI API", "openai", Color.FromRgb(0xA7, 0x8B, 0xFA)),
            _ => (service.Source.DisplayName, "openai", Color.FromRgb(0x9A, 0xA4, 0xB8)),
        };
        var item = new RailItem(id, title, logo, accent);
        item.BindSpend(service, budget, myrPerUsd);
        Insert(item);
    }

    /// <summary>Screenshots only: a made-up OpenRouter ring like the one in the reference reel.</summary>
    public void AddDemoExtras()
    {
        var openrouter = new RailItem("openrouter", "OpenRouter", "openrouter", Color.FromRgb(0x7C, 0xC4, 0xF8));
        openrouter.SetMoney(10.40m, 20.00m, "This month", 2_100_000);
        Insert(openrouter);
    }

    private void Insert(RailItem item)
    {
        var rank = Rank(item.Key);
        var index = 0;
        while (index < Items.Count && Rank(Items[index].Key) <= rank) index++;
        Items.Insert(index, item);
    }

    private void Remove(string key)
    {
        for (var i = Items.Count - 1; i >= 0; i--)
            if (Items[i].Key == key) Items.RemoveAt(i);
    }

    private static int Rank(string key)
    {
        var i = Array.IndexOf(Order, key);
        return i < 0 ? Order.Length : i;
    }
}
