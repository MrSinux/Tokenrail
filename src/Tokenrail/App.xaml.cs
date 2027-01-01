using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Tokenrail.Core;
using Tokenrail.Core.Codex;
using Tokenrail.Core.Secrets;
using Tokenrail.Core.Spend;
using Tokenrail.Native;
using Tokenrail.Rendering;
using Tokenrail.Services;
using Tokenrail.ViewModels;
using Tokenrail.Views;

namespace Tokenrail;

public partial class App : Application
{
    private const string InstanceName = "Local\\Tokenrail.SingleInstance";
    private const string ShowEventName = "Local\\Tokenrail.ShowPopup";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private TrayIcon? _tray;
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
    private DispatcherTimer? _trimTimer;

    /// <summary>--demo: made-up numbers, no CLI, no alerts (for screenshots and GIFs).</summary>
    public static bool IsDemo { get; private set; }

    /// <summary>--snap-settings &lt;folder&gt;: renders the settings panel's states to PNGs, invisibly, then quits.</summary>
    private static string? SnapFolder { get; set; }

    /// <summary>--docs &lt;folder&gt;: records the README's pictures and motion, invisibly, then quits.</summary>
    private static string? DocsFolder { get; set; }

    /// <summary>--check &lt;file&gt;: plays a wake from sleep and clicks on the sidebar, invisibly, then quits.</summary>
    private static string? CheckFile { get; set; }

    /// <summary>A snapshot, docs or check run: demo data, default settings that are never saved, no tray icon.</summary>
    private static bool Recording => SnapFolder is not null || DocsFolder is not null || CheckFile is not null;

    public static new App Current => (App)Application.Current;

