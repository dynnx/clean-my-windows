using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Cleanup;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>Who may change what through the helper. The pipe admits every interactive user, so each request is
/// judged as if a standard user sent it.</summary>
internal static class HelperPolicy
{
    public const string NeedsAdmin = "Only an administrator can change this, because it affects every account on this PC. Sign in with an administrator account and try again.";
    public const string UserContext = "This setting has to run as you, not as the Clean My Windows helper, and isn't available yet.";
    public const string NeedsElevationMachine = "This changes Windows for every account (and some of it can't be undone), so it needs you to confirm as an administrator. Run Clean My Windows as administrator and try again.";
    public const string NeedsElevation = "Expert changes turn off Windows protection, so they need you to confirm as an administrator. Run Clean My Windows as administrator and try again.";
    public const string NeedsElevationChange = "This change reaches beyond your own settings, so it needs you to confirm as an administrator. Run Clean My Windows as administrator and try again.";
    public const string NeedsElevationThreats = "Removing threats acts on every account's files, so it needs you to confirm as an administrator. Run Clean My Windows as administrator and try again.";

    /// <summary>Only HKCU registry steps outside the policy keys: lands in the caller's own hive and nobody else's, and
    /// only where the caller could write anyway. A standard user can't write their own policy keys (an administrator or
    /// Group Policy sets them); the helper, as SYSTEM, could, so those steps need an administrator.</summary>
    public static bool IsOwnAccountOnly(TweakDefinition t) =>
        t.Steps.Count > 0 && t.Steps.All(s => s switch
        {
            RegistryStep { Hive: RegHive.HKCU } r => !IsPolicyPath(r.Path),
            RegistryKeyStep { Hive: RegHive.HKCU } k => !IsPolicyPath(k.Path),
            _ => false,
        });

    /// <summary>Keys in a user's own hive that only administrators and Group Policy may write: Software\Policies and the
    /// older Software\Microsoft\Windows\CurrentVersion\Policies (Explorer NoControlPanel, System DisableTaskMgr,
    /// RestrictRun...). Both are read-only for the user; the helper as SYSTEM is not held back by that.</summary>
    internal static readonly string[] UserPolicyKeys = [@"Software\Policies", @"Software\Microsoft\Windows\CurrentVersion\Policies"];

