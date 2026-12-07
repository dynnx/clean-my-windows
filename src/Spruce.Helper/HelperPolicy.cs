using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Ipc;

namespace Spruce.Helper;

/// <summary>Who may change what through the helper. The pipe admits every interactive user, so each request is
/// judged as if a standard user sent it.</summary>
internal static class HelperPolicy
{
    public const string NeedsAdmin = "Only an administrator can change this, because it affects every account on this PC. Sign in with an administrator account and try again.";
    public const string UserContext = "This setting has to run as you, not as the Spruce helper, and isn't available yet.";
    public const string NeedsElevation = "Expert changes turn off Windows protection, so they need you to confirm as an administrator. Run Spruce as administrator and try again.";

    /// <summary>Only HKCU registry steps outside Software\Policies: lands in the caller's own hive and nobody else's, and
    /// only where the caller could write anyway. A standard user can't write their own Policies key (an administrator or
    /// Group Policy sets it); the helper, as SYSTEM, could, so those steps need an administrator.</summary>
    public static bool IsOwnAccountOnly(TweakDefinition t) =>
        t.Steps.Count > 0 && t.Steps.All(s => s switch
        {
            RegistryStep { Hive: RegHive.HKCU } r => !IsPolicyPath(r.Path),
            RegistryKeyStep { Hive: RegHive.HKCU } k => !IsPolicyPath(k.Path),
            _ => false,
        });

    internal static bool IsPolicyPath(string path)
    {
        var p = path.Replace('/', '\\').Trim('\\');
        return p.Equals(@"Software\Policies", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(@"Software\Policies\", StringComparison.OrdinalIgnoreCase);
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
