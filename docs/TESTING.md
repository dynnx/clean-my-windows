# Testing

*Written 2026-12-07. Code: `src/*.Tests` (any OS), `src/Spruce.Windows.IntegrationTests` (Windows only).
CI: `.github/workflows/windows.yml`, `.github/workflows/windows-integration.yml`.*

Spruce has two kinds of tests.

| Kind | Projects | Runs on | What it covers |
|---|---|---|---|
| Unit | `Spruce.Core.Tests`, `Spruce.Catalog.Tests`, `Spruce.Ipc.Tests`, `Spruce.Presentation.Tests`, `Spruce.Client.Tests` | any OS (the Mac, CI) | the engine, catalog, protocol, view models, against in-memory fakes of every `Spruce.Core.Abstractions` interface |
| Integration | `Spruce.Windows.IntegrationTests` | Windows only (CI: `windows-latest`) | the native code in `Spruce.Windows` and `Spruce.Helper` against a real NTFS volume, the real registry, the SCM, Task Scheduler and a real named pipe |

Before the integration project, the risky native code (delete by handle, the helper's put-back, the pipe's access list
and caller check) had only ever compiled.

## Running

```sh
# Any OS: unit tests
dotnet test src/Spruce.Core.Tests

# Windows, elevated (Run as administrator): integration tests. Debug, so the helper's dev bypass exists.
dotnet test src/Spruce.Windows.IntegrationTests -c Debug --logger "console;verbosity=normal"
```

On the Mac the integration project builds and every test reports as **skipped** (`[WindowsFact]`, `[WindowsTheory]`,
`[WindowsAdminFact]`, `[WindowsAdminDebugFact]` in `Support/Facts.cs` set `Skip` off Windows). On Windows without
elevation the admin tests skip; in a Release build the two dev-bypass pipe tests skip. Tests run one at a time
(`DisableTestParallelization`): they share the machine, one pipe name and one static test seam.

CI: `windows-integration.yml` runs on every push and on demand, on `windows-latest` (an elevated administrator, temp on
C:, `RUNNER_TEMP` on D:), and uploads the TRX file as the `Spruce-integration-results` artifact.

## What the integration tests change on the machine

Only throwaway things, all removed afterwards:

- folders `%TEMP%\SpruceIT-*` (and `RUNNER_TEMP\SpruceIT-*` when there is a second drive), junctions and links inside them;
- `HKCU\Software\SpruceTest\<guid>`;
- three Safe, HKCU-only catalog tweaks, applied and undone (the test restores the original values if it fails half-way);
- `HKLM\SOFTWARE\Policies\Spruce\Helper` `AllowUnsignedClients`, set or cleared only while a `ClientVerifier` is built,
  then put back exactly (keys it created are deleted);
- SeRestorePrivilege enabled in the test process's own token.

Services and scheduled tasks are only read.

## What each test proves, and what it can't

### `FileSystemTests` (WinFileSystem / SafeFileOps)

| Test | Proves | Can't prove |
|---|---|---|
| `Deletes_a_plain_file`, `Deletes_a_read_only_file` | open by handle, final-path check and delete through the handle (POSIX + ignore-read-only) work | FAT/ReFS fallback path |
| `Refuses_a_file_with_two_hard_links` | delete and move to the hold refuse a file with 2 links; both names keep their data | |
| `Never_deletes_through_a_junction_in_the_path` | a path through a junction is refused (final path differs); the canary in the target survives; removing the junction itself leaves the target alone | the race (link swapped in *after* the open): the same final-path check is what catches it, but the test builds the link first |
| `Never_follows_a_symbolic_link` (admin) | a file symlink and a path through a directory symlink are refused | |
| `Enumeration_never_enters_a_junction` | the scanner's file walk skips links | |
| `Cleaner_skips_a_file_changed_since_the_scan_and_never_crosses_a_junction` | JunkScanner + JunkCleaner + WinFileSystem end to end: a file rewritten after the scan is skipped ("Changed since the scan"), an untouched one is deleted, a junction inside the rule's folder is never entered | rules for real system folders (the test uses its own temp rule) |
| `Move_to_holding_moves_records_and_locks_down_the_run_folder` | the hold layout (`<run>\C\...`), "x (2)" on a name clash, the run folder's protected ACL (SYSTEM, Administrators, this account only) | the ACL as seen by another user |
| `Move_to_holding_across_drives_copies_through_the_handle` | cross-volume copy from the verified handle, then delete by handle (only when a second drive exists; logs and returns otherwise) | |

### `HoldingTests` (HeldFileMover + HelperHoldings)

All run as the runner's administrator, not LocalSystem.

