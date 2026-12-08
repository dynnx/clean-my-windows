# Clean My Windows — design (look, motion, sound, Christmas)

*Top priority in this project. The goal is that someone who knows CleanMyMac opens this app on Windows and feels right at home: same layout, same rhythm, same satisfying sounds. Every pixel of art and every sound is our own (see PLAN.md D1).*

The click-through mockup in `mockup/index.html` puts this whole document into practice. Open it in Chrome or Edge, click once to turn sound on, and press **Scan**.

---

## 1. The CleanMyMac experience we copy

The reference is CleanMyMac 2024, Smart Care landing, copied 1:1 in layout, proportions and type (art and words are our own). Each module screen works the same way:

1. **Full-window colour.** One continuous field runs behind the sidebar *and* the content (the sidebar has no panel of its own): the owner's per-tab gradient (§3, brief 2 of 2026-12-08), a radial light at 45% / 45% falling off to a deep tone in the corners (My Tools: a plain top-to-bottom fade). No stars (§3). Changing module cross-fades the field over 400 ms.
2. **One big picture, left of centre.** A large, glossy 3D illustration of the module's idea, centred at 25% of the content width. It tilts toward the mouse (up to 11–12°), its layers moving by different amounts, a sheen sliding across it, a small squash on press, a spring back to rest. A soft light in the module's glow colour sits behind it.
3. **Title, sentence and three feature rows** from 51% of the content width, left-aligned, in white. The title is just the module name, 40 px light. Each feature row has a small glossy 3D badge (rounded hexagon, or a shield for safety features) in the module's hue and its neighbours (±32°), and a short phrase ("Quick scan", "System tune-up", "Security check"). Under them, on modules whose scan has parts, a frosted **Configure Scan** pill.
4. **One round button** at the bottom centre: "Scan", 86 px, floating 68 px above the bottom edge (centre). A semi-transparent sphere in the module's colour, a crisp 1.5 px white 65% ring, a wide soft halo in the module's glow colour and a faint ring that breathes. There is no other button on the screen (Configure Scan aside).
5. **A scan you can watch.** While it scans, the picture animates, a ring fills around the button, and below it a ticker shows the file paths and item names as they go by. The button turns into **Stop**.
6. **Results as cards.** The picture shrinks and moves up, and a row of cards slides in, one per finding ("4.2 GB of junk", "No threats", "3 tasks to run"). Each has a big number and a "Review" link. The round button becomes **Run** (or **Clean**).
7. **The finish.** A short burst of progress, then a big check mark that draws itself, a "Well done!" headline with what was freed, and a pleasant chime. One extra "Undo history / Done" pair.
8. **A fixed sidebar on the left** (220 px, a 1 px white 8% divider): a rendered 3D icon and a name per page, no header, no group titles. Main tabs at the top, a clear gap, then the utilities My Tools and My Activity, and a subtle settings gear pinned bottom left. The selected row is a frosted pill with a soft inner glow, and its icon lights up in the module's tint. Sound (and snow in the holidays) are small round buttons in the title bar, left of the caption buttons.
9. **Sound on every meaningful step,** quiet and short, never on hover.

## 2. Window and layout

Numbers are the same in the App (`src/Spruce.App`) and the mockup (`mockup/app.css`); change both together.

