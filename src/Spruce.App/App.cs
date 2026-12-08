using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Spruce.App.Diagnostics;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.App.Tour;
using Spruce.App.Tray;
using Spruce.Client;
using Spruce.Client.Helper;
using Spruce.Client.Update;
using Spruce.Ipc;
using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using Windows.UI.ViewManagement;

namespace Spruce.App;

/// <summary>
/// Composition root (docs/APP.md). Code-only WinUI: there is no App.xaml, so the app supplies WinUI's own XAML
/// metadata provider and merges XamlControlsResources itself.
///
/// Services: <c>--demo</c> (and the tour) registers DemoServices with a banner; otherwise Spruce.Client's real services
/// (AddSpruceClient), with or without a working helper (HelperAvailability). Without one, a strip says that changes
/// needing administrator rights are off and those changes open the helper sheet. Only a helper that can't come up by
/// itself (not installed, or stopped with a manual or disabled start) gets an OfflineHelperConnection, so reads don't wait
/// for its pipe; a stopped delayed-automatic service (just after sign-in) keeps the real connection. While the helper is
/// missing the app checks it again every 20 s and when the window comes back (WatchHelper), and the strip follows.
/// Sound (MediaPlayer pool), settings and clock are registered first so both paths share them.
///
/// <c>--tour &lt;outDir&gt;</c> runs the screenshot tour (Tour/TourRunner) on demo data with in-memory settings
/// and exits; <c>--holiday on|off</c> forces the theme for the run (LaunchOptions).
///
/// Phase 3 basics, also wired here: <c>--tray</c> starts in the notification area without a window (the "start when I
/// sign in" entry, Tray/WindowsStartup) and <c>--scheduled-care</c> is the Scheduled care task's launch (Tray/
/// ScheduledCareTask), which only reminds; Windows App SDK notifications with buttons (Tray/AppNotifier); the three
/// exception sources (Diagnostics/CrashHandler); the catalog hash sent in the helper hello; the update service, the
/// Settings › About update row and a quiet daily check; Settings › About › Export diagnostics.
/// </summary>
public sealed partial class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _provider = new();
    private readonly string[] _args;
    private readonly UISettings _uiSettings = new();
    private static readonly QuietCheck Quiet = WindowsQuiet.Create();
    private DispatcherQueueTimer? _clockTimer;
    private DispatcherQueueTimer? _updateTimer;
    private DispatcherQueueTimer? _helperTimer;
    private bool _helperLostChecking;
    private int _helperGeneration;
    private bool _helperChecking;
    private DateTimeOffset _helperLastCheck;
    /// <summary>This run uses the OfflineHelperConnection: a helper that comes up later needs a restart.</summary>
    private static bool _helperOffline;

    /// <summary>How often a missing helper is checked again (a delayed-automatic service starts a minute or two after sign-in).</summary>
    private static readonly TimeSpan HelperRecheckInterval = TimeSpan.FromSeconds(20);
    private ServiceProvider? _container;
    private static ServiceProvider? _services;
    private static HelperStatus? _helperStatus;

    /// <summary>Launch switches read here (LaunchOptions belongs to the shell): started by the sign-in entry, or by the
    /// Scheduled care task.</summary>
    public const string TrayFlag = "--tray", ScheduledCareFlag = "--scheduled-care";

    public App(string[] args)
    {
        _args = args;
        Options = LaunchOptions.Parse(args);
        RequestedTheme = ApplicationTheme.Dark;
        CrashHandler.IsTour = Options.IsTour;
        // Known-recoverable failures keep the app running; anything else shows the crash window (Diagnostics/CrashHandler).
        UnhandledException += (_, e) => e.Handled = CrashHandler.OnUiException(e.Exception, e.Message);
        TaskScheduler.UnobservedTaskException += (_, e) => CrashHandler.OnUnobservedTask(e);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashHandler.OnDomainException(e);
    }

    /// <summary>Windows App SDK notifications (null in the tour, where nothing is registered).</summary>
    public static AppNotifier? Notifier { get; private set; }

    /// <summary>Settings › About › Check for updates (null until start-up made it).</summary>
    public static UpdateViewModel? Updates { get; private set; }

    public static ShellViewModel? Shell { get; private set; }
    public static MainWindow? Window { get; private set; }
    public static MediaSoundService? Media { get; private set; }
    public static TrayHost? Tray { get; private set; }
    public static bool IsDemo { get; private set; }
    public static LaunchOptions Options { get; private set; } = LaunchOptions.Parse(Array.Empty<string>());

    /// <summary>Process exit code (Program.Main returns it): the tour sets it non-zero when a step failed.</summary>
    public static int ExitCode { get; set; }

    public IXamlType GetXamlType(Type type) => _provider.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => _provider.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => _provider.GetXmlnsDefinitions();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Resources.MergedDictionaries.Add(new XamlControlsResources());
            await StartAsync();
        }
        catch (Exception e)
        {
            CrashLog.Write("startup", e);
            if (Options.IsTour)
            {
                // Nobody is there to read a window: fail the tour at once.
                ExitCode = 2;
                Exit();
                return;
            }
            StartupFailure.Show(e);
        }
    }

    private async Task StartAsync()
    {
        var options = new ClientOptions();
        var launch = Options;
        // Language first (Settings › General › Language), then the view-models' strings: before any text is read.
        var settingsStore = SettingsStoreFor(launch, options);
        AppLanguage.Apply(settingsStore.Load().Language);
        L.Current = new AppLocalizer();
        // View-model failures are shown as plain sentences; the exception itself goes to the log (POLISH_PLAN 1.9).
        UserMessages.Log = CrashLog.Write;
        CrashLog.Info("start", $"Clean My Windows {AppInfo.Version} on Windows {AppInfo.WindowsVersion} ({AppInfo.Architecture}), args: {string.Join(' ', _args)}");
        var media = new MediaSoundService(Path.Combine(AppContext.BaseDirectory, "assets", "sounds"));
        // Quiet during Windows' first-run quiet time, presentation mode or a full-screen app or game (not Focus: see QuietCheck).
        media.IsQuiet = launch.IsTour ? () => true : () => Quiet.IsQuiet;
        Media = media;

        // Notifications first: a launch that came from a notification click is read right after registering.
        string? notificationAction = null;
        if (!launch.IsTour)
        {
            var notifier = new AppNotifier();
            notifier.Invoked += action => Window?.DispatcherQueue.TryEnqueue(() => HandleNotificationAction(action));
            if (notifier.TryRegister()) Notifier = notifier;
            notificationAction = NotificationLaunchAction();
        }

        // The hello carries this hash; a helper that loaded another catalog is refused ("needs repairing").
        CatalogHandshake.LocalHash = await Task.Run(() => CatalogHash.TryCompute(options.CatalogDirectory));

        bool demo = launch.Demo;
        HelperStatus? status = null;
        if (!demo)
        {
            try { status = await HelperAvailability.DetectAsync(options); }
            catch (Exception e) { CrashLog.Write("helper-detect", e); }
            if (CatalogHandshake.MismatchSeen && status is not null) status = status with { BannerText = Loc.T("CatalogRepairBanner") };
        }
        // Example data only on request (--demo, the tour). Without a working helper the real services still run: this PC
        // is scanned and the user's own files are cleaned; what only the helper can do opens the helper sheet.
        IsDemo = demo;
        _helperStatus = status;

        var sc = new ServiceCollection();
        sc.AddSingleton<ISoundService>(media);
        sc.AddSingleton(settingsStore);
        sc.AddSingleton<IClock, SystemClock>();
        // Updates whatever the mode (example data included): Settings › About and the daily check.
        sc.TryAddSingleton<IUpdateService>(_ => GitHubUpdateService.Create(options));
        if (demo)
        {
            sc.AddSingleton(sp => DemoServices.Create(
                new DemoTiming(launch.IsTour ? TourRunner.DemoSpeed : 1.0),
                sp.GetRequiredService<IClock>(),
                sp.GetRequiredService<ISettingsStore>(),
                sp.GetRequiredService<ISoundService>()));
        }
        else
        {
            // A helper that can't come up by itself (not installed; stopped with a manual or disabled start) won't appear
            // mid-run unless someone starts it (the sheet then offers a restart): fail its calls at once instead of waiting
            // for the pipe on every read. A stopped automatic service is usually a delayed start right after sign-in:
            // it keeps the real connection, which picks the helper up when it starts.
            var startType = status?.State == HelperState.Stopped ? HelperAvailability.QueryStartType() : HelperStartType.Unknown;
            if (status is not null && HelperAvailability.StaysOffline(status.State, startType))
            {
                var why = status.State == HelperState.Stopped ? Loc.T("HelperErrStopped") : Loc.T("HelperErrNotInstalled");
                sc.AddSingleton<IHelperConnection>(new OfflineHelperConnection(why));
                _helperOffline = true;
            }
            CrashLog.Info("helper", $"{status?.State.ToString() ?? "check failed"}, start type {startType}, offline: {_helperOffline}");
            sc.AddSpruceClient(options);
        }
        _container = sc.BuildServiceProvider();
        _services = _container;
        var services = _container.GetRequiredService<SpruceServices>();

        // Without the helper: say so on every page and open the helper sheet for changes that need it (POLISH_PLAN 0.13).
        // The tour runs on demo data on purpose, so it hides the strip and lets the demo clean (it shows the strip in one
        // extra shot).
        var notice = new HelperNoticeViewModel(IssueFor(launch, status), status?.BannerText, media, realData: !demo)
        {
            IsHidden = launch.IsTour,
            AllowExampleActions = launch.IsTour,
        };
        if (!launch.IsTour)
        {
            notice.RepairHandler = (issue, ct) => RepairHelperAsync(issue, options, ct);
            notice.RestartHandler = RestartProcess;
            // "Restart Clean My Windows as administrator": same page, then this copy quits (or stays if UAC said no).
            notice.ElevatedRestartHandler = page => RestartElevated(page, launch.Holiday);
        }
        var shell = new ShellViewModel(services, isDemo: demo, helperNotice: notice);
        Shell = shell;
        // --page <module>: an elevated restart (or a shortcut) opens on that module.
        if (!launch.IsTour && launch.Page is { } startPage) shell.GoTo(startPage);
        // The tour shows the full look (snow, twinkling lights, confetti) even where Windows animations are off,
        // as on a CI server.
        shell.SystemReduceMotion = !launch.IsTour && !_uiSettings.AnimationsEnabled;
        Motion.Reduced = shell.EffectiveReduceMotion;
        if (!launch.IsTour && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            _uiSettings.AnimationsEnabledChanged += (_, _) =>
                Window?.DispatcherQueue.TryEnqueue(() => shell.SystemReduceMotion = !_uiSettings.AnimationsEnabled);
        }

        var updates = new UpdateViewModel(_container.GetRequiredService<IUpdateService>(), shell.Preferences, _container.GetRequiredService<IClock>());
        updates.InstallerStarted += (_, _) => Window?.DispatcherQueue.TryEnqueue(Quit);
        shell.Settings.Updates = updates;
        Updates = updates;

        media.Preload();

        // What the window hands down to pages, controls and the tray as IShellUi (no static locator below the window).
        var shellServices = new ShellServices(media, ExportDiagnosticsAsync, Quit,
            (title, message) => Tray?.Notify(title, message));
        var window = new MainWindow(shell, shellServices, fixedLayout: launch.IsTour);
        Window = window;
        // --tray (sign-in) and --scheduled-care start in the notification area only, as does a notification's "Later";
        // the first run always shows the window (the welcome).
        bool trayOnly = !launch.IsTour && shell.Preferences.OnboardingSeen
            && (HasFlag(TrayFlag) || HasFlag(ScheduledCareFlag) || notificationAction == AppNotifier.ActionLater);
        if (!trayOnly) window.Activate();

        // One tray icon per process (and Program allows one process).
        Tray ??= new TrayHost(shell, window, Notifier);
        Tray.Create();

        await shell.InitializeAsync();

        if (launch.IsTour)
        {
            _ = new TourRunner(shell, window, Tray, launch.TourDir!).RunAsync();
            return;
        }

        // Scheduled care: the task's own launch (--scheduled-care) and any run missed while the PC was off are both
        // caught by this check; the task itself is kept in step with Settings below.
        Tray.CheckScheduleSoon(HasFlag(ScheduledCareFlag) ? TimeSpan.FromSeconds(2) : null);
        if (notificationAction is { } act && act != AppNotifier.ActionLater) HandleNotificationAction(act);
        CrashHandler.ShowPreviousCrashIfAny();

        if (!launch.Demo)
        {
            WireStartupAndSchedule(shell);
            WatchHelper(window, notice, options);
        }
        StartQuietUpdateChecks(window, updates);

        // The holiday window (1 Dec – 6 Jan) is re-checked every half hour and whenever the window comes back.
        _clockTimer = window.DispatcherQueue.CreateTimer();
        _clockTimer.Interval = TimeSpan.FromMinutes(30);
        _clockTimer.Tick += (_, _) => shell.RefreshClock();
        _clockTimer.Start();
        window.Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) shell.RefreshClock(); };
    }

    /// <summary>
    /// The settings store for this run. Tour: in memory (never touches the user's settings.json), onboarding and the
    /// holiday greeting already seen, sound off, the theme from --holiday. --holiday alone: the user's store with the
    /// theme forced for this run (not saved).
    /// </summary>
    private static ISettingsStore SettingsStoreFor(LaunchOptions launch, ClientOptions options)
    {
        if (launch.IsTour)
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            return new InMemorySettingsStore(new AppSettings(
                HolidayMode: launch.Holiday ?? HolidayMode.Auto,
                SoundEnabled: false,
                OnboardingSeen: true,
                HolidayGreetingSeenYear: HolidaySeason.SeasonYear(today)));
        }
        ISettingsStore store = new JsonFileSettingsStore(options.SettingsPath);
        return launch.Holiday is { } forced ? new HolidayOverrideSettingsStore(store, forced) : store;
    }

    private bool HasFlag(string flag) => _args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    /// <summary>The action of the notification click that started this process (null for any other launch).</summary>
    private static string? NotificationLaunchAction()
    {
        try
        {
            var activation = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.AppNotification
                && activation.Data is Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs n)
                return AppNotifier.ActionOf(n.Arguments);
        }
        catch (Exception e) { CrashLog.Write("activation-args", e); }
        return null;
    }

    /// <summary>
    /// Start with Windows and the Scheduled care task follow the settings. After onboarding, start with Windows turns on
    /// by default (once); turning the entry off in Task Manager turns the setting off too. The Run value and the task are
    /// rewritten at each start (so they point at this copy) and whenever the settings change.
    /// </summary>
    private static void WireStartupAndSchedule(ShellViewModel shell)
    {
        var prefs = shell.Preferences;
        try
        {
            prefs.AdoptStartWithWindowsDefault();
            if (prefs.StartsWithWindows && WindowsStartup.IsDisabledInTaskManager()) prefs.StartWithWindows = false;
            WindowsStartup.Apply(prefs.StartsWithWindows);
        }
        catch (Exception e) { CrashLog.Write("start-with-windows", e); }

        var task = new ScheduledCareTask(shell.Settings.Schedule);
        task.SyncSoon(TimeSpan.FromSeconds(5));
        prefs.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(PreferencesViewModel.OnboardingSeen):
                    prefs.AdoptStartWithWindowsDefault();
                    break;
                case nameof(PreferencesViewModel.StartsWithWindows):
                    WindowsStartup.Apply(prefs.StartsWithWindows);
                    break;
                case nameof(PreferencesViewModel.ScheduleFrequency) or nameof(PreferencesViewModel.ScheduleDay)
                    or nameof(PreferencesViewModel.ScheduleHour) or nameof(PreferencesViewModel.ScheduleOnBattery):
                    task.SyncSoon();
                    break;
            }
        };
    }

    /// <summary>
    /// While this run is without the helper (real services, not --demo or the tour), checks it again every 20 s and when
    /// the window comes back, until it answers; a helper that goes away later (a call fails for want of it) starts the
    /// checks again. Then the strip goes away, or, on the offline connection, the sheet offers
    /// the restart that turns the changes on. The timer and Activated both run on the UI thread.
    /// </summary>
    private void WatchHelper(MainWindow window, HelperNoticeViewModel notice, ClientOptions options)
    {
        // A call failed for want of a helper that had answered: check it, and only when it is really gone bring the
        // strip back and check again every 20 s (a dropped pipe or a back-off with the helper fine changes nothing).
        notice.HelperLost += (_, _) => window.DispatcherQueue.TryEnqueue(async () => await HelperLostAsync(window, notice, options));
        window.Activated += async (_, e) =>
        {
            if (_helperTimer is null || e.WindowActivationState == WindowActivationState.Deactivated) return;
            if (DateTimeOffset.UtcNow - _helperLastCheck < TimeSpan.FromSeconds(5)) return;
            await RecheckHelperAsync(window, notice, options);
        };
        StartHelperTimer(window, notice, options);
    }

    private async Task HelperLostAsync(MainWindow window, HelperNoticeViewModel notice, ClientOptions options)
    {
        if (_helperLostChecking) return;
        _helperLostChecking = true;
        try
        {
            var status = await HelperAvailability.DetectAsync(options);
            if (status.IsAvailable)
            {
                await ForgetHelperFailureAsync();
                return;
            }
            // A re-check that started before this one carries an older answer: Apply drops it.
            _helperGeneration++;
            notice.Lost(IssueFor(Options, status));
            CrashLog.Info("helper", $"lost: {status.State}, notice {notice.Issue}");
            StartHelperTimer(window, notice, options);
        }
        catch (Exception e) { CrashLog.Write("helper-lost", e); }
        finally { _helperLostChecking = false; }
    }

    /// <summary>Starts the 20 s re-check when the notice wants one and it isn't running; true = it was started.</summary>
    private bool StartHelperTimer(MainWindow window, HelperNoticeViewModel notice, ClientOptions options)
    {
        if (!notice.WantsRecheck || _helperTimer is not null) return false;
        _helperTimer = window.DispatcherQueue.CreateTimer();
        _helperTimer.Interval = HelperRecheckInterval;
        _helperTimer.Tick += async (_, _) => await RecheckHelperAsync(window, notice, options);
        _helperTimer.Start();
        return true;
    }

    private async Task RecheckHelperAsync(MainWindow window, HelperNoticeViewModel notice, ClientOptions options)
    {
        if (_helperChecking || _helperTimer is null) return;
        _helperChecking = true;
        _helperLastCheck = DateTimeOffset.UtcNow;
        var generation = _helperGeneration;
        try
        {
            var status = await HelperAvailability.DetectAsync(options);
            // The check used its own connection: the shared one may still be backing off from a failed connect.
            if (status.IsAvailable) await ForgetHelperFailureAsync();
            void Apply()
            {
                if (_helperTimer is null || generation != _helperGeneration) return;
                if (status.IsAvailable) _helperStatus = status;
                if (notice.Recheck(IssueFor(Options, status), restartNeeded: _helperOffline)) return;
                _helperTimer.Stop();
                _helperTimer = null;
                CrashLog.Info("helper", $"re-check: {status.State}, notice {notice.Issue}{(notice.Fixed ? " (restart offered)" : "")}");
            }
            if (window.DispatcherQueue.HasThreadAccess) Apply();
            else window.DispatcherQueue.TryEnqueue(Apply);
        }
        catch (Exception e) { CrashLog.Write("helper-recheck", e); }
        finally { _helperChecking = false; }
    }

    /// <summary>The quiet update check: two minutes after start, then hourly; the view-model itself reaches the feed at
    /// most once a day and announces each new version once, as a notification.</summary>
    private void StartQuietUpdateChecks(MainWindow window, UpdateViewModel updates)
    {
        _updateTimer = window.DispatcherQueue.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromMinutes(2);
        _updateTimer.Tick += async (t, _) =>
        {
            t.Interval = TimeSpan.FromHours(1);
            try
            {
                if (await updates.CheckQuietlyAsync(CancellationToken.None) is { } update)
                    Tray?.Notify(Loc.F("UpdateNotifyTitle", update.Version), Loc.T("UpdateNotifyBody"), NotificationKind.Update);
            }
            catch (Exception e) { CrashLog.Write("update-quiet", e); }
        };
        _updateTimer.Start();
    }

    /// <summary>A notification (or its button) was clicked: Open, Scan now (opens Smart Care and scans; nothing is
    /// cleaned until the user reviews), View update (Settings › About), Later (nothing).</summary>
    internal static void HandleNotificationAction(string action)
    {
        try
        {
            switch (action)
            {
                case AppNotifier.ActionLater:
                    return;
                case AppNotifier.ActionScan:
                    Window?.BringToFront();
                    if (Shell is { } shell) _ = shell.StartSmartCareAsync();
                    return;
                case AppNotifier.ActionUpdate:
                    Window?.BringToFront();
                    Window?.OpenSettings("about");
                    return;
                default:
                    Window?.BringToFront();
                    return;
            }
        }
        catch (Exception e) { CrashLog.Write("notification-action", e); }
    }

    /// <summary>
    /// Another launch was redirected to this copy (Program.OnActivated, on the UI thread): a notification click, the
    /// Scheduled care task (remind, no window), the sign-in entry (nothing: already running) or a normal launch (show
    /// the window).
    /// </summary>
    internal static void HandleActivation(Microsoft.Windows.AppLifecycle.AppActivationArguments e)
    {
        if (e.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.AppNotification
            && e.Data is Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs n)
        {
            HandleNotificationAction(AppNotifier.ActionOf(n.Arguments));
            return;
        }
        var commandLine = e.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.Launch
            && e.Data is global::Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs l ? l.Arguments ?? "" : "";
        if (commandLine.Contains(ScheduledCareFlag, StringComparison.OrdinalIgnoreCase)) { Tray?.CheckScheduleNow(); return; }
        if (commandLine.Contains(TrayFlag, StringComparison.OrdinalIgnoreCase)) return;
        Window?.BringToFront();
    }

    /// <summary>Settings › About › Export diagnostics: saves the zip and returns its path (Diagnostics/DiagnosticsExporter).</summary>
    public static Task<string> ExportDiagnosticsAsync(CancellationToken ct) =>
        DiagnosticsExporter.ExportAsync(IsDemo ? null : _services, IsDemo, _helperStatus?.HelperVersion, ct,
            helperState: _helperStatus?.State.ToString());

    /// <summary>Why the app is on example data (HelperIssue.None when the helper answered).</summary>
    internal static HelperIssue IssueFor(LaunchOptions launch, HelperStatus? status)
    {
        // The tour shows the helper-missing look (its strip is hidden except in the one shot that shows it).
        if (launch.IsTour) return HelperIssue.NotInstalled;
        if (launch.Demo) return HelperIssue.DemoRequested;
        if (CatalogHandshake.MismatchSeen) return HelperIssue.VersionMismatch; // "needs repairing: reinstall"
        if (status is null) return HelperIssue.Unreachable; // the check itself failed (logged)
        return status.State switch
        {
            HelperState.Running => HelperIssue.None,
            HelperState.NotInstalled => HelperIssue.NotInstalled,
            HelperState.Stopped => HelperIssue.Stopped,
            HelperState.Pending => HelperIssue.Starting,
            _ when status.BannerText?.Contains("different version", StringComparison.OrdinalIgnoreCase) == true => HelperIssue.VersionMismatch,
            _ => HelperIssue.Unreachable,
        };
    }

    /// <summary>
    /// The helper sheet's "Start helper" / "Check again": a stopped service is started with sc.exe (Windows asks for
    /// administrator permission); then the helper is checked again for up to 10 s. Installing it needs the installer,
    /// which the app can't run yet, so a missing helper is only explained (the sheet's text).
    /// </summary>
    private static async Task<HelperRepairResult> RepairHelperAsync(HelperIssue issue, ClientOptions options, CancellationToken ct)
    {
        if (issue == HelperIssue.Stopped)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"),
                    "start " + HelperAvailability.ServiceName)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                };
                using var p = System.Diagnostics.Process.Start(psi);
                if (p is not null) await p.WaitForExitAsync(ct);
            }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) // ERROR_CANCELLED: UAC declined
            {
                return new HelperRepairResult(false, Loc.T("HelperStartDeclined"));
            }
            catch (Exception e)
            {
                CrashLog.Write("helper-start", e);
                return new HelperRepairResult(false, Loc.T("HelperStartFailed"));
            }
        }

        for (int i = 0; i < 10; i++)
        {
            try
            {
                var status = await HelperAvailability.DetectAsync(options, ct);
                if (status.IsAvailable)
                {
                    await ForgetHelperFailureAsync(ct);
                    return new HelperRepairResult(true, RestartNeeded: _helperOffline);
                }
                if (status.State is HelperState.NotInstalled) return new HelperRepairResult(false, Loc.T("HelperStillMissing"));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) { CrashLog.Write("helper-recheck", e); }
            await Task.Delay(1000, ct);
        }
        return new HelperRepairResult(false, Loc.T("HelperStillNotRunning"));
    }

    /// <summary>The helper was just seen running: the shared connection tries the pipe on its next call instead of
    /// failing until its back-off from an earlier failed connect ends.</summary>
    private static async Task ForgetHelperFailureAsync(CancellationToken ct = default)
    {
        if (_services?.GetService<IHelperConnection>() is { } helper) await helper.ForgetFailureAsync(ct);
    }

    /// <summary>Starts a fresh copy (which finds the helper and uses real data) and quits this one. The single-instance
    /// key is released first, so the new copy doesn't hand itself back to this one.</summary>
    internal static void RestartProcess()
    {
        try
        {
            Program.ReleaseInstanceKey();
            var exe = Environment.ProcessPath;
            if (exe is not null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
        }
        catch (Exception e)
        {
            CrashLog.Write("restart", e);
            Window?.ShowError(Loc.T("RestartFailed"));
            return;
        }
        Quit();
    }

    /// <summary>
    /// The helper sheet's "Restart Clean My Windows as administrator". The single-instance key is released first, or the
    /// elevated copy would hand itself back to this one and exit. Windows started it: this copy quits. The UAC prompt was
    /// declined (or the start failed): the key is taken back and this copy carries on.
    /// </summary>
    internal static bool RestartElevated(ModuleId? page, HolidayMode? holiday) =>
        RestartElevated(page, holiday, Program.ReleaseInstanceKey, ElevatedRelaunch.Start, Program.ReclaimInstanceKey,
            () => Window?.DispatcherQueue.TryEnqueue(Quit));

    /// <summary>The steps of <see cref="RestartElevated(ModuleId?, HolidayMode?)"/>, each replaceable.</summary>
    internal static bool RestartElevated(ModuleId? page, HolidayMode? holiday, Action release,
        Func<ModuleId?, HolidayMode?, string?, bool> start, Action reclaim, Action quit)
    {
        release();
        bool started;
        try { started = start(page, holiday, null); }
        catch (Exception e)
        {
            CrashLog.Write("restart-elevated", e);
            started = false;
        }
        if (started)
        {
            quit();
            return true;
        }
        reclaim();
        return false;
    }

    /// <summary>Tray "Quit": closes everything for real.</summary>
    public static void Quit()
    {
        Notifier?.Unregister();
        Tray?.Dispose();
        Media?.Dispose();
        Window?.CloseForReal();
        Current.Exit();
    }
}

