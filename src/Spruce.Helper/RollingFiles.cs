namespace Spruce.Helper;

/// <summary>Size-capped log files with numbered backups: <c>name.log</c>, then <c>name.1.log</c> (newest backup) up to
/// <c>name.N.log</c> (oldest; dropped at the next roll).</summary>
internal static class RollingFiles
{
    /// <summary>Backups kept beside each helper log (helper.log, audit.log).</summary>
    public const int Backups = 5;

    public static string BackupPath(string path, int n) =>
        Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}.{n}{Path.GetExtension(path)}");

    /// <summary>Moves <paramref name="path"/> to backup 1, shifting older backups up and dropping the oldest. The caller
    /// has closed its writer.</summary>
    public static void Roll(string path, int backups = Backups)
    {
        var oldest = BackupPath(path, backups);
        if (File.Exists(oldest)) File.Delete(oldest);
        for (var i = backups - 1; i >= 1; i--)
        {
            var from = BackupPath(path, i);
            if (File.Exists(from)) File.Move(from, BackupPath(path, i + 1), overwrite: true);
        }
        if (File.Exists(path)) File.Move(path, BackupPath(path, 1), overwrite: true);
    }

    /// <summary>The log and its backups that exist, newest first.</summary>
    public static IEnumerable<string> Existing(string path, int backups = Backups)
    {
        if (File.Exists(path)) yield return path;
        for (var i = 1; i <= backups; i++)
        {
            var b = BackupPath(path, i);
            if (File.Exists(b)) yield return b;
        }
    }
}
