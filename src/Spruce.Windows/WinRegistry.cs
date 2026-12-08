using System.Runtime.Versioning;
using System.Security;
using System.Security.AccessControl;
using Microsoft.Win32;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Registry access through the 64-bit view (RegistryView.Registry64), so a tweak written for
/// HKLM\SOFTWARE lands in the real key and not in WOW6432Node.
/// </summary>
/// <remarks>
/// HKCU is the hive of the account this process runs as. The elevated helper runs as LocalSystem, where HKCU
/// is SYSTEM's own hive; pass <c>currentUserSid</c> so HKCU maps to HKEY_USERS\&lt;sid&gt; (the signed-in user's
/// loaded hive) instead.
/// </remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinRegistry : IRegistry
{
    private readonly string? _userSid;

    public WinRegistry(string? currentUserSid = null)
    {
        if (currentUserSid is not null && !System.Text.RegularExpressions.Regex.IsMatch(currentUserSid, @"^S-1-[0-9\-]+$"))
            throw new ArgumentException("Not a SID string.", nameof(currentUserSid));
        _userSid = currentUserSid;
    }

    public RegValue? GetValue(RegHive hive, string path, string name)
    {
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            using var key = OpenOrNull(root, sub, writable: false);
            if (key is null) return null;
            var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (data is null) return null;
            var kind = key.GetValueKind(name);
            return Convert(kind, data);
        }
    }

    public void SetValue(RegHive hive, string path, string name, RegValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        RefuseCriticalValue(hive, path);
        var (kind, data) = ToNative(value);
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            using var key = root.CreateSubKey(sub, writable: true)
                ?? throw new InvalidOperationException($@"Could not open or create {hive}\{path}.");
            key.SetValue(name, data, kind);
        }
    }

    public void DeleteValue(RegHive hive, string path, string name)
    {
        RefuseCriticalValue(hive, path);
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            using var key = OpenOrNull(root, sub, writable: true);
            key?.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    public bool KeyExists(RegHive hive, string path)
    {
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            try
            {
                using var key = root.OpenSubKey(sub, writable: false);
                return key is not null;
            }
            catch (SecurityException) { return true; }          // exists, we may not read it
            catch (UnauthorizedAccessException) { return true; }
        }
    }

    public void CreateKey(RegHive hive, string path)
    {
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            using var key = root.CreateSubKey(sub, writable: true)
                ?? throw new InvalidOperationException($@"Could not create {hive}\{path}.");
        }
    }

    public void DeleteKey(RegHive hive, string path)
    {
        // Never a broad key under HKLM SYSTEM or SOFTWARE\Microsoft, nor a critical service's key (CriticalTargets).
        if (Spruce.Core.Catalog.CriticalTargets.KeyDeleteRefusal(hive, path) is { } refused)
            throw new ArgumentException($@"Refusing to delete {hive}\{path}: {refused}", nameof(path));
        var (root, sub) = Resolve(hive, path);
        // Guard: never delete a broad key. At least three levels (SOFTWARE\Vendor\Product), and four under a Policies
        // key (SOFTWARE\Policies\Microsoft\X): deleting SOFTWARE\Policies\Microsoft would wipe every managed policy.
        var segments = sub.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var offset = (hive == RegHive.HKCU && _userSid is not null) || hive == RegHive.HKU ? 1 : 0; // HKU\<sid>\...
        var own = segments.Skip(offset).ToArray();
        var minSegments = own.Length >= 2 && own[1].Equals("Policies", StringComparison.OrdinalIgnoreCase) ? 4 : 3;
        if (own.Length < minSegments)
            throw new ArgumentException($@"Refusing to delete a broad key: {hive}\{path}", nameof(path));
        using (root)
        {
            var parentPath = string.Join('\\', segments[..^1]);
            using var parent = OpenOrNull(root, parentPath, writable: true);
            parent?.DeleteSubKeyTree(segments[^1], throwOnMissingSubKey: false);
        }
    }

    /// <summary>An empty key this app created, taken away by undo. Still never a hive's top two levels
    /// (SOFTWARE\Vendor, SYSTEM\CurrentControlSet) nor anything of a critical service; and never a key with values or
    /// subkeys (non-recursive delete, checked first).</summary>
    public void DeleteEmptyKey(RegHive hive, string path)
    {
        if (Spruce.Core.Catalog.CriticalTargets.ValueRefusal(hive, path) is { } refused)
            throw new ArgumentException($@"Refusing to delete {hive}\{path}: {refused}", nameof(path));
        var (root, sub) = Resolve(hive, path);
        var segments = sub.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var offset = (hive == RegHive.HKCU && _userSid is not null) || hive == RegHive.HKU ? 1 : 0;
        if (segments.Length - offset < 3)
            throw new ArgumentException($@"Refusing to delete a broad key: {hive}\{path}", nameof(path));
        using (root)
        {
            using (var key = OpenOrNull(root, sub, writable: false))
                if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0) return;
            using var parent = OpenOrNull(root, string.Join('\\', segments[..^1]), writable: true);
            parent?.DeleteSubKey(segments[^1], throwOnMissingSubKey: false);
        }
    }

    private static void RefuseCriticalValue(RegHive hive, string path)
    {
        if (Spruce.Core.Catalog.CriticalTargets.ValueRefusal(hive, path) is { } refused)
            throw new ArgumentException($@"Refusing to change {hive}\{path}: {refused}", nameof(path));
    }

    public IReadOnlyList<string> GetValueNames(RegHive hive, string path)
    {
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            using var key = OpenOrNull(root, sub, writable: false);
            return key?.GetValueNames() ?? [];
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string path)
    {
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            using var key = OpenOrNull(root, sub, writable: false);
            return key?.GetSubKeyNames() ?? [];
        }
    }

    private const AccessControlSections KeySections = AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access;

    /// <summary>Owner, group and access list as SDDL (no audit list: reading it needs SeSecurityPrivilege, and Spruce
    /// never changes it). Null when the key is missing or its security can't be read.</summary>
    public string? GetKeySecurity(RegHive hive, string path)
    {
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            try
            {
                using var key = sub.Length == 0 ? null : root.OpenSubKey(sub, RegistryKeyPermissionCheck.ReadSubTree, RegistryRights.ReadPermissions);
                return key?.GetAccessControl(KeySections).GetSecurityDescriptorSddlForm(KeySections);
            }
            catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    /// <summary>Puts back a key's owner, group and access list. The owner may be another account (TrustedInstaller,
    /// Administrators): SeRestorePrivilege, which the LocalSystem helper holds, is turned on for the call and back off
    /// after. Refused for the critical keys Spruce never writes (CriticalTargets).</summary>
    public void SetKeySecurity(RegHive hive, string path, string sddl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sddl);
        RefuseCriticalValue(hive, path);
        var security = new RegistrySecurity();
        security.SetSecurityDescriptorSddlForm(sddl, KeySections);
        var (root, sub) = Resolve(hive, path);
        using (root)
        {
            if (sub.Length == 0) throw new ArgumentException("Refusing to change a hive root's permissions.", nameof(path));
            using var restore = new TokenPrivilege("SeRestorePrivilege");
            using var take = new TokenPrivilege("SeTakeOwnershipPrivilege");
            using var key = root.OpenSubKey(sub, RegistryKeyPermissionCheck.ReadWriteSubTree,
                    RegistryRights.ReadPermissions | RegistryRights.ChangePermissions | RegistryRights.TakeOwnership)
                ?? throw new InvalidOperationException($@"{hive}\{path} doesn't exist.");
            key.SetAccessControl(security);
        }
    }

    // ---------- helpers ----------

    private (RegistryKey Root, string Sub) Resolve(RegHive hive, string path)
    {
        var sub = Normalize(path);
        switch (hive)
        {
            case RegHive.HKLM: return (RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64), sub);
            case RegHive.HKCR: return (RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64), sub);
            case RegHive.HKU: return (RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64), sub);
            case RegHive.HKCU:
                if (_userSid is null) return (RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64), sub);
                return (RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64), sub.Length == 0 ? _userSid : _userSid + "\\" + sub);
            default: throw new ArgumentOutOfRangeException(nameof(hive));
        }
    }

    internal static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Replace('/', '\\').Trim().Trim('\\');
    }

    private static RegistryKey? OpenOrNull(RegistryKey root, string sub, bool writable)
        => sub.Length == 0 ? (writable ? null : root.OpenSubKey("", false)) : root.OpenSubKey(sub, writable);

    internal static RegValue? Convert(RegistryValueKind kind, object data) => (kind, data) switch
    {
        (RegistryValueKind.DWord, int i) => new RegValue(RegValueKind.DWord, unchecked((uint)i)),
        (RegistryValueKind.QWord, long l) => new RegValue(RegValueKind.QWord, unchecked((ulong)l)),
        (RegistryValueKind.String, string s) => new RegValue(RegValueKind.String, s),
        (RegistryValueKind.ExpandString, string s) => new RegValue(RegValueKind.ExpandString, s),
        (RegistryValueKind.MultiString, string[] m) => new RegValue(RegValueKind.MultiString, m),
        (RegistryValueKind.Binary, byte[] b) => new RegValue(RegValueKind.Binary, b),
        // REG_NONE, REG_LINK, REG_RESOURCE_LIST, REG_DWORD_BIG_ENDIAN…: kept apart from Binary so they are never
        // journaled and later written back as a different type (the engine refuses steps that would record one).
        (_, byte[] b) => new RegValue(RegValueKind.Other, b),
        (_, string s) => new RegValue(RegValueKind.Other, System.Text.Encoding.Unicode.GetBytes(s)),
        _ => null,
    };

    internal static (RegistryValueKind Kind, object Data) ToNative(RegValue value) => value.Kind switch
    {
        RegValueKind.DWord => (RegistryValueKind.DWord, unchecked((int)ToUInt32(value.Data))),
        RegValueKind.QWord => (RegistryValueKind.QWord, unchecked((long)ToUInt64(value.Data))),
        RegValueKind.String => (RegistryValueKind.String, value.Data as string ?? throw Bad(value)),
        RegValueKind.ExpandString => (RegistryValueKind.ExpandString, value.Data as string ?? throw Bad(value)),
        RegValueKind.MultiString => (RegistryValueKind.MultiString, value.Data switch
        {
            string[] a => a,
            IEnumerable<string> e => e.ToArray(),
            _ => throw Bad(value),
        }),
        RegValueKind.Binary => (RegistryValueKind.Binary, value.Data as byte[] ?? throw Bad(value)),
        _ => throw Bad(value),
    };

    /// <summary>Exact DWORD conversion: uint as is, negative int as its two's-complement bit pattern, wider types only when in range.</summary>
    internal static uint ToUInt32(object data) => data switch
    {
        uint u => u,
        int i => unchecked((uint)i),
        ushort us => us,
        short s => unchecked((uint)s),
        byte b => b,
        long l when l >= int.MinValue && l <= uint.MaxValue => l < 0 ? unchecked((uint)(int)l) : (uint)l,
        ulong ul when ul <= uint.MaxValue => (uint)ul,
        _ => throw new ArgumentException($"DWord data must be a 32-bit integer, got {data.GetType().Name} {data}."),
    };

    internal static ulong ToUInt64(object data) => data switch
    {
        ulong ul => ul,
        long l => unchecked((ulong)l),
        uint u => u,
        int i => unchecked((ulong)(long)i),
        _ => throw new ArgumentException($"QWord data must be a 64-bit integer, got {data.GetType().Name} {data}."),
    };

    private static ArgumentException Bad(RegValue v) =>
        new($"Registry value of kind {v.Kind} cannot hold {v.Data?.GetType().Name ?? "null"}.");
}
