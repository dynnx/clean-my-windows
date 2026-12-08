#!/usr/bin/env bash
# Spruce: render the 3D art with Blender (headless, never opens a window) and make the WebP copies.
#
#   tools/render-art.sh                     everything: heroes (+ holiday), sidebar icons, WebP copies
#   tools/render-art.sh --only smart,lens   just these keys (heroes and/or sidebar icons with that name)
#   tools/render-art.sh --heroes | --sidebar
#   tools/render-art.sh --brand             only the Clean My Windows mark: app/tray .ico files + About/onboarding PNGs
#   tools/render-art.sh --preview           512 px / 64 samples into $TMPDIR/spruce-art-preview (repo untouched)
#
# Outputs (names are wired into the app and the prototype, do not rename):
#   assets/art/3d/<key>.png, <key>-holiday.png       1024 x 1024 RGBA, soft contact shadow in the alpha
#   assets/art/sidebar/<key>.png                      96 x 96 RGBA (rendered at 384 and scaled down)
#   mockup/art3d/<key>.webp, <key>-holiday.webp       640 x 640, quality 85
#   mockup/art3d/sidebar-<key>.webp                   96 x 96, quality 85
#   assets/art/brand/mark.png, mark-holiday.png       512 x 512 app mark (--brand)
#   src/Spruce.App/Assets/Spruce*.ico, tray*.ico      app icon + tray glyphs, 16-256 px (--brand)
#   mockup/art3d/brand-sheet.png                      preview of the mark and tray glyphs on light and dark (--brand)
#
# Needs Blender 4.2+ (tested 5.3; BLENDER=/path overrides) and python3 with Pillow; cwebp is used when installed.
# Scene code: tools/blender/spruce3d.py (shared kit), heroes.py, sidebar.py, post.py (glow, icon scaling, WebP),
# brand.py + brandgeo.py + brandkit.py (the mark, its hinted small sizes and the .ico files).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TOOLS="$ROOT/tools/blender"
BLENDER="${BLENDER:-}"
if [[ -z "$BLENDER" ]]; then
  if command -v blender >/dev/null 2>&1; then BLENDER="$(command -v blender)"
  else BLENDER="/Applications/Blender.app/Contents/MacOS/Blender"; fi
fi

HEROES=(smart cleanup protection performance applications clutter lens tweaks privacy)
ICONS=(smart cleanup protection performance applications clutter lens tweaks recommendations settings tools installer activity)
RES=1024; SAMPLES=160; ICON_RES=384; ICON_SAMPLES=96
DO_HEROES=1; DO_ICONS=1; DO_BRAND=0; ONLY=""
OUT_ART="$ROOT/assets/art"; OUT_WEB="$ROOT/mockup/art3d"; OUT_ICO="$ROOT/src/Spruce.App/Assets"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --only) ONLY="$2"; shift 2 ;;
    --heroes) DO_ICONS=0; shift ;;
    --sidebar) DO_HEROES=0; shift ;;
    --brand) DO_HEROES=0; DO_ICONS=0; DO_BRAND=1; shift ;;
    --preview)
      RES=512; SAMPLES=64; ICON_SAMPLES=48
      OUT_ART="${TMPDIR:-/tmp}/spruce-art-preview/art"; OUT_WEB="${TMPDIR:-/tmp}/spruce-art-preview/web"
      OUT_ICO="${TMPDIR:-/tmp}/spruce-art-preview/ico"; shift ;;
    -h|--help) sed -n '2,22p' "$0"; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

wanted() { [[ -z "$ONLY" || ",$ONLY," == *",$1,"* ]]; }

mkdir -p "$OUT_ART/3d" "$OUT_ART/sidebar" "$OUT_WEB"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/spruce-art.XXXXXX")"
trap 'rm -rf "$WORK"' EXIT

webp() { # src dst size
  if command -v cwebp >/dev/null 2>&1; then
    cwebp -quiet -q 85 -alpha_q 90 -m 6 -resize "$3" "$3" "$1" -o "$2"
  else
    python3 -I "$TOOLS/post.py" webp "$1" "$2" "$3"
  fi
}

blend() { # script args...
  local script="$1"; shift
  if ! "$BLENDER" -b --factory-startup -P "$TOOLS/$script" -- "$@" >"$WORK/blender.log" 2>&1; then
    cat "$WORK/blender.log" >&2; return 1
  fi
  if grep -q "Traceback" "$WORK/blender.log"; then cat "$WORK/blender.log" >&2; return 1; fi
}

start=$(date +%s)
if [[ $DO_HEROES == 1 ]]; then
  for key in "${HEROES[@]}"; do
    wanted "$key" || continue
    for variant in "" "-holiday"; do
      t0=$(date +%s)
      png="$OUT_ART/3d/$key$variant.png"
      if [[ -n "$variant" ]]; then
        blend heroes.py --key "$key" --holiday --out "$png" --res "$RES" --samples "$SAMPLES"
        python3 -I "$TOOLS/post.py" glow "$png" "${png%.png}.bulbs.png" >/dev/null
        rm -f "${png%.png}.bulbs.png"
      else
        blend heroes.py --key "$key" --out "$png" --res "$RES" --samples "$SAMPLES"
      fi
      python3 -I "$TOOLS/post.py" edges "$png"
      webp "$png" "$OUT_WEB/$key$variant.webp" 640
      echo "hero    $key$variant  $(( $(date +%s) - t0 )) s"
    done
  done
fi
if [[ $DO_ICONS == 1 ]]; then
  for key in "${ICONS[@]}"; do
    wanted "$key" || continue
    t0=$(date +%s)
    blend sidebar.py --key "$key" --out "$WORK/$key.png" --res "$ICON_RES" --samples "$ICON_SAMPLES"
    python3 -I "$TOOLS/post.py" icon "$WORK/$key.png" "$OUT_ART/sidebar/$key.png" 96
    webp "$OUT_ART/sidebar/$key.png" "$OUT_WEB/sidebar-$key.webp" 96
    echo "sidebar $key  $(( $(date +%s) - t0 )) s"
  done
fi
if [[ $DO_BRAND == 1 ]]; then
  t0=$(date +%s)
  mkdir -p "$WORK/brand" "$OUT_ART/brand" "$OUT_ICO"
  for variant in mark mark-holiday tile; do
    blend brand.py --variant "$variant" --out "$WORK/brand/$variant.png" --res "$RES" --samples "$SAMPLES"
  done
  python3 -I "$TOOLS/brandkit.py" "$WORK/brand" "$OUT_ART/brand" "$OUT_ICO" "$OUT_WEB/brand-sheet.png"
  echo "brand   mark + icons  $(( $(date +%s) - t0 )) s"
fi
echo "done in $(( $(date +%s) - start )) s -> $OUT_ART/3d, $OUT_ART/sidebar, $OUT_WEB"
