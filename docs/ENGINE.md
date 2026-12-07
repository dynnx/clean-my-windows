# Spruce.Core engine API

Pure C# (net10.0). No Windows API calls: everything goes through `Spruce.Core.Abstractions` (`SystemAccess`, `SystemServices`). Spruce.Windows implements those; `Spruce.Core.Tests/Fakes` has public in-memory versions of every interface (`FakeSystem` wires them all and gives `Access`, `AllServices` and `Snapshot()`).

## Additions beside the frozen contract

`Spruce.Core.IO` (new file, the Abstractions files are unchanged):

| Type | Use |
|---|---|
| `IFileReader` / `PhysicalFileReader` | Reads file bytes for duplicate hashing. The physical one is plain .NET, so Spruce.Windows can use it as is |
| `IReparsePointProbe` / `PhysicalReparsePointProbe` | "Is this a symlink, junction or mount point?" Answers true when unsure. Used by the cleaner |
| `WinPath` | Windows path normalizing and containment as string work (same result on every OS) |

## Tweaks: `Spruce.Core.Engine.TweakEngine`

```csharp
var journal = new UndoJournal(@"C:\ProgramData\Spruce\journal");
var engine  = new TweakEngine(systemAccess, journal);

TweakState s = engine.Detect(tweak);               // On | Off | Partial | Unknown | NotApplicable
TweakState s2 = await engine.DetectAsync(tweak);   // also runs CommandStep.DetectArgs (exit 0 = On)

ApplyResult r = await engine.ApplyAsync(
    [new TweakChange(tweak, TurnOn: true), new TweakChange(other, TurnOn: false)],
    new ApplyOptions { Title = "Privacy", ExpertMode = false, ContinueWithoutRestorePoint = false },
    progress /* IProgress<ApplyProgress> */, ct);
// r.Outcome: Completed | CompletedWithErrors | Refused | RestorePointFailed | Cancelled
// r.RestorePoint: NotNeeded | Created | Reused | Failed
// r.Changes[i].Status: Applied | PartiallyApplied | Failed | NotApplicable | Skipped, with per-step Failures
// r.RestartNeeds: distinct, worst first (Reboot, SignOut, Explorer). r.RunId → journal.

await engine.UndoRunAsync(r.RunId!);
await engine.UndoTweakAsync(r.RunId!, "privacy.telemetry");
```

Rules:
- **Expert**: any Expert tweak without `ExpertMode` refuses the whole run. Nothing changes, no journal run.
- **OS gating**: `Os.MinBuild`, `Os.MaxBuild`, `Os.LaptopOnly`. Such tweaks are `NotApplicable` and skipped.
- **Restore point**: needed when any change is Moderate or Expert, or contains a `CommandStep` with `UndoArgs == null`. Reused if `LastCreatedUtc` is under 24 h old. If Windows can't make one, the run stops (`RestorePointFailed`) unless `ContinueWithoutRestorePoint` is set.
- **Journal first**: each step's prior state is written before the change, and the result after it. A failed step is reported and the run carries on.
- **Turning OFF** (steps run in reverse): `OffValue` → `OffDelete` → the prior state Spruce recorded when it last turned the step on → a sensible inverse (registry value deleted; key created or deleted; service Disabled→Manual, Manual→Automatic; task flipped; app reinstalled). A command without `UndoArgs` can't be turned off: that step fails and tells the user to use the restore point.
- Store apps are removed with `alsoDeprovision: false`, so they can be reinstalled.
- `CommandStep.File` is expanded (`%WINDIR%`) and run only through `IProcessRunner`. A non-zero exit code is a failure.

## Journal: `Spruce.Core.Journal.UndoJournal`

