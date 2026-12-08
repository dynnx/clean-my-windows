# The Clean My Windows catalogue

Everything Clean My Windows can change or clean is data, not code. The engine (`src/Spruce.Core/Engine`) only knows six kinds of
step; the catalogue says which steps make up each tweak. Schema: `src/Spruce.Core/Catalog/CatalogModel.cs`, loader:
`CatalogLoader.cs`. Tests: `src/Spruce.Catalog.Tests` (run `dotnet test src/Spruce.Catalog.Tests`).

```
catalog/
  tweaks/*.json     each file = JSON array of tweaks   (loaded)
  junk/*.json       each file = JSON array of junk rules (loaded)
  shortcuts.json    links to Windows tools              (NOT loaded as tweaks)
```

Files are split by topic only to keep them readable. The `module` and `group` fields, not the file name, decide where an
item shows up in the app.

| File | Module · group |
|---|---|
| `privacy.json` | Protection · Privacy, Copilot and AI |
| `security.json` | Protection · Security (UAC, Core Isolation, BitLocker: Expert) |
| `browsers.json` | Protection · Browsers (Edge, Brave, Chrome, Firefox policies) |
| `performance.json`, `power.json`, `services.json`, `gaming.json`, `network.json`, `maintenance.json` | Performance |
| `storage.json` | Cleanup · Storage |
| `apps.json`, `apps-builtin.json`, `features.json` | Applications |
| `taskbar.json`, `start.json`, `explorer.json`, `context-menu.json`, `system.json`, `notifications.json`, `sound.json`, `updates.json`, `theme.json`, `region.json` | Tweaks |

## JSON conventions

- Property names are camelCase. Enums are camelCase strings: `"hklm"`, `"hkcu"`, `"dWord"`, `"qWord"`, `"string"`,
  `"expandString"`, `"multiString"`, `"binary"`, `"automaticDelayed"`, `"signOut"`, `"protection"`.
- Comments and trailing commas are accepted by the loader but not used.
- Ids are dotted lowercase with hyphens inside a segment: `privacy.telemetry`, `apps.remove.microsoft-bingnews`,
  `junk.edge-cache`. Ids are unique across tweaks and junk rules and never change once shipped (the undo journal and
  `.spruce` profiles refer to them).

## Tweaks

```json
{
  "id": "explorer.show-extensions",
  "module": "tweaks",
  "group": "Explorer",
  "name": "Show file extensions",
  "description": "Shows endings such as .exe and .pdf on file names.",
  "risk": "safe",
  "kind": "toggle",
  "restart": "explorer",
  "needsAdmin": false,
  "source": { "repo": "vukilis", "id": "ToggleExt" },
  "steps": [
    { "type": "registry", "hive": "hkcu", "path": "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced",
      "name": "HideFileExt", "valueKind": "dWord", "value": 0, "offValue": 1 }
  ]
}
```

| Field | Rule |
|---|---|
| `name` | Sentence case. Says what turning it **on** does ("Turn off telemetry", "Show file extensions"). |
| `description` | One or two plain sentences ending in a full stop. Says the side effect if there is one. |
| `risk` | `safe` (presets, Smart Care), `moderate` (opt-in), `expert` (hidden until Expert mode, red warning). |
| `warning` | **Required** when `risk` is `expert`. Optional otherwise (e.g. `power.s3-sleep`). |
| `kind` | `toggle`: has a state the engine can read from its steps. `action`: a one-off job (flush DNS, SFC). |
| `restart` | `none` (default), `explorer`, `signOut`, `reboot`. |
| `needsAdmin` | Default `true`. Set `false` only when every step is HKCU, a per-user app or a per-user command. |
| `os` | `{ "minBuild": 22000 }` for Windows 11 only, `{ "maxBuild": 19045 }` for Windows 10 only, `"laptopOnly": true`. Builds: 19045 = Win10 22H2, 22000 = Win11 21H2, 22621/22631 = 22H2/23H2, 26100 = 24H2/25H2. |
| `source` | `{ "repo": "vukilis", "id": "<original id>" }` for items converted from Windows11-Optimizer-Debloater (MIT), `{ "repo": "spruce" }` for our own. **Never** `winhance`. |
| `presets` | Any of `gentle`, `balanced`, `thorough`. Never on Expert items. Every gentle item is also balanced, every balanced item also thorough. |

