using Spruce.Presentation.Demo;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

public class TweaksTests
{
    private static async Task<(TweaksViewModel Vm, RecordingSound Sound, ShellViewModel Shell)> Load(ITweakService? custom = null, bool expert = false)
    {
        TestEnv.NoSyncContext();
        var sound = new RecordingSound();
        var clock = FakeClock.On(2026, 11, 20);
        var services = DemoServices.Create(new DemoTiming(0), clock, new InMemorySettingsStore(new AppSettings(OnboardingSeen: true, ExpertMode: expert)), sound);
        if (custom is not null) services = services with { Tweaks = custom };
        var shell = new ShellViewModel(services);
        var vm = (TweaksViewModel)shell.GetModule(ModuleId.Tweaks);
        await vm.ActivateAsync();
        await vm.LoadAsync();
        sound.Played.Clear();
        return (vm, sound, shell);
    }

    private static TweakItemViewModel Find(TweaksViewModel vm, string id) => vm.AllTweaks.Single(t => t.Id == id);

    [Fact]
    public async Task Toggling_adds_a_pending_change_and_toggling_back_removes_it()
    {
        var (vm, sound, _) = await Load();
        var ext = Find(vm, "ex-ext");
        Assert.False(ext.IsOn);
        Assert.False(vm.HasPending);

        ext.IsOn = true;
        Assert.True(ext.IsPending);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal("1 change to apply", vm.PendingText);
        Assert.True(vm.ApplyCommand.CanExecute(null));

        ext.IsOn = false;
        Assert.False(ext.IsPending);
        Assert.Equal(0, vm.PendingCount);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Equal([SoundEvent.Toggle, SoundEvent.Toggle], sound.Played);
    }

    [Fact]
    public async Task Apply_commits_pending_changes_and_records_history()
    {
        var (vm, sound, shell) = await Load();
        Find(vm, "ex-ext").IsOn = true;
        Find(vm, "tb-widgets").IsOn = false;
        Find(vm, "cm-classic").IsOn = true; // needs restart
        sound.Played.Clear();

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.False(vm.HasPending);
        Assert.False(Find(vm, "ex-ext").IsPending);
        Assert.True(Find(vm, "ex-ext").Model.IsOn);
        Assert.True(vm.RestartNeeded);
        Assert.Equal("Applied 3 changes. Restart to finish.", vm.Message);
        Assert.Equal([SoundEvent.Sweep, SoundEvent.Done], sound.Played);

        await shell.Settings.LoadAsync();
        Assert.Equal("Tweaks: 3 changes", shell.Settings.History[0].Title);

        // Reloading reads the new real state.
        await vm.LoadAsync();
        Assert.True(Find(vm, "ex-ext").IsOn);
    }

    [Fact]
    public async Task Discard_puts_every_switch_back()
    {
        var (vm, _, _) = await Load();
        Find(vm, "ex-ext").IsOn = true;
        Find(vm, "lk-dark").IsOn = true;
        vm.DiscardCommand.Execute(null);
        Assert.False(vm.HasPending);
        Assert.False(Find(vm, "ex-ext").IsOn);
        Assert.False(Find(vm, "lk-dark").IsOn);
    }

    [Fact]
    public async Task Expert_items_are_hidden_and_locked_until_expert_mode()
    {
        var (vm, _, _) = await Load();
        Assert.False(vm.ExpertMode);
        Assert.DoesNotContain(vm.Groups.SelectMany(g => g.Items), t => t.IsExpert);
        Assert.Equal(4, vm.HiddenExpertCount); // ex-uac, ex-coreiso, ex-reserved, gaming.platform-clock-default

        var uac = Find(vm, "ex-uac");
        Assert.False(uac.CanChange);
        uac.IsOn = false; // gate reverts it
        Assert.True(uac.IsOn);
        Assert.False(vm.HasPending);
    }

    [Fact]
    public async Task Expert_mode_needs_a_confirmation_then_shows_expert_items()
    {
        var (vm, sound, shell) = await Load();
        vm.ToggleExpertModeCommand.Execute(null);
        Assert.True(vm.IsExpertConfirmOpen);
        Assert.False(vm.ExpertMode);

        vm.CancelExpertModeCommand.Execute(null);
        Assert.False(vm.IsExpertConfirmOpen);
        Assert.False(vm.ExpertMode);

        vm.ToggleExpertModeCommand.Execute(null);
        vm.ConfirmExpertModeCommand.Execute(null);
        Assert.True(vm.ExpertMode);
        Assert.True(shell.ExpertMode);
        Assert.Contains(vm.Groups.SelectMany(g => g.Items), t => t.IsExpert);
        Assert.True(Find(vm, "ex-uac").CanChange);
        Assert.Equal(0, vm.HiddenExpertCount);
        Assert.Equal([SoundEvent.Open, SoundEvent.Close, SoundEvent.Open], sound.Played);
    }

