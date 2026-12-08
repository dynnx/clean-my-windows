using System.Security.AccessControl;
using System.Security.Principal;

namespace Spruce.Helper;

/// <summary>Creates the helper's data folders with a fixed, protected access list:
/// SYSTEM and Administrators full control, nobody else. Ordinary users get no read access: the journal holds other
/// accounts' prior settings, the audit log their requests, the holding folder their cleaned files and RegistryBackup
/// registry exports. The UI reads all of it through the helper, never from disk. A folder that already exists but is not owned by
/// SYSTEM or Administrators was made by someone else (a pre-creation attack): it is moved aside, never trusted.</summary>
internal static class SecureDirectory
{
    /// <param name="checkContents">Also check everything already inside (the journal): a file or folder that anyone but
    /// SYSTEM, Administrators or TrustedInstaller owns or can write was not written by the helper, so it is renamed out
    /// of the way (the journal only reads run-*.jsonl) and never loaded. A planted run could otherwise name another
    /// account's or HKLM's "prior" value and have the helper write it as SYSTEM on undo.</param>
    public static void Ensure(string path, ILogger log, bool checkContents = false)
    {
        var dir = new DirectoryInfo(path);
        if (dir.Exists)
        {
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint) || !IsTrustedOwner(dir))
            {
                var aside = path + ".untrusted-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                log.LogWarning("{Path} existed with an untrusted owner or as a link; moved to {Aside}", path, aside);
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) dir.Delete(); // removes the link only, never its target
                else dir.MoveTo(aside);
                dir = new DirectoryInfo(path);
            }
        }

        var security = Build();
        if (!dir.Exists) security.CreateDirectory(path);
        else dir.SetAccessControl(security);

        // Re-check: someone could have raced us between the check and the create.
        dir.Refresh();
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint) || !IsTrustedOwner(dir))
            throw new UnauthorizedAccessException($"{path} is not owned by SYSTEM or Administrators after setup. Refusing to use it.");
        dir.SetAccessControl(security);
        if (checkContents) QuarantineUntrusted(dir, log);
    }

    private static void QuarantineUntrusted(DirectoryInfo dir, ILogger log)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var e in dir.EnumerateFileSystemInfos("*", options).ToList())
        {
            if (e.Name.StartsWith("untrusted-", StringComparison.OrdinalIgnoreCase)) continue;
            bool bad;
            try
            {
                bad = e.Attributes.HasFlag(FileAttributes.ReparsePoint) || Writable(e is DirectoryInfo d
                    ? d.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)
                    : ((FileInfo)e).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { bad = true; }
            if (!bad) continue;
            var aside = Path.Combine(dir.FullName, $"untrusted-{stamp}-{e.Name}");
            log.LogWarning("{Path} in a helper data folder is owned or writable by someone else; renamed to {Aside} and ignored", e.FullName, aside);
            if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) { e.Delete(); continue; } // the link only, never its target
            if (e is FileInfo f) f.MoveTo(aside); else ((DirectoryInfo)e).MoveTo(aside);
        }
    }

    private static DirectorySecurity Build()
    {
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

        var s = new DirectorySecurity();
        s.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        s.SetOwner(system);
        s.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        s.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        return s;
    }

    private static bool IsTrustedOwner(DirectoryInfo dir)
    {
        var owner = dir.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner is not null && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
    }

    private const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    private static bool IsTrustedSid(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
        || sid.Value == TrustedInstallerSid
        || sid.IsWellKnown(WellKnownSidType.CreatorOwnerSid); // inherit-only template; the real owner is checked separately

    private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes
        | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    private static bool Writable(FileSystemSecurity sec)
    {
        if (sec.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !IsTrustedSid(owner)) return true;
        foreach (FileSystemAccessRule rule in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow || (rule.FileSystemRights & WriteRights) == 0) continue;
            if (rule.IdentityReference is not SecurityIdentifier sid || !IsTrustedSid(sid)) return true;
        }
        return false;
    }

    /// <summary>True when <paramref name="path"/> (a file or folder, not followed if it is a link) is owned by SYSTEM,
    /// Administrators or TrustedInstaller and nobody else may write, delete or re-permission it: something only the
    /// helper (or an administrator) could have made. False when it can't be read.</summary>
    public static bool IsTrusted(string path)
    {
        try
        {
            FileSystemInfo e = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!e.Exists || e.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            return !Writable(e is DirectoryInfo d
                ? d.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)
                : ((FileInfo)e).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    /// <summary>True when anyone but SYSTEM, Administrators or TrustedInstaller could change <paramref name="path"/> or
    /// anything below it: the folder, every subfolder (catalog, catalog\tweaks...) and every file, owner included. The
    /// helper runs catalog commands as SYSTEM, so one user-writable JSON file would be a way to run anything.</summary>
    public static bool IsUserWritable(string path)
    {
        var root = new DirectoryInfo(path);
        if (Writable(root.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner))) return true;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var e in root.EnumerateFileSystemInfos("*", options))
        {
            if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true; // a link inside the install tree: refuse
            FileSystemSecurity sec = e is DirectoryInfo d
                ? d.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)
                : ((FileInfo)e).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            if (Writable(sec)) return true;
        }
        return false;
    }

    /// <summary>Rights over a folder that let someone replace what is below it: delete or rename it, delete its children,
    /// re-permission it, or take it over.</summary>
    private const FileSystemRights ReplaceRights = FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    /// <summary>
    /// The first folder above <paramref name="path"/> (up to the drive root) that anyone but SYSTEM, Administrators or
    /// TrustedInstaller owns, could delete, rename or re-permission, or whose children they could delete; or that is a
    /// link. Null when every one is safe. The install folder's own permissions don't help if its parent belongs to the
    /// user: they could rename C:\Tools\Spruce away and put their own CleanMyWindows.Helper.exe and catalog in its place, which the
    /// service would then run as SYSTEM. Entries that only apply to children (inherit-only, such as C:\'s Authenticated
    /// Users "Modify, subfolders and files only") don't grant anything on the folder itself and are not counted.
    /// </summary>
    public static string? ReplaceableAncestor(string path)
    {
        for (var dir = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).Parent; dir is not null; dir = dir.Parent)
        {
            try
            {
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return dir.FullName;
                var sec = dir.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
                if (sec.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !IsTrustedSid(owner)) return dir.FullName;
                foreach (FileSystemAccessRule rule in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (rule.AccessControlType != AccessControlType.Allow || rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)) continue;
                    if ((rule.FileSystemRights & ReplaceRights) == 0) continue;
                    if (rule.IdentityReference is not SecurityIdentifier sid || !IsTrustedSid(sid)) return dir.FullName;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return dir.FullName; // can't tell: refuse
            }
        }
        return null;
    }
}
