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
| `cleanJunk` | `scanToken`, `itemIds[]` | `clean`: `freedBytes`, `filesRemoved`, `filesSkipped`, `failedItemIds[]` | yes |
| `runMaintenance` | `actionId` (see §2.3) | `maintenance`: `actionId`, `ok`, `exitCode`, `summary`, `restart` | yes |
| `createRestorePoint` | (none) | `restorePoint`: `created`, `reusedRecent`, `lastCreatedUtc` | yes |
| `defenderStatus` | (none) | `defenderStatus` | no |
| `defenderScan` | `kind`: `quick` / `full` | `defenderThreats`: `threats[]` | yes (serialised) |
| `removeThreats` | (none) | `ok` | yes |
| `removeAppx` | `names[]` (package Names, e.g. `Microsoft.BingNews`) | `appx`: `outcomes[]` of `{name, ok, error}` | yes |
| `reinstallAppx` | `names[]` | `appx` | yes |
| `trimStandbyMemory` | (none) | `ok` | yes |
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
   read-only requests (`detectTweaks`, `listRuns`, `scanJunk`, `defenderStatus`) keep working meanwhile.
6. Oversize or broken framing: one connection-level error, then the pipe closes (the byte stream can't be trusted).
   Malformed JSON, an unknown op or a bad body inside a good frame gets an error for that id and the connection stays up.
7. `cancel` cancels the target's token. The client's call ends at once with `OperationCanceledException`; whatever the
   helper sends later for that id is ignored. A cancelled `applyTweaks` stops between steps and journals what it did
   change as a normal run (the helper replies `run` with `cancelled: true`, which `HelperClient` drops), so after
   cancelling, the UI calls `listRuns` to offer undo of the partial run.
8. Handler faults reply `internal` with a fixed message; the exception text goes to the journal only.
9. When a connection drops, its running handlers are cancelled, and the session waits for them to stop before the
   change gate can be taken again.

## 3. What the helper checks per operation (`HelperOperations.cs`)

| Operation | Check |
|---|---|
| Tweaks | Every id must be in the catalog loaded from the install folder. Expert-risk items need `expertMode` (checked here and again by the engine). Detect/apply/undo run through `Spruce.Core` `TweakEngine` + `UndoJournal` (`%ProgramData%\Spruce\journal`) |
| Junk scan | Every rule id must be in the catalog. The helper keeps the findings; the client gets a 192-bit random token and item ids `i0`, `i1`... |
| Junk clean | Token must exist, belong to the same Windows account that scanned, be under 30 minutes old, and every item id must come from that scan. The token works once. Cleaning goes through `Spruce.Core` `JunkCleaner`, which re-checks every file against what the scanner found, the rule's roots, the denylist and reparse points |
| Store apps | Name must be the package of an `appx` step in the catalog, and never one of the protected set (Store, App Installer, Windows Security, shell hosts, frameworks) |
| Maintenance | Id must be in the fixed table (§2.3) |
| Restore point | Fixed description "Spruce: before changes"; reuses one made in the last 24 h |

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
     handle means a recycled process id can't stand in for the real client.
  3. The image must be a plain `C:\...\*.exe` path **inside the helper's own install folder** (no UNC, device paths or
     alternate data streams).
  4. **Release builds:** the image must pass `WinVerifyTrust` (Authenticode, no UI, cached revocation only), and its
     signer certificate's SHA-256 thumbprint must equal the helper's own signer. An unsigned helper refuses every client.
  5. **Debug builds only:** step 4 is skipped when `HKLM\SOFTWARE\Policies\Spruce\Helper` has DWORD
     `AllowUnsignedClients = 1`. Only administrators can write there. Release builds never read that value.
* A refused caller gets one connection-level `unauthorized` error; the refusal and the reason are journaled.
* Release builds refuse to start when the install folder is writable by Users, Authenticated Users, Everyone or
  INTERACTIVE (a writable folder would let anyone plant a "Spruce" exe). Debug builds log a warning.

### What a caller may do

Only the operations in §2, only on ids from the catalog and the fixed tables, which live in the admin-only install
folder. The helper resolves everything itself: paths come from catalog rules expanded inside the helper, programs are
absolute System32 paths, and arguments are constants. The helper's worst case is what Spruce's own UI could do.

### Per-user settings

Each connection gets its own `SystemAccess` built for the caller's account SID (`SystemFactory.Create(userSid)`), so
`HKCU` steps land in `HKU\<caller SID>`, not in SYSTEM's hive.

### Journals and data

* `%ProgramData%\Spruce` (and `journal`, `holding`, `helper` under it) is created with a protected access list:
  owner SYSTEM, SYSTEM and Administrators full control, Users read. A folder that already exists with another owner, or
  as a link, is moved aside and never trusted (stops a user pre-creating it).
* Every connection, refusal, request (its JSON: ids only), and outcome goes to `%ProgramData%\Spruce\helper\audit.log`,
  one JSON object per line, rolled to `audit.1.log` at 10 MB.
* Every registry, service, task and Store-app change made by `applyTweaks` is journaled with its old value by
  `Spruce.Core`'s `UndoJournal` before it is made.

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
| Oversize frame, deep JSON, floods, idle connections to hog the 4 instances | Length checked before allocating; JSON depth capped at 16; rate limit; 10 s hello timeout. Holding open connections can still deny service to other users of the same PC until the service restarts (accepted: it can't escalate) |
| Pre-create `%ProgramData%\Spruce` or plant files in the journal | Folder moved aside unless owned by SYSTEM/Administrators; protected access list applied |
| Reach the pipe from the network | NETWORK SID denied |
| Make the helper run as their own account via impersonation | The UI connects at Identification level; the helper never impersonates |

Residual risks, listed so they are tracked:

* Code injection into the genuine UI (above) is accepted; it is bounded by the operation list.
* Undo history is machine-wide. A second user on the same PC can list and undo runs made by the first. A run that
  changed `HKCU` values and is undone from another user's session writes to that user's hive.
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

The helper logs to the Windows Event Log (Application log, source `Spruce.Helper`: `AddWindowsService` uses the
application name) and to the audit log above.

## 7. Tests

`dotnet test src/Spruce.Ipc.Tests` covers: every message round-tripping through a frame; little-endian framing;
oversize, zero, negative and truncated frames; malformed JSON, deep nesting, wrong bodies and unknown ops (with the
request id kept); hello rules and version mismatch; hello timeout; many requests in flight with progress interleaved
on one connection; cancellation reaching the handler and freeing the change gate; `busy` across connections; rate limit;
in-flight cap; fault messages not leaking; progress throttling; the connection-level `unauthorized` path; and the real
named-pipe transport (on macOS/Linux .NET maps it to a Unix socket, so the Windows access list and caller check need a
Windows run: see the orchestrator report).
