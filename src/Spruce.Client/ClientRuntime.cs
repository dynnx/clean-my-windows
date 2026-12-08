using Spruce.Client.Catalog;
using Spruce.Client.Helper;
using Spruce.Client.Platform;
using Spruce.Client.State;
using Spruce.Core.Abstractions;
using Spruce.Core.IO;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Client;

/// <summary>Everything the client services share: the machine (Spruce.Core abstractions over Spruce.Windows, as the
/// signed-in user), the helper connection, the catalog, and the per-user state files. One per app.</summary>
public sealed class ClientRuntime
{
    public ClientRuntime(
        SystemServices system,
        IHelperConnection helper,
        ClientCatalog catalog,
        ClientOptions options,
        ISettingsStore settings,
        IRecycleMover recycle,
        TimeProvider? time = null,
        IReparsePointProbe? reparseProbe = null,
        IFileReader? fileReader = null,
        IStandbyProbe? standby = null,
        WingetInventory? wingetInventory = null)
    {
        System = system;
        Helper = helper;
        Catalog = catalog;
        Options = options;
        Settings = settings;
        Recycle = recycle;
        Time = time ?? TimeProvider.System;
        ReparseProbe = reparseProbe ?? PhysicalReparsePointProbe.Instance;
        FileReader = fileReader ?? PhysicalFileReader.Instance;
        Standby = standby;
        WingetInventory = wingetInventory ?? new WingetInventory(system.Core.Processes, Time);
        History = new LocalHistory(options.HistoryPath);
        Holding = new HoldingStore(options.HoldingDirectory, HoldRestoreRefusal);
        MaintenanceDates = new MaintenanceDates(options.MaintenanceDatesPath);
    }

    public SystemServices System { get; }
    public IHelperConnection Helper { get; }
    public ClientCatalog Catalog { get; }
    public ClientOptions Options { get; }
    public ISettingsStore Settings { get; }
    public IRecycleMover Recycle { get; }
    public TimeProvider Time { get; }
    public IReparsePointProbe ReparseProbe { get; }
    public IFileReader FileReader { get; }
    public IStandbyProbe? Standby { get; }
    public WingetInventory WingetInventory { get; }
    public LocalHistory History { get; }
    public HoldingStore Holding { get; }
    public MaintenanceDates MaintenanceDates { get; }

    public DateTimeOffset Now => Time.GetLocalNow();

    /// <summary>Why a held file may not go back to <paramref name="original"/>, or null. The hold sits in this user's
    /// %LocalAppData%, where any program they run can plant files and edit the manifest. Spruce running as administrator
    /// would carry that write anywhere (a UAC bypass), so an elevated Spruce doesn't put files back at all; otherwise a
    /// file only goes back to a folder one of Spruce's own (per-user) cleanup rules cleans, never through a link, and
    /// never to a place the cleanup guard protects.</summary>
    internal string? HoldRestoreRefusal(string original)
    {
        if (System.Core.Info.IsElevated)
            return L.T("HoldRestoreElevated");
        if (!WinPath.TryNormalize(original, out var n)) return L.T("HoldRestoreNotPlainPath");
        var guard = new Spruce.Core.Cleanup.PathGuard(System.Core.Files, Options.HoldingDirectory);
        if (guard.FileRefusal(n) is { } why) return why;
        if (!Catalog.Junk.Any(r => !r.NeedsAdmin && Spruce.Core.Cleanup.JunkRoots.Covers(System.Core.Files, r, n)))
            return L.T("HoldRestoreNotRuleFolder");
        if (WinPath.Parent(n) is { } parent && Spruce.Core.Cleanup.JunkRoots.CrossesReparsePoint(ReparseProbe, parent))
            return L.T("HoldRestoreLink");
        return null;
    }

    /// <summary>Where the shell says the Known Folders are (redirected Documents, OneDrive roots). Tests replace it.</summary>
    internal Func<IReadOnlyList<string>> KnownFolderSource { get; set; } = KnownFolders.Current;