    [Fact]
    public async Task Expert_changes_need_a_second_confirmation_to_apply()
    {
        var (vm, _, _) = await Load(expert: true);
        Find(vm, "ex-uac").IsOn = false;
        Find(vm, "ex-ext").IsOn = true;
        Assert.True(vm.PendingHasExpert);

        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.True(vm.IsApplyConfirmOpen);
        Assert.Equal(2, vm.PendingCount); // nothing applied yet

        vm.CancelApplyCommand.Execute(null);
        Assert.False(vm.IsApplyConfirmOpen);
        Assert.Equal(2, vm.PendingCount);

        await vm.ApplyCommand.ExecuteAsync(null);
        await vm.ConfirmApplyCommand.ExecuteAsync(null);
        Assert.False(vm.IsApplyConfirmOpen);
        Assert.Equal(0, vm.PendingCount);
        Assert.False(Find(vm, "ex-uac").Model.IsOn);
    }

    [Fact]
    public async Task Turning_expert_mode_off_drops_pending_expert_changes_only()
    {
        var (vm, _, _) = await Load(expert: true);
        Find(vm, "ex-uac").IsOn = false;
        Find(vm, "ex-ext").IsOn = true;
        vm.ToggleExpertModeCommand.Execute(null); // off: immediate
        Assert.False(vm.ExpertMode);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal("ex-ext", vm.PendingChanges.Single().Id);
        Assert.True(Find(vm, "ex-uac").IsOn);
        Assert.False(vm.PendingHasExpert);
    }

    [Fact]
    public async Task Failed_changes_revert_and_report()
    {
        var (vm, sound, _) = await Load(new PartlyFailingTweaks("tb-widgets"));
        Find(vm, "ex-ext").IsOn = true;
        Find(vm, "tb-widgets").IsOn = false;
        sound.Played.Clear();
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.True(Find(vm, "ex-ext").Model.IsOn);
        Assert.True(Find(vm, "tb-widgets").IsOn); // reverted
        Assert.Equal("Applied 1, 1 could not be changed.", vm.Message);
        Assert.Equal([SoundEvent.Sweep, SoundEvent.Error], sound.Played);
    }

    [Fact]
    public async Task Search_and_group_filter()
    {
        var (vm, _, _) = await Load();
        vm.SearchText = "extensions";
        Assert.Equal(["ex-ext"], vm.Groups.SelectMany(g => g.Items).Select(t => t.Id));
        vm.SearchText = "";
        vm.SelectedGroup = "Taskbar";
        Assert.Equal(["Taskbar"], vm.Groups.Select(g => g.Name));
        Assert.Contains("Security", vm.GroupNames);
    }

    [Fact]
    public async Task Activating_reads_nothing_until_the_scan()
    {
        TestEnv.NoSyncContext();
        var services = DemoServices.Create(new DemoTiming(0), FakeClock.On(2026, 11, 20), new InMemorySettingsStore(new AppSettings(OnboardingSeen: true)), new RecordingSound());
        var vm = (TweaksViewModel)new ShellViewModel(services).GetModule(ModuleId.Tweaks);
        await vm.ActivateAsync();
        Assert.Empty(vm.AllTweaks);
        Assert.Equal(FlowState.Idle, vm.Flow!.State);
        Assert.Equal("Scan", vm.Flow.PrimaryLabel);
    }

    [Fact]
    public async Task Scan_stages_the_recommended_changes_and_shows_one_card_per_area()
    {
        var (vm, sound, _) = await Load();
        var flow = vm.Flow!;
        flow.PlayScanTicks = false;
        await flow.ScanCommand.ExecuteAsync(null);

        Assert.Equal(FlowState.Results, flow.State);
        Assert.Equal(7, vm.RecommendedChangeCount);
        Assert.Equal(7, vm.PendingCount);
        Assert.Equal("7 recommended changes", flow.ResultTitle);
        Assert.Equal(["layout", "explorer", "look", "system"], flow.Cards.Select(c => c.Key));
        Assert.Equal(7, flow.Cards.Sum(c => c.Value));
        Assert.True(Find(vm, "ex-ext").IsOn);
        Assert.True(Find(vm, "ex-ext").IsPending);
        Assert.False(Find(vm, "tb-widgets").IsOn);
        Assert.False(Find(vm, "lk-transparency").IsPending); // already as suggested
        Assert.DoesNotContain(vm.PendingChanges, t => t.IsExpert);
        Assert.Equal([SoundEvent.Scan, SoundEvent.Found], sound.Meaningful);

        // Untoggling one in the review takes it off its card.
        Find(vm, "ex-ext").IsOn = false;
        Assert.Equal(6, vm.PendingCount);
        Assert.Equal(0, flow.Cards.Single(c => c.Key == "explorer").Value);
    }

