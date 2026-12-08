using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Spruce.App.Infrastructure;
using Windows.ApplicationModel.DataTransfer;

namespace Spruce.App.Diagnostics;

/// <summary>
/// "Clean My Windows hit a problem": a small window of its own (the main window may be what broke), built from plain
/// WinUI controls only. Copy details (the full text, for the user's own clipboard), Open log, Restart and Report.
/// Report first shows exactly what it would include and asks; only "Open GitHub" opens the prefilled issue in the
/// browser, where the user still decides whether to submit it. Closing a fatal crash's window quits the app; after a
/// previous crash (<paramref name="afterRestart"/>) it just closes and the app carries on.
/// </summary>
public sealed class CrashWindow : Window
{
    private readonly CrashReport _report;
    private readonly bool _afterRestart;
    private bool _leaving;

    public CrashWindow(CrashReport report, bool afterRestart)
    {
        _report = report;
        _afterRestart = afterRestart;
        Title = Loc.T("CrashTitle");
        try { AppWindow.Resize(new global::Windows.Graphics.SizeInt32(620, 520)); } catch (Exception) { }

        var root = new StackPanel { Spacing = 12, Padding = new Thickness(24), RequestedTheme = ElementTheme.Dark };
        root.Children.Add(new TextBlock { Text = Loc.T("CrashTitle"), FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        root.Children.Add(Wrap(afterRestart ? Loc.T("CrashBodyPrevious") : Loc.T("CrashBody")));
        root.Children.Add(new TextBox
        {
            Text = report.Type + ": " + report.Message,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 120,
            FontFamily = new FontFamily("Consolas"),
        });

        var status = Wrap("");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(ButtonFor(Loc.T("CrashCopy"), () =>
        {
            var data = new DataPackage();
            data.SetText($"Clean My Windows {AppInfo.Version}, Windows {AppInfo.WindowsVersion} ({AppInfo.Architecture})\n{report.Details}");
            Clipboard.SetContent(data);
            Clipboard.Flush();
            status.Text = Loc.T("CrashCopied");
        }));
        buttons.Children.Add(ButtonFor(Loc.T("CrashOpenLog"), OpenLog));
        if (!afterRestart) buttons.Children.Add(ButtonFor(Loc.T("CrashRestart"), Restart, accent: true));
        var report1 = ButtonFor(Loc.T("CrashReport"), () => { });
        buttons.Children.Add(report1);
        buttons.Children.Add(ButtonFor(afterRestart ? Loc.T("Close") : Loc.T("CrashQuit"), Leave));
        root.Children.Add(buttons);

        // Consent step for Report: what goes in, then an explicit "Open GitHub".
        var consent = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        consent.Children.Add(Wrap(Loc.T("CrashReportConsent")));
        consent.Children.Add(new TextBox
        {
            Text = CrashHandler.ReportPreview(report),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
        });
        var consentButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        consentButtons.Children.Add(ButtonFor(Loc.T("CrashOpenGitHub"), () =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CrashHandler.IssueUrl(_report).AbsoluteUri) { UseShellExecute = true });
                status.Text = Loc.T("CrashReportOpened");
            }
            catch (Exception e)
            {
                CrashLog.Write("crash-report", e);
                status.Text = Loc.T("CrashReportFailed");
            }
            consent.Visibility = Visibility.Collapsed;
        }, accent: true));
        consentButtons.Children.Add(ButtonFor(Loc.T("NotNow"), () => consent.Visibility = Visibility.Collapsed));
        consent.Children.Add(consentButtons);
        report1.Click += (_, _) => consent.Visibility = Visibility.Visible;
        root.Children.Add(consent);
        root.Children.Add(status);

        Content = new Grid
        {
            Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 0x1E, 0x1B, 0x2E)),
            Children = { new ScrollViewer { Content = root } },
        };
        Closed += (_, _) => { if (!_afterRestart && !_leaving) Quit(); };
    }

    private static TextBlock Wrap(string text) => new() { Text = text, TextWrapping = TextWrapping.WrapWholeWords, Opacity = 0.85 };

    private static Button ButtonFor(string text, Action action, bool accent = false)
    {
        var b = new Button { Content = text };
        if (accent && Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style) && style is Style s) b.Style = s;
        b.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception e) { CrashLog.Write("crash-window-action", e); }
        };
        return b;
    }

    private static void OpenLog()
    {
        var log = Path.Combine(CrashLog.Folder, "app.log");
        var target = File.Exists(log) ? log : CrashLog.Folder;
        Directory.CreateDirectory(CrashLog.Folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
    }

    private void Restart()
    {
        _leaving = true;
        App.RestartProcess();
    }

    private void Leave()
    {
        if (_afterRestart) { Close(); return; }
        _leaving = true;
        Quit();
    }

    /// <summary>Ends the app after a fatal error: the normal quit, and a hard exit if that fails too.</summary>
    private static void Quit()
    {
        try { App.Quit(); }
        catch (Exception e) { CrashLog.Write("crash-quit", e); }
        Environment.Exit(1);
    }
}
