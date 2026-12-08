using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Spruce.Core.Catalog;
using Spruce.Core.Engine;
using Spruce.Core.Journal;
using Spruce.Helper;
using Xunit.Abstractions;

namespace Spruce.Windows.IntegrationTests;

/// <summary>
/// Read-only checks of the catalog's command steps on real Windows. Nothing is applied or undone.
/// Proves: every inline PowerShell script (apply, undo and detect) parses with Windows PowerShell 5.1's own parser,
/// every detect script runs without a PowerShell error and exits 0/1/2/3, and every toggle can be detected
/// through the real SystemAccess without throwing.
/// Can't prove: that the apply and undo scripts do the right thing (running them would change the machine).
/// </summary>
public sealed class CatalogScriptTests(ITestOutputHelper output)
{
    private static string PowerShell => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");

    private static IEnumerable<(string Where, string Script)> PowerShellScripts(CatalogBundle catalog)
    {
        foreach (var t in catalog.Tweaks)
            foreach (var c in t.Steps.OfType<CommandStep>())
            {
                if (!c.File.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var (kind, args) in new[] { ("apply", c.Args), ("undo", c.UndoArgs), ("detect", c.DetectArgs) })
                    if (CommandOf(args) is { } script) yield return ($"{t.Id} {kind}", script);
            }
    }

    private static string? CommandOf(IReadOnlyList<string>? args)
    {
        if (args is null) return null;
        for (var i = 0; i < args.Count - 1; i++)
            if (string.Equals(args[i], "-Command", StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    [WindowsFact]
    public async Task Every_inline_PowerShell_script_parses()
    {
        var catalog = CatalogLoader.LoadDirectory(TweakEngineTests.FindCatalog());
        var scripts = PowerShellScripts(catalog).ToList();
        Assert.NotEmpty(scripts);

        using var dir = new TempDir();
        var input = Path.Combine(dir.Path, "scripts.json");
        await File.WriteAllTextAsync(input, JsonSerializer.Serialize(scripts.Select(s => new { w = s.Where, s = s.Script })));
        var parser = Path.Combine(dir.Path, "parse.ps1");
        await File.WriteAllTextAsync(parser, """
            param([string]$Path)
            $bad = 0; $n = 0
            $list = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($x in @($list | ForEach-Object { $_ })) {
              $n++
              $errs = $null; $tok = $null
              [void][System.Management.Automation.Language.Parser]::ParseInput([string]$x.s, [ref]$tok, [ref]$errs)
              foreach ($e in $errs) { $bad++; Write-Output ("PARSE " + $x.w + ": " + $e.Message) }
            }
            Write-Output ("checked " + $n)
            if ($n -lt 2) { exit 99 }
            exit $bad
            """, Encoding.UTF8);

        var (code, stdout, stderr) = await Run(["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", parser, input], 120);
        output.WriteLine(stdout);
        if (stderr.Length > 0) output.WriteLine("stderr: " + stderr);
        Assert.True(code == 0, $"{code} PowerShell parse error(s):\n{stdout}{stderr}");
    }

    [WindowsFact]
    public async Task Every_detect_script_runs_cleanly_and_every_toggle_detects()
    {
        var catalog = CatalogLoader.LoadDirectory(TweakEngineTests.FindCatalog());
        var sys = WindowsSystem.CreateAccess();
        using var journalDir = new TempDir();
        var engine = new TweakEngine(sys, new UndoJournal(journalDir.Path));

        // Detect scripts are read-only by contract (docs/CATALOG.md), so running them on the test machine is safe.
        var detects = catalog.Tweaks
            .Where(engine.IsApplicable)
            .SelectMany(t => t.Steps.OfType<CommandStep>().Where(c => c.DetectArgs is not null).Select(c => (t.Id, Step: c)))
            .ToList();
        var problems = new List<string>();
        using var gate = new SemaphoreSlim(4);
        var results = await Task.WhenAll(detects.Select(async d =>
        {
            await gate.WaitAsync();
            try
            {
                var file = Environment.ExpandEnvironmentVariables(d.Step.File);
                var r = await Run(d.Step.DetectArgs!, Math.Clamp(d.Step.TimeoutSeconds, 1, 60), file);
                return (d.Id, r.Code, r.Stderr);
            }
            finally { gate.Release(); }
        }));
        foreach (var (id, code, stderr) in results.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            output.WriteLine($"{id}: exit {code}{(stderr.Length > 0 ? " stderr: " + stderr.Trim() : "")}");
            if (code is < 0 or > 3) problems.Add($"{id}: exit {code} {stderr.Trim()}");
            else if (stderr.Contains("CategoryInfo", StringComparison.Ordinal) || stderr.Contains("ParserError", StringComparison.Ordinal))
                problems.Add($"{id}: PowerShell error: {stderr.Trim()}");
        }

        var states = new Dictionary<string, int>();
        foreach (var t in catalog.Tweaks.Where(t => t.Kind == TweakKind.Toggle))
        {
            try
            {
                var s = engine.Detect(t).ToString();
                states[s] = states.GetValueOrDefault(s) + 1;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                problems.Add($"{t.Id}: Detect threw {e.GetType().Name}: {e.Message}");
            }
        }
        output.WriteLine("toggle states: " + string.Join(", ", states.Select(kv => $"{kv.Key} {kv.Value}")));
        output.WriteLine($"detect scripts run: {results.Length}");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static async Task<(int Code, string Stdout, string Stderr)> Run(IReadOnlyList<string> args, int timeoutSeconds, string? file = null)
    {
        var psi = new ProcessStartInfo(file ?? PowerShell)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            return (-1, await stdout, "timed out");
        }
        return (p.ExitCode, await stdout, await stderr);
    }
}
