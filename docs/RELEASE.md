# Releasing Clean My Windows

*Written 2026-12-07. Owner's decision: ship free. No paid code-signing; Windows' "unknown publisher" warning is
accepted. Everything else is done properly.*

| Piece | Where |
|---|---|
| Release workflow (tag → signed installers → GitHub Release) | `.github/workflows/release.yml` |
| Installer script | `installer/CleanMyWindows.iss` |
| Build scripts | `tools/release/stage.ps1`, `sign-files.ps1`, `smoke-helper.ps1`, `make-signing-fixtures.ps1` |
| Pipe smoke client (CI only, never shipped) | `src/Spruce.SmokeClient` |
| Helper trust model for self-signed releases | `docs/HELPER.md` §4.1 |
| Uninstall "undo all" | `src/Spruce.Helper/UndoAllCommand.cs`, `docs/HELPER.md` §6 |
| In-app updater | `src/Spruce.Client/Update/*`, contract `src/Spruce.Presentation/Services/UpdateContracts.cs` |

## Cutting a release

```sh
git tag v0.2.0 && git push --tags
```

The tag is the version: `v<major>.<minor>.<patch>` with an optional `-prerelease` (`v0.3.0-beta.1` makes a GitHub
prerelease, which the in-app updater ignores). The workflow passes it to every project as `-p:Version=...`, which wins
over the `<Version>` default in `src/Directory.Build.props`.

To rebuild an existing tag (e.g. after fixing the workflow): Actions → release → Run workflow → tag `v0.2.0`. That
publishes a **draft** release; delete the old release first if one exists.

What the workflow does, in order (job `build` on windows-latest, then `publish`):

1. Unit tests (Core, Catalog, Ipc, Presentation, Client).
2. `tools/release/stage.ps1` for x64 and arm64: the app published self-contained, the helper as a self-contained single
   file, merged into one folder per architecture.
3. `tools/release/sign-files.ps1`: every PE file not already signed by someone else gets the release certificate's
   signature (SHA-256, RFC 3161 timestamp). Microsoft's runtime files keep Microsoft's signatures.
4. Inno Setup (installed with Chocolatey) builds `CleanMyWindows-<version>-<arch>-setup.exe` for each architecture and
   signs the setup and its uninstaller.
5. On the runner: the x64 installer is installed silently (with `/NORELAUNCH`, here and on the upgrade below); `tools/release/smoke-helper.ps1` checks the service
   (running, LocalSystem, delayed auto start, quoted path, restart-on-failure, unrestricted SID, protected
   `%ProgramData%\Clean My Windows`, install folder not user-writable) and the pipe: a release-signed `Spruce.SmokeClient.exe`
   inside the install folder gets `hello` and `listRuns` answered by the real service (client-side checks on: pipe
   owned by SYSTEM, served by the CleanMyWindowsHelper process); the same client outside the folder, an unsigned copy inside
   it, and a copy signed by another self-signed certificate with the same name are refused. Then the same installer
   runs again (upgrade in place) and the checks repeat; then a silent uninstall with `/UNDOALL /HOLDS=purge` must
   leave no service, no files and no data folder.
6. `SHA256SUMS.txt` and one `<installer>.sig` per installer (the update signature, below); release notes from
   `git log <previous tag>..<tag>`.
7. Job `publish` (the only one with `contents: write`, and no signing secrets) creates the GitHub Release with the two
   installers, their `.sig` files and `SHA256SUMS.txt`.

Arm64: built and signed with the same steps, but not installed on the runner (the runner is x64). Its first real test is
on an Arm PC.

## Installer: Inno Setup, not WiX

Both are free and build on windows-latest. Inno Setup 6 was picked because of uninstall:

* "Undo all changes Clean My Windows made" must be **asked at uninstall**, including when it starts from Settings ›
  Apps. Inno's uninstaller can show its own form there (`InitializeUninstall`). An MSI uninstall started from Settings
  runs with basic UI only, so WiX would need a separate bootstrapper (Burn) and a custom UI to ask the same question.
