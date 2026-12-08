# Mockup v2: file layout and shared API

The high-fidelity prototype lives in `mockup/`. It is plain HTML + CSS + classic `<script>` files (no modules, no build step), so it opens straight from disk (`file://`) and also publishes unchanged as a multi-file web page. No network loads at all: no CDN, no web fonts, no remote images. All art is inline SVG or canvas. All sound is WebAudio synthesis.

## Files and owners

| File | Owner (one agent each) | Contents |
|---|---|---|
| `mockup/index.html` | shell | Window frame markup, script/style tags in load order |
| `mockup/app.css` | shell | Design tokens, all shared component styles |
| `mockup/core.js` | shell | `window.S` namespace: router, state, theme, sound, holiday layer, components, standard module flow |
| `mockup/extras.js` | shell | First-run onboarding, Settings sheet (incl. Undo history), tray "Menu" flyout, notifications |
| `mockup/art.js` | art | Every illustration and generated picture |
| `mockup/screens/<id>.js` | screens A/B/C | One file per module, registers itself with `S.register` |

Load order in index.html: `app.css`, `art.js`, `core.js`, `extras.js`, `screens/*.js`, then an inline `S.boot()`.

## `window.S` (core.js)

```js
S.modules            // [{id, name, group:'main'|'hidden', parent? /*'clutter'|'tools' for hidden ones*/,
                     //   icon /*inline svg path string, 24x24, stroke=currentColor*/,
                     //   pal:{normal:{top,left,corner,deep,glow,btn1,btn2,tile1,tile2}, holiday:{...}},
                     //   colors:{normal:[deep,left,top], holiday:[...]} /*3-stop summary for older screens*/}]
                     // 'main' ids (sidebar order): smart, cleanup, protection, performance, applications, clutter, tools,
                     // installer. 'hidden': lens (parent clutter) and tweaks (parent tools)
S.sideModules()      // the eight sidebar modules; Ctrl+1..8 follow it
S.sideIdOf(id)       // the sidebar row that stays selected for id (lens → clutter, tweaks → tools)
S.screenDef(id)      // a registered screen definition (My Clutter uses it to host Space Lens)
S.register(id, def)  // def described below
S.go(id, sub?)       // navigate; URL hash = '#'+id (sub-views are in-page state, not hash). S.go('lens') and #lens open
                     // My Clutter on its Space Lens tab (S.go('clutter', 'lens')); S.go('tools', toolId) opens a tool panel
S.current            // current module id
S.state              // {holidayMode:'auto'|'on'|'off', holiday:boolean, snow:boolean, soundOn:boolean, reduceMotion:boolean}
S.on(evt, fn)        // events: 'theme' (holiday/colours changed), 'route'
S.set(key, value)    // updates S.state, persists to localStorage in try/catch, emits 'theme' when relevant

S.sfx.tock() .tick(mul?) .scan() .found() .sweep() .done() .poof() .error() .toggle(on) .open() .close() .select() .squish()
     // all synthesised; holiday layers added automatically when S.state.holiday

S.fmt.bytes(n)       // "4.21 GB", "640 MB", "12 KB"
S.fmt.num(n)         // "1,204"
S.fmt.ago(date)      // "3 days ago"

S.h(html)            // string → first Element
S.esc(text)          // HTML-escape

S.art(id, opts)      // → SVG string. id = module id or a named picture. opts {state:'idle'|'scanning'|'done', size}
                     // Adds the Santa hat / snow caps itself when holiday. Implemented by art.js via S.artRegistry.
S.artIcon(name, hue?)    // → SVG string, 40x40 app-tile icon for an app name (original, no brand logos)
S.artPhoto(seed, w, h)   // → SVG string, a procedural "photo" (landscape/sky/etc.) for similar-photos demo

// Components: each returns an Element (unless noted)
S.ui.button(label, {kind:'primary'|'secondary'|'ghost'|'danger', size:'s'|'m', icon?, onClick})
S.ui.check(checked, onChange, {mixed?})         // round checkbox, CleanMyMac style
S.ui.toggle(on, onChange)                       // switch
S.ui.segmented(options /*[{value,label}]*/, value, onChange)
S.ui.search(placeholder, onInput)
S.ui.badge(text, kind /*'safe'|'moderate'|'expert'|'info'*/)
S.ui.meter(fraction, {label})                   // thin bar
S.ui.ring(fraction, {size, label, sub})         // small donut dial for result cards
S.ui.menu(anchorEl, items /*[{label, onClick, checked?}]*/)   // popover (no native dialogs)
S.ui.sheet({title, body /*Element*/, actions /*[{label, kind, onClick}]*/})  // modal sheet, returns {close()}
S.ui.toast(text, {kind:'ok'|'info'|'warn', action?:{label,onClick}})
S.ui.empty(art, title, sub)                     // empty state

// Review pane: the two-column detail view (CleanMyMac "Review details")
S.ui.review({
  title, back /*fn*/,
  categories: [{id, name, icon? /*svg string*/, note?, items:[{id, name, detail?, size?, date?, icon?, badge?, selected}]}],
  columns?: ['size'|'date'],
  sort?: [{value,label}],
  footer: {label /*'Clean'*/, onRun(selectedItems)},
  renderItem?(item) /*optional custom row content Element*/,
})                                               // returns {el, getSelected(), update(categories)}

// Standard module flow: landing → scanning → results → (review) → running → done
S.flow(root, {
  art,                       // S.art id
  title, sub,                // landing text
  scanLabel?: 'Scan',
  scan: {ms, ticker: () => string, steps?: [string]},   // ticker called every ~60ms while scanning
  results: () => ({title, sub, cards:[{key, label, value /*number*/, unit?, text? /*instead of number*/, sub, ring? /*0..1*/, review? /*fn → opens review*/ }]}),
  runLabel: 'Clean',
  run: {perCardMs?: 900},
  done: (ctx) => ({title?, sub, stats:[{value, label}]}),
  onReview?: (cardKey) => void,
  customResults?: (container, api) => void,   // replaces the card row (Space Lens, Tweaks)
  landing?: {title?, sub?, hsub?, feats?: [[iconName, label]]},  // overrides S.landingCopy[art] for the landing column
})                                           // returns {reset(), state}

S.toolbar(root, items)      // optional top-right pill row for a module (e.g. Applications sub-tools)
S.boot()
```

