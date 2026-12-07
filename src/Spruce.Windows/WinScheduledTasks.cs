using System.Runtime.Versioning;
using System.Xml;
using System.Xml.Linq;
using Spruce.Core.Abstractions;

namespace Spruce.Windows;

/// <summary>
/// Scheduled task state through schtasks.exe: <c>/Query /TN path /XML</c> to read Settings/Enabled (the XML element
/// names are not localised, unlike the table output), and <c>/Change /TN path /ENABLE|/DISABLE</c> to set it.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinScheduledTasks(IProcessRunner runner) : IScheduledTasks
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly XNamespace TaskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public bool? IsEnabled(string taskPath)
    {
        Validate(taskPath);
        var r = Sync.Run(() => runner.RunAsync(WinPaths.Schtasks, ["/Query", "/TN", taskPath, "/XML"], Timeout, CancellationToken.None));
        // Non-zero = not found (or not readable by this account). Both mean "nothing we can change".
        if (r.ExitCode != 0) return null;
        return ParseEnabled(r.StdOut);
    }

    public void SetEnabled(string taskPath, bool enabled)
    {
        Validate(taskPath);
        if (Spruce.Core.Catalog.CriticalTargets.TaskRefusal(taskPath, enabled) is { } refused)
            throw new InvalidOperationException($"{taskPath}: {refused}");
        var r = Sync.Run(() => runner.RunAsync(WinPaths.Schtasks, ["/Change", "/TN", taskPath, enabled ? "/ENABLE" : "/DISABLE"], Timeout, CancellationToken.None));
        if (r.ExitCode != 0)
            throw new InvalidOperationException($"schtasks /Change {taskPath} failed ({r.ExitCode}): {r.StdErr.Trim()}");
    }

    /// <summary>Reads Task/Settings/Enabled. The element is optional and defaults to true in the task schema.</summary>
    internal static bool? ParseEnabled(string xml)
    {
        // schtasks may write this XML as UTF-16 when redirected while we decode UTF-8; the element names are ASCII,
        // so dropping the NUL bytes recovers them either way.
        xml = xml.Replace("\0", "", StringComparison.Ordinal);
        var start = xml.IndexOf("<Task", StringComparison.Ordinal);
        if (start < 0) return null;
        var end = xml.LastIndexOf("</Task>", StringComparison.Ordinal);
        if (end < 0) return null;
        var body = xml[start..(end + "</Task>".Length)];
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(body), settings);
            var doc = XDocument.Load(reader);
            var enabled = doc.Root?.Element(TaskNs + "Settings")?.Element(TaskNs + "Enabled")?.Value;
            if (enabled is null) return true;
            return !string.Equals(enabled.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        }
        catch (XmlException) { return null; }
    }

    private static void Validate(string taskPath)
    {
        if (string.IsNullOrWhiteSpace(taskPath) || !taskPath.StartsWith('\\') || taskPath.Contains('"') || taskPath.Length > 512)
            throw new ArgumentException($"Invalid task path '{taskPath}'. Expected a full path like \\Microsoft\\Windows\\Autochk\\Proxy.", nameof(taskPath));
    }
}