| Test | Proves |
|---|---|
| `Hold_then_restore_puts_the_file_back_byte_identical` | Begin → move → Seal → List → Restore, the original folder recreated relative to its pinned parent, file byte-identical, emptied run folder removed |
| `Restore_never_overwrites_a_file_at_the_original_place` | a file at the original path is never replaced: `Occupied`, both files unchanged, the item stays held |
| `Restore_refuses_a_hold_on_another_drive` | the drive rule (always, with a made-up drive letter) and, when the runner has D:, a real held file on another drive |
| `Restore_refuses_a_junction_already_on_the_way_back` | a junction anywhere on the way back is refused by the pin check; nothing lands in its target |
| `Attack_folder_turned_into_a_junction_after_pinning_never_redirects_the_file` | **the race**: between pin and rename the pinned, empty original folder is made a mount point to another folder (what a user who can create files there can do; share modes don't stop it). Nothing lands in the junction's target; the file is either in the real folder or still held, never lost or duplicated |
| `Attack_pinned_folder_cannot_be_swapped_for_a_junction` | between pin and rename, renaming the pinned folder away (to put a junction at its name) fails, and the restore completes |

The attack tests use the only seam added to production code: `HeldFileMover.AfterPinForTests`, an internal static
callback invoked with the original folder's path after the folder chain is pinned and before the rename. It is null in
the service and nothing else sets it. It gives the test the worst-case moment a racing attacker could hit, exactly once;
it can't model an attacker hammering in a loop, or one running as a different, standard user.

### `RegistryTests` (WinRegistry)

Proves every value kind round-trips exactly under `HKCU\Software\SpruceTest\<guid>` (DWORD/QWORD high bits, empty
string, unexpanded REG_EXPAND_SZ, MultiString with an empty entry, empty Binary) with the right native type; key
create/list/delete; the broad-key guard; that the helper's SID mapping (HKCU → `HKEY_USERS\<sid>`) reaches the same hive;
that HKLM reads use the 64-bit view. Can't prove: HKLM writes, or the helper as LocalSystem writing another user's hive.

### `ServiceAndTaskTests` (WinServiceControl, WinScheduledTasks), read-only

Proves the startup type read from the registry matches the SCM for stock services (Spooler, EventLog, W32Time,
Schedule), drivers and boot/system-start services read as "not installed", and `schtasks /XML` parsing agrees with
`Get-ScheduledTask` for stock tasks. Can't prove: SetStartup, Start, Stop, SetEnabled (they would change the runner).

### `TweakEngineTests`

Proves TweakEngine with the real `WindowsSystem.CreateAccess()` on three Safe, HKCU-only catalog toggles that are OFF
(preferred: `explorer.auto-folder-discovery-off`, `explorer.full-path-title`, `explorer.file-copy-details`): apply →
detect On → undo → detect Off, and a raw `Microsoft.Win32` snapshot of every value and every key on the way equal to the
one taken before (so undo also pruned keys the apply created). Can't prove: that Explorer honours the setting, or
anything about service/task/Store/command/HKLM tweaks.

### `PipeTests` (PipeServerHost, ClientVerifier, HelperSession, NamedPipeTransport)

The real `PipeServerHost` runs in the test process on `\\.\pipe\Spruce.Helper.v1` (fails if a SpruceHelper service is
running on the machine; never on CI).

| Test | Proves | How the limits are handled |
|---|---|---|
| `Hello_round_trip_through_the_real_pipe_host_with_the_dev_bypass` (admin, Debug) | the pipe's access list as a client reads it (owner SYSTEM, NETWORK denied, INTERACTIVE without create-instance/permissions/ownership), ClientVerifier identifying this process from the kernel's pid and its token, hello + listRuns through HelperSession → HelperOperations → CoreEngineAdapter | SYSTEM as owner needs SeRestorePrivilege for an administrator, so the test enables it. The client connects with `requirePrivilegedServer: false`, because the SCM check can't pass for an in-process server. The test host isn't signed with Spruce's certificate, so the verifier is built with the Debug-only `AllowUnsignedClients = 1` |
| `Client_refuses_a_pipe_not_served_by_the_helper_service` (admin, Debug) | with the real checks on, the client refuses this impostor server (owned by SYSTEM, but not the SpruceHelper service's process) with `Unauthorized` | |
| `Signature_check_on_with_an_unsigned_helper_refuses_every_client` (admin) | with the signature check ON and an unsigned helper image, every client gets `Unauthorized` and the rejection is audited | |
| `Signature_check_on_accepts_a_client_signed_like_the_helper` (admin) | real WinVerifyTrust + signer thumbprint compare: the Microsoft-signed test host plays both helper and client | logs and returns when the test host isn't Authenticode-signed |

Not covered anywhere yet: the helper as an installed LocalSystem service, a standard-user client (INTERACTIVE only),
and a client signed with Spruce's real certificate.
