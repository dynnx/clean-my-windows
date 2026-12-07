using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Spruce.App.Infrastructure;
using Spruce.App.Shell;
using Spruce.App.Tour;
using Spruce.App.Tray;
using Spruce.Client;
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
/// Services: <c>--demo</c>, or no working helper (HelperAvailability), registers DemoServices with a banner;
/// otherwise Spruce.Client's real services (AddSpruceClient). Sound (MediaPlayer pool), settings and clock are
/// registered first so both paths share them.
///
/// <c>--tour &lt;outDir&gt;</c> runs the screenshot tour (Tour/TourRunner) on demo data with in-memory settings
/// and exits; <c>--holiday on|off</c> forces the theme for the run (LaunchOptions).
/// </summary>
public sealed partial class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider _provider = new();
    private readonly string[] _args;
    private readonly UISettings _uiSettings = new();
    private static readonly QuietCheck Quiet = WindowsQuiet.Create();
    private DispatcherQueueTimer? _clockTimer;
    private ServiceProvider? _container;

    public App(string[] args)
    {
        _args = args;
        Options = LaunchOptions.Parse(args);
        RequestedTheme = ApplicationTheme.Dark;
        UnhandledException += (_, e) =>
        {
            CrashLog.Write("unhandled", e.Exception);
            e.Handled = true;
        };
    }

    public static ShellViewModel? Shell { get; private set; }
    public static MainWindow? Window { get; private set; }
    public static ISoundService? Sound { get; private set; }
    public static MediaSoundService? Media { get; private set; }
    public static TrayHost? Tray { get; private set; }
    public static bool IsDemo { get; private set; }
    public static LaunchOptions Options { get; private set; } = LaunchOptions.Parse(Array.Empty<string>());

    /// <summary>Process exit code (Program.Main returns it): the tour sets it non-zero when a step failed.</summary>
    public static int ExitCode { get; set; }

    /// <summary>Check box click sound (the view-models don't play one for check boxes).</summary>
    public static void PlaySelect() => Sound?.Play(SoundEvent.Select);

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
        var media = new MediaSoundService(Path.Combine(AppContext.BaseDirectory, "assets", "sounds"));
        // Quiet during Windows' first-run quiet time, presentation mode or a full-screen app or game (not Focus: see QuietCheck).
        var launch = Options;
        media.IsQuiet = launch.IsTour ? () => true : () => Quiet.IsQuiet;
        Media = media;
        Sound = media;

        bool demo = launch.Demo;
        HelperStatus? status = null;
        if (!demo)
        {
            try { status = await HelperAvailability.DetectAsync(options); }
            catch (Exception e) { CrashLog.Write("helper-detect", e); }
            demo = status?.UseDemo ?? true;
        }
        IsDemo = demo;

        var sc = new ServiceCollection();
        sc.AddSingleton<ISoundService>(media);
        sc.AddSingleton(SettingsStoreFor(launch, options));
        sc.AddSingleton<IClock, SystemClock>();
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
            sc.AddSpruceClient(options);
        }
        _container = sc.BuildServiceProvider();
        var services = _container.GetRequiredService<SpruceServices>();

        var shell = new ShellViewModel(services, isDemo: demo);
        Shell = shell;
        // The tour shows the full look (snow, twinkling lights, confetti) even where Windows animations are off,
        // as on a CI server.
        shell.SystemReduceMotion = !launch.IsTour && !_uiSettings.AnimationsEnabled;
        Motion.Reduced = shell.EffectiveReduceMotion;
        if (!launch.IsTour && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            _uiSettings.AnimationsEnabledChanged += (_, _) =>
                Window?.DispatcherQueue.TryEnqueue(() => shell.SystemReduceMotion = !_uiSettings.AnimationsEnabled);
        }

        media.Preload();

        var window = new MainWindow(shell, demo ? status?.BannerText : null, fixedLayout: launch.IsTour);
        Window = window;
        window.Activate();

        // One tray icon per process (and Program allows one process).
        Tray ??= new TrayHost(shell, window);
        Tray.Create();

        await shell.InitializeAsync();

        if (launch.IsTour)
        {
            _ = new TourRunner(shell, window, Tray, launch.TourDir!).RunAsync();
            return;
        }

        // Scheduled care has no Windows task yet: look once at start-up for a missed run.
        Tray.CheckScheduleSoon();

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

    /// <summary>Tray "Quit": closes everything for real.</summary>
    public static void Quit()
    {
        Tray?.Dispose();
        Media?.Dispose();
        Window?.CloseForReal();
        Current.Exit();
    }
}

/// <summary>Writes crash details to %LocalAppData%\Spruce\logs (no network, nothing personal beyond the stack).</summary>
public static class CrashLog
{
    public static void Write(string kind, Exception e)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Spruce", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "app.log"), $"[{DateTimeOffset.Now:O}] {kind}: {e}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Logging must never throw.
        }
    }

    /// <summary>A plain progress line (the screenshot tour logs each step).</summary>
    public static void Info(string kind, string message)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Spruce", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "app.log"), $"[{DateTimeOffset.Now:O}] {kind}: {message}{Environment.NewLine}");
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
