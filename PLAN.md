# Clean My Windows — project plan

*Written 2026-12-07. Status: plan only, no app code yet.*

A Windows 10/11 care app that looks, moves and sounds like CleanMyMac, with a holiday theme that turns on by itself in December. Under the hood it does what two open-source Windows tools do today: **Windows11-Optimizer-Debloater** (vukilis) and **Winhance** (memstechtips).

Companion files:

| File | What's in it |
|---|---|
| [DESIGN.md](DESIGN.md) | The look: screens, colours, motion, sounds, and the Christmas theme |
| [FEATURES.md](FEATURES.md) | Every module and what it does, and which source each idea came from |
| [mockup/index.html](mockup/index.html) | A working click-through of the main screens, with snow and sound. Open it in a browser |
| [references/](references/) | Feature lists pulled from both source repos, and the MIT config files from vukilis |

---

## 1. Decisions taken

The brief said to decide everything without asking, so each decision is written down here with its reason, so it can be undone later.

| # | Decision | Why |
|---|---|---|
| D1 | **Copy CleanMyMac's layout, flow, pacing, motion and sound design as closely as possible. Draw our own art, record our own sounds, use our own name and logo.** | Layout and "feel" can't be owned. MacPaw's illustrations, sound files, icons, the CleanMyMac name and its logo are copyrighted or trademarked. Shipping them would get the app taken down and the account sued. A 1:1 of *the experience* with our own assets gives the same result safely. |
| D2 | The product name is **Clean My Windows** (owner, 2026-12-07; it replaces the earlier ship name "Spruce"). Code names stay `Spruce.*`. | Risk noted for the owner: "CleanMy…" is close to MacPaw's CleanMyMac trademark, and Microsoft's trademark rules allow "Windows" only as "for Windows", so the Microsoft Store may refuse this name and MacPaw could object. The owner chose it anyway. |
| D3 | **Use vukilis's tweaks as the starting data (MIT). Use no Winhance code at all.** | vukilis is MIT: we can reuse the JSON with a copyright notice. Winhance is PolyForm Shield, which forbids using it in a product that competes with it. We still cover the same ground (its setting list is in `references/winhance/INVENTORY.md`), but each tweak is rewritten from Microsoft's own documentation. |
| D4 | **Stack: WinUI 3 + C# / .NET 10 + Windows App SDK.** Composition API for motion, Win2D for snow and particles, Lottie for animated art, XAudio2 for sound. | CleanMyMac's feel depends on smooth 60–120 fps motion, gradients, blur and layered sound. WinUI 3 is Microsoft's own native stack for exactly that. Winhance runs on WinUI 3 too, which shows the system work fits it well. AeroLog's Rust/GPUI was considered: it is weaker at blur and animated art and has no Lottie. Tauri was ruled out: the owner said no Tauri for native apps. |
| D5 | **Two processes:** the UI runs as the normal user; a small **elevated helper** (a Windows service installed once) does the admin work over a named pipe. | No admin prompt every time the app opens (CleanMyMac works the same way with its privileged helper). The helper accepts only a fixed list of actions, never free-form commands. |
| D6 | **Every change can be undone.** A restore point is made before each run, every registry or service change is logged with its old value, and Settings has an "Undo history" page. | Debloaters break PCs. vukilis already makes a restore point; we go further and record each change so it can be reversed. |
| D7 | **Leave out:** the Windows/Office activator (MAS), the third-party cursors, and Winhance's ISO and unattend builders. Put UAC off, Core Isolation off and BitLocker off **behind Expert mode** with a red warning. | Activation scripts are piracy. The cursor art's licence is unclear. The ISO tools are a separate product. Turning off security features should never happen in a one-click preset. |
| D8 | **Malware:** use the built-in Microsoft Defender (status, quick scan, threat list through its WMI API), dressed in our Protection screen. | Building an antivirus is out of scope. Defender is already installed and free, and CleanMyMac also wraps a separate engine (Moonlock). |
| D9 | The **holiday theme is on by default from 1 December to 6 January** and can be switched off. It includes snow, festive colours, sleigh bells layered onto the sounds, and a Santa hat on the icon. | This is the owner's top priority. See DESIGN.md §7. |
| D10 | **Business model:** the free version scans and cleans junk. The paid version (one-time fee, or about $3/month) unlocks Smart Care one-click, Performance, Uninstaller leftovers, Clutter, Space Lens and scheduled runs. | Same split as CleanMyMac's free/paid tiers. The prices are placeholders. |
| D11 | **Builds run on GitHub Actions Windows runners**, and the code is tested on a Windows 11 VM on the Mac (UTM/Parallels, ARM64 + x64 emulation) and on the old Windows PC. | The Mac is the dev machine; WinUI apps only compile on Windows. This is the same setup as the AeroLog Windows build. |
| D12 | ~~Code signing: Azure Trusted Signing (about $10/month), MSIX through the Microsoft Store plus a signed `.exe` installer.~~ **Replaced 2026-12-07 (owner): ship free.** One self-signed certificate signs everything; the helper pins its key; an Inno Setup installer from GitHub Releases; Windows' "unknown publisher" warning is accepted (docs/RELEASE.md). | A paid certificate can be dropped in later with no code change (docs/HELPER.md §4.1). |

