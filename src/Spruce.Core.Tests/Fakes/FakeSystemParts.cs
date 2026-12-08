using System.Text;
using Spruce.Core.Abstractions;

namespace Spruce.Core.Tests.Fakes;

public sealed class FakeServiceControl : IServiceControl
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (ServiceStartup Startup, bool Running)> _svc = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DenyWrites { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Stop throws (a stop that timed out) for these services.</summary>
    public HashSet<string> FailStop { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Services that another running service depends on.</summary>
    public HashSet<string> WithRunningDependents { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool HasRunningDependents(string serviceName)
    {
        lock (_gate) return WithRunningDependents.Contains(serviceName);
    }

    public FakeServiceControl Add(string name, ServiceStartup startup, bool running = false)
    {
        lock (_gate) _svc[name] = (startup, running);
        return this;
    }

    public ServiceStartup? GetStartup(string serviceName)
    {
        lock (_gate) return _svc.TryGetValue(serviceName, out var s) ? s.Startup : null;
    }

    public void SetStartup(string serviceName, ServiceStartup startup)
    {
        lock (_gate)
        {
            if (DenyWrites.Contains(serviceName)) throw new UnauthorizedAccessException($"Access denied: {serviceName}");
            if (!_svc.TryGetValue(serviceName, out var s)) throw new InvalidOperationException($"No service {serviceName}");
            _svc[serviceName] = (startup, s.Running);
        }
    }

    public bool IsRunning(string serviceName)
    {
        lock (_gate) return _svc.TryGetValue(serviceName, out var s) && s.Running;
    }

    public void Stop(string serviceName)
    {
        lock (_gate)
        {
            if (FailStop.Contains(serviceName)) throw new TimeoutException($"{serviceName} did not stop in time");
            if (_svc.TryGetValue(serviceName, out var s)) _svc[serviceName] = (s.Startup, false);
        }
    }

    public void Start(string serviceName)
    {
        lock (_gate)
        {
            if (!_svc.TryGetValue(serviceName, out var s)) throw new InvalidOperationException($"No service {serviceName}");
            if (s.Startup == ServiceStartup.Disabled) throw new InvalidOperationException("Disabled services can't start");
            _svc[serviceName] = (s.Startup, true);
        }
    }

    public string Snapshot()
    {
        lock (_gate)
            return string.Concat(_svc.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key}={kv.Value.Startup},{kv.Value.Running}\n"));
    }
}

public sealed class FakeScheduledTasks : IScheduledTasks
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, bool> _tasks = new(StringComparer.OrdinalIgnoreCase);

    public FakeScheduledTasks Add(string path, bool enabled) { lock (_gate) _tasks[path] = enabled; return this; }

    public bool? IsEnabled(string taskPath) { lock (_gate) return _tasks.TryGetValue(taskPath, out var e) ? e : null; }

    public void SetEnabled(string taskPath, bool enabled)
    {
        lock (_gate)
        {
            if (!_tasks.ContainsKey(taskPath)) throw new InvalidOperationException($"No task {taskPath}");
            _tasks[taskPath] = enabled;
        }
    }

    public string Snapshot() { lock (_gate) return string.Concat(_tasks.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key}={kv.Value}\n")); }
}

/// <summary>Installed packages plus a "Store" that can bring removed ones back exactly as they were.</summary>
public sealed class FakeAppxPackages : IAppxPackages
{
    private readonly Lock _gate = new();
    private readonly List<AppxPackage> _installed = [];
    private readonly Dictionary<string, List<AppxPackage>> _store = new(StringComparer.OrdinalIgnoreCase);
    public bool StoreReachable { get; set; } = true;
    public List<(string Name, bool Deprovision)> Removals { get; } = [];

    public FakeAppxPackages Add(string name, long size = 50_000_000, bool provisioned = true)
    {
        var p = new AppxPackage(name, $"{name}_1.0.0.0_x64__8wekyb3d8bbwe", name.Split('.').Last(), size, false, provisioned);
        lock (_gate) { _installed.Add(p); _store[name] = [p]; }
        return this;
    }

    public IReadOnlyList<AppxPackage> ListInstalled() { lock (_gate) return _installed.ToList(); }

    public void Remove(string name, bool alsoDeprovision)
    {
        lock (_gate)
        {
            Removals.Add((name, alsoDeprovision));
            _installed.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    public Task<bool> ReinstallAsync(string name, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!StoreReachable || !_store.TryGetValue(name, out var pkgs)) return Task.FromResult(false);
            if (!_installed.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) _installed.AddRange(pkgs);
            return Task.FromResult(true);
        }
    }

    public string Snapshot()
    {
        lock (_gate)
            return string.Concat(_installed.OrderBy(p => p.PackageFullName, StringComparer.Ordinal)
                .Select(p => $"{p.Name}|{p.PackageFullName}|{p.DisplayName}|{p.SizeBytes}|{p.IsFramework}|{p.IsProvisioned}\n"));
    }
}

/// <summary>Records every call. Answers through Handler (default: exit 0, empty output).</summary>
public sealed class FakeProcessRunner : IProcessRunner
{
    private readonly Lock _gate = new();
    public List<(string File, IReadOnlyList<string> Args)> Calls { get; } = [];
    public Func<string, IReadOnlyList<string>, ProcessResult> Handler { get; set; } = (_, _) => new ProcessResult(0, "", "");

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate) Calls.Add((fileName, args.ToList()));
        return Task.FromResult(Handler(fileName, args));
    }

    public IReadOnlyList<string> CommandLines() { lock (_gate) return Calls.Select(c => c.File + " " + string.Join(' ', c.Args)).ToList(); }
}