    /// <summary>The check before anything the user picked goes to the Recycle Bin (Space Lens, My Clutter, app
    /// leftovers). Built fresh for each scan or removal, so moved profiles and redirected folders are current.</summary>
    internal Spruce.Core.Cleanup.UserDeleteGuard DeleteGuard() =>
        new(System.Core.Files, KnownFolderSource(), [Options.DataDirectory, Options.CatalogDirectory, AppContext.BaseDirectory]);

    /// <summary>Expert mode from Settings, read at the moment of each change (the helper checks it again).</summary>
    public bool ExpertMode => Settings.Load().ExpertMode;

    /// <summary>True when the helper answers right now. Cheap: a missing helper (<see cref="OfflineHelperConnection"/>)
    /// says no at once, a connected one answers from its stored hello, and one that just failed to connect says no at
    /// once during the connection's back-off. Scans use it so they don't pick changes that need the helper.</summary>
    public async Task<bool> HelperReachableAsync(CancellationToken ct)
    {
        if (Helper is OfflineHelperConnection) return false;
        try
        {
            await Helper.HelloAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException) { return false; }   // HelperNeededException, a refused hello, a closed connection
    }

    /// <summary>Raised whenever the undo history gains or changes an entry.</summary>
    public event EventHandler? HistoryChanged;

    internal CleanupEngine Cleanup => _cleanup ??= new CleanupEngine(this);
    private CleanupEngine? _cleanup;

    internal TweakGateway Tweaks => _tweaks ??= new TweakGateway(this);
    private TweakGateway? _tweaks;

    /// <summary>Tweaks and Store-app steps that run here, as the user, with their own journal. Exactly one per runtime:
    /// two journal objects over one folder would each miss the other's runs.</summary>
    internal LocalTweaks LocalTweaks => LazyInitializer.EnsureInitialized(ref _localTweaks, ref _localTweaksGate, () => new LocalTweaks(this));
    private LocalTweaks? _localTweaks;
    private object? _localTweaksGate;

    /// <summary>Held cleanups on both sides: this user's own hold and the helper's.</summary>
    internal CleanupHolds Holds => _holds ??= new CleanupHolds(this);
    private CleanupHolds? _holds;

    internal AppsState Apps { get; } = new();

    /// <summary>Files My Clutter listed (ids are "f:" + path).</summary>
    internal ListedPaths ClutterListed { get; } = new();

    /// <summary>Files and folders Space Lens showed in its map.</summary>
    internal ListedPaths LensListed { get; } = new();

    /// <summary>Adds an entry to the undo history and raises <see cref="HistoryChanged"/>.</summary>
    public HistoryEntry Record(ModuleId module, string title, string detail, UndoKind undo = UndoKind.None, string? undoArg = null, string? id = null)
    {
        var rec = History.Add(new LocalHistoryRecord(id ?? "h-" + Guid.NewGuid().ToString("N")[..12], Now, module, title, detail, undo, undoArg));
        RaiseHistoryChanged();
        return rec.ToEntry();
    }

    internal void RaiseHistoryChanged() => HistoryChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Per-session cache of what the Applications services listed, so later calls can find an app by id even
/// after it was uninstalled (its leftovers are looked up then).</summary>
internal sealed class AppsState
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Core.Abstractions.InstalledApp> _apps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, Leftover>> _leftovers = new(StringComparer.Ordinal);

    public void Remember(IEnumerable<Core.Abstractions.InstalledApp> apps)
    {
        lock (_gate) foreach (var a in apps) _apps[a.Id] = a;
    }

    public Core.Abstractions.InstalledApp? Find(string id)
    {
        lock (_gate) return _apps.GetValueOrDefault(id);
    }

    public void RememberLeftovers(string appId, Dictionary<string, Leftover> map)
    {
        lock (_gate) _leftovers[appId] = map;
    }

    public IReadOnlyDictionary<string, Leftover> Leftovers(string appId)
    {
        lock (_gate) return _leftovers.TryGetValue(appId, out var m) ? m : new Dictionary<string, Leftover>();
    }
}
