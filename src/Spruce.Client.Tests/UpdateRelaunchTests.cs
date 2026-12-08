using System.Text.RegularExpressions;
using Spruce.Client.Update;

namespace Spruce.Client.Tests;

/// <summary>After an in-app update the app starts again (docs/RELEASE.md §Auto-update). The app closes itself as soon as
/// setup starts, so Restart Manager has nothing to restart: the updater passes /RELAUNCH and the installer's [Run]
/// section starts the app on a silent upgrade. These tests keep the client and installer/CleanMyWindows.iss in step.</summary>
public sealed class UpdateRelaunchTests
{
    [Fact]
    public void The_updater_runs_setup_silently_and_asks_it_to_start_the_app_again()
    {
        var args = new UpdateOptions().InstallerArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("/SILENT", args);
        Assert.Contains("/NORESTART", args);
        Assert.Contains(UpdateOptions.RelaunchSwitch, args);
        Assert.Equal("/RELAUNCH", UpdateOptions.RelaunchSwitch);
    }

    [Fact]
    public void The_installer_starts_the_app_after_a_silent_upgrade_or_on_relaunch()
    {
        var iss = Iss();
        var run = Section(iss, "Run");

        // Interactive installs keep the "Launch" box on the last page.
        Assert.Matches(@"Flags:\s*nowait postinstall skipifsilent runasoriginaluser", run);

        // The silent relaunch: not a postinstall box, not skipped when silent, run as the user, behind ShouldRelaunch.
        var relaunch = run.Split('\n').Single(l => l.Contains("Check: ShouldRelaunch", StringComparison.Ordinal));
        Assert.StartsWith("Filename: \"{app}\\{#AppExe}\"", relaunch.Trim());
        Assert.Contains("runasoriginaluser", relaunch);
        Assert.Contains("nowait", relaunch);
        Assert.DoesNotContain("postinstall", relaunch);
        Assert.DoesNotContain("skipifsilent", relaunch);

        // The check: silent, and either /RELAUNCH or an upgrade of an existing install (0.2.0 updaters don't pass the
        // switch) that isn't run as SYSTEM.
        var code = Section(iss, "Code");
        Assert.Contains("function ShouldRelaunch(): Boolean;", code);
        Assert.Matches(@"WizardSilent\(\) and \(not HasSwitch\('/NORELAUNCH'\)\) and\s+\(HasSwitch\('" + Regex.Escape(UpdateOptions.RelaunchSwitch) +
            @"'\) or \(IsUpgrade and \(not RunningAsSystem\(\)\)\)\)", code);
        Assert.Contains("function InitializeSetup(): Boolean;", code);
        Assert.Contains("IsUpgrade := FindExistingInstall();", code);
        Assert.Contains(@"Uninstall\{#SetupSetting(""AppId"")}_is1", code);

        // Pascal Script needs every function declared before it is used.
        Assert.True(code.IndexOf("function HasSwitch", StringComparison.Ordinal) < code.IndexOf("function ShouldRelaunch", StringComparison.Ordinal));
        Assert.True(code.IndexOf("function FindExistingInstall", StringComparison.Ordinal) < code.IndexOf("function InitializeSetup", StringComparison.Ordinal));
        Assert.True(code.IndexOf("function RunningAsSystem", StringComparison.Ordinal) < code.IndexOf("function ShouldRelaunch", StringComparison.Ordinal));
        Assert.Single(Regex.Matches(code, @"^function HasSwitch\(", RegexOptions.Multiline));
    }

    [Fact]
    public void A_silent_upgrade_run_as_SYSTEM_does_not_start_the_app()
    {
        // Intune, SCCM and PDQ run setup as LocalSystem; runasoriginaluser would then start the app as SYSTEM in
        // session 0, where nobody sees it. Both the account name and the (untranslated) profile path are checked.
        var code = Section(Iss(), "Code");
        var start = code.IndexOf("function RunningAsSystem(): Boolean;", StringComparison.Ordinal);
        Assert.True(start >= 0, "RunningAsSystem missing");
        var body = code[start..code.IndexOf("end;", start, StringComparison.Ordinal)];
        Assert.Contains("CompareText(GetUserNameString(), 'SYSTEM') = 0", body);
        Assert.Contains(@"Pos('\config\systemprofile', Lowercase(ExpandConstant('{userappdata}'))) > 0", body);
    }

    [Fact]
    public void The_release_workflow_installs_without_starting_the_app()
    {
        // Start-Process -Wait waits for every process setup starts; an app left running in the tray would hang the job.
        var yml = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "release.yml"));
        var setupRuns = yml.Split('\n').Where(l => l.Contains("Start-Process $setup", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, setupRuns.Count);
        Assert.All(setupRuns, l => Assert.Contains("'/NORELAUNCH'", l));
    }

    [Fact]
    public void The_installer_no_longer_says_the_app_runs_on_example_data()
    {
        var iss = Iss();
        Assert.DoesNotContain("example data", iss, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("changes that need administrator rights stay off until this is fixed", iss);
    }

    private static string Section(string iss, string name)
    {
        var start = iss.IndexOf("\n[" + name + "]", StringComparison.Ordinal);
        Assert.True(start >= 0, $"[{name}] section missing");
        var next = iss.IndexOf("\n[", start + 1, StringComparison.Ordinal);
        // [Code] is last and contains '[' in Pascal; only stop at a line that is a section header.
        while (next >= 0 && !Regex.IsMatch(iss[(next + 1)..Math.Min(iss.Length, next + 40)], @"^\[[A-Za-z]+\]\s"))
            next = iss.IndexOf("\n[", next + 1, StringComparison.Ordinal);
        return next < 0 ? iss[start..] : iss[start..next];
    }

    private static string Iss() => File.ReadAllText(Path.Combine(RepoRoot(), "installer", "CleanMyWindows.iss")).Replace("\r\n", "\n");

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "installer", "CleanMyWindows.iss"))) return d.FullName;
        throw new InvalidOperationException("repository root not found");
    }
}
