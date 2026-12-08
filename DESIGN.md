# Clean My Windows — design (look, motion, sound, Christmas)

*Top priority in this project. The goal is that someone who knows CleanMyMac opens this app on Windows and feels right at home: same layout, same rhythm, same satisfying sounds. Every pixel of art and every sound is our own (see PLAN.md D1).*

The click-through mockup in `mockup/index.html` puts this whole document into practice. Open it in Chrome or Edge, click once to turn sound on, and press **Scan**.

---

## 1. The CleanMyMac experience we copy

The reference is CleanMyMac 2024, Smart Care landing, copied 1:1 in layout, proportions and type (art and words are our own). Each module screen works the same way:

1. **Full-window colour.** One continuous field runs behind the sidebar *and* the content (the sidebar has no panel of its own): bright and saturated at the top centre, a slightly bluer base down the left, a darker top-left corner, falling off fast to a very deep tone at the bottom right, plus a few tiny white stars. Every module uses the same structure in its own hue (§3). Changing module cross-fades the field over 400 ms.
2. **One big picture, left of centre.** A large, glossy 3D illustration of the module's idea, centred at 25% of the content width. It tilts toward the mouse (up to 11–12°), its layers moving by different amounts, a sheen sliding across it, a small squash on press, a spring back to rest. A soft light in the module's glow colour sits behind it.
3. **Title, sentence and three feature rows** from 51% of the content width, left-aligned, in white. The title is just the module name, in regular weight. Each feature row is a small lavender tile with a white line glyph and a short phrase ("Quick scan", "System tune-up", "Security check"). Nothing under them: no status line, no chips.
4. **One round button** at the bottom centre: "Scan", partly cut off by the bottom edge of the window. A solid module-colour sphere (dark centre, bright rim light, thin pale rim) with a soft warm-orange / cool-blue light around it and a faint ring that breathes. No gloss highlight. There is no other button on the screen.
5. **A scan you can watch.** While it scans, the picture animates, a ring fills around the button, and below it a ticker shows the file paths and item names as they go by. The button turns into **Stop**.
6. **Results as cards.** The picture shrinks and moves up, and a row of cards slides in, one per finding ("4.2 GB of junk", "No threats", "3 tasks to run"). Each has a big number and a "Review" link. The round button becomes **Run** (or **Clean**).
7. **The finish.** A short burst of progress, then a big check mark that draws itself, a "Well done!" headline with what was freed, and a pleasant chime. One extra "Undo history / Done" pair.
8. **A plain sidebar on the left:** a white icon and a name per module, no tiles, no header, no group titles. The selected row is a soft rounded pill. Recommendations sits at the bottom. Settings and sound are small round buttons in the title bar, left of the caption buttons.
9. **Sound on every meaningful step,** quiet and short, never on hover.

## 2. Window and layout

Numbers are the same in the App (`src/Spruce.App`) and the mockup (`mockup/app.css`); change both together.

