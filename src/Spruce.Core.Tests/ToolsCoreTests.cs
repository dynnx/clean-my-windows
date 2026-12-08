using System.Text;
using Spruce.Core.Abstractions;
using Spruce.Core.Journal;
using Spruce.Core.Tests.Fakes;
using Spruce.Core.Tools;

namespace Spruce.Core.Tests;

/// <summary>My Tools, the platform-neutral parts: console decoding, the hosts file, DNS commands and providers, powercfg
/// parsing, the safe registry cleaner, the shadow copy rule, and journal undo of the new step states.</summary>
public sealed class ToolsCoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spruce-tools-tests", Guid.NewGuid().ToString("N"));

    public ToolsCoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ── console output ──

    [Fact]
    public void Utf16_output_from_sfc_is_decoded_and_redraws_are_collapsed()
    {
        var sb = new StringBuilder("\r\nBeginning system scan.\r\n");
        for (var p = 0; p <= 100; p++) sb.Append($"\rVerification {p}% complete.");
        sb.Append("\r\n\r\n\r\nWindows Resource Protection did not find any integrity violations.\r\n");
        var bytes = Encoding.Unicode.GetBytes(sb.ToString());
        var d = new ConsoleOutputDecoder();
        var lines = new List<string>();
        // Split at odd offsets so characters are cut in half between reads.
        for (var i = 0; i < bytes.Length; i += 7) lines.AddRange(d.Feed(bytes.AsSpan(i, Math.Min(7, bytes.Length - i))));
        lines.AddRange(d.Flush());

        Assert.True(d.IsUtf16);
        Assert.Equal("Beginning system scan.", lines[0]);
        var progress = lines.Where(l => l.StartsWith("Verification", StringComparison.Ordinal)).ToList();
        Assert.InRange(progress.Count, 10, 12);
        Assert.Equal("Verification 100% complete.", progress[^1]);
        Assert.Equal("Windows Resource Protection did not find any integrity violations.", lines[^1]);
        Assert.DoesNotContain(lines.Zip(lines.Skip(1)), p => p.First.Length == 0 && p.Second.Length == 0); // blank runs collapsed
        Assert.Equal(100, d.LastPercent);
    }

    [Fact]
    public void Dism_progress_bar_is_collapsed_by_percentage()
    {
        var sb = new StringBuilder("Deployment Image Servicing and Management tool\r\n");
        for (var p = 0.0; p <= 100; p += 0.5)
            sb.Append('\r').Append('[').Append(new string('=', (int)(p / 2))).Append(p.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append("%]");
        sb.Append("\r\nThe operation completed successfully.\r\n");
        var d = new ConsoleOutputDecoder();
        var lines = d.Feed(Encoding.ASCII.GetBytes(sb.ToString())).Concat(d.Flush()).ToList();
        var bars = lines.Count(l => l.StartsWith('['));
        Assert.InRange(bars, 10, 12);
        Assert.Equal("The operation completed successfully.", lines[^1]);
    }

    [Fact]
    public void Percent_is_read_from_the_last_number_before_a_percent_sign()
    {
        Assert.Equal(45, ConsoleOutputDecoder.PercentOf("Verification 45% complete."));
        Assert.Equal(62.5, ConsoleOutputDecoder.PercentOf("[=====   62.5%   ]"));
        Assert.Null(ConsoleOutputDecoder.PercentOf("No numbers here"));
    }

    // ── hosts ──

    private const string SampleHosts =
        "# Copyright (c) 1993-2009 Microsoft Corp.\r\n#\r\n#      102.54.94.97     rhino.acme.com          # source server\r\n" +
        "#\t127.0.0.1       localhost\r\n\r\n0.0.0.0 ads.example.com tracker.example.com # blocked\r\n::1 localhost6\r\nnot a valid line\r\n";

    [Fact]
    public void Hosts_entries_and_disabled_entries_are_read_and_comment_lines_kept()
    {
        var records = HostsFile.Parse(SampleHosts);
        Assert.Contains(records, r => r is { Address: "102.54.94.97", Host: "rhino.acme.com", Enabled: false, Comment: "source server" });
        Assert.Contains(records, r => r is { Address: "127.0.0.1", Host: "localhost", Enabled: false });
        Assert.Contains(records, r => r is { Address: "0.0.0.0", Host: "tracker.example.com", Enabled: true, Comment: "blocked" });
        Assert.Contains(records, r => r is { Address: "::1", Host: "localhost6", Enabled: true });
        var kept = HostsFile.KeptLines(SampleHosts);
        Assert.Contains("# Copyright (c) 1993-2009 Microsoft Corp.", kept);
        Assert.Contains("not a valid line", kept);
        Assert.DoesNotContain(kept, l => l.Contains("rhino", StringComparison.Ordinal));
    }

    [Fact]
    public void Hosts_round_trip_keeps_comments_and_entries()
    {
        var records = HostsFile.Parse(SampleHosts);
        var text = HostsFile.Render(HostsFile.KeptLines(SampleHosts), records);
        Assert.StartsWith("# Copyright", text, StringComparison.Ordinal);
        Assert.Equal(records, HostsFile.Parse(text));
        Assert.Contains("0.0.0.0\tads.example.com\t# blocked\r\n", text, StringComparison.Ordinal);
        Assert.Contains("# 127.0.0.1\tlocalhost\r\n", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.2.3.4", true)]
    [InlineData("::1", true)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("1.2.3", false)]
    [InlineData("1", false)]
    [InlineData("fe80::1%12", false)]
    [InlineData("[::1]", false)]
    [InlineData("1.2.3.4 evil", false)]
    [InlineData("", false)]
    public void Hosts_addresses_must_be_ip_literals(string address, bool ok) => Assert.Equal(ok, HostsFile.IsValidAddress(address));

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("ads.example-network.net", true)]
    [InlineData("-bad.example", false)]
    [InlineData("bad-.example", false)]
    [InlineData("two words", false)]
    [InlineData("tab\there", false)]
    [InlineData("hash#here", false)]
    [InlineData("new\nline", false)]
    [InlineData("under_score", false)]
    [InlineData("1.2.3.4", false)]
    [InlineData("", false)]
    public void Hosts_names_must_be_rfc1123(string host, bool ok) => Assert.Equal(ok, HostsFile.IsValidHost(host));

    [Fact]
    public void Hosts_validation_refuses_bad_notes_and_too_many_entries()
    {
        Assert.Null(HostsFile.Validate([new HostsRecord("0.0.0.0", "a.example", true, "fine note")]));
        Assert.NotNull(HostsFile.Validate([new HostsRecord("0.0.0.0", "a.example", true, "two\nlines")]));
        Assert.NotNull(HostsFile.Validate([new HostsRecord("0.0.0.0", "a.example", true, new string('x', 201))]));
        Assert.NotNull(HostsFile.Validate(Enumerable.Range(0, 2001).Select(i => new HostsRecord("0.0.0.0", $"h{i}.example", true)).ToList()));
    }

    // ── DNS ──

    [Fact]
    public void Dns_commands_use_the_interface_index_and_fixed_verbs()
    {
        var set = DnsCommands.Build(12, ipv6: false, automatic: false, ["1.1.1.1", "1.0.0.1"]);
        Assert.Equal(["interface", "ipv4", "set", "dnsservers", "name=12", "source=static", "address=1.1.1.1", "register=primary", "validate=no"], set[0]);
        Assert.Equal(["interface", "ipv4", "add", "dnsservers", "name=12", "address=1.0.0.1", "index=2", "validate=no"], set[1]);
        Assert.Equal(["interface", "ipv6", "set", "dnsservers", "name=7", "source=dhcp"], Assert.Single(DnsCommands.Build(7, true, true, [])));
        Assert.Throws<ArgumentException>(() => DnsCommands.Build(12, ipv6: false, automatic: false, ["2606:4700:4700::1111"]));
        Assert.Throws<ArgumentException>(() => DnsCommands.Build(12, ipv6: false, automatic: false, ["1.1.1.1 & calc"]));
    }

    [Fact]
    public void Dns_providers_are_recognised_from_their_servers()
    {
        Assert.Equal(DnsProviders.Cloudflare, DnsProviders.Identify(["1.1.1.1", "1.0.0.1"], ["2606:4700:4700:0::1111"]));
        Assert.Equal(DnsProviders.Quad9, DnsProviders.Identify(["9.9.9.9"], []));
        Assert.Null(DnsProviders.Identify(["1.1.1.1", "8.8.8.8"], []));
        Assert.Null(DnsProviders.Identify(["192.168.1.1"], []));
        Assert.Null(DnsProviders.Identify([], []));
    }

    // ── powercfg ──

    private const string QhOutput = """
        Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)
          GUID Alias: SCHEME_BALANCED
          Subgroup GUID: 54533251-82be-4824-96c1-47b60b740d00  (Processor power management)
            GUID Alias: SUB_PROCESSOR
            Power Setting GUID: 0cc5b647-c1df-4637-891a-dec35c318583  (Processor performance core parking min cores)
              GUID Alias: CPMINCORES
              Minimum Possible Setting: 0x00000000
              Maximum Possible Setting: 0x00000064
              Possible Settings increment: 0x00000001
              Possible Settings units: %
            Current AC Power Setting Index: 0x00000032
            Current DC Power Setting Index: 0x0000000a
        """;

    [Fact]
    public void Powercfg_values_are_read_by_position_not_by_label()
    {
        var v = PowercfgSettings.ParseQuery(QhOutput)!;
        Assert.Equal(50u, v.Ac);
        Assert.Equal(10u, v.Dc);
        Assert.Equal(0u, v.Min);
        Assert.Equal(100u, v.Max);
        Assert.Null(PowercfgSettings.ParseQuery("Invalid Parameters -- try \"/?\" for help"));
    }

    [Fact]
    public void Powercfg_list_gives_each_scheme_guid_and_name_whatever_the_language()
    {
        const string list = "Existing Power Schemes (* Active)\r\n-----------------------------------\r\n"
            + "Energieschema-GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Ausbalanciert)\r\n"
            + "Energieschema-GUID: E6A66B66-D6DF-666D-AA66-66F66666EB66  (Bitsum Highest Performance) *\r\n";
        var schemes = PowercfgSettings.ParseList(list);
        Assert.Equal(
            [new PowerScheme("381b4222-f694-41f0-9685-ff5bb260df2e", "Ausbalanciert"), new PowerScheme("e6a66b66-d6df-666d-aa66-66f66666eb66", "Bitsum Highest Performance")],
            schemes);
        Assert.Empty(PowercfgSettings.ParseList("Invalid Parameters"));
    }

    [Fact]
    public async Task Powercfg_set_writes_the_ac_index_and_reapplies_the_active_scheme()
    {
        var runner = new FakeProcessRunner();
        runner.Handler = (_, args) => args[0] == "/getactivescheme"
            ? new ProcessResult(0, "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)", "")
            : new ProcessResult(0, "", "");
        var p = new PowercfgSettings(runner, @"C:\Windows\System32\powercfg.exe");
        await p.SetAcAsync("381b4222-f694-41f0-9685-ff5bb260df2e", PowercfgSettings.SubProcessor, PowercfgSettings.CpMinCores, 100, CancellationToken.None);
        var lines = runner.CommandLines();
        Assert.Contains(@"C:\Windows\System32\powercfg.exe /setacvalueindex 381b4222-f694-41f0-9685-ff5bb260df2e 54533251-82be-4824-96c1-47b60b740d00 0cc5b647-c1df-4637-891a-dec35c318583 100", lines);
        Assert.Contains(@"C:\Windows\System32\powercfg.exe /setactive 381b4222-f694-41f0-9685-ff5bb260df2e", lines);
        await Assert.ThrowsAsync<ArgumentException>(() => p.SetAcAsync("SCHEME_CURRENT & calc", "SUB_PROCESSOR", "CPMINCORES", 1, CancellationToken.None));
    }

    // ── registry cleaner ──

    private const string Uninstall = RegistryCleaner.UninstallKey;

    private static (FakeRegistry Reg, FakeFileSystem Files) Machine()
    {
        var reg = new FakeRegistry();
        var files = new FakeFileSystem();
        files.AddDirectory(@"C:\Program Files");
        files.AddFile(@"C:\Program Files\Present\uninst.exe");
        files.AddFile(@"C:\Windows\System32\msiexec.exe");
        void Entry(RegHive hive, string root, string key, params (string Name, RegValue Value)[] values)
        {
            foreach (var (n, v) in values) reg.SetValue(hive, root + "\\" + key, n, v);
        }
        RegValue S(string s) => new(RegValueKind.String, s);
        RegValue D(uint u) => new(RegValueKind.DWord, u);
        Entry(RegHive.HKLM, Uninstall, "Gone", ("DisplayName", S("Gone App")), ("UninstallString", S(@"""C:\Program Files\Gone\uninst.exe"" /S")));
        Entry(RegHive.HKLM, Uninstall, "Present", ("DisplayName", S("Present App")), ("UninstallString", S(@"C:\Program Files\Present\uninst.exe")));
        Entry(RegHive.HKLM, Uninstall, "SysComp", ("UninstallString", S(@"C:\Program Files\Gone2\u.exe")), ("SystemComponent", D(1)));
        Entry(RegHive.HKLM, Uninstall, "{11111111-2222-3333-4444-555555555555}", ("UninstallString", S("MsiExec.exe /X{11111111-2222-3333-4444-555555555555}")),
            ("WindowsInstaller", D(1)));
        Entry(RegHive.HKLM, Uninstall, "NoString", ("DisplayName", S("No uninstall")));
        Entry(RegHive.HKLM, Uninstall, "OnUsb", ("UninstallString", S(@"E:\Apps\Thing\uninst.exe")));
        Entry(RegHive.HKCU, Uninstall, "PerUserVar", ("UninstallString", S(@"%LOCALAPPDATA%\Thing\uninst.exe")));
        Entry(RegHive.HKLM, Uninstall, "LocationKept", ("UninstallString", S(@"C:\Program Files\Kept\gone.exe")),
            ("InstallLocation", S(@"C:\Program Files\Present")));
        Entry(RegHive.HKLM, RegistryCleaner.AppPathsKey, "gone.exe", ("", S(@"""C:\Program Files\Gone\gone.exe""")));
        Entry(RegHive.HKLM, RegistryCleaner.AppPathsKey, "here.exe", ("", S(@"C:\Program Files\Present\uninst.exe")));
        return (reg, files);
    }

    [Fact]
    public void Registry_scan_finds_only_certain_leftovers()
    {
        var (reg, files) = Machine();
        var found = RegistryCleaner.Scan(reg, files, null, CancellationToken.None);
        Assert.Equal(2, found.Count);
        Assert.Contains(found, f => f is { Kind: RegistryFindingKind.OrphanedUninstallEntry, Hive: RegHive.HKLM, Title: "Gone App" }
                                    && f.Path == Uninstall + @"\Gone" && f.Missing == @"C:\Program Files\Gone\uninst.exe");
        Assert.Contains(found, f => f is { Kind: RegistryFindingKind.BrokenAppPath, Title: "gone.exe" });
    }

    [Fact]
    public void Registry_finding_is_rechecked_before_it_is_removed()
    {
        var (reg, files) = Machine();
        var gone = RegistryCleaner.Scan(reg, files, null, CancellationToken.None).First(f => f.Kind == RegistryFindingKind.OrphanedUninstallEntry);
        Assert.True(RegistryCleaner.StillBroken(gone, reg, files));
        files.AddFile(@"C:\Program Files\Gone\uninst.exe"); // reinstalled since the scan
        Assert.False(RegistryCleaner.StillBroken(gone, reg, files));
    }

    [Fact]
    public void Wow64_uninstall_entries_expand_program_files_to_the_x86_folder()
    {
        var (reg, files) = Machine();
        files.AddFile(@"C:\Program Files (x86)\Foo\uninst.exe");
        RegValue X(string s) => new(RegValueKind.ExpandString, s);
        // Written by a 32-bit installer: %ProgramFiles% is "C:\Program Files (x86)" for it.
        reg.SetValue(RegHive.HKLM, RegistryCleaner.UninstallKeyWow + @"\Foo", "UninstallString", X(@"""%ProgramFiles%\Foo\uninst.exe"""));
        reg.SetValue(RegHive.HKLM, RegistryCleaner.UninstallKeyWow + @"\Foo", "InstallLocation", X(@"%ProgramFiles%\Foo"));
        files.AddDirectory(@"C:\Program Files (x86)\Foo");
        reg.SetValue(RegHive.HKLM, RegistryCleaner.UninstallKeyWow + @"\Gone32", "UninstallString", X(@"%ProgramFiles%\Gone32\uninst.exe"));
        // The same text in the 64-bit key still means the 64-bit folder.
        reg.SetValue(RegHive.HKLM, Uninstall + @"\Foo64", "UninstallString", X(@"%ProgramFiles%\Foo\uninst.exe"));

        var found = RegistryCleaner.Scan(reg, files, null, CancellationToken.None);
        Assert.DoesNotContain(found, f => f.Path.EndsWith(@"\Foo", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Path == RegistryCleaner.UninstallKeyWow + @"\Gone32" && f.Missing == @"C:\Program Files (x86)\Gone32\uninst.exe");
        Assert.Contains(found, f => f.Path == Uninstall + @"\Foo64" && f.Missing == @"C:\Program Files\Foo\uninst.exe");
    }

    [Fact]
    public void Burn_bundles_are_never_reported_when_their_package_cache_was_emptied()
    {
        var (reg, files) = Machine();
        files.AddDirectory(@"C:\ProgramData");
        RegValue S(string s) => new(RegValueKind.String, s);
        const string Cache = @"""C:\ProgramData\Package Cache\{aaaaaaaa-0000-0000-0000-000000000000}\VC_redist.x64.exe"" /uninstall";
        reg.SetValue(RegHive.HKLM, Uninstall + @"\{aaaaaaaa-0000-0000-0000-000000000000}", "UninstallString", S(Cache));
        reg.SetValue(RegHive.HKLM, Uninstall + @"\{aaaaaaaa-0000-0000-0000-000000000000}", "BundleUpgradeCode",
            new RegValue(RegValueKind.MultiString, new[] { "{bbbbbbbb-0000-0000-0000-000000000000}" }));
        // No bundle values, but the uninstaller sits in the Package Cache: still left alone.
        reg.SetValue(RegHive.HKLM, Uninstall + @"\CacheOnly", "UninstallString", S(Cache));
        reg.SetValue(RegHive.HKLM, Uninstall + @"\ProviderOnly", "UninstallString", S(@"C:\Program Files\Gone3\setup.exe"));
        reg.SetValue(RegHive.HKLM, Uninstall + @"\ProviderOnly", "BundleProviderKey", S("Foo.Bundle"));

        var found = RegistryCleaner.Scan(reg, files, null, CancellationToken.None);
        Assert.Equal(2, found.Count); // only Machine()'s own two leftovers
    }

    [Fact]
    public void Console_text_is_decoded_whole_in_the_programs_encoding()
    {
        const string text = "<!-- \\Mise à jour Foo -->\r\n  <UserId>José</UserId>\r\n  <UserId>José</UserId>\r\n";
        Assert.Equal(text, ConsoleOutputDecoder.DecodeText(System.Text.Encoding.Unicode.GetBytes(text)));
        Assert.Equal(text, ConsoleOutputDecoder.DecodeText([0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes(text)]));
        Assert.Equal(text, ConsoleOutputDecoder.DecodeText([0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(text)]));
        var latin1 = System.Text.Encoding.Latin1;
        Assert.Equal(text, ConsoleOutputDecoder.DecodeText(latin1.GetBytes(text), latin1));
        Assert.Equal("", ConsoleOutputDecoder.DecodeText([]));
    }

    [Theory]
    [InlineData(@"""C:\Program Files\X\un.exe"" /S", @"C:\Program Files\X\un.exe")]
    [InlineData(@"C:\Program Files\X\un.exe /S", @"C:\Program Files\X\un.exe")]
    [InlineData("rundll32 something", null)]
    public void Uninstall_program_is_read_from_the_command_line(string command, string? exe) => Assert.Equal(exe, RegistryCleaner.ExecutableOf(command));

    [Fact]
    public async Task Removed_registry_key_comes_back_with_undo()
    {
        var (reg, files) = Machine();
        var f = RegistryCleaner.Scan(reg, files, null, CancellationToken.None).First(x => x.Kind == RegistryFindingKind.OrphanedUninstallEntry);
        var journal = new UndoJournal(Path.Combine(_dir, "journal"));
        var sys = new FakeSystem { };
        var access = sys.Access with { Registry = reg, Files = files };
        var run = journal.BeginRun("Registry cleaner");
        var prior = RegistryCleaner.Capture(reg, f.Hive, f.Path);
        var entry = journal.AppendStep(run, ToolIds.Registry, f.Title, 0, true, prior, f.Path, new RegistryKeyState(f.Hive, f.Path, false, null, null));
        reg.DeleteKey(f.Hive, f.Path);
        journal.AppendResult(run, entry, true, null, RegistryCleaner.Capture(reg, f.Hive, f.Path));
        journal.EndRun(run);
        Assert.False(reg.KeyExists(f.Hive, f.Path));

        var undo = await journal.UndoRunAsync(run, access);
        Assert.True(undo.Ok);
        Assert.Equal("Gone App", (string)reg.GetValue(f.Hive, f.Path, "DisplayName")!.Data);
    }

    // ── shadow copies ──

    [Fact]
    public void Every_volume_keeps_its_newest_shadow_copy()
    {
        var t = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        ShadowCopy C(string id, string vol, int days) => new(id, vol, null, t.AddDays(days));
        var all = new[] { C("a", "C", 0), C("b", "C", 5), C("c", "C", 2), C("only", "D", 1) };
        var doomed = ShadowCopyPolicy.Deletable(all).Select(s => s.Id).Order().ToList();
        Assert.Equal(["a", "c"], doomed);
        Assert.True(ShadowCopyPolicy.IsNewest(all[1], all));
        Assert.True(ShadowCopyPolicy.IsNewest(all[3], all));
        Assert.Empty(ShadowCopyPolicy.Deletable([C("x", "C", 0)]));
    }

    // ── journal undo of tool states ──

    [Fact]
    public async Task Hosts_file_is_put_back_from_its_copy_on_undo()
    {
        var hosts = Path.Combine(_dir, "hosts");
        var backup = Path.Combine(_dir, "hosts.bak");
        var old = Encoding.UTF8.GetBytes("127.0.0.1 localhost\r\n");
        var next = Encoding.UTF8.GetBytes("0.0.0.0 ads.example\r\n");
        await File.WriteAllBytesAsync(hosts, old);
        await File.WriteAllBytesAsync(backup, old);
        var journal = new UndoJournal(Path.Combine(_dir, "journal"));
        var run = journal.BeginRun("Hosts file");
        var written = new FileState(hosts, null, ToolStates.Sha256Of(next));
        var entry = journal.AppendStep(run, ToolIds.Hosts, "Hosts file", 0, true, new FileState(hosts, backup, ToolStates.Sha256Of(old)), "hosts", written);
        ToolStates.WriteAtomically(hosts, next);
        journal.AppendResult(run, entry, true, null, written);
        journal.EndRun(run);

        var r = await new UndoJournal(Path.Combine(_dir, "journal")).UndoRunAsync(run, new FakeSystem().Access);
        Assert.True(r.Ok);
        Assert.Equal(old, await File.ReadAllBytesAsync(hosts));
    }

    [Fact]
    public async Task Hosts_undo_leaves_a_file_changed_since_alone()
    {
        var hosts = Path.Combine(_dir, "hosts");
        var backup = Path.Combine(_dir, "hosts.bak");
        await File.WriteAllTextAsync(backup, "old");
        await File.WriteAllTextAsync(hosts, "someone else's edit");
        var journal = new UndoJournal(Path.Combine(_dir, "journal"));
        var run = journal.BeginRun("Hosts file");
        var entry = journal.AppendStep(run, ToolIds.Hosts, "Hosts file", 0, true,
            new FileState(hosts, backup, ToolStates.Sha256Of(Encoding.UTF8.GetBytes("old"))), "hosts");
        journal.AppendResult(run, entry, true, null, new FileState(hosts, null, ToolStates.Sha256Of(Encoding.UTF8.GetBytes("ours"))));
        var r = await journal.UndoRunAsync(run, new FakeSystem().Access);
        Assert.False(r.Ok);
        Assert.Equal("someone else's edit", await File.ReadAllTextAsync(hosts));
    }

    private sealed class FakeDns : IDnsSettings
    {
        public Dictionary<string, DnsConfig> Adapters { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int Flushes { get; private set; }
        public IReadOnlyList<DnsConfig> ActiveAdapters() => Adapters.Values.ToList();
        public DnsConfig? Read(string adapterId) => Adapters.GetValueOrDefault(adapterId);
        public Task SetAsync(DnsConfig target, CancellationToken ct)
        {
            Adapters[target.AdapterId] = target;
            return Task.CompletedTask;
        }
        public Task FlushCacheAsync(CancellationToken ct) { Flushes++; return Task.CompletedTask; }
    }

    private sealed class FakePower : IPowerSettings
    {
        public uint Ac { get; set; } = 50;
        public string? ActiveScheme() => "381b4222-f694-41f0-9685-ff5bb260df2e";
        public PowerValue? Query(string scheme, string subgroup, string setting) => new(Ac, Ac, 0, 100);
        public Task SetAcAsync(string scheme, string subgroup, string setting, uint value, CancellationToken ct) { Ac = value; return Task.CompletedTask; }
    }

    [Fact]
    public async Task Dns_and_core_parking_changes_are_undone_from_the_journal()
    {
        var dns = new FakeDns();
        var before = new DnsConfig("{A}", "Ethernet", true, ["192.168.1.1"], true, []);
        dns.Adapters["{A}"] = before;
        var power = new FakePower();
        var access = new FakeSystem().Access with { Dns = dns, Power = power };
        var journal = new UndoJournal(Path.Combine(_dir, "journal"));
        var run = journal.BeginRun("DNS");

        var target = before with { V4Automatic = false, V4Servers = ["1.1.1.1", "1.0.0.1"] };
        var e1 = journal.AppendStep(run, ToolIds.Dns, "DNS", 0, true, DnsState.From(before), "DNS", DnsState.From(target));
        await dns.SetAsync(target, CancellationToken.None);
        journal.AppendResult(run, e1, true, null, DnsState.From(target));

        var prior = new PowerSettingState("381b4222-f694-41f0-9685-ff5bb260df2e", PowercfgSettings.SubProcessor, PowercfgSettings.CpMinCores, 50);
        var e2 = journal.AppendStep(run, ToolIds.CoreParking, "Core parking", 0, true, prior, "parking", prior with { AcValue = 100 });
        power.Ac = 100;
        journal.AppendResult(run, e2, true, null, prior with { AcValue = 100 });
        journal.EndRun(run);

        var r = await journal.UndoRunAsync(run, access);
        Assert.True(r.Ok);
        Assert.True(dns.Adapters["{A}"].V4Automatic);
        Assert.Equal(50u, power.Ac);
        Assert.True(dns.Flushes > 0);
    }

    [Fact]
    public async Task Dns_undo_leaves_an_adapter_changed_since_alone()
    {
        var dns = new FakeDns();
        var before = new DnsConfig("{A}", "Ethernet", true, [], true, []);
        dns.Adapters["{A}"] = before with { V4Automatic = false, V4Servers = ["9.9.9.9"] }; // changed by someone else after our run
        var journal = new UndoJournal(Path.Combine(_dir, "journal"));
        var run = journal.BeginRun("DNS");
        var ours = before with { V4Automatic = false, V4Servers = ["1.1.1.1"] };
        var e = journal.AppendStep(run, ToolIds.Dns, "DNS", 0, true, DnsState.From(before), "DNS");
        journal.AppendResult(run, e, true, null, DnsState.From(ours));
        var r = await journal.UndoRunAsync(run, new FakeSystem().Access with { Dns = dns });
        Assert.False(r.Ok);
        Assert.Equal(["9.9.9.9"], dns.Adapters["{A}"].V4Servers);
    }
}