---

## 2. What the app is (one screen each)

The sidebar matches CleanMyMac's order: Smart Care first, then the five modules, then the tools. Full detail is in FEATURES.md.

1. **Smart Care**: one big Scan button that runs Cleanup, Protection, Performance, Applications and Clutter at once. Then one Run button. *(CleanMyMac: Smart Care)*
2. **Cleanup**: system junk, caches, Windows Update leftovers, logs, crash dumps, browser caches, Recycle Bin. *(vukilis: temp, recycle, disk cleanup; Winhance: storage sense)*
3. **Protection**: a Defender scan and a privacy cleanup covering telemetry, activity history, advertising ID, location, browser traces and app permissions. *(vukilis: telemetry, activity history, location; Winhance: 97 privacy items)*
4. **Performance**: startup items, background apps, services, power plan, maintenance scripts (SFC, DISM, DNS flush, network reset, icon cache) and speed presets. *(vukilis: Fast/Mega/Ultra presets; Winhance: gaming and performance, power, updates)*
5. **Applications**: an uninstaller with leftover cleanup, a remover for built-in apps, an updater using winget, an installer catalogue, and Windows optional features. *(vukilis: install, debloat, features; Winhance: Software & Apps)*
6. **My Clutter**: large and old files, duplicates, similar photos, and the Downloads folder. *(CleanMyMac: My Clutter)*
7. **Space Lens**: an interactive map of what fills the disk. *(CleanMyMac: Space Lens)*
8. **Tweaks**: taskbar, Start, Explorer, right-click menu, theme, notifications, sound and Windows Update policy. *(Winhance: Customize + Optimize; vukilis: toggles)*. CleanMyMac has no equivalent; it is styled exactly like the other modules.
9. **Menu (tray app)**: live CPU, memory, disk, network and battery, a "Free up RAM" button, and a one-click Smart Care. *(CleanMyMac: Menu)*
10. **Recommendations**: a short list of fixed-rule tips ("Your Downloads folder is 38 GB", "12 apps start with Windows"). This is the counterpart of CleanMyMac's Assistant, with no chatbot and no "AI" wording.

---

## 3. Architecture

```
Spruce.sln
├─ Spruce.App            WinUI 3 UI (non-elevated). Views, view-models, motion, sound, themes
├─ Spruce.Core           Pure C#: models, scan engine, rules, recommendations, undo journal
├─ Spruce.Actions        Every change Windows can receive, as data + small typed executors
│   ├─ catalog/*.json      tweak definitions (vukilis schema, extended: undo, risk, OS build range)
│   └─ Executors/          Registry, Service, ScheduledTask, Appx, Capability, Feature, PowerCfg, Winget, Defender, File
├─ Spruce.Helper         Elevated Windows service. Named pipe, allow-listed action ids only, signs its journal
├─ Spruce.Tray           Menu/tray app (H.NotifyIcon), shares Core
├─ Spruce.Scanner        Fast file walker (NTFS MFT read via USN/FSCTL when elevated, fallback to FindFirstFileEx)
└─ tests/                Unit tests + VM integration tests (fresh Win11 snapshot → apply → verify → undo → verify)
```

