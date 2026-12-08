"""
Spruce sidebar icons: small 3D glyphs in pale frosted plastic (white to light lavender), no tile behind, no shadow.

  blender -b --factory-startup -P tools/blender/sidebar.py -- --key smart --out file.png [--res 384] [--samples 96]

Rendered large and scaled down to 96 px by post.py (icon), so the soft edges stay clean.
Keys: smart cleanup protection performance applications clutter lens tweaks recommendations settings tools installer
      activity.
"""
import math
import os
import sys

sys.dont_write_bytecode = True  # keep tools/blender free of __pycache__
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import spruce3d as K  # noqa: E402
import heroes as H  # noqa: E402


def mats():
    body = K.plastic('icon', '#ffffff', '#d8cbff', rough=0.3, coat=0.6, sss=0.35, lo=0.0, hi=1.0)
    deep = K.plastic('icon_deep', '#efe8ff', '#bba8f5', rough=0.3, coat=0.6, sss=0.3)
    glass = K.frosted('icon_glass', '#f4eeff', rough=0.3)
    return body, deep, glass


def soft(pts, r, n=6):
    """Fillet every corner of a closed 2D outline with radius r (clamped to the edges), so extrudes read soft."""
    out = []
    m = len(pts)
    for i in range(m):
        p0, p1, p2 = pts[i - 1], pts[i], pts[(i + 1) % m]
        v1 = (p0[0] - p1[0], p0[1] - p1[1])
        v2 = (p2[0] - p1[0], p2[1] - p1[1])
        l1, l2 = math.hypot(*v1), math.hypot(*v2)
        u1, u2 = (v1[0] / l1, v1[1] / l1), (v2[0] / l2, v2[1] / l2)
        half = math.acos(max(-1.0, min(1.0, u1[0] * u2[0] + u1[1] * u2[1]))) / 2
        t = min(r / math.tan(half), l1 * 0.45, l2 * 0.45)
        a, b = (p1[0] + u1[0] * t, p1[1] + u1[1] * t), (p1[0] + u2[0] * t, p1[1] + u2[1] * t)
        for k in range(n + 1):  # quadratic bezier with the corner as control point
            s = k / n
            out.append(((1 - s) ** 2 * a[0] + 2 * (1 - s) * s * p1[0] + s * s * b[0],
                        (1 - s) ** 2 * a[1] + 2 * (1 - s) * s * p1[1] + s * s * b[1]))
    return out


def smart(b, d, g):
    K.rbox('screen', (2.1, 0.26, 1.42), (0, 0, 1.25), r=0.16, mat=b)
    K.rbox('face', (1.8, 0.05, 1.12), (0, -0.13, 1.25), r=0.09, mat=d)
    K.torus('ring', 0.3, 0.075, (-0.3, -0.18, 1.3), rot=(90, 0, 0), mat=b, scale=(1, 1, 0.6))
    for i, h in enumerate((0.36, 0.52)):
        K.rbox(f'bar{i}', (0.14, 0.06, h), (0.32 + 0.24 * i, -0.17, 1.08 + h / 2), r=0.06, mat=b)
    K.rbox('neck', (0.4, 0.16, 0.5), (0, 0.08, 0.4), r=0.07, mat=b)
    K.rbox('foot', (1.1, 0.5, 0.14), (0, 0.08, 0.08), r=0.07, mat=b)


def cleanup(b, d, g):
    prof = [(0, 0), (0.48, 0), (0.55, 0.08), (0.55, 1.05), (0.42, 1.3), (0.24, 1.42), (0.24, 1.6), (0, 1.6)]
    K.lathe('bottle', prof, (0, 0, 0), mat=b, smooth=3)
    K.cyl('label', 0.565, 0.5, (0, 0, 0.6), mat=d, bevel=0.03)
    K.rbox('head', (0.9, 0.38, 0.38), (-0.2, 0, 1.78), rot=(0, 6, 0), r=0.16, mat=b)
    K.cyl('nozzle', 0.1, 0.16, (-0.68, 0, 1.82), rot=(0, 90, 0), mat=d, bevel=0.04)
    K.tube('trig', [(-0.3, 0, 1.62), (-0.48, 0, 1.45), (-0.44, 0, 1.22)], 0.08, d)
    K.sphere('bub', 0.2, (-0.95, -0.1, 1.45), mat=d)
    K.sphere('bub2', 0.11, (-1.0, -0.1, 1.05), mat=d)


