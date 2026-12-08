using Spruce.Client.Helper;
using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>Store-app steps and per-user tweaks run in the client as the user (the helper refuses them); split tweaks
/// run on both sides; everything is journaled and undone from one history entry.</summary>
public class LocalTweakTests
{
    private const string Clipchamp = "apps.remove.clipchamp-clipchamp";
    private const string CopilotAppx = "Microsoft.Copilot";
    private const string AppxRefusalFromHelper = "Couldn't read the current state: " + TweakRouting.HelperAppxRefusal;

    private static TweakDefinition Def(string id) => TestEnv.Catalog.Tweaks.Single(t => t.Id == id);

    /// <summary>Answers createRestorePoint (counted) and whatever <paramref name="more"/> handles.</summary>
    private static void Helper(TestEnv env, Func<HelperRequest, HelperResult?>? more = null) =>
        env.Helper.Handle = (r, _) =>
        {
            if (r is CreateRestorePointRequest) return Task.FromResult<HelperResult>(new RestorePointResult(true, false, env.Sys.Clock.GetUtcNow()));
            return more?.Invoke(r) is { } res ? Task.FromResult(res) : throw new HelperException(IpcErrorCode.Unsupported, "no");
        };

    // ---- routing ----

    [Fact]
    public void Every_store_app_step_runs_as_the_user()
    {
        var appx = TestEnv.Catalog.Tweaks.Where(t => t.Steps.Any(s => s is AppxStep)).ToList();
        Assert.Equal(38, appx.Count);
        Assert.All(appx, t => Assert.NotEqual(TweakRoute.Helper, TweakRouting.Route(t)));
        Assert.Equal(TweakRoute.Split, TweakRouting.Route(Def("privacy.copilot")));
        Assert.Equal(TweakRoute.Split, TweakRouting.Route(Def("privacy.windows-ai")));
        Assert.Equal(TweakRoute.Local, TweakRouting.Route(Def(Clipchamp)));
        Assert.Equal(TweakRoute.Local, TweakRouting.Route(Def("apps.cortana-remove"))); // needsAdmin, but only a Store app

        var userPart = TweakRouting.UserPart(Def("privacy.windows-ai"));
        Assert.Equal("privacy.windows-ai", userPart.Id);
        Assert.Equal(2, userPart.Steps.Count);
        Assert.All(userPart.Steps, s => Assert.IsType<AppxStep>(s));
        Assert.Same(Def(Clipchamp), TweakRouting.UserPart(Def(Clipchamp)));
    }

    [Fact]
    public void No_admin_tweaks_on_the_users_own_account_run_here_and_machine_wide_ones_in_the_helper()
    {
        Assert.Equal(TweakRoute.Local, TweakRouting.Route(Def("sound.windows-sounds-off")));  // HKCU + a command
        Assert.Equal(TweakRoute.Local, TweakRouting.Route(Def("apps.onedrive-remove")));      // winget, per user
        Assert.Equal(TweakRoute.Local, TweakRouting.Route(Def("taskbar.align-left")));
        Assert.Equal(TweakRoute.Local, TweakRouting.Route(Def("performance.visual-effects"))); // moderate, HKCU only
        Assert.All(TestEnv.Catalog.Tweaks.Where(t => t.NeedsAdmin && !t.Steps.Any(s => s is AppxStep)),
            t => Assert.Equal(TweakRoute.Helper, TweakRouting.Route(t)));
        // A needsAdmin:false tweak that also touches the machine stays with the helper (which then decides).
        var mixed = Def("taskbar.align-left") with { Steps = [.. Def("taskbar.align-left").Steps, new ServiceStep("Foo", ServiceStartup.Disabled)] };
        Assert.Equal(TweakRoute.Helper, TweakRouting.Route(mixed));
    }