**The action catalogue is the heart of the app.** Each entry has: an id, a name, a plain-English description, the module it belongs to, a risk level (Safe / Moderate / Expert), the Windows builds it applies to, a way to detect whether it's already done, an apply step, an undo step, and whether a restart or sign-out is needed. vukilis's `tweaks.json` is the seed. Our schema adds undo, risk, detection and the build range.

**The scan engine** runs each module's scanners in parallel. It streams progress to the UI (the file-path ticker in DESIGN.md) and returns one result object per module. Smart Care just runs all of them.

**The undo journal** is an append-only file in `%ProgramData%\Spruce\journal`. It records each change with its old value. Before each run the app makes a restore point (Windows allows only one every 24 hours, so a run reuses one if it's newer than that).

**Updating the catalogue:** tweaks ship as signed JSON that updates independently of the app. A Windows update that breaks a tweak can then be fixed the same day.

---

## 4. Build phases

| Phase | Weeks | Delivers | Done when |
|---|---|---|---|
| 0. Look & sound | 1–2 | Window shell, sidebar, gradient backgrounds, scan button, scan→results→done flow on fake data, all sounds, snow theme. Starts from `mockup/index.html`. | It feels right next to CleanMyMac on a screen recording, side by side |
| 1. Engine & safety | 3–5 | Core, Helper service, undo journal, restore points, action executors, catalogue loader with vukilis's tweaks | Apply → undo leaves a fresh Windows 11 VM unchanged (registry diff empty) |
| 2. Cleanup + Smart Care | 6–7 | Junk scanners, Recycle Bin, Windows Update cleanup (DISM), browser caches, Smart Care wiring | Frees ≥ 2 GB on a lived-in test PC; nothing user-made is deleted |
| 3. Protection + Performance | 8–10 | Defender wrap, privacy items, startup/background/services, maintenance scripts, presets | All three presets apply and undo cleanly on Win10 22H2, Win11 23H2/24H2/25H2 |
| 4. Applications | 11–12 | Uninstaller + leftovers, Store app remover, winget updater/installer, optional features | Removes and reinstalls each Store app on the list |
| 5. Clutter + Space Lens | 13–15 | MFT scanner, large/old, duplicate hashing, similar images (perceptual hash), Space Lens map | Scans 1 TB in under 60 s when elevated |
| 6. Tweaks + Tray | 16–17 | Taskbar/Start/Explorer/context menu/theme pages, tray app | All toggles show the real current state on open |
| 7. Ship | 18–20 | Signing, MSIX + installer, Store listing, website page, paywall, auto-update, crash reports | Store certification passed; SmartScreen clean |

---

## 5. Safety rules (non-negotiable)

1. Nothing is ever deleted without showing it first. Every result list can be opened to show the actual files.
2. Cleaned files go to a holding folder for 7 days unless they are caches. There's an "Undo cleanup" button.
3. Never touch the Documents, Desktop, Pictures or OneDrive folders in automatic runs. Clutter only *suggests* items there.
4. Prefetch is never cleared automatically (it slows the PC down). Owner 2026-12-08 (brief 2): one Expert-only Cleanup rule may remove `Prefetch\*.pf` on request, unticked by default, never in Smart Care, with the red label and a second confirmation. Otherwise: never remove the Store or App Installer, and never break Windows Update. The vukilis "reset Windows Update" action is offered only as a repair.
5. Every Expert item gets a red label, a one-line warning, and a second confirmation.
6. The tests run each action on a fresh VM snapshot, check it worked, undo it, and check the PC is back where it started.

---

## 6. Open items for the owner

These don't block the plan; each has a default answer.

- Name: **Clean My Windows** (owner's choice). Search for trademark conflicts before buying a domain; see D2.
- Price: the D10 defaults stand.
- Sound: original sounds, made in-house to the brief in DESIGN.md §6, or commissioned from a sound designer for about $500–1,500.

## 7. Credits that must ship in the app

- Windows11-Optimizer-Debloater © 2023 Vuk Lekić, MIT licence (`references/windows11-optimizer-debloater/LICENSE`)
- Any Lottie animations, fonts or sounds we license, with their own notices
