using Microsoft.Extensions.DependencyInjection;
using Spruce.Client.Helper;
using Spruce.Client.Platform;
using Spruce.Client.Services;
using Spruce.Client.State;
using Spruce.Core.Cleanup;
using Spruce.Core.Abstractions;
using Spruce.Core.Tests.Fakes;
using Spruce.Ipc;
using Spruce.Presentation.Services;
using Spruce.Presentation.ViewModels;
using M = Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

public class PlumbingTests
{
    [Fact]
    public void Availability_running_with_hello_is_available()
    {
        var s = HelperAvailability.Evaluate(HelperState.Running, new HelloResult(IpcConstants.ProtocolVersion, "1.0", ["tweaks"], true), null);
        Assert.True(s.IsAvailable);
        Assert.False(s.UseDemo);
        Assert.True(s.Has("tweaks"));
        Assert.Null(s.BannerText);
    }

    [Theory]
    [InlineData(HelperState.NotInstalled, HelperState.NotInstalled, "isn't installed")]
    [InlineData(HelperState.Stopped, HelperState.Stopped, "stopped")]
    [InlineData(HelperState.Pending, HelperState.Pending, "starting")]
    [InlineData(HelperState.Running, HelperState.Unreachable, "couldn't reach")]
    public void Availability_falls_back_to_demo_with_a_banner(HelperState service, HelperState expected, string text)
    {
        var s = HelperAvailability.Evaluate(service, null, new IOException());
        Assert.Equal(expected, s.State);
        Assert.True(s.UseDemo);
        Assert.Contains(text, s.BannerText);
    }

    [Fact]
    public void Availability_names_a_version_mismatch()
    {
        var e = HelperErrors.Unavailable(new HelperException(IpcErrorCode.VersionMismatch, "v"));
        Assert.Contains("different version", HelperAvailability.Evaluate(HelperState.Running, null, e).BannerText);
    }

    [Fact]
    public async Task Connection_down_throws_unavailable_then_reconnects()
    {
        await using var helper = new FakeHelper { Down = true };
        var clock = new FakeClock(DateTimeOffset.UnixEpoch);
        await using var conn = helper.Connection(clock);
        var e = await Assert.ThrowsAsync<HelperUnavailableException>(() => conn.HelloAsync(default));
        Assert.Equal(HelperErrors.UnavailableText, e.Message);

        helper.Down = false;
        clock.Advance(HelperConnection.RetryAfter);
        helper.Handle = (_, _) => Task.FromResult<HelperResult>(new RunListResult([]));
        var hello = await conn.HelloAsync(default);
        Assert.Equal("9.9.9", hello.HelperVersion);
        await conn.CallAsync((c, t) => c.ListRunsAsync(t), default);
        await conn.CallAsync((c, t) => c.ListRunsAsync(t), default);
        Assert.Equal(1, helper.Connects);
    }

    [Fact]
    public async Task Failed_connect_fails_at_once_until_the_back_off_ends()
    {
        await using var helper = new FakeHelper { Down = true };
        var clock = new FakeClock(DateTimeOffset.UnixEpoch);
        await using var conn = helper.Connection(clock);
        var connects = 0;
        var counting = new HelperConnection(_ =>
        {
            connects++;
            return Task.FromException<(HelperClient, HelloResult)>(new IOException("pipe not found"));
        }, clock);
        await using (counting)
        {
            await Assert.ThrowsAsync<HelperUnavailableException>(() => counting.HelloAsync(default));
            clock.Advance(HelperConnection.RetryAfter - TimeSpan.FromSeconds(1));
            var again = await Assert.ThrowsAsync<HelperUnavailableException>(() => counting.CallAsync((c, t) => c.ListRunsAsync(t), default));
            Assert.Equal(HelperErrors.UnavailableText, again.Message);
            Assert.Equal(1, connects);                       // no second wait for the pipe
            clock.Advance(TimeSpan.FromSeconds(1));
            await Assert.ThrowsAsync<HelperUnavailableException>(() => counting.HelloAsync(default));
            Assert.Equal(2, connects);                       // tried again after the back-off
        }

        // A helper that comes up is picked up by the first call after the back-off.
        await Assert.ThrowsAsync<HelperUnavailableException>(() => conn.HelloAsync(default));
        helper.Down = false;
        await Assert.ThrowsAsync<HelperUnavailableException>(() => conn.HelloAsync(default));
        Assert.Equal(0, helper.Connects);
        clock.Advance(HelperConnection.RetryAfter);
        Assert.Equal("9.9.9", (await conn.HelloAsync(default)).HelperVersion);
        Assert.Equal(1, helper.Connects);
    }

