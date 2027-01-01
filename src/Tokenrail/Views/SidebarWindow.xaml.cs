using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Tokenrail.Core;
using Tokenrail.Native;
using Tokenrail.Rendering;
using Tokenrail.Services;
using Tokenrail.ViewModels;
using static Tokenrail.Native.Win32;

namespace Tokenrail.Views;

/// <summary>
/// The sidebar: a slim pill of usage rings docked to a screen edge. Hovering a ring grows a card
/// out of the pill as one liquid shape (see <see cref="LiquidSurface"/>); moving to another ring
/// slides and morphs it there. When the pointer leaves, the card is absorbed back and the pill
/// tucks into a slim tab. It is a topmost, non-activating tool window that only the shape itself
/// takes the mouse in (the transparent rest of the window lets clicks through).
/// </summary>
public partial class SidebarWindow : Window
{
    // Layout in DIPs. "U" is the distance in from the docked screen edge.
    private const double PillW = 60, TabW = 7, TabH = 58;
    private const double Gap = 8, CardW = 250, PanelW = 316, Pad = 18;
    private const double MinOverflow = 180;           // room above and below the pill for a card
    private const double MinWindowH = 640;             // and enough height for the settings panel
    private const double RingSlot = 66, GearSlot = 44, PillPadTop = 12, PillPadBottom = 8;
    private const double PillRadius = 26, TabRadius = 3.5, CardRadius = 22;
    private const double ClosedCardW = -(Gap + 10);   // tucked inside the pill: invisible
    private const double ClosedCardH = 26;

    private static double WindowW => PillW + Gap + Math.Max(CardW, PanelW) + Pad;

    private readonly RailViewModel _vm;
    private readonly AppSettings _settings;
    private readonly LiquidSurface _surface = new();
    private readonly Spring _expand = new(0, 15, 0.72, 0.002);
    private readonly Spring _cardW = new(ClosedCardW, 18, 0.7, 0.05);
    private readonly Spring _cardH = new(ClosedCardH, 18, 0.74, 0.05);
    private readonly Spring _cardY = new(0, 20, 0.8, 0.05);
    private readonly Spring _contentFade = new(0, 22, 1.0, 0.004);
    private readonly Spring _gearGlow = new(0, 24, 1.0, 0.01);
    private readonly Func<double, bool> _frame;

    private readonly DispatcherTimer _closeTimer = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private readonly DispatcherTimer _tuckTimer = new() { Interval = TimeSpan.FromMilliseconds(1100) };
    private readonly DispatcherTimer _introTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
    private readonly DispatcherTimer _guard = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly WinEventProc _foregroundProc;
    private IntPtr _foregroundHook;
    private IntPtr _hwnd;

    private bool _wanted, _pointerInside, _tuckDue, _intro, _gearHovered;
    private RailItem? _open;      // the item whose card is open (null while closed or closing)
    private RailItem? _pinned;
    // Settings: open, and whether the shape shows the panel (it still does while closing).
    private bool _panelOpen, _hostPanel;
    private SettingsPanel? _panel;
    private IntPtr _returnFocusTo;
    private double _cardContentH = 120;
    private double _workTopDip, _workBottomDip;
    private ScreenRect _placedWork;            // the display area it was last placed on
    private (int Left, int Top) _placedAt;     // and the top left corner it was given

    // Press, click and vertical drag.
    private bool _pressed, _dragging;
    private POINT _pressPoint;
    private int _pressTop;

    public SidebarWindow(RailViewModel vm, AppSettings settings)
    {
        InitializeComponent();
        _vm = vm;
        _settings = settings;
        _frame = Frame;
        _foregroundProc = OnForegroundChanged;
        RingList.ItemsSource = vm.Items;
        TabDots.ItemsSource = vm.Items;
        vm.Items.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(Place, DispatcherPriority.Background);

        SourceInitialized += OnSourceInitialized;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place, DispatcherPriority.Background);

