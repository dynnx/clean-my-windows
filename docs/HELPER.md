# Spruce.Helper: protocol, security model, install

*Written 2026-12-07. Code: `src/Spruce.Ipc` (wire contract, client, server session), `src/Spruce.Helper` (the service).*

The Clean My Windows UI runs as the signed-in user, without elevation. Anything that needs admin rights goes to **Spruce.Helper**, a
Windows service running as LocalSystem, over one named pipe (PLAN.md D5). The helper accepts **only catalog ids and a
fixed list of operations**. It never accepts a path to delete, a program to run, a command line or a script.

**Names (pre-1.0 rename, 2026-12-07).** Service `CleanMyWindowsHelper` ("Clean My Windows Helper"), pipe
`\\.\pipe\CleanMyWindows.Helper.v1`, executables `CleanMyWindows.exe` (app) and `CleanMyWindows.Helper.exe`, data
folders `%ProgramData%\Clean My Windows` and `%LocalAppData%\Clean My Windows` (one constant,
`Spruce.Core.ProductNames.DataFolderName`; pipe and service names in `Spruce.Ipc.IpcConstants`). Kept on purpose: the
`HKLM/HKCU\Software\Spruce\Saved*` registry keys that catalog command scripts use to keep prior values (the catalog
scripts and their undo data name them), the policy keys under `HKLM\SOFTWARE\Policies\Spruce`, and the `Spruce.*`
code names (namespaces, projects). Nothing had shipped, so there is no migration from the old names.

---

## 1. Transport

| | |
|---|---|
| Pipe | `\\.\pipe\CleanMyWindows.Helper.v1` (byte mode, overlapped I/O, at most 4 instances) |
| Client open | `NamedPipeClientStream(".", "CleanMyWindows.Helper.v1", InOut, Asynchronous, TokenImpersonationLevel.Identification)`: the helper can read who the caller is but can never act as the caller |
| Client check of the server | On Windows, `NamedPipeTransport.ConnectAsync` refuses a pipe whose owner is not SYSTEM or Administrators (stops a squatter, see §4) |
| Frame | 4-byte **little-endian** signed length, then that many bytes of UTF-8 JSON. Length must be 1..limit |
| Limits | Helper → client: 4 MB a frame. Client → helper: 256 KB a frame (requests carry only ids). A reader never allocates more than the limit, whatever the prefix says |

The client API is `Spruce.Ipc.HelperClient`, which works over any duplex `Stream` (the tests use in-memory pipes):

```csharp
var (client, hello) = await NamedPipeTransport.ConnectClientAsync("0.1.0", TimeSpan.FromSeconds(3), ct);
var scan  = await client.ScanJunkAsync(["junk.windows-temp", "junk.recycle-bin"], progress, ct);
var clean = await client.CleanJunkAsync(scan.ScanToken, scan.Items.Where(i => i.Status == JunkItemStatus.Ready).Select(i => i.ItemId).ToList(), progress, ct);
```

## 2. Messages

Every frame is one JSON object with an `"op"` discriminator and an `"id"`. Names are camelCase; enums are camelCase
strings (`"quick"`, `"busy"`). `"op"` may appear anywhere in the object. Unknown extra properties are ignored; a missing
or `null` required value is `malformedJson`.

### Requests (client → helper)

