using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;
using static Spruce.Core.Tests.TestCatalog;

namespace Spruce.Core.Tests;

/// <summary>Findings of the first nightly tweak round trip on a real runner (2026-12-08). Each failed before its fix.</summary>
public sealed class RoundTripFindingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSystem _sys = new();
    private readonly UndoJournal _journal;
    private readonly TweakEngine _engine;
    private const string Ps = @"%WINDIR%\System32\WindowsPowerShell\v1.0\powershell.exe";

    public RoundTripFindingsTests()
    {
        _journal = new UndoJournal(_dir, _sys.Clock);
        _engine = new TweakEngine(_sys.Access, _journal, _sys.Clock);
        _sys.RestorePoints.Last = _sys.Clock.Now;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static TweakDefinition Feature(string id, params string[] names) => Tweak(id, Risk.Moderate,
        names.Select(n => (TweakStep)new CommandStep(Ps, ["enable", n], ["disable", n], DetectArgs: ["detect", n])).ToArray());

    [Fact]
    public async Task A_feature_this_edition_lacks_reads_not_applicable_and_is_never_run()
    {
        // features.sandbox on Home / Server: the detect script exits 3 ("not on this PC").
        var t = Feature("features.sandbox", "Containers-DisposableClientVM");
        _sys.Processes.Handler = (_, a) => a[0] == "detect" ? new ProcessResult(3, "", "") : new ProcessResult(1, "", "unknown feature");

        Assert.Equal(TweakState.NotApplicable, await _engine.DetectAsync(t));
        var r = await _engine.ApplyAsync([new(t, true)]);

        Assert.Equal(ChangeStatus.Applied, r.Changes[0].Status);
        Assert.DoesNotContain(_sys.Processes.Calls, c => c.Args[0] == "enable");
        var undo = await _engine.UndoRunAsync(r.RunId!);
        Assert.Empty(undo.Failures);
        Assert.DoesNotContain(_sys.Processes.Calls, c => c.Args[0] == "disable");
    }

    [Fact]
    public async Task Only_the_parts_this_PC_has_decide_the_state_and_run()
    {
        // features.nfs where one of its features exists and the other doesn't.
        var t = Feature("features.nfs", "ServicesForNFS-ClientOnly", "ClientForNFS-Infrastructure");
        _sys.Processes.Handler = (_, a) => (a[0], a[1]) switch
        {
            ("detect", "ServicesForNFS-ClientOnly") => new ProcessResult(3, "", ""),
            ("detect", _) => new ProcessResult(1, "", ""),
            _ => new ProcessResult(0, "", ""),
        };

        Assert.Equal(TweakState.Off, await _engine.DetectAsync(t));
        var r = await _engine.ApplyAsync([new(t, true)]);

        Assert.Equal(ChangeStatus.Applied, r.Changes[0].Status);
        Assert.Contains(_sys.Processes.Calls, c => c.Args is ["enable", "ClientForNFS-Infrastructure"]);
        Assert.DoesNotContain(_sys.Processes.Calls, c => c.Args is ["enable", "ServicesForNFS-ClientOnly"]);
    }

    [Fact]
    public async Task Undo_takes_away_a_shallow_key_the_apply_created_once_it_is_empty()
    {
        // privacy.remote-assistance: HKLM\SYSTEM\CurrentControlSet\Control\Remote Assistance didn't exist.
        const string ra = @"SYSTEM\CurrentControlSet\Control\Remote Assistance";
        _sys.Registry.CreateKey(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Control");
        var t = Tweak("privacy.remote-assistance", Risk.Safe, Reg(RegHive.HKLM, ra, "fAllowToGetHelp", 0, off: 1));

        var r = await _engine.ApplyAsync([new(t, true)]);
        Assert.True(_sys.Registry.KeyExists(RegHive.HKLM, ra));
        var undo = await _engine.UndoRunAsync(r.RunId!);

        Assert.Empty(undo.Failures);
        Assert.False(_sys.Registry.KeyExists(RegHive.HKLM, ra));
        Assert.True(_sys.Registry.KeyExists(RegHive.HKLM, @"SYSTEM\CurrentControlSet\Control"));
    }

    [Fact]
    public async Task Turning_off_a_feature_Windows_enabled_is_set_outside_even_when_some_parts_are_missing()
    {
        // features.hyper-v on a runner: one part enabled by Windows, one not on this edition.
        var t = Feature("features.hyper-v", "Microsoft-Hyper-V", "Microsoft-Hyper-V-Management-Clients");
        _sys.Processes.Handler = (_, a) => (a[0], a[1]) switch
        {
            ("detect", "Microsoft-Hyper-V") => new ProcessResult(0, "", ""),
            ("detect", _) => new ProcessResult(3, "", ""),
            _ => new ProcessResult(0, "", ""),
        };

        Assert.Equal(TweakState.On, await _engine.DetectAsync(t));
        var r = await _engine.ApplyAsync([new(t, false)]);

        Assert.Equal(ChangeStatus.SetOutside, r.Changes[0].Status);
        Assert.DoesNotContain(_sys.Processes.Calls, c => c.Args[0] == "disable");
    }
}
