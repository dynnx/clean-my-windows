using System.Collections.Concurrent;
using System.IO.Pipelines;
using Spruce.Client.Catalog;
using Spruce.Client.Helper;
using Spruce.Client.Platform;
using Spruce.Core.Abstractions;
using Spruce.Core.Catalog;
using Spruce.Core.Tests.Fakes;
using Spruce.Ipc;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;

namespace Spruce.Client.Tests;

/// <summary>One side of an in-memory full-duplex pipe (same idea as Spruce.Ipc.Tests).</summary>
internal sealed class DuplexStream(Stream readSide, Stream writeSide) : Stream
{
    public static (DuplexStream Client, DuplexStream Server) CreatePair()
    {
        var ab = new Pipe();
        var ba = new Pipe();
        return (new DuplexStream(ba.Reader.AsStream(), ab.Writer.AsStream()), new DuplexStream(ab.Reader.AsStream(), ba.Writer.AsStream()));
    }

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => writeSide.Flush();
    public override Task FlushAsync(CancellationToken ct) => writeSide.FlushAsync(ct);
    public override int Read(byte[] buffer, int offset, int count) => readSide.Read(buffer, offset, count);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => readSide.ReadAsync(buffer, ct);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => readSide.ReadAsync(buffer, offset, count, ct);
    public override void Write(byte[] buffer, int offset, int count) => writeSide.Write(buffer, offset, count);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => writeSide.WriteAsync(buffer, ct);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => writeSide.WriteAsync(buffer, offset, count, ct);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) { writeSide.Dispose(); readSide.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>A fake helper behind the real HelperSession (framing, hello, validation, change gate all real).
/// Tests set <see cref="Handle"/>; every request is recorded.</summary>
internal sealed class FakeHelper : IHelperHandler, IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _sessions = [];

    public ConcurrentQueue<HelperRequest> Requests { get; } = new();
    public Func<HelperRequest, RequestContext, Task<HelperResult>> Handle { get; set; } =
        (r, _) => throw new HelperException(IpcErrorCode.Unsupported, $"No fake for {r.GetType().Name}.");
    public bool Down { get; set; }
    public int Connects { get; private set; }

    /// <summary>What hello lists. Tests of the newer reply fields add "heldBytes", "runEnds" or "setOutside".</summary>
    public List<string> Capabilities { get; } = ["tweaks", "junk", "defender", "trimStandby"];

    /// <summary>A connection to this fake. <paramref name="time"/> drives the connection's back-off after a failed connect.</summary>
    public HelperConnection Connection(TimeProvider? time = null) => new(async ct =>
    {
        if (Down) throw new IOException("pipe not found");
        Connects++;
        var (client, server) = DuplexStream.CreatePair();
        var session = new HelperSession(server, this, new HelperServerContext(NullAuditLog.Instance),
            new ClientIdentity(42, @"C:\Program Files\Spruce\Spruce.exe", "bob", "S-1-5-21-1-2-3-1001"));
        _sessions.Add(Task.Run(() => session.RunAsync(_stop.Token)));
        var c = new HelperClient(client);
        var hello = await c.HelloAsync("test", ct);
        return (c, hello);
    }, time);

    public Task<HelperResult> HandleAsync(HelperRequest request, RequestContext context)
    {
        if (request is HelloRequest)
            return Task.FromResult<HelperResult>(new HelloResult(IpcConstants.ProtocolVersion, "9.9.9", Capabilities.ToList(), true));
        Requests.Enqueue(request);
        return Handle(request, context);
    }

    public T Single<T>() where T : HelperRequest => Assert.Single(Requests.OfType<T>());

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { await Task.WhenAll(_sessions); } catch (Exception) { }
        _stop.Dispose();
    }
}

internal sealed class FakeRecycleMover : IRecycleMover
{
    public List<string> Moved { get; } = [];
    public HashSet<string> Fail { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Recycle Bin per drive ("C:\"): what it holds and its limit. Drives not here report no state.</summary>
    public Dictionary<string, RecycleBinState> Bins { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool TryRecycle(string path)
    {
        if (Fail.Contains(path)) return false;
        Moved.Add(path);
        return true;
    }
    public RecycleBinState? BinState(string path) =>
        RecycleBatch.VolumeOf(path) is { } v && Bins.TryGetValue(v, out var s) ? s : null;
}

/// <summary>Passes through to the fake file system but holds files under a Windows-style root, because the real
/// holding folder in these tests is a macOS/Linux temp path the fake can't address.</summary>
internal sealed class HoldingRedirectFs(FakeFileSystem inner) : IFileSystem
{
    public List<string> HeldRoots { get; } = [];
    public string ExpandEnvironment(string path) => inner.ExpandEnvironment(path);
    public bool DirectoryExists(string path) => inner.DirectoryExists(path);
    public bool FileExists(string path) => inner.FileExists(path);
    public IEnumerable<FileEntry> EnumerateFiles(string root, string pattern, bool recursive) => inner.EnumerateFiles(root, pattern, recursive);
    public IEnumerable<string> ExpandDirectoryGlob(string pathWithWildcards) => inner.ExpandDirectoryGlob(pathWithWildcards);
    public FileEntry? GetFileEntry(string path) => inner.GetFileEntry(path);
    public IReadOnlyList<string> ProfileFolders() => inner.ProfileFolders();
    public bool TryDeleteFile(string path) => inner.TryDeleteFile(path);
    public bool TryDeleteEmptyDirectory(string path) => inner.TryDeleteEmptyDirectory(path);
    public bool TryMoveToHolding(string path, string holdingRoot, out string? heldPath)
    {
        HeldRoots.Add(holdingRoot);
        return inner.TryMoveToHolding(path, @"C:\Hold\" + Path.GetFileName(holdingRoot), out heldPath);
    }
}

internal sealed class TestEnv : IAsyncDisposable
{
    private static readonly Lazy<CatalogBundle> RealCatalog = new(() => CatalogLoader.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "catalog")));

    public FakeSystem Sys { get; } = new();
    public FakeHelper Helper { get; } = new();
    public FakeRecycleMover Recycle { get; } = new();
    public InMemorySettingsStore Settings { get; } = new();
    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "spruce-client-tests", Guid.NewGuid().ToString("N"));
    public HoldingRedirectFs Fs { get; }
    public ClientRuntime Rt { get; }

    public TestEnv(CatalogBundle? catalog = null)
    {
        Fs = new HoldingRedirectFs(Sys.Files);
        _catalog = catalog ?? RealCatalog.Value;
        Rt = RuntimeWith(Helper.Connection(Sys.Clock));
    }

    private readonly CatalogBundle _catalog;

    /// <summary>A second runtime over the same machine and data folder (history, journals, holds) with another helper
    /// connection: the app started again, for example without the helper.</summary>
    public ClientRuntime RuntimeWith(IHelperConnection helper) =>
        new(Sys.AllServices with { Core = Sys.Access with { Files = Fs } }, helper, new ClientCatalog(_catalog),
            new ClientOptions { DataDirectory = DataDir, CatalogDirectory = "unused" }, Settings, Recycle, Sys.Clock,
            reparseProbe: Sys.Files, fileReader: Sys.Files);

    public static CatalogBundle Catalog => RealCatalog.Value;

    public async ValueTask DisposeAsync()
    {
        await Rt.Helper.DisposeAsync();
        await Helper.DisposeAsync();
        try { Directory.Delete(DataDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

internal sealed class ListProgress<T> : IProgress<T>
{
    public ConcurrentQueue<T> Items { get; } = new();
    public void Report(T value) => Items.Enqueue(value);
}
