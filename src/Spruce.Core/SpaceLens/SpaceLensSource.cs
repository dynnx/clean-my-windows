using Spruce.Core.Abstractions;
using Spruce.Core.IO;

namespace Spruce.Core.SpaceLens;

/// <summary>One file as Space Lens counts it. AllocatedBytes: the space it takes on the disk (clusters, after NTFS
/// compression; 0 for a cloud file that isn't downloaded), null when the source can't say (the logical size is used).
/// FileId: the file system's id for the file, the same for every hard link to it (null or 0 when unknown).</summary>
public readonly record struct LensFile(string Path, long SizeBytes, long? AllocatedBytes = null, UInt128? FileId = null)
{
    public long DiskBytes => AllocatedBytes ?? SizeBytes;
}

/// <summary>
/// Where Space Lens gets its files: the folder walk, or the NTFS file table reader (Spruce.Windows WinMftLensSource,
/// run by the helper for a whole drive, polish plan phase 5), which hands back the same files without walking folders.
/// Rules for every source: every file at or below the root, never through a reparse point below the root (a junction,
/// symlink or mount point is not walked, so nothing loops and no other volume is counted), hard links listed once per
/// name (the builder counts each file id once), and the same order for the same disk.
/// </summary>
public interface ISpaceLensSource
{
    IEnumerable<LensFile> Walk(string root, CancellationToken ct);
}

/// <summary>
/// The portable source, over IFileSystem: logical sizes, no file ids. With an IReparsePointProbe it walks the root's
/// top-level folders in parallel (links among them are left out, as the recursive listing leaves them out); without one
/// it is a single recursive listing.
/// </summary>
public sealed class FileSystemLensSource(IFileSystem fs, IReparsePointProbe? probe = null, int parallelism = 4) : ISpaceLensSource
{
    public IEnumerable<LensFile> Walk(string root, CancellationToken ct)
    {
        if (!fs.DirectoryExists(root)) yield break;
        if (probe is null || parallelism <= 1)
        {
            foreach (var f in fs.EnumerateFiles(root, "*", recursive: true))
            {
                ct.ThrowIfCancellationRequested();
                if (!f.IsDirectory) yield return new LensFile(f.Path, f.SizeBytes);
            }
            yield break;
        }

        foreach (var f in fs.EnumerateFiles(root, "*", recursive: false))
            if (!f.IsDirectory) yield return new LensFile(f.Path, f.SizeBytes);

        var folders = fs.ExpandDirectoryGlob(WinPath.Combine(root, "*"))
            .Select(WinPath.Normalize).OfType<string>()
            .Where(d => WinPath.Parent(d) is { } p && WinPath.AreSame(p, root) && !probe.IsReparsePoint(d))
            .Distinct(WinPath.Comparer)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var batch in OrderedParallel.Map(folders, (d, token) =>
                 {
                     var list = new List<LensFile>();
                     foreach (var f in fs.EnumerateFiles(d, "*", recursive: true))
                     {
                         token.ThrowIfCancellationRequested();
                         if (!f.IsDirectory) list.Add(new LensFile(f.Path, f.SizeBytes));
                     }
                     return list;
                 }, parallelism, ct))
            foreach (var f in batch) yield return f;
    }
}

/// <summary>Runs work over items a few at a time and hands the results back in item order, each as soon as it and
/// every one before it is done. Items are started in order (each worker takes the next one), so the first result
/// never waits behind later ones. An error is passed on when its item is reached; stopping early (or an error) cancels
/// the work not yet finished.</summary>
public static class OrderedParallel
{
    public static IEnumerable<TResult> Map<TItem, TResult>(IReadOnlyList<TItem> items, Func<TItem, CancellationToken, TResult> work,
        int parallelism, CancellationToken ct)
    {
        if (items.Count == 0) yield break;
        ct.ThrowIfCancellationRequested();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); // not disposed: workers may still read the token
        var token = cts.Token;
        var results = new TaskCompletionSource<TResult>[items.Count];
        for (var i = 0; i < results.Length; i++) results[i] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = -1;
        for (var w = 0; w < Math.Min(Math.Max(1, parallelism), items.Count); w++)
            _ = Task.Run(() =>
            {
                for (var i = Interlocked.Increment(ref next); i < items.Count; i = Interlocked.Increment(ref next))
                {
                    if (token.IsCancellationRequested) { results[i].TrySetCanceled(token); continue; }
                    try { results[i].TrySetResult(work(items[i], token)); }
                    catch (OperationCanceledException e) { results[i].TrySetCanceled(e.CancellationToken); }
                    catch (Exception e) { results[i].TrySetException(e); }
                }
            }, CancellationToken.None);
        var finished = false;
        try
        {
            foreach (var r in results) yield return r.Task.GetAwaiter().GetResult();
            finished = true;
        }
        finally
        {
            if (!finished)
            {
                cts.Cancel();
                foreach (var r in results) _ = r.Task.ContinueWith(static x => _ = x.Exception, TaskScheduler.Default);
            }
        }
    }
}
