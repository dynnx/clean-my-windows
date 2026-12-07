namespace Spruce.Windows.IntegrationTests;

/// <summary>A fresh folder under %TEMP% (or another base), in its long-name form, removed afterwards. Removal never
/// follows a link: junctions inside are turned back into plain folders first, then the tree is deleted.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; }

    public TempDir(string? baseDir = null)
    {
        var root = System.IO.Path.Combine(baseDir ?? System.IO.Path.GetTempPath(), "SpruceIT-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(root);
        Path = NativeTestOps.LongPath(root).TrimEnd('\\');
    }

    /// <summary>Path below the temp folder (not created).</summary>
    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>Creates the folder below the temp folder and returns its path.</summary>
    public string Dir(params string[] parts)
    {
        var p = Combine(parts);
        Directory.CreateDirectory(p);
        return p;
    }

    /// <summary>Writes a file (creating its folder) and returns its path.</summary>
    public string File(string relative, byte[] content)
    {
        var p = Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, content);
        return p;
    }

    public void Dispose() => RemoveTree(Path);

    public static void RemoveTree(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return;
            // Unlink every junction first (walk without entering links), so nothing outside the tree is touched and a
            // junction that holds files of its own (the attack tests can leave one) becomes a plain folder again.
            var links = new List<string>();
            CollectLinks(root, links);
            foreach (var link in links) NativeTestOps.TryRemoveJunction(link);
            Directory.Delete(root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover folder in the runner's temp is harmless.
        }
    }

    private static void CollectLinks(string dir, List<string> links)
    {
        IEnumerable<string> subs;
        try { subs = Directory.EnumerateDirectories(dir).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var sub in subs)
        {
            if (NativeTestOps.IsReparsePoint(sub))
            {
                links.Add(sub);
                continue; // never walk into a link
            }
            CollectLinks(sub, links);
        }
    }
}
