using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>Settings whose state couldn't be read (Known false) are never shown as off, suggested, changed or saved;
/// and Tweaks › Settings file › Load counts against Windows' state.</summary>
public class UnreadSettingsTests
{
    private static async Task<TweaksViewModel> Load(params string[] unreadIds)
    {
        TestEnv.NoSyncContext();
        var services = DemoServices.Create(new DemoTiming(0), FakeClock.On(2026, 12, 8),
            new InMemorySettingsStore(new AppSettings(OnboardingSeen: true)), new RecordingSound());
        services = services with { Tweaks = new PartlyUnread(unreadIds) };
        var vm = (TweaksViewModel)new ShellViewModel(services).GetModule(ModuleId.Tweaks);
        await vm.ActivateAsync();
        await vm.LoadAsync();
        return vm;
    }

    private static TweakItemViewModel Find(TweaksViewModel vm, string id) => vm.AllTweaks.Single(t => t.Id == id);

    [Fact]
    public async Task An_unread_tweak_shows_a_note_and_cannot_be_switched_suggested_or_staged()
    {
        var vm = await Load("ex-ext", "tb-center");
        var ext = Find(vm, "ex-ext"); // Recommended: true, off in the demo data

        Assert.False(ext.IsKnown);
        Assert.False(ext.CanChange);
        Assert.False(ext.HasRecommendation);
        Assert.Equal("Couldn't read this setting on this PC.", ext.UnreadNote);
        Assert.Null(Find(vm, "lk-dark").UnreadNote);

        ext.IsOn = true;
        Assert.False(ext.IsOn);
        Assert.False(vm.HasPending);

        await vm.Flow!.ScanCommand.ExecuteAsync(null);
        Assert.False(ext.IsPending);
        Assert.DoesNotContain(vm.PendingChanges, p => !p.IsKnown);
        Assert.True(vm.RecommendedChangeCount > 0); // the readable suggestions are still staged

        vm.Filter = TweakFilter.Recommended;
        Assert.DoesNotContain(vm.Groups.SelectMany(g => g.Items), t => t.Id == "ex-ext");
    }

    [Fact]
    public async Task Saving_leaves_unread_settings_out_and_says_so()
    {
        var vm = await Load("ex-ext", "tb-center");
        var saved = TweakProfile.Read(vm.SaveProfile());

        Assert.Equal(vm.AllTweaks.Count - 2, saved.Count);
        Assert.False(saved.ContainsKey("ex-ext"));
        Assert.False(saved.ContainsKey("tb-center"));

        vm.ProfileSaved("pc.json");
        Assert.Contains($"Saved {vm.AllTweaks.Count - 2} settings to pc.json.", vm.Message);
        Assert.Contains("2 settings couldn't be read on this PC and were left out.", vm.Message);
    }

    [Fact]
    public async Task Loading_never_stages_a_setting_this_PC_couldnt_read()
    {
        var source = await Load();
        Find(source, "ex-ext").IsOn = true;
        Find(source, "lk-dark").IsOn = true;
        var file = source.SaveProfile();

        var vm = await Load("ex-ext");
        Assert.Equal(1, vm.LoadProfile(file));
        Assert.False(Find(vm, "ex-ext").IsPending);
        Assert.True(Find(vm, "lk-dark").IsPending);
        Assert.Contains("1 setting couldn't be read on this PC and was left out.", vm.Message);
    }

    [Fact]
    public async Task Loading_a_file_of_only_unread_settings_does_not_say_this_PC_already_matches()
    {
        var vm = await Load("ex-ext", "tb-center");
        var file = TweakProfile.Write([("ex-ext", true), ("tb-center", false)], DateTimeOffset.UnixEpoch, null);

        Assert.Equal(0, vm.LoadProfile(file));
        Assert.Equal(0, vm.PendingCount);
        Assert.DoesNotContain("already matches", vm.Message);
        Assert.StartsWith("No changes from the file were staged.", vm.Message);
        Assert.Contains("2 settings couldn't be read on this PC and were left out.", vm.Message);
    }

    [Fact]
    public async Task Loading_a_file_of_only_left_out_Expert_or_foreign_settings_does_not_say_this_PC_already_matches()
    {
        var vm = await Load();
        var expert = vm.AllTweaks.First(t => t.IsExpert);
        var file = TweakProfile.Write([(expert.Id, !expert.Model.IsOn), ("not.in.this.version", true)], DateTimeOffset.UnixEpoch, null);

        Assert.Equal(0, vm.LoadProfile(file));
        Assert.DoesNotContain("already matches", vm.Message);
        Assert.StartsWith("No changes from the file were staged.", vm.Message);
        Assert.Contains("1 Expert setting was left out", vm.Message);
    }

    [Fact]
    public async Task Loading_a_file_that_matches_Windows_undoes_staged_changes_and_says_so()
    {
        var vm = await Load();
        await vm.Flow!.ScanCommand.ExecuteAsync(null);
        int staged = vm.PendingCount;
        Assert.True(staged > 0);

        // A file from a PC set up exactly like this one is now, before the suggestions.
        var file = TweakProfile.Write(vm.AllTweaks.Select(t => (t.Id, t.Model.IsOn)), DateTimeOffset.UnixEpoch, null);

        Assert.Equal(0, vm.LoadProfile(file));
        Assert.Equal(0, vm.PendingCount);
        Assert.StartsWith("This PC already matches the settings in that file.", vm.Message);
        Assert.Contains($"{staged} changes you had made were undone, because Windows already matches the file there.", vm.Message);
    }