def protection(b, d, g):
    S = 1.08
    out = [(x * S, y * S) for x, y in H.shield_pts()]
    K.extrude('shield', out, 0.44, (0, 0, 1.1), rot=(90, 0, 0), bevel=0.19, mat=b)
    inner = [(x * S * 0.74, y * S * 0.74) for x, y in H.shield_pts()]
    K.extrude('face', inner, 0.1, (0, -0.21, 1.1), rot=(90, 0, 0), bevel=0.045, mat=d)
    K.rbox('lock', (0.5, 0.14, 0.42), (0, -0.3, 1.0), r=0.1, mat=b)
    K.tube('shk', [(0.15, -0.3, 1.15), (0.15, -0.3, 1.32), (0, -0.3, 1.42), (-0.15, -0.3, 1.32),
                   (-0.15, -0.3, 1.15)], 0.05, b)


def performance(b, d, g):
    R = 1.0
    prof = [(0, -0.22), (0.9, -0.22), (1.05, -0.12), (1.1, 0.04), (1.02, 0.18), (0.88, 0.2), (0.82, 0.06), (0, 0.04)]
    K.lathe('dial', prof, (0, 0, R), rot=(90, 0, 0), mat=b, smooth=3)
    K.cyl('face', 0.84, 0.04, (0, -0.03, R), rot=(90, 0, 0), mat=d, bevel=0.015)
    for i in range(5):
        a = math.radians(210 - 60 * i)
        K.rbox(f'tick{i}', (0.06, 0.04, 0.16), (0.62 * math.cos(a), -0.07, R + 0.62 * math.sin(a)),
               rot=(0, 90 - math.degrees(a), 0), r=0.025, mat=b)
    needle = [(0, -0.08), (0.6, -0.025), (0.64, 0), (0.6, 0.025), (0, 0.08), (-0.1, 0)]
    K.extrude('needle', needle, 0.08, (0, -0.12, R), rot=(90, -35, 0), bevel=0.03, mat=b)
    K.cyl('hub', 0.13, 0.12, (0, -0.15, R), rot=(90, 0, 0), mat=b, bevel=0.05)
    K.cyl('crown_n', 0.1, 0.2, (0, 0, 2 * R + 0.12), mat=b, bevel=0.03)
    K.cyl('crown', 0.22, 0.16, (0, 0, 2 * R + 0.28), mat=b, bevel=0.06)


def applications(b, d, g):
    for i, (x, z) in enumerate(((-0.52, 1.55), (0.52, 1.55), (-0.52, 0.5), (0.52, 0.5))):
        K.squircle(f'tile{i}', 0.92, 0.92, 0.26, (x, 0, z), rot=(90, 0, 0), mat=b if i != 1 else d)
        if i == 0:
            K.torus('g0', 0.18, 0.05, (x, -0.15, z), rot=(90, 0, 0), mat=d, scale=(1, 1, 0.6))
        elif i == 2:
            pts = [(-0.12, -0.16), (0.18, 0), (-0.12, 0.16)]
            K.extrude('g2', pts, 0.06, (x + 0.02, -0.15, z), rot=(90, 0, 0), bevel=0.025, mat=d)
        elif i == 3:
            K.sphere('g3', 0.15, (x, -0.13, z), scale=(1, 0.4, 1), mat=d)