| Part | Spec |
|---|---|
| Window | 1100 × 720 default, min 960 × 640. Content area 868 × 672 (right of the sidebar, under the title bar) |
| Title bar | 48 px, custom (WinUI `ExtendsContentIntoTitleBar`); Windows caption buttons on the right. Left of them: "Demo data" in 11.5 px medium at 42% white (demo only), then round tools 30 px, 8 apart, 10 px before the captions: white 10% fill, 1 px white 12% rim, 15 px glyph at 86% (50% when off). Snow (holiday only), Sound, Settings. No app name or logo |
| Sidebar | 232 px, padding 51 / 9 / 12 / 10 (top / right / bottom / left), shade #080018 at 4%, 1 px white 7% line on the right edge. Rows 50 px, 10 apart (60 px pitch), radius 16, padding 16 left / 6 right; the selected pill is the row's size. Icon 26 px, 15 px before the label: the rendered image `assets/art/sidebar/<key>.png` when present, else the white line glyph (stroke 1.7; `tools` is a toolbox, `installer` an arrow into a tray); full white on the selected row, 86% on the others. Label 15.5 px medium white. Selected (the 2026-12-08 brief): white 12% fill, 1 px white 18% rim. Hover: white 5%. Order (owner 2026-12-08, `ModuleCatalog.Sidebar`; Ctrl+1 … Ctrl+8): Smart Care, Cleanup, Protection, Performance, Applications, My Clutter, My Tools, App Installer; flexible gap; Recommendations (count as a badge: 18 px tall, radius 9, white 16%, 11 px semibold, 4 px after the word; this row has a 10 px icon gap and −0.02 em tracking so the word fits whole) |
| Landing | Art A = min(52% W, 68% H) square (451 px in the default window, 379 px at the minimum), centred at 45% H and at max(25% W, A/2 + 4) across. Text column from max(53% W, the art's right edge + 4) to 32 px from the right edge, centred on the height above the bottom 68 px. Title 46 / 52 regular, tracking −0.012 em. Sentence 17.5 / 24 at 72% white, max 350 px, 10 px below. Feature rows 40 px below on a 54 px pitch (30 px tall, 24 apart): tile 30 px, radius 9, Tile1 → Tile2 top to bottom, glyph 17 px stroke 2; label 16.5 px semibold, 20 px after the tile. Glow behind the art 620 × 520 × 1.05 × A / 347, centred on it. The same sizes at the minimum window |
| Scan button | 132 px circle: radial-gradient(118% 118% at 50% 68%, Button2 0–20%, mix 50%, Button1 84%), 1.5 px rim of Tile1 lifted 30% toward white (white on hover). Label 17 px semibold (16 while busy). Light around it (box inset −58 px): orange #FF8040 42% at (27%, 64%), blue #466EFF 46% at (74%, 34%), Button1 40% in the middle; opacity 0.8 on the landing, 0.55 elsewhere. Breathing ring 148 px, 1 px. On the landing the button is scaled to 128 px and centred 14 px above the bottom edge |
| Columns (scan, results, done) | One centred column: art, title (regular weight) and sentence, cards, then the button's 156 px ring area and the ticker. Glow 620 × 520 (half behind the small results art). In a short window (content under 640 px, e.g. 960 × 640) the mockup lifts the art, title, cards and the rows under them by 40 px and sets the button 30 px lower at 90%; the App's FlowLayout gets the same effect by shrinking the art |
| Result cards | 200 × 150 (max 212), radius 18, white 12% fill, 1 px white 14% rim. Label row (icon + name) has the full width; the big number (30 px semibold, shrinks to fit) shares its line with a 38 px dial, which becomes a white check when that part is done. "Review details" link 13 px at 90% white |
| Module tabs | A segmented switch at the top right of the content, over the flow; tool tabs start 44 px down. My Clutter's last tab is **Space Lens** (its landing runs under the switch like a flow, its map starts 44 px down) |
| Hosted pages | Space Lens is My Clutter's tab and Tweaks is a card in My Tools: neither has a sidebar row. `GoTo(Lens)` opens My Clutter on that tab; `GoTo(Tweaks)` opens the Tweaks page with **My Tools** lit in the sidebar, the Tools colours, and a ghost pill "‹ My Tools" (32 px, 24 px from the left, 4 px down: where "Start over" sits later) on its landing |
| My Tools | Grid page, no landing. Header "My Tools" (26 px semibold) + one-line sentence at 78% white; a rounded pill search ("Search…", radius 999) top right. Cards in a responsive grid (3 columns at the default width, 2 when narrow), 14 px gaps: radius 16, white 5% fill, 1 px white 8% rim, padding 18. Each card: a 40 px badge top left (radius 12, the card's own tint, white line glyph; an optional "New" pill beside it), bold white title 15.5 px, a 2–3 line description at 72% white, and a white pill button bottom right with dark text (Open / Scan / Launch). The Tweaks card opens Tweaks |
| App Installer | Grid page, no landing. Header "App Installer" + sentence; a pill search top right; category chips under the header; app cards (the My Tools card recipe, monogram badge, never a third-party logo) in a 3-column grid. A click ticks a card (white check in a circle top right, white 12% fill, rim white 30%); presets and Clear sit under the chips; the bar along the bottom reads "Install Selected (n)" (white pill, dark text) and installs silently through winget, one app after another. While it runs the grid gives way to a list of each app's live status (Queued, Downloading n%, Installing, Installed, Already installed, Failed with a reason, Cancelled) with overall progress and Cancel |
| Corners | 18 px cards, 999 px buttons, 12 px list rows |

## 3. Module colours (our own palette, same moods as CleanMyMac)

Every palette has nine colours (`ModulePalette` in `src/Spruce.Presentation/Infrastructure/ModuleCatalog.cs`, `PAL` in `mockup/core.js`; keep them equal). The Smart Care set was sampled from the reference; the others are the same set turned to their own hue. Every sidebar module has a clearly different colour (owner: never grey).

- **Field:** a 135° gradient in window pixels, s = (x + y) / (width + height): *Left* up to s = 0.30, then Left → *Deep* (mixes 0.06 at 0.46, 0.22 at 0.53, 0.45 at 0.59, 0.70 at 0.66, 0.90 at 0.73), Deep from 0.80. Over it: Deep 0 → 14% along the bottom 16%; *Corner* in an ellipse 24% × 62% at the top-left corner (95% → 60% at 0.45 → 0); *Top* in an ellipse 34% × 44% at (47%, 3%) (95% → 55% at 0.45 → 0).
- **Glow:** the light behind the art (42% → 14% at 0.55 → 0).
- **Button1 / Button2:** the round button's rim light and dark centre.
- **Tile1 / Tile2:** the feature tiles.

| Module | Top | Left | Deep | Corner | Glow | Button1 | Button2 | Tile1 | Tile2 | Mood |
|---|---|---|---|---|---|---|---|---|---|---|
| Smart Care | `#612091` | `#4A1B8A` | `#10033D` | `#260E58` | `#8A3FC0` | `#BE2EDA` | `#5C1886` | `#B98AF4` | `#7440D2` | Calm, premium, "everything" (deep violet-purple) |
| Cleanup | `#186340` | `#155E31` | `#043C0E` | `#105624` | `#42BD84` | `#32D6B4` | `#1B8357` | `#8DF1B5` | `#44CE6F` | Fresh, clean (deep emerald) |
| Protection | `#912062` | `#8A1B6D` | `#3D0339` | `#580E4C` | `#C03F89` | `#DA2E65` | `#861853` | `#F48AD6` | `#D240B5` | Alert but warm (deep magenta-plum) |
| Performance | `#81401D` | `#7B2C18` | `#400303` | `#5C170F` | `#C37449` | `#DC9D39` | `#8D4719` | `#F6B09B` | `#D55E4B` | Speed, heat (deep burnt orange-amber) |
| Applications | `#202D91` | `#1B398A` | `#031E3D` | `#0E2958` | `#3F4DC0` | `#472EDA` | `#182086` | `#8AA4F4` | `#4071D2` | Tidy, organised (deep royal indigo-blue) |
| My Clutter | `#186161` | `#145C51` | `#043C28` | `#105645` | `#42BCBD` | `#32ABD6` | `#1B7F83` | `#8DF1E4` | `#44CEB0` | Light, airy (deep teal-cyan); Space Lens inside it uses it too |
| My Tools | `#43357C` | `#333075` | `#0E1332` | `#1C1E4A` | `#6858A7` | `#804FB9` | `#3D2D71` | `#A39EE0` | `#5C5DB6` | Workshop (slate-purple, bluer and softer than Smart Care's violet); Tweaks inside it uses it too |
| App Installer | `#205591` | `#1B608A` | `#03323D` | `#0E4358` | `#3F7AC0` | `#2E51DA` | `#184786` | `#8AC9F4` | `#40A4D2` | Getting things (midnight cobalt, lighter and greener than Applications' indigo) |

The hues follow the 2026-12-08 brief (Smart Care #5C1D8C, Cleanup #1B6B35, Protection #8C1D5E, Performance #9C4110, Applications #263B9E, My Clutter #136E6E, My Tools #2B223D, App Installer #1E3A8A), each built into the nine-colour lit field so it stays as bright and deep as Smart Care: Protection, Applications, My Tools and App Installer are the Smart Care set turned to their hue (My Tools at 62% of its saturation, so it reads slate rather than grey), Performance is the old Space Lens amber set turned to 21°. The brief's three blues are spread apart on purpose: Applications 233°, App Installer 212°, My Tools 252° (softer). Space Lens and Tweaks carry their host's palette (they show inside My Clutter and My Tools).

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
- **Holiday gradients** replace the module colours:

| Module | From | To |
|---|---|---|
| Smart Care | `#0F3D2E` deep spruce | `#B3122E` cranberry |
| Cleanup | `#0B4A36` pine | `#2E9C6A` holly |
| Protection | `#5E0B1D` mulled wine | `#D7263D` berry |
| Performance | `#0D1B4C` winter night | `#3D63DD` ice blue |
| Applications | `#123A63` frost | `#5AB6E6` icicle |
| My Clutter | `#103F44` evergreen | `#58C9B9` mint |
| Space Lens | `#6B2A06` cinnamon | `#E8A33D` gold |
| Tweaks | `#22262E` | `#4A5160` |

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
