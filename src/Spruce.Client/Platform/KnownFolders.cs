using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Spruce.Client.Platform;

/// <summary>Where the shell says this account's Known Folders are (Desktop, Documents, Downloads, Pictures, Music,
/// Videos, Favorites, Saved Games) and every OneDrive root, wherever they were redirected. The delete guard refuses
/// these folders themselves (not what's inside). Empty off Windows.</summary>
public static partial class KnownFolders
{
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    private static readonly Guid SavedGames = new("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4");

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid rfid, uint flags, IntPtr token, out IntPtr path);

    public static IReadOnlyList<string> Current()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var list = new List<string>();
        foreach (var f in new[]
                 {
                     Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
                     Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Favorites,
                 })
        {
            var p = Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify);
            if (!string.IsNullOrEmpty(p)) list.Add(p);
        }
        foreach (var id in new[] { Downloads, SavedGames })
            if (Shell(id) is { } p) list.Add(p);

        // Every OneDrive account (personal and each work or school one) has its own root.
        try
        {
            using var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
            foreach (var name in accounts?.GetSubKeyNames() ?? [])
            {
                using var a = accounts!.OpenSubKey(name);
                if (a?.GetValue("UserFolder") is string folder && folder.Length > 0) list.Add(folder);
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return list;
    }

    private static string? Shell(Guid id)
    {
        // The buffer is freed whether or not the call succeeded (the shell's rule).
        var rc = SHGetKnownFolderPath(id, 0x00004000 /* KF_FLAG_DONT_VERIFY */, IntPtr.Zero, out var raw);
        try { return rc == 0 && raw != IntPtr.Zero ? Marshal.PtrToStringUni(raw) : null; }
        finally { if (raw != IntPtr.Zero) Marshal.FreeCoTaskMem(raw); }
    }
}
