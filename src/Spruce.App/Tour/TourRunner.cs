using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Spruce.App.Controls;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.App.Tray;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;
using Windows.UI;

namespace Spruce.App.Tour;

/// <summary>
/// The screenshot tour (<c>CleanMyWindows.exe --tour &lt;outDir&gt; [--holiday on|off]</c>, docs/APP.md). Runs on demo data
/// with in-memory settings (App.SettingsStoreFor), drives the real view-models through every module in sidebar order
/// (<see cref="TourPlan.Modules"/>: Space Lens on its own page, Tweaks right after My Tools, My Activity last) and saves
/// <c>&lt;nn&gt;-&lt;module&gt;-&lt;state&gt;.png</c> for each state in <see cref="TourPlan"/>, then the shell shots (the
/// example-data strip, Configure Scan), each Settings section, each onboarding page and the tray flyout. Waits are on view-model state (with timeouts); short
/// fixed pauses only let slide-ins and art loads finish before a capture. Exits with 0 when every required shot was
/// saved, 1 when a step failed (details in %LocalAppData%\Clean My Windows\logs\app.log and &lt;outDir&gt;\tour.txt), 3 when
/// the whole tour overran.
/// </summary>
internal sealed class TourRunner(ShellViewModel shell, MainWindow window, TrayHost? tray, string outDir)
{
    /// <summary>Demo delays at 60 %: scans still pass through a visible "scanning" state.</summary>
    public const double DemoSpeed = 0.6;

    private static readonly TimeSpan Overall = TimeSpan.FromMinutes(3.5);
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(60);
    private static readonly Color FlyoutBackground = Color.FromArgb(255, 0x20, 0x21, 0x24);

    private readonly List<string> _saved = [];
    private readonly List<string> _failures = [];
    private readonly string _dir = Path.GetFullPath(outDir);
    private int _number;