* Running the helper's `--undo-all` and `sc.exe` in the right order (close app, stop service, undo, delete service,
  remove files, maybe remove data) is a few lines of Pascal script; in MSI it means deferred custom actions with
  sequencing and rollback rules.
* One self-contained `setup.exe` per architecture, signed setup and uninstaller (`SignTool`/`SignedUninstaller`),
  upgrade in place by `AppId`, Restart Manager to close and restart the running app.

What WiX would have given (MSI for Group Policy / Intune deployment, transactional rollback) isn't needed for a free
consumer app; it can be added later beside the Inno build.

## Signing without a paid certificate

One self-signed code-signing certificate, made once (2026-12-07): RSA 3072, `CN=Clean My Windows, O=Clean My Windows`,
code-signing EKU, valid until 2036-12-07. Public-key SHA-256 `73B04BC4E47148A2A31AAD3261260BCF554D48BF5F8341A319E961FAED624D81`,
certificate SHA-1 `4BE4A7F18ECD31B4E1B3B58A012907DEF406EFA3`. Why the helper accepts it and what that protects:
`docs/HELPER.md` §4.1.

What users see: SmartScreen ("Windows protected your PC", More info → Run anyway) and a UAC prompt with "Publisher:
Unknown". SmartScreen reputation can build over time per file hash but never per publisher with a self-signed
certificate. A paid or Azure Trusted Signing certificate later needs no code change: sign with it and the helper's
chain-trusted branch applies (replace the two secrets; the helper pins whatever signed it).

## Auto-update

`IUpdateService` (contract in Spruce.Presentation, implementation `Spruce.Client.Update.GitHubUpdateService`,
registered by `App.cs` in both demo and real mode, and by `AddSpruceClient`). In the app it is driven by
`UpdateViewModel`: Settings › About › Updates (Check for updates → version and release notes → Download and install,
with progress and Cancel → the installer starts and the app quits), and a quiet check 2 minutes after start and then
hourly that reaches the feed at most once a day and announces each new version once with a notification (View update,
Later). A feed that can't be reached isn't counted as that day's check.

1. **Check.** GET the feed: GitHub's "latest release" API,
   `https://api.github.com/repos/dynnx/clean-my-windows/releases/latest` by default. Drafts and prereleases are ignored.
   An update is offered only when the release is newer (semantic versioning) and has this PC's installer
   (`CleanMyWindows-<version>-<x64|arm64>-setup.exe`), its `.sig` and `SHA256SUMS.txt`. Network or feed trouble comes
   back as "unavailable" with a plain sentence, never an exception.
