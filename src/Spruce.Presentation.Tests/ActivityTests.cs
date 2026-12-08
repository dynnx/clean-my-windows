using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>My Activity (brief 2): recommendations, the 7-day hold and the undo history on one page.</summary>
public class ActivityTests
{
    [Fact]
    public async Task Activity_lists_recommendations_and_opens_them()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        await shell.InitializeAsync();
        shell.GoTo(ModuleId.Activity);
        var activity = Assert.IsType<ActivityViewModel>(shell.CurrentModule);
        Assert.Null(activity.Flow);
        Assert.Same(shell.Recommendations, activity.Recommendations);
        Assert.True(activity.HasRecommendations);
        // The count rides on the My Activity row.
        Assert.Equal(shell.RecommendationsCount, shell.Modules.Single(m => m.Id == ModuleId.Activity).Badge);

        var r = activity.Recommendations[0];
        activity.OpenRecommendationCommand.Execute(r);
        Assert.Equal(r.Target, shell.SelectedModuleId);
    }

    [Fact]
    public async Task Activity_shows_the_hold_and_the_history_and_undoes()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 11, 1));
        shell.GoTo(ModuleId.Cleanup);
        var flow = shell.CurrentModule.Flow!;
        flow.PlayScanTicks = false;
        await flow.ScanCommand.ExecuteAsync(null);
        await flow.RunCommand.ExecuteAsync(null);

        shell.GoTo(ModuleId.Activity);
        var activity = (ActivityViewModel)shell.CurrentModule;
        await activity.RefreshAsync();
        Assert.True(activity.HasHistory);
        Assert.Same(shell.Settings.History, activity.History);
        Assert.True(activity.HasHeld);
        Assert.True(activity.Held.Count >= 1);
        for (int i = 1; i < activity.Held.Count; i++) Assert.True(activity.Held[i - 1].CleanedAt >= activity.Held[i].CleanedAt); // newest first

        var entry = activity.History.First(e => e.CanUndo);
        await entry.UndoCommand.ExecuteAsync(null);
        Assert.True(entry.IsUndone, activity.Message);
        Assert.False(string.IsNullOrEmpty(activity.Message));

        var held = activity.Held[^1];
        await activity.PutBackCommand.ExecuteAsync(held);
        Assert.DoesNotContain(held, activity.Held);
    }

    [Fact]
    public void Activity_has_the_tools_gradient_and_no_scan_parts()
    {
        Assert.Equal(Infrastructure.ModuleCatalog.Get(ModuleId.Tools).Normal, Infrastructure.ModuleCatalog.Get(ModuleId.Activity).Normal);
        Assert.Empty(Infrastructure.ModuleCatalog.ScanParts(ModuleId.Activity));
    }
}