    [Theory]
    [InlineData(IpcErrorCode.Busy, "already making another change")]
    [InlineData(IpcErrorCode.Expired, "Scan again")]
    [InlineData(IpcErrorCode.NotAllowed, "the helper said no")]
    public async Task Connection_turns_helper_errors_into_sentences(IpcErrorCode code, string text)
    {
        await using var helper = new FakeHelper { Handle = (_, _) => throw new HelperException(code, "the helper said no") };
        await using var conn = helper.Connection();
        var e = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => conn.CallAsync((c, t) => c.ListRunsAsync(t), default));
        Assert.Contains(text, e.Message);
    }

    [Fact]
    public async Task Restore_point_failure_has_its_own_exception()
    {
        await using var helper = new FakeHelper { Handle = (_, _) => throw new HelperException(IpcErrorCode.RestorePointFailed, "x") };
        await using var conn = helper.Connection();
        await Assert.ThrowsAsync<RestorePointFailedException>(() => conn.CallAsync((c, t) => c.ListRunsAsync(t), default));
    }

    [Fact]
    public void Held_paths_map_back_to_their_original_place()
    {
        var run = Path.Combine(Path.GetTempPath(), "run1");
        Assert.Equal(@"C:\Users\bob\x.tmp", HoldingStore.OriginalPathOf(run, Path.Combine(run, "C", "Users", "bob", "x.tmp")));
        Assert.Equal(@"\\srv\share\x", HoldingStore.OriginalPathOf(run, Path.Combine(run, "UNC", "srv", "share", "x")));
        Assert.Null(HoldingStore.OriginalPathOf(run, Path.Combine(run, "x.tmp")));
        Assert.Null(HoldingStore.OriginalPathOf(run, Path.Combine(run, "foo", "x.tmp")));
        Assert.Null(HoldingStore.OriginalPathOf(run, Path.Combine(Path.GetTempPath(), "other", "C", "x")));
    }

    [Fact]
    public void Holding_store_lists_sealed_runs_and_purges_expired_ones()
    {
        var root = Path.Combine(Path.GetTempPath(), "spruce-hold-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HoldingStore(root);
            var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
            var a = store.NewRun(now);
            store.Seal(a, new HoldingStore.Manifest(now, now.AddDays(7), 100, 2));
            var b = store.NewRun(now.AddDays(-10));
            store.Seal(b, new HoldingStore.Manifest(now.AddDays(-10), now.AddDays(-3), 50, 1));
            var empty = store.NewRun(now);
            store.Seal(empty, new HoldingStore.Manifest(now, now.AddDays(7), 0, 0));

            var list = store.List(now);
            Assert.Equal(Path.GetFileName(a), Assert.Single(list).Id);
            Assert.False(Directory.Exists(b));
            Assert.False(Directory.Exists(empty));
            Assert.Throws<InvalidOperationException>(() => store.Restore("../x"));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void A_hold_that_was_never_sealed_is_kept_and_listed_not_purged()
    {
        var root = Path.Combine(Path.GetTempPath(), "spruce-hold-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HoldingStore(root);
            var now = DateTimeOffset.UtcNow;
            var run = store.NewRun(now);
            var held = Path.Combine(run, "C", "Users", "bob", "x.tmp");
            Directory.CreateDirectory(Path.GetDirectoryName(held)!);
            File.WriteAllBytes(held, new byte[42]);
            // Cancelled or crashed before Seal: no manifest. Two days later it must still be there and restorable.
            var listed = Assert.Single(store.List(now.AddDays(2)));
            Assert.Equal(1, listed.ItemCount);
            Assert.True(File.Exists(held));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void Restore_uses_the_recorded_original_name_not_the_renamed_held_copy()
    {
        // The hold mirrors real Windows paths (<run>\C\Users\...), so the put-back itself only runs on Windows.
        if (!OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "spruce-hold-tests", Guid.NewGuid().ToString("N"));
        var home = Path.Combine(root, "home");
        try
        {
            var store = new HoldingStore(Path.Combine(root, "hold"), restoreRefusal: _ => null);
            var now = DateTimeOffset.UtcNow;
            var run = store.NewRun(now);
            var original = Path.Combine(home, "x.tmp");
            var heldRel = Path.Combine(original[..1], Path.GetDirectoryName(original)![3..], "x (2).tmp");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(run, heldRel))!);
            File.WriteAllBytes(Path.Combine(run, heldRel), new byte[7]);
            store.Seal(run, new HoldingStore.Manifest(now, now.AddDays(7), 7, 1, [new HoldingStore.HeldFile(original, heldRel)]));

            var r = store.Restore(Path.GetFileName(run));
            Assert.Equal(1, r.Restored);
            Assert.True(File.Exists(original));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void A_manifest_cannot_send_a_held_file_to_another_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "spruce-hold-tests", Guid.NewGuid().ToString("N"));
        var elsewhere = Path.Combine(root, "elsewhere");
        try
        {
            var store = new HoldingStore(Path.Combine(root, "hold"), restoreRefusal: _ => null);
            var now = DateTimeOffset.UtcNow;
            var run = store.NewRun(now);
            var heldRel = Path.Combine("C", "Users", "bob", "AppData", "Local", "Temp", "x.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(run, heldRel))!);
            File.WriteAllBytes(Path.Combine(run, heldRel), new byte[7]);
            // Any program the user runs can rewrite the manifest: it names a different folder for the file.
            var planted = Path.Combine(elsewhere, "x.dll");
            store.Seal(run, new HoldingStore.Manifest(now, now.AddDays(7), 7, 1, [new HoldingStore.HeldFile(planted, heldRel)]));

            var r = store.Restore(Path.GetFileName(run));
            Assert.Equal(0, r.Restored);
            Assert.Equal(1, r.Failed);
            Assert.False(File.Exists(planted));
            Assert.True(File.Exists(Path.Combine(run, heldRel)));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void Restore_puts_nothing_back_where_the_refusal_says_no()
    {
        var root = Path.Combine(Path.GetTempPath(), "spruce-hold-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var asked = new List<string>();
            foreach (var store in new[]
                     {
                         new HoldingStore(Path.Combine(root, "a")), // no refusal given: nothing goes back
                         new HoldingStore(Path.Combine(root, "b"), p => { asked.Add(p); return "not a cleaned folder"; }),
                     })
            {
                var now = DateTimeOffset.UtcNow;
                var run = store.NewRun(now);
                var heldRel = Path.Combine("C", "Windows", "System32", "x.dll");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(run, heldRel))!);
                File.WriteAllBytes(Path.Combine(run, heldRel), new byte[3]);
                store.Seal(run, new HoldingStore.Manifest(now, now.AddDays(7), 3, 1));

                var r = store.Restore(Path.GetFileName(run));
                Assert.Equal((0, 1), (r.Restored, r.Failed));
                Assert.True(File.Exists(Path.Combine(run, heldRel)));
            }
            Assert.Equal(@"C:\Windows\System32\x.dll", Assert.Single(asked));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void Expired_holds_are_kept_when_the_clock_jumped_forward()
    {
        var root = Path.Combine(Path.GetTempPath(), "spruce-hold-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HoldingStore(root);
            var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
            var a = store.NewRun(now);
            store.Seal(a, new HoldingStore.Manifest(now, now.AddDays(7), 100, 2));
            Assert.Single(store.List(now));

            // A bad time sync moves the clock 60 days ahead: the hold has "expired", but it stays for the grace week.
            var jumped = now.AddDays(60);
            var kept = Assert.Single(store.List(jumped));
            Assert.Equal(jumped + PurgeClock.Grace, kept.ExpiresAt);
            Assert.True(Directory.Exists(a));

            // Once the grace week has really passed, it goes.
            Assert.Empty(store.List(jumped + PurgeClock.Grace + TimeSpan.FromMinutes(1)));
            Assert.False(Directory.Exists(a));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void An_unreadable_manifest_with_no_files_is_not_deleted()
    {
        var root = Path.Combine(Path.GetTempPath(), "spruce-hold-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HoldingStore(root);
            var now = DateTimeOffset.UtcNow;
            var run = store.NewRun(now.AddDays(-3));
            File.WriteAllText(Path.Combine(run, HoldingStore.ManifestName), "{ half-written");
            Directory.SetCreationTimeUtc(run, now.AddDays(-3).UtcDateTime);
            store.List(now);
            Assert.True(Directory.Exists(run));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void Local_history_round_trips_and_marks_undone()
    {
        var path = Path.Combine(Path.GetTempPath(), "spruce-hist-tests", Guid.NewGuid().ToString("N"), "history.json");
        var h = new LocalHistory(path);
        h.Add(new LocalHistoryRecord("a", DateTimeOffset.UtcNow, M.ModuleId.Cleanup, "t", "d", UndoKind.HeldCleanup, "run1", false));
        var again = new LocalHistory(path);
        Assert.True(again.Find("a")!.CanUndo);
        again.MarkUndone("a");
        Assert.True(new LocalHistory(path).Find("a")!.Undone);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Winget_export_parse()
    {
        var ids = WingetInventory.Parse("""{"Sources":[{"Packages":[{"PackageIdentifier":"Git.Git"},{"PackageIdentifier":"Mozilla.Firefox"}]},{"Packages":[]}]}""");
        Assert.Equal(2, ids.Count);
        Assert.Contains("git.git", ids);
        Assert.Empty(WingetInventory.Parse("not json"));
        Assert.Empty(WingetInventory.Parse("{}"));
    }

    [Fact]
    public void Startup_undo_args_round_trip()
    {
        Assert.Equal(("run:x:y", true), StartupUndo.Parse(StartupUndo.Make("run:x:y", true)));
        Assert.Equal(("a", false), StartupUndo.Parse(StartupUndo.Make("a", false)));
    }

    [Fact]
    public void Protection_maps_only_active_threats_and_strips_prefix()
    {
        var now = DateTimeOffset.UtcNow;
        var t = ClientProtectionService.MapThreats(
        [
            new ThreatInfo(5, "Trojan:Win32/X", "Severe", [@"file:_C:\Users\bob\bad.exe"], true),
            new ThreatInfo(6, "Old", "Low", [], false),
        ], now);
        var one = Assert.Single(t);
        Assert.Equal("5", one.Id);
        Assert.Equal(@"C:\Users\bob\bad.exe", one.Path);

        var s = ClientProtectionService.Map(new DefenderStatusResult(true, false, null, "1.2", null));
        Assert.False(s.RealTimeOn);
    }

    [Fact]
    public void Mapping_helpers()
    {
        Assert.Equal("app-caches", Mapping.Slug("App caches"));
        Assert.Equal("logs-crash-reports", Mapping.Slug("Logs & crash reports"));
        Assert.True(Mapping.NeedsRestart(RestartKind.Reboot));
        Assert.False(Mapping.NeedsRestart(RestartKind.None));
        Assert.Equal(M.StartupImpact.High, ClientPerformanceService.Impact("High"));
        Assert.True(ClientPerformanceService.IsPerUser(StartupSource.RunKeyUser));
        Assert.False(ClientPerformanceService.IsPerUser(StartupSource.RunKeyMachine));
    }

    [Fact]
    public async Task AddSpruceClient_resolves_every_service()
    {
        var sys = new Core.Tests.Fakes.FakeSystem();
        await using var helper = new FakeHelper();
        var data = Path.Combine(Path.GetTempPath(), "spruce-di-tests", Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection();
        services.AddSingleton(sys.AllServices);
        services.AddSingleton<IHelperConnection>(helper.Connection());
        services.AddSpruceClient(new ClientOptions { DataDirectory = data, CatalogDirectory = Path.Combine(AppContext.BaseDirectory, "catalog") });
        await using var sp = services.BuildServiceProvider();

        var all = sp.GetRequiredService<SpruceServices>();
        Assert.IsType<ClientScanService>(all.Scan);
        Assert.IsType<ClientHistoryService>(sp.GetRequiredService<IHistoryService>());
        Assert.NotEmpty(sp.GetRequiredService<ClientRuntime>().Catalog.Junk);
        try { Directory.Delete(data, true); } catch (DirectoryNotFoundException) { }
    }
}

public class FilesTests
{
    [Fact]
    public void Space_lens_refuses_system_and_profile_roots()
    {
        var fs = new Core.Tests.Fakes.FakeFileSystem();
        Assert.NotNull(ClientSpaceLensService.Refusal(fs, @"C:\"));
        Assert.NotNull(ClientSpaceLensService.Refusal(fs, @"C:\Windows\System32"));
        Assert.NotNull(ClientSpaceLensService.Refusal(fs, @"C:\Users"));
        Assert.NotNull(ClientSpaceLensService.Refusal(fs, @"C:\Users\bob"));
        Assert.NotNull(ClientSpaceLensService.Refusal(fs, @"C:\Users\bob\AppData\Local"));
        Assert.NotNull(ClientSpaceLensService.Refusal(fs, @"C:\Users\bob\AppData\Local\Clean My Windows\Holding"));
        Assert.NotNull(ClientSpaceLensService.Refusal(fs, @"C:\Users\bob\Videos\*other"));
        Assert.Null(ClientSpaceLensService.Refusal(fs, @"C:\Users\bob\Videos\big.mkv"));
        Assert.Null(ClientSpaceLensService.Refusal(fs, @"C:\Users\bob\AppData\Local\SomeApp\cache.bin"));
    }

    [Fact]
    public async Task Clutter_recycles_only_listed_files_and_records_history()
    {
        await using var env = new TestEnv();
        env.Rt.ClutterListed.Add(@"C:\Users\bob\Downloads\setup.exe", 5000);
        var svc = new ClientClutterService(env.Rt);

        var bytes = await svc.MoveToRecycleBinAsync(["f:C:\\Users\\bob\\Downloads\\setup.exe", "f:C:\\Windows\\notepad.exe"], default);

        Assert.Equal(5000, bytes);
        Assert.Equal([@"C:\Users\bob\Downloads\setup.exe"], env.Recycle.Moved);
        Assert.Contains(env.Rt.History.All(), h => h.Module == M.ModuleId.Clutter);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => svc.MoveToRecycleBinAsync(["f:C:\\Windows\\notepad.exe"], default));
    }

    [Fact]
    public async Task Clutter_downloads_tab_preselects_installers()
    {
        await using var env = new TestEnv();
        var old = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        env.Sys.Files.AddFile(@"C:\Users\bob\Downloads\setup.exe", 80_000_000, old, old);
        env.Sys.Files.AddFile(@"C:\Users\bob\Downloads\notes.pdf", 1_000_000, old, old);

        var cats = await new ClientClutterService(env.Rt).ScanAsync(M.ClutterTab.Downloads, null, default);

        var items = cats.SelectMany(c => c.Items).ToList();
        Assert.Contains(items, i => i.Id.EndsWith("setup.exe", StringComparison.Ordinal) && i.Selected);
        Assert.All(items, i => Assert.StartsWith("f:", i.Id));
    }
}