2. **Download and verify.** The installer goes to `%LocalAppData%\Clean My Windows\updates\<version>\`, is opened with read sharing
   only (it can't be changed, renamed or deleted while open), hashed through that handle, and must match **both** the
   SHA-256 listed for it in `SHA256SUMS.txt` **and** the detached signature. Anything else deletes the file.
3. **Run.** The still-locked installer is started with `/SP- /SILENT /NOCANCEL /NORESTART /CLOSEAPPLICATIONS
   /RESTARTAPPLICATIONS /RELAUNCH` (UAC asks for approval; declining is a cancellation) and the app quits. The installer
   upgrades in place and starts the app again: its `[Run]` entry with `Check: ShouldRelaunch` runs on any silent
   install that was given `/RELAUNCH`, or that is an upgrade (the AppId's uninstall key exists) not run as SYSTEM; the
   upgrade rule is what covers updaters from 0.2.0, which don't pass `/RELAUNCH`. Deployment tools (Intune, SCCM, PDQ)
   run setup as SYSTEM, so their silent upgrades don't start the app in a session nobody sees. `/NORELAUNCH` turns it
   off for scripted installs; the release workflow passes it, because an app left running would keep
   `Start-Process -Wait` waiting.
   Restart Manager alone isn't enough: the app has closed itself before setup gets to it, so there is nothing for it
   to restart. Interactive installs keep the "Launch" box instead.

The update signature: ECDSA P-256 / SHA-256 (IEEE P1363, base64) over this exact UTF-8 text, every line ending in `\n`:

```
clean-my-windows-update/1
file: CleanMyWindows-0.2.0-x64-setup.exe
version: 0.2.0
sha256: <64 lowercase hex digits>
```

Signing the statement, not just the file, binds the version and the file name: an older genuine installer can't be
served as a newer version, nor the arm64 build as the x64 one. The public key is built into the app
(`UpdateOptions.ReleasePublicKey`); the private key is the secret `UPDATE_SIGNING_KEY_PEM`. A hostile or wrong feed
can at most make the check say "update available" for a download that then fails verification.

The repository and its releases are public, so the default feed works without a token. To point the app at another
feed (for example a test repository, or a releases-only mirror):

* in code: `UpdateOptions.DefaultFeedUrl` (and `ClientOptions.UpdateFeedUrl`, which defaults to it);
* per machine: registry `HKLM\SOFTWARE\Policies\Spruce\Update`, string `FeedUrl`;
* per user: `%LocalAppData%\Clean My Windows\update.json`, `{"feedUrl": "https://api.github.com/repos/<owner>/<repo>/releases/latest"}`.

Only `https` feeds are used. A GitHub API call without a token is limited to 60 an hour per IP address, plenty for a
manual "Check for updates" plus the daily check.

## Crash reports and diagnostics (free, no service)

* Crash reports: the app's crash window has **Report**, which first shows exactly what will be included and asks, then
  opens `https://github.com/dynnx/clean-my-windows/issues/new` prefilled (version, Windows build, error type and
  message with paths, e-mail addresses, account and PC names removed). Nothing is sent unless the user submits the
  issue.
* Diagnostics: Settings › About › Export diagnostics saves a zip to the user's Downloads (app log; for administrators
  also the helper's log, audit log and manifest from its `exportDiagnostics` job; versions; catalog hash) for the user
  to attach themselves.
* The installer gives the Start-menu shortcut the AppUserModelID `dynnx.CleanMyWindows` (Windows notifications), and
  the uninstaller removes the per-user "start when I sign in" Run values and Scheduled care tasks.

## Keys

| Secret (GitHub Actions) | What | Backup |
|---|---|---|
| `CODESIGN_PFX_BASE64` | Self-signed code-signing certificate with its private key (PFX, base64) | kept offline by the maintainer (with the public certificate and its details) |
| `CODESIGN_PFX_PASSWORD` | PFX password | kept offline by the maintainer |
| `UPDATE_SIGNING_KEY_PEM` | ECDSA P-256 update key, PKCS#8 PEM | kept offline by the maintainer (with the public key) |

Keep a second offline backup of these keys, away from the first. Losing the **update key** means installed copies can never
verify another update (they would have to download a new installer by hand). To change it on purpose: ship one release
whose app trusts both the old and the new public key (signed with the old one), then switch the secret.

Losing or leaking the **code-signing certificate** is less serious: make a new one (same recipe, any machine with .NET:
`CertificateRequest`, RSA 3072, key usage digital signature, EKU 1.3.6.1.5.5.7.3.3), replace both secrets, release.
Helper and app are replaced together by each install, so the new helper pins the new key.

## Verified, and not

Verified on the Mac: the solution builds and its tests pass (including `UpdateServiceTests`); the app type-checks; the
workflows pass `actionlint`. Only a Windows runner can verify the rest: the first `v*` tag (or a manual run of the
release workflow) is the first full run of the installer, the signing and the smoke test, and the `integration-release`
job is the first run of the self-signed checks against real Authenticode signatures.
