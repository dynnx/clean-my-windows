namespace Spruce.Core;

/// <summary>The product's names on disk (pre-1.0 rename, 2026-12-07). Every path to the app's data folders is built from
/// <see cref="DataFolderName"/>: %ProgramData%\Clean My Windows (the helper's journal, hold, audit log) and
/// %LocalAppData%\Clean My Windows (the app's settings, history, logs, per-user journal and hold).
/// Not renamed, on purpose: the HKLM/HKCU\Software\Spruce\Saved* registry keys that catalog command scripts use to keep
/// prior values (the catalog scripts and existing undo data name them), the policy keys under
/// HKLM\SOFTWARE\Policies\Spruce, and the Spruce.* code names (namespaces, projects).</summary>
public static class ProductNames
{
    public const string ProductName = "Clean My Windows";

    /// <summary>Folder name under %ProgramData% and %LocalAppData%.</summary>
    public const string DataFolderName = "Clean My Windows";

    /// <summary>File names of the two executables (AssemblyName of Spruce.App and Spruce.Helper).</summary>
    public const string AppExe = "CleanMyWindows.exe";
    public const string HelperExe = "CleanMyWindows.Helper.exe";
}
