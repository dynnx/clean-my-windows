namespace Spruce.Helper;

/// <summary>Fixed locations. Nothing here comes from a client.</summary>
internal static class HelperPaths
{
    public const string ServiceName = Spruce.Ipc.IpcConstants.ServiceName;
    public const string PolicyKey = @"SOFTWARE\Policies\Spruce\Helper";

    /// <summary>Folder holding Spruce.Helper.exe. The installer puts the UI exe in the same folder; clients must run from here.</summary>
    public static string InstallRoot { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));

    public static string CatalogRoot => Path.Combine(InstallRoot, "catalog");

    /// <summary>%ProgramData%\Spruce: owned by SYSTEM, writable only by SYSTEM and Administrators (see SecureDirectory).</summary>
    public static string DataRoot { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Spruce");

    public static string JournalDir => Path.Combine(DataRoot, "journal");
    public static string HoldingDir => Path.Combine(DataRoot, "holding");
    public static string AuditDir => Path.Combine(DataRoot, "helper");
}
