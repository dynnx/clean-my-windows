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
    public static void Ensure(string path, ILogger log)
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
}
