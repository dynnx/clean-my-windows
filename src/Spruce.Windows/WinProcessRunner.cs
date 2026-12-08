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
/// <param name="pinnedTemp">For a process running as SYSTEM (the helper): every child gets only Windows' own folders on
/// PATH (System32, Windows, Wbem, WindowsPowerShell) and TEMP/TMP set to this folder (one only SYSTEM and Administrators
/// can write). The machine PATH often holds folders ordinary users can write (C:\Python311, a tool's bin folder), where a
/// planted DLL or program a Windows tool looks up by name would run as SYSTEM; the default TEMP of a service,
/// C:\Windows\Temp, is a folder every user can create files in. Null (the UI, as the signed-in user) keeps the
/// environment as it is, except PowerShell's search paths, which are always pinned.</param>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed partial class WinProcessRunner(string? pinnedTemp = null) : IProcessRunner
{
    public const int FailedExitCode = -1;

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct) =>
        RunCoreAsync(fileName, args, timeout, consoleText: false, ct);

    /// <summary>Like <see cref="RunAsync"/>, for a program that writes the console's encoding rather than UTF-8 (schtasks):
    /// the output is read as raw bytes and decoded whole by <see cref="Spruce.Core.Tools.ConsoleOutputDecoder.DecodeText"/>
    /// (UTF-16LE when the program writes that, a UTF-8 mark, otherwise the OEM code page), with no line changed or
    /// dropped. Non-ASCII text (a task named "Mise à jour", an account named "José") comes through intact.</summary>
    public Task<ProcessResult> RunConsoleAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct) =>
        RunCoreAsync(fileName, args, timeout, consoleText: true, ct);

    private async Task<ProcessResult> RunCoreAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, bool consoleText, CancellationToken ct)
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
            WorkingDirectory = Environment.SystemDirectory,
        };
        if (!consoleText)
        {
            psi.StandardOutputEncoding = new UTF8Encoding(false);
            psi.StandardErrorEncoding = new UTF8Encoding(false);
        }
        foreach (var a in args) psi.ArgumentList.Add(a ?? string.Empty);
        if (pinnedTemp is not null) PinChildEnvironment(psi, pinnedTemp);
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

        Task<string> outTask, errTask;
        if (consoleText)
        {
            var oem = OemEncoding();
            outTask = ReadConsoleTextAsync(p.StandardOutput.BaseStream, oem);
            errTask = ReadConsoleTextAsync(p.StandardError.BaseStream, oem);
        }
        else
        {
            outTask = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
            errTask = p.StandardError.ReadToEndAsync(CancellationToken.None);
        }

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

    /// <summary>Like <see cref="RunAsync"/>, with the output handed over line by line while the program runs. Output is read
    /// as raw bytes and decoded by <see cref="Spruce.Core.Tools.ConsoleOutputDecoder"/>: UTF-16LE when the program writes
    /// that (SFC does when redirected), otherwise the console's OEM code page (DISM, netsh), and lines redrawn in place
    /// with a carriage return are collapsed. StdOut/StdErr in the result hold the lines that were handed over.</summary>
    public async Task<ProcessResult> RunStreamingAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, Action<string, bool> line,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(line);
        ct.ThrowIfCancellationRequested();

        var psi = new ProcessStartInfo
        {
            FileName = Resolve(fileName),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a ?? string.Empty);
        if (pinnedTemp is not null) PinChildEnvironment(psi, pinnedTemp);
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
        try { p.StandardInput.Close(); } catch (IOException) { }

        var oem = OemEncoding();
        var outText = new StringBuilder();
        var errText = new StringBuilder();
        var gate = new Lock();
        void Deliver(string text, bool isError)
        {
            lock (gate)
            {
                (isError ? errText : outText).AppendLine(text);
                try { line(text, isError); }
                catch (Exception e) when (e is not OutOfMemoryException) { /* a faulty sink must not stop the program's output */ }
            }
        }
        var outTask = PumpAsync(p.StandardOutput.BaseStream, oem, t => Deliver(t, false));
        var errTask = PumpAsync(p.StandardError.BaseStream, oem, t => Deliver(t, true));

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout > TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan) cts.CancelAfter(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillTree(p);
            await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            lock (gate)
                return new ProcessResult(FailedExitCode, outText.ToString(), errText + $"[spruce] timed out after {timeout.TotalSeconds:0}s; process killed", TimedOut: true);
        }
        await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None)).ConfigureAwait(false);
        lock (gate) return new ProcessResult(p.ExitCode, outText.ToString(), errText.ToString());
    }

    /// <summary>The whole stream as raw bytes, then decoded at once (the encoding is decided from its first bytes).</summary>
    private static async Task<string> ReadConsoleTextAsync(Stream stream, Encoding fallback)
    {
        using var buffer = new MemoryStream();
        try { await stream.CopyToAsync(buffer, CancellationToken.None).ConfigureAwait(false); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        return Spruce.Core.Tools.ConsoleOutputDecoder.DecodeText(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), fallback);
    }

    private static async Task PumpAsync(Stream stream, Encoding fallback, Action<string> line)
    {
        var decoder = new Spruce.Core.Tools.ConsoleOutputDecoder(fallback);
        var buffer = new byte[4096];
        try
        {
            int n;
            while ((n = await stream.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false)) > 0)
                foreach (var l in decoder.Feed(buffer.AsSpan(0, n))) line(l);
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        foreach (var l in decoder.Flush()) line(l);
    }

    /// <summary>The console's OEM code page (what DISM and netsh write when redirected); UTF-8 when it isn't available.</summary>
    private static Encoding OemEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var cp = (int)GetOEMCP();
            return cp is 0 or 65001 ? new UTF8Encoding(false) : Encoding.GetEncoding(cp);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return new UTF8Encoding(false); }
    }

    [System.Runtime.InteropServices.LibraryImport("kernel32.dll")]
    private static partial uint GetOEMCP();

    private static bool IsWindowsPowerShell(string file) =>
        Path.IsPathFullyQualified(file) && string.Equals(file, Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), StringComparison.OrdinalIgnoreCase);

    /// <summary>Catalogue scripts run as SYSTEM in the helper. A machine PATH or PSModulePath entry an ordinary user can
    /// write to (C:\Python311, a tool's module folder) would let a planted icacls.exe or a planted Dism module run as
    /// SYSTEM. Windows PowerShell gets only Windows' own folders for both, whatever the machine environment says.</summary>
    private static void PinPowerShellSearchPaths(ProcessStartInfo psi)
    {
        var sys = Environment.SystemDirectory;
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        psi.Environment["PATH"] = PinnedPath();
        psi.Environment["PSModulePath"] = string.Join(';', Path.Combine(pf, @"WindowsPowerShell\Modules"), Path.Combine(sys, @"WindowsPowerShell\v1.0\Modules"));
    }

    /// <summary>Windows' own folders only, in the order Windows itself lists them.</summary>
    internal static string PinnedPath()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sys = Environment.SystemDirectory;
        return string.Join(';', sys, win, Path.Combine(sys, "Wbem"), Path.Combine(sys, @"WindowsPowerShell\v1.0"));
    }

    internal static void PinChildEnvironment(ProcessStartInfo psi, string temp)
    {
        psi.Environment["PATH"] = PinnedPath();
        psi.Environment["TEMP"] = temp;
        psi.Environment["TMP"] = temp;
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
