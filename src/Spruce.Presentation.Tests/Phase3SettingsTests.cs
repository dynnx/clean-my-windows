using System.Xml.Linq;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;

namespace Spruce.Presentation.Tests;

/// <summary>Phase 3: start with Windows, the Scheduled care task definition, and the update flow.</summary>
public sealed class Phase3SettingsTests
{
    [Fact]
    public void Start_with_Windows_turns_on_once_onboarding_is_done_and_then_is_the_users_choice()
    {
        var prefs = new PreferencesViewModel(new InMemorySettingsStore());
        Assert.False(prefs.AdoptStartWithWindowsDefault()); // onboarding not done yet
        Assert.False(prefs.StartsWithWindows);
        prefs.OnboardingSeen = true;
        Assert.True(prefs.AdoptStartWithWindowsDefault());
        Assert.True(prefs.StartsWithWindows);
        prefs.StartWithWindows = false;
        Assert.False(prefs.AdoptStartWithWindowsDefault()); // the user's "off" stays off
        Assert.False(prefs.StartsWithWindows);
    }

    [Fact]
    public void Weekly_task_starts_at_the_next_slot_and_runs_the_reminder_only()
    {
        var now = new DateTimeOffset(2026, 12, 7, 20, 0, 0, TimeSpan.Zero); // Monday 20:00
        var xml = ScheduledCareTaskDefinition.Build(ScheduleFrequency.Weekly, DayOfWeek.Monday, 19, onBattery: false,
            @"C:\Program Files\Clean My Windows\CleanMyWindows.exe", "S-1-5-21-1", now)!;
        var doc = XDocument.Parse(xml);
        XNamespace t = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("2026-12-14T19:00:00", doc.Descendants(t + "StartBoundary").Single().Value); // today's slot already passed
        Assert.NotNull(doc.Descendants(t + "ScheduleByWeek").Single().Descendants(t + "Monday").SingleOrDefault());
        Assert.Equal("--tray --scheduled-care", doc.Descendants(t + "Arguments").Single().Value);
        Assert.Equal("true", doc.Descendants(t + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Equal("true", doc.Descendants(t + "StartWhenAvailable").Single().Value);
        Assert.Equal("Parallel", doc.Descendants(t + "MultipleInstancesPolicy").Single().Value);
        Assert.Equal("LeastPrivilege", doc.Descendants(t + "RunLevel").Single().Value);
    }

    [Fact]
    public void Monthly_task_is_the_first_weekday_of_every_month_and_off_means_no_task()
    {
        var now = new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
        var xml = ScheduledCareTaskDefinition.Build(ScheduleFrequency.Monthly, DayOfWeek.Sunday, 9, onBattery: true, @"C:\x.exe", null, now)!;
        var doc = XDocument.Parse(xml);
        XNamespace t = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var monthly = doc.Descendants(t + "ScheduleByMonthDayOfWeek").Single();
        Assert.Equal("1", monthly.Descendants(t + "Week").Single().Value);
        Assert.Equal(12, monthly.Element(t + "Months")!.Elements().Count());
        Assert.Equal("2027-01-03T09:00:00", doc.Descendants(t + "StartBoundary").Single().Value);
        Assert.Equal("false", doc.Descendants(t + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Empty(doc.Descendants(t + "UserId"));

        Assert.Null(ScheduledCareTaskDefinition.Build(ScheduleFrequency.Off, DayOfWeek.Sunday, 9, false, @"C:\x.exe", null, now));
    }

    [Fact]
    public async Task Check_then_install_downloads_launches_and_asks_the_app_to_quit()
    {
        var service = new FakeUpdates { Next = Available("0.3.0") };
        var vm = new UpdateViewModel(service, new PreferencesViewModel(new InMemorySettingsStore()), FakeClock.On(2026, 12, 7));
        await vm.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateStage.Available, vm.Stage);
        Assert.Equal("0.3.0", vm.AvailableVersion);
        Assert.Equal("Fixes.", vm.Notes);
        Assert.True(vm.CanInstall);

        var quit = false;
        vm.InstallerStarted += (_, _) => quit = true;
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.True(service.Launched);
        Assert.True(quit);
        Assert.Equal(UpdateStage.Installing, vm.Stage);
    }

    [Fact]
    public async Task A_download_that_fails_its_checks_installs_nothing()
    {
        var service = new FakeUpdates { Next = Available("0.3.0"), FailVerification = true };
        var vm = new UpdateViewModel(service, new PreferencesViewModel(new InMemorySettingsStore()), FakeClock.On(2026, 12, 7));
        await vm.CheckCommand.ExecuteAsync(null);
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.False(service.Launched);
        Assert.Equal(UpdateStage.Failed, vm.Stage);
    }

    [Fact]
    public async Task The_quiet_check_runs_once_a_day_and_announces_each_version_once()
    {
        var clock = FakeClock.On(2026, 12, 7);
        var prefs = new PreferencesViewModel(new InMemorySettingsStore());
        var service = new FakeUpdates { Next = Available("0.3.0") };
        var vm = new UpdateViewModel(service, prefs, clock);

        Assert.Equal("0.3.0", (await vm.CheckQuietlyAsync(default))?.Version);
        Assert.Null(await vm.CheckQuietlyAsync(default)); // checked less than a day ago
        Assert.Equal(1, service.Checks);

        clock.Now = clock.Now.AddDays(1);
        Assert.Null(await vm.CheckQuietlyAsync(default)); // same version: already announced
        Assert.Equal(2, service.Checks);

        clock.Now = clock.Now.AddDays(1);
        service.Next = new UpdateCheckResult(UpdateCheckStatus.FeedUnavailable, null, "offline");
        Assert.Null(await vm.CheckQuietlyAsync(default));
        clock.Now = clock.Now.AddHours(1);
        service.Next = Available("0.4.0");
        Assert.Equal("0.4.0", (await vm.CheckQuietlyAsync(default))?.Version); // offline didn't count as a day's check
    }

    private static UpdateCheckResult Available(string version) => new(UpdateCheckStatus.Available,
        new UpdateInfo(version, "Clean My Windows " + version, "Fixes.", new Uri("https://example.com/r"), null, "setup.exe",
            new Uri("https://example.com/setup.exe"), 10, new Uri("https://example.com/sums"), new Uri("https://example.com/sig")),
        $"Version {version} is available.");

    private sealed class FakeUpdates : IUpdateService
    {
        public UpdateCheckResult Next { get; set; } = new(UpdateCheckStatus.UpToDate, null, "You have the latest version.");
        public bool FailVerification { get; set; }
        public bool Launched { get; private set; }
        public int Checks { get; private set; }
        public string CurrentVersion => "0.2.0";

        public Task<UpdateCheckResult> CheckAsync(CancellationToken ct)
        {
            Checks++;
            return Task.FromResult(Next);
        }

        public Task<VerifiedUpdate> DownloadAsync(UpdateInfo update, IProgress<double>? progress, CancellationToken ct)
        {
            progress?.Report(1);
            if (FailVerification) throw new UpdateVerificationException("Checksum mismatch.");
            return Task.FromResult<VerifiedUpdate>(new Fake(update));
        }

        public void LaunchInstaller(VerifiedUpdate update) => Launched = true;

        private sealed class Fake(UpdateInfo update) : VerifiedUpdate
        {
            public override UpdateInfo Update => update;
            public override string InstallerPath => "setup.exe";
            public override string Sha256 => "00";
            public override void Dispose() { }
        }
    }
}
