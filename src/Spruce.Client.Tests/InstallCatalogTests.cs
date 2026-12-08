using System.Text.RegularExpressions;
using Spruce.Client.Catalog;
using Spruce.Client.Services;
using Spruce.Core.Abstractions;
using Spruce.Presentation.Demo;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;
using Spruce.Windows;
using Xunit;

namespace Spruce.Client.Tests;

public class InstallCatalogTests
{
    // The same rule WinWinget applies before it runs anything, plus "Publisher.Package" (community-repo ids have a dot).
    private static readonly Regex WingetId = new(@"^[A-Za-z0-9][A-Za-z0-9.\-_+]{0,127}$");

    [Fact]
    public void Ids_and_winget_ids_are_unique_and_well_formed()
    {
        var apps = InstallCatalog.Apps;
        Assert.Equal(apps.Count, apps.Select(a => a.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(apps.Count, apps.Select(a => a.WingetId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(apps, a =>
        {
            Assert.Matches(@"^c-[a-z0-9]+(-[a-z0-9]+)*$", a.Id);
            Assert.Matches(WingetId, a.WingetId);
            Assert.Contains('.', a.WingetId);
            Assert.False(string.IsNullOrWhiteSpace(a.Name));
            Assert.False(string.IsNullOrWhiteSpace(a.Description));
            Assert.DoesNotContain("InstallDesc", a.Description, StringComparison.Ordinal); // a real string, not a key
            Assert.DoesNotContain("InstallCat", a.Category, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_ids_other_pages_and_the_history_rely_on_stay()
    {
        string[] kept =
        [
            // the ids from before the App Installer page (history entries, the tour)
            "c-firefox", "c-brave", "c-chrome", "c-vlc", "c-spotify", "c-audacity", "c-obs", "c-vscode", "c-git", "c-terminal", "c-pwsh",
            "c-node", "c-python", "c-steam", "c-epic", "c-discord", "c-7zip", "c-everything", "c-powertoys", "c-sharex", "c-keepass",
            "c-notepadpp", "c-sumatra",
            // the third-party tools My Tools installs
            "c-autoruns", "c-revo", "c-nvidia-profile-inspector", "c-parkcontrol",
        ];
        var ids = InstallCatalog.Apps.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        Assert.All(kept, id => Assert.Contains(id, ids));
        Assert.Equal("Microsoft.Sysinternals.Autoruns", InstallCatalog.Find("c-autoruns")!.WingetId);
        Assert.Equal("BitSum.ParkControl", InstallCatalog.Find("c-parkcontrol")!.WingetId);
        Assert.Null(InstallCatalog.Find("c-nope"));
    }

    [Fact]
    public void Categories_come_in_order_and_runtimes_say_there_is_no_all_in_one()
    {
        var order = InstallCatalog.Apps.Select(a => a.Category).Distinct().ToList();
        Assert.Equal(6, order.Count);
        // each category is one block (the page groups by first appearance)
        var seen = new List<string>();
        foreach (var c in InstallCatalog.Apps.Select(a => a.Category))
            if (seen.Count == 0 || seen[^1] != c) seen.Add(c);
        Assert.Equal(order, seen);
        Assert.Contains("all-in-one", InstallCatalog.Find("c-vcredist-x64")!.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Microsoft.VCRedist.2015+.x86", InstallCatalog.Find("c-vcredist-x86")!.WingetId);
    }

    [Fact]
    public void Every_preset_names_catalogue_apps()
    {
        var ids = InstallCatalog.Apps.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var presets = InstallCatalog.Presets;
        Assert.Equal(["essentials", "gaming", "tweaking", "dev"], presets.Select(p => p.Id));
        Assert.All(presets, p =>
        {
            Assert.NotEmpty(p.AppIds);
            Assert.All(p.AppIds, id => Assert.Contains(id, ids));
            Assert.Equal(p.AppIds.Count, p.AppIds.Distinct().Count());
        });
    }

    [Fact]
    public async Task The_demo_catalogue_matches_the_real_one()
    {
        var demo = DemoServices.Create(new DemoTiming(0));
        var apps = await demo.Apps.GetCatalogAsync(CancellationToken.None);
        Assert.Equal(InstallCatalog.Apps.Select(a => (a.Id, a.Name, a.Category, a.Description, a.WingetId)),
            apps.Select(a => (a.Id, a.Name, a.Category, a.Description, a.WingetId)));
        var presets = await demo.Apps.GetCatalogPresetsAsync(CancellationToken.None);
        Assert.Equal(InstallCatalog.Presets.Select(p => (p.Id, string.Join(",", p.AppIds))), presets.Select(p => (p.Id, string.Join(",", p.AppIds))));
        // The screenshot tour ticks these; they must be installable in the demo.
        Assert.All(["c-firefox", "c-audacity", "c-powertoys"], id => Assert.False(apps.Single(a => a.Id == id).Installed));
    }

    // ---------- winget output ----------

    [Fact]
    public void The_parser_reads_downloads_from_the_progress_bar_then_the_install()
    {
        var p = new WingetInstallParser();
        var updates = new List<WingetInstallUpdate>();
        void Feed(string s) { if (p.Feed(s) is { } u) updates.Add(u); }

        Feed("Found Mozilla Firefox (en-US) [Mozilla.Firefox] Version 133.0");
        Feed("This application is licensed to you by its owner.");
        Feed("   - ");
        Feed("   \\ ");
        Assert.Empty(updates);
        Feed("Downloading https://download-installer.cdn.mozilla.net/pub/firefox/releases/133.0/win64/en-US/Firefox%20Setup%20133.0.exe");
        Feed("  ██████▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒  12.0 MB / 60.0 MB");
        Feed("  ██████▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒  12.0 MB / 60.0 MB"); // redraw, no change
        Feed("\u001b[2K  ██████████████████████████████  60.0 MB / 60.0 MB");
        Feed("Successfully verified installer hash");
        Feed("Starting package install...");
        Feed("  ███▒▒  50%"); // an installer's own progress: not a download
        Feed("Successfully installed");

        Assert.Equal(
        [
            new WingetInstallUpdate(WingetInstallStage.Downloading, null),
            new WingetInstallUpdate(WingetInstallStage.Downloading, 20),
            new WingetInstallUpdate(WingetInstallStage.Downloading, 100),
            new WingetInstallUpdate(WingetInstallStage.Installing, null),
        ], updates);
        Assert.Equal(WingetInstallStage.Installing, p.Stage);
    }

    [Fact]
    public void The_parser_works_without_english_text_and_with_percent_or_size_only_bars()
    {
        var p = new WingetInstallParser();
        Assert.Equal(new WingetInstallUpdate(WingetInstallStage.Downloading, null), p.Feed("Wird heruntergeladen https://example.org/setup.exe"));
        Assert.Equal(new WingetInstallUpdate(WingetInstallStage.Downloading, 45), p.Feed("  ███▒▒  45%"));
        Assert.Null(p.Feed("  1.50 MB")); // size alone: still downloading, nothing new
        Assert.Equal(new WingetInstallUpdate(WingetInstallStage.Installing, null), p.Feed("Installer-Hash erfolgreich überprüft"));
        Assert.Null(p.Feed("Paketinstallation wird gestartet..."));
        // A dependency's download after an install goes back to downloading.
        Assert.Equal(new WingetInstallUpdate(WingetInstallStage.Downloading, null), p.Feed("Downloading https://aka.ms/vs/17/release/vc_redist.x64.exe"));

        Assert.True(WingetInstallParser.TryReadProgress("1024 KB / 2.00 MB", out var pct));
        Assert.Equal(50, pct);
        Assert.False(WingetInstallParser.TryReadProgress("Version 1.2 is 50% better", out _));
    }

    [Theory]
    [InlineData(0, WingetInstallResultKind.Installed, false)]
    [InlineData(unchecked((int)0x8A150109), WingetInstallResultKind.Installed, true)]
    [InlineData(unchecked((int)0x8A15002B), WingetInstallResultKind.AlreadyInstalled, false)]
    [InlineData(unchecked((int)0x8A150061), WingetInstallResultKind.AlreadyInstalled, false)]
    [InlineData(unchecked((int)0x8A15010D), WingetInstallResultKind.AlreadyInstalled, false)]
    [InlineData(unchecked((int)0x8A150008), WingetInstallResultKind.Failed, false)]
    [InlineData(1603, WingetInstallResultKind.Failed, false)]
    public void Exit_codes_decide_the_result(int code, WingetInstallResultKind kind, bool restart)
    {
        var r = WingetInstallParser.Classify(code, cancelled: false, timedOut: false);
        Assert.Equal(kind, r.Kind);
        Assert.Equal(restart, r.RestartNeeded);
        Assert.Equal(WingetInstallResultKind.Cancelled, WingetInstallParser.Classify(code, cancelled: true, timedOut: false).Kind);
        Assert.True(WingetInstallParser.Classify(code, cancelled: false, timedOut: true).TimedOut);
    }

    [Fact]
    public void Install_arguments_are_fixed_silent_and_never_interactive()
    {
        var args = WinWinget.InstallArguments("Mozilla.Firefox");
        Assert.Equal(["install", "--id", "Mozilla.Firefox", "--exact", "--source", "winget", "--silent", "--accept-package-agreements",
            "--accept-source-agreements", "--disable-interactivity"], args);
    }

    [Fact]
    public void Failure_reasons_are_plain_words()
    {
        Assert.Contains("download", ClientAppsService.FailureReason(new WingetInstallResult(WingetInstallResultKind.Failed, WingetCodes.DownloadFailed)), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("administrator", ClientAppsService.FailureReason(new WingetInstallResult(WingetInstallResultKind.Failed, WingetCodes.UacDeclined)), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("30", ClientAppsService.FailureReason(new WingetInstallResult(WingetInstallResultKind.Failed, 0, TimedOut: true)), StringComparison.Ordinal);
        Assert.Contains("0x8A150999", ClientAppsService.FailureReason(new WingetInstallResult(WingetInstallResultKind.Failed, unchecked((int)0x8A150999))), StringComparison.Ordinal);
        Assert.Equal(InstallPhase.InstalledRestart, ClientAppsService.PhaseOf(new WingetInstallResult(WingetInstallResultKind.Installed, 0, RestartNeeded: true)));
    }

    // ---------- the service ----------

    [Fact]
    public async Task InstallAsync_reports_each_app_skips_installed_ones_and_records_the_history()
    {
        await using var env = new TestEnv();
        var winget = new LiveWinget
        {
            Script = id => id == "Brave.Brave"
                ? new WingetInstallResult(WingetInstallResultKind.Failed, WingetCodes.InstallerHashMismatch)
                : new WingetInstallResult(WingetInstallResultKind.Installed, 0),
        };
        // winget export says Firefox is installed already.
        env.Sys.Processes.Handler = (_, args) =>
        {
            if (args.Count > 2 && args[0] == "export")
                File.WriteAllText(args[2], """{"Sources":[{"Packages":[{"PackageIdentifier":"Mozilla.Firefox"}]}]}""");
            return new ProcessResult(0, "", "");
        };
        var rt = Runtime(env, winget);
        var progress = new ListProgress<RunProgress>();

        var r = await new ClientAppsService(rt).InstallAsync(["c-firefox", "c-zen", "c-brave", "c-nope"], progress, CancellationToken.None);

        Assert.Equal(2, r.Succeeded); // Zen installed, Firefox already there
        Assert.Equal(2, r.Failed); // Brave and the unknown id
        Assert.NotNull(r.HistoryEntryId);
        Assert.Equal(["Zen-Team.Zen-Browser", "Brave.Brave"], winget.Ran); // Firefox was never run
        var byApp = progress.Items.GroupBy(p => p.CardKey).ToDictionary(g => g.Key, g => g.Select(Read).ToList());
        Assert.Equal([InstallPhase.Queued, InstallPhase.AlreadyInstalled], byApp["c-firefox"].Select(x => x.Phase));
        Assert.Equal([InstallPhase.Queued, InstallPhase.Downloading, InstallPhase.Downloading, InstallPhase.Installing, InstallPhase.Installed], byApp["c-zen"].Select(x => x.Phase));
        Assert.Equal(64, byApp["c-zen"][2].Percent);
        Assert.Equal(InstallPhase.Failed, byApp["c-brave"][^1].Phase);
        Assert.Contains("checksum", byApp["c-brave"][^1].Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(InstallPhase.Failed, byApp["c-nope"][^1].Phase);
        var entry = rt.History.Find(r.HistoryEntryId!);
        Assert.NotNull(entry);
        Assert.Contains("Zen Browser", entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallAsync_reads_the_inventory_fresh_so_an_app_removed_since_installs()
    {
        await using var env = new TestEnv();
        var winget = new LiveWinget();
        var exported = """{"Sources":[{"Packages":[{"PackageIdentifier":"Mozilla.Firefox"}]}]}""";
        int exports = 0;
        env.Sys.Processes.Handler = (_, args) =>
        {
            if (args.Count > 2 && args[0] == "export") { exports++; File.WriteAllText(args[2], exported); }
            return new ProcessResult(0, "", "");
        };
        var rt = Runtime(env, winget);
        var service = new ClientAppsService(rt);

        // The catalogue was read (and cached) while Firefox was installed ...
        Assert.True((await service.GetCatalogAsync(CancellationToken.None)).Single(a => a.Id == "c-firefox").Installed);
        // ... then Firefox was uninstalled elsewhere, well inside the cache's few minutes.
        exported = """{"Sources":[{"Packages":[]}]}""";
        var progress = new ListProgress<RunProgress>();

        var r = await service.InstallAsync(["c-firefox"], progress, CancellationToken.None);

        Assert.Equal(["Mozilla.Firefox"], winget.Ran); // installed, not skipped on the stale list
        Assert.Equal(2, exports);
        Assert.Equal(InstallPhase.Installed, Read(progress.Items.Last(p => p.CardKey == "c-firefox")).Phase);
        Assert.Equal(1, r.Succeeded);
        Assert.NotNull(r.HistoryEntryId);
    }

    [Fact]
    public async Task InstallAsync_stops_the_queue_when_cancelled()
    {
        await using var env = new TestEnv();
        using var cts = new CancellationTokenSource();
        var winget = new LiveWinget { OnRun = _ => cts.Cancel(), Script = _ => new WingetInstallResult(WingetInstallResultKind.Cancelled, -1) };
        var progress = new ListProgress<RunProgress>();

        var r = await new ClientAppsService(Runtime(env, winget)).InstallAsync(["c-zen", "c-brave"], progress, cts.Token);

        Assert.Equal(0, r.Succeeded);
        Assert.Equal(0, r.Failed);
        Assert.Null(r.HistoryEntryId);
        Assert.Equal(["Zen-Team.Zen-Browser"], winget.Ran);
        Assert.Equal(InstallPhase.Cancelled, Read(progress.Items.Last(p => p.CardKey == "c-zen")).Phase);
        Assert.Equal(InstallPhase.Cancelled, Read(progress.Items.Last(p => p.CardKey == "c-brave")).Phase);
    }

    [Fact]
    public async Task InstallAsync_without_winget_says_so()
    {
        await using var env = new TestEnv();
        var rt = Runtime(env, new LiveWinget { IsAvailable = false });
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => new ClientAppsService(rt).InstallAsync(["c-zen"], null, CancellationToken.None));
        Assert.Contains("winget", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static (InstallPhase Phase, int? Percent, string? Reason) Read(RunProgress p)
    {
        Assert.True(InstallProgress.TryRead(p, out var phase, out var pct, out var reason));
        return (phase, pct, reason);
    }

    private static ClientRuntime Runtime(TestEnv env, IWinget winget) =>
        new(env.Sys.AllServices with { Winget = winget }, env.Helper.Connection(env.Sys.Clock), new ClientCatalog(TestEnv.Catalog),
            new ClientOptions { DataDirectory = env.DataDir, CatalogDirectory = "unused" }, env.Settings, env.Recycle, env.Sys.Clock,
            wingetInventory: new Platform.WingetInventory(env.Sys.Processes, env.Sys.Clock, "winget.exe"));

    /// <summary>A winget with live status: reports a download (64 %), then installing, then the scripted result.</summary>
    private sealed class LiveWinget : IWinget, IWingetInstaller
    {
        public bool IsAvailable { get; init; } = true;
        public List<string> Ran { get; } = [];
        public Func<string, WingetInstallResult> Script { get; init; } = _ => new WingetInstallResult(WingetInstallResultKind.Installed, 0);
        public Action<string>? OnRun { get; init; }

        public Task<WingetInstallResult> InstallPackageAsync(string id, IProgress<WingetInstallUpdate>? progress, CancellationToken ct)
        {
            Ran.Add(id);
            OnRun?.Invoke(id);
            var result = Script(id);
            if (result.Kind != WingetInstallResultKind.Cancelled)
            {
                progress?.Report(new WingetInstallUpdate(WingetInstallStage.Downloading, null));
                progress?.Report(new WingetInstallUpdate(WingetInstallStage.Downloading, 64));
                progress?.Report(new WingetInstallUpdate(WingetInstallStage.Installing, null));
            }
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<WingetPackage>> ListUpgradesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<WingetPackage>>([]);
        public Task<bool> UpgradeAsync(string id, IProgress<double>? progress, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> InstallAsync(string id, IProgress<double>? progress, CancellationToken ct) => throw new InvalidOperationException("the live path must be used");
    }
}
