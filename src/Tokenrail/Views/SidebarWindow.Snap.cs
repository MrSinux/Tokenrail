using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tokenrail.Views;

/// <summary>
/// Dev aid (<c>--snap-settings &lt;folder&gt;</c>, demo data only): plays the settings panel through
/// its states and saves each as a PNG, rendered inside the app. The window stays fully transparent
/// and never takes focus, so nothing shows on screen and nobody's work is interrupted.
/// </summary>
public partial class SidebarWindow
{
    /// <summary>Invisible, never activated, never hidden for full-screen apps.</summary>
    internal bool SnapMode { get; set; }

    /// <summary>Recording the README's pictures (<c>--docs</c>): the shape is drawn at 2x.</summary>
    internal bool DocsMode { get; set; }

    internal async Task RunSnapshotsAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        await Task.Delay(3400);   // past the hello slide-out
        Snap(folder, "01-pill.png");

        OpenPanel();
        for (var i = 0; i < 4; i++) { await Task.Delay(70); Snap(folder, $"02-opening-{i}.png"); }
        await Task.Delay(1200);
        Snap(folder, "03-settings-sidebar.png");

        _panel!.TabCosts.IsChecked = true;
        await Task.Delay(1200);
        Snap(folder, "04-settings-token-costs.png");

        // Wrong inputs: nothing is saved and each field says why.
        _panel.AnthropicKey.Password = "sk-ant-api03-FAKE-regular-key-not-real";
        _panel.OpenAIBudget.Text = "lots";
        _panel.SaveButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(1000);
        Snap(folder, "05-settings-problems.png");

        _panel.AnthropicKey.Clear();
        _panel.OpenAIBudget.Text = "";
        _panel.OpenAIRemove.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(600);
        Snap(folder, "06-settings-remove-pending.png");

        ClosePanel();
        for (var i = 0; i < 3; i++) { await Task.Delay(70); Snap(folder, $"07-closing-{i}.png"); }
        await Task.Delay(1200);

        // A pinned card, then settings opened from it: the shape morphs from one to the other.
        SetPinned(_vm.Items[0]);
        ShowCard(_vm.Items[0]);
        await Task.Delay(1200);
        Snap(folder, "08-card.png");
        OpenPanel(costs: true);
        for (var i = 0; i < 3; i++) { await Task.Delay(70); Snap(folder, $"09-morph-{i}.png"); }
        await Task.Delay(1200);
        ClosePanel();
        await Task.Delay(1200);
        Snap(folder, "10-back-to-card.png");
    }

    private void Snap(string folder, string name)
    {
        var s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var w = Root.ActualWidth;
        var h = Root.ActualHeight;
        var content = new RenderTargetBitmap((int)Math.Ceiling(w * s), (int)Math.Ceiling(h * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
        content.Render(Root);
        // On a plain slate backdrop, standing in for the desktop.
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x4A, 0x55, 0x66)), null, new Rect(0, 0, w, h));
            dc.DrawImage(content, new Rect(0, 0, w, h));
        }
        var final = new RenderTargetBitmap(content.PixelWidth, content.PixelHeight, 96 * s, 96 * s, PixelFormats.Pbgra32);
        final.Render(dv);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(final));
        using var fs = File.Create(Path.Combine(folder, name));
        png.Save(fs);
    }
}
