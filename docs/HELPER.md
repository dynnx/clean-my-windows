# Spruce.Helper: protocol, security model, install

*Written 2026-12-07. Code: `src/Spruce.Ipc` (wire contract, client, server session), `src/Spruce.Helper` (the service).*

The Spruce UI runs as the signed-in user, without elevation. Anything that needs admin rights goes to **Spruce.Helper**, a
Windows service running as LocalSystem, over one named pipe (PLAN.md D5). The helper accepts **only catalog ids and a
fixed list of operations**. It never accepts a path to delete, a program to run, a command line or a script.

---

## 1. Transport

| | |
|---|---|
| Pipe | `\\.\pipe\Spruce.Helper.v1` (byte mode, overlapped I/O, at most 4 instances) |
| Client open | `NamedPipeClientStream(".", "Spruce.Helper.v1", InOut, Asynchronous, TokenImpersonationLevel.Identification)`: the helper can read who the caller is but can never act as the caller |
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

`id` is chosen by the client: positive, unique on the connection while the request is in flight.

| op | Body | Reply `result.kind` | Changes the PC |
|---|---|---|---|
| `hello` | `protocolVersion` (1), `clientVersion` | `hello`: `protocolVersion`, `helperVersion`, `capabilities[]`, `elevated` | no |
| `detectTweaks` | `tweakIds[]` (empty = every toggle in the catalog) | `tweakStates`: `states[]` of `{id, status: on/off/partial/notApplicable/unknown, note}` | no |
| `applyTweaks` | `changes[]` of `{id, on}`, `expertMode`, `continueWithoutRestorePoint` (optional, default false) | `run`: `runId`, `outcomes[]`, `restart`, `restorePointCreated`, `cancelled` | yes |
| `undoRun` | `runId` | `undo`: `runId`, `restored`, `skipped`, `failures[]` | yes |
| `undoTweak` | `runId`, `tweakId` | `undo` | yes |
| `listRuns` | (none) | `runList`: `runs[]` of `{runId, startedUtc, kind, itemCount, undone}` | no |
| `scanJunk` | `ruleIds[]` | `junkScan`: `scanToken`, `expiresUtc`, `items[]` of `{itemId, ruleId, name, group, status, sizeBytes, fileCount, defaultSelected, samplePaths[], note}` | no |
| `cleanJunk` | `scanToken`, `itemIds[]` | `clean`: `freedBytes`, `filesRemoved`, `filesSkipped`, `failedItemIds[]`, `holdRunId` (the run id of the hold this clean moved files into, `null` when it held nothing; the client links its history entry to exactly this hold) | yes |
| `runMaintenance` | `actionId` (see §2.3) | `maintenance`: `actionId`, `ok`, `exitCode`, `summary`, `restart` | yes |
| `createRestorePoint` | (none) | `restorePoint`: `created`, `reusedRecent`, `lastCreatedUtc` | yes |
| `defenderStatus` | (none) | `defenderStatus` | no |
| `defenderScan` | `kind`: `quick` / `full` | `defenderThreats`: `threats[]` | yes (serialised) |
| `removeThreats` | (none) | `ok` | yes |
| `removeAppx` | `names[]` (package Names, e.g. `Microsoft.BingNews`) | `appx`: `outcomes[]` of `{name, ok, error}` | yes |
| `reinstallAppx` | `names[]` | `appx` | yes |
| `trimStandbyMemory` | (none) | `ok` | yes |
| `listHoldings` | (none) | `holdingList`: `holdings[]` of `{runId, heldUtc, expiresUtc, itemCount, totalBytes, items[], itemsTruncated}`; `items[]` of `{itemId, originalPath, sizeBytes}` (at most 200 per hold; `originalPath` is `null` for callers who are not administrators) | no |
| `restoreHolding` | `runId`, `itemIds[]` (optional; absent, `null` or empty = the whole hold) | `holdingRestore`: `runId`, `restored`, `occupied`, `failed`, `remaining`, `problems[]` of `{itemId, error}` | yes |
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
| `progress` | `fraction` (0..1 or null), `stage` (short fixed label), `detail` (display text) | Pushed while request `id` runs. Any number, interleaved with other requests' events. At most one every 50 ms per request, except stage changes and the final 100% |

