# Spruce.App: the WinUI 3 app

`src/Spruce.App` is the window people use. It draws the screens from the prototype (`mockup/`, screenshots in
`mockup/screens/*.png`) on top of the view-models in `Spruce.Presentation` (see [PRESENTATION.md](PRESENTATION.md)).
It holds no cleaning logic of its own: every action goes through the view-models to `Spruce.Client`, which talks to
the helper.

## Project

| Setting | Value |
|---|---|
| Target | `net10.0-windows10.0.19041.0`, runs on Windows 10 1809 (17763) and later |
| Packaging | Unpackaged (`WindowsPackageType=None`), self-contained .NET and Windows App SDK |
| Platforms | x64 and ARM64 (`win-x64`, `win-arm64`); there is no AnyCPU build |
| Manifest | `app.manifest`: `asInvoker`, PerMonitorV2 DPI, long paths |
| Packages | Microsoft.WindowsAppSDK 1.8, Win2D 1.4, H.NotifyIcon.WinUI 2.4, Microsoft.Extensions.DependencyInjection |
| Assembly | `CleanMyWindows` (project and namespaces stay `Spruce.App`); data and logs in `%LocalAppData%\Clean My Windows` (`Spruce.Core.ProductNames.DataFolderName`) |
| Output | `CleanMyWindows.exe`, with `assets\art`, `assets\sounds`, `catalog\`, `Assets\*.ico` and `Strings\en-US\Strings.resw` next to it |

The app is **not** in `src/Spruce.slnx`, which must keep building on the Mac. `src/Spruce.Windows.slnx` has every
project plus the app.

### Why there is no XAML

All UI is built in C#. The XAML compiler only runs on Windows, and code-only UI lets the whole app be type-checked
on the Mac (below). What this means in practice:

- `App` implements `IXamlMetadataProvider` itself (it forwards to WinUI's `XamlControlsXamlMetaDataProvider`) and
  merges `XamlControlsResources` in `OnLaunched`. `DISABLE_XAML_GENERATED_MAIN` is set and `Program.Main` starts
  the app, installing the `DispatcherQueueSynchronizationContext` first.
- There are no `{x:Bind}` bindings. `Infrastructure/Binder` hooks `PropertyChanged` / `CollectionChanged` and
  applies changes on the UI thread; `Ui.TwoWay` covers text boxes and switches.
- Lists use `ItemsRepeater` with `Infrastructure/RowFactory` (an `IElementFactory` that builds and recycles rows
  in code), so long lists such as the review pane stay virtualized.
- Buttons are styled with WinUI's lightweight styling keys (`ButtonBackground`, `ButtonBackgroundPointerOver`, …).

## Structure

```
App.cs                 composition root: demo or real services, shell view-model, window, tray, holiday clock
Program.cs             entry point, single instance (AppInstance key "Spruce.Main")
Infrastructure/        Binder, RowFactory, Ui (fonts, colours, pills, cards, badges, tiles), Icons (line icons),
                       Motion (Composition animations), Loc (strings), MediaSoundService (sounds),
                       WindowsQuiet (full-screen / quiet-time state for the sounds)
