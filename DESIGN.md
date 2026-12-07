# Clean My Windows — design (look, motion, sound, Christmas)

*Top priority in this project. The goal is that someone who knows CleanMyMac opens this app on Windows and feels right at home: same layout, same rhythm, same satisfying sounds. Every pixel of art and every sound is our own (see PLAN.md D1).*

The click-through mockup in `mockup/index.html` puts this whole document into practice. Open it in Chrome or Edge, click once to turn sound on, and press **Scan**.

---

## 1. The CleanMyMac experience we copy

Each module screen works the same way:

1. **Full-window colour.** Each module has its own deep, rich gradient filling the whole window behind everything. Changing module cross-fades the colour over about 400 ms, so the whole app seems to change mood.
2. **One big picture, left of centre.** A large, glossy, slightly 3D illustration of the module's idea (a computer, a shield, a speedometer, a box of apps, a stack of files). It drifts gently at rest and **tilts toward the mouse**: up to 11–12° of perspective rotation, its depth layers (glow, props, body, sparkles, sheen) moving by different amounts, a light sheen sliding across it, a small squash on press, and a spring back to rest when the pointer leaves.
3. **Title, sentence and three feature rows** on the right of the picture, left-aligned, in white (CleanMyMac 2024 landing). Each feature row is a small glossy icon tile and a short phrase ("Quick scan", "System tune-up", "Security check"). Under them, one quiet line of facts (last scan, free space, Defender state).
4. **One huge round button** at the bottom centre: "Scan". It has a soft ring that breathes in and out. There is no other button on the screen.
5. **A scan you can watch.** While it scans, the picture animates, a ring fills around the button, and below it a ticker shows the file paths and item names as they go by. The button turns into **Stop**.
6. **Results as cards.** The picture shrinks and moves up, and a row of cards slides in, one per finding ("4.2 GB of junk", "No threats", "3 tasks to run"). Each has a big number and a "Review" link. The round button becomes **Run** (or **Clean**).
7. **The finish.** A short burst of progress, then a big check mark that draws itself, a "Well done!" headline with what was freed, and a pleasant chime. One extra "Share / Done" pair.
8. **A slim sidebar on the left,** translucent over the colour, with an icon and a name per module, grouped. The selected row gets a white pill at 18% opacity.
9. **Sound on every meaningful step,** quiet and short, never on hover.

## 2. Window and layout

| Part | Spec |
|---|---|
| Window | 1100 × 720 default, min 960 × 640. Custom title bar (WinUI `ExtendsContentIntoTitleBar`); Windows caption buttons kept on the right (not Mac traffic lights: this is a Windows app) |
| Sidebar | 232 px wide, Acrylic over the module gradient (`DesktopAcrylicBackdrop`, tint = module colour 30%), rows 46 px, glossy 26 px icon tiles in each module's colour, no group titles (Smart Care, then the Care modules, then Tools, separated by space). Recommendations card pinned at the bottom |
| Content | Landing: two columns, art left (about 300 × 300, scales with the window), text column right (max 380 px). Under about 820 px of content width it stacks to one centred column. Results: illustration 140 × 140 above the cards. Title 40 px Segoe UI Variable Display Semibold, sentence 15 px at 80% white, feature rows 15 px semibold with 30 px icon tiles |
| Scan button | 132 px circle, white 22% fill + 1 px white 40% inner rim, label 17 px semibold. Breathing ring: 152→164 px, 2.4 s ease-in-out, 30%→0% opacity |
| Result cards | 200 × 150 (max 212), radius 18, white 12% fill, 1 px white 14% rim. Label row (icon + name) has the full width; the big number (30 px semibold, shrinks to fit) shares its line with a 38 px dial, which becomes a white check when that part is done. "Review details" link 13 px at 90% white |
| Corners | 18 px cards, 999 px buttons, 12 px list rows |

## 3. Module colours (our own palette, same moods as CleanMyMac)

Each gradient goes from the top-left to the bottom-right and has a soft lighter glow behind the illustration (a radial highlight at 25% white, *inside* the content, not a floating blob).

| Module | From | To | Mood |
|---|---|---|---|
| Smart Care | `#3B1E8F` violet | `#C2378B` raspberry | Calm, premium, "everything" |
| Cleanup | `#0B6E4F` pine | `#35C27E` leaf | Fresh, clean |
| Protection | `#7A1230` wine | `#F0525E` coral | Alert but warm |
| Performance | `#1A2A8C` navy | `#7B5CFF` iris | Speed, power |
| Applications | `#0B4F9C` cobalt | `#27B4E8` sky | Tidy, organised |
| My Clutter | `#0E5A6B` deep teal | `#3FD1C1` aqua | Light, airy |
| Space Lens | `#8A3B0B` rust | `#F5A524` amber | Looking, discovering |
| Tweaks | `#2B2F3A` graphite | `#5B6578` slate | Neutral, settings |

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

**On by itself from 1 December to 6 January. Settings → Appearance → Holiday theme: Automatic / Always / Off.** It appears the first time the app opens in December with a short greeting card ("Happy holidays from Spruce").

### 7.1 Looks

- **Snow over the whole window**, drawn with Win2D. There are three layers of flakes: small, slow and blurred at the back, larger and sharper at the front. They fall at 20–60 px/s with a sideways sway. About 120 flakes at 1100 px width; fewer when on battery.
- **Snow settles** on the top edge of the scan button and on the result cards: a soft white cap made of a few rounded bumps that builds up over about 60 seconds. On hover the cap slides off in a little puff.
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
