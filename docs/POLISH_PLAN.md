# Polish plan: from working app to top-tier product (2026-12-07)

Sources:
- a pass over all 90 Windows CI screenshots (normal and holiday);
- a UI-code review of `Spruce.App` and `Spruce.Presentation`;
- an engine, helper and safety review of `Spruce.Core`, `Spruce.Helper`, `Spruce.Ipc`, `Spruce.Windows` and `Spruce.Client`.

Order: safety first, then what users see, then what pros expect, then shipping.

## Phase 0: safety (before it touches a real PC)

| # | Problem | Fix |
|---|---|---|
| 0.1 | Space Lens and My Clutter can send any listed folder to the Recycle Bin: AppData, Documents, Program Files. Nothing checks against protected folders. | One `UserDeleteGuard` used by every recycle path. It refuses drive roots, `Windows`, `Program Files*`, `ProgramData`, the `Users` root, profile roots, `AppData` and its three roots, every Known Folder root, OneDrive roots, and anything containing them. The UI greys out refused rows with the reason. Tests cover each refused path. |
| 0.2 | Recycling a big batch can silently push the user's older Recycle Bin items out. "moved" also counts files that failed. | Per volume, compare the batch total plus the bin's current use with the bin's maximum before starting, and warn or refuse. Count only the files that really moved. |
| 0.3 | The 7-day hold is purged only on the next system clean. Held bytes are reported as "freed". | Purge on helper start and on a daily timer. Report "frees on <date>" separately. Don't hold regenerable bulk such as WU downloads and memory dumps, or cap the hold size. |
| 0.4 | Whether a rule's files are held or deleted at once depends on the word "cache" in its id. Spotify downloads are deleted with no hold. | Add an explicit `hold` field to the junk schema, with a catalog test that every rule sets it. Hold the Spotify rule. |
| 0.5 | Emptying the Recycle Bin is guarded only by count and size. | Record the bin's `$I*` entries at scan time and refuse if any entry is new. |
| 0.6 | An unelevated admin's client can have the helper turn on Moderate machine-wide items (pausing updates, Defender samples) with no UAC prompt. | Require an elevated client for every change that isn't own-account-only. |
| 0.7 | Any signed-in user can make SYSTEM remove Defender threats in other users' profiles, and see their paths. | Threat removal is admin-only and elevated. For non-admins, filter threat paths to the caller's own profile. |
| 0.8 | A run cut short by a crash or power loss is never shown, and undo restores without checking. | Write a run-end record. Show interrupted runs with Undo. Restore a step with no result only if the target still holds its ON value. |
| 0.9 | Command steps run their undo script as SYSTEM even when Clean My Windows never ran them. | Undo only what the journal shows ran successfully. Otherwise show "set outside Clean My Windows" and ask. |
| 0.10 | Undoing a registry key deletion loses the key's owner and permissions. | Capture the security descriptor and restore it. |
| 0.11 | The removal confirmation shows 12 items and hides the rest. | Add an "…and N more (size)" line and a scrolling full list. |
| 0.12 | Disabled buttons look exactly like enabled ones. | Give the disabled brushes about 40% alpha in `Ui.Style`. |
| 0.13 | If the helper is missing, demo data looks real. | Add a permanent "Example data: the helper isn't running" strip with a Repair button. Clean and Run buttons become "Install helper". |

## Phase 1: what users see

1. **Text that never truncates.**
   - Result-card subtitles, tip chips and review-pane headings currently cut off ("User te…", "Mainte…", "of large and duplic…").
   - Fix: two-line wrap, shorter copy, and headings that take the full width.
2. **Header collisions.** In Applications review, the title runs into a six-tab segmented control. The review header should drop the tabs, or move them under the title, when space is short.
3. **Stray white bar under every review list.** Find out what draws it, and remove it or style it.
4. **Particles over titles.** Keep the drifting dots out of text areas; dots currently land on the "e" of Performance and other titles.
5. **Space Lens chart.** Tint the sunburst in the module's own palette, not default green, blue and red.
6. **Brand.**
   - The green Spruce tree is still the logo in About, the tray and the taskbar.
   - Design one Clean My Windows mark: our own 3D glyph in the house style, not MacPaw's. Use it everywhere, including the icon set and installer art.
7. **Tray menu.** Rebuild it in the CleanMyMac menu-bar style: module colours, live mini graphs that actually draw, quick actions, no clipped footer, Escape to close, and a theme-aware icon.
8. **Settings.** Use the app's glass and palette instead of a flat grey sheet. It must fit 1366×768 at 125%, and gets close-to-tray, start-with-Windows and Licences rows.
9. **Errors.** Plain sentences in an InfoBar that stays until dismissed, never raw exception text.
10. **Sheets.** Animate in and out, take focus, trap Tab, and give focus back on close.
11. **Window.** Remember size and position, recompute the minimum size when the DPI changes, and pause the snow while hidden.
12. **Tour coverage.**
    - Add Recommendations, the Tweaks done screen, the errors state and the helper-missing state.
    - Take real-data screenshots on the test PC (scan only, nothing cleaned).

## Phase 2: accessibility and keyboard

- Narrator semantics: checkboxes, selection, toggle buttons.
- Lists built on `ItemsView`, with arrow keys, Space, Ctrl+A and Ctrl+F.
- Focus moves on every flow state change.
- Live announcements for scan start, found and done.
- A high-contrast theme.
- Small text at a minimum of 0.72 opacity, with each palette checked for contrast.
- Search waits 150 ms after typing and rebuilds the list once.

