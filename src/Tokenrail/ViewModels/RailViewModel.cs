using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using Tokenrail.Core;
using Tokenrail.Core.Spend;
using Tokenrail.Rendering;
using Tokenrail.Services;

namespace Tokenrail.ViewModels;

/// <summary>One ring on the sidebar: a plan (several limits) or a paid API (spend against a budget).</summary>
public sealed class RailItem : Observable
{
    // Each colour comes twice: for the dark sidebar, and deeper for the light one. Amber and red are
    // the same as Brush.Amber and Brush.Red in Themes.
    private static readonly (Color OnDark, Color OnLight)
        AmberColors = (Color.FromRgb(0xF7, 0xB1, 0x2E), Color.FromRgb(0xC4, 0x7F, 0x00)),
        RedColors = (Color.FromRgb(0xFF, 0x5F, 0x66), Color.FromRgb(0xD1, 0x34, 0x38)),
        NoDataColors = (Color.FromArgb(0x80, 0xF4, 0xF6, 0xFB), Color.FromArgb(0x80, 0x11, 0x18, 0x27));
    private readonly string _logoKey;
    private readonly (Color OnDark, Color OnLight) _accents;
    private bool _dark = true;

    public RailItem(string key, string title, string logoKey, (Color OnDark, Color OnLight) accents)
    {
        Key = key;
        Title = title;
        Logo = ProviderLogos.Geometry(logoKey);
        _logoKey = logoKey;
        _accents = accents;
        _logoBrush = ProviderLogos.Brush(logoKey, _dark);
        _accentBrush = Frozen(new SolidColorBrush(accents.OnDark));
        _dotBrush = Frozen(new SolidColorBrush(NoDataColors.OnDark));
    }

    /// <summary>Repaints this item for the dark or the light sidebar; its numbers stay as they are.</summary>
    public void SetDark(bool dark)
    {
        if (dark == _dark) return;
        _dark = dark;
        LogoBrush = ProviderLogos.Brush(_logoKey, dark);
        AccentBrush = Frozen(new SolidColorBrush(Pick(_accents)));
        Paint(_arcs, _dot);
    }

    private Color Pick((Color OnDark, Color OnLight) c) => _dark ? c.OnDark : c.OnLight;

