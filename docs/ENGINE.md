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
var journal = new UndoJournal(@"C:\ProgramData\Clean My Windows\journal");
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
- **Turning OFF** (steps run in reverse): `OffValue` → `OffDelete` → the prior state Clean My Windows recorded when it last turned the step on → a sensible inverse (registry value deleted; key created or deleted; service Disabled→Manual, Manual→Automatic; task flipped; app reinstalled). A command without `UndoArgs` can't be turned off: that step fails and tells the user to use the restore point.
- Store apps are removed with `alsoDeprovision: false`, so they can be reinstalled.
- `CommandStep.File` is expanded (`%WINDIR%`) and run only through `IProcessRunner`. Exit code 3
  (`StepOps.RefusedExitCode`) means the script checked first and changed nothing (Repair Windows Update while an update
  installs): a plain failure. Any other non-zero exit is journaled like a timeout, as **interrupted** (outcome unknown):
  a multi-action script may have done part of its work (`New-Item` then a failed `icacls`, `Enable-WindowsOptionalFeature
  -All` enabling parents then failing), so undo and OFF never treat it as "nothing to reverse"; undo reports it and
  points to the restore point.
- **Turning OFF without a record**: a registry value or key under a policy path (`\Policies\`, `\PolicyManager\`)
  that no Clean My Windows run really changed (an ON whose after-state differs from its prior, any tweak) is refused and left
  alone: it is most likely the organisation's own (Group Policy, Intune). A key a step makes is deleted on OFF only
  while it holds nothing but its (Default) value.
- **Services with dependents**: a `stopNow` service step doesn't stop a service another running service depends on
  (`IServiceControl.HasRunningDependents`); its new startup type applies at the restart. Stopping would stop the
  dependents too, and the journal records only the named service. `WinServiceControl.Stop` never stops dependents.
- **Critical targets** (`Spruce.Core.Catalog.CriticalTargets`): services, task folders and HKLM keys no catalogue entry
  may change. The helper drops such tweaks at catalogue load; `Spruce.Windows` refuses them again at the change.

## Journal: `Spruce.Core.Journal.UndoJournal`

One JSON-lines file per run, `run-<yyyyMMdd-HHmmss-xxxxxx>.jsonl`. It is append-only: each record is appended to the end of its run file, written through and flushed (`FileOptions.WriteThrough`, `Flush(true)`) before the call returns, so a step's prior state is on disk before the step is applied. Until phase 5 every record rewrote the whole file (temp file, then a written-through rename), which grew with the square of the run's length. A crash part-way through a write leaves at most a torn last line: reading skips it, and the next record written to that file starts on a new line. Lookups by tweak step and by target (`FindPriorForTurningOff`, `HeldByOtherTweak`, `SpruceChanged`, `LatestCommandOn`) go through an index of which runs touch what, and each run's read model is cached until a record is added to it. Line types: `run`, `step` (with the prior `StepState`), `result`, `undone`. `StepState` kinds: `registryValue` (value or absence, plus `missingKeyFrom`, the top-most key that didn't exist), `registryKey`, `service`, `scheduledTask`, `appx`, `command`, and for My Tools (helper `ToolOperations`) `dns` (one adapter's IPv4/IPv6 servers or DHCP), `powerSetting` (scheme, subgroup, setting, AC index) and `file` (path, backup copy, SHA-256). `StepOps` hands those three to `Spruce.Core.Tools.ToolStates`, which checks the target still holds what the run left (`Holds`) before restoring, verifies a file backup's hash first, and flushes the DNS cache after a DNS or hosts restore.

Retention (`JournalRetention`, applied by `Prune()` whenever a run begins): a run older than a year is removed whatever it holds; a run that isn't one of the newest 200 is removed once it has nothing left to undo (every step undone, or no steps); every other run is kept, so a run with a step that isn't undone stays until it is a year old (undo, turning a toggle off and "another tweak holds this" all read it); a run still running is never removed. Age is read from the wall clock.

`ListRuns()` returns runs newest first. `GetRun(id)` returns `JournalRun` with its `JournalEntry` list (`Ok`, `Undone`, `UndoError`). `UndoRunAsync` / `UndoTweakAsync(runId, …, SystemAccess)` work from any instance, for example after the helper restarts.

- Undo leaves a setting that another tweak, still on, set to the same value (`HeldByOtherTweak`, the check OFF already
  used): privacy.copilot and privacy.windows-ai both set TurnOffWindowsCopilot, so undoing the first run reports
  "left as it is, because Remove Windows AI features is still on" instead of switching Copilot back. Toggles that change
  the same target must run on the same side (both helper or both client), so one journal sees both; a Client test checks it.
- `EntryRefusal` (optional): entries it refuses are never undone, never used as the prior for OFF, and never count as
  holding a setting. The client sets it to `JournalTrust.MatchCatalog(..., perUserOnly: true)`: its journal is in the
  user's `%LocalAppData%`, which any program the user runs can write, so an entry is used only when it is exactly the
  catalogue step it claims (same tweak, step, registry value/key, service, task or Store app; a command's own program
  and arguments) and acts on the account's own settings (HKCU, a Store app, a catalogue command). A planted record
  can't make an elevated Clean My Windows write HKLM or run another program. The helper's journal is SYSTEM/Administrators-only.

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

Handler estimates (DISM's analyse can take up to 15 minutes) run in the background beside the file rules, two at a
time (`JunkScanner.MaxHandlerConcurrency`); findings still come back in rule order and "first rule wins" for a file two
file rules match is unchanged. A successful DISM analysis is reused for 10 minutes by every handler on the same process
runner (`ComponentStoreHandler.AnalysisLifetime`); a component cleanup forgets it.

The cleaner deletes a file only when all of these hold:
- the scanner returned that path for that rule (a finding built elsewhere deletes nothing);
- the path normalizes (no `..` above the root, no `\\?\`, streams or wildcards);
- it is strictly inside one of the rule's roots, which are expanded again at clean time;
- neither the root nor the file is on the `PathGuard` denylist (drive roots, the Users folder and every profile root, Documents, Desktop, Pictures, Videos, Music, Downloads and OneDrive* in every profile, `%OneDrive%`, System32, SysWOW64, WinSxS, Program Files, the holding folder, 8.3 short-name roots; `%WINDIR%`, ProgramData and AppData only as a non-recursive literal file name);
- no part of the path is a reparse point (the file is asked every time; the folders above it once per rule, since the delete itself refuses a file whose final path changed, see `SafeFileOps`);
- the rule's app isn't running.

Emptied folders are removed bottom-up. The rule root itself is never removed.

- Profiles: `IFileSystem.ProfileFolders()` (Windows: every `S-1-5-21-…` entry in ProfileList) adds every account's
  profile to the guard, wherever it lives (`D:\Users\bob`). In the helper `%USERPROFILE%` is SYSTEM's, so before this
  only `%SystemDrive%\Users` was protected there.
- `%TEMP%` is used only when it is a real temp folder (`%LOCALAPPDATA%\Temp` or a numbered session folder under it,
  `%SystemRoot%\Temp`, or a folder literally named Temp/Tmp that isn't a known folder); 8.3 short forms are expanded
  first. Otherwise the user-temp rule is Refused ("Your TEMP points to …, which isn't a temp folder").
- Files are deleted or moved through a handle opened with no sharing (`SafeFileOps`): a file any program still has
  open, even with `FILE_SHARE_DELETE`, fails to open and stays as "in use". A DLL that is loaded (mapped) with no open
  handle can still be renamed into the hold; Windows doesn't expose that as a sharing conflict.
- The Recycle Bin handler empties the bin only when it holds no more than the scan showed
  (`IJunkHandler.CleanAsync(rule, scanned, ct)`); anything deleted since would be destroyed with it.
- `PurgeClock(stateFile)`: holds expire by the wall clock; when it is more than 30 days past the last purge pass,
  nothing is purged for another 7 days, and a state file that can't be read means "don't purge". Used by the client's
  `HoldingStore` and the helper's hold purge.

## My Tools: `Spruce.Core.Tools`

Pure pieces the helper and the client share, all tested on macOS (`ToolsCoreTests`):

- `HostsFile`: parse, validate (`IsValidAddress`, `IsValidHost`, `IsValidComment`; at most 2,000 entries, 200-character comments), and render (kept comment and blank lines, then one record per line; a disabled record is written as `# address host`).
- `DnsProviders` (fixed Cloudflare, Google, Quad9 addresses; `Identify` maps servers back to a provider) and `DnsCommands` (the `netsh` argument lists, address family checked).
- `PowercfgSettings` (`IPowerSettings` over `powercfg.exe`; `/qh` parsed by position so localized labels don't matter).
- `RegistryCleaner` (orphaned uninstall entries and broken App Paths only; see docs/HELPER.md §3), `ShadowCopyPolicy` (newest per volume is kept).
- `ConsoleOutputDecoder`: console bytes to lines. Detects UTF-16LE (sfc), splits on `\r` and `\n`, and collapses lines a program redraws in place (DISM's progress bar): a redrawn line is passed on only when its words change or its percentage moves 10 points or reaches 100. `IProcessRunner.RunStreamingAsync` uses it.

## Clutter, Space Lens

- `LargeOldFinder(fs, clock).Find(roots, new LargeOldOptions())`: 100 MB or more, or not used in a year and 10 MB or more.
- `DuplicateFinder(fs, reader).Find(roots)`: groups by size, then XxHash3 of the first and last 64 KB, then XxHash3 of the whole file, then confirms each group byte by byte. Hard links (same `FileIdentity` from an `IFileIdProbe`, which `WinFileSystem` is) count as one file, never as copies. Folders that look like projects or repositories (`.git`, `node_modules` and the like) are skipped. Suggests keeping the newest copy outside Downloads and Temp.
- `SimilarImages(fs, decoder).Find(roots, maxDistance: 5)`: dHash from `DecodeGray9x8`, grouped by complete linkage (every pair in a group within the distance, so dark shots or screenshots can't chain into one big group), at most 12 photos a group. Suggests keeping the largest; the client ticks nothing by default. `SimilarImages.DHash` and `Distance` are public.
- `DownloadsAnalyzer(fs, clock).Analyze()`: totals, categories, files older than 90 days, installers, archives. Installers offered for removal are only `.exe`/`.msi` files at the top level of Downloads, at least 14 days old, with no `.dll` beside them (a portable app's folder is not an installer).
- `DirectoryTreeBuilder(fs).Build(root, new SpaceLensOptions { TopN = 12, MaxDepth = 8 })` returns a `DirectoryNode` tree with sizes rolled up and an `IsOther` bucket ("N other items"). Files come from an `ISpaceLensSource` (the seam for a future MFT reader): `WinFileSystem` reads each folder with `GetFileInformationByHandleEx` (allocated size and file id per entry, no per-file open), walks the root's top-level folders in parallel and never enters a reparse point; elsewhere `FileSystemLensSource` over IFileSystem. Sizes are allocation sizes when known, and each file id is counted once (WinSxS and System32 share most files through hard links).

## Recommendations, Smart Care, formatting

- `RecommendationEngine.Evaluate(SystemSnapshot)` returns up to 5 tips, most important first. `CollectAsync(SystemServices)` builds the snapshot. Thresholds come from FEATURES.md §10.
- `SmartCareOrchestrator.CreateDefault(services, catalog, clock, probe).RunAsync(progress, ct)` runs the Cleanup, Protection, Performance, Applications and Clutter scanners in parallel. Progress is one weighted value that never goes backwards, with a ticker line. One failing scanner doesn't stop the others. It returns a card for each module (`Value`, `Unit`, `Sub`, `Payload`, `HasWork`) plus the recommendations.
- `Bytes.Format(n)` gives "4.21 GB", "640 MB", "12 KB", "0 B". It uses base 1024 (the same numbers as File Explorer), 3 significant digits, and never shows four digits before the unit. `Bytes.Split(n)` returns `("4.21", "GB")` for result cards.
