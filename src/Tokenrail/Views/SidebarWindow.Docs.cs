using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tokenrail.Rendering;

namespace Tokenrail.Views;

/// <summary>
/// Dev aid (<c>--docs &lt;folder&gt;</c>, demo data only): records the README's pictures from the real
/// sidebar. The animation clock is stepped by hand (25 frames a second), so the recording is the
/// same on every run and on any PC, and each frame is rendered inside the app at 2x with a
/// transparent background: nothing on the screen is captured. Writes:
/// <list type="bullet">
/// <item><c>stills/*.png</c>: the tab, the pill, each card and the settings tabs;</item>
/// <item><c>frames/f0000.png</c>... and <c>frames/cursor.csv</c>: the motion recording, with where an
/// imaginary pointer is on each frame, for <c>tools/make-docs.py</c> to put together.</item>
/// </list>
/// </summary>
public partial class SidebarWindow
{
    internal const double DocsScale = 2;
    private const double DocsFps = 25;

    private string _framesDir = "";
    private int _frameNo;
    private Point _pointer;
    private bool _pointerDown;
    private readonly StringBuilder _cursorCsv = new("frame,x,y,down\n");

    /// <summary><c>--stills</c>: the pictures without the recording.</summary>
    internal bool DocsStillsOnly { get; set; }

    /// <summary>Set by the app: makes the Anthropic API ring show a rejected key.</summary>
    internal Action? DocsKeyRejected { get; set; }

    internal async Task RunDocsAsync(string folder)
    {
        var stills = Path.Combine(folder, "stills");
        _framesDir = Path.Combine(folder, "frames");
        Directory.CreateDirectory(stills);
        Directory.CreateDirectory(_framesDir);

        // Let the demo readings arrive, then take the timers out of play: from here on, only the
        // script decides what happens and when.
        await Task.Delay(1500);
        _intro = false;
        QuietTimers();
        _pointerInside = false;
        _tuckDue = true;
        UpdateExpand();
        Settle();

        // ---------------- Stills ----------------
        SaveStill(stills, "tab");
        PointerEntered();
        Settle();
        SaveStill(stills, "pill");
        foreach (var item in _vm.Items)
        {
            ShowCard(item);
            Settle();
            SaveStill(stills, "card-" + item.Key);
        }
        ShowCard(null);
        Settle();
        OpenPanel();
        Settle();
        SaveStill(stills, "settings-sidebar");
        _panel!.TabCosts.IsChecked = true;
        Settle();
        SaveStill(stills, "settings-token-costs");
        _panel.AnthropicKey.Password = "sk-ant-api03-FAKE-regular-key-not-real";
        _panel.OpenAIBudget.Text = "lots";
        _panel.SaveButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Settle();
        SaveStill(stills, "settings-problems");
        ClosePanel();
        Settle();
        if (DocsKeyRejected is not null && _vm.Items.FirstOrDefault(i => i.Key == "anthropic-api") is { } api)
        {
            DocsKeyRejected();
            Settle();
            ShowCard(api);
            Settle();
            SaveStill(stills, "card-key-rejected");
            ShowCard(null);
            Settle();
            _ = api.Refresh?.Invoke();   // back to the demo reading for the recording
            await Task.Delay(300);
            Settle();
        }

        if (DocsStillsOnly) return;

        // ---------------- The recording ----------------
        _pointerInside = false;
        _gearHovered = false;
        _gearGlow.Target = 0;
        _tuckDue = true;
        UpdateExpand();
        QuietTimers();
        Settle();

        var tab = new Point(X(TabW / 2 + 1), PillCenterY + 6);
        Point Ring(int i) => new(X(PillW / 2), RingCenterY(i));
        var gear = new Point(X(PillW / 2), GearCenterY);
        var away = new Point(X(PillW + Gap + CardW + 4), PillCenterY + 120);

        _pointer = away;
        Hold(0.6);
        MoveTo(new Point(X(26), tab.Y), 0.7);
        // The pointer touches the edge: the pill slides out.
        PointerEntered();
        MoveTo(Ring(0), 0.45);
        ShowCard(_vm.Items[0]);
        Hold(1.9);
        for (var i = 1; i < _vm.Items.Count; i++)
        {
            MoveTo(Ring(i), 0.32);
            ShowCard(_vm.Items[i]);
            Hold(1.5);
        }
        MoveTo(gear, 0.3);
        _gearHovered = true;
        _gearGlow.Target = 1;
        ShowCard(_pinned);
        Hold(0.35);
        Click(() => OpenPanel());
        Hold(1.8);
        var costs = _panel!.TabCosts;
        MoveTo(costs.TranslatePoint(new Point(costs.ActualWidth / 2, costs.ActualHeight / 2 + 2), Root), 0.6);
        Click(() => costs.IsChecked = true);
        Hold(2.4);
        MoveTo(gear, 0.6);
        Click(ClosePanel);
        Hold(0.5);
        MoveTo(away, 0.6);
        PointerLeft();
        QuietTimers();
        Hold(0.6);
        // What the tuck timer does a moment after the pointer leaves.
        _tuckDue = true;
        UpdateExpand();
        Hold(1.4);

        File.WriteAllText(Path.Combine(_framesDir, "cursor.csv"), _cursorCsv.ToString());
    }

    private void QuietTimers()
    {
        _closeTimer.Stop();
        _tuckTimer.Stop();
        _introTimer.Stop();
    }

    /// <summary>Steps the clock until nothing moves (at most 10 s).</summary>
    private void Settle()
    {
        Root.UpdateLayout();   // a new size only starts the shape moving once it is laid out
        for (var i = 0; i < 250 && !AnimationLoop.IsIdle; i++) AnimationLoop.Tick(1 / DocsFps);
        Root.UpdateLayout();
    }

    private void Hold(double seconds)
    {
        var n = (int)Math.Round(seconds * DocsFps);
        for (var i = 0; i < n; i++) RecordFrame();
    }

    /// <summary>Glides the pointer to <paramref name="to"/> with an ease in and out.</summary>
    private void MoveTo(Point to, double seconds)
    {
        var from = _pointer;
        var n = Math.Max(1, (int)Math.Round(seconds * DocsFps));
        for (var i = 1; i <= n; i++)
        {
            var t = (double)i / n;
            var e = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            _pointer = new Point(from.X + (to.X - from.X) * e, from.Y + (to.Y - from.Y) * e);
            RecordFrame();
        }
    }

    private void Click(Action action)
    {
        _pointerDown = true;
        Hold(0.12);
        action();
        _pointerDown = false;
    }

    private void RecordFrame()
    {
        AnimationLoop.Tick(1 / DocsFps);
        Root.UpdateLayout();
        Save(Path.Combine(_framesDir, $"f{_frameNo:0000}.png"));
        _cursorCsv.Append(CultureInfo.InvariantCulture, $"{_frameNo},{_pointer.X:0.##},{_pointer.Y:0.##},{(_pointerDown ? 1 : 0)}\n");
        _frameNo++;
    }

    private void SaveStill(string folder, string name)
    {
        Root.UpdateLayout();
        Save(Path.Combine(folder, name + ".png"));
    }

    /// <summary>The window's content at 2x, on a transparent background.</summary>
    private void Save(string path)
    {
        var w = Root.ActualWidth;
        var h = Root.ActualHeight;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * DocsScale), (int)Math.Ceiling(h * DocsScale), 96 * DocsScale, 96 * DocsScale, PixelFormats.Pbgra32);
        bmp.Render(Root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        png.Save(fs);
    }
}