public sealed class FakeRestorePoints : IRestorePoints
{
    public bool Succeeds { get; set; } = true;
    public DateTimeOffset? Last { get; set; }
    public int Created { get; private set; }
    public List<string> Descriptions { get; } = [];
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public Task<bool> CreateAsync(string description, CancellationToken ct)
    {
        Descriptions.Add(description);
        if (!Succeeds) return Task.FromResult(false);
        Created++;
        Last = Clock.GetUtcNow();
        return Task.FromResult(true);
    }

    public DateTimeOffset? LastCreatedUtc() => Last;
}

public sealed class FakeSystemInfo : ISystemInfo
{
    public OsInfo Os { get; set; } = new(26100, 2605, "Professional", false, false, false);
    public bool IsElevated { get; set; } = true;
}

public sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

public sealed class FakeRunningApps : IRunningApps
{
    public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RunningApp> Top { get; } = [];
    public List<int> QuitRequests { get; } = [];
    public bool IsRunning(string processName) { lock (Running) return Running.Contains(processName); }
    public IReadOnlyList<RunningApp> TopByUsage(int count) => Top.Take(count).ToList();
    public bool TryQuit(int processId) { QuitRequests.Add(processId); return true; }
}

public sealed class FakeRecycleBin : IRecycleBin
{
    public long SizeBytes { get; set; }
    public long ItemCount { get; set; }
    public bool EmptySucceeds { get; set; } = true;
    /// <summary>The bin's index entries; null = can't be listed (the default, like an IRecycleBin without the method).</summary>
    public List<RecycleBinEntry>? Entries { get; set; }
    public int EmptyCalls { get; private set; }
    public (long SizeBytes, long ItemCount) Query() => (SizeBytes, ItemCount);
    public IReadOnlyList<RecycleBinEntry>? ListEntries() => Entries?.ToList();
    public bool Empty()
    {
        EmptyCalls++;
        if (!EmptySucceeds) return false;
        SizeBytes = 0; ItemCount = 0;
        Entries?.Clear();
        return true;
    }
}