### Step types

The `type` property picks the step.

**registry**: sets one value when ON.

```json
{ "type": "registry", "hive": "hklm", "path": "SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection",
  "name": "AllowTelemetry", "valueKind": "dWord", "value": 0, "offDelete": true }
```

- `path` has no hive prefix (`HKLM:\`, `HKEY_LOCAL_MACHINE\`), no leading or trailing backslash, no forward slashes.
- `name: ""` is the key's default value.
- Turning OFF: `offValue` is written if present; `offDelete: true` deletes the value; otherwise the journal restores
  what was there before. Policies always use `offDelete` (Windows' default for a policy is "not set").
- Values: DWord = a JSON number that fits `uint` (0…4294967295); String = JSON string; Binary = array of byte numbers
  (`"value": [144, 18, 3, 128, 16, 0, 0, 0]`); MultiString = array of strings.

**registryKey**: makes a key exist (`present: true`) or not (`present: false`).

```json
{ "type": "registryKey", "hive": "hkcu",
  "path": "Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\\InprocServer32",
  "present": true, "defaultValue": "" }
```

With `present: true`, `defaultValue` is written as the key's default value. With `present: false`, `defaultValue` is
the default value the key gets back if it has to be recreated without a journal entry (e.g. Home's
`CLSID_MSGraphHomeFolder`).

**service**: `{ "type": "service", "name": "DiagTrack", "startup": "disabled", "stopNow": true }`. Missing services are
skipped. Undo restores the recorded startup type.

**scheduledTask**: `{ "type": "scheduledTask", "path": "\\Microsoft\\Windows\\Autochk\\Proxy", "enabled": false }`.
Paths are absolute (start with `\Microsoft\Windows\`). Missing tasks are skipped.

**appx**: `{ "type": "appx", "package": "Microsoft.BingNews" }` removes a Store app for the user (not deprovisioned).
Undo reinstalls it from the Store. The Store, App Installer, Store purchase app and Windows Security are never listed.

**command**: last resort, only when no declarative step can express the change.

```json
{ "type": "command", "file": "%SystemRoot%\\System32\\powercfg.exe",
  "args": ["/hibernate", "off"], "undoArgs": ["/hibernate", "on"] }
```

- `file` must be one of: `powercfg.exe`, `sc.exe`, `schtasks.exe`, `dism.exe`, `sfc.exe`, `ipconfig.exe`, `netsh.exe`,
  `bcdedit.exe`, `fsutil.exe`, `winget.exe`, `defrag.exe`, `chkdsk.exe`, `powershell.exe`. System tools are written with
  their full `%SystemRoot%\System32\` path (no PATH lookup in the elevated helper); `winget.exe` is bare because it is an
  app execution alias.
- `powershell.exe` args are always exactly
  `["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "<one short fixed script>"]`, same shape
  for `undoArgs` and `detectArgs`. Scripts are at most 700 characters, never download anything, never use
  `Invoke-Expression`.
- Every command in a `toggle` has `undoArgs`. Actions may omit them (the engine then insists on a restore point).
- `detectArgs` (optional) runs the same file and must not change anything. Exit code 0 means "on", 1 "off", 3 "not on
  this PC" (the step is skipped, like a service that isn't installed: an optional feature the edition lacks, a PC that
  can't hibernate); anything else means "can't tell".
- Any non-zero exit code is a failure. `timeoutSeconds` defaults to 120; long jobs (SFC, DISM, defrag) set more.

### Presets

`gentle`, `balanced` and `thorough` are vukilis's `fastPresetButton`, `megaPresetButton` and `ultraPresetButton`
(`references/windows11-optimizer-debloater/preset.json`) minus every Expert item. A vukilis item that was split into
several Clean My Windows tweaks passes its presets on to the privacy parts (e.g. `DblTelemetry` → `privacy.telemetry`,
`privacy.error-reporting`, `privacy.suggested-content`…) but not to cosmetic or security-lowering parts
(`privacy.defender-samples`, `explorer.file-copy-details`, the Windows 10 taskbar items). Clean My Windows's own tweaks are in no
preset. Removed from presets as Expert: `DblDisableUAC`, `DblIPv6`.

Cleanup items in the vukilis presets (`DblDeleteTempFiles`, `DblRecycleBin`, `DblDiskCleanup`) are junk rules here,
because Smart Care runs Cleanup anyway.

## Junk rules

```json
{
  "id": "junk.chrome-cache",
  "name": "Google Chrome cache",
  "group": "Browser caches",
  "description": "Cached web pages, scripts and images for every Google Chrome profile. Cookies, history, passwords and sign-ins are not touched.",
  "risk": "safe",
  "paths": [
    "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Cache",
    "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Code Cache",
    "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\GPUCache",
    "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Service Worker\\CacheStorage"
  ],
  "closesApp": true,
  "appProcess": "chrome",
  "hold": false,
  "source": { "repo": "spruce" }
}
```

| Field | Rule |
|---|---|
| `group` | `System junk`, `Logs & crash reports`, `Browser caches`, `App caches`. |
| `handler` | `files` (default) walks `paths`; `recycleBin`, `componentStore` (DISM StartComponentCleanup), `deliveryOptimization` and `windowsOld` are special cleaners (their `paths`, if any, are for sizing). |
| `paths` | Start with `%SystemRoot%`, `%SystemDrive%`, `%ProgramData%`, `%LOCALAPPDATA%`, `%APPDATA%`, `%TEMP%` or `%USERPROFILE%`. `*` matches one folder level (one browser profile). A path that is a bare root (e.g. `%SystemRoot%`) must use a narrow `pattern` (`MEMORY.DMP`) and `"recursive": false`. |
| `pattern` | File name pattern, default `*`. |
| `minAgeHours` | Files changed more recently are kept. At least 24 for every Temp folder; 168 for update downloads and servicing logs. |
| `needsAdmin` | `true` for anything under `%SystemRoot%` or `%ProgramData%`. |
| `closesApp` / `appProcess` | Browser and app caches: skipped while the process is running. |
| `defaultSelected` | Default `true`. Every `moderate` rule (Windows.old, app caches, dev caches) is `false`. |
| `hold` | **Required on every rule.** `true`: cleaned files move to the 7-day hold (PLAN.md §5 rule 2) and the user can put them back; `false`: deleted at once. Only `files` rules may be `true` (the other handlers hand the job to Windows). Hold logs, crash reports, temp folders and anything a person may want back (`junk.spotify-cache`: some Spotify versions keep downloaded songs there). Don't hold caches that rebuild themselves, or regenerable bulk that would fill `%ProgramData%` for a week: `junk.memory-dump` (Windows writes a new one at the next crash) and `junk.windows-update-downloads` (Windows downloads again what it needs). The id or group never decides it. |

Hard rules, checked by the tests:

- Browser rules list **only** cache folders: `Cache`, `Code Cache`, `GPUCache`, `Service Worker\CacheStorage`
  (Chromium) and `cache2` (Firefox). Never cookies, history, `Login Data`, `Web Data`, Local Storage, IndexedDB,
  sessions, bookmarks or preferences.
- No rule touches Documents, Desktop, Pictures, OneDrive or Prefetch.
- Every rule sets `hold` (`true` or `false`), only `files` rules are held, `junk.spotify-cache` is held, and
  `junk.memory-dump` and `junk.windows-update-downloads` are not.

## shortcuts.json

A plain array, not loaded by `CatalogLoader`: `{ "id", "name", "description", "command", "args", "source" }`.
`command` is a bare `.exe` name (`control.exe`, `mmc.exe`, `regedit.exe`…), launched as the user.

```json
{ "id": "shortcut.device-manager", "name": "Device Manager", "description": "Hardware and drivers.",
  "command": "mmc.exe", "args": ["devmgmt.msc"], "source": { "repo": "vukilis", "id": "PanelDeviceManager" } }
```

## What came from where

**Converted from vukilis** (MIT, © 2023 Vuk Lekić): all of `tweaks.json` except the items below, `feature.json`
(features as `dism.exe` steps with undo; the Enable/Disable pairs became one toggle each), `configuration.json`
fixes (network reset, sound restart, registry backup) and the `Panel*` buttons (→ `shortcuts.json`), and all 32 apps in
`msAppxDebloat.json` (→ `apps-builtin.json`, source id = vukilis's id, e.g. `MicrosoftBingNews`).

Where vukilis used scripts, Clean My Windows uses declarative steps when they do the same job: PowerShell 7 telemetry is the
`POWERSHELL_TELEMETRY_OPTOUT` machine environment value; svchost splitting is a fixed `SvcHostSplitThresholdInKB`;
Recall uses the documented `AllowRecallEnablement` policy (which also removes the component) instead of DISM; Home and
Gallery are `registryKey` deletions; the classic menu is a `registryKey`. Values vukilis wrote with the wrong type are
fixed (`MouseSpeed`, `MouseThreshold1/2`, `StickyKeys\Flags`, `InitialKeyboardIndicators` are REG_SZ). Grab-bag items were
split into single-purpose tweaks (`DblTelemetry` → 12 tweaks, `DblPower`'s Fast Startup stays with it).

**Left out on purpose**

| vukilis id | Why |
|---|---|
| `ActivateWindows` | Piracy (MAS) |
| `DblModernCursorDark`, `DblModernCursorLight` | Third-party art, licence unclear |
| `ShortcutApp` | Creates a shortcut to vukilis's own app |
| `DblSystemRestore`, `DblRestartPC` | Built into the engine (restore point before each run, restart prompt after) |
| `DblDeleteTempFiles`, `DblRecycleBin`, `DblDiskCleanup` | Junk rules, not tweaks |
| `DblAdobeNetworkBlock` | Downloads a hosts file from a third-party URL at run time |
| `DblPersonalize` | A bundle of personal preferences (accent colours, monitor timeouts); its useful parts are separate tweaks (lock screen, suggestions, transparency is left to Windows Settings) |
| `FeatureInstall` | A UI button, not a feature |
| `WingetConfig`, `FixesADB`, `VsCodeMenu`, `VsCodeMenuRemove` | Developer-machine setup, out of scope for v1 |

**Clean My Windows's own** (`"repo": "spruce"`): written from Microsoft's Group Policy / Policy CSP documentation and the values
the Settings app writes, covering the ground in `references/winhance/INVENTORY.md` for taskbar, Start, Explorer,
right-click menu, notifications, sound, Windows Update and privacy, plus the maintenance actions in FEATURES.md
(flush DNS, SFC, DISM RestoreHealth, icon cache, optimise drives, disk scan, Windows Update repair). No Winhance code,
text or values were used.

## Adding a tweak

1. Prefer a documented policy under `SOFTWARE\Policies\…` with `offDelete: true`.
2. Prefer `registry`/`service`/`scheduledTask`/`appx` over `command`.
3. Set `os` when the setting only exists on some builds.
4. Run `dotnet test src/Spruce.Catalog.Tests`. Then test apply → undo on a fresh VM snapshot (PLAN.md §5).
