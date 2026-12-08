using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

public class LaunchOptionsTests
{
    [Fact]
    public void No_arguments_is_a_normal_start()
    {
        var o = LaunchOptions.Parse([]);
        Assert.False(o.Demo);
        Assert.False(o.IsTour);
        Assert.Null(o.Holiday);
    }

    [Fact]
    public void Demo_switch_is_case_insensitive()
    {
        Assert.True(LaunchOptions.Parse(["--DEMO"]).Demo);
    }

    [Fact]
    public void Tour_takes_a_folder_and_implies_demo()
    {
        var o = LaunchOptions.Parse(["--tour", @"shots\normal", "--holiday", "off"]);
        Assert.True(o.IsTour);
        Assert.True(o.Demo);
        Assert.Equal(@"shots\normal", o.TourDir);
        Assert.Equal(HolidayMode.Off, o.Holiday);
    }

    [Fact]
    public void Tour_without_a_folder_uses_the_default()
    {
        Assert.Equal(LaunchOptions.DefaultTourDir, LaunchOptions.Parse(["--tour"]).TourDir);
        Assert.Equal(LaunchOptions.DefaultTourDir, LaunchOptions.Parse(["--tour", "--holiday", "on"]).TourDir);
    }

    [Theory]
    [InlineData("on", HolidayMode.On)]
    [InlineData("ON", HolidayMode.On)]
    [InlineData("off", HolidayMode.Off)]
    [InlineData("auto", HolidayMode.Auto)]
    public void Holiday_values(string value, HolidayMode expected)
    {
        Assert.Equal(expected, LaunchOptions.Parse(["--holiday", value]).Holiday);
        Assert.Equal(expected, LaunchOptions.Parse(["--holiday=" + value]).Holiday);
    }

    [Fact]
    public void Unknown_holiday_value_is_ignored()
    {
        Assert.Null(LaunchOptions.Parse(["--holiday", "maybe"]).Holiday);
    }

    [Fact]
    public void Holiday_override_is_not_saved_until_the_user_picks_a_mode()
    {
        var inner = new InMemorySettingsStore(new AppSettings(HolidayMode: HolidayMode.Auto));
        var store = new HolidayOverrideSettingsStore(inner, HolidayMode.On);
        var prefs = new PreferencesViewModel(store);
        Assert.Equal(HolidayMode.On, prefs.HolidayMode);

        prefs.SnowEnabled = false;
        Assert.Equal(HolidayMode.Auto, inner.Current.HolidayMode);
        Assert.False(inner.Current.SnowEnabled);

        prefs.HolidayMode = HolidayMode.Off;
        Assert.Equal(HolidayMode.Off, inner.Current.HolidayMode);
        prefs.SoundEnabled = false;
        Assert.Equal(HolidayMode.Off, inner.Current.HolidayMode);
    }

    [Fact]
    public void Tour_plan_covers_every_module_in_sidebar_order()
    {
        Assert.Equal(["smart", "cleanup", "protection", "performance", "applications", "clutter", "lens", "installer", "tools", "tweaks", "activity"],
            TourPlan.Modules.Select(TourPlan.Slug).ToArray());
        // The sidebar rows in order, with Tweaks right after My Tools (its card opens it).
        Assert.Equal(ModuleCatalog.Sidebar, TourPlan.Modules.Where(m => m != ModuleId.Tweaks));
        foreach (var m in TourPlan.Modules.Where(m => m is not (ModuleId.Tools or ModuleId.Installer or ModuleId.Activity)))
            Assert.Equal(["landing", "scanning", "results", "review"], TourPlan.StatesFor(m).Take(4).ToArray());
        Assert.Equal(["landing", "tool"], TourPlan.StatesFor(ModuleId.Tools));
        Assert.Equal(["landing", "selected"], TourPlan.StatesFor(ModuleId.Installer));
        Assert.Equal(["landing"], TourPlan.StatesFor(ModuleId.Activity));
        Assert.DoesNotContain("lens", TourPlan.StatesFor(ModuleId.Clutter));
        Assert.Contains("done", TourPlan.StatesFor(ModuleId.Smart));
        Assert.Contains("done", TourPlan.StatesFor(ModuleId.Cleanup));
        Assert.Contains("done", TourPlan.StatesFor(ModuleId.Tweaks));
        Assert.Contains(("helper", "missing"), TourPlan.ShellShots);
        Assert.Contains(("configure", "smart"), TourPlan.ShellShots);
    }

    [Fact]
    public void Tour_required_count_matches_the_workflow_check()
    {
        // .github/workflows/windows.yml checks for at least this many PNGs per run.
        var onboarding = new OnboardingViewModel(new PreferencesViewModel(new InMemorySettingsStore()), new RecordingSound());
        Assert.Equal(51, TourPlan.RequiredShots(onboarding.Pages.Count));
        Assert.Equal("07-cleanup-scanning.png", TourPlan.FileName(7, "cleanup", "scanning"));
    }
}