        Root.MouseEnter += (_, _) => PointerEntered();
        Root.MouseMove += OnMouseMove;
        Root.MouseLeave += (_, _) => { if (!_pressed) PointerLeft(); };
        Root.MouseLeftButtonDown += OnPress;
        Root.MouseLeftButtonUp += OnRelease;
        Root.MouseRightButtonUp += (_, e) =>
        {
            if (_panelOpen && PanelHost.IsMouseOver) return;   // the fields' own menus (paste) win
            e.Handled = true;
            App.Current.ShowMenu();
        };
        Root.LostMouseCapture += (_, _) => { if (_dragging) EndDrag(); _pressed = false; };

        // Settings take the keyboard while open: Esc puts them away wherever focus is.
        PreviewKeyDown += (_, e) =>
        {
            if (!_panelOpen || e.Key != Key.Escape) return;
            e.Handled = true;
            ClosePanel();
        };
        Activated += (_, _) =>
        {
            if (_panelOpen && _panel is { IsKeyboardFocusWithin: false }) Keyboard.Focus(_panel);
        };

        // Card content can change height while open (a limit appears, a problem state, a refresh).
        CardHost.SizeChanged += (_, e) =>
        {
            if (_open is null || Math.Abs(e.NewSize.Height - _cardContentH) < 0.5) return;
            _cardContentH = Math.Ceiling(e.NewSize.Height);
            _cardH.Target = _cardContentH;
            _cardY.Target = ClampCardY(RingCenterY(Math.Max(0, _vm.Items.IndexOf(_open))), _cardContentH);
            AnimationLoop.Run(_frame);
        };
        // Switching settings tabs changes the panel's height: the shape follows.
        PanelHost.SizeChanged += (_, e) =>
        {
            if (!_panelOpen || Math.Abs(e.NewSize.Height - _cardContentH) < 0.5) return;
            _cardContentH = Math.Ceiling(e.NewSize.Height);
            _cardH.Target = _cardContentH;
            _cardY.Target = ClampCardY(GearCenterY, _cardContentH);
            AnimationLoop.Run(_frame);
        };
        _closeTimer.Tick += (_, _) => { _closeTimer.Stop(); if (!_pointerInside && !_panelOpen) ShowCard(_pinned); };
        _tuckTimer.Tick += (_, _) => { _tuckTimer.Stop(); _tuckDue = true; UpdateExpand(); };
        _introTimer.Tick += (_, _) => { _introTimer.Stop(); _intro = false; if (!_pointerInside) _tuckDue = true; UpdateExpand(); };
        _guard.Tick += (_, _) => Guard();
    }

    private bool RightEdge => !string.Equals(_settings.Sidebar.Edge, "Left", StringComparison.OrdinalIgnoreCase);
    private bool Tucks => _settings.Sidebar.Tuck;
    private double FullPillHeight => PillPadTop + Math.Max(1, _vm.Items.Count) * RingSlot + GearSlot + PillPadBottom;
    /// <summary>Room above and below the pill; a short pill gets more, so the settings panel fits.</summary>
    private double Overflow => Math.Max(MinOverflow, Math.Ceiling((MinWindowH - FullPillHeight) / 2));
    private double PillCenterY => Overflow + FullPillHeight / 2;
    private double RingCenterY(int index) => Overflow + PillPadTop + index * RingSlot + 4 + 22;
    private double GearCenterY => Overflow + PillPadTop + _vm.Items.Count * RingSlot + GearSlot / 2;

    /// <summary>Window x for a distance in from the docked edge.</summary>
    private double X(double u) => RightEdge ? WindowW - u : u;
    private double U(double x) => RightEdge ? WindowW - x : x;

    // ---------------- Lifecycle ----------------

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowEffects.MakeToolWindow(this, noActivate: true);
        // MakeToolWindow adds a resize frame for the popup's shadow; this window draws its own.
        const int GWL_STYLE = -16, WS_THICKFRAME = 0x00040000;
        var style = (long)GetWindowLongPtr(_hwnd, GWL_STYLE) & ~(long)WS_THICKFRAME;
        SetWindowLongPtr(_hwnd, GWL_STYLE, new IntPtr(style));
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        Place();
    }

    public void Start()
    {
        _wanted = true;
        if (_foregroundHook == IntPtr.Zero)
            _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _foregroundProc, 0, 0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _guard.Start();
        // Say hello: slide out, then tuck away after a moment so you see where it lives.
        _intro = true;
        _tuckDue = false;
        _introTimer.Start();
        Evaluate();
        UpdateExpand();
    }

    public void Stop()
    {
        ClosePanel();
        _wanted = false;
        _guard.Stop();
        if (_foregroundHook != IntPtr.Zero) { UnhookWinEvent(_foregroundHook); _foregroundHook = IntPtr.Zero; }
        Hide();
    }

    public bool HasPinnedCard => _pinned is not null;

    /// <summary>From the tray icon: open the first card and keep it open, or put it all away again.</summary>
    public void TogglePinnedFirst()
    {
        ClosePanel();
        if (_pinned is not null)
        {
            SetPinned(null);
            _tuckDue = !_pointerInside;
            ShowCard(null);
        }
        else if (_vm.Items.Count > 0)
        {
            SetPinned(_vm.Items[0]);
            ShowCard(_vm.Items[0]);
        }
        UpdateExpand();
    }

    // ---------------- Visibility and placement ----------------

    private void Evaluate()
    {
        if (!_wanted) return;
        var mon = PickMonitor();
        var show = SnapMode || !ForegroundIsFullScreen(mon.Bounds);
        if (show && !IsVisible)
        {
            Show();
            Place();
        }
        else if (!show && IsVisible)
        {
            Hide();
        }
    }

    private void Guard()
    {
        if (!_wanted) return;
        Evaluate();
        if (!IsVisible) return;
        // Look at where the window really is, not only at where it was last put: after the displays
        // wake, Windows can move it by itself, with nothing else to tell us.
        GetWindowRect(_hwnd, out var r);
        if (Docking.NeedsPlacing(PickMonitor().Work, _placedWork, (r.Left, r.Top), _placedAt, _dragging)) Place();
        CheckPointer();
        BringToTop();
    }

    /// <summary>If the window moved out from under the mouse, no MouseLeave comes: treat it as one.</summary>
    private void CheckPointer()
    {
        GetWindowRect(_hwnd, out var r);
        var (x, y) = _cursorSource();
        if (Docking.PointerSlippedAway(_pointerInside, _pressed, ToScreenRect(r), x, y)) PointerLeft();
    }

    private static (int X, int Y) CursorPosition()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    private static ScreenRect ToScreenRect(RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);

    private void OnForegroundChanged(IntPtr hook, int evt, IntPtr hwnd, int idObject, int idChild, int thread, int time)
    {
        Evaluate();
        if (IsVisible) BringToTop();
    }

    private void BringToTop() =>
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    // Where the displays and the mouse are. --check puts its own in to play a wake from sleep.
    private Func<IReadOnlyList<DisplayArea>> _displaySource = Displays;
    private Func<(int X, int Y)> _cursorSource = CursorPosition;

    private static IReadOnlyList<DisplayArea> Displays()
    {
        var found = new List<DisplayArea>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            found.Add(ToDisplayArea(MonitorInfo(h)));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static DisplayArea ToDisplayArea(MONITORINFOEX mi) =>
        new(mi.szDevice, ToScreenRect(mi.rcMonitor), ToScreenRect(mi.rcWork), (mi.dwFlags & 1) != 0);

    private DisplayArea PickMonitor() =>
        Docking.Pick(_displaySource(), _settings.Sidebar.Monitor)
        ?? ToDisplayArea(MonitorInfo(MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY)));

    /// <summary>A display the sidebar can sit on. Label is Windows' own number where the device name has one.</summary>
    public sealed record MonitorChoice(string Device, string Label, bool IsPrimary);

    public static IReadOnlyList<MonitorChoice> Monitors()
    {
        var found = new List<(string Device, bool Primary)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = MonitorInfo(h);
            found.Add((mi.szDevice, (mi.dwFlags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        // "\\.\DISPLAY3" -> "3"; fall back to the order found if names don't give distinct numbers.
        var labels = found.Select(m => new string(m.Device.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray())).ToList();
        var usable = labels.All(l => l.Length > 0) && labels.Distinct().Count() == labels.Count;
        return found.Select((m, i) => new MonitorChoice(m.Device, usable ? labels[i] : (i + 1).ToString(), m.Primary))
                    .OrderBy(m => usable && int.TryParse(m.Label, out var n) ? n : 0)
                    .ToList();
    }

    private void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        var work = PickMonitor().Work;
        var workRect = new RECT { Left = work.Left, Top = work.Top, Right = work.Right, Bottom = work.Bottom };
        var monitorHandle = MonitorFromRect(ref workRect, MONITOR_DEFAULTTONEAREST);
        // Move onto the target monitor first so WPF adopts its DPI before we size ourselves.
        if (MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST) != monitorHandle)
            SetWindowPos(_hwnd, HWND_TOPMOST, work.Left, work.Top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        var s = VisualTreeHelper.GetDpi(this).DpiScaleX;

        Width = WindowW;
        Height = FullPillHeight + 2 * Overflow;
        var wPx = (int)Math.Ceiling(Width * s);
        var hPx = (int)Math.Ceiling(Height * s);
        var (left, top) = Docking.Spot(work, RightEdge, _settings.Sidebar.Offset, s, wPx, FullPillHeight, PillCenterY);
        SetWindowPos(_hwnd, HWND_TOPMOST, left, top, wPx, hPx, SWP_NOACTIVATE);
        _placedWork = work;
        _placedAt = (left, top);
        _workTopDip = (work.Top - top) / s;
        _workBottomDip = (work.Bottom - top) / s;

        if (_surface.EnsureSize(Width, Height, DocsMode ? DocsScale : s)) Surface.Source = _surface.Bitmap;
        Layer.Width = Width;
        Layer.Height = Height;
        Canvas.SetLeft(PillContent, X(PillW) - (RightEdge ? 0 : PillW));
        Canvas.SetTop(PillContent, Overflow);
        LayoutFrame();
        AnimationLoop.Run(_frame);
    }

    private bool ForegroundIsFullScreen(ScreenRect monitor)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _hwnd || fg == GetShellWindow() || fg == GetDesktopWindow()) return false;
        var cls = ClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
            return false;
        if (!GetWindowRect(fg, out var r)) return false;
        return r.Left <= monitor.Left && r.Top <= monitor.Top && r.Right >= monitor.Right && r.Bottom >= monitor.Bottom;
    }

    // ---------------- Pointer ----------------

    private void PointerEntered()
    {
        _pointerInside = true;
        _closeTimer.Stop();
        _tuckTimer.Stop();
        _tuckDue = false;
        UpdateExpand();
    }

    private void PointerLeft()
    {
        _pointerInside = false;
        _gearHovered = false;
        _gearGlow.Target = _panelOpen ? 1 : 0;
        _closeTimer.Stop();
        _closeTimer.Start();
        if (Tucks && _pinned is null && !_panelOpen)
        {
            _tuckTimer.Stop();
            _tuckTimer.Start();
        }
        AnimationLoop.Run(_frame);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_pointerInside) PointerEntered();
        if (_pressed)
        {
            DragTo();
            return;
        }
        var p = e.GetPosition(this);
        var hit = HitTest(p);
        var gear = hit == Hit.Gear;
        if (gear != _gearHovered)
        {
            _gearHovered = gear;
            _gearGlow.Target = gear || _panelOpen ? 1 : 0;
            AnimationLoop.Run(_frame);
        }
        if (_panelOpen) return;   // settings stay put until saved or closed
        if (hit == Hit.Ring) ShowCard(_vm.Items[RingIndex(p.Y)]);
        else if (hit == Hit.Gear) ShowCard(_pinned);
        // Elsewhere (the card, the necks, the flare): keep what's open.
    }

    private enum Hit { None, Ring, Gear, Pill, Card }

    private Hit HitTest(Point p)
    {
        var u = U(p.X);
        var expanded = _expand.Value > 0.75;
        var top = Overflow;
        var bottom = Overflow + FullPillHeight;
        if (u <= PillW + 2 && p.Y >= top - 2 && p.Y <= bottom + 2)
        {
            if (!expanded) return Hit.Pill;
            var i = RingIndex(p.Y);
            if (i >= 0 && i < _vm.Items.Count) return Hit.Ring;
            if (p.Y >= Overflow + PillPadTop + _vm.Items.Count * RingSlot) return Hit.Gear;
            return Hit.Pill;
        }
        if ((_open is not null || _panelOpen) && u > PillW && u <= PillW + Gap + _cardW.Value)
        {
            var h = _cardH.Value / 2;
            if (p.Y >= _cardY.Value - h && p.Y <= _cardY.Value + h) return Hit.Card;
        }
        return Hit.None;
    }

    private int RingIndex(double y) => (int)Math.Floor((y - Overflow - PillPadTop) / RingSlot);

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        var hit = HitTest(e.GetPosition(this));
        if (hit is not (Hit.Ring or Hit.Gear or Hit.Pill)) return;
        _pressed = true;
        _dragging = false;
        GetCursorPos(out _pressPoint);
        GetWindowRect(_hwnd, out var r);
        _pressTop = r.Top;
        Root.CaptureMouse();
        e.Handled = true;
    }

    private void DragTo()
    {
        GetCursorPos(out var p);
        var dy = p.Y - _pressPoint.Y;
        var s = VisualTreeHelper.GetDpi(this).DpiScaleY;
        if (_panelOpen) return;   // no moving the pill while settings are open
        if (!_dragging && Math.Abs(dy) < 5 * s) return;
        if (!_dragging)
        {
            _dragging = true;
            ShowCard(null);
        }
        var work = _placedWork;
        var halfPill = FullPillHeight / 2 * s;
        var minTop = (int)(work.Top + halfPill + 8 * s - PillCenterY * s);
        var maxTop = (int)(work.Bottom - halfPill - 8 * s - PillCenterY * s);
        var top = Math.Clamp(_pressTop + dy, minTop, Math.Max(minTop, maxTop));
        GetWindowRect(_hwnd, out var r);
        SetWindowPos(_hwnd, HWND_TOPMOST, r.Left, top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        _placedAt = (r.Left, top);
        _workTopDip = (work.Top - top) / s;
        _workBottomDip = (work.Bottom - top) / s;
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        var wasDragging = _dragging;
        Root.ReleaseMouseCapture();
        e.Handled = true;
        if (wasDragging)
        {
            EndDrag();
            return;
        }
        var p = e.GetPosition(this);
        switch (HitTest(p))
        {
            case Hit.Ring:
                ClickRing(_vm.Items[RingIndex(p.Y)]);
                break;
            case Hit.Gear:
                if (_panelOpen) ClosePanel();
                else OpenPanel();
                break;
        }
    }

    /// <summary>
    /// Opens the ring's card, which goes away again when the mouse does. It never pins: that is the
    /// card's own pin. Clicking the ring of a pinned card lets it go.
    /// </summary>
    private void ClickRing(RailItem item)
    {
        if (_panelOpen) ClosePanel();   // leaving settings for a ring: unsaved edits go
        else if (Pinning.AfterRingClick(_pinned, item) != _pinned) SetPinned(null);
        ShowCard(item);
    }

    private void EndDrag()
    {
        _dragging = false;
        var s = VisualTreeHelper.GetDpi(this).DpiScaleY;
        GetWindowRect(_hwnd, out var r);
        var work = _placedWork;
        var halfPill = FullPillHeight / 2 * s;
        var minC = work.Top + halfPill + 8 * s;
        var maxC = work.Bottom - halfPill - 8 * s;
        var center = r.Top + PillCenterY * s;
        _settings.Sidebar.Offset = maxC > minC ? Math.Clamp((center - minC) / (maxC - minC), 0, 1) : 0.5;
        _settings.Sidebar.Monitor = PickMonitor().Device;
        SettingsStore.Save(_settings);
    }

    // ---------------- Card and pin ----------------

    private void SetPinned(RailItem? item)
    {
        if (_pinned is not null) _pinned.IsPinned = false;
        _pinned = item;
        if (item is not null) item.IsPinned = true;
        if (item is null && !_pointerInside && Tucks)
        {
            _tuckTimer.Stop();
            _tuckTimer.Start();
        }
    }

    private void ShowCard(RailItem? item)
    {
        if (_panelOpen) return;   // settings have the card's place
        if (item == _open && !(_hostPanel && item is not null)) return;
        // Something is on show (a card, or settings closing): morph from it rather than regrow.
        var wasOpen = _open is not null || (_hostPanel && _cardW.Value > CardW * 0.5);
        if (_open is not null) _open.IsActive = false;
        _open = item;
        if (item is null)
        {
            _cardW.Target = ClosedCardW;
            _cardH.Target = ClosedCardH;
            _contentFade.Target = 0;
            AnimationLoop.Run(_frame);
            return;
        }

        _hostPanel = false;
        item.IsActive = true;
        CardHost.Resources["Brush.Calm"] = item.AccentBrush;
        CardContent.Content = item;
        // Lay the card out now so it opens at its real height (list rows only exist after a layout pass).
        CardHost.UpdateLayout();
        _cardContentH = Math.Ceiling(CardHost.ActualHeight);

        var index = _vm.Items.IndexOf(item);
        var y = ClampCardY(RingCenterY(Math.Max(0, index)), _cardContentH);
        if (!wasOpen)
        {
            // Grow from a small blob at the ring.
            _cardY.Snap(RingCenterY(Math.Max(0, index)));
            _cardY.Target = y;
            if (_cardW.Value < 0) _cardH.Snap(ClosedCardH);
        }
        else
        {
            _cardY.Target = y;
        }
        _cardW.Target = CardW;
        _cardH.Target = _cardContentH;
        _contentFade.Snap(0);
        _contentFade.Target = 1;
        UpdateExpand();
        AnimationLoop.Run(_frame);
    }

    private double ClampCardY(double y, double h)
    {
        var min = Math.Max(_workTopDip, 0) + h / 2 + 8;
        var max = Math.Min(_workBottomDip, Height) - h / 2 - 8;
        return max > min ? Math.Clamp(y, min, max) : (min + max) / 2;
    }

    // ---------------- Settings panel ----------------

    /// <summary>
    /// Grows the settings panel out of the gear. The sidebar normally never takes focus; while the
    /// panel is open it can, so keys and amounts can be typed. Closing hands focus back.
    /// </summary>
    public void OpenPanel(bool costs = false)
    {
        if (!_wanted) return;
        if (_panelOpen)
        {
            if (costs && _panel is not null) _panel.TabCosts.IsChecked = true;
            SetActivatable(true);
            return;
        }
        _closeTimer.Stop();
        _panel = new SettingsPanel(App.Current, costs);
        _panel.CloseRequested += ClosePanel;
        PanelHost.Child = _panel;

        var wasShowing = _cardW.Value > CardW * 0.5;
        if (_open is not null) { _open.IsActive = false; _open = null; }
        _panelOpen = true;
        _hostPanel = true;
        PanelHost.UpdateLayout();
        _cardContentH = Math.Ceiling(PanelHost.ActualHeight);
        if (!wasShowing)
        {
            // Grow from a small blob at the gear.
            _cardY.Snap(GearCenterY);
            if (_cardW.Value < 0) _cardH.Snap(ClosedCardH);
        }
        _cardY.Target = ClampCardY(GearCenterY, _cardContentH);
        _cardW.Target = PanelW;
        _cardH.Target = _cardContentH;
        _contentFade.Snap(0);
        _contentFade.Target = 1;
        _gearGlow.Target = 1;
        UpdateExpand();
        AnimationLoop.Run(_frame);
        SetActivatable(true);
        _panel.Focus();
    }

    /// <summary>Puts settings away (unsaved edits are dropped); a pinned card comes back.</summary>
    public void ClosePanel()
    {
        if (!_panelOpen) return;
        _panelOpen = false;
        App.Current.Theme.Use(_settings.Appearance);   // a look that was tried but not saved goes too
        if (_panel is not null) _panel.IsEnabled = false;   // a late Enter can't save what was just dropped
        SetActivatable(false);
        _gearGlow.Target = _gearHovered ? 1 : 0;
        if (_pinned is not null)
        {
            ShowCard(_pinned);
        }
        else
        {
            _cardW.Target = ClosedCardW;
            _cardH.Target = ClosedCardH;
            _contentFade.Target = 0;
            if (!_pointerInside && Tucks)
            {
                _tuckTimer.Stop();
                _tuckTimer.Start();
            }
        }
        UpdateExpand();
        AnimationLoop.Run(_frame);
    }

    private void SetActivatable(bool on)
    {
        if (_hwnd == IntPtr.Zero || SnapMode) return;
        var ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        ex = on ? ex & ~(long)WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
        if (on)
        {
            if (GetForegroundWindow() is var fg && fg != _hwnd) _returnFocusTo = fg;
            // Allowed: the click or menu choice that opened settings was ours.
            SetForegroundWindow(_hwnd);
            Activate();
        }
        else
        {
            if (GetForegroundWindow() == _hwnd && _returnFocusTo != IntPtr.Zero && IsWindowVisible(_returnFocusTo))
                SetForegroundWindow(_returnFocusTo);
            _returnFocusTo = IntPtr.Zero;
        }
    }

    private void UpdateExpand()
    {
        var keepOpen = !Tucks || _pointerInside || _pinned is not null || _intro || _open is not null || _panelOpen;
        if (keepOpen) _tuckDue = false;
        _expand.Target = keepOpen || !_tuckDue ? 1 : 0;
        AnimationLoop.Run(_frame);
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RailItem item) ClickPin(item);
    }

    private void ClickPin(RailItem item) => SetPinned(Pinning.AfterPinClick(_pinned, item));

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RailItem { Refresh: { } refresh }) _ = refresh();
    }

    /// <summary>A rejected key: straight to the Token costs tab to paste a new one.</summary>
    private void ChangeKey_Click(object sender, RoutedEventArgs e) => OpenPanel(costs: true);

    /// <summary>The problem button acts on the card's own source (Claude Code or Codex), not always Claude's.</summary>
    private void ProblemAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RailItem { Meter: { } meter }) return;
        switch (meter.ProblemAction)
        {
            case ProblemAction.SignIn: App.Current.StartSignIn(); break;
            case ProblemAction.OpenSettings: App.Current.OpenSettings(); break;
            default: _ = meter.Service.RefreshAsync(); break;
        }
    }

    // ---------------- Frame ----------------

    private bool Frame(double dt)
    {
        var moving = _expand.Step(dt);
        moving |= _cardW.Step(dt);
        moving |= _cardH.Step(dt);
        moving |= _cardY.Step(dt);
        moving |= _contentFade.Step(dt);
        moving |= _gearGlow.Step(dt);
        LayoutFrame();
        // Settings were put away: let the panel (and anything typed in it) go.
        if (!moving && !_panelOpen && PanelHost.Child is not null && (!_hostPanel || _cardW.Value <= 0))
        {
            PanelHost.Child = null;
            _panel = null;
            _hostPanel = false;
            App.Current.TrimMemorySoon();
        }
        return moving;
    }

    private static double Clamp01(double v) => Math.Clamp(v, 0, 1);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private void LayoutFrame()
    {
        if (_surface.Bitmap is null) return;
        var e = _expand.Value;
        var ec = Clamp01(e);
        var full = FullPillHeight;
        var pillW = Lerp(TabW, PillW, e);
        var pillH = Lerp(TabH, full, ec);
        var pillTop = PillCenterY - pillH / 2;

        // The card is drawn from inside the pill outwards; closed, it sits wholly inside the pill.
        var cardU0 = Math.Max(2, pillW - 28);
        var cardU1 = PillW + Gap + _cardW.Value;
        var stretch = Math.Min(Math.Abs(_cardY.Velocity) * 0.03, 26); // vertical speed stretches it a little
        var cardH = Math.Max(ClosedCardH * 0.5, _cardH.Value + stretch);
        var shape = new LiquidShape
        {
            PillTop = pillTop,
            PillBottom = pillTop + pillH,
            PillWidth = pillW,
            PillRadius = Lerp(TabRadius, PillRadius, ec),
            HasCard = cardU1 > pillW - 2 && ec > 0.2,
            CardU0 = cardU0,
            CardU1 = cardU1,
            CardTop = _cardY.Value - cardH / 2,
            CardBottom = _cardY.Value + cardH / 2,
            CardRadius = CardRadius,
        };
        if (Tucks)
        {
            shape.HotTop = Overflow;
            shape.HotBottom = Overflow + full;
        }
        _surface.Render(shape, RightEdge);

        // Rings fade and slide in as the pill opens.
        PillContent.Opacity = Clamp01((e - 0.45) / 0.55);
        PillSlide.X = (1 - ec) * 22 * (RightEdge ? 1 : -1);
        PillContent.Visibility = e > 0.3 ? Visibility.Visible : Visibility.Hidden;
        GearBack.Opacity = _gearGlow.Value;

        // Level dots on the tucked tab.
        TabDots.Opacity = Clamp01(1 - e * 2.2);
        TabDots.Visibility = TabDots.Opacity > 0.01 ? Visibility.Visible : Visibility.Hidden;
        if (TabDots.Visibility == Visibility.Visible)
        {
            if (TabDots.ActualHeight <= 0) TabDots.UpdateLayout();
            Canvas.SetLeft(TabDots, X(TabW / 2) - 2);
            Canvas.SetTop(TabDots, PillCenterY - TabDots.ActualHeight / 2);
        }

        // Card or settings content: laid out at its full size, revealed by the growing shape.
        var host = _hostPanel ? (FrameworkElement)PanelHost : CardHost;
        var hostW = _hostPanel ? PanelW : CardW;
        (_hostPanel ? (FrameworkElement)CardHost : PanelHost).Visibility = Visibility.Hidden;
        var cardVisible = shape.HasCard && _cardW.Value > 4;
        host.Visibility = cardVisible ? Visibility.Visible : Visibility.Hidden;
        if (cardVisible)
        {
            var hostLeftU = PillW + Gap;
            var hostLeft = RightEdge ? X(hostLeftU + hostW) : X(hostLeftU);
            var hostTop = _cardY.Value - _cardContentH / 2;
            Canvas.SetLeft(host, hostLeft);
            Canvas.SetTop(host, hostTop);
            var visibleW = Math.Clamp(cardU1 - hostLeftU, 0, hostW);
            var clipLeft = RightEdge ? hostW - visibleW : 0;
            var clipTop = shape.CardTop - hostTop;
            var clip = new Rect(clipLeft, Math.Max(0, clipTop), visibleW, Math.Max(0, Math.Min(_cardContentH, shape.CardBottom - hostTop) - Math.Max(0, clipTop)));
            host.Clip = new RectangleGeometry(clip, 14, 14);
            var fade = _contentFade.Value * Clamp01((_cardW.Value - hostW * 0.35) / (hostW * 0.45));
            if (_hostPanel) { if (PanelHost.Child is { } panel) panel.Opacity = fade; }
            else CardContent.Opacity = fade;
        }
    }

    // ---------------- Messages ----------------

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE && !_panelOpen)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE); // never steals focus from your app (settings aside)
        }
        if (msg is WM_DISPLAYCHANGE or WM_SETTINGCHANGE)
            Dispatcher.BeginInvoke(Place, DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    /// <summary>Redraws the shape in the dark or the light look. Text and icons follow the theme's brushes.</summary>
    public void ApplyTheme(bool dark)
    {
        _surface.Look = dark ? SurfaceLook.Dark : SurfaceLook.Light;
        if (CardContent.Content is RailItem shown) CardHost.Resources["Brush.Calm"] = shown.AccentBrush;
        LayoutFrame();
    }

    /// <summary>Re-reads edge, monitor and tuck settings.</summary>
    public void ApplySettings()
    {
        Place();
        if (!Tucks) _tuckDue = false;
        UpdateExpand();
    }

    protected override void OnClosed(EventArgs e)
    {
        Stop();
        base.OnClosed(e);
    }
}
