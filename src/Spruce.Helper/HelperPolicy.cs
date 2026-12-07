using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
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

    /// <summary>Why cleaning these rules is refused, or null. Administrators only (as the scan); Windows.old, the component
    /// store and the other handler rules change the whole machine and removing Windows.old can't be undone, so those also
    /// need an elevated client: an unelevated administrator's Spruce can be driven by any program at its integrity level.</summary>
    public static string? JunkCleanRefusal(IEnumerable<JunkRule> rules, ClientIdentity caller)
    {
        if (!caller.IsAdmin) return NeedsAdmin;
        return !caller.IsElevated && rules.Any(r => r.Handler != JunkHandler.Files) ? NeedsElevationMachine : null;
    }

    /// <summary>Why a maintenance job is refused, or null: administrators only, and an elevated client for the jobs that
    /// reset machine settings or can't be undone (network reset, component store cleanup, disk check on restart).</summary>
    public static string? MaintenanceRefusal(bool jobNeedsElevation, ClientIdentity caller)
    {
        if (!caller.IsAdmin) return NeedsAdmin;
        return jobNeedsElevation && !caller.IsElevated ? NeedsElevationMachine : null;
    }

    /// <summary>Why the helper refuses this change for this caller, or null.</summary>
    public static string? Refusal(TweakDefinition t, bool turnOn, ClientIdentity caller)
    {
        // Steps that act on "the current user" through a program or the Store would act on SYSTEM here.
        if (!t.NeedsAdmin && t.Steps.Any(s => s is CommandStep or AppxStep)) return UserContext;
        // Turning an Expert item ON (UAC off, HVCI off, BitLocker off, IPv6 off…) needs an elevated client: a process
        // that went through a UAC prompt. An unelevated admin client can be driven by any program running as that user
        // at the same integrity level, which would make the helper a silent UAC bypass. Turning one OFF restores
        // protection and only needs an administrator.
        if (t.Risk == Risk.Expert && turnOn && !caller.IsElevated) return caller.IsAdmin ? NeedsElevation : NeedsAdmin;
        if (caller.IsAdmin) return null;
        return t.Risk != Risk.Safe || !IsOwnAccountOnly(t) ? NeedsAdmin : null;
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