def clutter(b, d, g):
    K.rbox('back', (2.0, 0.16, 1.4), (0, 0.1, 0.8), r=0.07, mat=d)
    K.rbox('tab', (0.75, 0.16, 0.4), (-0.6, 0.1, 1.5), r=0.07, mat=d)
    K.rbox('paper', (1.75, 0.04, 1.3), (0.02, -0.02, 0.85), rot=(0, 2, 0), r=0.03, mat=K.plastic('paper', '#ffffff'))
    K.rbox('paper2', (1.6, 0.04, 1.2), (-0.05, -0.06, 0.85), rot=(0, -3, 0), r=0.03,
           mat=K.plastic('paper2', '#ffffff', '#f2eeff'))
    K.rbox('front', (2.0, 0.16, 1.08), (0, -0.16, 0.62), rot=(-6, 0, 0), r=0.07, mat=b)
    K.rbox('slot', (0.6, 0.05, 0.16), (0.4, -0.26, 0.72), rot=(-6, 0, 0), r=0.07, mat=d)


def lens(b, d, g):
    parts = [K.torus('rim', 0.64, 0.17, (0, 0, 0), mat=b, scale=(1, 1, 0.85)),
             K.cyl('glass', 0.62, 0.08, (0, 0, 0), mat=g, bevel=0.03),
             K.cyl('neck', 0.12, 0.3, (0.88, 0, 0), rot=(0, 90, 0), mat=d, bevel=0.04),
             K.cyl('handle', 0.17, 0.85, (1.4, 0, 0), rot=(0, 90, 0), mat=b, bevel=0.13)]
    for i in range(2):
        parts.append(K.torus(f'grip{i}', 0.17, 0.04, (1.28 + 0.2 * i, 0, 0), rot=(0, 90, 0), mat=d))
    K.group('mg', parts, (-0.3, 0, 1.15), (90, 40, 0))


def tweaks(b, d, g):
    for i, v in enumerate((0.7, 0.3, 0.55)):
        z = 1.75 - i * 0.62
        K.rbox(f'track{i}', (2.0, 0.16, 0.2), (0, 0.05, z), r=0.09, mat=d)
        K.rbox(f'fill{i}', (2.0 * v, 0.17, 0.21), (-1.0 + v, 0.04, z), r=0.095, mat=b)
        K.cyl(f'knob{i}', 0.26, 0.32, (-1.0 + 2.0 * v, -0.06, z), rot=(90, 0, 0), mat=b, bevel=0.1)
        K.cyl(f'dot{i}', 0.08, 0.05, (-1.0 + 2.0 * v, -0.23, z), rot=(90, 0, 0), mat=d, bevel=0.02)


def recommendations(b, d, g):
    K.sphere('bulb', 0.8, (0, 0, 1.5), mat=b)
    K.cyl('neck', 0.4, 0.42, (0, 0, 0.64), mat=b, bevel=0.07)
    for i in range(3):
        K.torus(f'ring{i}', 0.4, 0.065, (0, 0, 0.3 + 0.15 * i), mat=d)
    K.sphere('tip', 0.2, (0, 0, 0.14), scale=(1, 1, 0.6), mat=d)
    K.tube('fil', [(-0.25, -0.62, 1.45), (-0.12, -0.7, 1.62), (0, -0.72, 1.45), (0.12, -0.7, 1.62),
                   (0.25, -0.62, 1.45)], 0.05, d)


def settings(b, d, g):
    pts = []
    teeth = 9
    R = 1.0
    for i in range(teeth * 4):
        a = 2 * math.pi * i / (teeth * 4)
        r = R if (i % 4) in (1, 2) else R * 0.78
        pts.append((r * math.cos(a), r * math.sin(a)))
    K.extrude('gear', pts, 0.38, (0, 0, R), rot=(90, 0, 0), bevel=0.11, mat=b)
    K.cyl('hub', 0.38, 0.44, (0, 0, R), rot=(90, 0, 0), mat=d, bevel=0.11)
    K.cyl('hole', 0.15, 0.5, (0, -0.01, R), rot=(90, 0, 0), mat=b, bevel=0.05)


def tools(b, d, g):
    K.rbox('box', (2.0, 0.9, 1.0), (0, 0, 0.54), r=0.14, mat=b)
    K.rbox('band', (2.04, 0.94, 0.16), (0, 0, 0.98), r=0.07, mat=d)
    K.rbox('lid', (1.86, 0.8, 0.42), (0, 0, 1.2), r=0.16, mat=b)
    K.tube('handle', [(-0.5, 0, 1.38), (-0.44, 0, 1.76), (0.44, 0, 1.76), (0.5, 0, 1.38)], 0.09, d)
    for i, x in enumerate((-0.62, 0.62)):
        K.rbox(f'latch{i}', (0.26, 0.1, 0.34), (x, -0.47, 0.98), r=0.05, mat=d)