    [Fact]
    public async Task Review_lists_categories_with_counts_and_filters()
    {
        var (vm, _, _) = await Load();
        await vm.Flow!.ScanCommand.ExecuteAsync(null);

        vm.OpenReviewCommand.Execute("explorer");
        Assert.True(vm.IsReviewOpen);
        Assert.Equal(TweakFilter.Recommended, vm.Filter);
        Assert.Equal("File Explorer", vm.SelectedGroup);
        Assert.Equal("File Explorer", vm.ListTitle);
        Assert.Equal(["ex-ext"], vm.Groups.SelectMany(g => g.Items).Select(t => t.Id));
        var explorer = vm.Categories.Single(c => c.Name == "File Explorer");
        Assert.Equal("1 of 1", explorer.CountText);
        Assert.Equal("folder", explorer.IconKey);

        vm.Filter = TweakFilter.All;
        Assert.Equal("1 of 4", vm.Categories.Single(c => c.Name == "File Explorer").CountText);
        Assert.Equal(4, vm.Groups.Single().Items.Count);
        Assert.DoesNotContain(vm.Categories, c => c.Name == "Security"); // Expert only

        vm.Filter = TweakFilter.Changed;
        Assert.Equal(7, vm.Categories.Sum(c => c.Total));
        Assert.Equal(7, vm.Categories.Sum(c => c.Pending));

        // Search looks through every group.
        vm.Filter = TweakFilter.All;
        vm.SearchText = "search";
        Assert.Equal("Results", vm.ListTitle);
        Assert.Contains(vm.Groups, g => g.Name == "Taskbar");
        Assert.Contains(vm.Groups, g => g.Name == "Start");

        vm.CloseReviewCommand.Execute(null);
        Assert.False(vm.IsReviewOpen);
        Assert.Equal(FlowState.Results, vm.Flow.State);
    }

    [Fact]
    public async Task Apply_from_the_results_runs_the_flow_to_done_and_start_over_discards()
    {
        var (vm, sound, shell) = await Load();
        var flow = vm.Flow!;
        flow.PlayScanTicks = false;
        await flow.ScanCommand.ExecuteAsync(null);
        vm.OpenReviewCommand.Execute(null);
        sound.Played.Clear();

        await vm.StartApplyCommand.ExecuteAsync(null);

        Assert.False(vm.IsReviewOpen);
        Assert.Equal(FlowState.Done, flow.State);
        Assert.False(vm.HasPending);
        Assert.True(Find(vm, "ex-ext").Model.IsOn);
        Assert.Equal("7 settings changed. Each one is in Undo history.", flow.DoneSub);
        Assert.Equal(["7", "Not needed"], flow.DoneStats.Select(s => s.Value));
        Assert.Equal([SoundEvent.Sweep, SoundEvent.Done], sound.Meaningful);
        await shell.Settings.LoadAsync();
        Assert.Equal("Tweaks: 7 changes", shell.Settings.History[0].Title);

        // Done → landing; a new scan finds nothing left to suggest.
        await vm.FlowPrimaryCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Idle, flow.State);
        await vm.FlowPrimaryCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Results, flow.State);
        Assert.Equal(0, vm.RecommendedChangeCount);
        Assert.Equal("Windows is set up well", flow.ResultTitle);

        // Start over from results drops whatever was staged.
        Find(vm, "lk-dark").IsOn = true;
        flow.BackCommand.Execute(null);
        Assert.Equal(FlowState.Idle, flow.State);
        Assert.False(vm.HasPending);
        Assert.False(Find(vm, "lk-dark").IsOn);
    }

    [Fact]
    public async Task Apply_with_nothing_pending_opens_the_review_and_expert_changes_ask_first()
    {
        var (vm, _, _) = await Load(expert: true);
        var flow = vm.Flow!;
        await flow.ScanCommand.ExecuteAsync(null);
        vm.DiscardCommand.Execute(null);

        await vm.FlowPrimaryCommand.ExecuteAsync(null);
        Assert.True(vm.IsReviewOpen);
        Assert.Equal(FlowState.Results, flow.State);

        Find(vm, "ex-uac").IsOn = false;
        await vm.StartApplyCommand.ExecuteAsync(null);
        Assert.True(vm.IsApplyConfirmOpen);
        Assert.Equal(FlowState.Results, flow.State);

        await vm.ConfirmApplyCommand.ExecuteAsync(null);
        Assert.Equal(FlowState.Done, flow.State);
        Assert.False(Find(vm, "ex-uac").Model.IsOn);
        Assert.Equal("Needed", flow.DoneStats.Last().Value);
    }

    private sealed class PartlyFailingTweaks(string failId) : ITweakService
    {
        public Task<IReadOnlyList<TweakInfo>> GetTweaksAsync(CancellationToken ct) => Task.FromResult(DemoData.Tweaks);

        public Task<ApplyResult> ApplyAsync(IReadOnlyList<TweakChange> changes, IProgress<double>? progress, CancellationToken ct)
        {
            var failed = changes.Where(c => c.Id == failId).Select(c => c.Id).ToList();
            return Task.FromResult(new ApplyResult(changes.Count - failed.Count, failed.Count, false, null, failed));
        }
    }
}