One JSON-lines file per run, `run-<yyyyMMdd-HHmmss-xxxxxx>.jsonl`. It is append-only, and every write is atomic: temp file, then rename. Line types: `run`, `step` (with the prior `StepState`), `result`, `undone`. `StepState` kinds: `registryValue` (value or absence, plus `missingKeyFrom`, the top-most key that didn't exist), `registryKey`, `service`, `scheduledTask`, `appx`, `command`.

`ListRuns()` returns runs newest first. `GetRun(id)` returns `JournalRun` with its `JournalEntry` list (`Ok`, `Undone`, `UndoError`). `UndoRunAsync` / `UndoTweakAsync(runId, …, SystemAccess)` work from any instance, for example after the helper restarts.

## Cleanup: `Spruce.Core.Cleanup`

```csharp
var handlers = JunkHandlers.CreateDefault(sys, recycleBin);          // RecycleBin, ComponentStore (DISM), DeliveryOptimization, WindowsOld
var scanner  = new JunkScanner(fs, runningApps, recycleBin, clock, handlers, probe);
JunkScanReport rep = await scanner.ScanAsync(catalog.Junk, progress, ct);
// rep.Groups (by rule.Group), rep.TotalBytes, rep.SelectedBytes, rep.AppsToClose
// finding.Status: Ready | Empty | AppRunning ("Close Chrome to clean this.") | Refused | Unavailable | Failed

var cleaner = new JunkCleaner(fs, probe, handlers, runningApps, new CleanOptions { HoldingRoot = null });
JunkCleanResult res = await cleaner.CleanAsync(rep.Findings.Where(f => f.Selected), progress, ct);
// to clean part of a finding: finding.WithOnly(paths). res.FreedBytes, res.Skipped (path + reason), res.HeldPaths
```

The cleaner deletes a file only when all of these hold:
- the scanner returned that path for that rule (a finding built elsewhere deletes nothing);
- the path normalizes (no `..` above the root, no `\\?\`, streams or wildcards);
- it is strictly inside one of the rule's roots, which are expanded again at clean time;
- neither the root nor the file is on the `PathGuard` denylist (drive roots, the Users folder and every profile root, Documents, Desktop, Pictures, Videos, Music, Downloads and OneDrive* in every profile, `%OneDrive%`, System32, SysWOW64, WinSxS, Program Files, the holding folder, 8.3 short-name roots; `%WINDIR%`, ProgramData and AppData only as a non-recursive literal file name);
- no part of the path is a reparse point;
- the rule's app isn't running.

Emptied folders are removed bottom-up. The rule root itself is never removed.

## Clutter, Space Lens

- `LargeOldFinder(fs, clock).Find(roots, new LargeOldOptions())`: 100 MB or more, or not used in a year and 10 MB or more.
- `DuplicateFinder(fs, reader).Find(roots)`: groups by size, then XxHash3 of the first and last 64 KB, then XxHash3 of the whole file. Suggests keeping the newest copy.
- `SimilarImages(fs, decoder).Find(roots, maxDistance: 10)`: dHash from `DecodeGray9x8`, grouped by single linkage. Suggests keeping the largest. `SimilarImages.DHash` and `Distance` are public.
- `DownloadsAnalyzer(fs, clock).Analyze()`: totals, categories, files older than 90 days, installers, archives.
- `DirectoryTreeBuilder(fs).Build(root, new SpaceLensOptions { TopN = 12, MaxDepth = 8 })` returns a `DirectoryNode` tree with sizes rolled up and an `IsOther` bucket ("N other items").

## Recommendations, Smart Care, formatting

- `RecommendationEngine.Evaluate(SystemSnapshot)` returns up to 5 tips, most important first. `CollectAsync(SystemServices)` builds the snapshot. Thresholds come from FEATURES.md §10.
- `SmartCareOrchestrator.CreateDefault(services, catalog, clock, probe).RunAsync(progress, ct)` runs the Cleanup, Protection, Performance, Applications and Clutter scanners in parallel. Progress is one weighted value that never goes backwards, with a ticker line. One failing scanner doesn't stop the others. It returns a card for each module (`Value`, `Unit`, `Sub`, `Payload`, `HasWork`) plus the recommendations.
- `Bytes.Format(n)` gives "4.21 GB", "640 MB", "12 KB", "0 B". It uses base 1024 (the same numbers as File Explorer), 3 significant digits, and never shows four digits before the unit. `Bytes.Split(n)` returns `("4.21", "GB")` for result cards.