/// <summary>Writes to %LocalAppData%\Clean My Windows\logs\app.log (no network, nothing personal beyond the stack),
/// rolled to app.1.log at 5 MB. Exceptions from helper calls carry the request's trace id, which the helper's own log and
/// audit log show too.</summary>
public static class CrashLog
{
    private const long MaxBytes = 5 * 1024 * 1024;
    private static readonly Lock Gate = new();

    /// <summary>%LocalAppData%\Clean My Windows\logs (Settings › About › Open logs folder).</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Spruce.Core.ProductNames.DataFolderName, "logs");

    public static void Write(string kind, Exception e) => Append($"{kind} (v{AppInfo.Version}): {e}");

    /// <summary>A plain progress line (the screenshot tour logs each step).</summary>
    public static void Info(string kind, string message) => Append($"{kind}: {message}");

    private static void Append(string text)
    {
        try
        {
            lock (Gate)
            {
                var dir = Folder;
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "app.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes) File.Move(path, Path.Combine(dir, "app.1.log"), overwrite: true);
                File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {text}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Logging must never throw.
        }
    }
}

/// <summary>A plain window that says the app couldn't start, so a startup failure is never silent.</summary>
public static class StartupFailure
{
    public static void Show(Exception e)
    {
        var w = new Window { Title = Loc.T("AppName") };
        var text = new TextBlock
        {
            Text = Loc.T("StartupFailed") + Environment.NewLine + Environment.NewLine + e.Message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(24),
        };
        w.Content = new ScrollViewer { Content = text };
        w.Activate();
    }
}
