using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Presentation.Tests;

public class HolidayTests
{
    [Theory]
    [InlineData(2026, 11, 30, false)]
    [InlineData(2026, 12, 1, true)]
    [InlineData(2026, 12, 25, true)]
    [InlineData(2026, 12, 31, true)]
    [InlineData(2027, 1, 1, true)]
    [InlineData(2027, 1, 6, true)]
    [InlineData(2027, 1, 7, false)]
    [InlineData(2027, 7, 4, false)]
    public void Auto_window_is_Dec_1_to_Jan_6_inclusive(int y, int m, int d, bool expected)
    {
        Assert.Equal(expected, HolidaySeason.IsActive(HolidayMode.Auto, new DateOnly(y, m, d)));
        Assert.True(HolidaySeason.IsActive(HolidayMode.On, new DateOnly(y, m, d)));
        Assert.False(HolidaySeason.IsActive(HolidayMode.Off, new DateOnly(y, m, d)));
    }

    [Theory]
    [InlineData(2026, 11, 30, false)]
    [InlineData(2026, 12, 1, true)]
    [InlineData(2027, 1, 6, true)]
    [InlineData(2027, 1, 7, false)]
    public void Shell_follows_the_clock_in_auto_mode(int y, int m, int d, bool expected)
    {
        var (shell, sound, _, _) = TestEnv.Shell(FakeClock.On(y, m, d));
        Assert.Equal(expected, shell.IsHoliday);
        Assert.Equal(expected, shell.ShowSnow);
        Assert.Equal(expected, shell.ShowLights);
        Assert.Equal(expected, sound.HolidayLayer);
        var smart = ModuleCatalog.Get(ModuleId.Smart);
        Assert.Equal(expected ? smart.Holiday.From : smart.Normal.From, shell.GradientFrom);
        Assert.Equal(expected ? "#0F3D2E" : "#3B1E8F", shell.GradientFrom);
        Assert.Equal(expected ? "#B3122E" : "#C2378B", shell.GradientTo);
    }

    [Fact]
    public void Refresh_clock_flips_theme_at_the_boundary()
    {
        var (shell, _, _, clock) = TestEnv.Shell(FakeClock.On(2027, 1, 6));
        Assert.True(shell.IsHoliday);
        var changed = new List<string?>();
        shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        clock.Now = clock.Now.AddDays(1); // Jan 7
        shell.RefreshClock();

        Assert.False(shell.IsHoliday);
        Assert.Contains(nameof(shell.IsHoliday), changed);
        Assert.Contains(nameof(shell.GradientFrom), changed);
        Assert.All(shell.Modules, m => Assert.Equal(m.Descriptor.Normal, m.Palette));
    }

    [Fact]
    public void Mode_on_and_off_override_the_date_and_persist()
    {
        var (shell, _, store, _) = TestEnv.Shell(FakeClock.On(2026, 7, 1));
        Assert.False(shell.IsHoliday);
        shell.HolidayMode = HolidayMode.On;
        Assert.True(shell.IsHoliday);
        Assert.Equal(HolidayMode.On, store.Current.HolidayMode);
        shell.HolidayMode = HolidayMode.Off;
        Assert.False(shell.IsHoliday);
        Assert.Equal("#2B2F3A", ModuleCatalog.Get(ModuleId.Tweaks).PaletteFor(false).From);
    }

    [Fact]
    public void Snow_respects_its_switch_and_reduce_motion()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 12, 10));
        Assert.True(shell.ShowSnow);
        shell.SnowEnabled = false;
        Assert.False(shell.ShowSnow);
        Assert.True(shell.ShowLights);
        shell.SnowEnabled = true;
        shell.SystemReduceMotion = true;
        Assert.False(shell.ShowSnow);
        Assert.False(shell.LightsTwinkle);
        Assert.True(shell.ShowLights);
        shell.SystemReduceMotion = false;
        shell.ReduceMotion = true;
        Assert.False(shell.ShowSnow);
    }

    [Fact]
    public void Greeting_shows_once_per_season()
    {
        var (shell, _, store, clock) = TestEnv.Shell(FakeClock.On(2026, 12, 2));
        Assert.True(shell.ShowHolidayGreeting);
        shell.DismissHolidayGreetingCommand.Execute(null);
        Assert.False(shell.ShowHolidayGreeting);
        Assert.Equal(2026, store.Current.HolidayGreetingSeenYear);

        clock.Now = new DateTimeOffset(2027, 1, 3, 9, 0, 0, TimeSpan.Zero); // same season
        Assert.False(shell.ShowHolidayGreeting);

        clock.Now = new DateTimeOffset(2027, 12, 1, 9, 0, 0, TimeSpan.Zero); // next season
        Assert.True(shell.ShowHolidayGreeting);
    }

    [Fact]
    public void Greeting_waits_for_onboarding()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 12, 2), new AppSettings(OnboardingSeen: false));
        Assert.True(shell.ShowOnboarding);
        Assert.False(shell.ShowHolidayGreeting);
        for (int i = 0; i < shell.Onboarding.Pages.Count; i++) shell.Onboarding.NextCommand.Execute(null);
        Assert.False(shell.ShowOnboarding);
        Assert.True(shell.ShowHolidayGreeting);
    }

    [Fact]
    public void Palettes_have_three_stops_with_an_even_mid()
    {
        foreach (var m in ModuleCatalog.All)
        {
            Assert.Equal(3, m.Normal.Stops.Count);
            Assert.Equal(3, m.Holiday.Stops.Count);
            Assert.Matches("^#[0-9A-F]{6}$", m.Normal.Mid);
        }
        Assert.Equal("#808080", ModulePalette.Mix("#000000", "#FFFFFF", 0.5));
        Assert.Equal("#7F2B8D", ModuleCatalog.Get(ModuleId.Smart).Normal.Mid); // mix of #3B1E8F and #C2378B
    }

    [Fact]
    public void Module_groups_are_the_prototypes()
    {
        // mockup/core.js: Smart Care alone on top, then Care (five modules), then Tools.
        Assert.Equal(["", "Care", "Care", "Care", "Care", "Care", "Tools", "Tools"], ModuleCatalog.All.Select(m => m.Group).ToArray());
    }
}