public sealed class FakeDefender : IDefender
{
    public DefenderStatus Status { get; set; } = new(true, true, DateTimeOffset.UtcNow, "1.1.24090.11", DateTimeOffset.UtcNow);
    public List<DefenderThreat> Threats { get; } = [];
    public List<DefenderScanKind> Scans { get; } = [];
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    public async Task<DefenderStatus> GetStatusAsync(CancellationToken ct)
    {
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
        return Status;
    }
    public Task ScanAsync(DefenderScanKind kind, IProgress<double>? progress, CancellationToken ct) { Scans.Add(kind); progress?.Report(1); return Task.CompletedTask; }
    public Task<IReadOnlyList<DefenderThreat>> GetThreatsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<DefenderThreat>>(Threats.ToList());
    public Task<bool> RemoveThreatsAsync(CancellationToken ct) { Threats.Clear(); return Task.FromResult(true); }
    public Task<bool> UpdateSignaturesAsync(CancellationToken ct) { Status = Status with { SignaturesUpdatedUtc = DateTimeOffset.UtcNow }; return Task.FromResult(true); }
}

public sealed class FakeStartupItems : IStartupItems
{
    public List<StartupItem> Items { get; } = [];
    public IReadOnlyList<StartupItem> List() => Items.ToList();
    public void SetEnabled(string id, bool enabled)
    {
        var i = Items.FindIndex(x => x.Id == id);
        if (i < 0) throw new InvalidOperationException($"No startup item {id}");
        Items[i] = Items[i] with { Enabled = enabled };
    }
    public FakeStartupItems AddMany(int count, bool enabled = true)
    {
        for (var i = 0; i < count; i++)
            Items.Add(new StartupItem($"item{Items.Count}", $"App {Items.Count}", "Contoso", $@"C:\Program Files\App{Items.Count}\app.exe", StartupSource.RunKeyUser, enabled, "Low"));
        return this;
    }
}

public sealed class FakeInstalledApps : IInstalledApps
{
    public List<InstalledApp> Apps { get; } = [];
    public Dictionary<string, List<Leftover>> LeftoversById { get; } = [];
    public IReadOnlyList<InstalledApp> List() => Apps.ToList();
    public Task<bool> UninstallAsync(InstalledApp app, CancellationToken ct) => Task.FromResult(Apps.RemoveAll(a => a.Id == app.Id) > 0);
    public IReadOnlyList<Leftover> FindLeftovers(InstalledApp app) => LeftoversById.TryGetValue(app.Id, out var l) ? l : [];
}

public sealed class FakeWinget : IWinget
{
    public bool IsAvailable { get; set; } = true;
    public List<WingetPackage> Upgrades { get; } = [];
    public List<string> Installed { get; } = [];
    public Task<IReadOnlyList<WingetPackage>> ListUpgradesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<WingetPackage>>(Upgrades.ToList());
    public Task<bool> UpgradeAsync(string id, IProgress<double>? progress, CancellationToken ct) { Upgrades.RemoveAll(u => u.Id == id); progress?.Report(1); return Task.FromResult(true); }
    public Task<bool> InstallAsync(string id, IProgress<double>? progress, CancellationToken ct) { Installed.Add(id); progress?.Report(1); return Task.FromResult(true); }
}

public sealed class FakeMachineState : IMachineState
{
    public List<DriveInfoLite> DriveList { get; } = [new("C:", "Windows", 1_000_000_000_000, 400_000_000_000, true, true)];
    public MetricsSnapshot Metrics { get; set; } = new(12, 8L << 30, 16L << 30, 0, 0, null, null);
    public bool Pending { get; set; }
    public IReadOnlyList<DriveInfoLite> Drives() => DriveList.ToList();
    public MetricsSnapshot Sample() => Metrics;
    public bool RestartPending() => Pending;
    public bool TryTrimStandbyMemory() => true;
}

/// <summary>Returns the 9×8 thumbnail registered for a path (case-insensitive).</summary>
public sealed class FakeImageDecoder : IImageDecoder
{
    public Dictionary<string, byte[]> Thumbs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[]? DecodeGray9x8(string path) => Thumbs.TryGetValue(path, out var t) ? t.ToArray() : null;
}

internal static class SnapshotText
{
    public static string Join(params string[] parts)
    {
        var sb = new StringBuilder();
        foreach (var p in parts) sb.Append(p).Append("----\n");
        return sb.ToString();
    }
}
