using System.Windows.Threading;
using Tokenrail.Core.Spend;

namespace Tokenrail.Services;

/// <summary>What an API ring should show right now.</summary>
public sealed record SpendState(SpendReading? Reading, SpendStatus Status, string? Reason, bool IsStale, DateTimeOffset? DataTime, DateTimeOffset? LastAttempt)
{
    public bool HasData => Reading is not null;
    public static readonly SpendState Initial = new(null, SpendStatus.Ok, null, false, null, null);
}

/// <summary>
/// Polls one API source (read-only usage and cost) on a slow timer. Providers refresh their reports
/// in minutes to hours, so every 15 minutes is plenty. A source without a key makes no calls.
/// </summary>
public sealed class SpendService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);
    /// <summary>Failures keep the last good spend (marked stale) for this long.</summary>
    public static readonly TimeSpan StaleGrace = TimeSpan.FromHours(2);
    public static readonly TimeSpan OpenRefreshGap = TimeSpan.FromMinutes(5);

    private readonly ISpendSource _source;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = Interval };
    private SpendSnapshot? _latest, _lastGood;
    private Task? _running;

    public SpendService(ISpendSource source, SpendPeriod period)
    {
        _source = source;
        Period = period;
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public ISpendSource Source => _source;
    public SpendPeriod Period { get; private set; }
    public SpendState State { get; private set; } = SpendState.Initial;
    public bool IsRefreshing => _running is not null;

    public event Action? StateChanged;

    /// <summary>Demo mode: show this reading and never call the provider.</summary>
    public SpendReading? DemoReading { get; set; }

    public void SetPeriod(SpendPeriod period)
    {
        if (period == Period) return;
        Period = period;
        _lastGood = null;   // last period's numbers mean nothing now
        _ = RefreshAsync();
    }

    public void Start()
    {
        _timer.Start();
        _ = RefreshAsync();
    }

    public void Stop() => _timer.Stop();

    public Task RefreshIfOlderThan(TimeSpan age)
    {
        if (_latest is { } l && DateTimeOffset.Now - l.FetchedAt < age) return _running ?? Task.CompletedTask;
        return RefreshAsync();
    }

    public Task RefreshAsync()
    {
        if (_running is not null) return _running;
        _running = RunAsync();
        return _running;
    }

    private async Task RunAsync()
    {
        await Task.Yield();
        try
        {
            SpendSnapshot snap;
            if (DemoReading is { } demo)
            {
                snap = new SpendSnapshot(SpendStatus.Ok, demo with { From = SpendPeriods.Start(Period, DateTimeOffset.Now) }, DateTimeOffset.Now);
            }
            else
            {
                try { snap = await _source.ReadAsync(Period); }
                catch (Exception ex) { snap = new SpendSnapshot(SpendStatus.Error, null, DateTimeOffset.Now, $"Unexpected error ({SpendErrors.Scrub(ex.Message)})"); }
            }
            _latest = snap;
            if (snap.IsOk) _lastGood = snap;
            // A rejected or removed key means the old numbers can't be vouched for.
            if (snap.Status is SpendStatus.NoKey or SpendStatus.Unauthorized or SpendStatus.Forbidden) _lastGood = null;
            Recompute();
            if (_timer.IsEnabled) { _timer.Stop(); _timer.Start(); }
        }
        finally
        {
            _running = null;
        }
    }

    /// <summary>Docs recording only: show this answer as if the provider had just given it.</summary>
    internal void ShowForDocs(SpendSnapshot snap)
    {
        _latest = snap;
        _lastGood = snap.IsOk ? snap : null;
        Recompute();
    }

    public void Recompute()
    {
        var now = DateTimeOffset.Now;
        var latest = _latest;
        SpendState state;
        if (latest is null)
            state = SpendState.Initial;
        else if (latest.IsOk)
            state = new SpendState(latest.Reading, SpendStatus.Ok, null, false, latest.FetchedAt, latest.FetchedAt);
        else if (latest.Status is SpendStatus.Offline or SpendStatus.Timeout or SpendStatus.RateLimited or SpendStatus.Error
                 && _lastGood is { } good && now - good.FetchedAt < StaleGrace)
            state = new SpendState(good.Reading, latest.Status, latest.Reason, true, good.FetchedAt, latest.FetchedAt);
        else
            state = new SpendState(null, latest.Status, latest.Reason, false, null, latest.FetchedAt);
        State = state;
        StateChanged?.Invoke();
    }
}
