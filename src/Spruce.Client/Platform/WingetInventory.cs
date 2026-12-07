using System.Text.Json;
using Spruce.Core.Abstractions;

namespace Spruce.Client.Platform;

/// <summary>Which winget package ids are installed, from <c>winget export</c> (a JSON file, so no table scraping).
/// Read-only; runs as the signed-in user. Cached for a few minutes.</summary>
public sealed class WingetInventory(IProcessRunner runner, TimeProvider time, string? wingetPath = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HashSet<string>? _cache;
    private DateTimeOffset _cachedAt;

    public static string DefaultWingetPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Microsoft", "WindowsApps", "winget.exe");

    public void Invalidate() => _cache = null;

    /// <summary>Installed package ids (case-insensitive). Empty when winget is missing or fails.</summary>
    public async Task<IReadOnlySet<string>> InstalledIdsAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cache is not null && time.GetUtcNow() - _cachedAt < TimeSpan.FromMinutes(5)) return _cache;
            var file = Path.Combine(Path.GetTempPath(), "spruce-winget-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                _ = await runner.RunAsync(wingetPath ?? DefaultWingetPath,
                    ["export", "-o", file, "--accept-source-agreements", "--disable-interactivity"], TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
                _cache = File.Exists(file) ? Parse(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)) : [];
            }
            finally
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            _cachedAt = time.GetUtcNow();
            return _cache;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Package ids from a winget export file: {"Sources":[{"Packages":[{"PackageIdentifier":"Git.Git"}]}]}.</summary>
    public static HashSet<string> Parse(string json)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
            if (!doc.RootElement.TryGetProperty("Sources", out var sources) || sources.ValueKind != JsonValueKind.Array) return ids;
            foreach (var s in sources.EnumerateArray())
            {
                if (!s.TryGetProperty("Packages", out var pkgs) || pkgs.ValueKind != JsonValueKind.Array) continue;
                foreach (var p in pkgs.EnumerateArray())
                    if (p.TryGetProperty("PackageIdentifier", out var id) && id.GetString() is { Length: > 0 } v) ids.Add(v);
            }
        }
        catch (JsonException) { }
        return ids;
    }
}
