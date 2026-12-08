using Spruce.Client.Helper;
using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Core.Catalog;
using Spruce.Ipc;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

public class TweakHistoryTests
{
    [Fact]
    public async Task Tweaks_list_hides_not_applicable_and_applies_as_one_undoable_run()
    {
        await using var env = new TestEnv();
        // Machine-wide tweaks: the helper reads and changes them (per-user ones run in-process, see LocalTweakTests).
        var ids = env.Rt.Catalog.Toggles(Module.Tweaks).Where(t => TweakRouting.Route(t) == TweakRoute.Helper).Select(t => t.Id).ToList();
        Assert.True(ids.Count >= 3);
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            DetectTweaksRequest d => new TweakStatesResult(d.TweakIds.Select((id, i) =>
                new TweakState(id, i == 0 ? TweakStatus.On : i == 1 ? TweakStatus.NotApplicable : TweakStatus.Off, null)).ToList()),
            ApplyTweaksRequest a => new RunResult("run-7", [new TweakOutcome(a.Changes[0].Id, true, null), new TweakOutcome(a.Changes[1].Id, false, "blocked")],
                RestartKind.Explorer, true),
            ListRunsRequest => new RunListResult([new RunSummary("run-7", DateTimeOffset.UtcNow, "Tweaks", 2, false)]),
            UndoRunRequest u => new UndoResult(u.RunId, 2, 0, []),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });

        var svc = new ClientTweakService(env.Rt);
        var list = await svc.GetTweaksAsync(default);
        Assert.True(list.Single(t => t.Id == ids[0]).IsOn);
        Assert.DoesNotContain(list, t => t.Id == ids[1]);
        Assert.False(list.Single(t => t.Id == ids[2]).IsOn);

        env.Settings.Save(env.Settings.Load() with { ExpertMode = true });
        var res = await svc.ApplyAsync([new M.TweakChange(ids[0], false), new M.TweakChange(ids[2], true)], null, default);
        var req = env.Helper.Single<ApplyTweaksRequest>();
        Assert.True(req.ExpertMode);
        Assert.Equal(1, res.Applied);
        Assert.Equal(1, res.Failed);
        Assert.Equal([ids[2]], res.FailedIds);
        Assert.True(res.RestartNeeded);
        Assert.Equal("run:run-7", res.HistoryEntryId);

        var history = new ClientHistoryService(env.Rt);
        var entries = await history.GetEntriesAsync(default);
        var entry = Assert.Single(entries);
        Assert.True(entry.CanUndo);

        var changed = 0;
        history.Changed += (_, _) => changed++;
        await history.UndoAsync("run:run-7", default);
        Assert.Equal("run-7", env.Helper.Single<UndoRunRequest>().RunId);
        Assert.True(env.Rt.History.Find("run:run-7")!.Undone);
        Assert.True(changed > 0);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => history.UndoAsync("run:run-7", default));
    }

    [Fact]
    public async Task Undo_with_failures_reports_them()
    {
        await using var env = new TestEnv();
        env.Helper.Handle = (r, _) => Task.FromResult<HelperResult>(r switch
        {
            UndoRunRequest u => new UndoResult(u.RunId, 1, 0, [new TweakOutcome("x", false, "nope")]),
            _ => throw new HelperException(IpcErrorCode.Unsupported, "no"),
        });
        env.Rt.Record(M.ModuleId.Tweaks, "t", "d", UndoKind.JournalRun, "r1", "run:r1");
        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => new ClientHistoryService(env.Rt).UndoAsync("run:r1", default));
        Assert.Contains("Put back 1 change", e.Message);
        Assert.Contains("nope", e.Message);
        Assert.Contains("System Restore", e.Message);
        // A plain sentence the UI shows as it is, not the generic "something went wrong".
        Assert.Equal(e.Message, Spruce.Presentation.Infrastructure.UserMessages.Describe(e));
    }

    [Fact]
    public async Task Startup_undo_puts_the_item_back()
    {
        await using var env = new TestEnv();
        env.Sys.Startup.Items.Add(new Core.Abstractions.StartupItem("run:hkcu:Foo", "Foo", "Foo Inc", @"C:\foo.exe", Core.Abstractions.StartupSource.RunKeyUser, true, null));
        var perf = new ClientPerformanceService(env.Rt);
        await perf.SetStartupEnabledAsync("run:hkcu:Foo", false, default);
        Assert.False(env.Sys.Startup.Items.Single().Enabled);

        var history = new ClientHistoryService(env.Rt);
        var entry = Assert.Single(env.Rt.History.All());
        await history.UndoAsync(entry.Id, default);
        Assert.True(env.Sys.Startup.Items.Single().Enabled);
    }

    [Fact]
    public void Merge_applies_journal_undone_state_and_adds_unknown_runs()
    {
        var t = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var local = new List<LocalHistoryRecord>
        {
            new("run:a", t, M.ModuleId.Tweaks, "A", "", UndoKind.JournalRun, "a", false),
            new("x", t.AddHours(1), M.ModuleId.Cleanup, "X", "", UndoKind.None, null, false),
        };
        var runs = new List<Ipc.RunSummary> { new("a", t, "Tweaks", 1, true), new("b", t.AddHours(2), "Privacy", 3, false) };

        var merged = ClientHistoryService.Merge(local, runs);

        Assert.Equal(["run:b", "x", "run:a"], merged.Select(e => e.Id));
        Assert.True(merged.Single(e => e.Id == "run:a").Undone);
        Assert.False(merged.Single(e => e.Id == "x").CanUndo);
        Assert.Contains("3 changes", merged[0].Title);
    }

    [Fact]
    public void Tweak_infos_treat_partial_as_off()
    {
        var def = TestEnv.Catalog.Tweaks.First(t => t.Module == Module.Tweaks);
        var infos = ClientTweakService.ToInfos([def], new Dictionary<string, TweakStatus> { [def.Id] = TweakStatus.Partial });
        Assert.False(Assert.Single(infos).IsOn);
    }

    [Fact]
    public void Tweak_infos_suggest_the_gentle_and_balanced_preset_tweaks()
    {
        var tweaks = TestEnv.Catalog.Tweaks.Where(t => t.Module == Module.Tweaks).ToList();
        var infos = ClientTweakService.ToInfos(tweaks, new Dictionary<string, TweakStatus>());
        var suggested = infos.Where(i => i.Recommended == true).Select(i => i.Id).ToHashSet();
        Assert.NotEmpty(suggested);
        Assert.All(tweaks.Where(t => suggested.Contains(t.Id)), t => Assert.Contains(t.Presets, p => p is "gentle" or "balanced"));
        Assert.DoesNotContain(infos, i => i.Recommended == false);
        Assert.DoesNotContain(tweaks.Where(t => t.Risk == Risk.Expert), t => suggested.Contains(t.Id));
    }
}