    public async Task RunAsync()
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(Overall);
            Log($"overran {Overall.TotalMinutes} min after {_saved.Count} shots; exiting with 3");
            Environment.Exit(3);
        });

        try
        {
            Directory.CreateDirectory(_dir);
            Log($"start: {_dir}, holiday {shell.IsHoliday}, snow {shell.ShowSnow}");
            var root = window.CaptureRoot;
            await WaitFor("the window", () => root.IsLoaded && root.ActualWidth > 0 && window.CurrentPage is not null, Short);
            await Settle(1500);

            foreach (var m in TourPlan.Modules)
                await StepAsync(TourPlan.Slug(m), () => ModuleAsync(m));
            shell.SelectModuleCommand.Execute(ModuleId.Smart);
            foreach (var (area, state) in TourPlan.ShellShots)
                await StepAsync(area, () => ShellShotAsync(area, state));
            await StepAsync("settings", SettingsAsync);
            await StepAsync("onboarding", OnboardingAsync);
            await TrayAsync();
        }
        catch (Exception e)
        {
            _failures.Add("tour: " + e.Message);
            CrashLog.Write("tour", e);
        }

        int required = TourPlan.RequiredShots(shell.Onboarding.Pages.Count);
        if (_saved.Count(n => !n.Contains("-tray-", StringComparison.Ordinal)) < required)
            _failures.Add($"only {_saved.Count} shots saved, {required} required");
        int code = _failures.Count == 0 ? 0 : 1;
        WriteManifest(required, code);
        Log($"finished: {_saved.Count} shots, {_failures.Count} failures, exit {code}");

        App.ExitCode = code;
        // If the window or tray icon keeps the process alive after Quit, end it anyway.
        _ = Task.Run(async () =>
        {
            await Task.Delay(8000);
            Environment.Exit(code);
        });
        App.Quit();
    }

    // ---------------- steps ----------------

    /// <summary>Runs one area; a failure is logged and the tour goes on with the next area.</summary>
    private async Task StepAsync(string name, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception e)
        {
            _failures.Add($"{name}: {e.Message}");
            CrashLog.Write("tour-" + name, e);
        }
    }

    private async Task ModuleAsync(ModuleId id)
    {
        shell.SelectModuleCommand.Execute(id);
        var vm = shell.GetModule(id);
        await WaitFor($"the {id} page", () => window.CurrentPage?.ViewModel == vm && window.CurrentPage.IsLoaded, Short);
        await Settle(700);

        switch (vm)
        {
            case SpaceLensViewModel lens: await LensAsync(lens); break;
            case TweaksViewModel tweaks: await TweaksAsync(tweaks); break;
            case ToolsViewModel tools: await ToolsAsync(tools); break;
            case ActivityViewModel activity: await ActivityAsync(activity); break;
            case InstallerViewModel installer: await InstallerAsync(installer); break;
            default: await FlowAsync(vm); break;
        }
    }

    /// <summary>The standard flow: landing → scanning → results → review → (done).</summary>
    private async Task FlowAsync(ModuleViewModelBase vm)
    {
        var flow = vm.Flow ?? throw new InvalidOperationException($"{vm.Id} has no flow");
        var slug = TourPlan.Slug(vm.Id);
        try
        {
            foreach (var state in TourPlan.StatesFor(vm.Id))
            {
                switch (state)
                {
                    case "landing":
                        if (vm.SelectedTab.Length > 0) vm.SelectedTab = "";
                        await ResetFlowAsync(flow);
                        await Settle(500);
                        break;
                    case "scanning":
                        _ = flow.ScanCommand.ExecuteAsync(null);
                        await WaitFor("scan under way", () => flow.State == FlowState.Scanning && flow.Progress >= 0.35, Short, flow);
                        await Settle(250);
                        break;
                    case "results":
                        await WaitFor("results", () => flow.State == FlowState.Results, Long, flow);
                        await Settle(1400); // the cards slide up one after another
                        break;
                    case "review":
                        if (vm is ClutterViewModel clutter)
                        {
                            // My Clutter reviews in its tabs (a card's "Review" opens the tab).
                            clutter.ShowSub("large");
                            await WaitFor("the review tab", () => clutter.TabReview is not null && !clutter.IsLoading, Long, clutter);
                        }
                        else
                        {
                            flow.OpenReviewCommand.Execute(null);
                            await WaitFor("the review pane", () => flow.State == FlowState.Review, Short, flow);
                        }
                        await Settle(800);
                        break;
                    case "done":
                        if (vm.SelectedTab.Length > 0) vm.SelectedTab = "";
                        _ = flow.RunCommand.ExecuteAsync(null);
                        await WaitFor("the run to finish", () => flow.State == FlowState.Done, Long, flow);
                        await Settle(900); // the check draws itself; holiday confetti is mid-fall
                        break;
                }
                await ShotAsync(slug, state);
            }
        }
        finally
        {
            if (vm.SelectedTab.Length > 0) vm.SelectedTab = "";
            await ResetFlowAsync(flow);
        }
    }

    private static async Task ResetFlowAsync(ModuleFlowViewModel flow)
    {
        for (int i = 0; i < 4 && flow.State != FlowState.Idle; i++)
        {
            switch (flow.State)
            {
                case FlowState.Scanning:
                case FlowState.Running: flow.StopCommand.Execute(null); break;
                case FlowState.Done: flow.DoneCommand.Execute(null); break;
                default: flow.BackCommand.Execute(null); break;
            }
        }
        await WaitFor("the landing screen", () => flow.State == FlowState.Idle, Short, flow);
    }

    /// <summary>Space Lens (its own page again, brief 2): drive picker → scanning → the sunburst → a selection with the
    /// remove confirmation.</summary>
    private async Task LensAsync(SpaceLensViewModel lens)
    {
        var slug = TourPlan.Slug(lens.Id);
        try
        {
            foreach (var state in TourPlan.StatesFor(lens.Id))
            {
                switch (state)
                {
                    case "landing":
                        await WaitFor("the drive list", () => lens.SelectedDrive is not null, Short, lens);
                        await Settle(400);
                        break;
                    case "scanning":
                        if (lens.State == LensState.Idle) _ = lens.ScanCommand.ExecuteAsync(null);
                        await WaitFor("scan under way", () => lens.State == LensState.Scanning && lens.Progress >= 0.35, Short, lens);
                        await Settle(250);
                        break;
                    case "results":
                        await WaitFor("the map", () => lens.State == LensState.Map && lens.Current is not null, Long, lens);
                        await Settle(1000);
                        break;
                    case "review":
                        foreach (var n in lens.Current!.Children.Take(2)) n.IsSelected = true;
                        lens.RemoveSelectedCommand.Execute(null); // the first press opens the confirmation
                        await WaitFor("the remove confirmation", () => lens.IsConfirmingRemove, Short, lens);
                        await Settle(700);
                        break;
                }
                await ShotAsync(slug, state);
            }
        }
        finally
        {
            if (lens.IsConfirmingRemove) lens.CancelRemoveCommand.Execute(null);
            foreach (var n in lens.SelectedItems.ToList()) n.IsSelected = false;
        }
    }

    /// <summary>My Activity: its page with the recommendations, the 7-day hold and the undo history loaded.</summary>
    private async Task ActivityAsync(ActivityViewModel activity)
    {
        await activity.RefreshAsync();
        await WaitFor("the undo history", () => !activity.IsHistoryLoading, Short, activity);
        await Settle(700);
        await ShotAsync(TourPlan.Slug(activity.Id), "landing");
    }

    /// <summary>My Tools: the grid, then one tool open (the CPU core parking tool), closed again afterwards.</summary>
    private async Task ToolsAsync(ToolsViewModel tools)
    {
        var slug = TourPlan.Slug(tools.Id);
        try
        {
            foreach (var state in TourPlan.StatesFor(tools.Id))
            {
                switch (state)
                {
                    case "landing":
                        tools.CloseTool();
                        await Settle(600);
                        break;
                    case "tool":
                        tools.OpenTool("cpu-parker");
                        await WaitFor("the tool panel", () => tools.IsToolOpen, Short, tools);
                        await Settle(900);
                        break;
                }
                await ShotAsync(slug, state);
            }
        }
        finally
        {
            tools.CloseTool();
        }
    }

    /// <summary>App Installer: the grid, then three apps ticked (nothing is installed); the ticks are cleared after.</summary>
    private async Task InstallerAsync(InstallerViewModel installer)
    {
        var slug = TourPlan.Slug(installer.Id);
        var ticked = new List<string>();
        try
        {
            foreach (var state in TourPlan.StatesFor(installer.Id))
            {
                switch (state)
                {
                    case "landing":
                        await WaitFor("the app catalogue", () => !installer.IsLoading && installer.IsBrowsing, Long, installer);
                        await Settle(700);
                        break;
                    case "selected":
                        foreach (var id in TourInstallerApps)
                        {
                            Tick(installer, id);
                            ticked.Add(id);
                        }
                        await Settle(600);
                        break;
                }
                await ShotAsync(slug, state);
            }
        }
        finally
        {
            foreach (var id in ticked) Tick(installer, id);
        }
    }

    /// <summary>Flips one app's tick (as a click on its card does).</summary>
    private static void Tick(InstallerViewModel installer, string catalogId) => installer.Toggle(catalogId);

    /// <summary>The three App Installer catalogue ids the tour ticks (not installed in the demo data).</summary>
    private static readonly string[] TourInstallerApps = ["c-firefox", "c-audacity", "c-powertoys"];

    /// <summary>Tweaks: the standard landing → scanning → results, then its own review (the staged recommended
    /// changes in their group); the review is closed and the changes discarded afterwards (start over).</summary>
    private async Task TweaksAsync(TweaksViewModel tweaks)
    {
        var flow = tweaks.Flow ?? throw new InvalidOperationException("Tweaks has no flow");
        var slug = TourPlan.Slug(tweaks.Id);
        try
        {
            foreach (var state in TourPlan.StatesFor(tweaks.Id))
            {
                switch (state)
                {
                    case "landing":
                        await ResetFlowAsync(flow);
                        await Settle(500);
                        break;
                    case "scanning":
                        _ = flow.ScanCommand.ExecuteAsync(null);
                        await WaitFor("scan under way", () => flow.State == FlowState.Scanning && flow.Progress >= 0.35, Short, flow);
                        await Settle(250);
                        break;
                    case "results":
                        await WaitFor("results", () => flow.State == FlowState.Results, Long, flow);
                        await Settle(1400); // the cards slide up one after another
                        break;
                    case "review":
                        tweaks.OpenReviewCommand.Execute(null);
                        await WaitFor("the review pane", () => tweaks.IsReviewOpen, Short, tweaks);
                        await Settle(800);
                        break;
                    case "done":
                        // Apply the staged recommended changes (demo data only): the review closes, the flow runs.
                        _ = tweaks.StartApplyCommand.ExecuteAsync(null);
                        await WaitFor("the apply to start", () => tweaks.IsApplyConfirmOpen || flow.State is FlowState.Running or FlowState.Done, Short, tweaks, flow);
                        if (tweaks.IsApplyConfirmOpen) _ = tweaks.ConfirmApplyCommand.ExecuteAsync(null);
                        await WaitFor("the apply to finish", () => flow.State == FlowState.Done, Long, flow);
                        await Settle(900); // the check draws itself
                        break;
                }
                await ShotAsync(slug, state);
            }
        }
        finally
        {
            if (tweaks.IsReviewOpen) tweaks.CloseReviewCommand.Execute(null);
            await ResetFlowAsync(flow);
        }
    }

    /// <summary>
    /// The shell's own screens (<see cref="TourPlan.ShellShots"/>), on the Smart Care page.
    /// "helper": the "Showing example data" strip. "configure": Smart Care's Configure Scan sheet over its landing.
    /// <para>Hook for the "helper missing" strip: add <c>("helper", "missing")</c> to <c>TourPlan.ShellShots</c> and a
    /// <c>case "helper":</c> here that puts the shell into that state, captures with <see cref="ShotAsync"/> and
    /// restores it in a finally block.</para>
    /// </summary>
    private async Task ShellShotAsync(string area, string state)
    {
        var smart = shell.GetModule(ModuleId.Smart);
        await WaitFor("the Smart Care page", () => window.CurrentPage?.ViewModel == smart && window.CurrentPage.IsLoaded, Short);
        await Settle(500);
        switch (area)
        {
            case "configure":
                var flow = smart.Flow!;
                await ResetFlowAsync(flow);
                flow.OpenConfigureCommand.Execute(null);
                try
                {
                    await WaitFor("the Configure Scan sheet", () => flow.IsConfigureOpen && window.Sheets.IsOpen, Short, flow);
                    await Settle(700);
                    await ShotAsync(area, state);
                }
                finally
                {
                    flow.CancelConfigureCommand.Execute(null);
                    await WaitFor("the sheet to close", () => !window.Sheets.IsOpen, Short, flow);
                }
                break;
            case "helper":
                // The tour runs on demo data on purpose and hides the "Showing example data" strip; one shot shows it.
                shell.HelperNotice.IsHidden = false;
                try
                {
                    await Settle(500);
                    await ShotAsync(area, state);
                }
                finally
                {
                    shell.HelperNotice.IsHidden = true;
                    await Settle(300);
                }
                break;
            default:
                throw new InvalidOperationException($"no tour step for shell shot {area}-{state}");
        }
    }

    private async Task SettingsAsync()
    {
        shell.OpenSettingsCommand.Execute(null);
        await WaitFor("the Settings sheet", () => window.Sheets.IsOpen, Short, shell);
        await Settle(600);
        try
        {
            foreach (var section in TourPlan.SettingsSections)
            {
                window.OpenSettings(section);
                await Settle(section == "undo" ? 900 : 500);
                await ShotAsync("settings", section);
            }
        }
        finally
        {
            shell.CloseSettingsCommand.Execute(null);
            await WaitFor("Settings to close", () => !window.Sheets.IsOpen, Short, shell);
        }
    }

    /// <summary>Shows the first-run welcome again (in-memory settings) and captures each page.</summary>
    private async Task OnboardingAsync()
    {
        var onboarding = shell.Onboarding;
        onboarding.Restart();
        shell.Preferences.OnboardingSeen = false;
        await WaitFor("the welcome sheet", () => window.Sheets.IsOpen, Short, shell);
        await Settle(800);
        try
        {
            for (int i = 0; i < onboarding.Pages.Count; i++)
            {
                onboarding.Index = i;
                await Settle(650);
                await ShotAsync("onboarding", onboarding.Current.Key);
            }
        }
        finally
        {
            shell.Preferences.OnboardingSeen = true;
            await WaitFor("the welcome sheet to close", () => !window.Sheets.IsOpen, Short, shell);
        }
    }

    /// <summary>The tray flyout, when the session can show it. Not required: a failure is logged, not counted.</summary>
    private async Task TrayAsync()
    {
        if (tray is null) return;
        TrayFlyout? flyout = null;
        try
        {
            flyout = tray.ShowFlyoutForTour();
            var f = flyout;
            await WaitFor("the tray flyout", () => f.IsShown && f.CaptureRoot.IsLoaded && f.CaptureRoot.ActualWidth > 0, TimeSpan.FromSeconds(5));
            await Settle(1500); // the live tiles get a few samples
            await ShotAsync("tray", "flyout", f.CaptureRoot, f.SnapshotLayers, FlyoutBackground, renderScale: 2);
        }
        catch (Exception e)
        {
            Log("tray flyout skipped: " + e.Message);
        }
        finally
        {
            flyout?.HideFlyout();
        }
    }

    // ---------------- capture ----------------

    private async Task ShotAsync(string area, string state, FrameworkElement? root = null, (FrameworkElement, ISnapshotPaint)[]? layers = null, Color? background = null, double renderScale = 1, IReadOnlyList<FrameworkElement>? popups = null)
    {
        var name = TourPlan.FileName(++_number, area, state);
        await TourCapture.SaveAsync(root ?? window.CaptureRoot, layers ?? window.SnapshotLayers, background, Path.Combine(_dir, name), renderScale, popups);
        _saved.Add(name);
        Log("saved " + name);
    }

    // ---------------- helpers ----------------

    /// <summary>
    /// Waits until <paramref name="done"/> is true: checked whenever one of <paramref name="sources"/> raises
    /// PropertyChanged, and every 100 ms for state that has no event (layout). Throws after <paramref name="timeout"/>.
    /// </summary>
    private static async Task WaitFor(string what, Func<bool> done, TimeSpan timeout, params INotifyPropertyChanged[] sources)
    {
        if (done()) return;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler handler = (_, _) => { if (done()) tcs.TrySetResult(); };
        foreach (var s in sources) s.PropertyChanged += handler;
        try
        {
            var clock = Stopwatch.StartNew();
            while (!tcs.Task.IsCompleted && !done())
            {
                if (clock.Elapsed > timeout) throw new TimeoutException($"waited {timeout.TotalSeconds:0} s for {what}");
                await Task.WhenAny(tcs.Task, Task.Delay(100));
            }
        }
        finally
        {
            foreach (var s in sources) s.PropertyChanged -= handler;
        }
    }

    /// <summary>Lets a slide-in, the art load or a count-up finish before a capture.</summary>
    private static Task Settle(int ms) => Task.Delay(ms);

    private void WriteManifest(int required, int code)
    {
        try
        {
            var lines = new List<string>
            {
                $"Clean My Windows screenshot tour, {DateTimeOffset.Now:O}",
                $"holiday: {shell.IsHoliday}",
                $"shots: {_saved.Count} (required {required})",
                $"exit: {code}",
                "",
            };
            lines.AddRange(_saved);
            if (_failures.Count > 0)
            {
                lines.Add("");
                lines.Add("failures:");
                lines.AddRange(_failures.Select(f => "  " + f));
            }
            File.WriteAllLines(Path.Combine(_dir, "tour.txt"), lines);
        }
        catch (Exception e)
        {
            CrashLog.Write("tour-manifest", e);
        }
    }

    private static void Log(string message) => CrashLog.Info("tour", message);
}