    public AppSettings Settings { get; private set; } = new();
    public ThemeService Theme { get; } = new();
    public UsageService Usage { get; } = new();
    internal MeterViewModel ViewModel { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Dev aid for docs: --ring-png <file.png> <size> <percent> <dark|light> renders one tray ring.
        var ringArg = Array.IndexOf(e.Args, "--ring-png");
        if (ringArg >= 0 && ringArg + 4 < e.Args.Length)
        {
            var pct = double.Parse(e.Args[ringArg + 3], CultureInfo.InvariantCulture);
            var bmp = TrayIconRenderer.RenderBitmap(int.Parse(e.Args[ringArg + 2]), pct, UsageLevels.FromPercent(pct),
                e.Args[ringArg + 4] == "dark", stale: false);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (var fs = System.IO.File.Create(e.Args[ringArg + 1])) png.Save(fs);
            Shutdown();
            return;
        }
        var sheetArg = Array.IndexOf(e.Args, "--icon-sheet");
        if (sheetArg >= 0 && sheetArg + 1 < e.Args.Length)
        {
            TrayIconRenderer.WriteSheet(e.Args[sheetArg + 1]);
            Shutdown();
            return;
        }

        var snapArg = Array.IndexOf(e.Args, "--snap-settings");
        if (snapArg >= 0 && snapArg + 1 < e.Args.Length) SnapFolder = e.Args[snapArg + 1];
        var docsArg = Array.IndexOf(e.Args, "--docs");
        if (docsArg >= 0 && docsArg + 1 < e.Args.Length) DocsFolder = e.Args[docsArg + 1];
        var checkArg = Array.IndexOf(e.Args, "--check");
        if (checkArg >= 0 && checkArg + 1 < e.Args.Length) CheckFile = e.Args[checkArg + 1];

        // A recording sits beside the real app: no single-instance check, no tray icon, demo data.
        if (!Recording)
        {
            _instanceMutex = new Mutex(true, InstanceName, out var isFirst);
            if (!isFirst)
            {
                // Already running: ask that instance to open its first card, then leave.
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch (Exception) { }
                Shutdown();
                return;
            }
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            var listener = new Thread(() =>
            {
                while (_showEvent.WaitOne())
                    Dispatcher.BeginInvoke(() => ShowFromTray(openOnly: true));
            }) { IsBackground = true, Name = "ShowListener" };
            listener.Start();
        }

#if !DEBUG
        // Start with Windows follows this exe if it was moved or replaced by a newer copy, and moves
        // Claude Usage Meter's old entry over to Tokenrail's. Only on a plain launch of a Release
        // build, so dev, demo and screenshot runs never take over the entry.
        if (e.Args.Length == 0) StartupService.FollowCurrentExe();
#endif

        // Software rendering: for a UI this small it looks identical and saves ~30 MB of GPU-side
        // allocations. The sidebar draws its liquid shape on the CPU anyway.
        if (!e.Args.Contains("--gpu", StringComparer.OrdinalIgnoreCase))
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        if (Recording)
        {
            // The defaults, not this PC's settings, and nothing is written back.
            SettingsStore.ReadOnly = true;
            Settings = new AppSettings();
            Settings.Normalize();
            if (CheckFile is null) Theme.Override = "dark";   // the same on every PC; --light takes the other set
            foreach (var (id, budget) in DemoBudgets) Settings.Providers.Budgets[id] = budget;
            Rendering.AnimationLoop.Manual = DocsFolder is not null;
        }
        else
        {
            Settings = SettingsStore.Load();
        }
        if (e.Args.Contains("--light", StringComparer.OrdinalIgnoreCase)) Theme.Override = "light";
        if (e.Args.Contains("--dark", StringComparer.OrdinalIgnoreCase)) Theme.Override = "dark";
        Theme.Use(Settings.Appearance);
        Theme.Changed += () =>
        {
            RedrawTrayIcon();
            _rail?.SetDark(Theme.Dark);
            _sidebar?.ApplyTheme(Theme.Dark);
        };

        ViewModel = new MeterViewModel(Usage);
        if (!Recording)
        {
            _tray = new TrayIcon();
            _tray.Click += () => ShowFromTray();
            _tray.RightClick += () => ShowMenu();
            _tray.ThemeOrSettingsChanged += () => Theme.Refresh();
            _tray.DisplayChanged += RedrawTrayIcon;
            _tray.TaskbarRecreated += RedrawTrayIcon;
            _tray.BalloonClick += () => ShowFromTray(openOnly: true);
            _tray.Show(TrayIconRenderer.Render(null, UsageLevel.Calm, Theme.TaskbarDark, false, ""), "Tokenrail\nReading usage...");
        }

        Usage.StateChanged += OnUsageChanged;
        Usage.Configure(Settings.CliPath, Settings.RefreshMinutes);
        IsDemo = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase) || e.Args.Contains("--demo-cycle", StringComparer.OrdinalIgnoreCase)
                 || Recording;
        if (IsDemo) Usage.UseDemoData(cycle: e.Args.Contains("--demo-cycle", StringComparer.OrdinalIgnoreCase));
        // Demo mode never touches Credential Manager: made-up keys, kept in memory only.
        _secrets = IsDemo ? DemoSecrets() : new WindowsCredentialStore();
        SetUpProviders();
        CreateSidebar();
        Usage.Start();
        _codexUsage?.Start();
        _providersStarted = true;

        _tick.Tick += (_, _) =>
        {
            Usage.Recompute();   // staleness ages out
            _codexUsage?.Recompute();
            foreach (var s in SpendServices) s.Recompute();   // "Updated 3 min ago"
        };
        _tick.Start();

