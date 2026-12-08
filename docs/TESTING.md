# Testing

*Written 2026-12-07. Code: `src/*.Tests` (any OS), `src/Spruce.Windows.IntegrationTests` (Windows only).
CI: `.github/workflows/windows.yml`, `.github/workflows/windows-integration.yml`.*

Clean My Windows has two kinds of tests.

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
`[WindowsAdminFact]`, `[WindowsPipeClientFact]`, `[WindowsNetworkLogonFact]` in `Support/Facts.cs` set `Skip` off
Windows). On Windows without elevation the admin tests skip; in a Release build the two dev-bypass pipe tests skip.
Tests run one at a time (`DisableTestParallelization`): they share the machine, one pipe name and one static test seam.

**Not over SSH or WinRM.** Those are network logons: the token carries `NT AUTHORITY\NETWORK`, which the helper pipe's
access list denies by design (HELPER.md §4), administrator or not. There the four pipe tests that need a client to get
in skip, and `A_network_logon_is_refused_at_the_pipe` runs instead. To run the whole set from a remote shell, start it
in a local logon, e.g. a one-off scheduled task (S4U logon = BATCH, run with highest privileges) that is unregistered
afterwards. A console, Remote Desktop (INTERACTIVE) and the GitHub runner are not network logons.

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
| `A_hold_folder_someone_else_could_have_written_is_ignored` | with the real `SecureDirectory.IsTrusted`, a run folder in the user's temp (owned by and writable for this account) is not read; System32 is trusted |
| `A_file_only_goes_back_into_a_folder_a_cleanup_rule_cleans` | a held file whose original is outside every rule's folders fails and stays held |

The other tests build `HelperHoldings` with `mayRestoreTo: _ => true, isTrusted: _ => true`, because their temp
folders are neither a cleanup rule's folder nor SYSTEM-owned.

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

The real `PipeServerHost` runs in the test process on `\\.\pipe\CleanMyWindows.Helper.v1` (fails if a CleanMyWindowsHelper service is
running on the machine; never on CI).

