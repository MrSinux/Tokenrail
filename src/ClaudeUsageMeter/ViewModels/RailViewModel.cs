using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using ClaudeUsageMeter.Core;
using ClaudeUsageMeter.Rendering;

namespace ClaudeUsageMeter.ViewModels;

/// <summary>One ring on the sidebar: a plan (several limits) or a paid API (spend against a budget).</summary>
public sealed class RailItem : Observable
{
    public static readonly Color AmberColor = Color.FromRgb(0xF7, 0xB1, 0x2E);
    public static readonly Color RedColor = Color.FromRgb(0xFF, 0x5F, 0x66);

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
    /// <summary>The number under the ring: the highest of its limits.</summary>
    public string HeadlineText { get => _headline; private set => Set(ref _headline, value); }
    public UsageLevel Level { get => _level; private set => Set(ref _level, value); }
    public bool IsStale { get => _stale; private set => Set(ref _stale, value); }
    /// <summary>Colour of this item's dot on the tucked tab.</summary>
    public Brush DotBrush { get => _dotBrush; private set => Set(ref _dotBrush, value); }

    private bool _pinned, _active;
    public bool IsPinned { get => _pinned; set => Set(ref _pinned, value); }
    /// <summary>The card is showing this item.</summary>
    public bool IsActive { get => _active; set => Set(ref _active, value); }

    // ---- Plan items (Claude plan limits from the CLI) ----
    public MeterViewModel? Meter { get; private set; }
    public bool IsPlan => Meter is not null;

    // ---- Money items (API spend) ----
    private string _spent = "", _left = "", _detail = "";
    private double _fraction;
    public bool IsMoney { get; private set; }
    public string SpentText { get => _spent; private set => Set(ref _spent, value); }
    public string LeftText { get => _left; private set => Set(ref _left, value); }
    public string DetailText { get => _detail; private set => Set(ref _detail, value); }
    public double Fraction { get => _fraction; private set => Set(ref _fraction, value); }

    /// <summary>Follow the plan limits the meter reads from Claude Code.</summary>
    public void BindPlan(MeterViewModel meter)
    {
        Meter = meter;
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
        Subtitle = "Plan limits";
        IsStale = m.IsStale;
        if (blocks.Count == 0)
        {
            RingValues = [];
            RingColors = [];
            HeadlineText = m.IsLoading ? "..." : "--";
            Level = UsageLevel.Calm;
            DotBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xF4, 0xF6, 0xFB));
            return;
        }
        var rings = blocks.Take(3).ToList();
        RingValues = rings.Select(b => b.Fraction).ToArray();
        // Concentric rings fade inward so they read as separate limits.
        RingColors = rings.Select((b, i) => ColorFor(b.Level, i)).ToArray();
        var top = blocks.MaxBy(b => b.Percent)!;
        HeadlineText = top.PercentText;
        Level = top.Level;
        DotBrush = Frozen(new SolidColorBrush(ColorFor(top.Level, 0)));
    }

    /// <summary>Spend against a budget (or prepaid credit) for a period.</summary>
    public void SetMoney(decimal spent, decimal budget, string period, string tokens)
    {
        IsMoney = true;
        Subtitle = period;
        var fraction = budget > 0 ? (double)(spent / budget) : 0;
        Fraction = Math.Clamp(fraction, 0, 1);
        var percent = Math.Round(fraction * 100);
        Level = UsageLevels.FromPercent(percent);
        RingValues = [Fraction];
        RingColors = [ColorFor(Level, 0)];
        HeadlineText = percent.ToString(CultureInfo.InvariantCulture) + "%";
        SpentText = Money(spent);
        LeftText = Money(Math.Max(0, budget - spent));
        DetailText = $"{tokens} tokens  ·  budget {Money(budget)}";
        DotBrush = Frozen(new SolidColorBrush(ColorFor(Level, 0)));
    }

    private Color ColorFor(UsageLevel level, int depth)
    {
        var c = level switch { UsageLevel.Red => RedColor, UsageLevel.Amber => AmberColor, _ => Accent };
        var alpha = depth switch { 0 => 255, 1 => 205, _ => 160 };
        return Color.FromArgb((byte)alpha, c.R, c.G, c.B);
    }

    private static string Money(decimal v) => "$" + v.ToString("0.00", CultureInfo.InvariantCulture);

    private static Brush Frozen(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}

/// <summary>Everything the sidebar shows.</summary>
public sealed class RailViewModel
{
    public RailViewModel(MeterViewModel meter, bool demo)
    {
        Meter = meter;
        var plan = new RailItem("claude-plan", "Claude plan", "claude", Color.FromRgb(0xE0, 0x84, 0x66));
        plan.BindPlan(meter);
        Items.Add(plan);

        if (demo)
        {
            // Made-up spend for screenshots until the API sources land.
            var anthropic = new RailItem("anthropic-api", "Anthropic API", "anthropic", Color.FromRgb(0xD4, 0xA2, 0x7F));
            anthropic.SetMoney(2.44m, 3.33m, "Today", "1.42M");
            var openai = new RailItem("openai-api", "OpenAI API", "openai", Color.FromRgb(0xA7, 0x8B, 0xFA));
            openai.SetMoney(0.84m, 4.00m, "Today", "386k");
            var openrouter = new RailItem("openrouter", "OpenRouter", "openrouter", Color.FromRgb(0x5E, 0xD6, 0xA0));
            openrouter.SetMoney(10.40m, 20.00m, "Last 30 days", "2.1M");
            Items.Add(anthropic);
            Items.Add(openai);
            Items.Add(openrouter);
        }
    }

    public MeterViewModel Meter { get; }
    public ObservableCollection<RailItem> Items { get; } = [];
}