`id` is chosen by the client: positive, unique on the connection while the request is in flight. Every request may
also carry `traceId` (optional, 1-64 letters, digits and hyphens; left out when absent). `HelperClient` stamps each
request with one (the caller's `IpcTrace.Current`, else a new 12-character id); the helper writes it on the request's
audit lines (`trace`) and on its own log lines while the request runs, and the client attaches it to the
`HelperException` it throws (shown in `app.log`, never to people). One failure can be followed from the app's log into
the helper's.

| op | Body | Reply `result.kind` | Changes the PC |
|---|---|---|---|
| `hello` | `protocolVersion` (1), `clientVersion`, `catalogHash` (optional) | `hello`: `protocolVersion`, `helperVersion`, `capabilities[]`, `elevated`, `catalogHash` (optional). `catalogHash` is `CatalogHash.TryCompute(catalog\)` (SHA-256 over every `*.json`'s relative path and bytes, first 16 bytes as hex). When both sides know theirs and they differ, the helper answers `versionMismatch` with "Clean My Windows needs repairing … Reinstall Clean My Windows to fix this." (and the client refuses a reply whose hash differs the same way), because the two would disagree on catalog ids | no |
| `detectTweaks` | `tweakIds[]` (empty = every toggle in the catalog) | `tweakStates`: `states[]` of `{id, status: on/off/partial/notApplicable/unknown, note}` | no |
| `applyTweaks` | `changes[]` of `{id, on}`, `expertMode`, `continueWithoutRestorePoint` (optional, default false) | `run`: `runId`, `outcomes[]` of `{id, ok, error, code}`, `restart`, `restorePointCreated`, `cancelled`. `code` is optional: `setOutside` when turning off a command step Clean My Windows didn't run itself (the setting was made outside Clean My Windows, so its undo command is not run) | yes |
| `undoRun` | `runId` | `undo`: `runId`, `restored`, `skipped`, `failures[]` of `{id, ok, error, code}`; `code` `notRestoredUnfinished` = the step was cut off mid-change and its target no longer holds the value the step was setting, so it was left alone | yes |
| `undoTweak` | `runId`, `tweakId` | `undo` | yes |
| `listRuns` | (none) | `runList`: `runs[]` of `{runId, startedUtc, kind, itemCount, undone, interrupted}`. `interrupted` (optional, default false): the run has no end record because the helper stopped mid-run; it can still be undone (§3.2) | no |
| `scanJunk` | `ruleIds[]`, `expertMode` (optional, default false: Expert rules such as `junk.prefetch` are refused without it) | `junkScan`: `scanToken`, `expiresUtc`, `items[]` of `{itemId, ruleId, name, group, status, sizeBytes, fileCount, defaultSelected, samplePaths[], note}` | no |
| `cleanJunk` | `scanToken`, `itemIds[]` | `clean`: `freedBytes` (bytes deleted now; held bytes are not counted), `heldBytes` (optional, default 0: bytes moved into the 7-day hold, freed when it expires), `holdExpiresUtc` (optional: when this clean's hold is purged, `null` when nothing was held), `filesRemoved`, `filesSkipped`, `failedItemIds[]`, `holdRunId` (the run id of the hold this clean moved files into, `null` when it held nothing; the client links its history entry to exactly this hold) | yes |
| `runMaintenance` | `actionId` (see §2.3), `streamOutput` (optional, default false: the program's console output arrives as `output` / `outputError` progress, below) | `maintenance`: `actionId`, `ok`, `exitCode`, `summary`, `restart` | yes |
| `createRestorePoint` | (none) | `restorePoint`: `created`, `reusedRecent`, `lastCreatedUtc` | yes |
| `defenderStatus` | (none) | `defenderStatus` | no |
| `defenderScan` | `kind`: `quick` / `full` | `defenderThreats`: `threats[]`. For callers who are not administrators each threat's `resources[]` keeps only paths inside the caller's own profile or registry hive | yes (serialised) |
| `removeThreats` | (none) | `ok`. Elevated administrators only (§2.2) | yes |
| `removeAppx` | `names[]` (package Names, e.g. `Microsoft.BingNews`) | `appx`: `outcomes[]` of `{name, ok, error}` | yes |
| `reinstallAppx` | `names[]` | `appx` | yes |
| `trimStandbyMemory` | (none) | `ok` | yes |
| `listHoldings` | (none) | `holdingList`: `holdings[]` of `{runId, heldUtc, expiresUtc, itemCount, totalBytes, items[], itemsTruncated}`; `items[]` of `{itemId, originalPath, sizeBytes}` (at most 200 per hold; `originalPath` is `null` for callers who are not administrators) | no |
| `restoreHolding` | `runId`, `itemIds[]` (optional; absent, `null` or empty = the whole hold) | `holdingRestore`: `runId`, `restored`, `occupied`, `failed`, `remaining`, `problems[]` of `{itemId, error}` | yes |
| `exportDiagnostics` | (none) | `diagnostics`: `zip` (base64; at most about 2.5 MB): `manifest.txt` (helper version, protocol, catalog hash and counts, Windows, .NET), `helper/helper*.log` and `audit/audit*.log`, the newest part of each. Administrators only. The helper never writes the zip anywhere; the app saves it in the user's Downloads as the user | no |
| `lensVolume` | `drive` (one letter, e.g. `C`; never a path) | `lensTree`: `tree` (base64; `LensTreeCodec` bytes: Brotli over the Space Lens tree, names only, at most about 2.5 MB, deepest levels dropped to fit), `files`, `elapsedMs`. The helper reads the drive's NTFS file table (`$MFT`) from the raw volume, read-only (`WinMftReader`). `unsupported` when the drive isn't a local fixed NTFS disk or the table can't be read; the app then walks the folders itself. Elevated administrators only (§2.2) | no |
| `setDns` | `provider`: `automatic` / `cloudflare` / `google` / `quad9` (the server addresses are the helper's own, `DnsProviders.cs`; anything else is `malformedJson`) | `toolRun`: `runId` (`""` when every adapter already had it), `changed`, `failed`, `detail` | yes (journaled) |
| `setCoreParking` | `minCoresPercent` (0-100): CPMINCORES while plugged in, on the active plan | `toolRun` | yes (journaled) |
| `writeHosts` | `entries[]` of `{address, host, enabled, comment}` (at most 2,000; checks in §2.4) | `toolRun` | yes (journaled) |
| `scanRegistry` | (none) | `registryScan`: `scanToken`, `expiresUtc`, `issues[]` of `{itemId, kind: orphanedUninstallEntry/brokenAppPath, title, detail}` | no |
| `fixRegistry` | `scanToken`, `itemIds[]` (ids `r0`, `r1`... from that scan), `expertMode` | `registryFix`: `runId`, `fixed`, `failed`, `backupFolder` (the `.reg` exports) | yes (journaled) |
| `listShadowCopies` | (none) | `shadowCopies`: `copies[]` of `{id, volume, createdUtc, isNewest}` | no |
| `deleteOldShadowCopies` | `expertMode` | `shadowCopyDelete`: `deleted`, `failed`, `kept` | yes (**not undoable**, not journaled; audit lines only) |
| `optimizeDrive` | `drive` (one letter, e.g. `D`; never a path), `streamOutput` (optional) | `maintenance` (`actionId` `optimizeDrive`): `defrag.exe X: /O /U /V`, the right job for the media (TRIM on an SSD, defragment on a hard disk). Only a local fixed NTFS or ReFS drive (§3); console lines as `output` progress like `runMaintenance` with `streamOutput`. Elevated administrators only | yes (nothing to undo: no data moves out of place; audit lines) |
| `scheduleCheckDisk` | `drive` (one letter) | `maintenance` (`actionId` `scheduleCheckDisk`, restart `reboot`): `fsutil dirty set X:`, so Windows checks that drive at the next start. Same drive rule. Elevated administrators only | yes (**not undoable**: Windows clears the mark itself after the check) |
| `cancel` | `targetId` | `ok` (`ok:false` when no such request is in flight) | no |

Example:

```json
{"op":"scanJunk","id":7,"ruleIds":["junk.windows-temp"]}
```

### Replies and events (helper → client)

| op | Body | Meaning |
|---|---|---|
| `result` | `result` (object with a `kind` discriminator, table above) | Final success for request `id` |
| `error` | `code`, `message` | Final failure for request `id`. `id: 0` = connection-level error; the helper hangs up after it |
| `progress` | `fraction` (0..1 or null), `stage` (short fixed label), `detail` (display text) | Pushed while request `id` runs. Any number, interleaved with other requests' events. At most one every 50 ms per request, except stage changes and the final 100%. Stages `output` and `outputError` carry one or more console lines of a `runMaintenance` started with `streamOutput` (`detail` up to 4,096 characters, `fraction` null): they are never throttled or merged (a dropped one would lose lines), don't count as a stage change for the ordinary progress beside them, and still count toward the 512-reply queue limit |

Error codes: `badRequest`, `unknownOp`, `malformedJson`, `frameTooLarge`, `malformedFrame`, `helloRequired`,
`versionMismatch`, `unauthorized`, `rateLimited`, `busy`, `tooManyInFlight`, `notFound`, `expired`, `notAllowed`,
`unsupported`, `cancelled`, `restorePointFailed`, `failed`, `internal` (plus `disconnected`, raised on the client only).

`restorePointFailed` on `applyTweaks` means nothing was changed: ask the user, then resend with
`continueWithoutRestorePoint: true`.

`hello` lists the capability `holdings` when the helper answers `listHoldings` and `restoreHolding`. Older helpers answer
them with `unknownOp`. It also lists `heldBytes` (`clean.freedBytes` excludes held bytes and `heldBytes`/`holdExpiresUtc`
are sent; older helpers counted held bytes in `freedBytes`), `runEnds` (`listRuns` sends `interrupted`) and `setOutside`
(`outcomes[].code` is sent), `diagnostics` (`exportDiagnostics` is answered), and `lensVolume` (`lensVolume` is answered).
My Tools: `maintenanceOutput` (`runMaintenance` honours `streamOutput`; an older helper ignores the field and the app
shows the one-line summary), `hosts` (`writeHosts`), `registryCleaner` (`scanRegistry`, `fixRegistry`), and, only when
this build can do them, `dns` (`setDns`), `coreParking` (`setCoreParking`) and `shadowCopies` (`listShadowCopies`,
`deleteOldShadowCopies`), and `driveTools` (`optimizeDrive`, `scheduleCheckDisk`; listed when the helper can list drives).
The app checks the capability before sending and tells the user to update the helper when
it's missing.

### 2.2 Who may call what (`OpInfo.Access`)

| Access | Ops |
|---|---|
| Any verified caller | everything not listed below (per-item rules still apply: tweak risk and HKCU-only steps, scan tokens bound to the scanning account) |
| Own or admin | `listRuns`, `undoRun`, `undoTweak`, `listHoldings`, `restoreHolding`: a caller reaches what their own account made; an administrator reaches everyone's. Someone else's run or hold answers `notFound`, exactly like a missing one |
| Admin only | `runMaintenance` (most jobs also need an elevated client, §3); `exportDiagnostics` (the audit log names every account's requests and programs); `listShadowCopies` (read-only, but the list is machine-wide) |
| Elevated admin only | `removeThreats`: removal acts on every account's files, so an unelevated administrator's Clean My Windows (drivable by any program at its integrity level) gets `notAllowed`; `lensVolume`: the tree names every account's files, read as SYSTEM, so only a caller who could read the raw volume itself may ask; `setDns`, `setCoreParking`, `writeHosts`, `scanRegistry`, `fixRegistry`, `deleteOldShadowCopies`, `optimizeDrive`, `scheduleCheckDisk`: machine-wide settings, files and keys (the scan reads every account's loaded hive and keeps findings a fix acts on), so a standard user gets `notAllowed` ("administrators only") and an unelevated administrator `notAllowed` asking to restart Clean My Windows as administrator |

### 2.3 Maintenance ids

Each maps to programs in `%WINDIR%\System32` with fixed arguments (`MaintenanceActions.cs`).

| id | Runs |
|---|---|
| `maint.flush-dns` | `ipconfig /flushdns` |
| `maint.reset-network` | `netsh winsock reset`, `netsh int ip reset` (restart: reboot) |
| `maint.sfc` | `sfc /scannow` |
| `maint.dism-restore-health` | `dism /Online /Cleanup-Image /RestoreHealth` |
| `maint.component-cleanup` | `dism /Online /Cleanup-Image /StartComponentCleanup` |
| `maint.optimize-drives` | `defrag /C /O` |
| `maint.check-disk-on-restart` | `fsutil dirty set C:` (restart: reboot) |

Per drive (their own ops, not maintenance ids, because they take a drive letter): `optimizeDrive` runs
`defrag X: /O /U /V` (killable, 4 h limit) and `scheduleCheckDisk` runs `fsutil dirty set X:` (restart: reboot).
| `maint.restart-audio` | stop and start the `Audiosrv` service |

Restarting Explorer and rebuilding the icon cache are **not** helper jobs: they must run as the signed-in user, so the UI
does them without elevation.

### 2.4 Session rules (enforced by `HelperSession` before a handler runs)

1. `hello` first, within 10 s of connecting, with protocol 1. Anything else first gets `helloRequired`; silence gets a
   connection-level `helloRequired` and the pipe closes. A second `hello` is `badRequest`.
2. Shape checks (`RequestValidator`): ids match `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` with no `..`; scan tokens
   `^[A-Za-z0-9_-]{16,64}$`; package names letters, digits, dots and hyphens; lists at most 2,000 entries (200 package
   names); no duplicate tweak ids in one apply. A path, wildcard, `%VAR%` or command line can't pass. `writeHosts`
   entries: `address` a dotted IPv4 or a plain IPv6 address (no zone, brackets or spaces), `host` an RFC 1123 name
   (letters, digits, hyphens and dots, at most 253 characters, labels up to 63, no leading hyphen, not all digits),
   `comment` at most 200 characters with no line breaks or control characters; nothing that could add a second line
   or field to the file passes. `setCoreParking` takes 0-100; registry fix ids are `r0`, `r1`...
3. Rate limit per connection: burst 30, then 10 requests a second (`rateLimited`). 50 rejections in a row closes the pipe.
4. At most 8 requests in flight per connection (`tooManyInFlight`).
5. **One changing operation at a time across the whole helper** (all connections). A second one gets `busy` at once;
   read-only requests (`detectTweaks`, `listRuns`, `listHoldings`, `scanJunk`, `defenderStatus`) keep working meanwhile.
6. Oversize or broken framing: one connection-level error, then the pipe closes (the byte stream can't be trusted).
   Malformed JSON, an unknown op or a bad body inside a good frame gets an error for that id and the connection stays up.
7. `cancel` cancels the target's token. The client's call ends at once with `OperationCanceledException`; whatever the
   helper sends later for that id is ignored. A cancelled `applyTweaks` stops between steps and journals what it did
   change as a normal run (the helper replies `run` with `cancelled: true`, which `HelperClient` drops), so after
   cancelling, the UI calls `listRuns` to offer undo of the partial run.
8. Handler faults reply `internal` with a fixed message; the exception text goes to the journal only.
9. When a connection drops, its running handlers are cancelled, and the session waits for them to stop before the
   change gate can be taken again.
10. Replies are queued per connection, at most 512 that the client hasn't read yet (progress messages aside). A client
    that stops reading past that is disconnected (audit `queue`), and every write must finish within 30 s or the
    connection closes. After `hello`, a connection with no request for 15 minutes is closed (audit `idle`), unless a
    request of its own is still running. A SYSTEM process's memory can't be grown, or an instance held, by a client
    that keeps the pipe open and never reads.
11. `detectTweaks` drops repeated ids and takes the program lock per tweak, not for the whole list. When another
    change holds it past 30 s, that tweak and the rest of the list come back `unknown` ("another change is running")
    instead of queueing. `trimStandbyMemory` runs at most once every 30 s for the whole helper.
12. `scanRegistry`: one at a time across the helper (`busy`) and at most one start every 5 s (`rateLimited`). The My
    Tools changes (`setDns`, `setCoreParking`, `writeHosts`, `fixRegistry`, `deleteOldShadowCopies`, `optimizeDrive`,
    `scheduleCheckDisk`) are changing
    operations (rule 5) and also take the program lock, so they never run beside a tweak, clean or undo.

## 3. What the helper checks per operation (`HelperOperations.cs`)

| Operation | Check |
|---|---|
| Tweaks | Every id must be in the catalog loaded from the install folder. Expert-risk items need `expertMode` (checked here and again by the engine). Detect/apply/undo run through `Spruce.Core` `TweakEngine` + `UndoJournal` (`%ProgramData%\Clean My Windows\journal`). A tweak that would touch a critical target (`Spruce.Core` `CriticalTargets`: disable or stop RpcSs, BFE, Windows Update, Defender and ~30 more services, switch off update or Defender tasks, delete a key under HKLM `SYSTEM` or `SOFTWARE\Microsoft` less than five levels deep, write a critical service's own key) is dropped when the catalog loads and logged; `Spruce.Windows` refuses the same targets again at the moment of change |
| Junk scan | Administrators only (every rule the helper cleans is a machine-wide `needsAdmin` rule; a per-user rule id is refused, the UI cleans those as the user). Every rule id must be in the catalog. An Expert rule (`junk.prefetch`) needs `expertMode` (`HelperPolicy.ExpertJunkRefusal`), so only a scan made with Expert mode on can lead to its clean. The helper keeps the findings; the client gets a 192-bit random token and item ids `i0`, `i1`... |
| Junk clean | Token must exist, belong to the same Windows account that scanned, be under 30 minutes old, and every item id must come from that scan. The token works once. Cleaning goes through `Spruce.Core` `JunkCleaner`, which re-checks every file against what the scanner found, the rule's roots, the denylist and reparse points |
| Store apps | Name must be the package of an `appx` step in the catalog, and never one of the protected set (Store, App Installer, Windows Security, shell hosts, frameworks) |
| Tweaks (who) | A change confined to the caller's own account (every step in `HKCU`, no policy path) is allowed for any caller at Safe risk, and for administrators at any risk. Every other change, turning on or off, needs an elevated administrator: a standard user gets `notAllowed` (administrators only), an unelevated administrator gets `notAllowed` asking to restart Clean My Windows as administrator. Expert items always need an elevated administrator |
| Undo (who) | Undoing your own run whose remaining steps are all per-user is allowed unelevated. Undoing a run with machine-wide steps, or another account's run, needs an elevated administrator |
| Junk clean (who) | Administrators only. Rules whose files are not held (handler rules such as Windows.old, component store, Delivery Optimization, Recycle Bin, and file rules with `hold: false` such as memory dumps and Windows Update downloads) also need an elevated client: an unelevated administrator's Clean My Windows can be driven by any program at its integrity level, and those deletions can't be undone |
| Recycle Bin | The scan records the bin's `$I` entries (name and deletion time) for the caller's account on every drive. The clean refuses to empty the bin when any entry is new since the scan, when the bin grew, or when the entries can't be read now but could be at scan time |
| Maintenance | Id must be in the fixed table (§2.3). Administrators only; every job except `maint.flush-dns` and `maint.restart-audio` changes machine state and also needs an elevated client |
| Defender | `defenderScan`: any verified caller; non-administrators see only threat resources inside their own profile or hive. `removeThreats`: elevated administrators only |
| Restore point | Fixed description "Clean My Windows: before changes"; reuses one made in the last 24 h |
| Holdings | Run id must name a hold folder whose manifest gives the caller's account as owner (administrators: any hold). Item ids must come from that hold. See §3.1 for how files go back |
| DNS (`ToolOperations.cs`) | Elevated administrators only. Every connected physical adapter (`WinDnsSettings`: up, not loopback or tunnel, WMI `PhysicalAdapter`) gets the provider's fixed IPv4 and IPv6 servers, or DHCP for Automatic, through `netsh interface ipv4/ipv6 set dnsservers name=<interface index>` (System32 only). A best-effort restore point first. Each adapter's previous servers are journaled (`dns` state) before it changes; an adapter that already matches is skipped. The DNS cache is flushed after. Undo puts each adapter back unless its servers were changed since |
| Core parking | Elevated administrators only. `powercfg /setacvalueindex SCHEME_CURRENT <processor> <CPMINCORES> <value>` and `/setactive` again, after journaling the old AC index (`powerSetting` state). Values are read with `powercfg /qh` by position, so a localized Windows parses. Unsupported when the plan has no CPMINCORES |
| Hosts file | Elevated administrators only; entries checked again (§2.4). Comment-only and blank lines are kept as they are; the records are rewritten one per line. Refused when the file is read-only or a link (reparse point). The old file is copied to `%ProgramData%\Clean My Windows\backups\hosts\hosts-<UTC time>-<random>.bak` with its SHA-256 journaled (`file` state); the new text is written to a temp file beside it and swapped in with write-through. DNS cache flushed. Undo checks the copy's hash, puts it back the same way, unless the hosts file was changed since |
| Registry cleaner | Elevated administrators only. The scan reads the Uninstall keys of `HKLM`, `HKLM\SOFTWARE\WOW6432Node` and the caller's own hive (`HKU\<sid>`) and the App Paths keys of `HKLM` and the caller's hive, and reports only (1) uninstall entries whose `UninstallString` program is gone, and so is their `InstallLocation` folder when one is named, and (2) App Paths whose program is gone. It skips system components, Windows Installer entries, updates (`ParentKeyName`, `ReleaseType`), `msiexec` commands, and any path it can't judge: per-user environment variables, network paths, drives that aren't present. A fix needs `expertMode` and a restore point (`restorePointFailed` otherwise), checks each finding is still broken, exports the key with `reg.exe export` to `%ProgramData%\Clean My Windows\backups\registry\<runId>\NNN.reg`, journals the key's whole tree with its permissions (`registryKey` state, the same as a tweak's key delete), then deletes it. Undo recreates the keys exactly |
| Drive tools | `optimizeDrive`, `scheduleCheckDisk`: elevated administrators only. The letter must be one ASCII letter (validator) and name one of the drives `IMachineState.Drives` lists (local, fixed, ready) formatted NTFS or ReFS (`HelperPolicy.CheckDrive`): network, removable and optical drives and empty letters are `notFound`, FAT and unknown file systems `unsupported`. The program lock is held for the job, like a maintenance job. The command lines are fixed; the letter is the only part from the client |
| Shadow copies | List: administrators. Delete: elevated administrators with `expertMode`. Every copy except the newest on each volume is deleted through WMI `Win32_ShadowCopy.Delete` by its validated GUID id. Can't be undone: not journaled, recorded in the audit log, and the app records it in Undo history as not undoable |

### 3.1 The 7-day hold (`HelperHoldings.cs`, `HoldingRules.cs`, `HeldFileMover.cs`)

Each junk rule sets `hold` explicitly (docs/CATALOG.md). `cleanJunk` moves the files of rules with `hold: true` (logs,
crash dumps, WER reports, Windows Temp, user Temp, the Spotify cache) and deletes the rest outright. Regenerable bulk
is not held: `junk.memory-dump` and `junk.windows-update-downloads` can be gigabytes, and holding them would delay the
space for a week, so they are deleted at once (and need an elevated client). Held files go to
`%ProgramData%\Clean My Windows\holding\<run>\` (PLAN.md §5 rule 2), keeping each file's full path underneath
(`C:\Windows\Temp\x.tmp` → `<run>\C\Windows\Temp\x.tmp`, or `x (2).tmp` when that name was taken). Run folders older
than 7 days (by creation time) are purged when the helper starts, once a day after that (`HoldPurgeService`), and at
the start of every `cleanJunk`; the purge, `cleanJunk`'s move into the hold and `restoreHolding` take the same lock
(`HoldGate`), so a purge never races a restore. Nothing is purged if the wall clock just jumped:
`PurgeClock` (`%ProgramData%\Clean My Windows\purge-clock.json`) records when the last purge pass ran, and when the clock is
more than 30 days past it nothing is purged for a further 7 days (a bad time sync can't take every hold at once).
Meanwhile those holds are still listed and restorable.

Each run folder has `spruce-hold.json`, written by the helper only:

```json
{"version":1,"ownerSid":"S-1-5-21-...-1001","heldUtc":"2026-12-07T10:15:00+00:00",
 "items":[{"id":"h0","original":"C:\\Windows\\Temp\\x.tmp","held":"C\\Windows\\Temp\\x.tmp","sizeBytes":1024}]}
```

* Before any file moves, the manifest is written with the owner and `items: null` ("not sealed"); after the moves it
  is rewritten with the full list. A cleanup cut short (cancelled, service stopped) therefore still belongs to its
  owner; its items are read from the files on disk. Their ids are `f` plus 16 hex digits of a SHA-256 of the file's
  path inside the run folder (case-insensitive), so an id stays the same after other items of the hold are restored.
* A hold made before manifests existed has no owner: only administrators see or restore it.
* The manifest is trusted only if every item is a plain local path (`X:\...`, no `..`, streams, wildcards, device or
  UNC forms, no name ending in a dot or space), its held path stays inside the run folder, and the held file sits in
  the folder that mirrors the original's folder (only the file name may differ). Anything else and the run is read
  from disk instead.

A run folder or manifest is only read when nobody but SYSTEM, Administrators or TrustedInstaller owns it or can write
it, and it is not a link (`SecureDirectory.IsTrusted`). An installer could create `%ProgramData%\Clean My Windows\holding`
with ProgramData's user-writable permissions before the service first starts; a file a user planted there is then
never trusted. The holding and helper folders' contents are also checked at every start (§4).

`restoreHolding` puts each picked item back, one at a time, with progress stage `restoring`:

1. Refused outright: a path that fails the checks above, one inside `%ProgramData%\Clean My Windows` or the install folder, or
   one no helper cleanup rule cleans (worked out again from the catalog: `JunkRoots.Covers` over the `needsAdmin`
   rules, same pattern and depth). A hold can only ever put files back where the helper took them from.
2. Something (file, folder, or a link, even a broken one) already at the original path: the item stays held and
   counts as `occupied`. Nothing is ever written over.
3. A file held on another drive than the one it came from is not put back (it fails and stays held): a copy would be
   a new file owned by SYSTEM with its destination's permissions instead of its own. The hold (`%ProgramData%`) and
   the helper's rules (`%SystemRoot%`) are on the system drive, so this does not come up on a normal PC.
4. The drive root is opened by path; every folder below it is opened with `NtCreateFile` **relative to the handle of
   its parent**, by its single name, with `FILE_OPEN_REPARSE_POINT` (a link at that name is opened as itself, never
   followed). A missing folder (the cleaner removes emptied ones) is created the same way (`FILE_CREATE`); a name raced
   in meanwhile is opened, not followed. Each folder must be a plain directory whose final path
   (`GetFinalPathNameByHandle`) is exactly the expected one, and its handle is kept open **without**
   `FILE_SHARE_DELETE` until the move is done, so none of them can be renamed or deleted meanwhile.
5. The held file is opened by handle (not a link, one hard link, at exactly its held path) and renamed through that
   handle with `NtSetInformationFile(FileRenameInformation)`: `RootDirectory` is the pinned original folder's handle,
   the name is the leaf name only, `ReplaceIfExists` is off. No full path is resolved after the pin, so turning a
   pinned (empty) folder into a mount point afterwards — which needs only "create files" on it, and share modes don't
   stop it — can't redirect the file. As a second safeguard the moved file's final path must then be exactly the
   original path; otherwise it is renamed straight back into the hold and the item fails.
6. Restored items leave the manifest; when nothing is left the run folder is removed. A cancelled restore keeps the
   manifest in step with what is still held.

`listHoldings` leaves out holds past their 7 days and items whose held file is gone. Original paths go to
administrators only: ordinary users can't list `Windows\Temp` or the WER queues, the same reason `scanJunk` gives them
no `samplePaths`. They still get item ids, sizes and counts, and can restore their own holds.

### 3.2 Runs, interruptions and undo (`UndoJournal`, `TweakEngine`, `StepOps`)

* Every run started by the helper writes an end record when it finishes. At start the helper marks runs with no end
  record as interrupted (logged as a warning); `listRuns` flags them and they can be undone. Runs written before end
  records existed are never flagged.
* A step that was cut off before its result was recorded is undone only if the target still holds the value the step
  had already put back (no-op), or holds the value the step was setting (then the recorded prior value is restored).
  Otherwise it is left alone and reported `notRestoredUnfinished`.
* Turning off a command tweak (for example `powercfg /hibernate off` → on) runs its undo command only when the journal
  shows Clean My Windows itself ran the ON command successfully and it hasn't been turned off since. Otherwise the
  outcome is `failed` with code `setOutside`, and nothing runs.
* Deleting a registry key journals each key's owner, group and access list (SDDL) with its values. Undo recreates the
  keys and values, then puts the security descriptors back deepest key first (with `SeRestorePrivilege` and
  `SeTakeOwnershipPrivilege`). If Windows refuses a descriptor, the undo reports that the key and values are back but
  the permissions are not.

## 4. Security model

### Who may connect

* **Pipe access list** (`PipeServerHost.BuildSecurity`): owner SYSTEM; SYSTEM and Administrators full control;
  INTERACTIVE (people signed in at the console or over Remote Desktop) read/write only, which leaves out
  `CreateNewInstance`, `ChangePermissions` and `TakeOwnership`; NETWORK **denied**, so nothing arriving over SMB gets in.
  Services and batch jobs running as other accounts are not INTERACTIVE and get no access.
* **No squatting.** The first pipe instance is created with `FILE_FLAG_FIRST_PIPE_INSTANCE`: if another process already
  holds the name, the service logs a critical error and stops instead of sharing it. Because INTERACTIVE lacks
  `CreateNewInstance`, a user can't add instances to the real pipe either. The client refuses any pipe not owned by
  SYSTEM or Administrators, so a user who grabs the name while the service is down still gets nothing.
* **Caller check** (`ClientVerifier`, one class):
  1. Client process id from the kernel (`GetNamedPipeClientProcessId`), never from the client.
  2. The process handle is opened first; then the image path (`QueryFullProcessImageNameW`) and the account (the
     process token) are read; then the pipe's client id is read again and the process must still be alive. Holding the
     handle means a recycled process id can't stand in for the real client. The token is opened with
     `TOKEN_QUERY | TOKEN_DUPLICATE`: the administrator check (`WindowsPrincipal.IsInRole`) makes an
     identification-level copy of a primary token before `CheckTokenMembership`, and `DuplicateTokenEx` needs
     `TOKEN_DUPLICATE`. With `TOKEN_QUERY` alone (before 2026-12-07) that copy failed and every client whose token was
     not a UAC-limited one (standard users, elevated or UAC-off administrators) was refused as "account unreadable".
     The token is only read; the helper never impersonates with it. A client whose account still can't be read is
     refused, and the audit line says why.
  3. The image must be a plain `C:\...\*.exe` path **inside the helper's own install folder** (no UNC, device paths or
     alternate data streams).
  4. **Release builds:** the image must pass `WinVerifyTrust` (Authenticode, no UI) with revocation checked for the
     whole chain from the local cache only (no network fetch while a client waits; "no revocation information" and
     "revocation server offline" pass, a revoked certificate fails). Its signer identity must equal the helper's own,
     read from the helper's own image at start. Two kinds of signer:
     * **Chain-trusted** (a paid or Azure Trusted Signing certificate): the leaf subject, the SHA-256 of the chain's
       root certificate and the leaf's enhanced key usages. The certificate itself is not pinned, so short-lived
       signing certificates (Azure Trusted Signing renews daily) don't lock out a UI signed on another day than the
       helper.
     * **Self-signed** (what releases use today, §4.1): `self|spki:<SHA-256 of the public key>|eku:<usages>`. Windows
       can't chain it to a trusted root, so `WinVerifyTrust` answers `CERT_E_UNTRUSTEDROOT`; that one answer is
       accepted only when the helper is itself self-signed, and then the client's key must be the helper's key.
     An unsigned helper refuses every client.
  5. **Debug builds only:** step 4 is skipped when `HKLM\SOFTWARE\Policies\Spruce\Helper` has DWORD
     `AllowUnsignedClients = 1`. Only administrators can write there. Release builds never read that value.
* A refused caller gets one connection-level `unauthorized` error; the refusal and the reason are journaled.

* Release builds refuse to start when the install folder is writable by Users, Authenticated Users, Everyone or
  INTERACTIVE (a writable folder would let anyone plant a "Clean My Windows" exe), and when any folder above it could be
  replaced: a link, an owner other than SYSTEM, Administrators or TrustedInstaller, or an allow entry for anyone else
  with delete, delete-child, change-permissions or take-ownership (`SecureDirectory.ReplaceableAncestor`; with
  `C:\Tools\Spruce` and a user-owned `C:\Tools`, the user could rename `Spruce` and drop in their own helper exe).
  Inherit-only entries (C:\ gives Authenticated Users "Modify, subfolders and files only") don't count. Debug builds
  log a warning.

### 4.1 Signing without a paid certificate (trust model of the free releases)

The owner ships Clean My Windows free (2026-12-07): no paid code-signing certificate, and Windows' "unknown publisher"
warning (SmartScreen, UAC) is accepted. Signing still matters to the helper, so releases are signed with **one
self-signed code-signing certificate** made once (RSA 3072, digital signature, code-signing EKU, 10 years, subject
`CN=Clean My Windows, O=Clean My Windows`). Its PFX and password are GitHub Actions secrets (`CODESIGN_PFX_BASE64`,
`CODESIGN_PFX_PASSWORD`); the owner keeps the backup copy offline (docs/RELEASE.md §Keys). The release workflow signs
every PE file that isn't already signed by someone else (our exes and DLLs; Microsoft's runtime files keep Microsoft's
signatures), with an RFC 3161 timestamp, then the installer and its uninstaller.

How the helper decides, in Release builds (`ClientVerifier`):

1. At start it reads **its own** signer (`SignerIdentity(CleanMyWindows.Helper.exe)`). For the self-signed certificate that is
   the SHA-256 of the certificate's public key (SubjectPublicKeyInfo) plus its key usages. Nothing is hard-coded in the
   helper: the pin is whatever key signed the helper the installer put in Program Files (admin-only).
2. For each client it runs `WinVerifyTrust`. A self-signed certificate can't reach a trusted root, so the verdict is
   `CERT_E_UNTRUSTEDROOT` (0x800B0109). Windows gives that verdict only in its final policy step, **after** it has
   checked the file's hash against the signature and the signature against the certificate; a changed file
   (`TRUST_E_BAD_DIGEST`), a broken or missing signature, or an explicitly distrusted certificate fails earlier with its
   own code and is refused. `CERT_E_UNTRUSTEDROOT` is accepted **only** when the helper's own signer is self-signed.
3. The client's signer must then equal the helper's: the same public key. A certificate anyone can make with the same
   name has another key and doesn't match; a client signed by a real publisher (Microsoft, a paid certificate) has a
   chain-trusted identity and doesn't match a self-signed helper either.
4. The client must still run from inside the helper's install folder (step 3 above), so a signed exe copied elsewhere
   is refused before its signature is even looked at.

What this does and doesn't protect:

* The install-folder rule is the main defence; the signature is the second. To get in, an attacker needs both write
  access to `C:\Program Files\Clean My Windows` (administrator) **and** the private key. An administrator can already
  do anything the helper can, so neither alone gains anything.
* The private key lives only in GitHub secrets and the owner's offline backup. If it leaks: make a new certificate,
  replace the two secrets, release. Each release replaces the helper and the app together, so the new helper pins the
  new key at once; nothing on users' PCs has to be revoked (there is no chain to revoke, the pin is per install).
* Users can't tell a genuine installer from a re-signed one by the publisher name ("unknown publisher"). What they can
  check: the SHA-256 in the release's `SHA256SUMS.txt`, and the in-app updater checks a separate ECDSA signature
  (docs/RELEASE.md §Auto-update) before it runs anything.
* Switching to a paid or Azure Trusted Signing certificate later needs no code change: sign both with it and the
  chain-trusted branch applies.
* `AllowUnsignedClients` exists in Debug builds only (`#if DEBUG`); Release builds never read it.

Tests: `src/Spruce.Windows.IntegrationTests/SelfSignedSignerTests.cs` (same name, other key: refused; one byte changed:
refused; unsigned: refused; Microsoft-signed vs self-signed: no match), run by the `integration-release` job in
`.github/workflows/windows-integration.yml` with throwaway certificates, which also installs a test-signed Release helper
as the real service and runs `tools/release/smoke-helper.ps1` (signed client inside the folder accepted; the same client
outside it, an unsigned copy and a copy signed with the other key refused).
### What a caller may do

Only the operations in §2, only on ids from the catalog and the fixed tables, which live in the admin-only install
folder. The helper resolves everything itself: paths come from catalog rules expanded inside the helper, programs are
absolute System32 paths, and arguments are constants. The helper's worst case is what Clean My Windows's own UI could do.

Every program the helper starts gets a fixed environment: `PATH` is only `System32`, `Windows`, `System32\Wbem` and
`WindowsPowerShell\v1.0` (the machine PATH often holds user-writable folders such as `C:\Python311`, from which a
DLL loaded by name could be planted), and `TEMP`/`TMP` are `%ProgramData%\Clean My Windows\temp`, which only SYSTEM and
Administrators can write (unlike `C:\Windows\Temp`).

### Per-user settings

Each connection gets its own `SystemAccess` built for the caller's account SID (`SystemFactory.Create(userSid)`), so
`HKCU` steps land in `HKU\<caller SID>`, not in SYSTEM's hive.

### Journals and data

* `%ProgramData%\Clean My Windows` (and `journal`, `holding`, `helper`, `temp`, `backups` under it) is created with a protected access list:
  owner SYSTEM, SYSTEM and Administrators full control, nothing for anyone else (the UI reads everything through the
  pipe; before 2026-12-07 this page said Users could read). A folder that already exists with another owner, or as a
  link, is moved aside and never trusted (stops a user pre-creating it). `journal`, `holding` and `helper` also have
  their contents checked at every start.
* Every connection, refusal, request (its JSON: ids only), and outcome goes to `%ProgramData%\Clean My Windows\helper\audit.log`,
  one JSON object per line with the client's `trace` id, rolled at 10 MB with five backups (`audit.1.log` newest …
  `audit.5.log`).
* Every registry, service, task and Store-app change made by `applyTweaks` is journaled with its old value by
  `Spruce.Core`'s `UndoJournal` before it is made.
* Held files and their `spruce-hold.json` manifests live under `holding` (§3.1), with the same access list.
* `backups` (same access list) keeps the old hosts file of each `writeHosts` run (`backups\hosts`) and the `.reg`
  exports of each `fixRegistry` run (`backups\registry\<runId>`).
* My Tools changes are journaled like tweak runs with three more step states: `dns` (an adapter's IPv4/IPv6 servers or
  DHCP), `powerSetting` (scheme, subgroup, setting, AC index) and `file` (path, backup copy, SHA-256). `undoRun`,
  `listRuns` and `--undo-all` treat them like any other run; each undo first checks the target still holds what the
  run left there.

## 5. Threat model: a local user without admin rights

| Attack | Result |
|---|---|
| Talk to the pipe from their own program | Refused: image outside the install folder, or not signed with the release key (§4.1) |
| Copy `CleanMyWindows.exe` somewhere writable and patch or side-load DLLs into it | Refused: outside the install folder |
| Launch the real signed `CleanMyWindows.exe` and inject code into it, or drive its UI | **Works.** A user can always control their own processes. The helper's fixed operation list is the defence: the attacker gets exactly what the Clean My Windows UI offers that user, never arbitrary code as SYSTEM. An unelevated Clean My Windows (standard user, or administrator without elevation) only gets changes confined to its own account: Safe per-user tweaks and their undo, held junk cleaning (administrators), a DNS flush and an audio restart. Machine-wide tweaks on or off, undo of machine-wide runs, other maintenance, unheld junk and threat removal all need an elevated client, which a program at medium integrity can't inject into |
| Connect, then hand the pipe handle to another process | The check runs once at connect; the borrowed handle has the same limits as above |
| Squat the pipe name to phish the UI or capture requests | The service won't start beside a squatter and the UI refuses a pipe not owned by SYSTEM/Administrators. Requests carry no secrets |
| Send a path or command (`"ruleIds":["C:\\Windows"]`, `"op":"runScript"`) | `badRequest` / `unknownOp`. No op takes a path or command |
| Clean someone else's scan, or reuse a scan | Tokens are random, bound to the scanning account, single use, 30-minute life |
| Oversize frame, deep JSON, floods, idle connections to hog the 4 instances | Length checked before allocating; JSON depth capped at 16; rate limit; 10 s hello timeout; 15-minute idle timeout after hello; at most 512 unread replies and a 30 s write timeout, then the connection closes. Four busy connections can still deny service to other users of the same PC for a while (accepted: it can't escalate) |
| Detect 2,000 copies of a slow tweak to hold the program lock for hours | Ids de-duplicated; the lock is taken per tweak; after one 30 s wait the rest come back `unknown` |
| Clean other accounts' files in `Windows\Temp`, crash dumps or servicing logs as a standard user | Refused: helper junk scan and clean are administrators only |
| Plant a hold folder (`holding\<id>\C\Windows\System32\x.dll` + manifest) and restore it | Ignored: untrusted folders and manifests are never read, and a file only goes back into a folder a cleanup rule cleans |
| Pre-create `%ProgramData%\Clean My Windows` or plant files in the journal | Folder moved aside unless owned by SYSTEM/Administrators; protected access list applied |
| Reach the pipe from the network | NETWORK SID denied |
| Use the helper from a remote shell on the PC (SSH, WinRM, PsExec-style network logons), even as an administrator | Refused by design: those tokens carry NETWORK, and the deny entry wins over the Administrators allow. The client turns Windows' access-denied into `HelperException(Unauthorized)` saying the helper only serves people signed in at the PC (console or Remote Desktop) and elevated administrators. Batch and service logons get in only as elevated administrators (they aren't INTERACTIVE) |
| Make the helper run as their own account via impersonation | The UI connects at Identification level; the helper never impersonates |
| List or restore another account's held files | `notFound`: a hold is reachable by the account that cleaned it and by administrators only; original paths go to administrators only |
| Swap a folder under `Windows\Temp` for a junction, or turn a folder the restore just recreated into a mount point, so a restore (as SYSTEM) writes into `System32` | Every folder on the way is opened relative to its parent's handle without following links, checked by final path, and held open without delete sharing until the move ends; the rename names its target relative to the pinned folder's handle (no path is resolved again), never replaces anything, and is undone if the moved file's final path isn't the original path (§3.1) |
| Pre-create the original file (or a link at its name) to make the restore overwrite or follow it | The item stays held (`occupied`); the rename runs with `ReplaceIfExists` off. Files are never copied back across drives |

Residual risks, listed so they are tracked:

* Code injection into the genuine UI (above) is accepted; it is bounded by the operation list.
* Undo history and held files are per account, but an administrator can list and undo any account's runs and restore
  any account's holds. A run that changed `HKCU` values goes back into the hive of the account it was made for,
  whoever undoes it.
* `defenderScan` scans machine-wide for any verified caller (results for non-administrators are cut down to their own
  profile and hive). `removeThreats` is elevated administrators only.
* If the UI ships as MSIX, its exe lives under `C:\Program Files\WindowsApps\...`, outside the helper's folder; the
  install-folder rule then needs a package-family check instead (installer lane).

## 6. Install and uninstall

The installer (`installer/CleanMyWindows.iss`, Inno Setup; docs/RELEASE.md) runs exactly these steps. The quotes inside
`binPath=` matter (an unquoted path with spaces is a privilege-escalation bug). The space after each `=` is required by
`sc.exe`.

```bat
:: Install (elevated). CleanMyWindows.exe (+ its runtime), CleanMyWindows.Helper.exe (single file) and catalog\ all in one folder:
:: C:\Program Files\Clean My Windows\  (fixed; the installer has no folder page)
:: %ProgramData%\Clean My Windows is created first when missing, SYSTEM and Administrators only (the helper re-checks it at start):
icacls "%ProgramData%\Clean My Windows" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F
sc.exe create CleanMyWindowsHelper binPath= "\"C:\Program Files\Clean My Windows\CleanMyWindows.Helper.exe\"" start= delayed-auto obj= LocalSystem DisplayName= "Clean My Windows Helper"
sc.exe description CleanMyWindowsHelper "Does admin tasks for Clean My Windows. Accepts only fixed operations from signed Clean My Windows apps."
sc.exe failure CleanMyWindowsHelper reset= 86400 actions= restart/5000/restart/60000//
sc.exe sidtype CleanMyWindowsHelper unrestricted
sc.exe start CleanMyWindowsHelper

:: Upgrade (same installer, newer version): stop the service, close the app, replace the files (catalog\ is replaced
:: whole), "sc.exe config" with the same values, start the service, start the app again.

:: Uninstall (elevated): close the app, stop the service, then (by the user's choice in the uninstaller)
"C:\Program Files\Clean My Windows\CleanMyWindows.Helper.exe" --undo-all --holds=restore|purge|keep
sc.exe delete CleanMyWindowsHelper
:: %ProgramData%\Clean My Windows (journal, audit log, held files) is removed only when everything was undone and the hold
:: was restored or purged; otherwise the journal stays so a later install can still undo.
```

`CleanMyWindows.Helper.exe --undo-all` (`UndoAllCommand.cs`) undoes every journaled run that isn't fully undone, newest first,
each into the hive of the account it was made for, exactly as `undoRun` does over the pipe. `--holds=restore` puts every
held file back (the `restoreHolding` rules), `--holds=purge` deletes the hold now, `keep` leaves it. It runs only as an
elevated administrator, only while the service is stopped (one journal writer), refuses a journal or hold folder that
anyone but SYSTEM or Administrators could have written, and (Release) an install folder ordinary users can change. It
takes no ids or paths. Exit codes: 0 done, 1 done with problems (listed on the console; the uninstaller writes them to
`%TEMP%\CleanMyWindows-uninstall.log`), 2 refused. Limits: per-user steps of a run made for another account whose
profile isn't loaded fail and are reported; changes the app made as the user (its own journal in
`%LocalAppData%\Clean My Windows\journal`, Store apps) and its per-user hold are not reached by the helper.

Silent uninstall: `unins000.exe /VERYSILENT [/UNDOALL] [/HOLDS=restore|purge|keep]` (default: no undo, keep).

Dev machine (Debug build, unsigned): also set the policy value, and remove it after testing.

```bat
reg add HKLM\SOFTWARE\Policies\Spruce\Helper /v AllowUnsignedClients /t REG_DWORD /d 1 /f
reg delete HKLM\SOFTWARE\Policies\Spruce\Helper /f
```

### Running the helper as a console process (development)

`Host.CreateApplicationBuilder` + `AddWindowsService` run the same exe as a plain console app when it is not started by
the service manager, so a Debug build can be run under a debugger. Needed for that:

1. Stop the installed service first (`sc.exe stop CleanMyWindowsHelper`): the helper refuses to share the pipe name
   (`FILE_FLAG_FIRST_PIPE_INSTANCE`) and exits if the name is taken.
2. Run it as **LocalSystem**, e.g. `psexec -s -i "C:\dev\spruce\bin\CleanMyWindows.Helper.exe"` (Sysinternals). An elevated
   administrator console is not enough: the pipe's security descriptor sets SYSTEM as owner, which an administrator
   process may not assign, and per-user steps write to `HKU\<caller SID>`, which needs SYSTEM's rights anyway.
3. Put `CleanMyWindows.exe` (the UI) in the **same folder** as `CleanMyWindows.Helper.exe`: the caller check requires the client image
   inside the helper's own folder, in every build. In Debug, set `AllowUnsignedClients = 1` (above) for unsigned dev
   builds. A Debug helper only warns when that folder is user-writable; Release refuses to start.
4. `DOTNET_ENVIRONMENT=Development` (set by `launchSettings.json` under `dotnet run`) loads `appsettings.Development.json`.
   Logs go to the console as well as the Event Log.

The UI will still refuse this helper: `NamedPipeTransport.ConnectAsync` accepts the pipe only when its server process
id is the process id the service manager reports for `CleanMyWindowsHelper`, and a console process isn't that. That check
stays, and **there is no client-side bypass today**: no code reads a dev variable, so a UI build of either
configuration cannot talk to a console helper. Test a console helper from a small harness that calls
`NamedPipeTransport.ConnectClientAsync(..., requirePrivilegedServer: false)` (as `Spruce.Ipc.Tests` does) instead. *Planned, not built:* an environment variable
`SPRUCE_DEV_HELPER=1`, honoured by Debug builds only (inside `#if DEBUG`, compiled out of Release), that would skip
only the service-process-id comparison while keeping `requirePrivilegedServer` and the "pipe owned by SYSTEM or
Administrators" check.

The published helper finds its catalogue next to itself: `Spruce.Helper.csproj` copies `catalog\**\*.json` to the build
and publish output (`dotnet publish src/Spruce.Helper -c Release -r win-x64 --self-contained false -o <dir>` gives
`<dir>\catalog\junk\*.json`, `<dir>\catalog\tweaks\*.json` and `<dir>\catalog\shortcuts.json`). The helper reads nothing
from `assets\`.

The helper logs to the Windows Event Log (Application log, source `CleanMyWindows.Helper`: `AddWindowsService` uses the
application name, Warning and up), to its own rolling file `%ProgramData%\Clean My Windows\logs\helper.log` (Information
and up, `[trace …]` on lines written during a request, rolled at 5 MB with five backups; SYSTEM and Administrators only,
secured like the other data folders before the first line is written, earlier lines wait in a short buffer), and to the
audit log above. The first line of each start names the helper version, protocol, catalog hash, Windows and
architecture. `exportDiagnostics` packs these files for an administrator (§2).

## 7. Tests

`dotnet test src/Spruce.Ipc.Tests` covers: every message round-tripping through a frame; little-endian framing;
oversize, zero, negative and truncated frames; malformed JSON, deep nesting, wrong bodies and unknown ops (with the
request id kept); hello rules and version mismatch; hello timeout; many requests in flight with progress interleaved
on one connection; cancellation reaching the handler and freeing the change gate; `busy` across connections; rate limit;
`listHoldings`/`restoreHolding` shapes, wire format, `busy` for a restore while a change runs, and the hold rules
compiled in from `Spruce.Helper/HoldingRules.cs` (owner check, admin-only original paths, manifest tampering, path
checks, item selection, 200-item cap); the My Tools ops (`ToolsProtocolTests`: shapes, hosts entry checks, access and
change-gate classification, console output never throttled while ordinary progress still is, bad bodies refused before
the handler); the drive tools (`DriveToolsTests`: one letter only, elevated admin, changing op, wire shapes, the
local-fixed NTFS/ReFS check) and the Expert junk rule needing `expertMode`;
in-flight cap; fault messages not leaking; progress throttling; the connection-level `unauthorized` path; and the real
named-pipe transport (on macOS/Linux .NET maps it to a Unix socket, so the Windows access list and caller check need a
Windows run: see the orchestrator report).