Error codes: `badRequest`, `unknownOp`, `malformedJson`, `frameTooLarge`, `malformedFrame`, `helloRequired`,
`versionMismatch`, `unauthorized`, `rateLimited`, `busy`, `tooManyInFlight`, `notFound`, `expired`, `notAllowed`,
`unsupported`, `cancelled`, `restorePointFailed`, `failed`, `internal` (plus `disconnected`, raised on the client only).

`restorePointFailed` on `applyTweaks` means nothing was changed: ask the user, then resend with
`continueWithoutRestorePoint: true`.

`hello` lists the capability `holdings` when the helper answers `listHoldings` and `restoreHolding`. Older helpers answer
them with `unknownOp`.

### 2.2 Who may call what (`OpInfo.Access`)

| Access | Ops |
|---|---|
| Any verified caller | everything not listed below (per-item rules still apply: tweak risk and HKCU-only steps, scan tokens bound to the scanning account) |
| Own or admin | `listRuns`, `undoRun`, `undoTweak`, `listHoldings`, `restoreHolding`: a caller reaches what their own account made; an administrator reaches everyone's. Someone else's run or hold answers `notFound`, exactly like a missing one |
| Admin only | `runMaintenance` |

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
| `maint.restart-audio` | stop and start the `Audiosrv` service |

Restarting Explorer and rebuilding the icon cache are **not** helper jobs: they must run as the signed-in user, so the UI
does them without elevation.

### 2.4 Session rules (enforced by `HelperSession` before a handler runs)

1. `hello` first, within 10 s of connecting, with protocol 1. Anything else first gets `helloRequired`; silence gets a
   connection-level `helloRequired` and the pipe closes. A second `hello` is `badRequest`.
2. Shape checks (`RequestValidator`): ids match `^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$` with no `..`; scan tokens
   `^[A-Za-z0-9_-]{16,64}$`; package names letters, digits, dots and hyphens; lists at most 2,000 entries (200 package
   names); no duplicate tweak ids in one apply. A path, wildcard, `%VAR%` or command line can't pass.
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

## 3. What the helper checks per operation (`HelperOperations.cs`)

