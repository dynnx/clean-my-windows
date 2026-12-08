using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

public class ShellAndDemoTests
{
    [Fact]
    public void Sidebar_order_matches_the_design()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        // Brief 2: eight main tabs, a spacer, then the two utilities.
        Assert.Equal(
            [ModuleId.Smart, ModuleId.Cleanup, ModuleId.Protection, ModuleId.Performance, ModuleId.Applications, ModuleId.Clutter, ModuleId.Lens, ModuleId.Installer,
             ModuleId.Tools, ModuleId.Activity],
            shell.Modules.Select(m => m.Id));
        Assert.Equal([ModuleId.Tools, ModuleId.Activity], shell.Modules.Where(m => m.IsBottom).Select(m => m.Id));
        Assert.True(shell.Modules[0].IsSelected);
        Assert.DoesNotContain(ModuleId.Tweaks, ModuleCatalog.Sidebar);
    }

    [Fact]
    public void Every_tab_wears_the_briefs_gradient()
    {
        Assert.Equal("radial-gradient(circle at 45% 45%, #7B1FA2 0%, #3E126B 55%, #230A42 100%)", ModuleCatalog.Get(ModuleId.Smart).Normal.Field!.Css);
        Assert.Equal("radial-gradient(circle at 45% 45%, #1E7E3E 0%, #0E4D23 55%, #072B13 100%)", ModuleCatalog.Get(ModuleId.Cleanup).Normal.Field!.Css);
        Assert.Equal("radial-gradient(circle at 45% 45%, #8E1B5E 0%, #520D36 55%, #2E061E 100%)", ModuleCatalog.Get(ModuleId.Protection).Normal.Field!.Css);
        Assert.Equal("radial-gradient(circle at 45% 45%, #A6430F 0%, #5E2206 55%, #361202 100%)", ModuleCatalog.Get(ModuleId.Performance).Normal.Field!.Css);
        Assert.Equal("radial-gradient(circle at 45% 45%, #243B9E 0%, #13205E 55%, #0A1138 100%)", ModuleCatalog.Get(ModuleId.Applications).Normal.Field!.Css);
        Assert.Equal("radial-gradient(circle at 45% 45%, #117575 0%, #084747 55%, #042929 100%)", ModuleCatalog.Get(ModuleId.Clutter).Normal.Field!.Css);
        Assert.Equal("radial-gradient(circle at 45% 45%, #117575 0%, #084747 55%, #042929 100%)", ModuleCatalog.Get(ModuleId.Lens).Normal.Field!.Css);
        Assert.Equal("linear-gradient(180deg, #241B35 0%, #191326 100%)", ModuleCatalog.Get(ModuleId.Tools).Normal.Field!.Css);
        Assert.Equal("radial-gradient(circle at 50% 20%, #1D357A 0%, #0F172A 100%)", ModuleCatalog.Get(ModuleId.Installer).Normal.Field!.Css);
        // Not in the brief: My Activity and Tweaks (opened from My Tools) wear My Tools'.
        Assert.Equal(ModuleCatalog.Get(ModuleId.Tools).Normal, ModuleCatalog.Get(ModuleId.Activity).Normal);
        Assert.Equal(ModuleCatalog.Get(ModuleId.Tools).Normal, ModuleCatalog.Get(ModuleId.Tweaks).Normal);
        // CSS "circle" = farthest-corner: from (45%, 45%) of 1100 x 720 to the bottom-right corner.
        Assert.Equal(Math.Sqrt(605.0 * 605 + 396.0 * 396), ModuleCatalog.Get(ModuleId.Smart).Normal.Field!.RadiusFor(1100, 720), 6);
        Assert.Equal(Math.Sqrt(550.0 * 550 + 576.0 * 576), ModuleCatalog.Get(ModuleId.Installer).Normal.Field!.RadiusFor(1100, 720), 6);
    }

    [Fact]
    public void Tile_button_and_glow_colours_come_from_the_tabs_gradient()
    {
        foreach (var id in ModuleCatalog.Sidebar)
        {
            var p = ModuleCatalog.Get(id).Normal;
            var g = p.Field!;
            Assert.Equal(g.Stops[0].Color, p.Top);
            Assert.Equal(g.Stops[^1].Color, p.Deep);
            var hue = ModulePalette.ToHsl(p.Top).H;
            foreach (var c in new[] { p.Glow, p.Button1, p.Button2, p.Tile1, p.Tile2 })
            {
                var d = Math.Abs(ModulePalette.ToHsl(c).H - hue);
                Assert.True(Math.Min(d, 360 - d) < 3, $"{id}: {c} is off the hue of {p.Top}");
                Assert.True(ModulePalette.ToHsl(c).S >= 0.49, $"{id}: {c} is grey");
            }
        }
        Assert.Equal("#FF0000", ModulePalette.Hsl(0, 1, 0.5));
        Assert.Equal("#336699", ModulePalette.Hsl(ModulePalette.ToHsl("#336699").H, ModulePalette.ToHsl("#336699").S, ModulePalette.ToHsl("#336699").L));
    }

    [Fact]
    public void Space_lens_is_its_own_page_again()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.GoTo(ModuleId.Lens);
        Assert.Equal(ModuleId.Lens, shell.SelectedModuleId);
        Assert.IsType<SpaceLensViewModel>(shell.CurrentModule);
        Assert.Equal(ModuleId.Lens, shell.SidebarModuleId);
        Assert.Equal(ModuleId.Lens, shell.Modules.Single(m => m.IsSelected).Id);
        Assert.DoesNotContain(shell.GetModule(ModuleId.Clutter).Tabs, t => t.Key == "lens");

        // The sidebar command, a recommendation or a tray tile pointing at Space Lens lands in the same place.
        shell.GoTo(ModuleId.Smart);
        shell.SelectModuleCommand.Execute(ModuleId.Lens);
        Assert.Equal(ModuleId.Lens, shell.SelectedModuleId);
        shell.GoTo(ModuleId.Smart);
        shell.OpenRecommendationCommand.Execute(new Recommendation("x", "t", "d", ModuleId.Lens, null));
        Assert.Equal(ModuleId.Lens, shell.SelectedModuleId);
        Assert.Same(shell.CurrentModule, shell.GetModule(ModuleId.Lens));
    }

    [Fact]
    public void Tweaks_opens_from_my_tools_and_goes_back()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.GoTo(ModuleId.Tools);
        shell.GoTo(ModuleId.Tweaks);
        Assert.Equal(ModuleId.Tweaks, shell.SelectedModuleId);
        Assert.IsType<TweaksViewModel>(shell.CurrentModule);
        Assert.True(shell.IsTweaksOpen);
        Assert.Equal(ModuleId.Tools, shell.SidebarModuleId);
        Assert.Equal(ModuleId.Tools, shell.Modules.Single(m => m.IsSelected).Id);
        Assert.Equal(ModuleCatalog.Get(ModuleId.Tools).Normal.Top, shell.GradientFrom);

        shell.BackToToolsCommand.Execute(null);
        Assert.Equal(ModuleId.Tools, shell.SelectedModuleId);
        Assert.False(shell.IsTweaksOpen);
        Assert.Equal(ModuleId.Tools, shell.Modules.Single(m => m.IsSelected).Id);
    }

    [Fact]
    public void Selecting_a_module_plays_a_tock_and_switches_palette()
    {
        var (shell, sound, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.SelectModuleCommand.Execute(ModuleId.Cleanup);
        Assert.Equal(ModuleId.Cleanup, shell.SelectedModuleId);
        Assert.IsType<CleanupViewModel>(shell.CurrentModule);
        Assert.Equal("#1E7E3E", shell.GradientFrom);
        Assert.True(shell.Modules[1].IsSelected);
        Assert.False(shell.Modules[0].IsSelected);
        shell.SelectModuleCommand.Execute(ModuleId.Cleanup); // same module: nothing
        Assert.Equal([SoundEvent.Tock], sound.Played);
    }

    [Fact]
    public void Sound_switch_reaches_the_sound_service()
    {
        var (shell, sound, store, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.SoundEnabled = false;
        Assert.False(sound.IsEnabled);
        Assert.False(store.Current.SoundEnabled);
        shell.SelectModuleCommand.Execute(ModuleId.Tweaks);
        Assert.Empty(sound.Played);
        shell.SoundEnabled = true;
        Assert.Equal([SoundEvent.Toggle], sound.Played);
    }

    [Theory]
    [InlineData(ModuleId.Smart)]
    [InlineData(ModuleId.Cleanup)]
    [InlineData(ModuleId.Protection)]
    [InlineData(ModuleId.Performance)]
    [InlineData(ModuleId.Applications)]
    [InlineData(ModuleId.Clutter)]
    public async Task Every_flow_module_scans_and_runs_on_demo_data(ModuleId id)
    {
        var (shell, sound, _, _) = TestEnv.Shell(FakeClock.On(2026, 12, 7));
        shell.GoTo(id);
        var flow = shell.CurrentModule.Flow!;
        flow.PlayScanTicks = false;
        await flow.ScanCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Results, flow.State);
        Assert.NotEmpty(flow.Cards);
        Assert.NotNull(flow.Review);
        if (!flow.Review!.HasSelection) flow.Review.Categories[0].SetAll(true);
        await flow.RunCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Done, flow.State);
        Assert.Equal("Merry and clean!", flow.DoneTitle);
        Assert.NotEmpty(flow.DoneStats);
        Assert.Equal([SoundEvent.Scan, SoundEvent.Found, SoundEvent.Sweep, SoundEvent.Done], sound.Meaningful.SkipWhile(s => s == SoundEvent.Tock));
    }

    [Fact]
    public async Task Smart_care_from_tray_starts_a_scan_and_recommendations_load()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.GoTo(ModuleId.Tweaks);
        await shell.InitializeAsync();
        Assert.True(shell.RecommendationsCount > 0);
        await shell.Tray.SmartCareCommand.ExecuteAsync(null);
        Assert.Equal(ModuleId.Smart, shell.SelectedModuleId);
        Assert.Equal(FlowState.Results, shell.CurrentModule.Flow!.State);
        var smart = (SmartCareViewModel)shell.CurrentModule;
        Assert.InRange(smart.Recommendations.Count, 1, 5);
    }

    [Fact]
    public void Recommendation_opens_its_module_and_tab()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.OpenRecommendationCommand.Execute(new Recommendation("x", "t", "d", ModuleId.Performance, "maintenance"));
        Assert.Equal(ModuleId.Performance, shell.SelectedModuleId);
        Assert.Equal("maintenance", shell.CurrentModule.SelectedTab);
    }

    [Fact]
    public async Task Tray_keeps_sixty_samples()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        var tray = shell.Tray;
        using var cts = new CancellationTokenSource();
        int n = 0;
        var status = DemoServices.Create(new DemoTiming(0)).SystemStatus;
        await foreach (var m in status.WatchAsync(TimeSpan.FromSeconds(1), cts.Token))
        {
            tray.Apply(m);
            if (++n == 75) break;
        }
        Assert.Equal(60, tray.Cpu.History.Count);
        Assert.Equal(60, tray.Network.History.Count);
        Assert.Equal(60, tray.Network.SecondaryHistory.Count);
        Assert.True(tray.Battery.IsVisible);
        Assert.EndsWith("%", tray.Cpu.ValueText);
        Assert.Empty(tray.Notices); // demo bin 4.51 GB (< 5 GB), disk 79% used (< 90%)
    }

    [Fact]
    public async Task Tray_free_ram_reports()
    {
        var (shell, sound, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        await shell.Tray.FreeRamCommand.ExecuteAsync(null);
        Assert.StartsWith("Freed", shell.Tray.Message);
        Assert.Equal([SoundEvent.Sweep, SoundEvent.Done], sound.Played);
    }

    [Fact]
    public async Task Settings_undo_marks_entry_undone()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.OpenSettings();
        await shell.Settings.LoadAsync();
        var first = shell.Settings.History.First(h => h.CanUndo);
        await first.UndoCommand.ExecuteAsync(null);
        Assert.True(first.IsUndone);
        Assert.False(first.UndoCommand.CanExecute(null));
        Assert.StartsWith("Undone:", shell.Settings.Message);
    }

    [Fact]
    public async Task Space_lens_zooms_and_keeps_a_breadcrumb()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.GoTo(ModuleId.Lens);
        var lens = (SpaceLensViewModel)shell.GetModule(ModuleId.Lens);
        await lens.ActivateAsync();
        Assert.Equal(2, lens.Drives.Count);
        await lens.ScanCommand.ExecuteAsync(null);
        Assert.Equal(LensState.Map, lens.State);
        var root = lens.Root!;
        Assert.Equal(root.Children.Sum(c => c.SizeBytes), root.SizeBytes);
        Assert.Equal("Program Files (x86)", root.Children[0].Name); // largest first

        var users = root.Children.Single(c => c.Name == "Users");
        lens.ZoomInCommand.Execute(users);
        var alex = users.Children.Single(c => c.Name == DemoData.User);
        lens.ZoomInCommand.Execute(alex);
        Assert.Equal([root, users, alex], lens.Breadcrumb);
        Assert.Equal(1.0, alex.Children.Sum(c => c.FractionOfParent), 6);
        Assert.Equal(0, alex.Children[0].StartInParent);

        lens.ZoomOutCommand.Execute(null);
        Assert.Equal(users, lens.Current);
        lens.NavigateToCommand.Execute(root);
        Assert.Single(lens.Breadcrumb);
        Assert.False(lens.ZoomOutCommand.CanExecute(null));

        var winOld = root.Children.Single(c => c.Name == "Windows.old");
        var before = root.SizeBytes;
        winOld.IsSelected = true;
        Assert.Equal(winOld.SizeBytes, lens.SelectedBytes);
        await lens.RemoveSelectedCommand.ExecuteAsync(null); // opens confirm
        Assert.True(lens.IsConfirmingRemove);
        await lens.RemoveSelectedCommand.ExecuteAsync(null);
        Assert.Equal(before - winOld.SizeBytes, root.SizeBytes);
        Assert.DoesNotContain(winOld, root.Children);
        Assert.Empty(lens.SelectedItems);
    }

    [Fact]
    public async Task Clutter_tab_removes_to_recycle_bin()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.GoTo(ModuleId.Clutter, "duplicates");
        var clutter = (ClutterViewModel)shell.CurrentModule;
        await clutter.LoadTabAsync(ClutterTab.Duplicates);
        var review = clutter.TabReview!;
        var count = review.SelectedCount;
        Assert.True(count > 0);
        await review.RunCommand.ExecuteAsync(null);
        Assert.Equal(0, review.SelectedCount);
        Assert.StartsWith($"Moved {count} items", clutter.Message);
    }

    [Fact]
    public async Task Applications_uninstall_and_features_pending()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        var apps = (ApplicationsViewModel)shell.GetModule(ModuleId.Applications);
        await apps.Uninstaller.LoadAsync();
        var n = apps.Uninstaller.VisibleApps.Count;
        apps.Uninstaller.SearchText = "zoom";
        Assert.Single(apps.Uninstaller.VisibleApps);
        apps.Uninstaller.SelectedApp = apps.Uninstaller.VisibleApps[0];
        await Task.Yield();
        Assert.NotEmpty(apps.Uninstaller.Leftovers);
        await apps.Uninstaller.UninstallCommand.ExecuteAsync(null);
        apps.Uninstaller.SearchText = "";
        Assert.Equal(n - 1, apps.Uninstaller.VisibleApps.Count);

        await apps.Features.LoadAsync();
        apps.Features.Features.First(f => f.Model.Id == "wsl").IsEnabled = true;
        Assert.Equal(1, apps.Features.PendingCount);
        await apps.Features.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(0, apps.Features.PendingCount);
        Assert.True(apps.Features.RestartNeeded);
        // Installing new apps moved to the App Installer page (InstallerViewModelTests).
        Assert.DoesNotContain(apps.Tabs, t => t.Key == "install");
    }

    [Fact]
    public async Task Privacy_expert_items_need_expert_mode_and_confirmation()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        var prot = (ProtectionViewModel)shell.GetModule(ModuleId.Protection);
        await prot.Privacy.LoadAsync();
        Assert.DoesNotContain(prot.Privacy.Groups.SelectMany(g => g.Items), i => i.IsExpert);
        shell.ExpertMode = true;
        var uac = prot.Privacy.Groups.SelectMany(g => g.Items).Single(i => i.Model.Id == "uac-off");
        uac.IsSelected = true;
        await prot.Privacy.ApplyCommand.ExecuteAsync(null);
        Assert.True(prot.Privacy.NeedsExpertConfirm);
        await prot.Privacy.ApplyCommand.ExecuteAsync(null);
        Assert.True(uac.IsProtected);
    }

    [Fact]
    public async Task Demo_runs_with_real_delays_and_reports_progress()
    {
        TestEnv.NoSyncContext();
        var sound = new RecordingSound();
        var services = DemoServices.Create(new DemoTiming(0.05), FakeClock.On(2026, 11, 2), new InMemorySettingsStore(new AppSettings(OnboardingSeen: true)), sound);
        var shell = new ShellViewModel(services, isDemo: true);
        shell.GoTo(ModuleId.Cleanup);
        var flow = shell.CurrentModule.Flow!;
        var progress = new List<double>();
        flow.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(flow.Progress)) lock (progress) progress.Add(flow.Progress); };
        await flow.ScanCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Results, flow.State);
        Assert.True(progress.Count > 10);
        Assert.Contains(SoundEvent.Tick, sound.Played);
        await flow.RunCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Done, flow.State);
        Assert.All(flow.Cards, c => Assert.True(c.IsDone));
    }

    [Fact]
    public void Format_matches_the_mockup()
    {
        Assert.Equal("4.21 GB", Format.Bytes(4_210_000_000));
        Assert.Equal("640 MB", Format.Bytes(640_000_000));
        Assert.Equal("12 KB", Format.Bytes(12_000));
        Assert.Equal("1,204", Format.Num(1204));
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("3 days ago", Format.Ago(now.AddDays(-3), now));
        Assert.Equal("1 hour ago", Format.Ago(now.AddHours(-1), now));
        Assert.Equal(20, Format.MiddleTrim(@"C:\Users\Alex\AppData\Local\Temp\very\long\path\file.tmp", 20).Length);
    }

    [Fact]
    public void Json_settings_round_trip_and_survive_corruption()
    {
        var dir = Path.Combine(Path.GetTempPath(), "spruce-tests-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var store = new JsonFileSettingsStore(path);
            Assert.Equal(new AppSettings(), store.Load());
            store.Save(new AppSettings(HolidayMode.Off, SnowEnabled: false, ExpertMode: true));
            Assert.Equal(new AppSettings(HolidayMode.Off, SnowEnabled: false, ExpertMode: true), store.Load());
            File.WriteAllText(path, "{ not json");
            Assert.Equal(new AppSettings(), store.Load());
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
