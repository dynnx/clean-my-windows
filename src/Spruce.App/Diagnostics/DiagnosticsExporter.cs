using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Spruce.Client.Helper;
using Spruce.Ipc;

namespace Spruce.App.Diagnostics;

/// <summary>
/// Settings › About › "Export diagnostics": one zip in the user's Downloads folder (Desktop when there is none) with
/// <list type="bullet">
/// <item><c>manifest.txt</c>: app version, Windows build, architecture, .NET, demo or real mode, helper version, and the
/// app's catalog hash;</item>
/// <item><c>app/</c>: the app's own log (newest part of app.log and app.1.log);</item>
/// <item><c>helper/</c>: what the helper's exportDiagnostics job returns (its log, audit log, manifest), which needs an
/// administrator; otherwise a note saying why it is missing.</item>
/// </list>
/// No user file paths go in beyond what the logs themselves contain. Nothing is uploaded: the user sends the file if
/// they want to. The zip is written by the app as the user, never by the SYSTEM helper.
/// </summary>
public static partial class DiagnosticsExporter
{
    private const int MaxAppLogBytes = 4 * 1024 * 1024;

    /// <summary>Builds and saves the zip; returns its full path.</summary>
    public static async Task<string> ExportAsync(IServiceProvider? services, bool isDemo, string? helperVersion, CancellationToken ct,
        string? helperState = null)
    {
        byte[]? helperZip = null;
        string? helperNote = null;
        if (services?.GetService(typeof(IHelperConnection)) is IHelperConnection helper)
        {
            try
            {
                helperZip = (await helper.CallAsync((c, t) => c.ExportDiagnosticsAsync(t), ct)).Zip;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                CrashLog.Write("diagnostics-helper", e);
                helperNote = "The helper's part is missing: " + e.Message;
            }
        }
        else
        {
            helperNote = "The helper's part is missing: Clean My Windows is running on example data, so the helper isn't connected.";
        }
        return await Task.Run(() => Write(isDemo, helperState, helperVersion, helperZip, helperNote), ct);
    }

    private static string Write(bool isDemo, string? helperState, string? helperVersion, byte[]? helperZip, string? helperNote)
    {
        var folder = DownloadsFolder() ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"CleanMyWindows-diagnostics-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.zip");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            Add(zip, "manifest.txt", Encoding.UTF8.GetBytes(Manifest(isDemo, helperState, helperVersion, helperNote)));
            var left = MaxAppLogBytes;
            foreach (var name in new[] { "app.log", "app.1.log" })
            {
                var bytes = Tail(Path.Combine(CrashLog.Folder, name), left);
                if (bytes is null) continue;
                left -= bytes.Length;
                Add(zip, "app/" + name, bytes);
            }
            if (helperZip is not null)
            {
                try
                {
                    using var inner = new ZipArchive(new MemoryStream(helperZip), ZipArchiveMode.Read);
                    foreach (var entry in inner.Entries)
                    {
                        // Only the helper's plain entry names: nothing that could climb out of helper/.
                        if (entry.FullName.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(entry.FullName)) continue;
                        using var src = entry.Open();
                        using var ms = new MemoryStream();
                        src.CopyTo(ms);
                        Add(zip, "helper/" + entry.FullName, ms.ToArray());
                    }
                }
                catch (InvalidDataException e)
                {
                    CrashLog.Write("diagnostics-helper-zip", e);
                    Add(zip, "helper/missing.txt", Encoding.UTF8.GetBytes("The helper's zip could not be read."));
                }
            }
        }
        return path;
    }

    private static string Manifest(bool isDemo, string? helperState, string? helperVersion, string? helperNote)
    {
        var sb = new StringBuilder();
        void Line(string k, object? v) => sb.Append(k).Append(": ").Append(Convert.ToString(v, CultureInfo.InvariantCulture)).Append('\n');
        Line("Exported", DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
        Line("App version", AppInfo.Version);
        Line("Windows", AppInfo.WindowsVersion);
        Line("Architecture", AppInfo.Architecture);
        Line(".NET", RuntimeInformation.FrameworkDescription);
        Line("Mode", isDemo ? "example data (--demo)" : "this PC");
        Line("Helper", helperState ?? "(not checked)");
        Line("Helper version", helperVersion ?? "(unknown)");
        Line("App catalog hash", CatalogHandshake.LocalHash ?? "(none)");
        Line("Catalog mismatch seen", CatalogHandshake.MismatchSeen);
        if (helperNote is not null) Line("Note", helperNote);
        return sb.ToString();
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        s.Write(bytes);
    }

    private static byte[]? Tail(string path, int max)
    {
        if (max <= 0) return null;
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var take = (int)Math.Min(f.Length, max);
            f.Seek(f.Length - take, SeekOrigin.Begin);
            var buf = new byte[take];
            f.ReadExactly(buf);
            return buf;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Opens Explorer with the file selected.</summary>
    public static void Reveal(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception e) { CrashLog.Write("diagnostics-reveal", e); }
    }

    private static readonly Guid FolderIdDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    private static string? DownloadsFolder()
    {
        try
        {
            if (SHGetKnownFolderPath(FolderIdDownloads, 0, 0, out var p) != 0 || p == 0) return null;
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
}