| Test | Proves | How the limits are handled |
|---|---|---|
| `Hello_round_trip_through_the_real_pipe_host_with_the_dev_bypass` (admin, Debug, not a network logon) | the pipe's access list as a client reads it (owner SYSTEM, NETWORK denied, INTERACTIVE without create-instance/permissions/ownership), ClientVerifier identifying this process from the kernel's pid and its token (account SID and admin membership, which needs the token opened with TOKEN_DUPLICATE: see HELPER.md §4), hello + listRuns through HelperSession → HelperOperations → CoreEngineAdapter | SYSTEM as owner needs SeRestorePrivilege for an administrator, so the test enables it. The client connects with `requirePrivilegedServer: false`, because the SCM check can't pass for an in-process server. The test host isn't signed with Clean My Windows's certificate, so the verifier is built with the Debug-only `AllowUnsignedClients = 1` |
| `Client_refuses_a_pipe_not_served_by_the_helper_service` (admin, Debug, not a network logon) | with the real checks on, the client refuses this impostor server (owned by SYSTEM, but not the CleanMyWindowsHelper service's process) with `Unauthorized` | |
| `Signature_check_on_with_an_unsigned_helper_refuses_every_client` (admin, not a network logon) | with the signature check ON and an unsigned helper image, every client gets `Unauthorized`, and the audited reason is the unsigned helper (not an earlier check), with this process's pid and SID | Asserting the reason matters: before the TOKEN_DUPLICATE fix this test passed while every client was really refused as "account unreadable" |
| `Signature_check_on_accepts_a_client_signed_like_the_helper` (admin, not a network logon) | real WinVerifyTrust (whole-chain revocation from the cache) + signer identity compare (subject, root SHA-256, EKUs): the Microsoft-signed test host plays both helper and client | logs and returns when the test host isn't Authenticode-signed |
| `A_network_logon_is_refused_at_the_pipe` (admin, network logon only) | an elevated administrator in a network logon (SSH, WinRM) is refused by the access list's NETWORK deny before the verifier runs, and the client turns Windows' access-denied into `HelperException(Unauthorized)` with a plain explanation | Skips everywhere else, including CI; the owner's test server over SSH is where it runs |

Not covered anywhere yet: the helper as an installed LocalSystem service, a standard-user client (INTERACTIVE only),
and a client signed with Clean My Windows's real certificate.

### `Phase5Tests` (polish plan phase 5: shared handle helpers, Space Lens reader, file identities)

| Test | Proves | Can't prove |
|---|---|---|
| `Final_path_grows_its_buffer_for_long_paths` | `NativeFileHandles.FinalPath` (520-char stack buffer) returns a 700+ character path whole, also starting from a 4-char buffer, and the cleaner still deletes by handle there | paths near the 32,767 limit |
| `Final_path_through_a_junction_is_the_target` | a file opened through a junction reports the target's path, so `SameObjectAs` refuses the junction path (what SafeFileOps and HeldFileMover rely on) | |
| `Holding_refuses_a_folder_and_a_junction` | `TryMoveToHolding` moves files only: a folder or a junction is refused and left in place | |
| `Space_lens_counts_hard_links_once_shows_allocated_size_and_skips_junctions` | the directory reader gives both names of a hard link the same file id, sizes and allocated sizes from the listing, nothing behind a junction; the tree counts the file once | ReFS, FAT (the FileIdBothDirectoryInfo fallback) |
| `The_parallel_directory_walk_finds_what_the_dotnet_listing_finds` | the parallel walk lists exactly what `EnumerateFiles` lists (600 files, 9 folders), and a folder of 2,500 names (several 64 KB reads) whole | |
| `Duplicates_collapse_hard_links_and_report_real_copies` | `IdentityOf` is equal for hard links and null for a missing file; Duplicates offers no group for a hard-link pair and a group of two once a real copy exists | |

### `SafetyReview3Tests` (fixes from the third 2026-12-07 review)

Changes nothing outside its temp folders: services are only read, and the registry refusal is tried on keys that don't
exist (a broken guard would still change nothing).

| Test | Proves | Can't prove |
|---|---|---|
| `A_file_open_elsewhere_is_not_deleted_or_moved` | a file another handle holds open with `FileShare.ReadWrite \| Delete` is neither deleted nor moved to the hold (SafeFileOps opens files with no sharing); once closed it is deleted | a DLL that is mapped with no open handle (renamable, not reported as in use) |
| `Install_folder_parents_are_checked` | `ReplaceableAncestor` finds a user-controlled parent of a temp folder and nothing above System32; `IsTrusted` agrees | an installer's real folder |
| `Child_programs_get_a_pinned_PATH_and_TEMP` | `cmd /c set` started through `WinProcessRunner(pinnedTemp)` sees TEMP/TMP = the pinned folder and only Windows folders on PATH; without a pinned temp the child keeps the caller's | the helper's `%ProgramData%\Clean My Windows\temp` ACL (made by `SecureDirectory` at service start) |
| `Signer_identity_is_read_from_a_signed_binary_and_absent_for_an_unsigned_one` | `ClientVerifier.SignerIdentity` on the signed `dotnet.exe` (subject, root, EKUs) and null for an unsigned file | two certificates from Clean My Windows's real signing identity |
| `Running_dependents_match_the_SCM` | `HasRunningDependents` agrees with `ServiceController.DependentServices` for RpcSs, Winmgmt, W32Time, Spooler (read only) | the stop itself (never done on the runner) |
| `A_broad_HKLM_key_is_never_deleted` | `WinRegistry.DeleteKey` refuses a 3-level key under `SOFTWARE\Microsoft` and a service key (`CriticalTargets`) | |
| `The_helper_drops_catalogue_entries_that_hit_critical_targets` | `HelperState.LoadCatalog` drops a tweak that disables RpcSs and keeps one that disables DiagTrack | |
| `Journal_survives_a_reload_after_write_through_replaces` | `DurableFile.Replace` (MoveFileEx write-through) replaces, refuses a missing source, and the journal reloads what it wrote | power loss itself |
| `Profile_folders_include_this_account` | `WinFileSystem.ProfileFolders` reads ProfileList, includes this account, leaves out service profiles | |

`Spruce.Client.Tests` also has Windows-only parts that return early elsewhere: `Recycle_facts_on_this_PC` reads the
real drive and Recycle Bin settings for a temp file (it recycles nothing), and
`Restore_uses_the_recorded_original_name_not_the_renamed_held_copy` puts a held file back under a real `C:\` path
layout. Run `dotnet test src\Spruce.Client.Tests` on Windows to cover them.
