# Presentation layer: view-models and binding notes

`src/Spruce.Presentation` is plain `net10.0` (no WinUI types) and uses CommunityToolkit.Mvvm 8.4 source generators
(`[ObservableProperty]` on **partial properties**, `[RelayCommand]`). Generated command names are the method name minus
`Async` plus `Command`: `ScanAsync()` → `ScanCommand` (an `IAsyncRelayCommand`). Every property raises
`PropertyChanged`; collections are `ObservableCollection<T>`. Tests: `src/Spruce.Presentation.Tests` (xunit).

It has no project references. The Windows lane implements the service interfaces in `Services/Services.cs` over
Spruce.Core + the helper; `Demo/DemoServices.Create()` implements all of them with fake data for `--demo`.

## Composition (App.xaml.cs)

```csharp
var services = demo
    ? DemoServices.Create(new DemoTiming(1.0), new SystemClock(), new JsonFileSettingsStore(settingsPath), xaudioSound)
    : new SpruceServices(/* real implementations */);
var shell = new ShellViewModel(services, isDemo: demo);
await shell.InitializeAsync();            // activates Smart Care, loads recommendations
shell.SystemReduceMotion = !new UISettings().AnimationsEnabled;   // and on UISettings change
// daily timer + on resume: shell.RefreshClock();  (re-evaluates the Dec 1..Jan 6 window)
```

Threading: create view-models on the UI thread. Progress goes through `UiProgress<T>`, which captures the UI
`SynchronizationContext` at construction and posts back to it, so service implementations may report progress from
any thread. Services must not touch view-models directly.

Sound: `ISoundService.IsEnabled` and `.HolidayLayer` are kept in step by the shell (Sound switch, holiday state).
View-models call `Play(...)` unconditionally; the implementation must no-op when `IsEnabled` is false and add the
sleigh-bell/celesta layer when `HolidayLayer` is true (DESIGN.md §6, §7.2). It should also stay silent while Windows
Focus is on; today it does not (see Quiet below: the notification-state API does not report Focus).

## VM map

```
ShellViewModel  (INavigation)
├─ Preferences : PreferencesViewModel        persisted settings, saved on every change
├─ Modules : ModuleItemViewModel[10]         sidebar rows, in order (ModuleCatalog.Sidebar = SidebarMain + SidebarBottom)
├─ CurrentModule : ModuleViewModelBase       the content area (created lazily, cached)
│    ├─ SmartCareViewModel        Flow, Recommendations
│    ├─ CleanupViewModel          Flow, Held (Undo cleanup)
│    ├─ ProtectionViewModel       Flow, Malware : MalwareViewModel, Privacy : PrivacyViewModel
│    ├─ PerformanceViewModel      Flow, Optimization, Maintenance, Presets
│    ├─ ApplicationsViewModel     Flow, Uninstaller, Updater, BuiltIn, Features
│    ├─ ClutterViewModel          Flow, TabReview : ReviewViewModel (per tab)
│    ├─ SpaceLensViewModel        (no Flow; its own page again, brief 2) drives, sunburst tree, breadcrumb
│    ├─ ToolsViewModel            (no Flow) the My Tools card grid and the open tool
│    ├─ TweaksViewModel           (own flow; opened from My Tools) groups, search, expert gate, pending changes
│    ├─ InstallerViewModel        (no Flow) the App Installer grid, selection, installs
│    └─ ActivityViewModel         (no Flow) My Activity: Recommendations, History, Held
├─ Settings : SettingsViewModel              Appearance (= the shell), Schedule, History (undo)
├─ Onboarding : OnboardingViewModel          first-run pages
├─ Tray : TrayViewModel                      tray flyout tiles
└─ Recommendations, RecommendationsCount
```

Module views: pick the view by `CurrentModule`'s type (DataTemplateSelector), or by `CurrentModule.Id`.
Every module has `Tabs` (`TabItem(Key, Label)`, key `""` = the landing flow), `SelectedTab` (bind the segmented
control) and `IsFlowTab`. `ShowSub(key)` is called by `INavigation.GoTo(module, sub)`.

## Shell: what drives which visual

