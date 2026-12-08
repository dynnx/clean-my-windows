using System.Text;
using Spruce.Core.Abstractions;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;

namespace Spruce.Core.Tests;

/// <summary>docs/POLISH_PLAN.md phase 5, journal: records are appended (not the whole file rewritten), a torn last line
/// never swallows the next record, lookups go through an index that matches a walk over every run, and old runs are
/// pruned by <see cref="JournalRetention"/>.</summary>
public sealed class Phase5JournalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static RegistryValueState Val(string name, uint? value, RegHive hive = RegHive.HKCU) =>
        new(hive, @"Software\Test", name, value is { } v ? new RegValueData(RegValueKind.DWord, Number: v) : null, null);

    private string FileOf(string runId) => Path.Combine(_dir, $"run-{runId}.jsonl");

    // ── append ──

    [Fact]
    public void Records_are_appended_and_earlier_bytes_never_change()
    {
        var j = new UndoJournal(_dir, _clock);
        var run = j.BeginRun("t");
        var before = File.ReadAllBytes(FileOf(run));
        for (var i = 0; i < 20; i++)
        {
            var id = j.AppendStep(run, "t", "T", i, true, Val("X" + i, null), "Set X");
            j.AppendResult(run, id, true, null, Val("X" + i, 1));
            var now = File.ReadAllBytes(FileOf(run));
            Assert.True(now.Length > before.Length);
            Assert.Equal(before, now[..before.Length]);   // only added to
            before = now;
        }
        j.EndRun(run);
        Assert.Empty(Directory.EnumerateFiles(_dir, "*.tmp"));
        var lines = File.ReadAllLines(FileOf(run));
        Assert.Equal(1 + 40 + 1, lines.Length);
        Assert.Contains("\"type\":\"end\"", lines[^1]);
        Assert.Equal(20, new UndoJournal(_dir, _clock).GetRun(run)!.Entries.Count(e => e.Ok == true));
    }

    [Fact]
    public void Entry_ids_keep_counting_after_a_reload()
    {
        var j = new UndoJournal(_dir, _clock);
        var run = j.BeginRun("t");
        Assert.Equal(1, j.AppendStep(run, "t", "T", 0, true, Val("A", null), "a"));
        Assert.Equal(2, j.AppendStep(run, "t", "T", 1, true, Val("B", null), "b"));
        j.Reload();
        Assert.Equal(3, j.AppendStep(run, "t", "T", 2, true, Val("C", null), "c"));
        Assert.Equal([1, 2, 3], j.GetRun(run)!.Entries.Select(e => e.EntryId));
    }

    // ── torn last line ──

    [Fact]
    public void A_torn_last_line_is_skipped_and_the_next_record_starts_on_its_own_line()
    {
        var j = new UndoJournal(_dir, _clock);
        var run = j.BeginRun("t");
        var first = j.AppendStep(run, "t", "T", 0, true, Val("A", null), "a");
        // Power cut part-way through writing the result line.
        File.AppendAllText(FileOf(run), """{"type":"result","entryId":1,"ok":tr""", new UTF8Encoding(false));

        var after = new UndoJournal(_dir, _clock);
        var e = Assert.Single(after.GetRun(run)!.Entries);
        Assert.Null(e.Ok);                       // the torn result was skipped, not half-read
        var second = after.AppendStep(run, "t", "T", 1, true, Val("B", null), "b");
        after.AppendResult(run, second, true, null, Val("B", 1));

        var again = new UndoJournal(_dir, _clock).GetRun(run)!;
        Assert.Equal([first, second], again.Entries.Select(x => x.EntryId));
        Assert.True(again.Entries[1].Ok);        // the record after the torn line was not glued to it
        Assert.Contains(File.ReadAllLines(FileOf(run)), l => l.StartsWith("""{"type":"step","entryId":2""", StringComparison.Ordinal));
    }

    [Fact]
    public void A_whole_record_missing_only_its_line_break_is_kept_and_the_next_one_still_reads()
    {
        var j = new UndoJournal(_dir, _clock);
        var run = j.BeginRun("t");
        var text = File.ReadAllText(FileOf(run));
        File.WriteAllText(FileOf(run), text.TrimEnd('\n'));   // the header's line break never reached the disk

        var after = new UndoJournal(_dir, _clock);
        Assert.NotNull(after.GetRun(run));
        after.AppendStep(run, "t", "T", 0, true, Val("A", null), "a");
        Assert.Single(new UndoJournal(_dir, _clock).GetRun(run)!.Entries);
    }

    [Fact]
    public void Zero_bytes_left_by_a_crash_are_skipped()
    {
        var j = new UndoJournal(_dir, _clock);
        var run = j.BeginRun("t");
        j.AppendStep(run, "t", "T", 0, true, Val("A", null), "a");
        File.AppendAllText(FileOf(run), "\0\0\0\0\0\0\0\0");    // NTFS can leave a grown file's tail unwritten

        var after = new UndoJournal(_dir, _clock);
        after.AppendStep(run, "t", "T", 1, true, Val("B", null), "b");
        Assert.Equal(2, new UndoJournal(_dir, _clock).GetRun(run)!.Entries.Count);
    }

    [Fact]
    public void Records_from_two_journals_on_one_folder_are_both_kept()
    {
        var a = new UndoJournal(_dir, _clock);
        var run = a.BeginRun("t");
        a.AppendStep(run, "t", "T", 0, true, Val("A", null), "a");
        var b = new UndoJournal(_dir, _clock);
        b.MarkUndone(run, 1, true, null);
        a.AppendStep(run, "t", "T", 1, true, Val("B", null), "b");   // a full rewrite would have dropped b's record

        var r = new UndoJournal(_dir, _clock).GetRun(run)!;
        Assert.True(r.Entries[0].Undone);
        Assert.Equal(2, r.Entries.Count);
    }

    // ── index ──

    [Fact]
    public void Lookups_see_records_added_after_they_were_first_asked()
    {
        var j = new UndoJournal(_dir, _clock);
        static bool IsOn(StepState s) => s is RegistryValueState { Value.Number: 1 };

        Assert.Null(j.FindPriorForTurningOff("a", 0, IsOn));
        var r1 = j.BeginRun("on");
        var e1 = j.AppendStep(r1, "a", "A", 0, true, Val("X", 0), "on");
        j.AppendResult(r1, e1, true, null, Val("X", 1));
        j.EndRun(r1);
        Assert.Equal(Val("X", 0), j.FindPriorForTurningOff("a", 0, IsOn));
        Assert.True(j.SpruceChanged(Val("X", 1)));
        Assert.Equal("A", j.HeldByOtherTweak("b", Val("X", 1)));

        j.MarkUndone(r1, e1, true, null);   // the cached run must not hide this
        Assert.Null(j.FindPriorForTurningOff("a", 0, IsOn));
        Assert.False(j.SpruceChanged(Val("X", 1)));
        Assert.Null(j.HeldByOtherTweak("b", Val("X", 1)));
    }

    [Fact]
    public void Interrupted_state_follows_the_run_ending_with_the_cache_in_place()
    {
        var j = new UndoJournal(_dir, _clock);
        var run = j.BeginRun("t");
        Assert.False(j.GetRun(run)!.Interrupted);
        j.EndRun(run, interrupted: true);
        Assert.True(j.GetRun(run)!.Interrupted);
        Assert.True(j.ListRuns().Single().Interrupted);
    }

    /// <summary>The indexed lookups give exactly what the old walk over every run gave, over a random history of
    /// overlapping tweaks, targets, owners, failures, undos and reloads.</summary>
    [Fact]
    public void Indexed_lookups_match_a_walk_over_every_run()
    {
        var rng = new Random(5);
        var j = new UndoJournal(_dir, _clock);
        string[] tweaks = ["a", "b", "c"];
        string[] owners = ["S-1-5-21-1", "S-1-5-21-2"];
        static bool IsOn(StepState s) => s is RegistryValueState { Value.Number: 1 };
        for (var r = 0; r < 40; r++)
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            var owner = owners[rng.Next(2)];
            var run = j.BeginRun("r" + r, owner);
            for (var s = 0; s < rng.Next(1, 6); s++)
            {
                var tweak = tweaks[rng.Next(3)];
                var name = "V" + rng.Next(3);
                var hive = rng.Next(2) == 0 ? RegHive.HKCU : RegHive.HKLM;
                var turnOn = rng.Next(3) > 0;
                var prior = Val(name, (uint)rng.Next(2), hive);
                var id = j.AppendStep(run, tweak, tweak.ToUpperInvariant(), rng.Next(2), turnOn, prior, "d");
                switch (rng.Next(4))
                {
                    case 0: break; // no result
                    case 1: j.AppendResult(run, id, false, "x", null); break;
                    default: j.AppendResult(run, id, true, null, Val(name, turnOn ? 1u : 0u, hive)); break;
                }
                if (rng.Next(5) == 0) j.MarkUndone(run, id, rng.Next(3) > 0, null);
            }
            if (rng.Next(3) > 0) j.EndRun(run);
            if (rng.Next(6) == 0) j.Reload();

            foreach (var tweak in tweaks)
                for (var step = 0; step < 2; step++)
                    foreach (var owner2 in owners)
                        Assert.Equal(RefPrior(j, tweak, step, IsOn, owner2), j.FindPriorForTurningOff(tweak, step, IsOn, owner2));
            foreach (var name in new[] { "V0", "V1", "V2" })
                foreach (var hive in new[] { RegHive.HKCU, RegHive.HKLM })
                    foreach (var v in new uint[] { 0, 1 })
                        foreach (var owner2 in owners)
                        {
                            var target = Val(name, v, hive);
                            Assert.Equal(RefChanged(j, target, owner2), j.SpruceChanged(target, owner2));
                            foreach (var tweak in tweaks)
                                Assert.Equal(RefHeld(j, tweak, target, owner2), j.HeldByOtherTweak(tweak, target, owner2));
                        }
        }
    }

    // The lookups as they were before the index: a walk over ListRuns, newest run first, each run's entries reversed.
    private static string Key(RegistryValueState v) => $"{v.Hive}|{v.Path}|{v.Name}".ToUpperInvariant();
    private static bool Same(RegistryValueState a, RegistryValueState b) => a.Value is null ? b.Value is null : a.Value.SameAs(b.Value);
    private static bool OwnerOk(StepState prior, JournalRun run, string? owner) =>
        !UndoJournal.IsPerUser(prior) || string.Equals(run.OwnerSid, owner, StringComparison.OrdinalIgnoreCase);

    private static StepState? RefPrior(UndoJournal j, string tweak, int step, Func<StepState, bool> isOn, string? owner)
    {
        foreach (var run in j.ListRuns())
            foreach (var e in run.Entries.Reverse())
            {
                if (e.TweakId != tweak || e.StepIndex != step || e.Undone) continue;
                if (!OwnerOk(e.Prior, run, owner)) continue;
                if (!e.TurnOn) return null;
                if (!isOn(e.Prior)) return e.Prior;
            }
        return null;
    }

    private static string? RefHeld(UndoJournal j, string tweak, RegistryValueState target, string? owner)
    {
        var seen = new HashSet<string> { tweak };
        foreach (var run in j.ListRuns())
            foreach (var e in run.Entries.Reverse())
            {
                if (seen.Contains(e.TweakId) || e.Prior is not RegistryValueState p || Key(p) != Key(target)) continue;
                if (!OwnerOk(e.Prior, run, owner)) continue;
                seen.Add(e.TweakId);
                if (e.TurnOn && !e.Undone && e.Ok != false && e.After is RegistryValueState left && Same(left, target)) return e.TweakName;
            }
        return null;
    }

    private static bool RefChanged(UndoJournal j, RegistryValueState target, string? owner) =>
        j.ListRuns().Any(run => run.Entries.Any(e =>
            e.TurnOn && !e.Undone && e.Ok != false && e.Prior is RegistryValueState p && Key(p) == Key(target)
            && OwnerOk(e.Prior, run, owner) && e.After is RegistryValueState after && !Same(p, after)));

    // ── retention ──

    private string FinishedRun(UndoJournal j, string tweak, bool undo)
    {
        var run = j.BeginRun(tweak);
        var id = j.AppendStep(run, tweak, tweak, 0, true, Val(tweak, 0), "d");
        j.AppendResult(run, id, true, null, Val(tweak, 1));
        if (undo) j.MarkUndone(run, id, true, null);
        j.EndRun(run);
        _clock.Advance(TimeSpan.FromDays(1));
        return run;
    }

    [Fact]
    public void Beyond_the_newest_runs_only_runs_with_nothing_left_to_undo_are_pruned()
    {
        var w = new UndoJournal(_dir, _clock);
        var undone = FinishedRun(w, "a", undo: true);
        var undoable = FinishedRun(w, "b", undo: false);
        var empty = w.BeginRun("nothing"); w.EndRun(empty); _clock.Advance(TimeSpan.FromDays(1));
        var newer1 = FinishedRun(w, "c", undo: true);
        var newer2 = FinishedRun(w, "d", undo: true);
        var j = new UndoJournal(_dir, _clock) { Retention = new JournalRetention(2, TimeSpan.FromDays(365)) };

        var pruned = j.Prune();

        Assert.Equal(new[] { empty, undone }.Order(StringComparer.Ordinal), pruned.Order(StringComparer.Ordinal));
        Assert.False(File.Exists(FileOf(undone)));
        Assert.False(File.Exists(FileOf(empty)));
        Assert.True(File.Exists(FileOf(undoable)));   // a step that isn't undone: kept until it is a year old
        Assert.Equal([newer2, newer1, undoable], j.ListRuns().Select(r => r.RunId));
        Assert.Equal([newer2, newer1, undoable], new UndoJournal(_dir, _clock).ListRuns().Select(r => r.RunId));
        Assert.Equal(Val("b", 0), j.FindPriorForTurningOff("b", 0, s => s is RegistryValueState { Value.Number: 1 }));
    }

    [Fact]
    public void Runs_older_than_a_year_are_pruned_even_with_steps_left_to_undo()
    {
        var j = new UndoJournal(_dir, _clock) { Retention = new JournalRetention(200, TimeSpan.FromDays(365)) };
        var old = FinishedRun(j, "a", undo: false);
        _clock.Advance(TimeSpan.FromDays(300));
        var recent = FinishedRun(j, "b", undo: false);
        Assert.Empty(j.Prune());                       // 301 days: still kept

        _clock.Advance(TimeSpan.FromDays(70));
        Assert.Equal([old], j.Prune());
        Assert.Equal([recent], j.ListRuns().Select(r => r.RunId));
        Assert.Null(j.FindPriorForTurningOff("a", 0, _ => false));
        Assert.Null(j.HeldByOtherTweak("z", Val("a", 1)));
    }

    [Fact]
    public void A_run_still_running_is_never_pruned_and_beginning_a_run_prunes()
    {
        var j = new UndoJournal(_dir, _clock) { Retention = new JournalRetention(0, TimeSpan.FromDays(1)) };
        var running = j.BeginRun("running");
        _clock.Advance(TimeSpan.FromDays(30));
        Assert.Empty(j.Prune());                        // open in this process
        j.EndRun(running);

        var next = j.BeginRun("next");                  // prunes before it begins
        Assert.False(File.Exists(FileOf(running)));
        Assert.Equal([next], j.ListRuns().Select(r => r.RunId));
    }

    [Fact]
    public void The_default_keeps_two_hundred_runs_and_a_year()
    {
        Assert.Equal(200, JournalRetention.Default.KeepRuns);
        Assert.Equal(TimeSpan.FromDays(365), JournalRetention.Default.MaxAge);
    }
}