        // After sleep the numbers are old: refresh shortly after resume (network needs a moment).
        Microsoft.Win32.SystemEvents.PowerModeChanged += (sender, pe) =>
        {
            if (pe.Mode != Microsoft.Win32.PowerModes.Resume) return;
            Dispatcher.BeginInvoke(() =>
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    RefreshAll();
                };
                t.Start();
            });
        };

        if (e.Args.Contains("--test-alert", StringComparer.OrdinalIgnoreCase))
        {
            // Dev aid: shows what an alert looks like, without touching the real alert bookkeeping.
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                var a = new Alert("demo", "Current week (all models)", 80, 82, DateTimeOffset.Now.AddHours(7).AddMinutes(12));
                ShowToast(AlertText.Plan("Claude", a, DateTimeOffset.Now), urgent: false);
            };
            t.Start();
        }
        if (SnapFolder is { } folder && _sidebar is not null)
        {
            Dispatcher.BeginInvoke(async () =>
            {
                try { await _sidebar.RunSnapshotsAsync(folder); }
                finally { Quit(); }
            }, DispatcherPriority.ApplicationIdle);
        }
        if (CheckFile is { } checks && _sidebar is not null)
        {
            Dispatcher.BeginInvoke(async () =>
            {
                Environment.ExitCode = 1;
                try { if (await _sidebar.RunChecksAsync(checks) == 0) Environment.ExitCode = 0; }
                finally { Quit(Environment.ExitCode); }
            }, DispatcherPriority.ApplicationIdle);
        }
        if (DocsFolder is { } docs && _sidebar is not null)
        {
            Dispatcher.BeginInvoke(async () =>
            {
                // One honest state for the README: the provider turns the Anthropic key down.
                _sidebar.DocsKeyRejected = () => _anthropicSpend?.ShowForDocs(SpendErrors.FromResponse(
                    _anthropicSpend.Source.DisplayName, System.Net.HttpStatusCode.Unauthorized, null, DateTimeOffset.Now));
                try { await _sidebar.RunDocsAsync(docs); }
                finally { Quit(); }
            }, DispatcherPriority.ApplicationIdle);
        }
        if (e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase)) Dispatcher.BeginInvoke(OpenSettings, DispatcherPriority.ApplicationIdle);
        if (e.Args.Contains("--token-costs", StringComparer.OrdinalIgnoreCase)) Dispatcher.BeginInvoke(OpenTokenCosts, DispatcherPriority.ApplicationIdle);
        if (e.Args.Contains("--about", StringComparer.OrdinalIgnoreCase)) Dispatcher.BeginInvoke(OpenAbout, DispatcherPriority.ApplicationIdle);
    }

    // ---------------- Other providers (ChatGPT plan, API spend) ----------------

    private UsageService? _codexUsage;
    private MeterViewModel? _codexMeter;
    private HttpClient? _http;
    private ISecretStore _secrets = new MemorySecretStore();
    private SpendService? _anthropicSpend, _openaiSpend;
    private readonly HashSet<string> _spendShown = [];
    private bool _providersStarted;

    /// <summary>Where API keys live: Windows Credential Manager (memory only in demo mode).</summary>
    internal ISecretStore Secrets => _secrets;

    private static MemorySecretStore DemoSecrets()
    {
        var store = new MemorySecretStore();
        store.Write(SecretNames.AnthropicAdminKey, "sk-ant-admin01-DEMO-not-a-real-key");
        store.Write(SecretNames.OpenAIAdminKey, "sk-admin-DEMO-not-a-real-key");
        return store;
    }

    private IEnumerable<SpendService> SpendServices =>
        new[] { _anthropicSpend, _openaiSpend }.OfType<SpendService>();

    /// <summary>
    /// The ChatGPT plan ring appears when Codex is installed. The API rings make no calls and stay
    /// hidden until a key is stored in Credential Manager (Settings, or Tokenrail:&lt;name&gt; by hand).
    /// </summary>
    private void SetUpProviders()
    {
        var p = Settings.Providers;
        UpdateCodex();

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Tokenrail/2.1.0");
        _anthropicSpend = new SpendService(new AnthropicSpendSource(_http, () => _secrets.Read(SecretNames.AnthropicAdminKey)), p.SpendPeriod);
        _openaiSpend = new SpendService(new OpenAISpendSource(_http, () => _secrets.Read(SecretNames.OpenAIAdminKey)), p.SpendPeriod);
        foreach (var s in SpendServices)
        {
            var service = s;
            service.StateChanged += () => OnSpendChanged(service);
        }
        if (IsDemo)
        {
            var now = DateTimeOffset.Now;
            _anthropicSpend.DemoReading = new SpendReading(14.60m, 1_420_000, now, now.AddMinutes(-38));
            _openaiSpend.DemoReading = new SpendReading(4.20m, 386_000, now, null);
        }
    }

    /// <summary>Adds or removes the ChatGPT plan ring to match Settings (on or off, Codex found or not).</summary>
    private void UpdateCodex(bool pathChanged = false)
    {
        var p = Settings.Providers;
        var want = p.CodexPlanEnabled && (IsDemo || CodexLocator.Locate(p.CodexCliPath) is not null);
        if (want && _codexUsage is null)
        {
            // Codex starts a whole CLI process per read, so never more often than every 5 minutes.
            _codexUsage = new UsageService(new CodexPlanReader()) { MinimumMinutes = 5 };
            _codexUsage.Configure(p.CodexCliPath, Settings.RefreshMinutes);
            if (IsDemo) _codexUsage.UseDemoData();
            var service = _codexUsage;
            service.StateChanged += () => OnCodexChanged(service);
            _codexMeter = new MeterViewModel(_codexUsage, "Codex", canSignIn: false);
            _rail?.SetCodex(_codexMeter);
            if (_providersStarted) _codexUsage.Start();
        }
        else if (!want && _codexUsage is not null)
        {
            _codexUsage.Stop();
            _codexUsage = null;
            _codexMeter = null;
            _rail?.SetCodex(null);
        }
        else if (_codexUsage is not null)
        {
            _codexUsage.Configure(p.CodexCliPath, Settings.RefreshMinutes);
            if (pathChanged) _ = _codexUsage.RefreshAsync();
        }
    }

    private bool HasKey(string id)
    {
        try { return _secrets.Exists(AdminKeys.SecretNameFor(id)); }
        catch (Exception) { return false; }
    }

    private static readonly Dictionary<string, decimal> DemoBudgets = new() { ["anthropic-api"] = 20m, ["openai-api"] = 20m };

    private decimal? BudgetFor(string id) =>
        Settings.Providers.BudgetFor(id) ?? (IsDemo && DemoBudgets.TryGetValue(id, out var b) ? b : null);

    /// <summary>Shows a spend ring (and starts its polling) only while its key is stored.</summary>
    private void UpdateSpendRings()
    {
        if (_rail is null) return;
        foreach (var s in SpendServices)
        {
            var id = s.Source.Id;
            var show = IsDemo || HasKey(id);
            _rail.SetSpend(s, show, () => BudgetFor(id), () => Settings.Providers.MyrPerUsd);
            if (show && _spendShown.Add(id)) s.Start();
            else if (!show && _spendShown.Remove(id)) s.Stop();
        }
    }

    /// <summary>Reads everything that's shown again now (menu, resume from sleep).</summary>
    private void RefreshAll()
    {
        _ = Usage.RefreshAsync();
        _ = _codexUsage?.RefreshAsync();
        foreach (var s in SpendServices.Where(s => _spendShown.Contains(s.Source.Id))) _ = s.RefreshAsync();
    }

    // Alerts look only at fresh reads (Recompute ticks re-raise StateChanged with the same data), and
    // never at stale or demo numbers.

    private void OnUsageChanged()
    {
        UpdateTrayIcon();
        var s = Usage.State;
        if (!IsFreshRead("claude", s.DataTime)) return;
        if (AlertsOn && !s.IsStale)
            Notify(AlertService.Evaluate(s.Blocks, Settings.AlertThresholds, Settings.AlertsShown),
                a => AlertText.Plan("Claude", a, DateTimeOffset.Now));
        TrimMemorySoon();
    }

    private void OnCodexChanged(UsageService service)
    {
        if (service != _codexUsage) return;
        var s = service.State;
        if (IsFreshRead("codex", s.DataTime) && AlertsOn && !s.IsStale)
            Notify(AlertService.Evaluate(s.Blocks, Settings.AlertThresholds, Settings.AlertsShown, keyPrefix: "codex:"),
                a => AlertText.Plan("ChatGPT", a, DateTimeOffset.Now, tool: "Codex"));
    }

    private void OnSpendChanged(SpendService service)
    {
        var s = service.State;
        var id = service.Source.Id;
        if (!IsFreshRead("spend:" + id, s.DataTime) || !AlertsOn || s.IsStale || !_spendShown.Contains(id)) return;
        if (s.Reading is not { } reading || BudgetFor(id) is not { } budget) return;
        var subject = SpendAlerts.Subject(id, service.Source.DisplayName, reading, budget, service.Period);
        Notify(AlertService.Check([subject], Settings.AlertThresholds, Settings.AlertsShown),
            a => AlertText.Spend(service.Source.DisplayName, a, reading.SpentUsd, budget, service.Period));
    }

    // ---------------- Sidebar ----------------

    private SidebarWindow? _sidebar;
    private RailViewModel? _rail;

    private void CreateSidebar()
    {
        var rail = new RailViewModel(ViewModel, Theme.Dark);
        rail.SetCodex(_codexMeter);
        _rail = rail;
        UpdateSpendRings();

        _sidebar = new SidebarWindow(rail, Settings);
        if (Recording)
        {
            _sidebar.SnapMode = true;
            _sidebar.DocsMode = DocsFolder is not null;
            _sidebar.DocsStillsOnly = Environment.GetCommandLineArgs().Contains("--stills", StringComparer.OrdinalIgnoreCase);
            _sidebar.Opacity = 0;   // rendered to files only, never seen on screen
        }
        _sidebar.ApplyTheme(Theme.Dark);
        _sidebar.Show();
        _sidebar.Start();
    }

    /// <summary>
    /// The tray icon (or a second launch) opens the first card and pins it, or puts it all away
    /// again. Opening also refreshes anything that hasn't been read for a while.
    /// </summary>
    internal void ShowFromTray(bool openOnly = false)
    {
        if (_sidebar is null) return;
        if (!openOnly || !_sidebar.HasPinnedCard) _sidebar.TogglePinnedFirst();
        _ = Usage.RefreshIfOlderThan(UsageService.OpenRefreshGap);
        _ = _codexUsage?.RefreshIfOlderThan(TimeSpan.FromMinutes(2));
        foreach (var s in SpendServices.Where(s => _spendShown.Contains(s.Source.Id))) _ = s.RefreshIfOlderThan(SpendService.OpenRefreshGap);
    }

    // ---------------- Tray icon ----------------

    private void UpdateTrayIcon()
    {
        if (_tray is null) return;
        var s = Usage.State;
        var primary = s.Primary;
        var mark = s.Status switch
        {
            UsageStatus.LoggedOut => "!",
            UsageStatus.CliNotFound => "?",
            _ when s.LastAttempt is null => "",
            _ => "-",
        };
        var tip = TooltipText(s);
        var key = $"{primary?.Percent}|{primary?.Level}|{Theme.TaskbarDark}|{s.IsStale}|{mark}|{TrayIconRenderer.IconSize()}|{tip}";
        if (key == _trayKey) return;
        _trayKey = key;
        var icon = TrayIconRenderer.Render(primary?.Percent, primary?.Level ?? UsageLevel.Calm, Theme.TaskbarDark, s.IsStale, mark);
        _tray.Update(icon, tip);
    }

    private string? _trayKey;

    /// <summary>Force a redraw (taskbar recreated, DPI or theme changed).</summary>
    private void RedrawTrayIcon()
    {
        _trayKey = null;
        UpdateTrayIcon();
    }

    private static string TooltipText(DisplayState s)
    {
        var sb = new StringBuilder("Tokenrail");
        if (s.HasData)
        {
            var now = DateTimeOffset.Now;
            foreach (var b in s.Blocks)
            {
                var label = b.Label.Replace("Current ", "", StringComparison.OrdinalIgnoreCase);
                label = char.ToUpperInvariant(label[0]) + label[1..];
                var line = $"\n{label}: {Math.Round(b.Percent)}%";
                if (b.ResetsAt is { } at) line += $", {Countdown.Format(at - now)}";
                sb.Append(line);
            }
            if (s.IsStale) sb.Append("\n(not refreshed)");
        }
        else if (s.LastAttempt is null)
        {
            sb.Append("\nReading usage...");
        }
        else
        {
            sb.Append(s.Status switch
            {
                UsageStatus.LoggedOut => "\nSign in to Claude Code again",
                UsageStatus.CliNotFound => "\nClaude Code not found",
                UsageStatus.Offline => "\nOffline",
                _ => "\nCouldn't read usage",
            });
        }
        return sb.ToString();
    }

    // ---------------- Menu (tray icon and the sidebar's right-click) ----------------

    internal void ShowMenu()
    {
        var menu = new ContextMenu();

        var settings = new MenuItem { Header = "Settings" };
        settings.Click += (_, _) => OpenSettings();
        menu.Items.Add(settings);
        var costs = new MenuItem { Header = "Token costs" };
        costs.Click += (_, _) => OpenTokenCosts();
        menu.Items.Add(costs);

        var refresh = new MenuItem { Header = "Refresh now" };
        refresh.Click += (_, _) => RefreshAll();
        menu.Items.Add(refresh);

        if (Settings.Sidebar.Offset is >= 0 and <= 1)
        {
            var middle = new MenuItem { Header = "Move back to the middle" };
            middle.Click += (_, _) => { Settings.Sidebar.Offset = -1; ApplySettings(); };
            menu.Items.Add(middle);
        }

        var startup = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = StartupService.IsEnabled() };
        startup.Click += (_, _) => StartupService.Set(startup.IsChecked);
        menu.Items.Add(startup);

        menu.Items.Add(new Separator());
        var about = new MenuItem { Header = "About Tokenrail" };
        about.Click += (_, _) => OpenAbout();
        menu.Items.Add(about);
        var quit = new MenuItem { Header = "Quit" };
        quit.Click += (_, _) => Quit();
        menu.Items.Add(quit);

        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint;
        Win32.GetCursorPos(out var p);
        var dpi = Win32.MonitorDpi(Win32.MonitorFromPoint(p, Win32.MONITOR_DEFAULTTONEAREST)) / 96.0;
        menu.HorizontalOffset = p.X / dpi;
        menu.VerticalOffset = p.Y / dpi;
        menu.Opened += (_, _) =>
        {
            // From the tray or the sidebar nothing of ours is foreground: give it to the menu so it
            // closes on an outside click and takes the keyboard.
            if (System.Windows.Interop.HwndSource.FromVisual(menu) is System.Windows.Interop.HwndSource src)
                Win32.SetForegroundWindow(src.Handle);
        };
        menu.IsOpen = true;
    }

    // ---------------- Actions ----------------

    internal void StartSignIn()
    {
        if (!SignIn.Launch(Settings.CliPath))
        {
            MessageBox.Show("Couldn't find Claude Code to start the sign-in. Set its path in Settings, then try again.", "Tokenrail",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private AboutWindow? _aboutWindow;

    /// <summary>Settings grow out of the pill like a card.</summary>
    internal void OpenSettings() => _sidebar?.OpenPanel(costs: false);

    /// <summary>Settings on the "Token costs" tab (where keys and budgets go).</summary>
    internal void OpenTokenCosts() => _sidebar?.OpenPanel(costs: true);

    internal void OpenAbout()
    {
        if (_aboutWindow is { IsLoaded: true })
        {
            _aboutWindow.Activate();
            return;
        }
        _aboutWindow = new AboutWindow();
        _aboutWindow.Closed += (_, _) => { _aboutWindow = null; TrimMemorySoon(); };
        _aboutWindow.Show();
        _aboutWindow.Activate();
    }

    /// <summary>
    /// Applies the current Settings everywhere and saves them. The settings panel says which keys it
    /// just stored or removed, so those rings read again at once, and whether a CLI path changed.
    /// </summary>
    internal void ApplySettings(IReadOnlyCollection<string>? keysChanged = null, bool claudePathChanged = false, bool codexPathChanged = false)
    {
        Settings.Normalize();
        SettingsStore.Save(Settings);
        Theme.Use(Settings.Appearance);
        Usage.Configure(Settings.CliPath, Settings.RefreshMinutes);
        if (claudePathChanged) _ = Usage.RefreshAsync();
        UpdateCodex(codexPathChanged);
        foreach (var s in SpendServices) s.SetPeriod(Settings.Providers.SpendPeriod);
        UpdateSpendRings();
        foreach (var s in SpendServices)
        {
            if (keysChanged?.Contains(s.Source.Id) == true && _spendShown.Contains(s.Source.Id)) _ = s.RefreshAsync();
            else s.Recompute();   // a new budget or ringgit rate shows straight away
        }
        _sidebar?.ApplySettings();
    }

    // ---------------- Alerts ----------------

    private IntPtr _toastIcon;
    private readonly Dictionary<string, DateTimeOffset> _alertChecked = [];

    /// <summary>True once per new reading of a source, so refresh ticks don't re-check the same data.</summary>
    private bool IsFreshRead(string source, DateTimeOffset? dataTime)
    {
        if (dataTime is not { } t) return false;
        if (_alertChecked.TryGetValue(source, out var last) && last == t) return false;
        _alertChecked[source] = t;
        return true;
    }

    /// <summary>Demo numbers never alert, and nothing is evaluated (or remembered) while alerts are off.</summary>
    private bool AlertsOn => Settings.AlertsEnabled && !IsDemo;

    private void Notify(List<Alert> alerts, Func<Alert, (string Title, string Body)> text)
    {
        if (alerts.Count == 0) return;
        SettingsStore.Save(Settings); // remember what was shown, across restarts
        foreach (var a in alerts.OrderByDescending(a => a.Threshold)) ShowToast(text(a), urgent: a.Threshold >= Settings.AlertThresholds.Max());
    }

    private void ShowToast((string Title, string Body) text, bool urgent)
    {
        if (_tray is null) return;
        if (_toastIcon == IntPtr.Zero) _toastIcon = TrayIconRenderer.LoadAppIcon(48);
        _tray.ShowBalloon(text.Title, text.Body, urgent, _toastIcon);
    }

    /// <summary>Hand unused pages back after a card or panel closes (keeps the idle footprint small).</summary>
    public void TrimMemorySoon()
    {
        _trimTimer ??= new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(3) };
        _trimTimer.Stop();
        _trimTimer.Tick -= TrimNow;
        _trimTimer.Tick += TrimNow;
        _trimTimer.Start();
    }

    private void TrimNow(object? sender, EventArgs e)
    {
        _trimTimer?.Stop();
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        Win32.EmptyWorkingSet(Win32.GetCurrentProcess());
    }

    internal void Quit(int exitCode = 0)
    {
        Usage.Stop();
        _codexUsage?.Stop();
        foreach (var s in SpendServices) s.Stop();
        _tray?.Dispose();
        _tray = null;
        Shutdown(exitCode);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _showEvent?.Dispose();
        try { _instanceMutex?.ReleaseMutex(); } catch (Exception) { }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
