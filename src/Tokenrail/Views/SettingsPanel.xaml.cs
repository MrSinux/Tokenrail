using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Tokenrail.Core;
using Tokenrail.Core.Codex;
using Tokenrail.Core.Secrets;
using Tokenrail.Core.Spend;
using Tokenrail.Rendering;
using Tokenrail.Services;

namespace Tokenrail.Views;

/// <summary>
/// Settings inside the sidebar, grown out of the pill like a card, with "Sidebar" and "Token costs"
/// tabs. Nothing is kept until "Save changes"; closing without saving drops the edits. Keys go to
/// Windows Credential Manager on save and are never shown back, not even in part.
/// </summary>
public partial class SettingsPanel : UserControl
{
    private const string A = AdminKeys.AnthropicId, O = AdminKeys.OpenAIId;
    private const decimal MaxBudget = 1_000_000m, MaxRate = 1_000m;
    private static readonly int[] RefreshSteps = [1, 2, 3, 5, 10, 15];

    private readonly App _app;
    private readonly ISecretStore _secrets;
    private readonly IReadOnlyList<SidebarWindow.MonitorChoice> _monitors;
    private readonly HashSet<string> _hasKey = [];
    private readonly HashSet<string> _removing = [];
    private readonly bool _startupWasOn;
    private bool _loading = true;
    private int _refresh, _t1, _t2;
    private string? _claudePath, _codexPath;
    private Snapshot _original;

    /// <summary>Close the panel: after a save, or to drop the edits.</summary>
    public event Action? CloseRequested;

    /// <summary>The values the save button compares against, to know whether anything changed.</summary>
    private readonly record struct Snapshot(
        string Edge, string? Screen, string Look, bool Tuck, bool Codex, int Refresh, bool Alerts, int T1, int T2, bool Startup,
        string? ClaudePath, string? CodexPath, string BudgetA, string BudgetO, bool Today, string Rate);