## Screen definition

```js
S.register('cleanup', {
  mount(root) { /* build the screen inside root (the main column); usually S.flow(root, {...}) */ },
  unmount() {},              // optional cleanup of timers
  onTheme() {},              // optional: re-render art when holiday toggles
});
```

## Rules for every file

- No network requests of any kind. No `alert/confirm/prompt`. No `window.open`.
- Timers and animation frames started by a screen are stopped in `unmount`.
- Respect `S.state.reduceMotion`: no drift, springs or snow; cross-fades only.
- Text: sentence case, plain words, no "AI", "smart"/"magic" buzzwords beyond the module name "Smart Care".
- Fake data must look real and specific (real Windows paths, real app names, plausible sizes) and is marked once in the window: "Demo data".
- Original art only. Never the Windows logo, never MacPaw art, never real brand logos.

## Additions from the shell lane (core.js / extras.js)

Everything above is implemented under the exact names. These extras are also available:

**Notes on contract behaviour**
- `S.ui.review(opts)` presents itself: it slides in over the content column (the flow slides away) and registers with Esc. You do not need to append `el`. Pass `inline:true` to get a bare element you mount yourself. Back calls `opts.back()`. The footer run button closes the pane first, then calls `footer.onRun(selected)` about 160 ms later, so `onRun: sel => flow.run()` animates correctly. Extra options: `initial` (category id to open first). Returned object also has `close()` and `select(catId)`. Item `icon` may be an icon name from `S.icons`, an inline `<svg>` string, or omitted. `badge` may be a string or `{text, kind}`. `date` may be a Date, a timestamp, or a ready-made string. `size` may be a byte count or a string.
- `S.flow(root, o)` returns `{el, reset(), scan(), run(), finish(), showResults(), setOrb(label, sub), state}` (`state` is a live getter: `landing|scanning|results|running|done`). Extra options: `scanningTitle`, `runningTitle`, `runningLabel`, `run.ms` (used when there are no cards), `run.ticker`, `onResults(results)`, `onDone()`. `results()` may return `total` (small text under the Run label, e.g. `'4.21 GB'`). Cards may have `icon` (icon name), `ringLabel`, `doneText` (for text cards after running), `skip:true` (not counted down). `done()` may return `doneLabel`, `historyTitle`, `changes: [[what, detail]]` (shown in Undo history), `record:false`.
- `customResults(container, api)`: `container` is the area between the title and the Run button (about 884 x 270 px). `api = {flow, run(), setOrb(label, sub), setTitle(t), setSub(s), reset(), results}`. The flow element gets class `custom` and the art shrinks further.
- `S.ui.check / toggle / segmented / meter / ring` elements have `set(value)` (check: `set(on, mixed)`) and `get()`.
- `S.ui.menu(anchor, items, {side:'bottom'|'top'|'right', align:'start'|'end'|'center'})`. Items also accept `icon`, `kbd`, `danger`, `{sep:true}`, `{header:'Text'}`.
- `S.ui.sheet` extra options: `cls`, `width`, `bare` (body fills the sheet, no padding/header), `dismissable:false`, `closeButton:false`, `silent`, `onClose`. An action's `onClick(api)` returning `false` keeps the sheet open.
- `S.ui.toast` extra option: `ms` (default 4600).
- `S.toolbar(root, items)`: items `{id, label, icon?, active?, onClick(id)}`; returned element has `set(id)`.