| Part | Spec |
|---|---|
| Window | 1100 × 720 default, min 960 × 640. Content area 880 × 672 (right of the sidebar, under the title bar), 740 × 592 at the minimum |
| Title bar | 48 px, custom (WinUI `ExtendsContentIntoTitleBar`); Windows caption buttons on the right. Left of them: "Demo data" in 11.5 px medium at 42% white (demo only), then round tools 30 px, 8 apart, 10 px before the captions: white 10% fill, 1 px white 12% rim, 15 px glyph at 86% (50% when off). Snow (holiday only) and Sound; Settings moved to the sidebar's gear (brief 2). No app name or logo |
| Sidebar | Brief 2 (2026-12-08), `Shell/Sidebar.cs`. 220 px, padding 51 / 9 / 10 / 10 (top / right / bottom / left), 1 px white 8% divider on the right edge, no panel colour. Rows 40 px, 6 apart, radius 14, the selected pill the row's full width. Icon 26 px in a 40 px cell: the rendered 3D image `assets/art/sidebar/<key>.png` (white line glyph only if the file is missing), 100% on the selected row, 80% on the others. Label 14 px medium white. Selected: white 13% fill, 1 px white 22% rim, a soft inner glow (white 10% → 0 down the top, a white 7% light from the left) and, behind the icon, an ellipse of light in the module's Tile1 (62% → 26% → 0). Hover: white 5%. Order (`ModuleCatalog.SidebarMain`, Ctrl+1 … Ctrl+8): Smart Care, Cleanup, Protection, Performance, Applications, My Clutter, Space Lens, App Installer; flexible gap (the main rows scroll in a short window); `SidebarBottom` (Ctrl+9, Ctrl+0), 18 px below the gap: My Tools, My Activity (the recommendation count as a badge: 18 px tall, radius 9, white 16%, 11 px semibold); then the settings gear, 34 px, the rendered `settings.png` at 22 px and 78% (100% on hover), "Settings (Ctrl+,)" |
| Landing | Art A = min(52% W, 68% H) square, centred at 45% H and at max(25% W, A/2 + 4) across. Text column from max(53% W, the art's right edge + 4) to 32 px from the right edge, centred on the height above the button band (Wrap 112 + 12 px). Title 40 / 46 light, tracking −0.01 em. Sentence 15 / 21 at 78% white, max 340 px (two lines), 10 px below. Feature rows 30 px below, 16 apart: a 30 px 3D badge (`GridPageStyle.Badge`: rounded hexagon, or a shield for shield / lock / eye / check glyphs; hue = the module's, then +32°, −32°) and a 15 px semibold label, 14 px after it. Then the Configure Scan pill 26 px below (`Controls/ConfigureScan.cs`: 32 px tall, white 10% fill, 1 px white 18% rim, sliders glyph; beside it "Scans 3 of 5 parts" at 72% when not everything is on). Glow behind the art 620 × 520 × 1.05 × A / 347. The same sizes at the minimum window; only a content area under 700 × 560 steps down (title 34, sentence 14, rows 12 apart) |
| Scan button | 86 px circle (Core) in a 112 px wrap and a 260 px light box. Fill: radial Button1 78% → mix 64% → Button2 55%, a soft white sheen at the top; ring 1.5 px white 65%. Halo: a wide radial Button1 46% → 0 across the box (light 100% on the landing, 70% elsewhere). Progress track and arc 3.5 px on a 51 px radius; breathing ring 100 px (28% on the landing, 50% elsewhere). Label 16 px semibold white (14.5 while busy), sub label 10.5. On the landing it is full size, its centre 68 px above the bottom edge (`FlowLayout.ButtonCenterFromBottom`) |
| Columns (scan, results, done) | One centred column: art, title (regular weight) and sentence, cards, then the button's 156 px ring area and the ticker. Glow 620 × 520 (half behind the small results art). In a short window (content under 640 px, e.g. 960 × 640) the mockup lifts the art, title, cards and the rows under them by 40 px and sets the button 30 px lower at 90%; the App's FlowLayout gets the same effect by shrinking the art |
| Result cards | 200 × 150 (max 212), radius 18, white 12% fill, 1 px white 14% rim. Label row (icon + name) has the full width; the big number (30 px semibold, shrinks to fit) shares its line with a 38 px dial, which becomes a white check when that part is done. "Review details" link 13 px at 90% white |
| Module tabs | A segmented switch at the top right of the content, over the flow; tool tabs start 44 px down |
| Hosted pages | Space Lens is its own page again (brief 2: a sidebar row, its own landing and map). Tweaks is a card in My Tools with no sidebar row: `GoTo(Tweaks)` opens the Tweaks page with **My Tools** lit in the sidebar, the My Tools gradient, and a ghost pill "‹ My Tools" (32 px, 24 px from the left, 4 px down) on its landing |
| My Tools | Grid page, no landing. Header "My Tools" (26 px semibold) + one-line sentence at 78% white; a rounded pill search ("Search…", radius 999) top right. Cards in a responsive grid (3 columns at the default width, 2 when narrow), 14 px gaps: radius 16, white 5% fill, 1 px white 8% rim, padding 18. Each card: a 40 px badge top left (radius 12, the card's own tint, white line glyph; an optional "New" pill beside it), bold white title 15.5 px, a 2–3 line description at 72% white, and a white pill button bottom right with dark text (Open / Scan / Launch). The Tweaks card opens Tweaks |
| App Installer | Grid page, no landing. Header "App Installer" + sentence; a pill search top right; category chips under the header; app cards (the My Tools card recipe, monogram badge, never a third-party logo) in a 3-column grid. A click ticks a card (white check in a circle top right, white 12% fill, rim white 30%); presets and Clear sit under the chips; the bar along the bottom reads "Install Selected (n)" (white pill, dark text) and installs silently through winget, one app after another. While it runs the grid gives way to a list of each app's live status (Queued, Downloading n%, Installing, Installed, Already installed, Failed with a reason, Cancelled) with overall progress and Cancel |
| My Activity | Grid page, no landing, no scan (brief 2; `Pages/ActivityPage.cs`). The grid pages' header (bold white 32 px title, its sentence), then two columns of grid-page cards (14 px apart): the undo history on the left (Settings › Undo history's very rows and Undo buttons; empty and loading states), and on the right the recommendations (title, detail and a chevron; a click opens the module) over the cleanups still in the 7-day hold (up to three, newest first, each with a "Put back" pill). Read again each time the page is shown |
| Corners | 18 px cards, 999 px buttons, 12 px list rows |