Controls/              Backdrop (the owner's per-tab CSS gradient, DESIGN.md §3, cross-fade), ArtView, ScanButton,
                       ModuleFlowControl (landing → scanning → results → review → running → done),
                       ResultCardView, ReviewPane, ConfigureScan (the landing pill + sheet), Holiday (snow, confetti, lights, snow caps), small controls
Shell/                 MainWindow, Sidebar, SheetHost (modal sheets + confirmations), SettingsSheet,
                       OnboardingSheet (welcome + holiday greeting)
Pages/                 one page per module: Smart Care, Cleanup, Protection, Performance, Applications,
                       My Clutter, Space Lens (its own page, the Win2D sunburst), App Installer (grid), My Tools (grid;
                       its Tweaks card opens the Tweaks page, which has "‹ My Tools" on its landing), My Activity
                       (grid: undo history, recommendations, cleanups on hold)
Tray/                  TrayHost (notification-area icon + menu), TrayFlyout (live tiles window), AppNotifier (Windows
                       App SDK notifications with buttons), WindowsStartup (sign-in Run value), ScheduledCareTask
                       (the per-user Task Scheduler task)
Diagnostics/           CrashHandler + CrashWindow (the three exception sources, the "hit a problem" window),
                       DiagnosticsExporter (Settings › About › Export diagnostics), AppInfo (version, Windows build)
Tour/                  TourRunner (the --tour screenshot walk), TourCapture (RenderTargetBitmap + Win2D layers → PNG)
Strings/en-US/         Strings.resw (every visible string, the App's and the view-models'); check-strings.py
Assets/                Spruce.ico (the mark), tray icons (light/dark taskbar, holiday); tools/render-art.sh --brand rebuilds them
```

### Startup

0. Single instance (`Program.Main`, before the app starts): `AppInstance.FindOrRegisterForKey("Spruce.Main")`.
   A second launch calls `AllowSetForegroundWindow` for the running process, hands it the activation with
   `RedirectActivationToAsync` (waited for with `CoWaitForMultipleObjects`, at most 10 s) and exits, so there is
   never a second window or tray icon. The running Clean My Windows gets `AppInstance.Activated` and calls
   `App.HandleActivation`: a notification click runs its action; a launch whose command line has `--scheduled-care`
   (the Scheduled care task) only runs the reminder check; `--tray` (the sign-in entry) does nothing; any other launch
   calls `MainWindow.BringToFront` (shows the window from the tray, restores it, `SetForegroundWindow`). Before that,
   `Program.Main` gives the process its AppUserModelID `dynnx.CleanMyWindows` (the installer puts the same id on the
   Start-menu shortcut), so notifications, the taskbar button and the shortcut are one app. If the instancing
   API fails, the app starts normally and the error goes to `app.log`. `TrayHost.Create` is also a no-op the second
   time, so one process has one icon.
1. Command line (`LaunchOptions` in Spruce.Presentation): `--demo`, `--tour <outDir>`, `--holiday on|off|auto`.
   Read by `App` itself: `--tray` (start in the notification area, no window: the "Start Clean My Windows when I sign
   in" Run value) and `--scheduled-care` (the Scheduled care task: tray only, then the reminder). The first run (no
   onboarding yet) always opens the window.
   `--demo` (and the tour) registers `DemoServices`. Otherwise `services.AddSpruceClient(options)`, with or without a
   working helper (`HelperAvailability.DetectAsync`). Without one the app still shows this PC: scans, lists and tweak
   states are read in-process, and the user's own files are cleaned. A strip on every page says that changes needing
   administrator rights are off, and those changes open the helper sheet (`HelperNoticeViewModel.OfferHelper`, for any
   `HelperNeededException`). A helper that isn't installed or is stopped gets an `OfflineHelperConnection`, so reads
   don't wait for its pipe.
2. Sound (`MediaSoundService`), the settings store (`ClientOptions.SettingsPath`) and the clock are registered
   first, so demo and real mode share them.
3. `ShellViewModel` gets `SystemReduceMotion` from `UISettings.AnimationsEnabled` (and follows changes on 19041+).
4. The main window opens, then the tray icon. The holiday state is rechecked every 30 minutes and whenever the
   window is activated.
5. Scheduled care: a per-user Task Scheduler task "Clean My Windows Scheduled Care &lt;SID&gt;"
   (`ScheduledCareTaskDefinition` in Spruce.Presentation, written by `Tray/ScheduledCareTask` with schtasks.exe as
   the user, no elevation) starts `CleanMyWindows.exe --tray --scheduled-care` at the chosen time: weekly on the day,
   or the first such day of each month; missed runs start when the PC is next available; "Also run on battery" off
   means it doesn't start on battery; a run already in progress never blocks the next (Parallel: the second copy hands
   over and exits). The task is rewritten at each start and 1.5 s after the schedule changes, and removed when
   Scheduled care is off. The check itself is `TrayHost.CheckScheduleNow` → `Settings.Schedule.CheckDue()` (also run
   4 s after every start, for runs missed while the PC was off): a notification with **Open**, **Scan now** and
   **Later**. It never cleans: "Scan now" opens Smart Care and scans, and nothing is cleaned until the user reviews.
6. Start with Windows: after onboarding the setting turns on by default (once); `Tray/WindowsStartup` keeps
   `HKCU\…\Run\Clean My Windows = "…\CleanMyWindows.exe" --tray` in step. Turning the entry off in Task Manager ›
   Startup apps turns the setting off at the next start.
7. Notifications: `Tray/AppNotifier` registers with `AppNotificationManager` (name and `assets\art\brand\mark.png`)
   before reading the launch's activation, so a click that started the app is handled too. Clicks while running arrive
   through `NotificationInvoked`. Where Windows App SDK notifications aren't supported the tray's legacy balloon is
   the fallback (no buttons). Quit calls `Unregister` (a later click starts a new copy).
8. Updates: `IUpdateService` (`GitHubUpdateService.Create(options)`) is registered in both modes. Settings › About ›
   Updates: Check for updates → version and notes → Download and install (progress, Cancel) → the verified installer
   starts and the app quits. A quiet check runs 2 minutes after start, then hourly, reaching GitHub at most once a day;
   each new version is announced once with a notification (**View update**, **Later**).
9. Catalog check: `CatalogHash` of `catalog\` goes in the helper hello. If the helper loaded another catalog the hello
   is refused and the app shows "Clean My Windows needs repairing … Reinstall", with the helper's changes off.
10. Crashes (`Diagnostics/CrashHandler`): `Application.UnhandledException` keeps the app running only for
    known-recoverable errors (helper, file, network, cancellation, update verification, a program Windows wouldn't
    start) with a one-line error; anything else hides the window and opens "Clean My Windows hit a problem" (Copy
    details, Open log, Restart, Report, Quit). `TaskScheduler.UnobservedTaskException` is logged and observed.
    `AppDomain.UnhandledException` (the runtime ends the process) is logged and leaves `last-crash.txt`, shown at the
    next start. Report shows what it will include and asks first; then it opens a prefilled GitHub issue
    (version, Windows build, error type and message with paths, e-mail addresses, account and PC names removed). No
    crash service: nothing is sent unless the user submits that issue.
11. Logs: `%LocalAppData%\Clean My Windows\logs\app.log` (rolled to app.1.log at 5 MB). Helper errors carry the
    request's trace id, which the helper's own log and audit log show too. Settings › About › Export diagnostics saves
    a zip (app log, helper logs and audit log for administrators, versions, catalog hash) to Downloads and shows it in
    Explorer. Startup failures are also shown in a plain window.

### Window

- Custom title bar: content extends into a 48 px tall title bar; caption buttons are transparent with white glyphs.
- 1100 × 720 at 100 % (scaled by DPI, kept inside the work area), minimum 960 × 640, centred.
- Layers, back to front: gradient backdrop, sidebar (220 px, no panel of its own, a 1 px white 8% divider; DESIGN.md §2) and page,
  string of lights, snow, confetti, toasts, sheets.
- The string of lights hangs in the title bar between the sidebar's right edge and the caption buttons (right
  margin = `AppWindow.TitleBar.RightInset` + 8 px, 146 px until it is known), so it never runs under min / max /
  close or over the "Clean My Windows" wordmark and Demo chip (mockup/v1, DESIGN.md §7.1).
- Snow and confetti are hit-test invisible, not focusable and hidden from UI Automation: they paint over the
  sidebar header but never take a click or the title-bar drag.
- Pages are built the first time they are shown and then kept; switching modules slides the new page in.
- Closing the window hides it to the tray (a one-time notification says so). Tray menu → Quit exits.
- Sidebar (brief 2, `ModuleCatalog.SidebarMain` / `SidebarBottom`): Smart Care, Cleanup, Protection, Performance,
  Applications, My Clutter, Space Lens, App Installer; a gap; My Tools and My Activity (the recommendation count
  as its badge); the settings gear bottom left.
- Keyboard: Ctrl+1 … Ctrl+9 and Ctrl+0 pick the ten sidebar rows in that order (number pad too), Ctrl+, opens
  Settings, Esc closes the top sheet.
- Navigation: Space Lens is its own page again (`GoTo(Lens)`, `--page lens`). Tweaks has no sidebar row:
  `GoTo(Tweaks)` (the My Tools card, `--page tweaks`) shows the Tweaks page with My Tools lit and the My Tools
  gradient; its "‹ My Tools" pill runs `BackToToolsCommand`. The done screen's "Undo history" pill opens My Activity.
- Configure Scan: on Smart Care, Cleanup, Protection, Performance, Applications and My Clutter the landing has a
  frosted "Configure Scan" pill under the feature rows. Its sheet lists the scan's parts (`ModuleCatalog.ScanParts`,
  keyed like the result cards) as round check boxes; Save (at least one ticked) stores the parts left out in
  `AppSettings.ScanExclusions`, and the scan honours it (docs/PRESENTATION.md, Configure Scan).

### Motion, holiday and sound

- `Motion.Reduced` follows `ShellViewModel.EffectiveReduceMotion` (the app switch or Windows "Animation effects"
  off). When set, slides and springs become fades, nothing drifts or pulses, no confetti, no snow.
- Holiday look (`ShellViewModel.IsHoliday`): holiday palettes, Win2D snow (fewer flakes on battery), lights along the
  top, snow caps on the scan button and cards, confetti on the done screen, Santa hat on the icons.
- Sounds: a pool of `MediaPlayer`s, one per WAV in `assets\sounds`; holiday variants of scan / found / sweep / done
  replace the plain ones in the season. Ticks are throttled and slightly varied. The players are kept off the
  system media controls.
- Quiet: `MediaSoundService.IsQuiet` is wired to `WindowsQuiet` (`SHQueryUserNotificationState`, cached 5 s through
  `QuietCheck`). Busy (full-screen app), full-screen Direct3D, presentation mode and first-run quiet time
  (`QUNS_QUIET_TIME`: the first hour after a user's first sign-in following a clean install or upgrade) mute every
  sound, switch sounds included. **Focus / Do not disturb is not detected**: the API has no documented value for it,
  so with Focus on and no full-screen app the sounds still play. Muting for Focus needs another source, to be
  checked on a Windows machine.

## Screenshot tour

`CleanMyWindows.exe --tour <outDir> [--holiday on|off]` walks the whole app and saves a PNG of each screen, then exits.

- Implies `--demo`. Settings live in memory for the run (the user's `settings.json` is never read or written):
  onboarding and the holiday greeting count as seen, sound is off, the theme comes from `--holiday` (default
  Automatic). Windows "Animation effects" is ignored so snow, twinkle and confetti show even on a CI server. Demo
  delays run at 60 %. The tour never joins or redirects to a running Clean My Windows (no single-instance check).
- The window content is laid out at exactly 1100 × 720 (inside a Canvas, so a smaller screen such as the CI runner's
  1024 × 768 does not shrink it).
- Order (`TourPlan.Modules`): smart, cleanup, protection, performance, applications, clutter, lens, installer,
  tools, tweaks, activity. Flow modules have `landing`, `scanning` (mid-scan), `results`, `review` (the review pane;
  My Clutter's Large & old tab) and `done` for Smart Care and Cleanup. Space Lens has `landing`, `scanning`,
  `results` (the scanned sunburst) and `review` (two folders ticked, the remove confirmation open). My Tools has
  `landing` (the grid) and `tool` (the CPU core parking tool open, `ToolsViewModel.OpenTool("cpu-parker")`); App
  Installer has `landing` and `selected` (three apps ticked with `InstallerViewModel.Toggle`; nothing installs).
  Tweaks has five: `landing`, `scanning` (reading every setting), `results` (the recommended changes, one card per
  area), `review` (its own two-column review with the staged changes) and `done` (those changes applied to the demo
  data). My Activity has `landing` (the page after the demo runs above, so its history and hold are filled). Then
  the shell shots (`TourPlan.ShellShots`): `helper-missing`, the "Showing example data" strip the tour otherwise
  hides, and `configure-smart`, Smart Care's Configure Scan sheet (cancelled after the shot). Then Settings
  (`general`, `appearance`, `schedule`, `undo`, `about`), each onboarding page, and the tray flyout when the session
  can show it. 51 shots are required; the tray flyout is extra.
- Files: `<outDir>/<nn>-<module>-<state>.png`, e.g. `07-cleanup-scanning.png`, plus `tour.txt` (the list, any
  failures, the exit code). Each step and failure also goes to `%LocalAppData%\Clean My Windows\logs\app.log`.
- Capture: `RenderTargetBitmap` of the window's root element. The snow and confetti are Win2D swap chains, which
  `RenderTargetBitmap` cannot see, so `TourCapture` paints their current frame on top with Win2D before the PNG is
  encoded (`BitmapEncoder`). The backdrop keeps a plain XAML gradient under its Composition sprite so the module
  colour is in the shot even if hand-in visuals are not rendered. The tray flyout's Mica is replaced by a solid
  #202124. Popups are outside the root's tree: each is rendered on its own and painted at its place on a solid
  #2C2C30 plate.
- Waits are on view-model state (scan progress ≥ 35 %, `Results`, `Review`, `Done`, sheet open …) with 15 s / 60 s
  timeouts; short fixed pauses only let slide-ins and art loads finish.
- Exit code: 0 when every required shot was saved; 1 when any step threw or timed out (the tour carries on with the
  next area first); 3 when the whole tour overran 3.5 minutes.

```powershell
CleanMyWindows.exe --tour shots\normal --holiday off
CleanMyWindows.exe --tour shots\holiday --holiday on
```

`--holiday on|off|auto` also works without `--tour`: the theme is forced for that run and not saved, until the
user picks a mode in Settings.

## Build on Windows

Requires the .NET 10 SDK (no Visual Studio workload is needed for `dotnet build`).

```powershell
dotnet build src/Spruce.Windows.slnx -p:Platform=x64
dotnet run --project src/Spruce.App -p:Platform=x64 -- --demo        # demo data, no helper needed
dotnet publish src/Spruce.App -c Release -r win-x64 -p:Platform=x64 -o publish/win-x64
dotnet publish src/Spruce.App -c Release -r win-arm64 -p:Platform=ARM64 -o publish/win-arm64
```

CI (`.github/workflows/windows.yml`, on every push and on demand) runs the Core, Catalog, Ipc and Presentation
tests, builds the helper, publishes the app for win-x64, checks the publish folder, runs a 15-second `--demo`
start with a desktop screenshot (`shots/demo-start.png`), then the screenshot tour twice (`--holiday off` into
`shots/normal`, `--holiday on` into `shots/holiday`, 4 minutes each; the job fails on a non-zero exit or fewer
than 51 PNGs). `shots/` is uploaded as `Spruce-screenshots`, the publish folder as `Spruce-win-x64`.

## Localisation

One string file for everything: `src/Spruce.App/Strings/en-US/Strings.resw`.

- **App code** reads it with `Loc.T("Key")` / `Loc.F("Key", args)` (MRT Core, falling back to the copy next to the exe).
- **View-models** (`Spruce.Presentation`) read it through `ILocalizer`, usually as `L.T("Key")`, `L.T("Key", args)` and
  `L.Plural("Key", count, args)` (`Infrastructure/Localization.cs`).
  - The App sets `L.Current = new AppLocalizer()` at start-up (the same MRT Core lookup as `Loc`).
  - Tests and anything else get `ResourceLocalizer.English`: the same .resw, embedded into Spruce.Presentation at
    build time, so the two can't drift apart.
- **Plurals** use CLDR categories:
  - `L.Plural("Items", n)` reads `Items_one` / `Items_other` (and `Items_zero`, `_two`, `_few`, `_many` where a language
    has them; a missing form falls back to `_other`);
  - `{0}` is the count, formatted for the culture;
  - `PluralRules` holds the rules (English, French, Slavic, Arabic, East Asian; others use the English rule).
- **Numbers, sizes, dates and times** (`Format.Num`, `Bytes`, `Percent`, `Ago`, `Day`, `LongDay`, `Hour`) follow
  `CultureInfo.CurrentCulture` (the user's regional format); words come from the localizer. The test projects pin en-US.
- **Spruce.Client** and the demo services use the same `L` and keys (scan results, run summaries, history titles,
  errors). History titles are worded when the change is made and stored that way, so older entries keep their language.
- **Language** (Settings › General): System default or English, saved as `AppSettings.Language`. At the next start
  `AppLanguage.Apply` sets the Windows App SDK `PrimaryLanguageOverride` and the UI culture before any string is read.

### Adding a language

1. Copy `Strings/en-US/Strings.resw` to `Strings/<lang>/Strings.resw` and translate the values. Keep the keys and the
   `{n}` placeholders, add the plural forms the language needs (`_few`, `_many`…), and add its rule to `PluralRules`
   if it counts differently from English.
2. Include the new file in `Spruce.App.csproj` as PRIResource and Content (like en-US). Also make `Loc`'s fallback read
   `Strings\<lang>\` when the UI language matches.
3. Add the tag to `SettingsViewModel.Languages` and give it a label in `LanguageLabel`.
4. Catalogue text (`catalog/**/*.json` names and descriptions) stays English in the catalogue. A translation adds
   `catalog/i18n/<lang>.json`, keyed by entry id: `{ "<id>": { "name": "…", "description": "…" } }`.
   - Missing entries and fields keep the English text.
   - `CatalogOverlay.Load(catalogDir, culture)` (Spruce.Presentation) reads it, trying `pt-BR.json` and then `pt.json`.
   - Not wired in yet: the catalogue mapping in Spruce.Client asks `overlay.Name(id, english)` /
     `overlay.Description(id, english)` when it builds the view-model records.

Still English: text that Spruce.Client and `Presentation/Demo` build (scan result titles and cards, done stats, history
titles, service error sentences), the catalogue, and the helper's reasons.

## Check on the Mac

The C# compiles on macOS; only the Windows tools (`mt.exe` for the manifest merge, `makepri.exe` for the PRI)
cannot run. Turn those two steps off:

```sh
dotnet build src/Spruce.App -p:Platform=x64 -r win-x64 -p:WindowsAppSDKSelfContained=false -p:AppxGeneratePriEnabled=false
python3 src/Spruce.App/Strings/check-strings.py      # every Loc / L key (and plural form) has a string
dotnet build src/Spruce.slnx                          # the Mac solution still builds
```

## What is verified, what is not

Verified on the Mac (2026-12-07):

- The app type-checks for x64 and ARM64 with 0 warnings and 0 errors (warnings are errors in this repo).
- `src/Spruce.slnx` still builds; `src/Spruce.Windows.slnx` lists all 12 projects.
- `app.manifest`, `Strings.resw`, the project file and `Spruce.Windows.slnx` are well-formed XML; the workflow is
  valid YAML; 185 string keys used and defined.
- The build output contains `assets\art`, `assets\sounds`, `catalog\`, the icons and the strings.

Not verified (needs Windows):

- Nothing has run yet: layout, sizes, colours, motion, Win2D drawing, the tray, sounds and the manifest/PRI steps
  are untested until the first CI run or a Windows machine.
- `resources.pri` naming for unpackaged apps: `Loc` falls back to reading `Strings.resw` next to the exe if MRT
  Core finds no strings.
- `MediaPlayer.PlaybackRate` may not change pitch on every machine (tick variation is then speed only).
- `ArtView` with no state (onboarding pages, the holiday greeting, the Space Lens landing) falls back to the
  module's `-idle` picture; before 2026-12-07 it looked only for `<key>.png` / `<key>.svg`, which do not exist for
  modules, so the welcome sheet showed no illustration.
- SVG art drawn by `SvgImageSource` is flat (no filters/animation); shaded PNGs are used where they exist. Only
  idle-state PNGs are exported today, so scanning/done art falls back to idle PNG or flat SVG.

Known gaps:

- Scheduled care only ever reminds: "Only notify" off is stored but nothing cleans on its own (by design for now).
- Phase 3 (start with Windows, the scheduled task, notifications, the crash window, updates, Export diagnostics) is
  type-checked and unit-tested on the Mac; none of it has run on Windows yet. Unverified there: that
  `AppNotificationManager.Register(name, icon)` uses the process's explicit AppUserModelID (else Windows App SDK makes
  its own id and the toasts are still shown, but not grouped with the shortcut); that a redirected launch's
  `ILaunchActivatedEventArgs.Arguments` carries `--scheduled-care`; schtasks accepting the XML as a standard user.
- Uninstall removes the Run values and the tasks, but not Windows App SDK's own notification registration under the
  user's `HKCU\Software\Classes`.
- Single instance and the quiet check are type-checked only; the redirect and `SetForegroundWindow` need a Windows
  run to confirm.
- `assets\` is copied next to the app but not next to the helper.

## Tweaks settings file

The Tweaks review's footer has **Settings file**:

- **Save these settings to a file…** writes every switch as it is shown, staged changes included (`TweakProfile`,
  format `clean-my-windows-tweaks/1`).
- **Load settings from a file…** stages the file's settings that differ from this PC as pending changes, for review
  before Apply. Nothing changes on load. Expert settings stay out while Expert mode is off, and ids this version
  doesn't know are counted and skipped.

The files are picked with the Windows App SDK pickers (`Microsoft.Windows.Storage.Pickers`), which also work when Clean
My Windows runs as administrator. Reading is strict: the format line must match, ids are catalogue-shaped, the values
are true or false, and the file is at most 512 KB.
