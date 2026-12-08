# Clean My Windows

A PC care app for Windows 10 and Windows 11. It finds junk files, checks Microsoft Defender, tidies startup, updates
apps and turns off settings you don't want, and it can undo every change it makes.

## What it does

| Module | What it covers |
|---|---|
| Smart Care | One scan across the modules below, one card of results for each, and a single Run for the safe items. Can run on a weekly or monthly schedule as a reminder. |
| Cleanup | Temp folders, Recycle Bin, Windows Update leftovers, crash dumps and logs, shader caches, browser caches (never cookies or passwords), app and game launcher caches. |
| Protection | Microsoft Defender status and scans, and privacy settings such as telemetry, activity history, advertising ID and Bing results in Start. |
| Performance | Startup items (Run keys, Startup folders, run-once entries, sign-in tasks), background apps, power plans, gaming and latency settings, and maintenance tasks such as flushing the DNS cache or optimising drives. |
| Applications | Uninstall apps and their leftovers, remove built-in Windows apps, and update apps through winget. |
| My Clutter | Large and old files, duplicates and similar photos in your own folders (removed files go to the Recycle Bin), and Space Lens, a map of what takes up space on a drive. |
| My Tools | A grid of tools: Tweaks (Windows settings grouped by area, with a settings file you can save and load on another PC), DNS, CPU parking, system repair, hosts file, restore point, and a few Expert-only tools in safer forms. |
| App Installer | Pick apps from a categorised list and install them silently through winget, with progress for each. |

Every change is recorded and can be undone. Files that Cleanup removes are held for 7 days before they are deleted for
good, so they can be put back. Risky settings stay hidden until you turn on Expert mode.

From 1 December to 6 January the app has a holiday look. You can turn it off in Settings.

The full list of items, with their source and risk level, is in [FEATURES.md](FEATURES.md).

## Download and install

1. Open the [latest release](https://github.com/dynnx/clean-my-windows/releases/latest).
2. Download the setup for your PC:
   * `CleanMyWindows-<version>-x64-setup.exe` for most PCs (Intel or AMD processors).
   * `CleanMyWindows-<version>-arm64-setup.exe` for PCs with an Arm processor, such as Snapdragon.

   Not sure? Open Settings > System > About and look at "System type".
3. Run the setup. It needs administrator rights.

Windows 10 version 1809 or later is required.

### "Unknown publisher"

The installers are signed with a self-signed certificate, not a paid one. Windows will show "Windows protected your
PC" (choose More info, then Run anyway) and the administrator prompt will say "Publisher: Unknown". This is expected.

To check that a download is the real one, compare its SHA-256 hash with the line for it in `SHA256SUMS.txt` from the
same release. In PowerShell:

```powershell
Get-FileHash .\CleanMyWindows-<version>-x64-setup.exe -Algorithm SHA256
```

The hash must match exactly. You can also look at the signature: `Get-AuthenticodeSignature` on the setup should show
the signer `CN=Clean My Windows` with certificate thumbprint `4BE4A7F18ECD31B4E1B3B58A012907DEF406EFA3`.

### Updates

The app checks GitHub for a new release at most once a day, and you can check by hand in Settings > About. Before an
update is installed, the download must match both the release's `SHA256SUMS.txt` and a signature made with the release
key built into the app. Anything else is deleted and never run.

## The helper service

The app itself runs as you, without administrator rights. Some changes need them: system-wide settings, Windows Update
leftovers, services and the like. Those go to a small Windows service, Clean My Windows Helper, that the installer sets
up.

The helper only accepts a fixed list of operations on items from the app's own catalog. It never takes a file path to
delete, a program to run or a script. It only talks to a signed Clean My Windows app running from the install folder.
The details are in [docs/HELPER.md](docs/HELPER.md).

If the helper isn't running, the app still works: it scans this PC and cleans your own files, and changes that need
administrator rights stay off until the helper is fixed. Running the installer again usually fixes it.

## Privacy

Clean My Windows doesn't send anything about you or your PC anywhere.

* The update check reads the public release list on GitHub, at most once a day.
* Applications uses winget, and Protection uses Microsoft Defender. Both reach their own servers when you use them.
* If the app crashes, it can open a prefilled GitHub issue in your browser. It shows you the text first, and nothing is
  sent unless you submit the issue yourself.

## Uninstall

Uninstall from Settings > Apps. The uninstaller asks whether to undo all changes Clean My Windows made, and what to do
with files it is still holding: put them back, or delete them now. It also removes the "start when I sign in" entry and
the Scheduled care task.

Silent uninstall: `unins000.exe /VERYSILENT [/UNDOALL] [/HOLDS=restore|purge|keep]`.

## Building from source

You need the .NET 10 SDK. The app is a WinUI 3 app and builds on Windows; the view-models, services and tests also
build and run on macOS.

```sh
dotnet test src/Spruce.slnx                           # tests, Windows or macOS
dotnet build src/Spruce.Windows.slnx -p:Platform=x64   # the Windows app and helper
```

Code names are `Spruce.*` (projects and namespaces); the product name is Clean My Windows.

| Document | |
|---|---|
| [docs/APP.md](docs/APP.md) | The WinUI app: building, running, structure |
| [docs/HELPER.md](docs/HELPER.md) | The helper service: protocol and security model |
| [docs/RELEASE.md](docs/RELEASE.md) | Releases, installer, signing and updates |
| [docs/TESTING.md](docs/TESTING.md) | Test suites and what they cover |
| [docs/CATALOG.md](docs/CATALOG.md) | The catalog of cleanup items and tweaks |
| [PLAN.md](PLAN.md) | Decisions, architecture and safety rules |
| [FEATURES.md](FEATURES.md) | Every module and item, with source and risk |

## Credits and licences

* [vukilis/Windows11-Optimizer-Debloater](https://github.com/vukilis/Windows11-Optimizer-Debloater): its configuration
  data (MIT licence) is reused, with credit. The original files and their licence are kept in
  [references/windows11-optimizer-debloater/](references/windows11-optimizer-debloater/).
* [memstechtips/Winhance](https://github.com/memstechtips/Winhance) was studied for ideas only. No code or data from it
  is included; it is under the PolyForm Shield licence.
