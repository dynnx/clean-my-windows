# Spruce.Client

Spruce.Client is the real implementation of every service interface in `src/Spruce.Presentation/Services`. It is a class library (`net10.0-windows10.0.19041.0`) that the WinUI app composes in place of `DemoServices`.

- **Reads** run in-process, as the signed-in user, over Spruce.Core and Spruce.Windows. These are scans, lists, states and sizes.
- **Changes to the machine** go to the elevated helper (CleanMyWindowsHelper service) through `Spruce.Ipc.HelperClient` over the named pipe. These are tweaks, privacy, presets, features, built-in apps, admin junk, maintenance and Defender.
- **Changes to the user's own files** run in-process, as the user. These are user junk, the Recycle Bin, clutter, Space Lens, startup entries in HKCU or the user's Startup folder, leftovers, winget, and Defender signature updates.

## Composition

```csharp
var status = await HelperAvailability.DetectAsync();           // service query + real hello over the pipe
var sc = new ServiceCollection();
if (status.State is HelperState.NotInstalled or HelperState.Stopped)
    sc.AddSingleton<IHelperConnection>(new OfflineHelperConnection(why));   // fail helper calls at once
sc.AddSpruceClient();                                          // or AddSpruceClient(new ClientOptions { ... })
services = sc.BuildServiceProvider().GetRequiredService<SpruceServices>();
// DemoServices only for --demo and the screenshot tour.
```

`AddSpruceClient` registers everything with `TryAdd`. If you register any of these first, your registration is used instead:

- `ISettingsStore` (default: `JsonFileSettingsStore` at `%LocalAppData%\Clean My Windows\settings.json`)
- `IClock`
- `ISoundService` (default: silent)
- `TimeProvider`
- `SystemServices` (default: `WindowsSystem.Create()`)
- `IHelperConnection` (default: the pipe)
- `ClientCatalog` (default: `<app>\catalog`)
- `IRecycleMover` (default: `SHFileOperationW` with undo)
- `IStandbyProbe` (default: WMI)

## HelperAvailability

`HelperAvailability.QueryService()` reads the `CleanMyWindowsHelper` Windows service. `DetectAsync()` then exchanges hello on the pipe. `Evaluate(service, hello, error)` is the pure decision:

| State | Meaning | Banner |
|---|---|---|
| Running | service running and hello answered | none; `IsAvailable` |
| NotInstalled | no service | "helper isn't installed … Reinstall Clean My Windows" |
| Stopped | stopped, paused or disabled | "service is stopped … Start it in Services" |
| Pending | starting or stopping | "helper is starting. Reopen Clean My Windows in a moment." |
| Unreachable | running, but the pipe failed or refused the caller | "couldn't reach its helper", or "a different version" on a version mismatch |

`HelperStatus.Capabilities` comes from hello. `Has("trimStandby")` and similar checks let the UI hide what the helper can't do.

## Helper connection and errors

`HelperConnection` opens the pipe lazily and reconnects after a disconnect. Failures are mapped as follows:

- Connect failures, `Disconnected` and `Unauthorized` become `HelperUnavailableException`, with text from `HelperErrors.UnavailableText`.
- `RestorePointFailed` becomes `RestorePointFailedException`. Nothing was changed.
- Other codes become an `InvalidOperationException` with a sentence for people (Busy, Expired, RateLimited, Unsupported, Internal). The helper's own message is kept for NotAllowed, NotFound and Failed.
- `NotAllowed` whose message ends "Run Clean My Windows as administrator and try again." (the helper's "needs elevation" answers: machine-wide tweaks and their undo, maintenance, junk that is deleted rather than held, `removeThreats`; docs/HELPER.md §3) becomes `ElevationRequiredException` (Spruce.Presentation.Services) carrying only the reason (`HelperErrors.ElevationReason`). A standard account's "only an administrator can change this" stays a plain NotAllowed. `ClientProtectionService.RemoveThreatsAsync` checks `OpInfo.Access` (`ElevatedAdminOnly`) against its own token first and throws the same exception without asking the helper.
- The view-models turn `ElevationRequiredException` into the "needs administrator rights" sheet (`HelperNoticeViewModel.OfferElevation` / `Fail`): the reason plus "Restart Clean My Windows as administrator", which calls `ElevatedRestartHandler(page)`. The app supplies that handler: release the single-instance key, `ElevatedRelaunch.Start(page)` (UAC `runas` with `--page <module>`, false when the prompt is declined), then quit. Without a handler the sheet explains how to run as administrator.
- Messages the client builds for people (`UserMessageException`, e.g. a partly undone run) are shown as they are by `UserMessages.Describe`.

### Newer reply fields (hello capabilities)

| Capability | Field | Client |
|---|---|---|
| `heldBytes` | `cleanJunk`: `heldBytes`, `holdExpiresUtc`; `freedBytes` leaves held bytes out | `CleanOutcome.FreedBytes` = freed now, `HeldBytes`/`HeldUntil` = the hold. Without the capability the helper's `freedBytes` is taken whole. The client's own cleaning splits the same way (`JunkCleanResult.DeletedBytes` / `HeldBytes`). Done screens and the history title say "X freed now, Y frees on <date>" (`Format.FreedAndHeld`) |
| `runEnds` | `listRuns`: `interrupted` | `HistoryEntry.Interrupted`; Settings › Undo history shows an "Interrupted" chip and keeps Undo. Without the capability the flag is ignored. The user's own journal is marked at open (`MarkInterruptedRuns`) and flags its runs too; an interrupted local run with no history line is listed as `lrun:<id>` |
| `setOutside` | tweak outcomes: `code` `setOutside` / `notRestoredUnfinished` | `TweakGateway.Applied.SetOutside` (helper code, or the local engine's `ChangeStatus.SetOutside`) → `ApplyResult.SetOutside` → `UserMessages.SetOutside`. Undo failures with `notRestoredUnfinished` (or the local journal's `Unfinished`) → `UserMessages.UndoIncomplete` |

Defender threats: for a standard account the helper keeps only resources in the caller's own profile or hive, so a threat may come back with none. `MapThreats` marks it `LocationHidden`; the Protection page shows "Outside your account. Only an administrator can see where." instead of an empty row.

## Routing

| Area | Read | Change |
|---|---|---|
| Junk, `needsAdmin: false` (%TEMP%, browser/app caches, Recycle Bin, user crash dumps) | in-process `JunkScanner` | in-process `JunkCleaner`; rules with `hold: true` (temp files, logs, the Spotify cache) held 7 days, the rest deleted |
| Junk, `needsAdmin: true` (Windows temp, update downloads, component store, system logs) | helper `scanJunk` (token) | helper `cleanJunk`, one call per run (the token is single-use, 30 min) |
| Tweaks, privacy, presets, features, built-in app removal | helper `detectTweaks` | helper `applyTweaks`: journaled run, undo with `undoRun`. Store-app steps and `needsAdmin: false` tweaks on the user's own account run in-process (`TweakRouting`). Toggles that change the same setting always run on the same side, so one journal sees both (explorer.open-to-this-pc runs in the helper like explorer.remove-home; LaunchTo) |
| Built-in app reinstall | | helper `reinstallAppx` |
| Maintenance | catalog plus local last-run dates | helper `runMaintenance` (`maint.*`), `trimStandby`; catalog actions via `applyTweaks`; icon cache rebuilt in-process |
| Defender | helper `defenderStatus` (falls back to in-process) | helper scan and remove threats; signature update in-process |
| Startup | in-process | in-process (HKLM / all-users entries throw "needs admin") |
| Apps, leftovers, winget updates and installs | in-process | in-process (the app's own uninstaller, winget) |
| Clutter, Space Lens | in-process | Recycle Bin, in-process; only paths the last scan listed |
| Free RAM | WMI standby counters | helper `trimStandby` |
| History | `%LocalAppData%\Clean My Windows\history.json` plus helper `listRuns` | see Undo |
| My Tools (`ClientToolsService`) | in-process: DNS per adapter (`IDnsSettings`), core parking (WMI Processor Information counters, `powercfg /qh`), the hosts file, the timer (`NtQueryTimerResolution`), installed third-party tools (fixed folders only), local fixed drives (`IMachineState.Drives()`: file system, SSD or not); helper `detectTweaks` for useplatformclock; helper `scanRegistry`, `listShadowCopies` | helper `setDns`, `setCoreParking`, `writeHosts`, `fixRegistry`, `deleteOldShadowCopies`, `runMaintenance` with `streamOutput`, `createRestorePoint`, `optimizeDrive` (streamed), `scheduleCheckDisk`; third-party tools open in-process with the shell |

App installs (App Installer page, My Tools' third-party cards): `ClientAppsService.InstallAsync` accepts only catalog
ids from `InstallCatalog`. An app that `winget export` already lists is skipped without running winget. Every other app
runs `winget install --id <id> --exact --source winget --silent --accept-package-agreements --accept-source-agreements
--disable-interactivity` as the signed-in user (`WinWinget.InstallPackageAsync`, `IWingetInstaller`), one after another,
with the output read live (`WingetInstallParser`: download percentage, then the install). The result comes from winget's
exit code (`WingetCodes`). The helper is not involved; a machine-scope installer raises its own UAC prompt. Cancel kills
winget only while it downloads; a started installer is never killed. Each app has a 30-minute timeout.

Why user junk isn't sent to the helper: the helper runs as SYSTEM, so `%LOCALAPPDATA%` and `%TEMP%` would expand to SYSTEM's profile.

## My Tools

`ClientToolsService` (the My Tools page; `DemoToolsService` is its `--demo` twin):

- **Capabilities.** Each helper change first checks hello (`dns`, `coreParking`, `hosts`, `registryCleaner`,
  `shadowCopies`). Missing: a plain "update the helper" message (`ToolSvcHelperTooOld`) and no request. No helper:
  `HelperNeededException` from the connection, as everywhere else. System Repair asks for `streamOutput` only when hello
  lists `maintenanceOutput`; otherwise the console shows the helper's one-line summary.
- **History.** DNS, core parking, hosts and registry fixes are journaled helper runs: the entry is `JournalRun`
  (`run:<runId>`), undone with `undoRun`. A DNS change that changed nothing records nothing. Deleting shadow copies is
  recorded with `UndoKind.None` and the detail "Can't be undone". A finished repair job is recorded without undo and
  sets the task's last-run date.
- **Expert gates.** `FixRegistryAsync` and `DeleteOlderShadowCopiesAsync` refuse while Expert mode is off (the helper
  checks `expertMode` again). The registry token from the last scan works once; only ids that scan listed are sent.
- **Hosts.** Read as the user (UTF-8, or Latin-1 when the bytes aren't UTF-8), checked with `HostsFile.Validate` before
  anything is sent; the helper keeps comment-only and blank lines.
- **Timer.** `PlatformClockForced` comes from the helper's detect of `gaming.platform-clock-default` (ON = not forced);
  null when the helper is away.
- **Third-party tools.** Autoruns, Revo Uninstaller, NVIDIA Profile Inspector and ParkControl (Install catalog ids
  `c-autoruns`, `c-revo`, `c-nvidia-profile-inspector`, `c-parkcontrol`) are found only in winget's Links and Packages
  folders and Program Files, again at launch; the card id names the tool, never a path. They open with the shell as the
  user, never through the helper.
- **Catalog reads.** `GetTweaksByIdAsync(ids)` returns catalog tweaks of any module (CPU Parker's timer fix, the debloat
  presets); null means "can't", and the view model falls back to the Tweaks service's list, as the demo does.
  `GetPowerPlansAsync(ids)` reads CPU Parker's two plans, which are catalog actions: "in use" is the active powercfg
  scheme, and Bitsum Highest Performance is available only when `powercfg /list` (`IPowerSettings.Schemes()`, default
  empty) has it. `CoreParkingSnapshot.MinCoresOnBatteryPercent` is shown, never changed.
- **Drives.** `GetDrivesAsync` lists local fixed drives in-process, system drive first; a drive with no label is
  named "Windows" (system) or "Local Disk". `IsSsd` is null when Windows didn't say (WMI `MediaType`, then the
  seek-penalty query). `OptimizeDriveAsync` sends `optimizeDrive` (needs `driveTools` in hello; the helper runs
  `defrag X: /O /U /V`, which picks TRIM or defragmentation for the drive itself) and streams the output into the
  console; `ScheduleCheckDiskAsync` sends `scheduleCheckDisk` (`fsutil dirty set X:`; the check runs at the next
  restart, `RestartNeeded` is true). Both are recorded with `UndoKind.None` ("Can't be undone"); only one letter is
  ever sent, and the helper accepts only a local fixed NTFS or ReFS drive.
- **Repair jobs.** Stop is offered only for jobs the helper may kill; SFC and DISM run to the end and the panel says why.
- **Platform seam.** `ToolsPlatform` holds the reads outside `SystemAccess` (counters, timer, hosts text, folders,
  launch) so tests replace them.

## Scan scope, Expert junk and the Tweaks list

- **Configure Scan.** `ClientScanService` implements `IScopedScanService`: a part the scope leaves out is not scanned
  at all (no helper request, no file walk), not just hidden. In Smart Care a left-out card is skipped whole.
- **Expert junk rules** (`risk: expert`, today only `junk.prefetch`): scanned only by Cleanup, only with Expert mode
  on, never selected by default. Smart Care never includes them (`SmartCare.CreateDefault` filters them out and the
  client sends `expertMode: false`); the helper refuses them in `scanJunk` without `expertMode`.
- **Tweaks page.** `ClientTweakService` lists Tweaks and Performance module toggles (services, gaming, MMCSS), so every
  catalog toggle has a switch somewhere; "Recommended" stays limited to the Tweaks module.
- **Windows 11 layout.** The Built-in apps tab of Applications has a strip with `context.classic-menu` and
  `taskbar.align-left`, read and applied through `ITweakService` as one journaled run (one undo).

## Ids

Review item ids carry their source:

| Prefix | Item |
|---|---|
| `u:<ruleId>` | junk cleaned by the client |
| `h:<helperItemId>` | junk cleaned by the helper |
| `mt:<id>` | maintenance task |
| `st:<id>` | startup item |
| `up:<wingetId>` | app update |
| `app:<id>` | installed app |
| `bi:<tweakId>` | built-in app |
| `pv:<tweakId>` | privacy item |
| `f:<path>` | clutter or Space Lens file (must have been listed by the last scan) |

Card keys:

| Module | Keys |
|---|---|
| Cleanup | `junk`, `browsers`, `recycle` |
| Smart Care | `cleanup`, `protection`, `performance`, `applications`, `clutter` |
| Protection | `threats`, `privacy` |
| Performance | `maintenance`, `startup` |
| Applications | `updater`, `uninstaller`, `builtin` |
| My Clutter | `large`, `duplicates`, `photos`, `downloads` |

## Undo

History entries record how they are undone (`UndoKind`):

- `JournalRun`: entry id `run:<runId>`; the helper's `undoRun`. Runs that are in the journal but have no local line are merged into the list. Interrupted runs (no end record) are flagged and can be undone like any run.
- `HeldCleanup`: files go back from `%LocalAppData%\Clean My Windows\Holding\<id>`. The full original path is kept in the held path (`C\Users\…`). A file whose place is taken stays held. Holds expire after 7 days (held back by `PurgeClock` when the clock jumps forward). The hold is in the user's own folder, so nothing in it is trusted: the manifest may only rename a file within the folder its held path mirrors, and `ClientRuntime.HoldRestoreRefusal` puts a file back only into a folder a client cleanup rule cleans (`JunkRoots.Covers`), outside `PathGuard`'s protected places, with no link on the way, and never while Clean My Windows runs elevated. A run folder is deleted as empty only when its files were listed successfully and there were none.
  System junk the helper cleaned is held by the helper (`listHoldings` / `restoreHolding`, docs/HELPER.md §3.1). `cleanJunk` names its hold (`holdRunId`), and the history entry links exactly that hold (`h:<runId>`, or `l:<id>|h:<runId>` when both sides held files); the client never guesses the hold from the list, which for an administrator includes other accounts' holds.
- `Startup`: re-enables or disables the entry.
- `None`: Recycle Bin moves (restore from the Recycle Bin), deleted caches, uninstalls and updates.
- Local runs (`lrun:`): undone from the user's own journal (`%LocalAppData%\Clean My Windows\journal`), which `LocalTweaks` opens with `JournalTrust`: an entry is acted on only when it is exactly the catalogue step this side runs (HKCU, a Store app, the catalogue's own command and arguments). A record any program could have planted there is reported as not matching and left alone.

`ShellRecycleMover` recycles only what Windows would really keep: a local fixed drive, a Recycle Bin not set to delete straight away (per-volume `NukeOnDelete`, the `NoRecycleFiles` policy), and an item within the bin's size limit for that drive (`MaxCapacity`, default about 5%). Anything else is reported as failed and left where it is, so "moved to the Recycle Bin" is always true.

My Clutter and app leftovers default to the safe side: similar photos and AppData leftovers start unticked, installers are only top-level files in Downloads (14 days or older, no `.dll` beside them), duplicates skip project folders and keep the copy outside Downloads/Temp, and every file is re-checked (size and write time against the scan) right before it is recycled. Leftover folders are `WinPath`-normalized, must sit exactly at `root\Name` or `root\Publisher\Name` under AppData, pass `PathGuard`, and a name made only of dots and spaces is refused (`LeftoverGuard`).

## Tests

`src/Spruce.Client.Tests` runs on macOS. It drives the real `HelperSession` (framing, hello, validation) over an in-memory pipe with a fake handler, and uses `Spruce.Core.Tests` fakes for the machine. `ToolsServiceTests` covers My Tools: requests and history entries per change, capability and Expert gates, streamed and summary repair output, hosts parsing, the single-use registry token, the platform clock, and finding and opening third-party tools. `Brief2FeatureTests` covers the Expert Prefetch rule (Cleanup only, Expert mode only, never Smart Care), scoped scans, the drive tools and the Performance toggles on the Tweaks list.

## Known gaps

- `WinStartupItems` doesn't fill `Impact` and `WinInstalledApps` doesn't fill `LastUsed`. As a result, "high-impact startup" and "unused apps" are usually empty, and the uninstaller card falls back to "Installed apps" with no review.
- The helper has no operations for: HKLM startup toggles, leftover removal outside the profile, Defender signature update, app uninstall and winget. These run as the user.
- `applyTweaks` with `ContinueWithoutRestorePoint` isn't offered in the UI. A failed restore point surfaces as `RestorePointFailedException`.
- Defender's `EngineVersion` is shown as the definitions version. The detection time of a threat isn't reported, so "now" is shown.
- Explorer-restart tweaks report `RestartNeeded = true`.

## Without the helper

The real services run even when the helper is missing. Reads that go to the helper fall back or leave a part out:

- tweak states: read in-process by `LocalTweaks` (`TweakGateway.DetectAsync` catches `HelperUnavailableException`);
- admin junk rules: left out of the scan with a note (`ScanCleanupSubNoHelper`);
- Undo history: the user's own journal and history file only;
- Space Lens: the folder walk instead of the NTFS file table;
- Defender status: read in-process.

Changes that need the helper throw `HelperUnavailableException`, a `HelperNeededException` (Spruce.Presentation), and the
view-models open the helper sheet for it.
