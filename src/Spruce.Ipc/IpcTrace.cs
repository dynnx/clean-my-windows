using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Spruce.Ipc;

/// <summary>
/// Per-request trace ids (docs/HELPER.md, diagnostics). The client stamps every request with one (<see cref="Current"/>
/// when a caller set it, else a fresh one); the helper sets <see cref="Current"/> while the request's handler runs, so
/// its audit lines and its own log lines carry the same id as the app's log.
/// </summary>
public static partial class IpcTrace
{
    private static readonly AsyncLocal<string?> Ambient = new();

    /// <summary>The trace id of the work running on this async flow (null outside one).</summary>
    public static string? Current { get => Ambient.Value; set => Ambient.Value = value; }

    /// <summary>A new 12-character id (letters and digits).</summary>
    public static string NewId()
    {
        Span<byte> b = stackalloc byte[9];
        RandomNumberGenerator.Fill(b);
        return Convert.ToBase64String(b).Replace('+', 'a').Replace('/', 'b');
    }

    /// <summary>Uses <paramref name="id"/> (or a new one) as <see cref="Current"/> until disposed.</summary>
    public static IDisposable Begin(string? id = null)
    {
        var previous = Ambient.Value;
        Ambient.Value = id ?? NewId();
        return new Scope(previous);
    }

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool IsValid(string? id) => id is not null && Pattern().IsMatch(id);

    private sealed class Scope(string? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}
