using System.Collections.Frozen;
using Spruce.Core.Catalog;
using Spruce.Core.Journal;

namespace Spruce.Helper;

/// <summary>Process-wide state: the catalog loaded from the install folder, the undo journal, junk scans.</summary>
internal sealed class HelperState
{
    public string Version { get; }
    /// <summary><see cref="Spruce.Ipc.CatalogHash"/> of the catalog folder this helper loaded (null when it had none).
    /// Sent in the hello; a client with another hash is refused.</summary>
    public string? CatalogHash { get; init; }
    public CatalogBundle Catalog { get; }
    public FrozenDictionary<string, TweakDefinition> Tweaks { get; }
    public FrozenDictionary<string, JunkRule> JunkRules { get; }
    /// <summary>Store app names the helper may remove or reinstall: every AppxStep package in the catalog, minus the protected set.</summary>
    public FrozenSet<string> RemovableAppx { get; }
    public UndoJournal Journal { get; }
    /// <summary>Serialises journal access between a running change and concurrent list/detect reads.</summary>
    public SemaphoreSlim JournalGate { get; } = new(1, 1);
    /// <summary>Held while the helper runs programs as SYSTEM that must not overlap: tweak runs and undo, detect commands,
    /// DISM junk scans and cleans, maintenance jobs. Always taken last (after JournalGate), so the two can't deadlock.</summary>
    public SemaphoreSlim ProgramGate { get; } = new(1, 1);
    /// <summary>One Defender scan at a time. Kept apart from the change lock: a full scan takes hours and must not leave
    /// every administrator's changes "busy" for that long.</summary>
    public SemaphoreSlim DefenderGate { get; } = new(1, 1);
    /// <summary>Held while hold folders are purged (start, daily, before a clean) or restored, so a hold is never deleted
    /// part-way through its restore. Taken on its own, never while waiting for another gate.</summary>
    public SemaphoreSlim HoldGate { get; } = new(1, 1);
    /// <summary>One whole-drive Space Lens read at a time (it holds the drive's file table in memory while it builds).</summary>
    public SemaphoreSlim LensGate { get; } = new(1, 1);
    public JunkScanStore Scans { get; }
    /// <summary>Registry cleaner scans (same rules as junk scans: token per account, 30 minutes, single use).</summary>
    public JunkScanStore RegistryScans { get; }
    /// <summary>One registry scan at a time across the helper (it reads three hives' Uninstall and App Paths keys).</summary>
    public SemaphoreSlim RegistryScanGate { get; } = new(1, 1);
    /// <summary>At most one registry scan start every 5 seconds across the helper: each one walks three hives and checks
    /// every referenced file, so a client can't keep SYSTEM busy with back-to-back scans.</summary>
    public RateGate RegistryScanRate { get; }
    public TimeProvider Time { get; }

    /// <summary>Never removed, whatever the catalog says (PLAN.md safety rule 4 and the shell's own packages).</summary>
    public static readonly FrozenSet<string> ProtectedAppx = new[]
    {
        "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.StorePurchaseApp", "Microsoft.SecHealthUI",
        "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost", "windows.immersivecontrolpanel",
        "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl", "Microsoft.Windows.CloudExperienceHost", "Microsoft.Windows.SecHealthUI",
        "MicrosoftWindows.Client.CBS", "MicrosoftWindows.Client.Core", "Microsoft.WindowsAppRuntime", "Microsoft.UI.Xaml",
        "Microsoft.VCLibs", "Microsoft.NET.Native.Framework", "Microsoft.NET.Native.Runtime", "Microsoft.Services.Store.Engagement",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public HelperState(CatalogBundle catalog, UndoJournal journal, string version, TimeProvider? time = null)
    {
        Version = version;
        Catalog = catalog;
        Time = time ?? TimeProvider.System;
        Tweaks = catalog.Tweaks.GroupBy(t => t.Id, StringComparer.Ordinal).ToFrozenDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        JunkRules = catalog.Junk.GroupBy(r => r.Id, StringComparer.Ordinal).ToFrozenDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        RemovableAppx = catalog.Tweaks.SelectMany(t => t.Steps).OfType<AppxStep>().Select(s => s.Package)
            .Where(p => !IsProtected(p))
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        Journal = journal;
        Scans = new JunkScanStore(Time);
        RegistryScans = new JunkScanStore(Time);
        RegistryScanRate = new RateGate(TimeSpan.FromSeconds(5), Time);
    }

    public static bool IsProtected(string package) =>
        ProtectedAppx.Contains(package) || ProtectedAppx.Any(p => package.StartsWith(p + ".", StringComparison.OrdinalIgnoreCase));

    /// <summary>Loads catalog\tweaks and catalog\junk next to the exe. A missing folder means an empty list (logged), not a crash.</summary>
    public static CatalogBundle LoadCatalog(string root, ILogger log)
    {
        var tweaksDir = Path.Combine(root, "tweaks");
        var junkDir = Path.Combine(root, "junk");
        if (!Directory.Exists(tweaksDir) || !Directory.Exists(junkDir))
        {
            log.LogError("Catalog folder {Root} is missing tweaks or junk; the helper will refuse every catalog id", root);
            return new CatalogBundle([], []);
        }
        var bundle = CatalogLoader.LoadDirectory(root);
        // Checked here, not only in tests: a catalogue shipped apart from the app must not be able to disable RpcSs or
        // delete HKLM\SYSTEM\CurrentControlSet\Services through a SYSTEM process. Such a tweak is dropped (its id is then
        // unknown to the helper) and logged; Spruce.Windows refuses the same targets again at the moment of change.
        var kept = new List<TweakDefinition>(bundle.Tweaks.Count);
        foreach (var t in bundle.Tweaks)
        {
            if (CriticalTargets.Refusal(t) is { } why) log.LogError("Catalog tweak dropped: {Reason}", why);
            else kept.Add(t);
        }
        return kept.Count == bundle.Tweaks.Count ? bundle : bundle with { Tweaks = kept };
    }
}