    public string Key { get; }
    public string Title { get; }
    public Geometry? Logo { get; }
    private Brush _logoBrush;
    public Brush LogoBrush { get => _logoBrush; private set => Set(ref _logoBrush, value); }
    private SolidColorBrush _accentBrush;
    public SolidColorBrush AccentBrush { get => _accentBrush; private set => Set(ref _accentBrush, value); }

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
    private SolidColorBrush _dotBrush;
    // What the arcs and the dot stand for, so they can be painted again in the other look.
    private (UsageLevel Level, int Depth)[] _arcs = [];
    private (UsageLevel Level, int Depth)? _dot;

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
    public SolidColorBrush DotBrush { get => _dotBrush; private set => Set(ref _dotBrush, value); }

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
            HeadlineText = m.IsLoading ? "..." : "--";
            Level = UsageLevel.Calm;
            Paint([], null);
            return;
        }
        var rings = blocks.Take(3).ToList();
        RingValues = rings.Select(b => b.Fraction).ToArray();
        var top = blocks.MaxBy(b => b.Percent)!;
        HeadlineText = top.PercentText;
        Level = top.Level;
        // Concentric rings fade inward so they read as separate limits.
        Paint(rings.Select((b, i) => (b.Level, i)).ToArray(), (top.Level, 0));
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
            HeadlineText = percent.ToString(CultureInfo.InvariantCulture) + "%";
            LeftText = Money(Math.Max(0, b - spent));
            LeftLabel = "Left";
            details.Add("budget " + Money(b));
            Paint([(Level, 0)], (Level, 0));
        }
        else
        {
            // No budget: show what was spent, never a made-up share.
            Fraction = 0;
            Level = UsageLevel.Calm;
            RingValues = [];
            HeadlineText = CompactMoney(spent);
            LeftText = "None";
            LeftLabel = "Budget";
            Paint([], (UsageLevel.Calm, 1));
        }
        DetailText = string.Join("  ·  ", details);
    }

    private void SetMoneyWaiting(string period)
    {
        Subtitle = period;
        HasMoneyData = false;
        HasMoneyProblem = false;
        RingValues = [];
        HeadlineText = "...";
        Level = UsageLevel.Calm;
        IsStale = false;
        Paint([], null);
    }

    private void SetMoneyProblem(string period, string title, string reason)
    {
        Subtitle = period;
        HasMoneyData = false;
        HasMoneyProblem = true;
        MoneyProblemTitle = title;
        MoneyProblemReason = reason;
        RingValues = [];
        HeadlineText = "--";
        Level = UsageLevel.Calm;
        IsStale = false;
        Paint([], null);
    }

    private Color ColorFor(UsageLevel level, int depth)
    {
        var c = Pick(level switch { UsageLevel.Red => RedColors, UsageLevel.Amber => AmberColors, _ => _accents });
        // On white a see-through arc washes out sooner, so it fades less there.
        var alpha = depth switch { 0 => 255, 1 => _dark ? 205 : 220, _ => _dark ? 160 : 185 };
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

    /// <summary>Colours the arcs and the tab's dot (null: no reading). A new brush only when the colour
    /// changes, so the 10-second ticks don't redraw the tab.</summary>
    private void Paint((UsageLevel Level, int Depth)[] arcs, (UsageLevel Level, int Depth)? dot)
    {
        _arcs = arcs;
        _dot = dot;
        RingColors = arcs.Select(a => ColorFor(a.Level, a.Depth)).ToArray();
        var c = dot is { } d ? ColorFor(d.Level, d.Depth) : Pick(NoDataColors);
        if (_dotBrush.Color != c) DotBrush = Frozen(new SolidColorBrush(c));
    }

    private static SolidColorBrush Frozen(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}

/// <summary>Everything the sidebar shows, in a fixed order: plans first, then API spend.</summary>
public sealed class RailViewModel
{
    public const string ClaudePlanKey = "claude-plan", CodexPlanKey = "codex-plan";
    private static readonly string[] Order = [ClaudePlanKey, CodexPlanKey, "anthropic-api", "openai-api"];

    private bool _dark;

    public RailViewModel(MeterViewModel meter, bool dark)
    {
        Meter = meter;
        _dark = dark;
        var plan = new RailItem(ClaudePlanKey, "Claude plan", "claude", (Color.FromRgb(0xE0, 0x84, 0x66), Color.FromRgb(0xC8, 0x63, 0x42)));
        plan.BindPlan(meter);
        Insert(plan);
    }

    /// <summary>Repaints every ring for the dark or the light sidebar.</summary>
    public void SetDark(bool dark)
    {
        _dark = dark;
        foreach (var item in Items) item.SetDark(dark);
    }

    public MeterViewModel Meter { get; }
    public ObservableCollection<RailItem> Items { get; } = [];

    /// <summary>The ChatGPT plan's Codex limits, or null to remove the ring.</summary>
    public void SetCodex(MeterViewModel? codex)
    {
        Remove(CodexPlanKey);
        if (codex is null) return;
        var item = new RailItem(CodexPlanKey, "ChatGPT plan", "openai", (Color.FromRgb(0x5E, 0xD6, 0xA0), Color.FromRgb(0x17, 0x93, 0x62)));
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
        var (title, logo, accents) = id switch
        {
            "anthropic-api" => ("Anthropic API", "anthropic", (Color.FromRgb(0xD4, 0xA2, 0x7F), Color.FromRgb(0x9C, 0x6B, 0x45))),
            "openai-api" => ("OpenAI API", "openai", (Color.FromRgb(0xA7, 0x8B, 0xFA), Color.FromRgb(0x7A, 0x57, 0xE0))),
            _ => (service.Source.DisplayName, "openai", (Color.FromRgb(0x9A, 0xA4, 0xB8), Color.FromRgb(0x5F, 0x6B, 0x80))),
        };
        var item = new RailItem(id, title, logo, accents);
        item.BindSpend(service, budget, myrPerUsd);
        Insert(item);
    }

    private void Insert(RailItem item)
    {
        item.SetDark(_dark);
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
