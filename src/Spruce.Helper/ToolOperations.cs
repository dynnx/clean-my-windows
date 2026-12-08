using System.Text;
using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;
using Spruce.Core.Journal;
using Spruce.Core.Tools;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>
/// The My Tools operations (docs/HELPER.md §2.4). The client names only a fixed choice (a DNS provider, a percentage, a
/// validated hosts entry list, ids from a scan this helper made); every address, path, key and command line is the
/// helper's own. Each change is journaled like a tweak run, so undoRun puts it back: the previous DNS servers per
/// adapter, the previous CPMINCORES index, the previous hosts file (kept as a copy), every removed registry key with its
/// whole tree and permissions (and a .reg export besides). Deleting shadow copies can't be undone and is not journaled;
/// the session's audit lines record it.
/// </summary>
internal sealed partial class ToolOperations(HelperState state, HelperSystem sys)
{
    internal const string ExpertOff = "Expert mode is off. Turn it on in Settings to use this tool.";
    internal const string RestorePointNeeded =
        "Windows couldn't make a restore point, so nothing was removed. Turn on System Protection for the system drive and try again.";

    // ---- DNS ----

    public async Task<HelperResult> SetDnsAsync(SetDnsRequest r, RequestContext ctx)
    {
        RequireElevatedAdmin(ctx.Client);
        var dns = sys.Access.Dns ?? throw new HelperException(IpcErrorCode.Unsupported, "This helper can't change DNS servers.");
        var provider = r.Provider switch
        {
            DnsChoice.Automatic => null,
            DnsChoice.Cloudflare => DnsProviders.Find(DnsProviders.Cloudflare),
            DnsChoice.Google => DnsProviders.Find(DnsProviders.Google),
            DnsChoice.Quad9 => DnsProviders.Find(DnsProviders.Quad9),
            _ => throw new HelperException(IpcErrorCode.BadRequest, "Unknown DNS provider."),
        };
        var ct = ctx.CancellationToken;
        await BestEffortRestorePointAsync(ctx).ConfigureAwait(false);
        return await JournaledAsync(ctx, async journal =>
        {
            var adapters = dns.ActiveAdapters();
            if (adapters.Count == 0) throw new HelperException(IpcErrorCode.NotFound, "No connected network adapter was found.");
            string? runId = null;
            int changed = 0, failed = 0;
            string? problem = null;
            try
            {
                for (var i = 0; i < adapters.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var a = adapters[i];
                    ctx.Progress.Report(new OperationProgress(i / (double)adapters.Count, "dns", a.Name));
                    var target = provider is null
                        ? a with { V4Automatic = true, V4Servers = [], V6Automatic = true, V6Servers = [] }
                        : a with { V4Automatic = false, V4Servers = provider.V4, V6Automatic = false, V6Servers = provider.V6 };
                    if (ToolStates.SameDns(target, a)) continue;
                    runId ??= journal.BeginRun("DNS", ctx.Client.UserSid);
                    var entry = journal.AppendStep(runId, ToolIds.Dns, "DNS", i, true, DnsState.From(a), $"DNS servers of {a.Name}", DnsState.From(target));
                    try
                    {
                        // netsh is quick and a half-applied adapter is worse than waiting: never killed part-way.
                        await dns.SetAsync(target, CancellationToken.None).ConfigureAwait(false);
                        journal.AppendResult(runId, entry, true, null, Read(dns, a.AdapterId));
                        changed++;
                    }
                    catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException)
                    {
                        // Recorded with what the adapter holds now, so undo still puts back what was there before.
                        journal.AppendResult(runId, entry, false, Short(e.Message), Read(dns, a.AdapterId));
                        failed++;
                        problem ??= Short(e.Message);
                    }
                }
            }
            finally
            {
                if (runId is not null) journal.EndRun(runId);
            }
            if (changed > 0) await dns.FlushCacheAsync(CancellationToken.None).ConfigureAwait(false);
            ctx.Progress.Report(new OperationProgress(1, "dns"));
            return new ToolRunResult(runId ?? "", changed, failed, problem);
        }).ConfigureAwait(false);
    }

    private static DnsState? Read(IDnsSettings dns, string adapterId) => dns.Read(adapterId) is { } c ? DnsState.From(c) : null;

    // ---- core parking ----

    public async Task<HelperResult> SetCoreParkingAsync(SetCoreParkingRequest r, RequestContext ctx)
    {
        RequireElevatedAdmin(ctx.Client);
        var power = sys.Access.Power ?? throw new HelperException(IpcErrorCode.Unsupported, "This helper can't change power settings.");
        var scheme = power.ActiveScheme() ?? throw new HelperException(IpcErrorCode.Failed, "Windows didn't say which power plan is active.");
        var now = power.Query(scheme, PowercfgSettings.SubProcessor, PowercfgSettings.CpMinCores)
            ?? throw new HelperException(IpcErrorCode.Unsupported, "This power plan has no core parking setting.");
        var value = (uint)r.MinCoresPercent;
        if (now.Min is { } min && value < min || now.Max is { } max && value > max)
            throw new HelperException(IpcErrorCode.BadRequest, "That value is outside what this power plan allows.");
        if (now.Ac == value) return new ToolRunResult("", 0, 0);
        await BestEffortRestorePointAsync(ctx).ConfigureAwait(false);
        return await JournaledAsync(ctx, async journal =>
        {
            var runId = journal.BeginRun("Core parking", ctx.Client.UserSid);
            try
            {
                var prior = new PowerSettingState(scheme, PowercfgSettings.SubProcessor, PowercfgSettings.CpMinCores, now.Ac);
                var entry = journal.AppendStep(runId, ToolIds.CoreParking, "Core parking", 0, true, prior, "Cores kept unparked (plugged in)",
                    prior with { AcValue = value });
                try
                {
                    await power.SetAcAsync(scheme, PowercfgSettings.SubProcessor, PowercfgSettings.CpMinCores, value, CancellationToken.None).ConfigureAwait(false);
                }
                catch (InvalidOperationException e)
                {
                    journal.AppendResult(runId, entry, false, Short(e.Message), AfterPower(power, prior));
                    return new ToolRunResult(runId, 0, 1, Short(e.Message));
                }
                journal.AppendResult(runId, entry, true, null, AfterPower(power, prior));
                return new ToolRunResult(runId, 1, 0);
            }
            finally
            {
                journal.EndRun(runId);
            }
        }).ConfigureAwait(false);
    }

    private static PowerSettingState? AfterPower(IPowerSettings power, PowerSettingState prior) =>
        power.Query(prior.Scheme, prior.Subgroup, prior.Setting) is { } v ? prior with { AcValue = v.Ac } : null;

    // ---- hosts ----

    public async Task<HelperResult> WriteHostsAsync(WriteHostsRequest r, RequestContext ctx)
    {
        RequireElevatedAdmin(ctx.Client);
        var records = r.Entries.Select(e => new HostsRecord(e.Address.Trim(), e.Host.Trim(), e.Enabled,
            string.IsNullOrWhiteSpace(e.Comment) ? null : e.Comment.Trim())).ToList();
        if (HostsFile.Validate(records) is { } why) throw new HelperException(IpcErrorCode.BadRequest, why);
        var path = HostsFile.DefaultPath;
        await BestEffortRestorePointAsync(ctx).ConfigureAwait(false);
        return await JournaledAsync(ctx, async journal =>
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReadOnly))
                throw new HelperException(IpcErrorCode.Failed, "The hosts file is marked read-only (often by security software), so it was left as it is.");
            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new HelperException(IpcErrorCode.Failed, "The hosts file is a link to another file, so it was left as it is.");
            var old = info.Exists ? await File.ReadAllBytesAsync(path, ctx.CancellationToken).ConfigureAwait(false) : [];
            var oldText = Decode(old);
            var next = new UTF8Encoding(false).GetBytes(HostsFile.Render(HostsFile.KeptLines(oldText), records));
            if (old.AsSpan().SequenceEqual(next)) return new ToolRunResult("", 0, 0);

            var backupDir = Path.Combine(HelperPaths.BackupsDir, "hosts");
            Directory.CreateDirectory(backupDir);
            var stamp = state.Time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            var backup = Path.Combine(backupDir, $"hosts-{stamp}-{Guid.NewGuid().ToString("N")[..6]}.bak");
            await File.WriteAllBytesAsync(backup, old, CancellationToken.None).ConfigureAwait(false);

            var runId = journal.BeginRun("Hosts file", ctx.Client.UserSid);
            try
            {
                var prior = new FileState(path, backup, ToolStates.Sha256Of(old));
                var written = new FileState(path, null, ToolStates.Sha256Of(next));
                var entry = journal.AppendStep(runId, ToolIds.Hosts, "Hosts file", 0, true, prior, "The hosts file", written);
                try
                {
                    ToolStates.WriteAtomically(path, next);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    journal.AppendResult(runId, entry, false, Short(e.Message), null);
                    throw new HelperException(IpcErrorCode.Failed, "Windows didn't let the hosts file be written: " + Short(e.Message));
                }
                journal.AppendResult(runId, entry, true, null, written);
            }
            finally
            {
                journal.EndRun(runId);
            }
            if (sys.Access.Dns is { } dns) await dns.FlushCacheAsync(CancellationToken.None).ConfigureAwait(false);
            return new ToolRunResult(runId, 1, 0);
        }).ConfigureAwait(false);
    }

    /// <summary>The hosts file as text: UTF-8 (a byte-order mark dropped) when it is valid UTF-8, otherwise Latin-1, so
    /// the comment lines kept are written back as they read.</summary>
    internal static string Decode(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) span = span[3..];
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(span); }
    }

    // ---- registry cleaner ----

    public async Task<HelperResult> ScanRegistryAsync(RequestContext ctx)
    {
        RequireElevatedAdmin(ctx.Client);
        var owner = Owner(ctx);
        if (!state.RegistryScanGate.Wait(0)) throw new HelperException(IpcErrorCode.Busy, "A registry scan is already running. Try again when it finishes.");
        if (!state.RegistryScanRate.TryEnter())
        {
            state.RegistryScanGate.Release();
            throw new HelperException(IpcErrorCode.RateLimited, "The registry was scanned moments ago. Try again in a few seconds.");
        }
        try
        {
            var ct = ctx.CancellationToken;
            var findings = await Task.Run(() => RegistryCleaner.Scan(sys.Access.Registry, sys.Access.Files,
                new SyncProgress<(double Fraction, string Detail)>(p => ctx.Progress.Report(new OperationProgress(p.Fraction, "scanning", p.Detail))), ct),
                ct).ConfigureAwait(false);
            var keep = new Dictionary<string, object>(StringComparer.Ordinal);
            var issues = new List<RegistryIssueData>(findings.Count);
            for (var i = 0; i < findings.Count; i++)
            {
                var f = findings[i];
                var id = "r" + i;
                keep[id] = f;
                issues.Add(new RegistryIssueData(id, f.Kind == RegistryFindingKind.BrokenAppPath ? RegistryIssueType.BrokenAppPath : RegistryIssueType.OrphanedUninstallEntry,
                    f.Title, f.Missing));
            }
            var entry = state.RegistryScans.Add(owner, keep);
            return new RegistryScanResult(entry.Token, entry.ExpiresUtc, issues);
        }
        finally
        {
            state.RegistryScanGate.Release();
        }
    }

    public async Task<HelperResult> FixRegistryAsync(FixRegistryRequest r, RequestContext ctx)
    {
        RequireElevatedAdmin(ctx.Client);
        if (!r.ExpertMode) throw new HelperException(IpcErrorCode.NotAllowed, ExpertOff);
        var owner = Owner(ctx);
        // Token and ids checked first, but the scan is only used up once the restore point exists: when Windows can't make
        // one, the same scan still works after System Protection is turned on.
        state.RegistryScans.Peek(r.ScanToken, owner, r.ItemIds);
        // A restore point first, and nothing removed without one (the .reg exports and the journal come on top).
        if (!await RestorePointAsync(ctx).ConfigureAwait(false))
            throw new HelperException(IpcErrorCode.RestorePointFailed, RestorePointNeeded);
        var picked = state.RegistryScans.Take(r.ScanToken, owner, r.ItemIds).Cast<RegistryFinding>().ToList();
        var reg = sys.Access.Registry;
        var files = sys.Access.Files;
        return await JournaledAsync(ctx, async journal =>
        {
            var runId = journal.BeginRun("Registry cleaner", ctx.Client.UserSid);
            var backupDir = Path.Combine(HelperPaths.BackupsDir, "registry", runId);
            Directory.CreateDirectory(backupDir);
            int fixedCount = 0, failed = 0;
            try
            {
                for (var i = 0; i < picked.Count; i++)
                {
                    ctx.CancellationToken.ThrowIfCancellationRequested();
                    var f = picked[i];
                    ctx.Progress.Report(new OperationProgress(i / (double)picked.Count, "fixing", f.Title));
                    // Checked again now: the program may have been reinstalled since the scan.
                    if (!RegistryCleaner.StillBroken(f, reg, files)) { failed++; continue; }
                    var regFile = Path.Combine(backupDir, $"{i:D3}.reg");
                    if (!await ExportAsync(f, ctx.Client.UserSid, regFile).ConfigureAwait(false)) { failed++; continue; }
                    RegistryKeyState prior;
                    try { prior = RegistryCleaner.Capture(reg, f.Hive, f.Path); }
                    catch (Exception e) when (e is InvalidOperationException or NotSupportedException or UnauthorizedAccessException or IOException)
                    {
                        failed++; // a key that can't be fully recorded is never removed
                        continue;
                    }
                    var entry = journal.AppendStep(runId, ToolIds.Registry, f.Title, i, true, prior, $@"{f.Hive}\{f.Path}",
                        new RegistryKeyState(f.Hive, f.Path, false, null, null));
                    try
                    {
                        reg.DeleteKey(f.Hive, f.Path);
                        journal.AppendResult(runId, entry, true, null, RegistryCleaner.Capture(reg, f.Hive, f.Path));
                        fixedCount++;
                    }
                    catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or IOException or System.Security.SecurityException)
                    {
                        journal.AppendResult(runId, entry, false, Short(e.Message), null);
                        failed++;
                    }
                }
            }
            finally
            {
                journal.EndRun(runId);
            }
            ctx.Progress.Report(new OperationProgress(1, "fixing"));
            return new RegistryFixResultData(runId, fixedCount, failed, backupDir);
        }).ConfigureAwait(false);
    }

    /// <summary>reg.exe export of one key to a file the helper names, in its own folder. HKCU is the caller's hive
    /// (HKU\&lt;sid&gt;), never SYSTEM's.</summary>
    private async Task<bool> ExportAsync(RegistryFinding f, string? userSid, string file)
    {
        string key;
        if (f.Hive == RegHive.HKLM) key = @"HKLM\" + f.Path;
        else if (f.Hive == RegHive.HKCU && userSid is not null && SidPattern().IsMatch(userSid)) key = $@"HKU\{userSid}\{f.Path}";
        else return false;
        var r = await sys.Access.Processes.RunAsync(Path.Combine(Environment.SystemDirectory, "reg.exe"), ["export", key, file, "/y"],
            TimeSpan.FromMinutes(1), CancellationToken.None).ConfigureAwait(false);
        return r.ExitCode == 0 && !r.TimedOut && File.Exists(file);
    }

    [GeneratedRegex(@"^S-1-5-21(-\d+){3,5}$", RegexOptions.CultureInvariant)]
    private static partial Regex SidPattern();

    // ---- shadow copies ----

    public Task<HelperResult> ListShadowCopiesAsync(RequestContext ctx)
    {
        if (!ctx.Client.IsAdmin) throw new HelperException(IpcErrorCode.NotAllowed, HelperPolicy.NeedsAdmin);
        var copies = sys.ShadowCopies ?? throw new HelperException(IpcErrorCode.Unsupported, "This helper can't read shadow copies.");
        return Task.Run<HelperResult>(() =>
        {
            var all = copies.List();
            var newest = all.Where(s => ShadowCopyPolicy.IsNewest(s, all)).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new ShadowCopyListResult(all.Select(s => new ShadowCopyData(s.Id, s.Drive ?? s.VolumeId, s.CreatedUtc, newest.Contains(s.Id))).ToList());
        }, ctx.CancellationToken);
    }

    public async Task<HelperResult> DeleteOldShadowCopiesAsync(DeleteOldShadowCopiesRequest r, RequestContext ctx)
    {
        RequireElevatedAdmin(ctx.Client);
        if (!r.ExpertMode) throw new HelperException(IpcErrorCode.NotAllowed, ExpertOff);
        var copies = sys.ShadowCopies ?? throw new HelperException(IpcErrorCode.Unsupported, "This helper can't read shadow copies.");
        var ct = ctx.CancellationToken;
        await state.ProgramGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run<HelperResult>(() =>
            {
                var all = copies.List();
                var doomed = ShadowCopyPolicy.Deletable(all);
                int deleted = 0, failed = 0;
                for (var i = 0; i < doomed.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    ctx.Progress.Report(new OperationProgress(i / (double)doomed.Count, "deleting", doomed[i].Drive ?? doomed[i].VolumeId));
                    if (copies.Delete(doomed[i].Id)) deleted++;
                    else failed++;
                }
                ctx.Progress.Report(new OperationProgress(1, "deleting"));
                return new ShadowCopyDeleteResult(deleted, failed, all.Count - doomed.Count);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            state.ProgramGate.Release();
        }
    }

    // ---- shared ----

    internal static void RequireElevatedAdmin(ClientIdentity caller)
    {
        if (!caller.IsAdmin) throw new HelperException(IpcErrorCode.NotAllowed, HelperPolicy.NeedsAdmin);
        if (!caller.IsElevated) throw new HelperException(IpcErrorCode.NotAllowed, HelperPolicy.NeedsElevationMachine);
    }

    private static string Owner(RequestContext ctx) =>
        ctx.Client.UserSid ?? throw new HelperException(IpcErrorCode.Unauthorized, "Caller account unknown.");

    /// <summary>Runs a journaled change under the journal and program locks (the same order tweak runs take them).</summary>
    private async Task<T> JournaledAsync<T>(RequestContext ctx, Func<UndoJournal, Task<T>> body)
    {
        await state.JournalGate.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
        try
        {
            await state.ProgramGate.WaitAsync(ctx.CancellationToken).ConfigureAwait(false);
            try
            {
                return await body(state.Journal).ConfigureAwait(false);
            }
            finally
            {
                state.ProgramGate.Release();
            }
        }
        finally
        {
            state.JournalGate.Release();
        }
    }

    /// <summary>A restore point made now, or one from the last 24 hours reused (as for tweak runs). False when Windows
    /// couldn't make one (System Protection off).</summary>
    private async Task<bool> RestorePointAsync(RequestContext ctx)
    {
        var rp = sys.Access.RestorePoints;
        var now = state.Time.GetUtcNow();
        if (rp.LastCreatedUtc() is { } last && now - last < TimeSpan.FromHours(24) && now >= last) return true;
        ctx.Progress.Report(new OperationProgress(null, "restorePoint", "Creating a restore point"));
        try { return await rp.CreateAsync("Clean My Windows: before changes", ctx.CancellationToken).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }

    /// <summary>DNS, core parking and the hosts file are undone exactly from the journal; the restore point is extra
    /// protection, and a PC with System Protection off still gets the change.</summary>
    private async Task BestEffortRestorePointAsync(RequestContext ctx) => _ = await RestorePointAsync(ctx).ConfigureAwait(false);

    private static string Short(string s) => s.Length <= 300 ? s : s[..300] + "…";
}