## 3. Module colours (the owner's gradients, brief 2 of 2026-12-08)

Every page's field is the owner's CSS gradient, copied exactly (`ModuleGradient` and `ModulePalette.Field` in `src/Spruce.Presentation/Infrastructure/ModuleCatalog.cs`; `Controls/Backdrop.cs` draws it). Radial ones are CSS `circle at X Y`, so the radius is the distance from that centre to the **farthest corner** of the window (`ModuleGradient.RadiusFor`), recomputed on resize; WinUI's `RadialGradientBrush` gets that centre and radius in absolute pixels. My Tools' `180deg` is a plain top-to-bottom fade.

| Page | Gradient |
|---|---|
| Smart Care | `radial-gradient(circle at 45% 45%, #7B1FA2 0%, #3E126B 55%, #230A42 100%)` |
| Cleanup | `radial-gradient(circle at 45% 45%, #1E7E3E 0%, #0E4D23 55%, #072B13 100%)` |
| Protection | `radial-gradient(circle at 45% 45%, #8E1B5E 0%, #520D36 55%, #2E061E 100%)` |
| Performance | `radial-gradient(circle at 45% 45%, #A6430F 0%, #5E2206 55%, #361202 100%)` |
| Applications | `radial-gradient(circle at 45% 45%, #243B9E 0%, #13205E 55%, #0A1138 100%)` |
| My Clutter, Space Lens | `radial-gradient(circle at 45% 45%, #117575 0%, #084747 55%, #042929 100%)` |
| My Tools (and Tweaks, My Activity) | `linear-gradient(180deg, #241B35 0%, #191326 100%)` |
| App Installer | `radial-gradient(circle at 50% 20%, #1D357A 0%, #0F172A 100%)` |

My Activity and Tweaks are not in the brief: they wear the My Tools gradient (Tweaks opens from My Tools; My Activity sits beside it).

The other colours every page needs come from its gradient (`ModulePalette.FromField`), so nothing is picked by hand:

- **Top / Left / Deep** are the gradient's stops (first, middle, last; a two-stop gradient repeats its last); **Corner** is the middle and last mixed half and half.
- **Glow** (the light behind the art), **Button1 / Button2** (the Scan button's light and dark), **Tile1 / Tile2** (sidebar icon light, badges, sheets) take the first stop's hue at saturation at least 50% and HSL lightness 50% (Glow), 62% (Button1), 36% (Button2), 76% (Tile1) and 52% (Tile2). The dark gradients keep their colour that way: My Tools' near-black purple still gives a clear violet button.

**No stars.** The field used to carry a few tiny white stars. The brief's gradients are exact and say nothing of stars, and dots on top of them read as noise in screenshots against the reference, so `Backdrop` draws the gradient alone (the holiday snow is a separate layer, §7). In high contrast the field is the plain window colour.

Holiday versions are in §7.

## 4. Illustrations

- Style: a soft 3D clay look: rounded shapes, one key light from the top left, a soft inner shadow, a gentle gloss line. White and pastel bodies with one module colour accent.
- One per module: a **PC monitor with a little broom** (Smart Care), a **sparkling-clean sink plug / bubbles** (Cleanup), a **shield with a padlock** (Protection), a **speedometer** (Performance), a **stack of app tiles** (Applications), a **stack of folders** (My Clutter), a **magnifying glass over rings** (Space Lens), and a **slider panel** (Tweaks).
- Format: Lottie JSON made in After Effects + Bodymovin. Three states per illustration: idle (6 s loop drift), scanning (loop with more motion), done (one-shot).
- Make them in-house in Blender (clay render → PNG sequence) or commission them, about $150–300 each from an illustrator. **Never trace or reuse MacPaw art.**
- Do not use the Windows logo in any art (Microsoft trademark). Draw a generic monitor.

## 5. Motion

Use springs everywhere a thing moves in space and ease curves for fades.

| Moment | Motion |
|---|---|
| Change module | Gradient cross-fade 400 ms; illustration scales 0.92→1 + fades in, spring (damping 0.8, 350 ms); title fades up 8 px, 60 ms after |
| Idle | Illustration drifts ±6 px vertically, 6 s sine loop; scan button ring breathes (above) |
| Press Scan | Button squashes to 0.94 for 90 ms then springs back; ring snaps to a progress ring |
| Scanning | Progress ring fills clockwise; illustration plays "scanning" loop; path ticker under the button changes text every 40–80 ms (it shows real paths, trimmed in the middle) |
| Results | Illustration shrinks to 140 px and rises (spring 450 ms); cards slide up 24 px + fade, staggered 70 ms apart |
| Run | Each card's number counts down to 0 as its part finishes; the card gets a small check |
| Done | Check mark draws itself (stroke 500 ms), headline fades up, number counts up from 0 to the freed amount over 900 ms |
| Reduce motion (Windows setting on) | Cross-fades only; no drift, no springs, no snow |

## 6. Sound

Quiet, short, warm. Everything is mixed below −18 LUFS, and nothing plays on hover. A **Sound** switch in Settings is on by default. The app goes silent when Windows Focus is on.

| Event | Sound (all original) | Length |
|---|---|---|
| Change module | Soft muted "tock" (wood block, high-passed) | 60 ms |
| Press Scan | Rising airy whoosh (filtered noise sweep 400→3 kHz) under a soft low "thump" | 600 ms |
| While scanning | Very faint ticks, randomised pitch, max 8 per second | — |
| Scan finished | Two-note "ding-dong" on a bell/marimba blend (E5 → B5) | 700 ms |
| Run / Clean | A "sweep" (brushed noise, panned left→right) | 500 ms |
| All done | Rising major arpeggio on bells, C–E–G–C, with a soft shimmer tail | 1.4 s |
| Error | Two low soft notes, falling (G3 → D3) | 400 ms |

Implementation: XAudio2 with pre-loaded 48 kHz WAVs. The mockup synthesises the same sounds live with WebAudio so they can be judged before they're recorded.

## 7. The Christmas theme

**On by itself from 1 December to 6 January. Settings → Appearance → Holiday theme: Automatic / Always / Off.** It appears the first time the app opens in December with a short greeting card ("Happy holidays from Clean My Windows").

### 7.1 Looks

- **Snow over the whole window**, drawn with Win2D, as sparse as CleanMyMac's: a handful of small, faint dots in three layers (radius 0.5–1.7 px, 22–62% opacity) falling slowly at 10–38 px/s with a gentle sway. About 30 flakes at 1100 px width; fewer when on battery.
- **Snow settles** on the result cards (not on the Scan button or the sidebar pill): a soft white cap made of a few rounded bumps that builds up over about 60 seconds. On hover the cap slides off in a little puff.
- **Module colours stay the owner's gradients** (§3) in the holidays too (brief 2: they are the spec, so `ModuleCatalog`'s Holiday palette equals Normal). The snow, the lights, the hat and the copy carry the season. (The earlier spruce / cranberry holiday gradients were retired on 2026-12-08.)
- **A string of lights** runs along the top edge of the window: small round bulbs on a thin dark wire, alternating warm white, red, green and gold. They twinkle slowly (each bulb fades 70%→100% on its own random 2–5 s cycle). The bulbs are lit, not neon: no glow beyond 2 px.
- **Santa hat** on the app icon, the tray icon, and the Smart Care illustration (the monitor wears it).
- The **"All done" screen** gets a short burst of falling confetti in snowflake and star shapes, once, 1.5 s.
- **Copy** gets a light touch: "Well done!" becomes "Merry and clean!", and Scan's sentence ends "…ready for the holidays."

### 7.2 Sounds

The holiday sounds are layered *on top of* the normal ones. They don't replace them.

| Event | Added layer |
|---|---|
| Press Scan | A short shake of sleigh bells, panned centre |
| Scan finished | The ding-dong is played on a celesta/glockenspiel instead of the bell blend |
| All done | The arpeggio becomes a 4-bar original jingle (celesta + sleigh bells + soft pizzicato). Written in-house; **not** a copyrighted carol. Public-domain melodies (Jingle Bells, Deck the Halls) are allowed if we record them ourselves |
| Snow cap puff | Tiny soft "poof" (filtered noise, 120 ms) |

### 7.3 Off switches

- Holiday theme: Automatic / Always / Off
- Snow: on/off (separate, for people who like the colours but find the snow distracting)
- Sound: one switch for all sounds
- Windows "Reduce motion" (animation effects off) turns off the snow and the light twinkle automatically

## 8. Tray menu ("Menu")

A 360 px wide flyout above the taskbar using Mica. It has four live tiles in a 2 × 2 grid (CPU %, memory used/free, disk free, network up/down), battery if there is one, and a Smart Care button at the bottom. Holiday mode: the snow is painted in the flyout header only.

## 9. Things we deliberately do **not** copy

- MacPaw's illustrations, icons, sounds, fonts, logo or the "CleanMyMac" / "Moonlock" names
- Mac window chrome (traffic lights). This is a Windows app and keeps Windows caption buttons
- Fake "threats found" or scare numbers. Results are always real
