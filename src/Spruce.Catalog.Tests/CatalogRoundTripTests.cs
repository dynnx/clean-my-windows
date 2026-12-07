using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;

namespace Spruce.Catalog.Tests;

/// <summary>
/// Every toggle in the real catalogue, run through the real TweakEngine against the in-memory FakeSystem:
/// snapshot → ON → Detect = On → undo → snapshot identical; and the same for OFF.
/// Command steps don't change the fake's state, so for those the test checks the exact programs and arguments
/// that would run (Args on apply, UndoArgs in reverse order on undo).
/// </summary>
public sealed class CatalogRoundTripTests : IDisposable
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "catalog");
    private static readonly Lazy<CatalogBundle> Bundle = new(() => CatalogLoader.LoadDirectory(Root));

    private static readonly ApplyOptions Options = new() { Title = "Round trip", ExpertMode = true, ContinueWithoutRestorePoint = true };

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-catalog-roundtrip", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static TheoryData<string> ToggleIds()
    {
        var data = new TheoryData<string>();
        foreach (var t in Bundle.Value.Tweaks.Where(t => t.Kind == TweakKind.Toggle)) data.Add(t.Id);
        return data;
    }

    private static TweakDefinition Get(string id) => Bundle.Value.Tweaks.Single(t => t.Id == id);

    [Fact]
    public void Catalogue_has_toggles_to_test()
    {
        Assert.True(ToggleIds().Count >= 150, $"only {ToggleIds().Count} toggles");
    }

    // ── fixture ──

    private sealed record Rig(FakeSystem Sys, TweakEngine Engine, UndoJournal Journal);

    private Rig NewRig(TweakDefinition t, bool seeded)
    {
        var sys = new FakeSystem();
        var build = t.Os?.MaxBuild ?? Math.Max(26100, t.Os?.MinBuild ?? 0);
        sys.Info.Os = sys.Info.Os with { Build = build, IsLaptop = t.Os?.LaptopOnly == true };
        sys.RestorePoints.Last = sys.Clock.Now.AddHours(-1); // a fresh one exists, so it's reused
        var journal = new UndoJournal(Path.Combine(_dir, Guid.NewGuid().ToString("N")), sys.Clock);
        var engine = new TweakEngine(sys.Access, journal, sys.Clock);

        // Unrelated values that must survive every run untouched.
        sys.Registry.SetValue(RegHive.HKLM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName", new RegValue(RegValueKind.String, "Windows 11 Pro"));
        sys.Registry.SetValue(RegHive.HKCU, @"Control Panel\Desktop", "WallPaper", new RegValue(RegValueKind.String, @"C:\Windows\Web\Wallpaper\Windows\img0.jpg"));
        if (seeded) Seed(sys, t);
        WireCommands(sys, [t]);
        return new Rig(sys, engine, journal);
    }

    /// <summary>Command steps with a detect get a stateful fake: everything starts in its stock (OFF) state, Args turns
    /// it on, UndoArgs off, and DetectArgs answers 0 while on, as the real program would.</summary>
    private static void WireCommands(FakeSystem sys, IEnumerable<TweakDefinition> tweaks)
    {
        var state = new Dictionary<string, bool>(StringComparer.Ordinal);
        var map = new Dictionary<string, (string Key, bool? Sets)>(StringComparer.Ordinal);
        foreach (var c in tweaks.SelectMany(t => t.Steps).OfType<CommandStep>().Where(c => c.DetectArgs is not null))
        {
            var key = string.Join(' ', c.DetectArgs!);
            state[key] = false;
            map[string.Join(' ', c.Args)] = (key, true);
            if (c.UndoArgs is not null) map[string.Join(' ', c.UndoArgs)] = (key, false);
            map[key] = (key, null);
        }
        sys.Processes.Handler = (_, args) =>
        {
            if (!map.TryGetValue(string.Join(' ', args), out var m)) return new ProcessResult(0, "", "");
            if (m.Sets is { } on) { state[m.Key] = on; return new ProcessResult(0, "", ""); }
            return new ProcessResult(state[m.Key] ? 0 : 1, "", "");
        };
    }

    private static bool IsDetect(IReadOnlyList<string> args) =>
        Bundle.Value.Tweaks.SelectMany(t => t.Steps).OfType<CommandStep>().Any(c => c.DetectArgs is { } d && d.SequenceEqual(args));

    /// <summary>Plausible Windows defaults: the things the tweak touches exist and are in their stock (OFF) state.</summary>
    private static void Seed(FakeSystem sys, TweakDefinition t)
    {
        foreach (var step in t.Steps)
        {
            switch (step)
            {
                case RegistryStep r:
                    // The parent key exists (as on a real PC); the step's own key may or may not.
                    var parent = ParentOf(r.Path);
                    if (parent is not null) sys.Registry.CreateKey(r.Hive, parent);
                    sys.Registry.SetValue(r.Hive, parent ?? r.Path, "SpruceNeighbour", new RegValue(RegValueKind.DWord, 7u));
                    if (r.OffValue is { } off) sys.Registry.SetValue(r.Hive, r.Path, r.Name, RegValues.FromJson(r.ValueKind, off));
                    break;
                case RegistryKeyStep k:
                    if (k.Present)
                    {
                        if (ParentOf(k.Path) is { } kp) sys.Registry.CreateKey(k.Hive, kp);
                    }
                    else
                    {
                        sys.Registry.SetValue(k.Hive, k.Path, "", new RegValue(RegValueKind.String, "stock"));
                        sys.Registry.SetValue(k.Hive, k.Path, "Other", new RegValue(RegValueKind.DWord, 1u));
                    }
                    break;
                case ServiceStep s:
                    if (sys.Services.GetStartup(s.Name) is not null) break;
                    switch (s.Startup)
                    {
                        case ServiceStartup.Disabled: sys.Services.Add(s.Name, ServiceStartup.Manual, running: true); break;
                        case ServiceStartup.Manual: sys.Services.Add(s.Name, ServiceStartup.Automatic, running: true); break;
                        case ServiceStartup.Automatic: sys.Services.Add(s.Name, ServiceStartup.Manual); break;
                        case ServiceStartup.AutomaticDelayed: sys.Services.Add(s.Name, ServiceStartup.Automatic, running: true); break;
                    }
                    break;
                case ScheduledTaskStep task:
                    if (sys.Tasks.IsEnabled(task.Path) is null) sys.Tasks.Add(task.Path, !task.Enabled);
                    break;
                case AppxStep a:
                    if (!sys.Appx.ListInstalled().Any(p => string.Equals(p.Name, a.Package, StringComparison.OrdinalIgnoreCase)))
                        sys.Appx.Add(a.Package);
                    break;
            }
        }
    }

    private static string? ParentOf(string path)
    {
        var i = path.TrimEnd('\\').LastIndexOf('\\');
        return i > 0 ? path[..i] : null;
    }

    private static bool HasReadableSteps(TweakDefinition t) => t.Steps.Any(s => s is not CommandStep);

    /// <summary>Every step can report its state: registry/service/task/appx steps directly, command steps through
    /// DetectArgs. For these toggles DetectAsync must give a definite On/Off answer.</summary>
    private static bool FullyDetectable(TweakDefinition t) =>
        t.Steps.Count > 0 && t.Steps.OfType<CommandStep>().All(c => c.DetectArgs is not null);

    private static List<string> CommandArgs(FakeSystem sys) =>
        sys.Processes.Calls.Where(c => !IsDetect(c.Args)).Select(c => string.Join(' ', c.Args)).ToList();

    private static List<string> Joined(IEnumerable<IReadOnlyList<string>> args) => args.Select(a => string.Join(' ', a)).ToList();

    private static void AssertClean(ApplyResult r, string id)
    {
        Assert.True(r.Outcome == RunOutcome.Completed,
            $"{id}: {r.Outcome} {r.Message} " + string.Join("; ", r.Changes.SelectMany(c => c.Failures).Select(f => $"[{f.StepIndex}] {f.Description}: {f.Error}")));
        Assert.All(r.Changes, c => Assert.Equal(ChangeStatus.Applied, c.Status));
    }

    private static void AssertUndone(UndoResult u, string id) =>
        Assert.True(u.Ok, $"{id}: undo failed: " + string.Join("; ", u.Failures.Select(f => f.Error)));

    // ── tests ──

    [Theory]
    [MemberData(nameof(ToggleIds))]
    public async Task On_then_undo_restores_the_seeded_system_exactly(string id)
    {
        var t = Get(id);
        var rig = NewRig(t, seeded: true);
        Assert.True(rig.Engine.IsApplicable(t));
        var before = rig.Sys.Snapshot();
        if (HasReadableSteps(t)) Assert.NotEqual(TweakState.On, rig.Engine.Detect(t));

        var on = await rig.Engine.ApplyAsync([new TweakChange(t, true)], Options);
        AssertClean(on, id);
        Assert.Equal(HasReadableSteps(t) ? TweakState.On : TweakState.Unknown, rig.Engine.Detect(t));
        if (HasReadableSteps(t)) Assert.NotEqual(before, rig.Sys.Snapshot());
        if (FullyDetectable(t)) Assert.Equal(TweakState.On, await rig.Engine.DetectAsync(t));

        var commands = t.Steps.OfType<CommandStep>().ToList();
        Assert.Equal(Joined(commands.Select(c => c.Args)), CommandArgs(rig.Sys));
        Assert.All(t.Steps.OfType<ServiceStep>().Where(s => s.StopNow), s => Assert.False(rig.Sys.Services.IsRunning(s.Name), s.Name));

        rig.Sys.Processes.Calls.Clear();
        // Undo from a fresh journal read back from disk, as after an app or helper restart: proves every step's
        // prior state survives the JSON round trip.
        var reloaded = new UndoJournal(rig.Journal.Directory, rig.Sys.Clock);
        var undo = await reloaded.UndoRunAsync(on.RunId!, rig.Sys.Access);
        AssertUndone(undo, id);
        Assert.Equal(before, rig.Sys.Snapshot());
        Assert.Equal(Joined(Enumerable.Reverse(commands).Select(c => c.UndoArgs!)), CommandArgs(rig.Sys));
        if (HasReadableSteps(t)) Assert.Equal(TweakState.Off, rig.Engine.Detect(t));
        if (FullyDetectable(t)) Assert.Equal(TweakState.Off, await rig.Engine.DetectAsync(t));
    }

    [Theory]
    [MemberData(nameof(ToggleIds))]
    public async Task On_then_undo_restores_a_bare_system_exactly(string id)
    {
        // Nothing the tweak touches exists yet: no keys, no services, no tasks, no apps.
        var t = Get(id);
        var rig = NewRig(t, seeded: false);
        var before = rig.Sys.Snapshot();

        var on = await rig.Engine.ApplyAsync([new TweakChange(t, true)], Options);
        AssertClean(on, id);
        Assert.DoesNotContain(rig.Engine.Detect(t), new[] { TweakState.Off, TweakState.Partial });

        var undo = await rig.Engine.UndoRunAsync(on.RunId!);
        AssertUndone(undo, id);
        Assert.Equal(before, rig.Sys.Snapshot());
    }

    [Theory]
    [MemberData(nameof(ToggleIds))]
    public async Task On_then_off_detects_off_and_undoing_the_off_run_returns_to_on(string id)
    {
        var t = Get(id);
        var rig = NewRig(t, seeded: true);
        var on = await rig.Engine.ApplyAsync([new TweakChange(t, true)], Options);
        AssertClean(on, id);
        var onSnap = rig.Sys.Snapshot();

        rig.Sys.Processes.Calls.Clear();
        var off = await rig.Engine.ApplyAsync([new TweakChange(t, false)], Options);
        AssertClean(off, id);
        if (HasReadableSteps(t)) Assert.Equal(TweakState.Off, rig.Engine.Detect(t));
        if (FullyDetectable(t)) Assert.Equal(TweakState.Off, await rig.Engine.DetectAsync(t));
        var commands = t.Steps.OfType<CommandStep>().ToList();
        Assert.Equal(Joined(Enumerable.Reverse(commands).Select(c => c.UndoArgs!)), CommandArgs(rig.Sys));

        rig.Sys.Processes.Calls.Clear();
        var undo = await rig.Engine.UndoRunAsync(off.RunId!);
        AssertUndone(undo, id);
        Assert.Equal(onSnap, rig.Sys.Snapshot());
        Assert.Equal(Joined(commands.Select(c => c.Args)), CommandArgs(rig.Sys));
        if (HasReadableSteps(t)) Assert.Equal(TweakState.On, rig.Engine.Detect(t));
        if (FullyDetectable(t)) Assert.Equal(TweakState.On, await rig.Engine.DetectAsync(t));
    }

    [Theory]
    [MemberData(nameof(ToggleIds))]
    public async Task Off_on_a_stock_system_stays_off_and_undoes_exactly(string id)
    {
        var t = Get(id);
        var rig = NewRig(t, seeded: true);
        var before = rig.Sys.Snapshot();

        var off = await rig.Engine.ApplyAsync([new TweakChange(t, false)], Options);
        AssertClean(off, id);
        if (HasReadableSteps(t)) Assert.Equal(TweakState.Off, rig.Engine.Detect(t));

        var undo = await rig.Engine.UndoRunAsync(off.RunId!);
        AssertUndone(undo, id);
        Assert.Equal(before, rig.Sys.Snapshot());
    }

    [Fact]
    public async Task Every_toggle_on_in_one_run_then_one_undo_restores_everything()
    {
        // All applicable toggles together on one PC (Windows 11 24H2 desktop), the way a big preset would run them.
        var sys = new FakeSystem();
        sys.RestorePoints.Last = sys.Clock.Now.AddHours(-1);
        var journal = new UndoJournal(Path.Combine(_dir, "all"), sys.Clock);
        var engine = new TweakEngine(sys.Access, journal, sys.Clock);
        var toggles = Bundle.Value.Tweaks.Where(t => t.Kind == TweakKind.Toggle && engine.IsApplicable(t)).ToList();
        foreach (var t in toggles) Seed(sys, t);
        WireCommands(sys, toggles);
        var before = sys.Snapshot();

        var on = await engine.ApplyAsync(toggles.Select(t => new TweakChange(t, true)).ToList(), Options);
        // Some toggles are each other's opposites (e.g. hibernation off vs. laptop hibernate on), so later ones may
        // flip earlier ones; every step must still apply without error.
        AssertClean(on, "all");

        var undo = await engine.UndoRunAsync(on.RunId!);
        AssertUndone(undo, "all");
        Assert.Equal(before, sys.Snapshot());
    }
}
