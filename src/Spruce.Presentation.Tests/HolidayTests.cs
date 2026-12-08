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
        Assert.False(shell.ShowLights); // CleanMyMac's Christmas edition: fairy lights on the art only
        Assert.Equal(expected, sound.HolidayLayer);
        var smart = ModuleCatalog.Get(ModuleId.Smart);
        // The holiday theme keeps each module's own colours, as CleanMyMac's Christmas edition does.
        Assert.Equal(smart.Normal.From, shell.GradientFrom);
        Assert.Equal("#612091", shell.GradientFrom);
        Assert.Equal("#10033D", shell.GradientTo);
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
        Assert.Equal("#43357C", ModuleCatalog.Get(ModuleId.Tweaks).PaletteFor(false).From);
    }

    [Fact]
    public void Snow_respects_its_switch_and_reduce_motion()
    {
        var (shell, _, _, _) = TestEnv.Shell(FakeClock.On(2026, 12, 10));
        Assert.True(shell.ShowSnow);
        shell.SnowEnabled = false;
        Assert.False(shell.ShowSnow);
        Assert.False(shell.ShowLights);
        shell.SnowEnabled = true;
        shell.SystemReduceMotion = true;
        Assert.False(shell.ShowSnow);
        Assert.False(shell.LightsTwinkle);
        Assert.False(shell.ShowLights);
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
    public void Palettes_are_complete_and_follow_the_reference_structure()
    {
        static int Lum(string hex)
        {
            var h = hex.TrimStart('#');
            return Convert.ToInt32(h[..2], 16) + Convert.ToInt32(h[2..4], 16) + Convert.ToInt32(h[4..6], 16);
        }
        foreach (var m in ModuleCatalog.All)
        {
            foreach (var p in new[] { m.Normal, m.Holiday })
            {
                Assert.Equal(3, p.Stops.Count);
                foreach (var c in new[] { p.Top, p.Left, p.Deep, p.Corner, p.Glow, p.Button1, p.Button2, p.Tile1, p.Tile2 })
                    Assert.Matches("^#[0-9A-F]{6}$", c);
                // Bright at the top, very dark at the bottom right (CleanMyMac 2024 structure).
                Assert.True(Lum(p.Top) > Lum(p.Deep));
                Assert.True(Lum(p.Tile1) > Lum(p.Tile2));
            }
        }
        Assert.Equal("#808080", ModulePalette.Mix("#000000", "#FFFFFF", 0.5));
        // Smart Care uses the colours sampled from the reference.
        Assert.Equal("#612091", ModuleCatalog.Get(ModuleId.Smart).Normal.Top);
        Assert.Equal("#10033D", ModuleCatalog.Get(ModuleId.Smart).Normal.Deep);
    }

    [Fact]
    public void Module_groups_are_the_prototypes()
    {
        // Smart Care alone on top, then Care (five modules), then Tools (My Tools, App Installer), in sidebar order.
        Assert.Equal(["", "Care", "Care", "Care", "Care", "Care", "Tools", "Tools"], ModuleCatalog.Sidebar.Select(id => ModuleCatalog.Get(id).Group).ToArray());
        // The hosted pages belong to their host's group.
        Assert.Equal("Care", ModuleCatalog.Get(ModuleId.Lens).Group);
        Assert.Equal("Tools", ModuleCatalog.Get(ModuleId.Tweaks).Group);
    }
}