def installer(b, d, g):
    tray = [(-1.05, 0.9), (-1.05, 0.12), (-0.95, 0), (0.95, 0), (1.05, 0.12), (1.05, 0.9),
            (0.8, 0.9), (0.8, 0.25), (-0.8, 0.25), (-0.8, 0.9)]
    K.extrude('tray', soft(tray, 0.14), 0.7, (0, 0, 0.12), rot=(90, 0, 0), bevel=0.1, mat=d)
    K.rbox('slot', (1.6, 0.5, 0.06), (0, 0.02, 0.4), r=0.03, mat=b)
    arrow = [(-0.2, 0.5), (-0.2, 1.05), (0.2, 1.05), (0.2, 0.5), (0.48, 0.5), (0, 0.0), (-0.48, 0.5)]
    K.extrude('arrow', soft(arrow, 0.08), 0.36, (0, -0.05, 0.72), rot=(90, 0, 0), bevel=0.12, mat=b)


def activity(b, d, g):
    R = 1.0
    K.cyl('face', 0.72, 0.26, (0, 0, R), rot=(90, 0, 0), mat=b, bevel=0.1)
    K.cyl('dial', 0.6, 0.05, (0, -0.12, R), rot=(90, 0, 0), mat=d, bevel=0.02)
    for i in range(4):
        a = math.radians(90 * i)
        K.sphere(f'tick{i}', 0.05, (0.48 * math.cos(a), -0.15, R + 0.48 * math.sin(a)), mat=b)
    K.rbox('hand_h', (0.1, 0.08, 0.36), (0, -0.18, R + 0.15), r=0.04, mat=b)
    K.rbox('hand_m', (0.08, 0.08, 0.34), (0.13, -0.19, R - 0.1), rot=(0, -55, 0), r=0.035, mat=b)
    K.cyl('hub', 0.08, 0.1, (0, -0.22, R), rot=(90, 0, 0), mat=b, bevel=0.03)
    ra = 0.95
    a0, a1 = 150, -165   # clockwise sweep from upper left round to lower left, arrow at a0 end
    pts = []
    for i in range(33):
        a = math.radians(a0 + (a1 - a0) * i / 32)
        pts.append((ra * math.cos(a), 0, R + ra * math.sin(a)))
    K.tube('arc', pts, 0.1, d)
    a = math.radians(a0)
    tip = (ra * math.cos(a), R + ra * math.sin(a))
    head = [(-0.24, 0), (0.24, 0), (0, -0.34)]  # points along -y local, rotated to point counter-clockwise
    ang = a0 + 90  # tangent pointing counter-clockwise at a0
    K.extrude('head', soft(head, 0.05), 0.17, (tip[0], 0, tip[1]), rot=(90, -(ang + 90), 0), bevel=0.06, mat=d)


ICONS = {'smart': smart, 'cleanup': cleanup, 'protection': protection, 'performance': performance,
         'applications': applications, 'clutter': clutter, 'lens': lens, 'tweaks': tweaks,
         'recommendations': recommendations, 'settings': settings, 'tools': tools,
         'installer': installer, 'activity': activity}


def main():
    argv = sys.argv[sys.argv.index('--') + 1:]
    a = dict(zip(argv[0::2], argv[1::2]))
    K.reset(int(a.get('--res', 384)), int(a.get('--samples', 96)))
    K.world(strength=0.45)
    b, d, g = mats()
    ICONS[a['--key']](b, d, g)
    K.studio(rim='#c9b8ff', rim_power=700, target=(0, 0, 1.0))
    cam = K.camera(az=-14, el=10, target=(0, 0, 1.0), lens=85)
    K.frame(cam, fill=0.86)
    K.no_glass_shadows()
    K.render(a['--out'])


if __name__ == '__main__':
    main()