**CleanMyMac 2024 landing, 1:1 (2026-12-07, second pass)**
- Window 1100 × 720 (`S.WIN`), title bar 48 px, sidebar 232 px; content 868 × 672. When the page is about the window's size (or `?fill=1`; `?fill=0` turns it off) `body.fill` scales the window to fill the page.
- Backdrop: one field behind the sidebar and the content, built from the module's nine-colour palette (`S.pal(id?)` → `{top,left,corner,deep,glow,btn1,btn2,tile1,tile2}`, holiday-aware; `S.mixHex(a, b, t)`). Recipe and numbers in DESIGN.md §3; the App's `Backdrop.cs` uses the same. CSS variables `--p-top … --p-tile2` carry the palette for screens.
- Landing: `landingGeo()` (core.js) computes the art box min(52% W, 68% H) at (max(25% W, A/2 + 4), 45% H) and the text column start (max(53% W, art edge + 4)) from `S.WIN` and writes them to `--la-*`, `--lg-*`, `--lt-x`; the module name in regular weight (46/52), one sentence (17.5/24, 72% white, max 350 px) and three feature rows (30 px lavender tile + 16.5 px semibold label). The round button is a 128 px solid sphere centred 14 px above the bottom edge, cut off by it, with a warm/cool light around it. The flow's `chips` are no longer shown anywhere; put anything a screen must show on the landing into `flow.extra`.
- Landing copy lives in `S.landingCopy[artId] = {title, sub, hsub /*holiday sentence*/, feats:[[icon, label]]}` (core.js). A screen can override it with `S.flow(root, {landing:{...}})`. An empty `feats` hides the rows.
- Landing extras (segmented controls, drive pickers) go into `flow.extra` (the `.fl-extra` slot at the bottom of the landing column). Protection and Space Lens use it.
- Sidebar: no header, no group titles, no tiles: 50 px rows 10 apart, a 26 px icon and a 15.5 px medium name; monochrome line glyphs only (the selected icon glows); the selected pill has a 16 px radius, a white 12% fill and a 1 px white 18% rim. Only a Recommendations row (count badge, popover to the right) sits at the bottom. New screens: `screens/tools.js` (My Tools grid and tool panels; `S.screenDef('tools')._open(id)`) and `screens/installer.js` (App Installer grid, selection, one-by-one install bar); shared grid-page CSS is `.gp*`, `.gc*`, tool panels `.tp*` in app.css. Settings, sound and the holiday menu are round 30 px buttons in the title bar (`#settingsBtn`, `#muteBtn`, `#holBtn`), next to a muted "Demo data" note.
- Rendered 3D art (Blender lane): `S.art3d = {land:[keys], side:[keys]}` lists the files present in `mockup/art3d` (`<key>.webp`, `<key>-holiday.webp`, `sidebar-<key>.webp`); `S.art3dSrc(key, holiday)` → path or null. Listed by hand because a page opened from disk cannot test for a file without logging an error. Keys not listed fall back to the SVG art and the line glyphs.
- The illustration reacts to the pointer anywhere over the flow: 3D tilt (perspective 900 px, up to 12°, small translate), a specular sheen that follows the pointer, and depth parallax. Off under reduced motion (touch pointers are ignored).
- Depth layers (art.js): every module picture is built from top-level `<g class="al-l" data-d="…">` groups: `far`, `bk`, `mid`, `fr`, `nr`. The flow moves each group into its own stacked `<svg class="fl-ly">` and shifts it by `--d × pointer`.
- Holiday: module pictures carry fairy lights (`.al-bulb` twinkles in CSS, off under reduced motion) next to the existing snow caps, Santa hat, holly and scarf.

