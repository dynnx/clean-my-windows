using System.Globalization;
using System.Text.RegularExpressions;
using Spruce.Core.Abstractions;

namespace Spruce.Core.Tools;

/// <summary>
/// <see cref="IPowerSettings"/> over Windows' own powercfg.exe (fixed path, argument list, never a shell string).
/// Reading works for a standard user; writing a scheme needs an administrator (the helper).
/// powercfg's labels are translated on non-English Windows, so values are read by position, not by label: a single
/// setting's <c>/qh</c> output lists its hex values in a fixed order (minimum, maximum, increment, then the AC index and
/// the DC index last).
/// </summary>
public sealed partial class PowercfgSettings(IProcessRunner runner, string? powercfgPath = null) : IPowerSettings
{
    /// <summary>Processor power management (SUB_PROCESSOR) and its core parking settings.</summary>
    public const string SubProcessor = "54533251-82be-4824-96c1-47b60b740d00";
    /// <summary>CPMINCORES: the share of cores kept unparked (100 = none parked).</summary>
    public const string CpMinCores = "0cc5b647-c1df-4637-891a-dec35c318583";
    /// <summary>CPMAXCORES: the share of cores that may be unparked.</summary>
    public const string CpMaxCores = "ea062031-0e34-4ff1-9b6d-eb1059334028";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly string _exe = powercfgPath ?? Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    public string? ActiveScheme()
    {
        var r = Run(["/getactivescheme"]);
        if (r is null || r.ExitCode != 0) return null;
        var m = GuidPattern().Match(r.StdOut);
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    public IReadOnlyList<PowerScheme> Schemes()
    {
        var r = Run(["/list"]);
        return r is null || r.ExitCode != 0 ? [] : ParseList(r.StdOut);
    }

    /// <summary>powercfg /list: one line per scheme, "…GUID: {guid}  (Name)" with a trailing * on the active one. The
    /// labels are translated; the GUID and the name in brackets are not, so they are found by position.</summary>
    public static IReadOnlyList<PowerScheme> ParseList(string output)
    {
        var list = new List<PowerScheme>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('*').TrimEnd();
            var m = GuidPattern().Match(line);
            if (!m.Success) continue;
            var rest = line[(m.Index + m.Length)..].Trim();
            var name = rest.Length >= 2 && rest[0] == '(' && rest[^1] == ')' ? rest[1..^1].Trim() : "";
            list.Add(new PowerScheme(m.Value.ToLowerInvariant(), name));
        }
        return list;
    }

    public PowerValue? Query(string scheme, string subgroup, string setting)
    {
        Check(scheme); Check(subgroup); Check(setting);
        var r = Run(["/qh", scheme, subgroup, setting]);
        return r is null || r.ExitCode != 0 ? null : ParseQuery(r.StdOut);
    }

    public async Task SetAcAsync(string scheme, string subgroup, string setting, uint value, CancellationToken ct)
    {
        Check(scheme); Check(subgroup); Check(setting);
        var v = value.ToString(CultureInfo.InvariantCulture);
        await RunOrThrowAsync(["/setacvalueindex", scheme, subgroup, setting, v], ct).ConfigureAwait(false);
        // A changed index on the active scheme takes effect when the scheme is applied again.
        var active = ActiveScheme();
        if (scheme == "SCHEME_CURRENT" || string.Equals(active, scheme, StringComparison.OrdinalIgnoreCase))
            await RunOrThrowAsync(["/setactive", active ?? scheme], ct).ConfigureAwait(false);
    }

    /// <summary>The AC and DC indexes (the last two hex values) and, when listed, the minimum and maximum (the first two).</summary>
    public static PowerValue? ParseQuery(string output)
    {
        var hex = HexValue().Matches(output).Select(m => uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToList();
        if (hex.Count < 2) return null;
        return new PowerValue(hex[^2], hex[^1], hex.Count >= 4 ? hex[0] : null, hex.Count >= 4 ? hex[1] : null);
    }

    /// <summary>A scheme, subgroup or setting is a GUID, SCHEME_CURRENT, or a powercfg alias (capital letters and digits).</summary>
    public static bool IsValidToken(string? s) =>
        s is not null && (GuidPattern().IsMatch(s) && s.Length == 36 || AliasPattern().IsMatch(s));

    private static void Check(string s)
    {
        if (!IsValidToken(s)) throw new ArgumentException("Not a power scheme or setting id.", nameof(s));
    }

    private ProcessResult? Run(IReadOnlyList<string> args)
    {
        try { return runner.RunAsync(_exe, args, Timeout, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task RunOrThrowAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var r = await runner.RunAsync(_exe, args, Timeout, ct).ConfigureAwait(false);
        if (r.ExitCode != 0 || r.TimedOut)
        {
            var why = (string.IsNullOrWhiteSpace(r.StdErr) ? r.StdOut : r.StdErr).Trim();
            throw new InvalidOperationException($"powercfg {args[0]} failed (exit code {r.ExitCode}){(why.Length > 0 ? ": " + why : "")}");
        }
    }

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{1,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex AliasPattern();

    [GeneratedRegex(@"0x([0-9a-fA-F]{1,8})\b", RegexOptions.CultureInvariant)]
    private static partial Regex HexValue();
}