    [Fact]
    public async Task Loading_counts_against_Windows_not_against_the_switches()
    {
        var vm = await Load();
        Find(vm, "lk-dark").IsOn = true; // staged by hand
        var file = vm.SaveProfile(); // the file has it on, as the switch shows; Windows has it off

        Assert.Equal(1, vm.LoadProfile(file));
        Assert.True(Find(vm, "lk-dark").IsPending);
        Assert.StartsWith("1 change from the file is ready to review.", vm.Message);
    }

    [Fact]
    public async Task Loading_while_already_on_Changed_still_lists_the_new_groups()
    {
        var vm = await Load();
        vm.Filter = TweakFilter.Changed;
        Assert.Empty(vm.Categories);

        var states = vm.AllTweaks.ToDictionary(t => t.Id, t => t.Model.IsOn);
        states["lk-dark"] = true;
        Assert.Equal(1, vm.LoadProfile(TweakProfile.Write(states.Select(kv => (kv.Key, kv.Value)), DateTimeOffset.UnixEpoch, null)));

        Assert.Contains(vm.Categories, c => c.Name == "Look" && c.Pending == 1);
    }

    [Fact]
    public async Task An_unread_feature_cannot_be_switched_and_a_failed_apply_opens_the_helper_sheet()
    {
        TestEnv.NoSyncContext();
        var helper = new HelperNoticeViewModel(HelperIssue.NotInstalled, realData: true);
        var apps = new FeatureApps();
        var vm = new FeaturesViewModel(apps, new RecordingSound(), helper);
        await vm.LoadAsync();

        var unread = vm.Features.Single(f => f.Model.Id == "wsl");
        Assert.False(unread.CanChange);
        Assert.Equal("Couldn't read this setting on this PC.", unread.UnreadNote);
        unread.IsEnabled = true;
        Assert.False(unread.IsEnabled);
        Assert.False(vm.HasPending);

        var read = vm.Features.Single(f => f.Model.Id == "telnet");
        Assert.True(read.CanChange);
        Assert.Null(read.UnreadNote);
        read.IsEnabled = true;
        Assert.True(vm.HasPending);

        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.True(helper.IsExplainOpen);
        Assert.NotNull(vm.Message);
    }

    [Fact]
    public void An_unread_privacy_item_is_never_ticked_and_cannot_be_picked()
    {
        var item = new PrivacyItemViewModel(new PrivacyItem("telemetry", "Diagnostic data", "", Risk.Safe, false, true, "Diagnostics", Known: false));
        Assert.False(item.IsSelected);
        Assert.False(item.CanChange);
        Assert.Equal("Couldn't read this setting on this PC.", item.UnreadNote);
        item.IsSelected = true;
        Assert.False(item.IsSelected);

        var known = new PrivacyItemViewModel(new PrivacyItem("adid", "Advertising ID", "", Risk.Safe, false, true, "Ads"));
        Assert.True(known.IsSelected);
        Assert.True(known.CanChange);
        Assert.Null(known.UnreadNote);
    }

    /// <summary>The demo tweaks with some of them unread.</summary>
    private sealed class PartlyUnread(string[] unreadIds) : ITweakService
    {
        public Task<IReadOnlyList<TweakInfo>> GetTweaksAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TweakInfo>>(DemoData.Tweaks.Select(t => unreadIds.Contains(t.Id) ? t with { IsOn = false, Known = false } : t).ToList());

        public Task<ApplyResult> ApplyAsync(IReadOnlyList<TweakChange> changes, IProgress<double>? progress, CancellationToken ct) =>
            Task.FromResult(new ApplyResult(changes.Count, 0, false, null, []));
    }

    /// <summary>Two features: one unread, one off; changing them needs the helper.</summary>
    private sealed class FeatureApps : IAppsService
    {
        public Task<IReadOnlyList<OptionalFeature>> GetOptionalFeaturesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OptionalFeature>>(
            [
                new("wsl", "Windows Subsystem for Linux", "", false, true, Known: false),
                new("telnet", "Telnet client", "", false, false),
            ]);

        public Task<OperationResult> SetFeaturesAsync(IReadOnlyDictionary<string, bool> changes, IProgress<double>? progress, CancellationToken ct) =>
            throw new HelperNeededException("Changing Windows features needs the helper.");

        public Task<IReadOnlyList<InstalledApp>> GetInstalledAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<AppLeftover>> GetLeftoversAsync(string appId, CancellationToken ct) => throw new NotSupportedException();
        public Task<OperationResult> UninstallAsync(string appId, IReadOnlyCollection<string> leftoverIds, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<AppUpdate>> GetUpdatesAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<OperationResult> UpdateAsync(IReadOnlyCollection<string> updateIds, IProgress<RunProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<BuiltInApp>> GetBuiltInAppsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<OperationResult> RemoveBuiltInAsync(IReadOnlyCollection<string> ids, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();
        public Task<OperationResult> ReinstallBuiltInAsync(string id, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<CatalogApp>> GetCatalogAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<CatalogPreset>> GetCatalogPresetsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<OperationResult> InstallAsync(IReadOnlyCollection<string> catalogIds, IProgress<RunProgress>? progress, CancellationToken ct) => throw new NotSupportedException();
    }
}
