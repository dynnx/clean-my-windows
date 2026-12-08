using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>Tweaks › Settings file: save every switch, load another PC's file as pending changes (nothing applied).</summary>
public class TweakProfileTests
{
    private static async Task<TweaksViewModel> Load(bool expert = false)
    {
        TestEnv.NoSyncContext();
        var services = DemoServices.Create(new DemoTiming(0), FakeClock.On(2026, 12, 8),
            new InMemorySettingsStore(new AppSettings(OnboardingSeen: true, ExpertMode: expert)), new RecordingSound());
        var vm = (TweaksViewModel)new ShellViewModel(services).GetModule(ModuleId.Tweaks);
        await vm.ActivateAsync();
        await vm.LoadAsync();
        return vm;
    }

    [Fact]
    public void Round_trips_and_rejects_anything_else()
    {
        var json = TweakProfile.Write([("b.two", false), ("a.one", true)], new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), "0.3.0");
        Assert.Contains("\"format\": \"clean-my-windows-tweaks/1\"", json);
        Assert.True(json.IndexOf("a.one", StringComparison.Ordinal) < json.IndexOf("b.two", StringComparison.Ordinal));
        var back = TweakProfile.Read(json);
        Assert.Equal(2, back.Count);
        Assert.True(back["a.one"]);
        Assert.False(back["b.two"]);

        foreach (var bad in new[]
        {
            "", "not json", "[]", "{}",
            """{"format":"other/1","settings":{}}""",
            """{"format":"clean-my-windows-tweaks/1","settings":[]}""",
            """{"format":"clean-my-windows-tweaks/1","settings":{"a.one":"yes"}}""",
            """{"format":"clean-my-windows-tweaks/1","settings":{"..\\evil":true}}""",
            """{"format":"clean-my-windows-tweaks/1","settings":{"Upper":true}}""",
            "{\"format\":\"clean-my-windows-tweaks/1\",\"settings\":{\"x\":true}," + new string(' ', TweakProfile.MaxBytes) + "}",
        })
        {
            var e = Assert.Throws<FormatException>(() => TweakProfile.Read(bad));
            Assert.Equal("That file isn't a Clean My Windows settings file.", e.Message);
        }
    }

    [Fact]
    public async Task Saving_writes_every_switch_as_shown()
    {
        var vm = await Load();
        var first = vm.AllTweaks.First(t => !t.IsExpert);
        first.IsOn = !first.IsOn; // staged changes are saved as shown
        var saved = TweakProfile.Read(vm.SaveProfile("0.3.0"));
        Assert.Equal(vm.AllTweaks.Count, saved.Count);
        Assert.Equal(first.IsOn, saved[first.Id]);
    }

    [Fact]
    public async Task Loading_stages_only_the_differences_and_applies_nothing()
    {
        var source = await Load();
        var changed = source.AllTweaks.Where(t => !t.IsExpert).Take(3).ToList();
        foreach (var t in changed) t.IsOn = !t.IsOn;
        var file = source.SaveProfile();

        var vm = await Load();
        var staged = vm.LoadProfile(file);

        Assert.Equal(3, staged);
        Assert.Equal(3, vm.PendingCount);
        Assert.All(changed, c => Assert.True(vm.AllTweaks.Single(t => t.Id == c.Id).IsPending));
        Assert.Equal(TweakFilter.Changed, vm.Filter);
        Assert.StartsWith("3 changes from the file are ready to review.", vm.Message);
        Assert.Equal(MessageKind.Success, UserMessages.KindOf(vm.Message));

        // Loading the same file again changes nothing more: the same 3 are still what the file would change in Windows.
        Assert.Equal(3, vm.LoadProfile(file));
        Assert.Equal(3, vm.PendingCount);
        Assert.StartsWith("3 changes from the file are ready to review.", vm.Message);
    }

    [Fact]
    public async Task Expert_settings_stay_out_while_Expert_mode_is_off_and_unknown_ids_are_counted()
    {
        var vm = await Load();
        var expert = vm.AllTweaks.First(t => t.IsExpert);
        var states = vm.AllTweaks.ToDictionary(t => t.Id, t => t.IsOn);
        states[expert.Id] = !expert.IsOn;
        states["not.in.this.version"] = true;
        var file = TweakProfile.Write(states.Select(kv => (kv.Key, kv.Value)), DateTimeOffset.UnixEpoch, null);

        Assert.Equal(0, vm.LoadProfile(file));
        Assert.False(expert.IsPending);
        Assert.Contains("1 Expert setting was left out", vm.Message);
        Assert.Contains("1 setting in the file doesn't apply to this PC or isn't in this version", vm.Message);

        var withExpert = await Load(expert: true);
        Assert.Equal(1, withExpert.LoadProfile(file));
    }

    [Fact]
    public async Task A_bad_file_says_so_and_stages_nothing()
    {
        var vm = await Load();
        Assert.Equal(0, vm.LoadProfile("{\"hello\":1}"));
        Assert.Equal(0, vm.PendingCount);
        Assert.Equal(MessageKind.Error, UserMessages.KindOf(vm.Message));
    }
}
