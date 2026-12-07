using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Runs an executable with an argument list (ProcessStartInfo.ArgumentList: each argument is quoted by .NET,
/// never passed through cmd.exe). Output is read as UTF-8. On timeout the whole process tree is killed and the
/// result comes back with exit code -1, TimedOut = true and a note in StdErr; on cancellation the tree is killed and
/// OperationCanceledException is thrown. Callers that run servicing programs (DISM, SFC, feature installs) pass
/// CancellationToken.None so Stop never kills them part-way.
/// </summary>
/// <remarks>A bare file name that exists in System32 is run from System32, so an elevated process never picks up a
/// same-named file from the working folder or PATH. Other bare names (winget) resolve through PATH as usual.
/// A file that cannot be started gives exit code -1 with the reason in StdErr.</remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinProcessRunner : IProcessRunner
{
    public const int FailedExitCode = -1;

    public async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(args);
        ct.ThrowIfCancellationRequested();

        var psi = new ProcessStartInfo
        {
            FileName = Resolve(fileName),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a ?? string.Empty);
        if (IsWindowsPowerShell(psi.FileName)) PinPowerShellSearchPaths(psi);

        using var p = new Process { StartInfo = psi };
        try
        {
            if (!p.Start()) return new ProcessResult(FailedExitCode, "", $"[spruce] could not start {fileName}");
        }
        catch (Win32Exception ex)
        {
            return new ProcessResult(FailedExitCode, "", $"[spruce] could not start {fileName}: {ex.Message}");
        }

        try { p.StandardInput.Close(); } catch (IOException) { } // nothing reads our stdin; EOF stops prompts from hanging

        var outTask = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errTask = p.StandardError.ReadToEndAsync(CancellationToken.None);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout > TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan) cts.CancelAfter(timeout);

        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillTree(p);
            // Children that inherited the pipes can hold them open; do not wait forever for EOF.
            await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var so = outTask.IsCompletedSuccessfully ? outTask.Result : "";
            var se = errTask.IsCompletedSuccessfully ? errTask.Result : "";
            return new ProcessResult(FailedExitCode, so, se + $"{Environment.NewLine}[spruce] timed out after {timeout.TotalSeconds:0}s; process killed", TimedOut: true);
        }

        // The process exited; its pipes close unless a child still holds them. Give that a bounded wait.
        await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None)).ConfigureAwait(false);
        var stdout = outTask.IsCompletedSuccessfully ? outTask.Result : "";
        var stderr = errTask.IsCompletedSuccessfully ? errTask.Result : "";
        return new ProcessResult(p.ExitCode, stdout, stderr);
    }

    private static bool IsWindowsPowerShell(string file) =>
        Path.IsPathFullyQualified(file) && string.Equals(file, Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), StringComparison.OrdinalIgnoreCase);

    /// <summary>Catalogue scripts run as SYSTEM in the helper. A machine PATH or PSModulePath entry an ordinary user can
    /// write to (C:\Python311, a tool's module folder) would let a planted icacls.exe or a planted Dism module run as
    /// SYSTEM. Windows PowerShell gets only Windows' own folders for both, whatever the machine environment says.</summary>
    private static void PinPowerShellSearchPaths(ProcessStartInfo psi)
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sys = Environment.SystemDirectory;
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        psi.Environment["PATH"] = string.Join(';', sys, win, Path.Combine(sys, "Wbem"), Path.Combine(sys, @"WindowsPowerShell\v1.0"));
        psi.Environment["PSModulePath"] = string.Join(';', Path.Combine(pf, @"WindowsPowerShell\Modules"), Path.Combine(sys, @"WindowsPowerShell\v1.0\Modules"));
    }

    internal static string Resolve(string fileName)
    {
        if (Path.IsPathRooted(fileName)) return fileName;
        if (fileName.IndexOfAny(['\\', '/']) >= 0) throw new ArgumentException($"Relative paths are not allowed: {fileName}", nameof(fileName));
        var name = Path.HasExtension(fileName) ? fileName : fileName + ".exe";
        var sys = Path.Combine(Environment.SystemDirectory, name);
        return File.Exists(sys) ? sys : fileName;
    }

    private static void KillTree(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
        catch (NotSupportedException) { }
    }
}
