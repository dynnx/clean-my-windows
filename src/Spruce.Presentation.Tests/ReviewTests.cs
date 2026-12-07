using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

public class ReviewTests
{
    private static ReviewViewModel Make() => new("Cleanup", ScriptedScanService.SampleResult().Categories, "Clean", FakeClock.On(2026, 12, 7).Now);

    [Fact]
    public void Initial_selection_follows_the_items()
    {
        var r = Make();
        var temp = r.Categories[0];
        var edge = r.Categories[1];
        Assert.True(temp.IsChecked);
        Assert.Null(edge.IsChecked); // one of two selected
        Assert.Null(r.AllChecked);
        Assert.Equal(3, r.SelectedCount);
        Assert.Equal(6_000_000_000, r.TotalSelectedBytes);
        Assert.Equal("Clean 6 GB", r.FooterText);
    }

    [Fact]
    public void Item_changes_move_the_category_between_true_mixed_false()
    {
        var r = Make();
        var temp = r.Categories[0];
        temp.Items[0].IsSelected = false;
        Assert.Null(temp.IsChecked);
        Assert.Equal(2_000_000_000, temp.SelectedBytes);
        temp.Items[1].IsSelected = false;
        Assert.False(temp.IsChecked);
        Assert.Equal(0, temp.SelectedCount);
        temp.Items[0].IsSelected = true;
        temp.Items[1].IsSelected = true;
        Assert.True(temp.IsChecked);
    }

    [Fact]
    public void Setting_the_category_box_selects_or_clears_every_item()
    {
        var r = Make();
        var edge = r.Categories[1];
        edge.IsChecked = true;
        Assert.All(edge.Items, i => Assert.True(i.IsSelected));
        Assert.Equal(15_000_000_000, r.TotalSelectedBytes);
        Assert.True(r.AllChecked);

        edge.IsChecked = false;
        Assert.All(edge.Items, i => Assert.False(i.IsSelected));
        Assert.Equal(5_000_000_000, r.TotalSelectedBytes);

        edge.IsChecked = null; // a click from mixed = select all
        Assert.True(edge.IsChecked);
    }

    [Fact]
    public void Toggle_from_mixed_selects_all_and_from_all_clears()
    {
        var r = Make();
        var edge = r.Categories[1];
        Assert.Null(edge.IsChecked);
        edge.ToggleCommand.Execute(null);
        Assert.True(edge.IsChecked);
        edge.ToggleCommand.Execute(null);
        Assert.False(edge.IsChecked);
        edge.ToggleCommand.Execute(null);
        Assert.True(edge.IsChecked);
    }

    [Fact]
    public void Select_all_and_none_raise_one_selection_event()
    {
        var r = Make();
        int events = 0;
        r.SelectionChanged += (_, _) => events++;
        r.SelectNoneCommand.Execute(null);
        Assert.Equal(1, events);
        Assert.False(r.AllChecked);
        Assert.Equal(0, r.SelectedCount);
        Assert.False(r.HasSelection);
        Assert.Equal("Clean", r.FooterText);
        r.SelectAllCommand.Execute(null);
        Assert.Equal(2, events);
        Assert.True(r.AllChecked);
        Assert.Equal(4, r.SelectedCount);
        Assert.Equal(15_000_000_000, r.TotalSelectedBytes);
    }

    [Fact]
    public void Empty_category_reads_as_unchecked()
    {
        var r = new ReviewViewModel("x", [new ReviewCategory("e", "Empty", "k", [])], "Clean", DateTimeOffset.Now);
        Assert.False(r.Categories[0].IsChecked);
        Assert.False(r.AllChecked);
    }

    [Fact]
    public void Search_and_sort_change_visible_items_only()
    {
        var r = Make();
        r.SelectedCategory = r.Categories[1];
        Assert.Equal(["e2", "e1"], r.VisibleItems.Select(i => i.Id)); // size, largest first
        r.Sort = ReviewSort.Name;
        Assert.Equal(["e1", "e2"], r.VisibleItems.Select(i => i.Id));
        r.SearchText = "windows";
        Assert.Equal(["e2"], r.VisibleItems.Select(i => i.Id));
        // Selection totals ignore the filter.
        Assert.Equal(3, r.SelectedCount);
    }

    [Fact]
    public void Count_only_items_use_an_item_footer()
    {
        var r = new ReviewViewModel("Privacy", [new ReviewCategory("p", "Privacy", "privacy", [new("a", "Telemetry"), new("b", "Ads", Selected: false)])], "Protect", DateTimeOffset.Now);
        Assert.Equal("Protect 1 item", r.FooterText);
    }

    [Fact]
    public void Remove_items_keeps_other_selections()
    {
        var r = Make();
        r.Categories[0].Items[1].IsSelected = false;
        r.RemoveItems(["t1", "e1"]);
        Assert.Equal(2, r.Categories.Count);
        Assert.False(r.Categories[0].Items.Single().IsSelected); // t2 kept its unticked state
        Assert.Equal("e2", r.Categories[1].Items.Single().Id);
        r.RemoveItems(["t2"]);
        Assert.Single(r.Categories);
    }

    [Fact]
    public void Risk_is_carried_to_rows()
    {
        var r = Make();
        Assert.Equal(Risk.Moderate, r.Categories[1].Items[1].Risk);
    }
}