| Property | Drives |
|---|---|
| `CurrentPalette` (`.Field` : `ModuleGradient`) | Full-window field: the owner's CSS gradient for the page (DESIGN.md §3). `Kind` Radial (`CenterX`/`CenterY` 0..1, radius `RadiusFor(w, h)` = farthest corner, like CSS `circle at`) or Linear (top → bottom); `Stops` (`GradientStopHex`: hex + offset); `Css` echoes the brief's string. Cross-fade 400 ms when it changes. `GradientFrom` / `GradientMid` / `GradientTo` remain as hex shortcuts |
| `ModuleItemViewModel.Palette` | Per-row colours if the sidebar shows module tints; holiday-aware |
| `ModuleItemViewModel.IsSelected` | White 13 % pill with a white 22 % rim and an inner glow behind the sidebar row. Follows `SidebarModuleId` |
| `ModuleItemViewModel.IsBottom` | The row is a bottom utility (My Tools, My Activity), under the gap |
| `SidebarModuleId` | The row lit for the page on screen: `ModuleCatalog.SidebarRowFor(SelectedModuleId)` (Tweaks → My Tools) |
| `IsTweaksOpen`, `BackToToolsCommand` | Tweaks is showing; its "‹ My Tools" pill goes back to My Tools |
| `ModuleItemViewModel.Group` | Group titles (Smart Care's group is `""`: no title) |
| `ModuleItemViewModel.Badge` | Small count at the row's right edge (0 = hidden). My Activity's is the recommendation count |
| `SelectModuleCommand(ModuleId)` | Sidebar click. Plays Tock. Every row opens its own page (Space Lens too) |
| `IsHoliday` | Holiday mode right now (`HolidayMode` + today). Use for copy/art switches |
| `ShowSnow` | Win2D snow layer (holiday && Snow switch && !reduce motion) |
| `ShowLights`, `LightsTwinkle` | String of lights on the window top; twinkle only when motion is allowed |
| `ShowSantaHat` | Hat on app icon, tray icon and Smart Care art |
| `EffectiveReduceMotion` | App switch OR Windows animations off: cross-fades only, no drift/springs/snow |
| `HolidayMode` (`Auto`/`On`/`Off`), `SnowEnabled`, `SoundEnabled`, `ReduceMotion`, `ExpertMode` | Two-way to Settings switches. Labels: `SettingsViewModel.HolidayModeLabel(m)` → Automatic / Always / Off |
| `ShowOnboarding` | First-run overlay (Onboarding VM) |
| `ShowHolidayGreeting`, `DismissHolidayGreetingCommand` | "Happy holidays from Clean My Windows" card: Auto mode, in season, once per season, after onboarding |
| `IsSettingsOpen`, `OpenSettingsCommand`, `CloseSettingsCommand` | Settings sheet (Open / Close sounds) |
| `Recommendations`, `OpenRecommendationCommand(r)` | Tip list (shown on My Activity); opens `r.Target` at tab `r.Sub` |
| `IsDemo` | Show the "Demo data" mark once in the window |

Palettes come from DESIGN.md §3: `ModulePalette.FromField(gradient)` derives all nine colours from the brief's gradient. The holiday palette equals the normal one (brief 2).

## ModuleFlowViewModel (`module.Flow`): the standard flow

`State : FlowState` = `Idle → Scanning → Results ⇄ Review → Running → Done`, plus `Error`.

| Property | Drives |
|---|---|
| `State` | Which layer is shown; use the booleans below for visibility |
| `IsLanding` (Idle, Scanning) | Big illustration + `Title` + `Sub` + round button |
| `ShowCards` (Results, Running) | Result card row (`Cards`) with `ResultTitle` / `ResultSub` above |
| `ShowReview` | Review pane (`Review`) replaces the cards |
| `ShowDone` | Check mark draws itself, `DoneTitle` ("Well done!" / "Merry and clean!"), `DoneSub`, `DoneStats` count-up |
| `ShowError` | `ErrorMessage` + "Try again" |
| `IsArtSmall` | Illustration shrinks 260 → 140 px and rises (spring 450 ms) |
| `ArtState` | `"idle"` / `"scanning"` / `"done"`: the Lottie segment to play |
| `PrimaryLabel`, `PrimaryCommand` | The one round button: Scan / Stop / Run label (Clean, Protect, Apply…) / Done / Try again |
| `IsBusy` | Breathing ring → progress ring |
| `Progress` (0..1) | Ring fill while Scanning; average card progress while Running |
| `Ticker` | Path ticker under the button (already middle-trimmed to 64 chars) |
| `Sub` | Landing sentence; Smart Care's ends "…ready for the holidays." in holiday mode |

Commands: `ScanCommand`, `StopCommand`, `RunCommand`, `BackCommand`, `DoneCommand`, `OpenReviewCommand(cardKey)`
(each card's "Review" link; pass `card.Key`), `PrimaryCommand`.

Semantics: Stop mid-scan → `Idle` (late results are ignored). Stop mid-run → `Results` (nothing further is run).
Back: Review → Results, Results → Idle, Error → Idle. Done → Idle. Run is disabled when the review has nothing
selected.

**Sounds, in order** (tested): Scan pressed → `Scan`; results → `Found`; open review / back / stop / done → `Tock`;
Run → `Sweep`; finished → `Done`; any failure → `Error`. While scanning, `Tick` at most 8 per second
(`PlayScanTicks = false` turns them off).

`ResultCardViewModel`: `Label`, `Sub`, `ValueText` + `UnitText` (big number and unit, e.g. "4.21" + "GB";
`ValueText` is the card's text such as "No threats" when it has no number), `HasRing` / `Ring` (small dial),
`HasReview` (show the link), `RunFraction` (count-down while running; `DisplayValue` already reflects it), `IsDone`
(small check). Card values follow the review selection.

Events: `ScanCompleted`, `RunCompleted` (the shell refreshes recommendations after any run).

### Configure Scan (brief 2)

- `ModuleCatalog.ScanParts(id)` lists a module's parts as `ScanPart(Key, Label)`; the keys are its result cards'
  keys (Smart Care: cleanup, protection, performance, applications, clutter; Cleanup: junk, browsers, recycle;
  Protection: threats, privacy; Performance: maintenance, startup; Applications: updater, uninstaller, builtin;
  My Clutter: large, duplicates, photos, downloads). Other modules have none.
- `ScanScope(Module, Excluded)`: `Everything(id)`, `IsEverything`, `Includes(key)`; equal by set. Saved per module in
  `AppSettings.ScanExclusions` (module name → excluded keys; removed when everything is on) through
  `PreferencesViewModel.ScanScopeFor(id)` / `SetScanScope(scope)`.
- On the flow: `CanConfigureScan` (more than one part), `Scope`, `IsConfigureOpen`, `ConfigureParts`
  (`ScanPartChoice`: `Key`, `Label`, `IsIncluded`, rebuilt from the saved scope on open), `OpenConfigureCommand`
  (Open sound), `SaveConfigureCommand` (needs at least one part ticked; Close sound), `CancelConfigureCommand`,
  `IncludeAllPartsCommand`.
- The scan honours it: a service that implements `IScopedScanService` is called with the scope and may skip the
  parts left out; any service's result is then cut to the scope (`ModuleFlowViewModel.Within`: cards by key,
  review categories by `CardKey`). If that leaves nothing, Run reports "nothing to do" without calling the service
  (an empty selection would otherwise run all of the scan's safe items).

### ActivityViewModel (My Activity)

`Title`, `Sub`; `Recommendations` / `HasRecommendations` (the shell's list) and `OpenRecommendationCommand(r)`;
`History` / `HasHistory` / `IsHistoryLoading` (the same entries and undo commands as `SettingsViewModel.History`);
`Held` / `HasHeld` (cleanups in the 7-day hold, newest first) and `PutBackCommand(held)`; `Message` (results and
failures, also the Settings view-model's); `RefreshCommand` / `RefreshAsync()` reads history and hold again (the
page calls it each time it is shown).

## ReviewViewModel (two-column "Review details")

| Property | Drives |
|---|---|
| `Categories` (left list), `SelectedCategory` | Category rows: `Name`, `SelectedBytesText`, `Note`, `IconKey`, tri-state box `IsChecked` |
| `VisibleItems` (right list) | Items of the selected category after `SearchText` and `Sort` (`Size` / `Name` / `Date`) |
| `ReviewItemViewModel` | `IsSelected` (round check), `Name`, `Detail`, `SizeText`, `DateText` ("3 days ago"), `Risk` / `IsExpert` (badge) |
| `AllChecked` | Header "select all" tri-state box |
| `FooterText`, `RunCommand` | Footer button: "Clean 4.21 GB" (or "Remove 3 items"); disabled with no selection |
| `BackCommand` | Back arrow |

Tri-state: `IsChecked` is `true` (all), `false` (none, or empty category) or `null` (some). Setting `true`/`false`
selects/clears every item of the category, including ones hidden by search; setting `null` means select all. Bind
the WinUI CheckBox with `IsThreeState="False"` and `IsChecked="{x:Bind IsChecked, Mode=TwoWay}"`, or use
`ToggleCommand` (mixed/none → all, all → none). Same for `AllChecked` / `ToggleAllCommand`.

## Module tools

- **Protection** — `Malware`: `StatusText`, `DefinitionsText`, `DefinitionsOld` (warn tint), `LastScanText`,
  `ScanKind` (Quick/Full), `ScanCommand`/`StopCommand`, `Progress`, `Ticker`, `ResultText`, `Threats`
  (`Selectable<Threat>`), `RemoveThreatsCommand`, `UpdateDefinitionsCommand`. `Privacy`: `Groups` (Expert items appear
  only in Expert mode), item `IsSelected` / `IsProtected` (check, disabled), `ApplyCommand`; when Expert items are
  picked the first Apply sets `NeedsExpertConfirm` (show the red sheet), the second applies; `CancelExpertConfirmCommand`.
- **Performance** — `Optimization`: `StartupItems` (`IsEnabled` switch writes through at once, reverts on failure;
  `ImpactText`), `StartupSummary`, `HeavyConsumers` + `QuitCommand(c)`, `RefreshConsumersCommand`.
  `Maintenance`: `Tasks` (`Selectable<MaintenanceTask>` with per-row `Progress`/`Status`), `RunCommand`,
  `RestartNeeded`. `Presets`: `SelectedPreset`, `ApplyCommand` (first press sets `IsConfirming`; second applies),
  `CancelConfirmCommand`.
- **Applications** — `OpenToolCommand(cardKey)` maps result cards to tabs (`updater`, `uninstaller`, `builtin`).
  `Uninstaller`: `VisibleApps`, `SearchText`, `Sort`, `SourceFilter`, `SelectedApp` → `Leftovers` (ticked),
  `LeftoverText`, `UninstallCommand`, `Progress`. `Updater`: `Updates` with per-row progress, `UpdateSelectedCommand`,
  `UpdateAllCommand`, `SummaryText`. `BuiltIn`: `Apps`, `RemoveSelectedCommand`, `ReinstallCommand(row)`.
  `Features`: `Features` (switch `IsEnabled`, `IsPending` dot), `PendingCount`, `ApplyCommand`, `DiscardCommand`,
  `RestartNeeded`.
- **App Installer** (`InstallerViewModel` / `InstallerPage`, no flow) — a searchable, categorised grid of winget apps
  (`Spruce.Client/Catalog/InstallCatalog.cs`); click a card to select it (`Toggle(id)`), presets (Essentials, Gaming,
  Tweaking, Developer) and Clear; "Install Selected (n)" installs one app after another with winget as the user. Each
  app shows Queued / Downloading n% / Installing / Installed / Already installed / Failed + reason / Cancelled
  (`InstallProgress.TryRead` on `RunProgress`). Cancel stops a download at once, and the queue after an app that is
  installing. Applications no longer has an Install tab.
- **My Clutter** — tabs `large`, `duplicates`, `photos`, `downloads`; `TabReview` is a `ReviewViewModel` whose footer
  "Remove" moves items to the Recycle Bin; `IsLoading` / `LoadProgress` while a tab scans. Similar-photo items carry
  `IconKey = "photo:<seed>"` for the procedural thumbnail.
- **Space Lens** (`GetModule(ModuleId.Lens)`, its own sidebar row) — `Drives`, `SelectedDrive`, `DriveUsageText`, `State` (`Idle`/`Scanning`/`Map`), `PrimaryLabel`,
  `ScanCommand`/`StopCommand`, `Progress`, `Ticker`. Sunburst: centre = `Current`; ring 1 = `Current.Children`,
  ring n = their children. Each `SpaceNodeViewModel` has `FractionOfParent` (sweep) and `StartInParent` (start), both
  0..1 of the parent's sweep, children largest first. Click a segment → `ZoomInCommand(node)`; click the centre →
  `ZoomOutCommand`; `Breadcrumb` + `NavigateToCommand(crumb)`; `Hovered` for the centre label. Ticking a node's
  `IsSelected` fills `SelectedItems` / `SelectedText`; `RemoveSelectedCommand` opens `IsConfirmingRemove` first, then
  moves to the Recycle Bin and shrinks the tree.
- **Tweaks** — `Groups` (`TweakGroupViewModel(Name, Items)`), `GroupNames` + `SelectedGroup` (left list, null = all),
  `SearchText`. Item: `IsOn` switch, `IsPending` (dot), `IsExpert` (red label + `Warning`), `IsModerate`, `CanChange`.
  Changes are pending until `ApplyCommand`; bar shows `PendingText` / `HasPending` with `DiscardCommand`.
  Expert gate: Expert items are hidden (`HiddenExpertCount` for a hint) and cannot change until Expert mode is on.
  `ToggleExpertModeCommand` opens `IsExpertConfirmOpen` (→ `ConfirmExpertModeCommand` / `CancelExpertModeCommand`);
  turning it off is immediate and drops pending Expert changes. Applying with any Expert change opens
  `IsApplyConfirmOpen` (→ `ConfirmApplyCommand` / `CancelApplyCommand`). After apply: `Message`, `RestartNeeded`;
  failed ids revert.

All tool VMs expose `Message` (show as a toast) and play Sweep → Done / Error.

## Settings, onboarding, tray

- **SettingsViewModel** — `Appearance` is the shell: bind switches to `Appearance.HolidayMode` etc.
  `HolidayModes` for the segmented control. `History` (`HistoryEntryViewModel`: `Title`, `Detail`, `ModuleName`,
  `WhenText`, `IsUndone`, `CanUndo`, `UndoCommand`), `HasHistory`, `Message`. `LoadAsync()` runs when the sheet opens
  and whenever the history changes. `ShowOnboardingAgainCommand`.
- **ScheduleSettingsViewModel** (`Settings.Schedule`, Settings › Scheduled care) — `Frequency` (`Off` / `Weekly` /
  `Monthly`, default Weekly), `Day` (default Sunday), `Hour` (0–23, default 19), `NotifyOnly` (default **on**),
  `OnBattery` (default off), `IsOn`, `NextRun`, `NextRunText` ("Next check: Sunday, December 13 at 7:00 PM. Clean My Windows will tell you the check is due and wait; …", the
  same sentence whatever `NotifyOnly` says, because nothing scans or cleans on its own until the scheduled task exists).
  Lists for the controls: `Frequencies`, `Days` (Monday first), `Hours` (8, 12, 17, 19, 21, plus a stored hour that
  isn't one of them); labels: `FrequencyLabel`, `DayLabel`, `HourLabel` ("7:00 PM"). Weekly = every `Day`; monthly =
  the first `Day` of each month (`NextAfter`). Saved at once through `PreferencesViewModel` (new `AppSettings`
  fields `Schedule*`; old settings files get the defaults), so it never overwrites the other preferences. Changing
  frequency, day or hour restarts the count from now. `CheckDue()` is the start-up check while there is no Windows
  scheduled task: true once per missed scheduled time since `ScheduleLastChecked` (the first check only starts the
  count; a clock that went back restarts it); show `DueTitle` / `DueMessage`. It never scans or cleans.
- **OnboardingViewModel** — `Pages`, `Index`, `Current` (`Title`, `Body`, `ArtKey`, `NextLabel`), `PageNumberText`,
  `NextCommand` (finishes on the last page), `BackCommand`, `SkipCommand`. Finishing sets `OnboardingSeen`.
- **TrayViewModel** — call `StartAsync()` when the flyout opens and `Stop()` when it closes. `Tiles` (2 × 2: CPU,
  Memory, Disk, Network) and `Battery` (`IsVisible` only with a battery). Each `MetricTileViewModel`: `ValueText`,
  `SubText`, `Fraction` (meter), `History` (≤ 60 samples, oldest first; sparkline), `SecondaryHistory` (network
  upload), `HistoryMax` (y-scale). `Notices` (Recycle Bin over 5 GB, disk over 90 % full, Defender off),
  `DefenderOk`, `FreeRamCommand` + `Message`, `SmartCareCommand` (opens the app on Smart Care and starts a scan),
  `OpenAppCommand`.

## Quiet

`Infrastructure.QuietCheck(queryState, millis, cacheMillis = 5000)` turns Windows' notification state
(`SHQueryUserNotificationState`, queried by the app) into "keep quiet": Busy, full-screen Direct3D, presentation
mode and first-run quiet time (`QUNS_QUIET_TIME`, the first hour after a user's first sign-in following a clean
install or upgrade) are quiet; everything else, or a failed query, is not. Asked at most every 5 seconds. This is
**not** Focus / Do not disturb, which `SHQueryUserNotificationState` does not report; muting for Focus is open and
needs another source, checked on Windows.

## Formatting

`Infrastructure.Format`: `Bytes` (decimal units like the mockup: "4.21 GB", "640 MB"), `BytesParts`, `Num`
("1,204"), `Percent`, `Speed`, `Ago` ("3 days ago"), `MiddleTrim`. All invariant culture for now; localisation later.
