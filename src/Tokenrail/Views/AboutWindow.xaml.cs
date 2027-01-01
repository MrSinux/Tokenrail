using System.Diagnostics;
using System.Reflection;
using System.Windows;
using Tokenrail.Native;

namespace Tokenrail.Views;

public partial class AboutWindow : Window
{
    /// <summary>
    /// Opened in the browser only when the user asks. The app never downloads or runs updates.
    /// The repository's first name: GitHub keeps redirecting it if the repository is renamed.
    /// </summary>
    public const string ReleasesUrl = "https://github.com/MrSinux/ClaudeUsageMeter/releases";

    public AboutWindow()
    {
        InitializeComponent();
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = v is null ? "" : $"Version {v.Major}.{v.Minor}.{v.Build}";
        void Frame() => WindowEffects.ApplyFrame(this, App.Current.Theme.Dark);
        SourceInitialized += (_, _) => Frame();
        App.Current.Theme.Changed += Frame;   // the title bar doesn't follow by itself
        Closed += (_, _) => App.Current.Theme.Changed -= Frame;
    }

    private void Releases_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(ReleasesUrl) { UseShellExecute = true })?.Dispose(); }
        catch (Exception) { /* no browser: nothing else to do */ }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
