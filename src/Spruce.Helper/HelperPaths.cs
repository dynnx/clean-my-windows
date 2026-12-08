namespace Spruce.Helper;

/// <summary>Fixed locations. Nothing here comes from a client.</summary>
internal static class HelperPaths
{
    public const string ServiceName = Spruce.Ipc.IpcConstants.ServiceName;
    public const string PolicyKey = @"SOFTWARE\Policies\Spruce\Helper";

    /// <summary>Folder holding CleanMyWindows.Helper.exe. The installer puts the UI exe in the same folder; clients must run from here.</summary>
    public static string InstallRoot { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));

    public static string CatalogRoot => Path.Combine(InstallRoot, "catalog");

    /// <summary>%ProgramData%\Clean My Windows: owned by SYSTEM, writable only by SYSTEM and Administrators (see SecureDirectory).</summary>
    public static string DataRoot { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Spruce.Core.ProductNames.DataFolderName);

    public static string JournalDir => Path.Combine(DataRoot, "journal");
    public static string HoldingDir => Path.Combine(DataRoot, "holding");
    public static string AuditDir => Path.Combine(DataRoot, "helper");
    /// <summary>The helper's own rolling log (helper.log and its backups), SYSTEM/Administrators only.</summary>
    public static string LogsDir => Path.Combine(DataRoot, "logs");
    /// <summary>TEMP and TMP for every program the helper starts (SYSTEM/Administrators-only, unlike C:\Windows\Temp).</summary>
    public static string TempDir => Path.Combine(DataRoot, "temp");
    /// <summary>My Tools backups made before a change (SYSTEM/Administrators only): the hosts file before each rewrite
    /// (backups\hosts) and a .reg export of every key the registry cleaner removes (backups\registry\&lt;run&gt;).</summary>
    public static string BackupsDir => Path.Combine(DataRoot, "backups");

    /// <summary>When the last hold purge ran, so a wall clock that jumps forward can't expire every hold at once.</summary>
    public static Spruce.Core.Cleanup.PurgeClock PurgeClock { get; } = new(Path.Combine(DataRoot, "purge-clock.json"));
}