**New helpers**
- `S.icons` (name → 24x24 path d) and `S.icon(nameOrPathOrSvg, cls?)` → `<svg>` string. Names include every module id plus `check chevR chevL chevD chevU x plus bulb speaker mute snow gear cpu memory disk net battery folder file trash shield clock undo download bell info warn lock rocket power startup globe photo music video archive code game user eye refresh sliders calendar ban heart share more sort gift tree`.
- `S.ui.popover(anchor, contentEl, {side, align, cls, onClose})` → `{el, close()}`: generic anchored glass popover.
- `S.css(text)` adds a `<style>` tag (for screen-specific styles).
- `S.emit(evt, data)`; events also include `'state'` (`{key, value}` on every `S.set`) and `'boot'`.
- `S.module(id)`, `S.colors(id?)` → current 3-stop palette (holiday-aware), `S.pal(id?)` → the full palette, `S.shade(hex, f)`.
- `S.mark({hat?})` → the app's tree mark SVG (Santa hat in holiday; tray and notifications).
- `S.fmt.mid(str, n)` middle-trims a path; `S.fmt.pct(f)`.
- `S.countTo(el, from, to, ms, decimals?, suffix?)` → Promise; animated number.
- `S.snowcap(el, 'flat')` puts a growing snow cap on any positioned element (holiday only; puffs on hover). `S.snowcaps.fill()` grows every cap fully (for screenshots). `S.confetti()` bursts snowflakes and stars.
- `S.setNavMeta(id, text)` shows a small value at the end of a sidebar row (e.g. `'4.2 GB'`).
- `S.now()` (honours `?date=`), `S.isHolidaySeason()`, `S.store.get/set` (localStorage, prefixed, try/catch), `S.query` (URLSearchParams).
- extras.js: `S.openSettings(section?)` (`general|appearance|schedule|undo|ignore|about`), `S.showOnboarding(force)`, `S.maybeGreet(force)`, `S.openTray()`, `S.notify({title, body, primary, module, ms})`, `S.recordRun({...})` (called by the flow on done), `S.history()`, `S.recommendations` (array used by the sidebar popover).
- `S.state` also has `motionFollowsSystem` and `reduceMotionPref` (Settings > Appearance).

**URL parameters (for screenshots and testing)**
- `?skipintro=1` skip onboarding and the holiday greeting. Without it, a fresh profile shows onboarding first, then the greeting in December.
- `?holiday=on|off|auto`, `?sound=0`, `?snow=0`, `?rm=1` (reduced motion), `?date=2026-12-07`.
- `?win=960x640` lays the window out at another size (at least 960 × 640, the App's minimum) to check nothing overlaps; `?fill=1` scales the window to the page. Serve `mockup/` over http (`python3 -m http.server`) so the WebP art in `mockup/art3d` loads; `file://` blocks it.
- `#<module id>` opens that module.

**Missing screen files** show a "Coming up in the next prototype drop" state for that module. A missing `screens/*.js` file still logs one "Failed to load resource" line in the console (the browser does that for any failed `<script src>`); it disappears once the file exists.
