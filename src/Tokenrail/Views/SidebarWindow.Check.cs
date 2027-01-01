using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Tokenrail.Core;
using static Tokenrail.Native.Win32;

namespace Tokenrail.Views;

/// <summary>
/// Dev aid (<c>--check &lt;file&gt;</c>, demo data only): plays displays waking in the wrong order,
/// clicks on rings and pins, and light and dark, on the real window with its real timers, and writes what happened. The
/// displays and the mouse are made up and the window is fully transparent, so nothing shows on screen.
/// </summary>
public partial class SidebarWindow
{
    // A 2560x1440 main display with an upright 1440x2560 one to its left, as Windows reports them.
    private static readonly DisplayArea Main = new(@"\\.\CHECK3", new(0, 0, 2560, 1440), new(0, 0, 2560, 1392), true);
    private static readonly DisplayArea Side = new(@"\\.\CHECK1", new(-1440, -1301, 0, 1259), new(-1440, -1301, 0, 1211), false);
    // The upright one alone is the main display, so it starts at 0,0.
    private static readonly DisplayArea SideAlone = new(@"\\.\CHECK1", new(0, 0, 1440, 2560), new(0, 0, 1440, 2512), true);
    private static readonly (int X, int Y) FarAway = (-20000, -20000);

    /// <summary>Returns how many checks failed.</summary>
    internal async Task<int> RunChecksAsync(string file)
    {
        var lines = new List<string>();
        var failed = 0;
        void Expect(string what, bool ok, string saw = "")
        {
            if (!ok) failed++;
            lines.Add($"{(ok ? "ok  " : "FAIL")} {what}{(saw.Length > 0 ? "  [" + saw + "]" : "")}");
        }

        IReadOnlyList<DisplayArea> displays = [Side, Main];
        var mouse = FarAway;
        _displaySource = () => displays;
        _cursorSource = () => mouse;
        _settings.Sidebar.Monitor = Main.Device;
        ApplySettings();
        await Task.Delay(4200);   // past the hello slide-out

        // ---- Bug 1: the displays wake one at a time ----
        string Where() { GetWindowRect(_hwnd, out var r); return $"right edge {r.Right}, middle {r.Top + (r.Bottom - r.Top) / 2}"; }
        bool AtMainEdge() { GetWindowRect(_hwnd, out var r); return r.Right == Main.Work.Right && Math.Abs((r.Top + r.Bottom) / 2 - Main.Work.Bottom / 2) <= 2; }
        Expect("starts at the main display's right edge", AtMainEdge(), Where());

        for (var round = 1; round <= 3; round++)
        {
            displays = [SideAlone];
            Place();   // what WM_DISPLAYCHANGE does
            GetWindowRect(_hwnd, out var stray);
            Expect($"wake {round}: the upright display alone takes it", stray.Right == 1440, Where());
            await Task.Delay(300);

            displays = [Side, Main];
            Place();
            // Windows puts the window back where it was a moment ago, and tells nobody.
            SetWindowPos(_hwnd, IntPtr.Zero, stray.Left, stray.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            Expect($"wake {round}: Windows left it in the middle", !AtMainEdge(), Where());
            await Task.Delay(2500);
            Expect($"wake {round}: back at the main display's right edge", AtMainEdge(), Where());
        }

        // ---- Bug 2: what keeps a card open ----
        var first = _vm.Items[0];
        var second = _vm.Items[1];
        string State() => $"card {(_open is null ? "closed" : _open == first ? "1" : "2")}, pin {(_pinned is null ? "off" : "on")}, {(_expand.Target > 0 ? "out" : "tucked")}";
        bool Tucked() => _open is null && _expand.Target == 0;
        (int, int) OnThePill() { GetWindowRect(_hwnd, out var r); return (r.Right - 20, (r.Top + r.Bottom) / 2); }
        void Enter() { mouse = OnThePill(); PointerEntered(); }
        void Leave() { mouse = FarAway; PointerLeft(); }

        Enter();
        ClickRing(first);
        await Task.Delay(3000);
        Expect("ring click: its card is open while the mouse is there", _open == first && _pinned is null, State());
        ClickRing(second);
        Expect("another ring click: that card, still not pinned", _open == second && _pinned is null, State());
        Leave();
        await Task.Delay(3000);
        Expect("mouse away after a ring click: tucked", Tucked(), State());

        Enter();
        ShowCard(first);
        ClickPin(first);
        Leave();
        await Task.Delay(3000);
        Expect("pinned, mouse away: stays open", _open == first && _pinned == first, State());
        Enter();
        ClickPin(first);
        Leave();
        await Task.Delay(3000);
        Expect("unpinned, mouse away: tucked", Tucked(), State());

        Enter();
        ShowCard(first);
        ClickPin(first);
        ClickRing(first);
        Leave();
        await Task.Delay(3000);
        Expect("pinned, then its ring clicked, mouse away: tucked", Tucked(), State());

        Enter();
        ShowCard(second);
        mouse = FarAway;   // the window moved out from under it: no MouseLeave
        await Task.Delay(3500);
        Expect("window gone from under the mouse, no \"mouse left\": tucked", Tucked(), State());

        // ---- Light and dark ----
        var theme = App.Current.Theme;
        var windows = (AppsDark: true, TaskbarDark: true);
        theme.WindowsModes = () => windows;
        theme.Refresh();   // what WM_SETTINGCHANGE does
        string Look() => $"shape {ShapeGrey()}, gear {GearGrey()}, ring {_vm.Items[0].RingColors[0]}, setting {_settings.Appearance}";
        // The shape, an icon on it and a ring's colour have to agree, or something was left behind.
        bool IsLook(bool dark) => theme.Dark == dark && ShapeGrey() is var s && (dark ? s is > 10 and < 60 : s > 230)
            && (dark ? GearGrey() > 200 : GearGrey() < 60)
            && (_vm.Items[0].RingColors[0].R > 0xD8) == dark;
        void Try(Func<SettingsPanel, RadioButton> which) => which(_panel!).IsChecked = true;
        void Save() => _panel!.SaveButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Expect("auto, Windows dark: dark", IsLook(true), Look());
        windows = (false, true);
        theme.Refresh();
        Expect("auto, Windows' apps go light: light, without a restart", IsLook(false), Look());
        Expect("the tray icon still goes by the taskbar, which is dark", theme.TaskbarDark);

        Enter();
        ShowCard(second);
        await Task.Delay(1000);
        var bar = ((SolidColorBrush)CardHost.FindResource("Brush.Calm")).Color;
        windows = (true, true);
        theme.Refresh();
        Expect("an open card's bars change with the rest", ((SolidColorBrush)CardHost.FindResource("Brush.Calm")).Color != bar && IsLook(true), Look());

        OpenPanel();
        Expect("settings show auto", _panel!.LookAuto.IsChecked == true && !_panel.SaveButton.IsEnabled);
        Try(p => p.LookLight);
        Expect("light picked in settings: light at once, not saved yet", IsLook(false) && _panel.SaveButton.IsEnabled && _settings.Appearance == Appearance.Auto, Look());
        ClosePanel();
        Expect("closed without saving: dark again", IsLook(true) && _settings.Appearance == Appearance.Auto, Look());
        await Task.Delay(1500);

        OpenPanel();
        Try(p => p.LookLight);
        Save();
        Expect("light saved: light, while Windows is dark", IsLook(false) && _settings.Appearance == Appearance.Light && !_panelOpen, Look());
        await Task.Delay(1500);
        OpenPanel();
        Expect("settings show light", _panel!.LookLight.IsChecked == true);
        Try(p => p.LookDark);
        Save();
        windows = (false, false);
        theme.Refresh();
        Expect("dark saved: stays dark when Windows goes light", IsLook(true) && _settings.Appearance == Appearance.Dark, Look());
        await Task.Delay(1500);
        OpenPanel();
        Try(p => p.LookAuto);
        Save();
        Expect("back to auto: light, like Windows", IsLook(false) && _settings.Appearance == Appearance.Auto, Look());

        lines.Add(failed == 0 ? "all checks pass" : $"{failed} failed");
        await File.WriteAllLinesAsync(file, lines);
        return failed;
    }

    /// <summary>How bright the pill or the tab really is, read from what was drawn close to the edge (0 black, 255 white).</summary>
    private int ShapeGrey()
    {
        var bmp = _surface.Bitmap!;
        var s = bmp.DpiX / 96;
        var px = new byte[4];
        bmp.CopyPixels(new Int32Rect((int)(X(3) * s), (int)(PillCenterY * s), 1, 1), px, 4, 0);
        return (px[0] + px[1] + px[2]) / 3;
    }

    private int GearGrey()
    {
        var c = ((SolidColorBrush)Gear.Children.OfType<TextBlock>().First().Foreground).Color;
        return (c.R + c.G + c.B) / 3;
    }
}