## Phase 3: what a pro product has

- **Start with Windows** in the tray, and a real scheduled task for Scheduled care.
- **Windows App SDK notifications** with action buttons, instead of tray balloons.
- **Crash handling:**
  - catch all three exception sources;
  - a "Something went wrong" sheet with Copy details, Open log and Restart;
  - opt-in crash upload.
- **Diagnostics:** a rolling helper log at Information level, a trace id shared by the app and the helper, and an "Export diagnostics" option.
- **Localisation:** an `ILocalizer` in Presentation, plural rules, and the user's culture for numbers and dates.
- **Rename before 1.0:** the service, pipe and Company name become Clean My Windows (they are protocol constants, so it must happen now).
- **Version handshake:** the hello carries a catalog hash, so the app and the helper never disagree on catalog ids.

Status (2026-12-07): built and type-checked, unit-tested on the Mac, not yet run on Windows: start with Windows
(Run value, `--tray`), the per-user Scheduled care task (`--scheduled-care`, reminder only), Windows App SDK
notifications (Open / Scan now / Later, View update), the three exception sources and the crash window (Report = a
prefilled GitHub issue after consent; no crash service), the helper's rolling log, trace ids, Export diagnostics, the
catalog hash in the hello, and updates in Settings › About plus a daily check. Localisation and the rename are not
part of that work.

Localisation (2026-12-07): built and unit-tested on the Mac. `ILocalizer` in Presentation, with CLDR plurals and an
embedded English copy of the App's Strings.resw. Every view-model string is now a key, and numbers and dates use the
user's culture. Settings › General › Language sets PrimaryLanguageOverride. The catalogue overlay loader is built
(`catalog/i18n/<lang>.json`) but not wired in. See docs/APP.md §Localisation.
Spruce.Client and the demo text (2026-12-07): every user-facing sentence in Spruce.Client is now a key read through
`L` (389 keys): scan results and cards, review categories, progress tickers, run summaries and done-screen stats,
history titles and details, error and status sentences, maintenance tasks and presets, startup locations, leftover
kinds, file kinds, the Install catalogue's categories and descriptions, update-check and verification messages, and
the demo-mode notices. Counts use plural keys (the English-only `Format.Plural` is gone). The demo services' UI chrome
uses the same keys; demo sample data stays English. LocalizationTests checks the keys of both projects. Still English,
on purpose: log lines and exceptions never shown to users, ids, file names and registry paths, the helper's own
messages (it runs as SYSTEM and words them itself), sentences from Spruce.Core (guard refusals such as "a protected
folder") and the English verb-stripping of catalogue names (`Mapping.StripVerb`).

## Phase 4: shipping

*Built 2026-12-07 on the free path (owner: no paid signing): see docs/RELEASE.md. Self-signed certificate with the
helper pinning its key instead of Azure Trusted Signing; Inno Setup instead of MSIX/WiX; GitHub Releases + an
ECDSA-signed update check instead of Velopack. v0.2.0 went through the whole pipeline on 2026-12-08 (signed, installed,
upgraded, uninstalled on a runner). The nightly round trip of every Safe and Moderate toggle is
`.github/workflows/tweak-roundtrip.yml`.*

- **Release workflow** triggered by a tag:
  - the version comes from the tag;
  - the app and the helper are published together;
  - every executable is signed (Azure Trusted Signing; **needs the owner's account**);
  - a signed installer (MSIX or WiX) registers the helper service;
  - it is installed on a clean runner and the Release handshake is checked;
  - the uninstaller offers "undo all changes".
- **Auto-update:** Velopack or App Installer, with a signed manifest the helper verifies.
- **CI:**
  - run the Client tests;
  - add a Release-mode integration job with a throwaway signing root;
  - run a nightly VM job that applies and undoes every Safe and Moderate tweak and diffs the registry and services;
  - pin actions by SHA, and add Dependabot and the vulnerable-package check.

## Phase 5: engineering depth

- **Journal:** append-only writes, cached run index, retention.
- **Scan speed:**
  - cache the link probe for each folder;
  - pool the path buffers;
  - run the slow handlers (DISM) in parallel with the file rules.
- **Space Lens:**
  - count hard links once;
  - show allocation size, not logical size;
  - walk the top-level folders in parallel;
  - add an MFT reader through the helper.
  - Status: MFT reader done (2026-12-08): the helper's `lensVolume` op reads a local NTFS drive's `$MFT` read-only for an elevated app and sends the built tree back (any failure, non-NTFS drive or unelevated app walks the folders as before); on the CI runner it read 1.37 M records of C: in about 7 s and matches the walk exactly on a test tree (System32: same files apart from SYSTEM-only folders the walk can't open).
- **Duplicates:** compare bytes before offering removal, and collapse hard links.
- **Code structure:**
  - one `LandingStage` control shared by Space Lens and the module flow;
  - one shared native file-helpers class;
  - inject `IShellUi` instead of the static `App.*` locator.
  - Status: `LandingStage` and `IShellUi` are done (commit 2c7c6c0): Space Lens and the module flow share one landing control, pages, controls and the tray get `IShellUi` from `MainWindow`, and `App.*` is left only in Program, the crash handler and the tour; tour screenshots match the earlier set.
- **Docs:** fix the drift, starting with the Backdrop "drifting light".