| Operation | Check |
|---|---|
| Tweaks | Every id must be in the catalog loaded from the install folder. Expert-risk items need `expertMode` (checked here and again by the engine). Detect/apply/undo run through `Spruce.Core` `TweakEngine` + `UndoJournal` (`%ProgramData%\Spruce\journal`). A tweak that would touch a critical target (`Spruce.Core` `CriticalTargets`: disable or stop RpcSs, BFE, Windows Update, Defender and ~30 more services, switch off update or Defender tasks, delete a key under HKLM `SYSTEM` or `SOFTWARE\Microsoft` less than five levels deep, write a critical service's own key) is dropped when the catalog loads and logged; `Spruce.Windows` refuses the same targets again at the moment of change |
| Junk scan | Administrators only (every rule the helper cleans is a machine-wide `needsAdmin` rule; a per-user rule id is refused, the UI cleans those as the user). Every rule id must be in the catalog. The helper keeps the findings; the client gets a 192-bit random token and item ids `i0`, `i1`... |
| Junk clean | Token must exist, belong to the same Windows account that scanned, be under 30 minutes old, and every item id must come from that scan. The token works once. Cleaning goes through `Spruce.Core` `JunkCleaner`, which re-checks every file against what the scanner found, the rule's roots, the denylist and reparse points |
| Store apps | Name must be the package of an `appx` step in the catalog, and never one of the protected set (Store, App Installer, Windows Security, shell hosts, frameworks) |
| Junk clean (who) | Administrators only. Handler rules (Windows.old, component store, Delivery Optimization, Recycle Bin) also need an elevated client: an unelevated administrator's Spruce can be driven by any program at its integrity level, and removing Windows.old can't be undone |
| Maintenance | Id must be in the fixed table (§2.3). Administrators only; the jobs that reset machine settings or can't be undone (network reset, component store cleanup, disk check at restart) also need an elevated client |
| Restore point | Fixed description "Spruce: before changes"; reuses one made in the last 24 h |
| Holdings | Run id must name a hold folder whose manifest gives the caller's account as owner (administrators: any hold). Item ids must come from that hold. See §3.1 for how files go back |

### 3.1 The 7-day hold (`HelperHoldings.cs`, `HoldingRules.cs`, `HeldFileMover.cs`)

`cleanJunk` deletes caches outright and moves everything else (logs, crash dumps, WER reports, Windows Temp) to
`%ProgramData%\Spruce\holding\<run>\` (PLAN.md §5 rule 2), keeping each file's full path underneath
(`C:\Windows\Temp\x.tmp` → `<run>\C\Windows\Temp\x.tmp`, or `x (2).tmp` when that name was taken). Run folders older
than 7 days (by creation time) are purged at the start of the next `cleanJunk`, unless the wall clock just jumped:
`PurgeClock` (`%ProgramData%\Spruce\purge-clock.json`) records when the last purge pass ran, and when the clock is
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
it, and it is not a link (`SecureDirectory.IsTrusted`). An installer could create `%ProgramData%\Spruce\holding`
with ProgramData's user-writable permissions before the service first starts; a file a user planted there is then
never trusted. The holding and helper folders' contents are also checked at every start (§4).

`restoreHolding` puts each picked item back, one at a time, with progress stage `restoring`:

1. Refused outright: a path that fails the checks above, one inside `%ProgramData%\Spruce` or the install folder, or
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
     "revocation server offline" pass, a revoked certificate fails). Its signer identity must equal the helper's own:
     the leaf subject, the SHA-256 of the chain's root certificate and the leaf's enhanced key usages. The certificate
     itself is not pinned, so short-lived signing certificates (Azure Trusted Signing renews daily) don't lock out a
     UI signed on another day than the helper. An unsigned helper refuses every client.
  5. **Debug builds only:** step 4 is skipped when `HKLM\SOFTWARE\Policies\Spruce\Helper` has DWORD
     `AllowUnsignedClients = 1`. Only administrators can write there. Release builds never read that value.
* A refused caller gets one connection-level `unauthorized` error; the refusal and the reason are journaled.
* Release builds refuse to start when the install folder is writable by Users, Authenticated Users, Everyone or
  INTERACTIVE (a writable folder would let anyone plant a "Spruce" exe), and when any folder above it could be
  replaced: a link, an owner other than SYSTEM, Administrators or TrustedInstaller, or an allow entry for anyone else
  with delete, delete-child, change-permissions or take-ownership (`SecureDirectory.ReplaceableAncestor`; with
  `C:\Tools\Spruce` and a user-owned `C:\Tools`, the user could rename `Spruce` and drop in their own helper exe).
  Inherit-only entries (C:\ gives Authenticated Users "Modify, subfolders and files only") don't count. Debug builds
  log a warning.

### What a caller may do

Only the operations in §2, only on ids from the catalog and the fixed tables, which live in the admin-only install
folder. The helper resolves everything itself: paths come from catalog rules expanded inside the helper, programs are
absolute System32 paths, and arguments are constants. The helper's worst case is what Spruce's own UI could do.

Every program the helper starts gets a fixed environment: `PATH` is only `System32`, `Windows`, `System32\Wbem` and
`WindowsPowerShell\v1.0` (the machine PATH often holds user-writable folders such as `C:\Python311`, from which a
DLL loaded by name could be planted), and `TEMP`/`TMP` are `%ProgramData%\Spruce\temp`, which only SYSTEM and
Administrators can write (unlike `C:\Windows\Temp`).

### Per-user settings

Each connection gets its own `SystemAccess` built for the caller's account SID (`SystemFactory.Create(userSid)`), so
`HKCU` steps land in `HKU\<caller SID>`, not in SYSTEM's hive.

### Journals and data

* `%ProgramData%\Spruce` (and `journal`, `holding`, `helper`, `temp` under it) is created with a protected access list:
  owner SYSTEM, SYSTEM and Administrators full control, nothing for anyone else (the UI reads everything through the
  pipe; before 2026-12-07 this page said Users could read). A folder that already exists with another owner, or as a
  link, is moved aside and never trusted (stops a user pre-creating it). `journal`, `holding` and `helper` also have
  their contents checked at every start.
* Every connection, refusal, request (its JSON: ids only), and outcome goes to `%ProgramData%\Spruce\helper\audit.log`,
  one JSON object per line, rolled to `audit.1.log` at 10 MB.
* Every registry, service, task and Store-app change made by `applyTweaks` is journaled with its old value by
  `Spruce.Core`'s `UndoJournal` before it is made.
* Held files and their `spruce-hold.json` manifests live under `holding` (§3.1), with the same access list.

## 5. Threat model: a local user without admin rights

| Attack | Result |
|---|---|
| Talk to the pipe from their own program | Refused: image outside the install folder, or not signed by Spruce's certificate |
| Copy `Spruce.exe` somewhere writable and patch or side-load DLLs into it | Refused: outside the install folder |
| Launch the real signed `Spruce.exe` and inject code into it, or drive its UI | **Works.** A user can always control their own processes. The helper's fixed operation list is the defence: the attacker gets exactly what the Spruce UI offers that user (toggle catalog tweaks, clean catalog junk, run fixed maintenance), never arbitrary code as SYSTEM |
| Connect, then hand the pipe handle to another process | The check runs once at connect; the borrowed handle has the same limits as above |
| Squat the pipe name to phish the UI or capture requests | The service won't start beside a squatter and the UI refuses a pipe not owned by SYSTEM/Administrators. Requests carry no secrets |
| Send a path or command (`"ruleIds":["C:\\Windows"]`, `"op":"runScript"`) | `badRequest` / `unknownOp`. No op takes a path or command |
| Clean someone else's scan, or reuse a scan | Tokens are random, bound to the scanning account, single use, 30-minute life |
| Oversize frame, deep JSON, floods, idle connections to hog the 4 instances | Length checked before allocating; JSON depth capped at 16; rate limit; 10 s hello timeout; 15-minute idle timeout after hello; at most 512 unread replies and a 30 s write timeout, then the connection closes. Four busy connections can still deny service to other users of the same PC for a while (accepted: it can't escalate) |
| Detect 2,000 copies of a slow tweak to hold the program lock for hours | Ids de-duplicated; the lock is taken per tweak; after one 30 s wait the rest come back `unknown` |
| Clean other accounts' files in `Windows\Temp`, crash dumps or servicing logs as a standard user | Refused: helper junk scan and clean are administrators only |
| Plant a hold folder (`holding\<id>\C\Windows\System32\x.dll` + manifest) and restore it | Ignored: untrusted folders and manifests are never read, and a file only goes back into a folder a cleanup rule cleans |
| Pre-create `%ProgramData%\Spruce` or plant files in the journal | Folder moved aside unless owned by SYSTEM/Administrators; protected access list applied |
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
* `defenderScan` and `removeThreats` act machine-wide for any verified caller.
* If the UI ships as MSIX, its exe lives under `C:\Program Files\WindowsApps\...`, outside the helper's folder; the
  install-folder rule then needs a package-family check instead (installer lane).

## 6. Install and uninstall

The installer lane owns this; these are the exact commands. The quotes inside `binPath=` matter (an unquoted path with
spaces is a privilege-escalation bug). The space after each `=` is required by `sc.exe`.

```bat
:: Install (elevated). Spruce.exe, Spruce.Helper.exe and catalog\ all in C:\Program Files\Spruce\
sc.exe create SpruceHelper binPath= "\"C:\Program Files\Spruce\Spruce.Helper.exe\"" start= delayed-auto obj= LocalSystem DisplayName= "Spruce Helper"
sc.exe description SpruceHelper "Does admin tasks for Spruce PC care. Accepts only fixed operations from signed Spruce apps."
sc.exe failure SpruceHelper reset= 86400 actions= restart/5000/restart/60000//
sc.exe sidtype SpruceHelper unrestricted
sc.exe start SpruceHelper

:: Uninstall (elevated)
sc.exe stop SpruceHelper
sc.exe delete SpruceHelper
:: optional: remove data (journal, audit log, held files)
rmdir /s /q "%ProgramData%\Spruce"
```

Dev machine (Debug build, unsigned): also set the policy value, and remove it after testing.

```bat
reg add HKLM\SOFTWARE\Policies\Spruce\Helper /v AllowUnsignedClients /t REG_DWORD /d 1 /f
reg delete HKLM\SOFTWARE\Policies\Spruce\Helper /f
```

### Running the helper as a console process (development)

`Host.CreateApplicationBuilder` + `AddWindowsService` run the same exe as a plain console app when it is not started by
the service manager, so a Debug build can be run under a debugger. Needed for that:

1. Stop the installed service first (`sc.exe stop SpruceHelper`): the helper refuses to share the pipe name
   (`FILE_FLAG_FIRST_PIPE_INSTANCE`) and exits if the name is taken.
2. Run it as **LocalSystem**, e.g. `psexec -s -i "C:\dev\spruce\bin\Spruce.Helper.exe"` (Sysinternals). An elevated
   administrator console is not enough: the pipe's security descriptor sets SYSTEM as owner, which an administrator
   process may not assign, and per-user steps write to `HKU\<caller SID>`, which needs SYSTEM's rights anyway.
3. Put `Spruce.exe` (the UI) in the **same folder** as `Spruce.Helper.exe`: the caller check requires the client image
   inside the helper's own folder, in every build. In Debug, set `AllowUnsignedClients = 1` (above) for unsigned dev
   builds. A Debug helper only warns when that folder is user-writable; Release refuses to start.
4. `DOTNET_ENVIRONMENT=Development` (set by `launchSettings.json` under `dotnet run`) loads `appsettings.Development.json`.
   Logs go to the console as well as the Event Log.

The UI will still refuse this helper: `NamedPipeTransport.ConnectAsync` accepts the pipe only when its server process
id is the process id the service manager reports for `SpruceHelper`, and a console process isn't that. That check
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

The helper logs to the Windows Event Log (Application log, source `Spruce.Helper`: `AddWindowsService` uses the
application name) and to the audit log above.

## 7. Tests

`dotnet test src/Spruce.Ipc.Tests` covers: every message round-tripping through a frame; little-endian framing;
oversize, zero, negative and truncated frames; malformed JSON, deep nesting, wrong bodies and unknown ops (with the
request id kept); hello rules and version mismatch; hello timeout; many requests in flight with progress interleaved
on one connection; cancellation reaching the handler and freeing the change gate; `busy` across connections; rate limit;
`listHoldings`/`restoreHolding` shapes, wire format, `busy` for a restore while a change runs, and the hold rules
compiled in from `Spruce.Helper/HoldingRules.cs` (owner check, admin-only original paths, manifest tampering, path
checks, item selection, 200-item cap);
in-flight cap; fault messages not leaking; progress throttling; the connection-level `unauthorized` path; and the real
named-pipe transport (on macOS/Linux .NET maps it to a Unix socket, so the Windows access list and caller check need a
Windows run: see the orchestrator report).
