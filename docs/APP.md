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
Controls/              Backdrop (animated gradient + drifting light + grain), ArtView, ScanButton,
                       ModuleFlowControl (landing → scanning → results → review → running → done),
                       ResultCardView, ReviewPane, Holiday (snow, confetti, lights, snow caps), small controls
Shell/                 MainWindow, Sidebar, SheetHost (modal sheets + confirmations), SettingsSheet,
                       OnboardingSheet (welcome + holiday greeting)
Pages/                 one page per module: Smart Care, Cleanup, Protection, Performance, Applications,
                       My Clutter, Space Lens (Win2D sunburst), Tweaks
Tray/                  TrayHost (notification-area icon + menu), TrayFlyout (live tiles window)
Tour/                  TourRunner (the --tour screenshot walk), TourCapture (RenderTargetBitmap + Win2D layers → PNG)
Strings/en-US/         Strings.resw (every visible string); check-strings.py
Assets/                Spruce.ico (the mark), tray icons (light/dark taskbar, holiday); tools/render-art.sh --brand rebuilds them
```

### Startup

0. Single instance (`Program.Main`, before the app starts): `AppInstance.FindOrRegisterForKey("Spruce.Main")`.
   A second launch calls `AllowSetForegroundWindow` for the running process, hands it the activation with
   `RedirectActivationToAsync` (waited for with `CoWaitForMultipleObjects`, at most 10 s) and exits, so there is
   never a second window or tray icon. The running Spruce gets `AppInstance.Activated` and calls
   `MainWindow.BringToFront` (shows the window from the tray, restores it, `SetForegroundWindow`). If the instancing
   API fails, the app starts normally and the error goes to `app.log`. `TrayHost.Create` is also a no-op the second
   time, so one process has one icon.
1. Command line (`LaunchOptions` in Spruce.Presentation): `--demo`, `--tour <outDir>`, `--holiday on|off|auto`.
   `--demo`, or no working helper (`HelperAvailability.DetectAsync`), registers
   `DemoServices` and shows the helper's banner text as a toast. Otherwise `services.AddSpruceClient(options)`.
2. Sound (`MediaSoundService`), the settings store (`ClientOptions.SettingsPath`) and the clock are registered
   first, so demo and real mode share them.
3. `ShellViewModel` gets `SystemReduceMotion` from `UISettings.AnimationsEnabled` (and follows changes on 19041+).
4. The main window opens, then the tray icon. The holiday state is rechecked every 30 minutes and whenever the
   window is activated.
5. Scheduled care: about 4 s after start-up `TrayHost.CheckScheduleSoon` asks
   `Settings.Schedule.CheckDue()` whether a scheduled time passed since the last check and, if so, shows a tray
   notification ("Scheduled care … Open Spruce to scan"). This start-up check never scans or cleans, even with
   "Only notify" off. **A real Windows scheduled task (running Smart Care at the chosen time, on battery or not,
   cleaning safe items when "Only notify" is off) is a later item**; until then the Settings page says so.
6. Startup failures are written to `%LocalAppData%\Clean My Windows\logs\app.log` and shown in a plain window.

### Window

- Custom title bar: content extends into a 48 px tall title bar; caption buttons are transparent with white glyphs.
- 1100 × 720 at 100 % (scaled by DPI, kept inside the work area), minimum 960 × 640, centred.
- Layers, back to front: gradient backdrop, sidebar (232 px, in-app acrylic tinted by the module colour) and page,
  string of lights, snow, confetti, toasts, sheets.
- The string of lights hangs in the title bar between the sidebar's right edge and the caption buttons (right
  margin = `AppWindow.TitleBar.RightInset` + 8 px, 146 px until it is known), so it never runs under min / max /
  close or over the "Spruce" wordmark and Demo chip (mockup/v1, DESIGN.md §7.1).
- Snow and confetti are hit-test invisible, not focusable and hidden from UI Automation: they paint over the
  sidebar header but never take a click or the title-bar drag.
- Pages are built the first time they are shown and then kept; switching modules slides the new page in.
- Closing the window hides it to the tray (a one-time notification says so). Tray menu → Quit exits.
- Keyboard: Ctrl+1 … Ctrl+8 pick a module, Ctrl+, opens Settings, Esc closes the top sheet.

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
  delays run at 60 %. The tour never joins or redirects to a running Spruce (no single-instance check).
- The window content is laid out at exactly 1100 × 720 (inside a Canvas, so a smaller screen such as the CI runner's
  1024 × 768 does not shrink it).
- Order (`TourPlan`): every module in sidebar order (smart, cleanup, protection, performance, applications,
  clutter, lens, tweaks) with `landing`, `scanning` (mid-scan), `results`, `review` (the review pane; My Clutter's
  Large & old tab; Space Lens's selection with the remove confirmation) and `done` for Smart Care and Cleanup.
  Tweaks has five: `landing`, `scanning` (reading every setting), `results` (the recommended changes, one card per
  area), `review` (its own two-column review with the staged changes) and `done` (those changes applied to the demo
  data). Then the shell shots (`TourPlan.ShellShots`): `recommendations-list`, the sidebar's Recommendations flyout
  painted over the window. Then Settings (`general`, `appearance`, `schedule`, `undo`, `about`), each onboarding
  page, and the tray flyout when the session can show it. 45 shots are required; the tray flyout is extra.
- Files: `<outDir>/<nn>-<module>-<state>.png`, e.g. `07-cleanup-scanning.png`, plus `tour.txt` (the list, any
  failures, the exit code). Each step and failure also goes to `%LocalAppData%\Clean My Windows\logs\app.log`.
- Capture: `RenderTargetBitmap` of the window's root element. The snow and confetti are Win2D swap chains, which
  `RenderTargetBitmap` cannot see, so `TourCapture` paints their current frame on top with Win2D before the PNG is
  encoded (`BitmapEncoder`). The backdrop keeps a plain XAML gradient under its Composition sprite so the module
  colour is in the shot even if hand-in visuals are not rendered. The tray flyout's Mica is replaced by a solid
  #202124. Popups (the Recommendations flyout) are outside the root's tree: each is rendered on its own and painted
  at its place on a solid #2C2C30 plate.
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
than 45 PNGs). `shots/` is uploaded as `Spruce-screenshots`, the publish folder as `Spruce-win-x64`.

## Check on the Mac

The C# compiles on macOS; only the Windows tools (`mt.exe` for the manifest merge, `makepri.exe` for the PRI)
cannot run. Turn those two steps off:

```sh
dotnet build src/Spruce.App -p:Platform=x64 -r win-x64 -p:WindowsAppSDKSelfContained=false -p:AppxGeneratePriEnabled=false
python3 src/Spruce.App/Strings/check-strings.py      # every Loc key has a string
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

- Sidebar group titles come from `ModuleCatalog` (Cleanup, Protection, Speed, …), not the prototype's Care / Tools.
- Scheduled care is saved and shown (Settings › Scheduled care), but there is no Windows scheduled task yet: the
  app only notifies at start-up about a missed run. "Also run on battery" and "Only notify" off are stored for that
  later task and do nothing today.
- Single instance and the quiet check are type-checked only; the redirect and `SetForegroundWindow` need a Windows
  run to confirm.
- `assets\` is copied next to the app but not next to the helper.