    [Theory]
    [InlineData(AppxRefusalFromHelper, true)]
    [InlineData(AppxRefusalFromHelper + "; " + AppxRefusalFromHelper, true)]
    [InlineData("Access is denied.; " + AppxRefusalFromHelper, false)]
    [InlineData("Access is denied.", false)]
    [InlineData(null, false)]
    public void Only_the_helpers_store_app_refusal_counts_as_the_helper_part_done(string? error, bool expected) =>
        Assert.Equal(expected, TweakRouting.OnlyAppxRefused(error));

    [Fact]
    public void The_helper_still_refuses_store_apps_with_the_words_the_client_looks_for()
    {
        var src = FindSource();
        var guards = File.ReadAllText(Path.Combine(src, "Spruce.Helper", "HelperGuards.cs"));
        Assert.Contains("\"" + TweakRouting.HelperAppxRefusal + "\"", guards);
        Assert.Contains("\"Couldn't read the current state: \"", File.ReadAllText(Path.Combine(src, "Spruce.Core", "Engine", "TweakEngine.cs")));

        static string FindSource()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "Spruce.Helper", "HelperGuards.cs"))) return d.FullName;
            throw new DirectoryNotFoundException("src folder not found above the test output.");
        }
    }

    // ---- built-in Store apps ----

    [Fact]
    public async Task Removing_a_built_in_app_runs_here_journaled_and_undo_reinstalls_it()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add("Clipchamp.Clipchamp");
        Helper(env);
        var apps = new ClientAppsService(env.Rt);

        var r = await apps.RemoveBuiltInAsync([Clipchamp], null, default);

        Assert.Equal(1, r.Succeeded);
        Assert.Equal(0, r.Failed);
        Assert.Equal([("Clipchamp.Clipchamp", false)], env.Sys.Appx.Removals);          // never deprovisioned
        Assert.DoesNotContain(env.Sys.Appx.ListInstalled(), p => p.Name == "Clipchamp.Clipchamp");
        Assert.Empty(env.Helper.Requests.OfType<ApplyTweaksRequest>());
        Assert.Empty(env.Helper.Requests.OfType<RemoveAppxRequest>());
        env.Helper.Single<CreateRestorePointRequest>();                                  // a standard user can't make one
        Assert.Contains("your account", r.Message);
        Assert.StartsWith("lrun:", r.HistoryEntryId);
        var rec = env.Rt.History.Find(r.HistoryEntryId!)!;
        Assert.Equal(UndoKind.LocalRun, rec.UndoKind);
        Assert.NotNull(env.Rt.LocalTweaks.Journal.GetRun(rec.UndoArg!));

        var states = await env.Rt.Tweaks.DetectAsync([Clipchamp], default);
        Assert.Equal(TweakStatus.On, states[Clipchamp]);
        Assert.Empty(env.Helper.Requests.OfType<DetectTweaksRequest>());

        await new ClientHistoryService(env.Rt).UndoAsync(r.HistoryEntryId!, default);
        Assert.Contains(env.Sys.Appx.ListInstalled(), p => p.Name == "Clipchamp.Clipchamp");
        Assert.True(env.Rt.History.Find(r.HistoryEntryId!)!.Undone);
        Assert.Empty(env.Helper.Requests.OfType<UndoRunRequest>());
    }

    [Fact]
    public async Task Not_elevated_removal_says_it_was_for_this_account_only()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add("Clipchamp.Clipchamp");
        env.Sys.Info.IsElevated = false;
        Helper(env);

        var r = await new ClientAppsService(env.Rt).RemoveBuiltInAsync([Clipchamp], null, default);

        Assert.Contains("your account only", r.Message);
        Assert.Contains("administrator", r.Message);
        Assert.All(env.Sys.Appx.Removals, x => Assert.False(x.Deprovision));
    }

    [Fact]
    public async Task No_restore_point_means_nothing_is_removed()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add("Clipchamp.Clipchamp");
        env.Helper.Handle = (_, _) => throw new HelperException(IpcErrorCode.RestorePointFailed, "System Protection is off.");

        await Assert.ThrowsAsync<RestorePointFailedException>(() => new ClientAppsService(env.Rt).RemoveBuiltInAsync([Clipchamp], null, default));

        Assert.Contains(env.Sys.Appx.ListInstalled(), p => p.Name == "Clipchamp.Clipchamp");
        Assert.Empty(env.Rt.History.All());

        await using var down = new TestEnv();
        down.Sys.Appx.Add("Clipchamp.Clipchamp");
        down.Helper.Down = true;
        await Assert.ThrowsAsync<HelperUnavailableException>(() => new ClientAppsService(down.Rt).RemoveBuiltInAsync([Clipchamp], null, default));
        Assert.Contains(down.Sys.Appx.ListInstalled(), p => p.Name == "Clipchamp.Clipchamp");
    }

    [Fact]
    public async Task Reinstall_runs_here_without_the_helper()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add("Clipchamp.Clipchamp");
        env.Sys.Appx.Remove("Clipchamp.Clipchamp", false);
        env.Helper.Down = true;

        var r = await new ClientAppsService(env.Rt).ReinstallBuiltInAsync(Clipchamp, default);

        Assert.Equal(1, r.Succeeded);
        Assert.Contains(env.Sys.Appx.ListInstalled(), p => p.Name == "Clipchamp.Clipchamp");

        env.Sys.Appx.Remove("Clipchamp.Clipchamp", false);
        env.Sys.Appx.StoreReachable = false;
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => new ClientAppsService(env.Rt).ReinstallBuiltInAsync(Clipchamp, default));
        Assert.Contains("Microsoft Store", e.Message);
    }

    // ---- split tweaks ----

    [Fact]
    public async Task Split_tweak_runs_the_helper_part_then_the_store_app_here_and_undoes_both()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add(CopilotAppx);
        Helper(env, r => r switch
        {
            ApplyTweaksRequest => new RunResult("h-run-1", [new TweakOutcome("privacy.copilot", false, AppxRefusalFromHelper)], RestartKind.Explorer, true),
            UndoRunRequest u => new UndoResult(u.RunId, 4, 0, []),
            _ => null,
        });

        var r = await new ClientProtectionService(env.Rt).ApplyPrivacyAsync(["privacy.copilot"], null, default);

        Assert.Equal(1, r.Succeeded);
        Assert.Equal(0, r.Failed);
        Assert.True(r.RestartNeeded);
        Assert.Equal(["privacy.copilot"], env.Helper.Single<ApplyTweaksRequest>().Changes.Select(c => c.Id));
        Assert.DoesNotContain(env.Sys.Appx.ListInstalled(), p => p.Name == CopilotAppx);
        // Only the Store app ran here: the machine-wide policy is the helper's.
        Assert.Null(env.Sys.Registry.GetValue(RegHive.HKLM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot"));

        Assert.Equal("run:h-run-1", r.HistoryEntryId);
        var rec = env.Rt.History.Find("run:h-run-1")!;
        Assert.Equal(UndoKind.SplitRun, rec.UndoKind);
        var (helperRun, localRun) = SplitRun.Parse(rec.UndoArg!);
        Assert.Equal("h-run-1", helperRun);
        Assert.Contains(env.Rt.LocalTweaks.Journal.GetRun(localRun)!.Entries, e => e.TweakId == "privacy.copilot");

        // Listed once (the helper's run is this entry), undone on both sides.
        var history = new ClientHistoryService(env.Rt);
        var merged = ClientHistoryService.Merge(env.Rt.History.All(), [new RunSummary("h-run-1", DateTimeOffset.UtcNow, "Tweaks", 4, false)]);
        Assert.Single(merged);
        await history.UndoAsync("run:h-run-1", default);
        Assert.Contains(env.Sys.Appx.ListInstalled(), p => p.Name == CopilotAppx);
        Assert.Equal("h-run-1", env.Helper.Single<UndoRunRequest>().RunId);
        Assert.True(env.Rt.History.Find("run:h-run-1")!.Undone);
    }

    [Fact]
    public async Task Split_tweak_whose_helper_part_failed_leaves_the_store_app_alone()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add(CopilotAppx);
        Helper(env, r => r is ApplyTweaksRequest
            ? new RunResult("", [new TweakOutcome("privacy.copilot", false, "Only an administrator can change this.")], RestartKind.None, false)
            : null);

        var r = await new ClientProtectionService(env.Rt).ApplyPrivacyAsync(["privacy.copilot"], null, default);

        Assert.Equal(0, r.Succeeded);
        Assert.Equal(1, r.Failed);
        Assert.Contains(env.Sys.Appx.ListInstalled(), p => p.Name == CopilotAppx);
        Assert.Empty(env.Sys.Appx.Removals);
        Assert.Null(r.HistoryEntryId);
    }

    [Fact]
    public async Task Split_tweak_is_read_whole_here()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add(CopilotAppx);
        Helper(env, r => r is DetectTweaksRequest d ? new TweakStatesResult(d.TweakIds.Select(id => new TweakState(id, TweakStatus.On, null)).ToList()) : null);
        var helperOnly = TestEnv.Catalog.Tweaks.First(t => t.Module == Module.Protection && TweakRouting.Route(t) == TweakRoute.Helper).Id;

        var states = await env.Rt.Tweaks.DetectAsync(["privacy.copilot", helperOnly], default);

        Assert.Equal([helperOnly], env.Helper.Single<DetectTweaksRequest>().TweakIds);
        Assert.Equal(TweakStatus.On, states[helperOnly]);
        Assert.Equal(TweakStatus.Off, states["privacy.copilot"]);   // nothing set, the app still there
    }

    [Fact]
    public async Task Without_the_helper_its_tweaks_are_read_here_and_changing_them_needs_it()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        var helperOnly = TestEnv.Catalog.Tweaks.First(t => TweakRouting.Route(t) == TweakRoute.Helper && t.Risk != Risk.Expert
            && t.Steps.Count > 0 && t.Steps.All(x => x is RegistryStep { OffDelete: true })).Id;

        var states = await env.Rt.Tweaks.DetectAsync(["taskbar.align-left", helperOnly], default);

        Assert.Equal(TweakStatus.Off, states[helperOnly]);          // read here: nothing set yet
        Assert.True(states.ContainsKey("taskbar.align-left"));
        await Assert.ThrowsAnyAsync<Spruce.Presentation.Services.HelperNeededException>(() =>
            env.Rt.Tweaks.ApplyAsync([(helperOnly, true)], M.ModuleId.Tweaks, "t", "d", null, default));
    }

    [Fact]
    public async Task Offline_connection_fails_at_once_with_its_sentence()
    {
        await using var offline = new OfflineHelperConnection("This needs the helper.");
        var e = await Assert.ThrowsAsync<HelperUnavailableException>(() => offline.HelloAsync(default));
        Assert.Equal("This needs the helper.", e.Message);
        await Assert.ThrowsAsync<HelperUnavailableException>(() => offline.CallAsync((c, t) => c.ListRunsAsync(t), default));
    }

    [Fact]
    public async Task Expert_tweak_is_refused_before_either_side_starts()
    {
        await using var env = new TestEnv();
        env.Sys.Appx.Add(CopilotAppx);
        Helper(env);

        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            env.Rt.Tweaks.ApplyAsync([("privacy.windows-ai", true)], M.ModuleId.Protection, "t", "d", null, default));

        Assert.Contains("Expert mode is off", e.Message);
        Assert.Empty(env.Helper.Requests);
        Assert.Empty(env.Sys.Appx.Removals);
    }

    // ---- per-user tweaks ----

    [Fact]
    public async Task Per_user_registry_tweak_runs_here_even_with_the_helper_down_and_undoes()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        var res = await new ClientTweakService(env.Rt).ApplyAsync([new M.TweakChange("taskbar.align-left", true)], null, default);

        Assert.Equal(1, res.Applied);
        Assert.True(res.RestartNeeded);                                              // Explorer
        Assert.Equal(0u, env.Sys.Registry.GetValue(RegHive.HKCU, Key, "TaskbarAl")!.Data);
        var rec = env.Rt.History.Find(res.HistoryEntryId!)!;
        Assert.Equal(UndoKind.LocalRun, rec.UndoKind);

        await new ClientHistoryService(env.Rt).UndoAsync(rec.Id, default);
        Assert.Null(env.Sys.Registry.GetValue(RegHive.HKCU, Key, "TaskbarAl"));
        Assert.Equal(0, env.Helper.Connects);
    }

    [Fact]
    public async Task Per_user_command_tweak_runs_its_program_here_not_in_the_helper()
    {
        await using var env = new TestEnv();
        Helper(env);
        var cmd = Def("sound.windows-sounds-off").Steps.OfType<CommandStep>().Single();
        env.Sys.Processes.Handler = (_, args) => args.SequenceEqual(cmd.DetectArgs!) ? new ProcessResult(1, "", "") : new ProcessResult(0, "", "");

        var res = await new ClientTweakService(env.Rt).ApplyAsync([new M.TweakChange("sound.windows-sounds-off", true)], null, default);

        Assert.Equal(1, res.Applied);
        Assert.Contains(env.Sys.Processes.Calls, c => c.Args.SequenceEqual(cmd.Args));
        Assert.Empty(env.Helper.Requests.OfType<ApplyTweaksRequest>());
        env.Helper.Single<CreateRestorePointRequest>();                         // commands get a restore point first
    }

    [Fact]
    public async Task Mixed_batch_sends_only_machine_wide_tweaks_to_the_helper()
    {
        await using var env = new TestEnv();
        var machine = env.Rt.Catalog.Toggles(Module.Tweaks).First(t => TweakRouting.Route(t) == TweakRoute.Helper && t.Risk == Risk.Safe).Id;
        Helper(env, r => r is ApplyTweaksRequest a ? new RunResult("h-2", a.Changes.Select(c => new TweakOutcome(c.Id, true, null)).ToList(), RestartKind.None, false) : null);

        var res = await new ClientTweakService(env.Rt).ApplyAsync(
            [new M.TweakChange(machine, true), new M.TweakChange("taskbar.align-left", true)], null, default);

        Assert.Equal(2, res.Applied);
        Assert.Equal([machine], env.Helper.Single<ApplyTweaksRequest>().Changes.Select(c => c.Id));
        var rec = env.Rt.History.Find(res.HistoryEntryId!)!;
        Assert.Equal(UndoKind.SplitRun, rec.UndoKind);
        Assert.Equal("run:h-2", rec.Id);
    }

    [Fact]
    public async Task Helper_down_changes_nothing_in_a_mixed_batch()
    {
        await using var env = new TestEnv();
        env.Helper.Down = true;
        var machine = env.Rt.Catalog.Toggles(Module.Tweaks).First(t => TweakRouting.Route(t) == TweakRoute.Helper).Id;

        await Assert.ThrowsAsync<HelperUnavailableException>(() => new ClientTweakService(env.Rt).ApplyAsync(
            [new M.TweakChange(machine, true), new M.TweakChange("taskbar.align-left", true)], null, default));

        Assert.Null(env.Sys.Registry.GetValue(RegHive.HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl"));
        Assert.Empty(env.Rt.History.All());
    }

#if DEBUG
    [Theory]
    [InlineData("1", true)]
    [InlineData(" 1 ", true)]
    [InlineData("0", false)]
    [InlineData("true", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Dev_helper_switch_needs_exactly_1(string? value, bool expected)
    {
        Assert.Equal("SPRUCE_DEV_HELPER", DevHelper.EnvironmentVariable);
        Assert.Equal(expected, DevHelper.IsRequested(value));
    }
#endif
}