    internal static bool IsPolicyPath(string path)
    {
        var p = path.Replace('/', '\\').Trim('\\');
        while (p.Contains(@"\\", StringComparison.Ordinal)) p = p.Replace(@"\\", @"\", StringComparison.Ordinal);
        return UserPolicyKeys.Any(k => p.Equals(k, StringComparison.OrdinalIgnoreCase)
                                       || p.StartsWith(k + @"\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Why a junk scan through the helper is refused, or null. The helper only cleans machine-wide folders
    /// (Windows Temp with other accounts' files, crash dumps, servicing logs, update downloads) as SYSTEM: administrators
    /// only, as the catalog's needsAdmin says. Per-user rules would expand to SYSTEM's profile here; the UI cleans those.</summary>
    public static string? JunkScanRefusal(IReadOnlyList<JunkRule> rules, ClientIdentity caller)
    {
        if (rules.FirstOrDefault(x => !x.NeedsAdmin) is { } userRule) return $"\"{userRule.Id}\" is cleaned by Clean My Windows itself, not the helper.";
        return caller.IsAdmin ? null : NeedsAdmin;
    }

    /// <summary>Expert junk rules (Prefetch) are scanned, and so can be cleaned, only when the client says Expert mode is on
    /// (as applyTweaks does for Expert tweaks). Null when allowed.</summary>
    public static string? ExpertJunkRefusal(IReadOnlyList<JunkRule> rules, bool expertMode)
    {
        var expert = rules.Where(x => x.Risk == Risk.Expert).Select(x => x.Name).ToList();
        return expert.Count > 0 && !expertMode ? "Expert mode is off. Needed for: " + string.Join(", ", expert) : null;
    }

    /// <summary>Why cleaning these rules is refused, or null. Administrators only (as the scan). Rules whose files are
    /// not held for 7 days can't be taken back (Windows.old, the component store and the other handler rules, and file
    /// rules with <c>hold: false</c> such as update downloads and the full memory dump), so those also need an elevated
    /// client: an unelevated administrator's Spruce can be driven by any program at its integrity level.</summary>
    public static string? JunkCleanRefusal(IEnumerable<JunkRule> rules, ClientIdentity caller)
    {
        if (!caller.IsAdmin) return NeedsAdmin;
        return !caller.IsElevated && rules.Any(r => !JunkHolding.ShouldHold(r)) ? NeedsElevationMachine : null;
    }

    /// <summary>File systems defrag.exe /O and a check at start can work on here (FAT volumes are left to Windows' own tools).</summary>
    internal static readonly string[] DriveToolFileSystems = ["NTFS", "ReFS"];

    /// <summary>optimizeDrive / scheduleCheckDisk: the checked, upper-case drive letter, or a HelperException. The letter
    /// must name one of <paramref name="localFixedDrives"/> (IMachineState.Drives lists only local fixed, ready drives)
    /// formatted NTFS or ReFS. Network, removable and optical drives, and letters with nothing behind them, are NotFound;
    /// other file systems Unsupported.</summary>
    internal static char CheckDrive(string drive, IReadOnlyList<DriveInfoLite> localFixedDrives)
    {
        if (!RequestValidator.IsDriveLetter(drive)) throw new HelperException(IpcErrorCode.BadRequest, "Invalid drive.");
        var letter = char.ToUpperInvariant(drive[0]);
        var d = localFixedDrives.FirstOrDefault(x => x.Name.Length > 0 && char.ToUpperInvariant(x.Name[0]) == letter)
            ?? throw new HelperException(IpcErrorCode.NotFound, $"Drive {letter}: is not a local fixed drive.");
        if (!DriveToolFileSystems.Contains(d.FileSystem, StringComparer.OrdinalIgnoreCase))
            throw new HelperException(IpcErrorCode.Unsupported, $"Drive {letter}: is {d.FileSystem ?? "an unknown file system"}, not NTFS or ReFS.");
        return letter;
    }

    /// <summary>Maintenance jobs that change nothing lasting: emptying the DNS cache and restarting the sound service.
    /// Every other job (and any id added later) changes machine state (network settings, system files, the component
    /// store, the disk's layout, a check at the next start) and needs an elevated caller (polish plan 0.6).</summary>
    internal static readonly string[] MaintenanceWithoutElevation = ["maint.flush-dns", "maint.restart-audio"];

    public static bool MaintenanceNeedsElevation(string actionId) => !MaintenanceWithoutElevation.Contains(actionId, StringComparer.Ordinal);

    /// <summary>Why a maintenance job is refused, or null: administrators only, and an elevated client for every job that
    /// changes machine state (polish plan 0.6; <see cref="MaintenanceActions"/> marks which).</summary>
    public static string? MaintenanceRefusal(bool jobNeedsElevation, ClientIdentity caller)
    {
        if (!caller.IsAdmin) return NeedsAdmin;
        return jobNeedsElevation && !caller.IsElevated ? NeedsElevationMachine : null;
    }

    /// <summary>Why the helper refuses this change for this caller, or null (polish plan 0.6).
    /// A change that lands only in the caller's own settings (<see cref="IsOwnAccountOnly"/>) needs no UAC prompt: a
    /// standard user may make the Safe ones, an administrator any of them. Every other change reaches the machine (or
    /// keys only an administrator may write), so it needs an administrator AND an elevated client, on or off: an
    /// unelevated administrator's Spruce can be driven by any program running as that user at the same integrity level,
    /// which would make the helper a silent UAC bypass.</summary>
    public static string? Refusal(TweakDefinition t, bool turnOn, ClientIdentity caller)
    {
        // Steps that act on "the current user" through a program or the Store would act on SYSTEM here.
        if (!t.NeedsAdmin && t.Steps.Any(s => s is CommandStep or AppxStep)) return UserContext;
        // Turning an Expert item ON (UAC off, HVCI off, BitLocker off, IPv6 off…) always needs an elevated client, even
        // when it only touches the caller's own hive.
        if (t.Risk == Risk.Expert && turnOn && !caller.IsElevated) return caller.IsAdmin ? NeedsElevation : NeedsAdmin;
        if (IsOwnAccountOnly(t)) return caller.IsAdmin || t.Risk == Risk.Safe ? null : NeedsAdmin;
        if (!caller.IsAdmin) return NeedsAdmin;
        return caller.IsElevated ? null : MachineElevationMessage(t);
    }

    /// <summary>Why undoing these journal entries of a run made for <paramref name="ownerSid"/> is refused, or null.
    /// Putting back a setting is a change like any other: unless every entry still to undo lives in the caller's own hive
    /// (and outside the policy keys), it needs an elevated administrator (polish plan 0.6).</summary>
    public static string? UndoRefusal(IEnumerable<Spruce.Core.Journal.JournalEntry> entries, string? ownerSid, ClientIdentity caller)
    {
        var own = ownerSid is not null && string.Equals(ownerSid, caller.UserSid, StringComparison.OrdinalIgnoreCase);
        if (own && entries.All(e => e.Undone || Spruce.Core.Journal.UndoJournal.IsPerUser(e.Prior) && !IsPolicyEntry(e.Prior))) return null;
        if (!caller.IsAdmin) return NeedsAdmin;
        return caller.IsElevated ? null : NeedsElevationChange;
    }

    private static bool IsPolicyEntry(Spruce.Core.Journal.StepState s) => s switch
    {
        Spruce.Core.Journal.RegistryValueState v => IsPolicyPath(v.Path),
        Spruce.Core.Journal.RegistryKeyState k => IsPolicyPath(k.Path),
        _ => false,
    };

    private static string MachineElevationMessage(TweakDefinition t) =>
        t.Steps.All(s => s is RegistryStep { Hive: RegHive.HKCU } or RegistryKeyStep { Hive: RegHive.HKCU }) ? NeedsElevationChange : NeedsElevationMachine;

    /// <summary>Threat resources (Defender's "file:_C:\...", "containerfile:_C:\x.zip->y", "regkey:_HKCU@S-1-5-...\...")
    /// a caller who is not an administrator may see: only those inside their own profile folder or their own hive
    /// (polish plan 0.7). Anything else (another account's files, machine folders, unparseable entries) is left out.</summary>
    public static IReadOnlyList<string> VisibleThreatResources(IReadOnlyList<string> resources, string? profilePath, string? userSid)
    {
        var profile = profilePath?.Replace('/', '\\').TrimEnd('\\');
        var keep = new List<string>();
        foreach (var r in resources)
        {
            var at = r.IndexOf(":_", StringComparison.Ordinal);
            var body = at >= 0 ? r[(at + 2)..] : r;
            var arrow = body.IndexOf("->", StringComparison.Ordinal);
            if (arrow >= 0) body = body[..arrow];
            body = body.Replace('/', '\\');
            if (body.StartsWith(@"\\?\", StringComparison.Ordinal)) body = body[4..];
            if (body.Contains(@"\..", StringComparison.Ordinal) || body.Contains(@"..\", StringComparison.Ordinal)) continue;
            var inProfile = !string.IsNullOrEmpty(profile) && profile.Length > 3
                && body.StartsWith(profile + "\\", StringComparison.OrdinalIgnoreCase);
            var inHive = !string.IsNullOrEmpty(userSid)
                && (body.Contains("@" + userSid + "\\", StringComparison.OrdinalIgnoreCase)
                    || body.StartsWith(@"HKEY_USERS\" + userSid + "\\", StringComparison.OrdinalIgnoreCase)
                    || body.StartsWith(@"HKU\" + userSid + "\\", StringComparison.OrdinalIgnoreCase));
            if (inProfile || inHive) keep.Add(r);
        }
        return keep;
    }
}

/// <summary>At most one pass per <paramref name="interval"/>, across every caller. For operations open to every user
/// whose repetition only costs (emptying the standby list drops the file cache for everyone).</summary>
internal sealed class RateGate(TimeSpan interval, TimeProvider time)
{
    private readonly Lock _lock = new();
    private long _last = long.MinValue;

    public bool TryEnter()
    {
        lock (_lock)
        {
            var now = time.GetTimestamp();
            if (_last != long.MinValue && time.GetElapsedTime(_last, now) < interval) return false;
            _last = now;
            return true;
        }
    }
}