    public SettingsPanel(App app, bool openCosts)
    {
        InitializeComponent();
        _app = app;
        _secrets = app.Secrets;
        _monitors = SidebarWindow.Monitors();
        _startupWasOn = StartupService.IsEnabled();

        AnthropicLogo.Data = ProviderLogos.Geometry("anthropic");
        OpenAILogo.Data = ProviderLogos.Geometry("openai");

        Load();
        if (openCosts) TabCosts.IsChecked = true;
        _loading = false;
        _original = Take();
        UpdateSaveButton();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseRequested?.Invoke();
        };
    }

    private AppSettings S => _app.Settings;

    // ---------------- Load ----------------

    private void Load()
    {
        (string.Equals(S.Sidebar.Edge, "Left", StringComparison.OrdinalIgnoreCase) ? EdgeLeft : EdgeRight).IsChecked = true;
        BuildScreens(S.Sidebar.Monitor);
        (S.Appearance switch { Appearance.Light => LookLight, Appearance.Dark => LookDark, _ => LookAuto }).IsChecked = true;
        Tuck.IsChecked = S.Sidebar.Tuck;

        CodexRing.IsChecked = S.Providers.CodexPlanEnabled;
        _refresh = S.RefreshMinutes;
        ShowRefresh();

        Alerts.IsChecked = S.AlertsEnabled;
        _t1 = S.AlertThresholds.Count > 0 ? S.AlertThresholds[0] : 80;
        _t2 = S.AlertThresholds.Count > 1 ? S.AlertThresholds[1] : 95;
        ShowThresholds();

        StartWithWindows.IsChecked = _startupWasOn;
        _claudePath = S.CliPath;
        _codexPath = S.Providers.CodexCliPath;
        ShowPaths();

        foreach (var id in new[] { A, O })
            if (KeyStored(id)) _hasKey.Add(id);
        AnthropicBudget.Text = AmountInput.Format(S.Providers.BudgetFor(A));
        OpenAIBudget.Text = AmountInput.Format(S.Providers.BudgetFor(O));
        (S.Providers.SpendPeriod == SpendPeriod.Today ? PeriodToday : PeriodMonth).IsChecked = true;
        Rate.Text = AmountInput.Format(S.Providers.MyrPerUsd);
        ShowPeriod();
        ShowKeys();
        ShowHints();
    }

    private bool KeyStored(string id)
    {
        try { return _secrets.Exists(AdminKeys.SecretNameFor(id)); }
        catch (Exception) { return false; }
    }

    private void BuildScreens(string current)
    {
        ScreenChoices.Children.Clear();
        if (_monitors.Count < 2)
        {
            ScreenRow.Visibility = Visibility.Collapsed;
            return;
        }
        var chosen = _monitors.FirstOrDefault(m => string.Equals(m.Device, current, StringComparison.OrdinalIgnoreCase))
                     ?? _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors[0];
        foreach (var m in _monitors)
        {
            var rb = new RadioButton
            {
                Content = m.Label,
                GroupName = "screen",
                Style = (Style)FindResource("Segment"),
                Tag = m.Device,
                IsChecked = m == chosen,
                ToolTip = m.IsPrimary ? "Main display" : $"Display {m.Label}",
            };
            AutomationProperties.SetName(rb, m.IsPrimary ? $"Display {m.Label}, the main display" : $"Display {m.Label}");
            rb.Checked += Changed;
            ScreenChoices.Children.Add(rb);
        }
    }

    private string? SelectedScreen() =>
        ScreenChoices.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string;

    private string SelectedLook() =>
        LookLight.IsChecked == true ? Appearance.Light : LookDark.IsChecked == true ? Appearance.Dark : Appearance.Auto;

    /// <summary>The one thing that shows before it is saved, because a look can only be judged by
    /// looking. Closing without saving puts the saved one back (<see cref="SidebarWindow.ClosePanel"/>).</summary>
    private void Look_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _app.Theme.Use(SelectedLook());
        Changed(sender, e);
    }

    // ---------------- Change tracking ----------------

    private Snapshot Take() => new(
        EdgeLeft.IsChecked == true ? "Left" : "Right", SelectedScreen(), SelectedLook(), Tuck.IsChecked == true, CodexRing.IsChecked == true,
        _refresh, Alerts.IsChecked == true, _t1, _t2, StartWithWindows.IsChecked == true, _claudePath, _codexPath,
        AnthropicBudget.Text.Trim(), OpenAIBudget.Text.Trim(), PeriodToday.IsChecked == true, Rate.Text.Trim());

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        // Editing a field clears what was wrong with it.
        if (sender == AnthropicBudget) AnthropicBudgetProblem.Visibility = Visibility.Collapsed;
        else if (sender == OpenAIBudget) OpenAIBudgetProblem.Visibility = Visibility.Collapsed;
        else if (sender == Rate) RateProblem.Visibility = Visibility.Collapsed;
        ShowHints();
        UpdateSaveButton();
    }

    private void UpdateSaveButton()
    {
        if (_loading) return;
        var keysEdited = AnthropicKey.Password.Length > 0 || OpenAIKey.Password.Length > 0 || _removing.Count > 0;
        SaveButton.IsEnabled = keysEdited || Take() != _original;
    }

    private void ShowHints()
    {
        AnthropicHint.Visibility = AnthropicKey.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenAIHint.Visibility = OpenAIKey.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        AnthropicBudgetHint.Visibility = AnthropicBudget.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenAIBudgetHint.Visibility = OpenAIBudget.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RateHint.Visibility = Rate.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- Tabs ----------------

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (SidebarPage is null || CostsPage is null) return;   // during InitializeComponent
        var costs = TabCosts.IsChecked == true;
        SidebarPage.Visibility = costs ? Visibility.Collapsed : Visibility.Visible;
        CostsPage.Visibility = costs ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- Sidebar tab ----------------

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var delta = int.Parse((string)((Button)sender).Tag);
        var i = Array.FindIndex(RefreshSteps, s => s >= _refresh);
        if (i < 0) i = RefreshSteps.Length - 1;
        _refresh = RefreshSteps[Math.Clamp(i + delta, 0, RefreshSteps.Length - 1)];
        ShowRefresh();
        UpdateSaveButton();
    }

    private void ShowRefresh() => RefreshValue.Text = $"{_refresh} min";

    private void Alerts_Changed(object sender, RoutedEventArgs e)
    {
        ShowThresholds();
        Changed(sender, e);
    }

    private void Threshold_Click(object sender, RoutedEventArgs e)
    {
        var parts = ((string)((Button)sender).Tag).Split(':');
        var delta = int.Parse(parts[1]);
        // Keep first below second, both within 50..100.
        if (parts[0] == "0") _t1 = Math.Clamp(_t1 + delta, 50, _t2 - 5);
        else _t2 = Math.Clamp(_t2 + delta, _t1 + 5, 100);
        ShowThresholds();
        UpdateSaveButton();
    }

    private void ShowThresholds()
    {
        Threshold1.Text = $"{_t1}%";
        Threshold2.Text = $"{_t2}%";
        var on = Alerts.IsChecked == true;
        ThresholdRow.IsEnabled = on;
        ThresholdRow.Opacity = on ? 1 : 0.4;
    }

    private void ShowPaths()
    {
        ShowPath(ClaudeStatus, ClaudeAuto, _claudePath, CliLocator.Locate(_claudePath));
        var codex = App.IsDemo ? "codex.exe" : CodexLocator.Locate(_codexPath);
        ShowPath(CodexStatus, CodexAuto, _codexPath, codex);
        CodexRingNote.Text = codex is null
            ? "Codex isn't on this PC, so this ring can't show."
            : "Codex limits, read from Codex on this PC.";
    }

    private static void ShowPath(TextBlock status, Button auto, string? chosen, string? found)
    {
        var own = !string.IsNullOrWhiteSpace(chosen);
        status.Text = own && CliLocator.IsUsable(chosen) ? "Your pick"
            : own && found is not null ? "Your pick is missing, using another"
            : found is not null ? "Found"
            : "Not found";
        status.ToolTip = App.IsDemo || found is null ? null : found;
        auto.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClaudeBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (Browse("Find Claude Code (claude.exe)", "Claude Code|claude.exe;claude.cmd|Programs|*.exe;*.cmd") is not { } path) return;
        _claudePath = path;
        ShowPaths();
        UpdateSaveButton();
    }

    private void CodexBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (Browse("Find Codex (codex.exe)", "Codex|codex.exe;codex.cmd|Programs|*.exe;*.cmd") is not { } path) return;
        _codexPath = path;
        ShowPaths();
        UpdateSaveButton();
    }

    private void ClaudeAuto_Click(object sender, RoutedEventArgs e)
    {
        _claudePath = null;
        ShowPaths();
        UpdateSaveButton();
    }

    private void CodexAuto_Click(object sender, RoutedEventArgs e)
    {
        _codexPath = null;
        ShowPaths();
        UpdateSaveButton();
    }

    private string? Browse(string title, string filter)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return dlg.ShowDialog(Window.GetWindow(this)) == true ? dlg.FileName : null;
    }

    // ---------------- Token costs tab ----------------

    private void Key_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var id = (string)((PasswordBox)sender).Tag;
        // Typing a new key replaces the stored one, so a pending removal no longer applies.
        if (((PasswordBox)sender).Password.Length > 0) _removing.Remove(id);
        (id == A ? AnthropicKeyProblem : OpenAIKeyProblem).Visibility = Visibility.Collapsed;
        ShowKeys();
        Changed(sender, e);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var id = (string)((Button)sender).Tag;
        if (!_removing.Remove(id))
        {
            _removing.Add(id);
            (id == A ? AnthropicKey : OpenAIKey).Clear();
        }
        ShowKeys();
        Changed(sender, e);
    }

    private void ShowKeys()
    {
        ShowKey(A, AnthropicKey, AnthropicState, AnthropicRemove, AnthropicHint, AdminKeys.AnthropicPrefix + "...");
        ShowKey(O, OpenAIKey, OpenAIState, OpenAIRemove, OpenAIHint, AdminKeys.OpenAIPrefix + "...");
    }

    private void ShowKey(string id, PasswordBox box, TextBlock state, Button remove, TextBlock hint, string example)
    {
        var has = _hasKey.Contains(id);
        var removing = _removing.Contains(id);
        var typed = box.Password.Length > 0;
        state.Text = removing ? "Removed on save"
            : typed ? (has ? "Replaced on save" : "New key")
            : has ? "Key saved" : "No key";
        state.SetResourceReference(TextBlock.ForegroundProperty, removing ? "Brush.AmberText" : has && !typed ? "Brush.TextSecondary" : "Brush.TextTertiary");
        remove.Visibility = has && !typed ? Visibility.Visible : Visibility.Collapsed;
        remove.Content = removing ? "Undo" : "Remove";
        hint.Text = has && !removing ? "Paste a new key to replace it" : $"Paste an Admin key ({example})";
    }

    private void Period_Checked(object sender, RoutedEventArgs e)
    {
        ShowPeriod();
        Changed(sender, e);
    }

    private void ShowPeriod()
    {
        var per = PeriodToday.IsChecked == true ? "a day" : "a month";
        AnthropicPer.Text = per;
        OpenAIPer.Text = per;
    }

    // ---------------- Save and close ----------------

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in new[] { AnthropicKeyProblem, OpenAIKeyProblem, AnthropicBudgetProblem, OpenAIBudgetProblem, RateProblem, SaveProblem })
            t.Visibility = Visibility.Collapsed;

        // 1. Check everything first, so a mistake changes nothing.
        var keyA = AdminKeys.Check(A, AnthropicKey.Password);
        var keyO = AdminKeys.Check(O, OpenAIKey.Password);
        var okA = AmountInput.TryParse(AnthropicBudget.Text, MaxBudget, out var budgetA, out var problemA);
        var okO = AmountInput.TryParse(OpenAIBudget.Text, MaxBudget, out var budgetO, out var problemO);
        var okR = AmountInput.TryParse(Rate.Text, MaxRate, out var rate, out var problemR);
        var bad = false;
        bad |= Problem(AnthropicKeyProblem, keyA.Ok ? null : keyA.Problem);
        bad |= Problem(OpenAIKeyProblem, keyO.Ok ? null : keyO.Problem);
        bad |= Problem(AnthropicBudgetProblem, okA ? null : problemA);
        bad |= Problem(OpenAIBudgetProblem, okO ? null : problemO);
        bad |= Problem(RateProblem, okR ? null : problemR);
        if (bad)
        {
            TabCosts.IsChecked = true;
            return;
        }

        // 2. Keys, straight to Credential Manager. If Windows refuses, stop before anything else changes.
        var keysChanged = new List<string>();
        try
        {
            foreach (var (id, check) in new[] { (A, keyA), (O, keyO) })
            {
                var name = AdminKeys.SecretNameFor(id);
                if (check.Key is { } key)
                {
                    _secrets.Write(name, key);
                    keysChanged.Add(id);
                }
                else if (_removing.Contains(id))
                {
                    _secrets.Delete(name);
                    keysChanged.Add(id);
                }
            }
        }
        catch (Exception)
        {
            Problem(SaveProblem, keysChanged.Count == 0
                ? "Windows Credential Manager didn't take the key, so nothing was changed. Try again."
                : "Windows Credential Manager took one key but not the other. Nothing else was changed. Try again.");
            if (keysChanged.Count > 0) _app.ApplySettings(keysChanged);
            return;
        }
        AnthropicKey.Clear();
        OpenAIKey.Clear();

        // 3. Everything else.
        var screen = SelectedScreen();
        if (screen is not null && screen != _original.Screen)
        {
            S.Sidebar.Monitor = screen;
            S.Sidebar.Offset = -1;   // a new screen starts in the middle
        }
        S.Sidebar.Edge = EdgeLeft.IsChecked == true ? "Left" : "Right";
        S.Sidebar.Tuck = Tuck.IsChecked == true;
        S.Appearance = SelectedLook();
        S.Providers.CodexPlanEnabled = CodexRing.IsChecked == true;
        var codexPathChanged = !string.Equals(S.Providers.CodexCliPath, _codexPath, StringComparison.OrdinalIgnoreCase);
        var claudePathChanged = !string.Equals(S.CliPath, _claudePath, StringComparison.OrdinalIgnoreCase);
        S.Providers.CodexCliPath = _codexPath;
        S.CliPath = _claudePath;
        S.RefreshMinutes = _refresh;
        S.AlertsEnabled = Alerts.IsChecked == true;
        S.AlertThresholds = [_t1, _t2];
        S.Providers.Budgets[A] = budgetA ?? 0;
        S.Providers.Budgets[O] = budgetO ?? 0;
        S.Providers.SpendPeriod = PeriodToday.IsChecked == true ? SpendPeriod.Today : SpendPeriod.Month;
        S.Providers.MyrPerUsd = rate;
        if ((StartWithWindows.IsChecked == true) != _startupWasOn) StartupService.Set(StartWithWindows.IsChecked == true);

        _app.ApplySettings(keysChanged, claudePathChanged, codexPathChanged);
        CloseRequested?.Invoke();
    }

    private static bool Problem(TextBlock where, string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        where.Text = text;
        where.Visibility = Visibility.Visible;
        return true;
    }
}
