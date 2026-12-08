"""
Spruce hero art: one big glossy 3D picture per module (DESIGN.md §4), plus a holiday version (§7).

  blender -b --factory-startup -P tools/blender/heroes.py -- --key smart [--holiday] --out file.png
          [--res 1024] [--samples 160]

Keys: smart cleanup protection performance applications clutter lens tweaks privacy.
All subjects are our own (no MacPaw art, no Apple or Microsoft marks). Shared kit: spruce3d.py.

Each scene is a small story: one main object that fills the frame, with three or four well-made props that touch and
overlap it (bevelled everywhere, candy plastic, clear and frosted glass, satin metal, small emissive accents).
"""
import math
import os
import random
import sys

sys.dont_write_bytecode = True  # keep tools/blender free of __pycache__
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import spruce3d as K  # noqa: E402

# per-module palette: body top/bottom, accent, light accent, rim light
PAL = {
    'smart': dict(top='#f58ad8', bot='#c23aa4', acc='#9a2fc0', soft='#ffd2f1', rim='#b9a4ff'),
    'cleanup': dict(top='#8ce8bb', bot='#22a86b', acc='#178a57', soft='#dcfbe9', rim='#a8f0ff'),
    'protection': dict(top='#ff9aa6', bot='#e0405a', acc='#c72d48', soft='#ffd6dc', rim='#ffb3d9'),
    'performance': dict(top='#b3a6ff', bot='#6a54ea', acc='#4b36d6', soft='#e6e1ff', rim='#9fd0ff'),
    'applications': dict(top='#9fd8ff', bot='#2f8fe0', acc='#1f6fc0', soft='#dff2ff', rim='#b6c8ff'),
    'clutter': dict(top='#94ece2', bot='#1fae9f', acc='#11897d', soft='#dcfaf6', rim='#a8e4ff'),
    'lens': dict(top='#ffd27a', bot='#ee9122', acc='#c96c0c', soft='#fff0d2', rim='#ffc6a0'),
    'tweaks': dict(top='#dfe5f0', bot='#8794ad', acc='#55648a', soft='#f4f6fa', rim='#b9c8ff'),
    'privacy': dict(top='#ffb0cb', bot='#d84a7e', acc='#b8346a', soft='#ffe0eb', rim='#c9b0ff'),
}

TILE_COLORS = [('#ffc85e', '#f29a26'), ('#7fe0ae', '#27ad6c'), ('#7cc4ff', '#2f86ea'), ('#ff8fa8', '#e8466c'),
               ('#b9a2ff', '#7a58ee'), ('#ffdc7a', '#eeae2a')]


# ======================================================================================================================
# shared props


def white_glyph_mat():
    return K.plastic('glyph', '#ffffff', rough=0.25, coat=0.8, sss=0.35)


def glow_mat(name, color, color2=None, strength=1.2):
    """Candy plastic that also gives off a little of its own light (screen UI, scanner rings, flames)."""
    m = K.plastic(name, color, color2, rough=0.2, coat=1.0, sss=0.1)
    b = m.node_tree.nodes.get('Principled BSDF')
    b.inputs['Emission Color'].default_value = K.srgb(color)
    b.inputs['Emission Strength'].default_value = strength
    return m


def app_tile(name, size, loc, rot, colors, glyph='circle', depth=None):
    """A glossy rounded app tile with a soft white glyph on its face (local +Z = face)."""
    depth = depth or size * 0.22
    body = K.plastic(name + '_m', colors[0], colors[1], rough=0.24, coat=1.0, sss=0.15, axis='Y')
    t = K.squircle(name, size, size, depth, (0, 0, 0), mat=body)
    g = white_glyph_mat()
    z = depth / 2 + size * 0.01
    s = size
    parts = [t]
    if glyph == 'circle':
        parts.append(K.cyl(name + '_g', s * 0.2, s * 0.06, (0, 0, z), mat=g, bevel=s * 0.025))
    elif glyph == 'ring':
        parts.append(K.torus(name + '_g', s * 0.19, s * 0.05, (0, 0, z), mat=g, scale=(1, 1, 0.6)))
    elif glyph == 'bars':
        for i, h in enumerate((0.22, 0.38, 0.3)):
            parts.append(K.rbox(f'{name}_g{i}', (s * 0.11, s * h, s * 0.06), ((i - 1) * s * 0.17, (h - 0.38) * s / 2,
                                                                                  z), r=s * 0.045, mat=g))
    elif glyph == 'play':
        pts = [(-0.12 * s, -0.16 * s), (0.18 * s, 0), (-0.12 * s, 0.16 * s)]
        parts.append(K.extrude(name + '_g', pts, s * 0.06, (s * 0.02, 0, z), bevel=s * 0.025, mat=g,
                               smooth_curve=False))
    elif glyph == 'note':
        parts.append(K.rbox(name + '_g', (s * 0.36, s * 0.42, s * 0.05), (0, 0, z), r=s * 0.05, mat=g))
        line = K.plastic(name + '_ln', colors[1], rough=0.3, coat=0.5, sss=0)
        for i in range(3):
            parts.append(K.rbox(f'{name}_l{i}', (s * (0.24 if i < 2 else 0.15), s * 0.04, s * 0.02),
                                (-(0.0 if i < 2 else 0.045) * s, (0.1 - 0.09 * i) * s, z + s * 0.028), r=s * 0.015,
                                mat=line))
    elif glyph == 'heart':
        for i, x in enumerate((-0.085, 0.085)):
            parts.append(K.cyl(f'{name}_g{i}', s * 0.12, s * 0.06, (x * s, 0.045 * s, z), mat=g, bevel=s * 0.025))
        parts.append(K.rbox(name + '_g2', (s * 0.24, s * 0.24, s * 0.06), (0, -0.04 * s, z), rot=(0, 0, 45),
                            r=s * 0.03, mat=g))
    elif glyph == 'grid':
        for i in range(4):
            parts.append(K.rbox(f'{name}_g{i}', (s * 0.16, s * 0.16, s * 0.06),
                                ((i % 2 - 0.5) * s * 0.21, (i // 2 - 0.5) * s * 0.21, z), r=s * 0.05, mat=g))
    elif glyph == 'cloud':
        for i, (x, y, r) in enumerate(((-0.1, -0.03, 0.1), (0.03, 0.04, 0.14), (0.14, -0.04, 0.09))):
            parts.append(K.cyl(f'{name}_g{i}', s * r, s * 0.06, (x * s, y * s, z), mat=g, bevel=s * 0.025))
        parts.append(K.rbox(name + '_gb', (s * 0.4, s * 0.12, s * 0.06), (0.02 * s, -0.08 * s, z), r=s * 0.05,
                            mat=g))
    return K.group(name + '_grp', parts, loc, rot)


def bubbles(prefix, spots, film=480):
    m = K.glass(prefix + '_film', '#ffffff', rough=0.0, ior=1.33, thin=True, film=film)
    return [K.sphere(f'{prefix}{i}', r, loc, mat=m) for i, (loc, r) in enumerate(spots)]


def twinkles(prefix, spots, color='#fff4fb'):
    """Small four-point glints as accents (never the subject)."""
    m = glow_mat(prefix + '_m', color, strength=2.5)
    return [K.star4(f'{prefix}{i}', r, loc, rot=(80, 0, rz), mat=m) for i, (loc, r, rz) in enumerate(spots)]


def paper_ball(name, r, loc, seed=1, color='#ffffff'):
    """Crumpled paper: a jittered icosphere with flat facets."""
    import bmesh
    import bpy
    rng = random.Random(seed)
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=3, radius=r)
    for v in bm.verts:
        v.co *= rng.uniform(0.8, 1.1)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    o.rotation_euler = (rng.uniform(0, 6), rng.uniform(0, 6), rng.uniform(0, 6))
    m = K.plastic(name + '_m', color, '#e4e2f0', rough=0.55, coat=0.2, sss=0.25)
    K._finish(o, m, smooth=False)
    return o


def santa_hat(name, s, loc, rot=(0, 0, 0)):
    """A soft floppy Santa hat: a metaball cone that bends over to one side, fur rim and pompom."""
    red = K.plastic(name + '_red', '#e8344a', '#b3122e', rough=0.6, coat=0.05, sss=0.1, sheen=0.6)
    fur = K.snow_mat()
    balls = []
    n = 16
    for i in range(n):
        t = i / (n - 1)
        ang = t * t * math.radians(115)
        x = 0.55 * s * math.sin(ang) * t
        z = 0.12 * s + 0.75 * s * t - 0.25 * s * t ** 3
        r = 0.36 * s * (1 - t) + 0.05 * s
        balls.append((x, 0, z, r))
    cone = K.blobs(name + '_cone', balls, red, resolution=0.01 * s / 0.6 if s < 0.6 else 0.015, threshold=0.6)
    rim = K.torus(name + '_rim', 0.38 * s, 0.11 * s, (0, 0, 0.08 * s), mat=fur)
    tip = balls[-1]
    pom = K.sphere(name + '_pom', 0.12 * s, (tip[0] + 0.04 * s, 0, tip[2] - 0.08 * s), mat=fur)
    return K.group(name + '_g', [cone, rim, pom], loc, rot)


def check_badge(name, r, loc, rot, color=('#8fe3b9', '#2fae72'), scallop=False):
    m = K.plastic(name + '_m', color[0], color[1], rough=0.22, coat=1.0, sss=0.15, axis='Y')
    if scallop:
        pts = []
        for i in range(96):
            a = 2 * math.pi * i / 96
            rr = r * (1 + 0.07 * math.cos(16 * a))
            pts.append((rr * math.cos(a), rr * math.sin(a)))
        disc = K.extrude(name, pts, r * 0.36, (0, 0, 0), bevel=r * 0.12, mat=m)
        ring = K.torus(name + '_ring', r * 0.74, r * 0.045, (0, 0, r * 0.18), mat=white_glyph_mat(),
                       scale=(1, 1, 0.6))
        parts = [disc, ring]
    else:
        parts = [K.cyl(name, r, r * 0.38, (0, 0, 0), mat=m, bevel=r * 0.16)]
    g = white_glyph_mat()
    tick = K.tube(name + '_tick', [(-0.36 * r, 0.02 * r, r * 0.21), (-0.1 * r, -0.24 * r, r * 0.21),
                                   (0.38 * r, 0.27 * r, r * 0.21)], r * 0.1, g, smooth=False)
    parts.append(tick)
    return K.group(name + '_g', parts, loc, rot)


def key_prop(name, s, loc, rot, color='#f2d08a'):
    """A chunky key: round bow with a hole and a coloured insert, collar rings, shaft and a cut bit."""
    m = K.metal(name + '_m', color, rough=0.2, coat=0.6)
    ins = K.plastic(name + '_ins', '#ff8fa8', '#e8466c', rough=0.25, coat=1.0, sss=0.1)
    bow = K.torus(name + '_ring', 0.24 * s, 0.085 * s, (0, 0, 0), mat=m, scale=(1, 1, 0.85))
    disc = K.cyl(name + '_ins', 0.17 * s, 0.09 * s, (0, 0, 0), mat=ins, bevel=0.03 * s)
    hole = K.torus(name + '_hole', 0.07 * s, 0.03 * s, (0, 0, 0.045 * s), mat=m)
    c1 = K.cyl(name + '_c1', 0.08 * s, 0.07 * s, (0.36 * s, 0, 0), rot=(0, 90, 0), mat=m, bevel=0.025 * s)
    c2 = K.cyl(name + '_c2', 0.08 * s, 0.07 * s, (0.46 * s, 0, 0), rot=(0, 90, 0), mat=m, bevel=0.025 * s)
    shaft = K.cyl(name + '_shaft', 0.055 * s, 0.62 * s, (0.78 * s, 0, 0), rot=(0, 90, 0), mat=m, bevel=0.02 * s)
    bit = K.extrude(name + '_bit', [(0.82, -0.02), (1.08, -0.02), (1.08, -0.2), (1.0, -0.2), (1.0, -0.12),
                                    (0.94, -0.12), (0.94, -0.22), (0.86, -0.22), (0.86, -0.14), (0.82, -0.14)],
                    0.07, (0, 0, 0), bevel=0.018, mat=m)
    bit.scale = (s, s, s)
    return K.group(name + '_g', [bow, disc, hole, c1, c2, shaft, bit], loc, rot)


def padlock(name, s, loc, rot, body_top='#fffaf6', body_bot='#f1dbe4', acc='#c72d48', open_=False):
    body_m = K.plastic(name + '_body', body_top, body_bot, rough=0.2, coat=1.0, sss=0.3)
    sh_m = K.metal(name + '_sh', '#ece6f6', rough=0.14, coat=0.6)
    hole_m = K.plastic(name + '_hole', acc, rough=0.3, coat=0.8, sss=0.1)
    band_m = K.plastic(name + '_band', body_bot, rough=0.25, coat=0.8, sss=0.2)
    body = K.rbox(name + '_b', (1.0 * s, 0.44 * s, 0.82 * s), (0, 0, 0), r=0.22 * s, mat=body_m)
    band = K.rbox(name + '_band', (1.02 * s, 0.46 * s, 0.07 * s), (0, 0, 0.3 * s), r=0.03 * s, mat=band_m)
    band2 = K.rbox(name + '_band2', (1.02 * s, 0.46 * s, 0.07 * s), (0, 0, -0.3 * s), r=0.03 * s, mat=band_m)
    lift = 0.25 * s if open_ else 0
    pts = []
    for i in range(13):
        a = math.pi * i / 12
        pts.append((0.3 * s * math.cos(a), 0, 0.42 * s + lift + 0.3 * s * math.sin(a)))
    pts = [(0.3 * s, 0, 0.1 * s + lift)] + pts + [(-0.3 * s, 0, 0.1 * s)]
    sh = K.tube(name + '_shk', pts, 0.09 * s, sh_m, smooth=False)
    plate = K.cyl(name + '_plate', 0.17 * s, 0.05 * s, (0, -0.215 * s, 0.0), rot=(90, 0, 0), mat=sh_m, bevel=0.02 * s)
    kh1 = K.cyl(name + '_kh1', 0.07 * s, 0.05 * s, (0, -0.24 * s, 0.04 * s), rot=(90, 0, 0), mat=hole_m,
                bevel=0.015 * s)
    kh2 = K.rbox(name + '_kh2', (0.06 * s, 0.05 * s, 0.14 * s), (0, -0.24 * s, -0.04 * s), r=0.025 * s, mat=hole_m)
    return K.group(name + '_g', [body, band, band2, sh, plate, kh1, kh2], loc, rot)


def shield_pts(w=0.95, top=1.0, bottom=1.08, rc=0.2, n=10):
    """A classic shield outline: flat top with rounded corners, straight upper sides, curved sides to a point."""
    right = []
    for i in range(n):
        x = (w - rc) * i / n
        right.append((x, top + 0.035 * (1 - (x / w) ** 2)))
    for i in range(n + 1):
        a = math.radians(90 - 90 * i / n)
        right.append((w - rc + rc * math.cos(a), top - rc + rc * math.sin(a)))
    ym = 0.12
    right.append((w, ym + 0.2))
    for i in range(1, 3 * n + 1):
        t = i / (3 * n)
        p0, p1, p2 = (w, ym), (w * 0.96, -bottom * 0.58), (0, -bottom)
        x = (1 - t) ** 2 * p0[0] + 2 * (1 - t) * t * p1[0] + t * t * p2[0]
        y = (1 - t) ** 2 * p0[1] + 2 * (1 - t) * t * p1[1] + t * t * p2[1]
        right.append((x, y))
    left = [(-x, y) for x, y in reversed(right[:-1])]
    pts = right + left[:-1]
    return list(reversed(pts))


def open_box(name, w, d, h, wall, mat, loc, rot, open_front=False):
    import bmesh
    import bpy
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co.x *= w
        v.co.y *= d
        v.co.z = (v.co.z + 0.5) * h
    gone = [f for f in bm.faces if f.normal.z > 0.9 or (open_front and f.normal.y < -0.9)]
    bmesh.ops.delete(bm, geom=gone, context='FACES')
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    sol = o.modifiers.new('sol', 'SOLIDIFY')
    sol.thickness = wall
    sol.offset = -1
    bev = o.modifiers.new('bev', 'BEVEL')
    bev.width = wall * 0.45
    bev.segments = 6
    bev.limit_method = 'ANGLE'
    bev.angle_limit = math.radians(40)
    K._place(o, loc, rot)
    return K._finish(o, mat)


def hinged(name, size, hinge, rot, mat, r=0.04):
    """A flat plate whose bottom edge sits on a hinge line: size = (width, thickness, length); rot turns it about
    the hinge (0, 0, 0 = standing straight up)."""
    plate = K.rbox(name, size, (0, 0, size[2] / 2), r=r, mat=mat)
    return K.group(name + '_h', [plate], hinge, rot)


# ======================================================================================================================
# subjects. Each returns camera kwargs. Ground is z = 0; subjects are about 3.6 units wide.


def smart(p, holiday):
    """A glossy magenta monitor whose screen shows a care dashboard, app tiles popping out of it, a broom leaning on
    it and a dustpan of swept-up crumbs and tiles in front."""
    body = K.plastic('body', '#ff5cc6', '#8a1a9e', rough=0.24, coat=1.0, sss=0.06)
    back = K.plastic('back', '#e05ac0', '#5e127a', rough=0.3, coat=0.8, sss=0.05)
    screen = K.plastic('screen', '#5a1478', '#2a0b4a', rough=0.06, coat=1.0, sss=0.0)
    satin = K.metal('stand', '#f3dcef', rough=0.28, coat=0.6)
    foot_m = K.plastic('foot', '#fff0fa', '#e7b4dc', rough=0.2, coat=1.0, sss=0.2)
    W, H, Z0 = 3.2, 2.1, 0.78
    zc = Z0 + H / 2
    K.rbox('monitor', (W, 0.24, H), (0, 0, zc), r=0.14, mat=body)
    K.rbox('monitor_back', (W * 0.72, 0.42, H * 0.66), (0, 0.18, zc - 0.06), r=0.22, mat=back)
    K.rbox('screen', (W - 0.22, 0.04, H - 0.22), (0, -0.115, zc), r=0.07, mat=screen, seg=6)
    # dashboard on the screen: sidebar dots, a progress ring, three bars and a pill button
    y = -0.145
    ui_soft = glow_mat('ui_soft', '#ffd2f1', strength=0.5)
    ui_pink = glow_mat('ui_pink', '#ff7ad1', '#ff4cbf', strength=1.6)
    ui_white = glow_mat('ui_white', '#ffffff', strength=1.0)
    K.rbox('ui_side', (0.48, 0.03, H - 0.5), (-W / 2 + 0.42, y, zc), r=0.08, mat=K.plastic(
        'ui_side_m', '#7a2296', '#4a1068', rough=0.2, coat=1.0, sss=0))
    for i in range(4):
        K.rbox(f'ui_dot{i}', (0.28, 0.03, 0.08), (-W / 2 + 0.42, y - 0.02, zc + 0.6 - i * 0.24), r=0.035,
               mat=ui_soft if i else ui_pink)
    cx, cz = -0.25, zc + 0.12
    K.torus('ui_ring_bg', 0.42, 0.07, (cx, y, cz), rot=(90, 0, 0), mat=K.plastic('ui_ring_bg', '#6d1d8a', rough=0.2,
                                                                                    coat=1, sss=0), scale=(1, 1, 0.5))
    arc = [(cx + 0.42 * math.cos(math.radians(a)), y - 0.03, cz + 0.42 * math.sin(math.radians(a)))
           for a in range(90, -201, -15)]
    K.tube('ui_ring', arc, 0.075, ui_pink)
    K.cyl('ui_core', 0.2, 0.04, (cx, y - 0.01, cz), rot=(90, 0, 0), mat=ui_white, bevel=0.015)
    for i, h in enumerate((0.42, 0.7, 0.55)):
        K.rbox(f'ui_bar{i}', (0.16, 0.04, h), (0.55 + i * 0.26, y - 0.01, zc - 0.25 + h / 2), r=0.06,
               mat=ui_soft if i != 1 else ui_pink)
    K.rbox('ui_btn', (0.9, 0.05, 0.22), (0.2, y - 0.02, zc - 0.65), r=0.11, mat=ui_white)
    # stand: satin neck with a hinge, soft rounded foot
    K.rbox('neck', (0.62, 0.16, Z0 + 0.5), (0, 0.32, (Z0 + 0.5) / 2 + 0.05), rot=(-8, 0, 0), r=0.07, mat=satin)
    K.cyl('hinge', 0.12, 0.7, (0, 0.36, zc - 0.25), rot=(0, 90, 0), mat=satin, bevel=0.04)
    K.rbox('foot', (1.5, 1.0, 0.12), (0, 0.22, 0.06), r=0.06, mat=foot_m)
    # app tiles popping out of the screen, overlapping the bezel
    app_tile('t1', 0.62, (-1.2, -0.42, zc + 0.78), (78, 0, -16), TILE_COLORS[1], 'bars')
    app_tile('t2', 0.72, (1.32, -0.5, zc + 0.62), (80, 6, 18), TILE_COLORS[2], 'ring')
    app_tile('t3', 0.5, (0.6, -0.55, zc + 1.18), (72, 0, 10), TILE_COLORS[0], 'note')
    # broom leaning on the right edge
    broom((1.62, -0.55, 0.0), lean_to=(1.5, -0.12, zc + H / 2 - 0.15), s=1.5)
    # dustpan of crumbs and tiles in front, left
    dustpan((-1.05, -1.0, 0.0), -38)
    app_tile('t4', 0.46, (-1.86, -0.68, 0.23), (74, 0, 22), TILE_COLORS[3], 'heart')
    app_tile('t5', 0.4, (0.1, -1.28, 0.05), (4, -3, -24), TILE_COLORS[4], 'play', depth=0.1)
    paper_ball('crumb_g', 0.12, (0.55, -1.25, 0.11), seed=3, color='#fff4c9')
    bubbles('bub', [((-2.0, -0.35, 0.7), 0.13), ((2.05, -0.95, 0.12), 0.12)])
    if holiday:
        lights_path = []
        xs = [-1.6, -1.0, -0.4, 0.2, 0.8, 1.45]
        zt_ = zc + H / 2
        for i, x in enumerate(xs):
            lights_path.append((x, -0.15, zt_ + 0.03))
            if i < len(xs) - 1:
                lights_path.append(((x + xs[i + 1]) / 2, -0.24, zt_ - 0.28 - 0.06 * (i % 2)))
        lights_path += [(1.65, -0.05, zt_ - 0.3), (1.68, -0.22, zt_ - 0.85), (1.6, -0.26, zt_ - 1.4),
                        (1.68, -0.18, zt_ - 1.8), (1.25, -0.7, 0.45), (0.75, -1.0, 0.03), (0.1, -1.1, 0.02)]
        K.fairy_lights('fl', lights_path, bulbs=38, seed=4)
        K.snow_cap('snow_top', -W / 2 + 0.06, W / 2 - 0.06, 0.0, zc + H / 2, depth=0.26, thick=0.08, seed=2)
        santa_hat('hat', 0.95, (-W / 2 + 0.4, 0.0, zc + H / 2 + 0.03), rot=(0, -14, 0))
        K.gingerbread('gb', 0.42, (1.0, -1.15, 0.34), rot=(78, 0, -10))
        K.bauble('bb1', 0.16, (-2.1, -1.0, 0.16), '#d7263d')
        K.bauble('bb2', 0.13, (2.1, -0.55, 0.13), '#e8b84a')
        K.fir_sprig('fir', 0.9, (-2.15, -0.2, 0.0), rot=(0, 0, -30))
    return dict(az=-14, el=17, target=(0, 0, 1.3), fill=0.93)


def dustpan(loc, rz):
    """A lavender dustpan: flat floor with a front lip, sloped side walls, a tall back and a long handle; it holds
    crumpled paper and broken tile chips. Built facing -Y (open front), then turned."""
    pan = K.plastic('pan', '#c9b5ff', '#6f4fe0', rough=0.22, coat=1.0, sss=0.08, axis='Z')
    lip = K.plastic('pan_lip', '#ffffff', '#e6dcff', rough=0.2, coat=1.0, sss=0.2)
    W, D = 1.25, 0.95
    parts = [K.rbox('pan_floor', (W, D, 0.07), (0, 0, 0.035), r=0.03, mat=pan),
             K.rbox('pan_lip', (W, 0.14, 0.035), (0, -D / 2 - 0.04, 0.02), r=0.015, mat=lip),
             K.rbox('pan_back', (W, 0.08, 0.46), (0, D / 2 - 0.04, 0.23), rot=(-8, 0, 0), r=0.035, mat=pan)]
    side = [(-D / 2, 0.0), (D / 2, 0.0), (D / 2, 0.46), (D / 2 - 0.15, 0.48), (-D / 2 + 0.02, 0.07), (-D / 2, 0.04)]
    for sx in (-1, 1):
        parts.append(K.extrude(f'pan_side{sx}', side, 0.07, (sx * (W / 2 - 0.035), 0, 0), rot=(90, 0, 90),
                               bevel=0.03, mat=pan))
    parts.append(K.rbox('pan_handle', (0.2, 0.9, 0.12), (0, D / 2 + 0.38, 0.58), rot=(38, 0, 0), r=0.055, mat=pan))
    parts.append(K.rbox('pan_grip', (0.22, 0.32, 0.135), (0, D / 2 + 0.62, 0.77), rot=(38, 0, 0), r=0.06, mat=lip))
    rng = random.Random(5)
    for i in range(4):
        parts.append(paper_ball(f'pb{i}', rng.uniform(0.11, 0.15), (-0.38 + 0.25 * i, rng.uniform(-0.05, 0.3), 0.17),
                                seed=i + 10, color=['#ffffff', '#ffe7f6', '#fff4c9'][i % 3]))
    chip_cols = [TILE_COLORS[0], TILE_COLORS[2], TILE_COLORS[1]]
    for i in range(3):
        parts.append(K.squircle(f'chip{i}', 0.2, 0.2, 0.06, (-0.35 + 0.33 * i, -0.22 + 0.08 * (i % 2), 0.11),
                                rot=(rng.uniform(-20, 20), rng.uniform(-20, 20), rng.uniform(0, 90)),
                                mat=K.plastic(f'chip{i}', *chip_cols[i], rough=0.25, coat=1, sss=0.1)))
    return K.group('dustpan', parts, loc, (0, 0, rz), scale=1.15)


def broom(foot, lean_to, s=1.0):
    """A broom: pale handle leaning on the monitor, a straw-yellow bristle head standing on the ground."""
    import bmesh
    import bpy
    from mathutils import Matrix, Vector
    handle_m = K.plastic('broom_handle', '#fff6fb', '#e6d2f5', rough=0.22, coat=0.9, sss=0.3)
    band_m = K.plastic('broom_band', '#9b7bf0', '#6b4bd8', rough=0.25, coat=0.9, sss=0.1)
    straw = K.plastic('broom_straw', '#ffe3a1', '#e6a64a', rough=0.5, coat=0.2, sss=0.35, lo=0.0, hi=1.0)
    f = Vector(foot)
    top = Vector(lean_to)
    axis = (top - f).normalized()
    head_len = 0.62 * s
    h0 = f + axis * (head_len - 0.04)
    K.tube('handle', [tuple(h0), tuple(top + axis * 0.05)], 0.045 * s, handle_m, smooth=False, bevel_res=6)
    for i in range(3):
        K.cyl(f'grip{i}', 0.052 * s, 0.05 * s, tuple(top - axis * (0.22 + 0.09 * i) * s),
              rot=tuple(math.degrees(v) for v in axis.to_track_quat('Z', 'Y').to_euler()), mat=band_m, bevel=0.015)
    K.sphere('handle_cap', 0.065 * s, tuple(top + axis * 0.07), mat=band_m)
    rng = random.Random(11)
    bm = bmesh.new()
    n = 90
    for i in range(n):
        u = (i + rng.random()) / n * 2 - 1
        w = rng.uniform(-1, 1)
        spread = 0.36 * s
        base = Vector((u * 0.12 * s, w * 0.05 * s, head_len * 0.75))
        tip = Vector((u * spread, w * 0.12 * s, 0.015))
        d = tip - base
        ln = d.length
        res = bmesh.ops.create_cone(bm, cap_ends=True, segments=8, radius1=0.016 * s, radius2=0.012 * s, depth=ln)
        m = Matrix.Translation((base + tip) / 2) @ d.to_track_quat('Z', 'Y').to_matrix().to_4x4()
        bmesh.ops.transform(bm, matrix=m, verts=res['verts'])
    me = bpy.data.meshes.new('bristles')
    bm.to_mesh(me)
    bm.free()
    br = bpy.data.objects.new('bristles', me)
    bpy.context.scene.collection.objects.link(br)
    K._finish(br, straw)
    collar = K.rbox('broom_collar', (0.32 * s, 0.15 * s, 0.2 * s), (0, 0, head_len * 0.78), r=0.06 * s, mat=band_m)
    stitch = K.rbox('broom_stitch', (0.34 * s, 0.16 * s, 0.035 * s), (0, 0, head_len * 0.66), r=0.015 * s,
                    mat=handle_m)
    ferrule = K.cyl('broom_ferrule', 0.06 * s, 0.16 * s, (0, 0, head_len * 0.95), mat=band_m, bevel=0.02 * s)
    q = axis.to_track_quat('Z', 'Y')
    e = K.group('broom_head', [br, collar, stitch, ferrule], tuple(f), (0, 0, 0))
    e.rotation_euler = q.to_euler()
    return e


def protection(p, holiday):
    """A thick bevelled shield with a raised rim, rivets and an embossed lock, on a two-tier scanner plinth; a key
    leans on the plinth and a green seal badge stands beside it."""
    body = K.plastic('shield', '#ff8f9c', '#cf2747', rough=0.24, coat=0.9, sss=0.08, axis='Y', lo=0.05, hi=0.95)
    face = K.plastic('face', '#ffb3bd', '#e8405e', rough=0.2, coat=1.0, sss=0.1, axis='Y')
    rim_m = K.plastic('rim', '#fff3f5', '#ffd0d8', rough=0.18, coat=1.0, sss=0.25)
    S = 1.42
    zc = 1.72
    out = [(x * S, y * S) for x, y in shield_pts()]
    K.extrude('shield', out, 0.5, (0, 0.05, zc), rot=(90, 0, 0), bevel=0.22, mat=body)
    inner = [(x * S * 0.8, y * S * 0.8 - 0.02) for x, y in shield_pts()]
    K.extrude('shield_face', inner, 0.14, (0, -0.22, zc), rot=(90, 0, 0), bevel=0.06, mat=face)
    rim = [(x, 0, y) for x, y in K.outline_offset(inner, 0.07)]
    K.tube('shield_rim', [(x, -0.29, zc + z) for x, _, z in rim], 0.05, rim_m, closed=True, smooth=False)
    rv = K.metal('rivet', '#fbe8ec', rough=0.2, coat=0.8)
    for i, (x, z) in enumerate(((-0.98, 1.08), (0.98, 1.08), (-1.15, 0.15), (1.15, 0.15))):
        K.screw(f'rivet{i}', 0.07, (x, -0.17, zc + z), rot=(90, 0, 0), mat=rv)
    padlock('lock', 1.0, (0, -0.55, zc + 0.02), (0, 0, 0), acc=p['acc'])
    # plinth with a glowing scanner ring between its tiers
    pl = K.plastic('plinth', '#fff1f3', '#f2bcc6', rough=0.2, coat=1.0, sss=0.15)
    K.lathe('plinth', [(0, 0), (1.35, 0), (1.42, 0.08), (1.35, 0.18), (1.12, 0.2), (1.1, 0.26), (1.02, 0.32),
                       (0, 0.33)], (0, 0.05, 0), mat=pl, scale=(1, 0.62, 1))
    K.torus('scan', 1.24, 0.03, (0, 0.05, 0.21), mat=glow_mat('scan_m', '#ff8fa3', strength=6.0), scale=(1, 0.62, 1))
    # props
    key_prop('key', 1.05, (-1.95, -0.75, 0.06), (0, -6, 22))
    check_badge('badge', 0.42, (1.6, -0.75, 0.46), (76, 0, -20), scallop=True)
    mini = K.plastic('mini', '#ffd6dc', '#f07a8e', rough=0.22, coat=1.0, sss=0.15, axis='Y')
    K.extrude('mini_shield', [(x * 0.32, y * 0.32) for x, y in shield_pts()], 0.12, (-1.7, 0.3, 0.36),
              rot=(82, 0, 30), bevel=0.05, mat=mini)
    bubbles('bub', [((2.0, -0.2, 1.4), 0.14), ((-1.95, 0.1, 1.6), 0.12), ((-2.25, -0.25, 0.9), 0.07)])
    if holiday:
        top = zc + 1.0 * S
        path = K.helix_path((0, 0.05, 0), 1.5, 0.55, 0.4, top - 0.05, turns=1.75, phase=-1.9, n=46, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=38, seed=6)
        K.snow_cap('snow', -1.15, 1.15, 0.05, top + 0.02, depth=0.42, thick=0.08, seed=3)
        K.gingerbread('gb', 0.42, (0.9, -1.15, 0.34), rot=(78, 0, -10))
        K.bauble('bb1', 0.16, (-0.95, -1.15, 0.16), '#e8b84a')
        K.fir_sprig('fir', 0.85, (-2.1, 0.45, 0.0), rot=(0, 0, -50))
    return dict(az=-14, el=12, target=(0, 0, 1.4), fill=0.93)


def spray_bottle(loc, rz, p):
    """A frosted green spray bottle with liquid inside, a label with a drop glyph and a white trigger head."""
    shell = K.frosted('bottle', '#bff5d9', rough=0.18, ior=1.45)
    liquid = K.glass('liquid', '#43d38f', rough=0.05, ior=1.33)
    label = K.plastic('label', '#ffffff', '#e8fbf1', rough=0.3, coat=0.8, sss=0.3)
    head = K.plastic('trigger', '#ffffff', '#dff5ea', rough=0.2, coat=1.0, sss=0.25)
    acc = K.plastic('trig_acc', p['top'], p['bot'], rough=0.22, coat=1.0, sss=0.15)
    prof = [(0, 0), (0.4, 0), (0.46, 0.06), (0.47, 0.25), (0.46, 1.2), (0.42, 1.42), (0.26, 1.6), (0.17, 1.66),
            (0.17, 1.74), (0, 1.74)]
    parts = [K.lathe('bottle', prof, (0, 0, 0), mat=shell, smooth=3)]
    parts.append(K.lathe('liquid', [(0, 0.05), (0.38, 0.05), (0.42, 0.12), (0.42, 0.85), (0, 0.85)], (0, 0, 0),
                         mat=liquid, smooth=2))
    parts.append(K.cyl('label', 0.475, 0.55, (0, 0, 0.72), mat=label, bevel=0.02, verts=96))
    drop = [(0, 0.2), (0.12, 0.02), (0.13, -0.08), (0.08, -0.16), (0, -0.18), (-0.08, -0.16), (-0.13, -0.08),
            (-0.12, 0.02)]
    parts.append(K.extrude('drop_glyph', drop, 0.06, (0, -0.49, 0.72), rot=(90, 0, 0), bevel=0.025, mat=acc,
                           smooth_curve=True))
    # cap collar with ridges
    ridge = []
    for i in range(13):
        ridge.append((0.22 + (0.015 if i % 2 else 0), 1.7 + 0.02 * i))
    parts.append(K.lathe('collar', [(0, 1.68)] + ridge + [(0, 1.96)], (0, 0, 0), mat=acc, smooth=1, steps=64))
    parts.append(K.rbox('head', (0.95, 0.34, 0.34), (0.26, 0, 2.08), rot=(0, 6, 0), r=0.13, mat=head))
    parts.append(K.cyl('nozzle', 0.09, 0.14, (0.78, 0, 2.12), rot=(0, 90, 0), mat=acc, bevel=0.03))
    parts.append(K.tube('trig', [(0.42, 0, 1.95), (0.55, 0, 1.8), (0.52, 0, 1.6)], 0.07, head))
    parts.append(K.tube('dip', [(0.05, 0, 1.7), (0.05, 0.02, 0.1)], 0.025, K.frosted('dip', '#ffffff', 0.2),
                        smooth=False))
    return K.group('spray', parts, loc, (0, 0, rz))


def cleanup(p, holiday):
    """A spray bottle, a two-layer sponge heaped with foam and a carved soap bar, under a cluster of bubbles."""
    foam_m = K.plastic('sponge', '#ffe58f', '#f2b23c', rough=0.8, coat=0.0, sss=0.3)
    K.add_bump(foam_m, 11, 0.9, 'voronoi')
    scrub = K.plastic('scrub', '#57c98c', '#1f8f5a', rough=0.75, coat=0.05, sss=0.15)
    K.add_bump(scrub, 80, 0.5)
    soap_b = K.plastic('soap_b', '#a6f2cb', '#2fb877', rough=0.1, coat=1.0, sss=0.25)
    soap_top = K.plastic('soap_top', '#f2fff8', '#bff3d8', rough=0.12, coat=1.0, sss=0.3)
    spray_bottle((-1.15, 0.4, 0.0), -20, p)
    sponge = [K.rbox('sponge', (1.8, 1.1, 0.66), (0, 0, 0.33), r=0.18, mat=foam_m),
              K.rbox('scrub', (1.8, 1.1, 0.22), (0, 0, 0.75), r=0.09, mat=scrub)]
    K.group('sponge_g', sponge, (0.75, 0.25, 0), (0, 0, 12))
    soap_parts = [K.rbox('soap', (1.4, 0.9, 0.5), (0, 0, 0.25), r=0.24, mat=soap_b),
                  K.rbox('soap_plate', (1.0, 0.58, 0.06), (0, 0, 0.5), r=0.03, mat=soap_top),
                  K.tube('soap_wave', [(-0.3, 0.0, 0.54), (-0.15, 0.1, 0.54), (0.0, -0.02, 0.54), (0.15, 0.1, 0.54),
                                       (0.3, 0.0, 0.54)], 0.035, soap_b)]
    K.group('soap_g', soap_parts, (-0.2, -0.8, 0), (0, 0, -14))
    foam = K.plastic('foam', '#ffffff', rough=0.35, coat=0.3, sss=0.6)
    rng = random.Random(4)
    balls = [(0.75 + rng.uniform(-0.6, 0.55), 0.25 + rng.uniform(-0.35, 0.3), 0.88 + rng.uniform(0, 0.08),
              rng.uniform(0.1, 0.19)) for _ in range(16)]
    balls += [(-0.2 + rng.uniform(-0.35, 0.3), -0.8 + rng.uniform(-0.15, 0.15), 0.56, rng.uniform(0.07, 0.12))
              for _ in range(5)]
    K.blobs('foam', balls, foam, resolution=0.014)
    bubbles('bub', [((0.3, -0.45, 1.3), 0.4), ((0.95, -0.3, 1.82), 0.27), ((-0.35, -0.6, 1.95), 0.2),
                    ((1.6, -0.25, 1.3), 0.2), ((0.45, -0.55, 2.3), 0.13), ((-0.75, -0.85, 1.25), 0.15),
                    ((1.75, -0.75, 0.2), 0.2), ((-1.75, -0.7, 0.13), 0.13), ((1.2, -1.05, 0.09), 0.09),
                    ((1.35, -0.6, 2.25), 0.1), ((-0.1, -0.85, 0.85), 0.09)])
    drop = K.glass('drop', '#ffffff', rough=0.02, ior=1.33)
    for i, (x, y) in enumerate([(-1.3, -1.15), (0.6, -1.25), (2.0, 0.1), (-0.95, -0.55)]):
        K.sphere(f'drop{i}', 0.08, (x, y, 0.035), scale=(1, 1, 0.45), mat=drop)
    if holiday:
        path = K.helix_path((0.3, 0.1, 0), 1.5, 1.05, 0.1, 1.0, turns=1.3, phase=-2.4, n=40, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=32, seed=2)
        K.gingerbread('gb', 0.42, (-1.85, -0.5, 0.34), rot=(80, 0, 20))
        K.bauble('bb1', 0.17, (2.0, -0.95, 0.17), '#d7263d')
        K.candy_cane('cc', 0.85, (1.7, 0.75, 0.05), rot=(0, -62, -40))
        K.fir_sprig('fir', 0.8, (-2.0, 0.9, 0.0), rot=(0, 0, -30))
        santa_hat('hat', 0.45, (-1.05, 0.45, 2.2), rot=(0, -10, 0))
    return dict(az=-20, el=18, target=(0, 0, 1.0), fill=0.93)


def rocket(name, s, loc, rot):
    """A white rocket with a lavender nose, a glass porthole, three fins and a small flame."""
    white = K.plastic(name + '_w', '#ffffff', '#e7e2ff', rough=0.2, coat=1.0, sss=0.3)
    nose = K.plastic(name + '_n', '#ff9fc0', '#ee5b8f', rough=0.2, coat=1.0, sss=0.15)
    fin_m = K.plastic(name + '_f', '#b3a6ff', '#6a54ea', rough=0.22, coat=1.0, sss=0.15)
    metal = K.metal(name + '_rim', '#e8e4f2', rough=0.18, coat=0.5)
    prof = [(0, 0), (0.2, 0), (0.28, 0.12), (0.33, 0.45), (0.33, 0.85), (0.28, 1.15), (0.0, 1.45)]
    parts = [K.lathe(name, [(r * s, z * s) for r, z in prof[:5]] + [(0.32 * s, 0.9 * s), (0, 0.9 * s)], mat=white,
                     smooth=3)]
    parts.append(K.lathe(name + '_nose', [(0, 0.86 * s), (0.322 * s, 0.86 * s), (0.3 * s, 1.08 * s),
                                          (0.18 * s, 1.32 * s), (0, 1.45 * s)], mat=nose, smooth=3))
    parts.append(K.torus(name + '_band', 0.332 * s, 0.025 * s, (0, 0, 0.87 * s), mat=metal))
    parts.append(K.torus(name + '_port', 0.12 * s, 0.035 * s, (0, -0.325 * s, 0.62 * s), rot=(90, 0, 0), mat=metal))
    parts.append(K.sphere(name + '_glass', 0.1 * s, (0, -0.31 * s, 0.62 * s), scale=(1, 0.5, 1),
                          mat=K.glass(name + '_g', '#cfe6ff', 0.03, 1.45)))
    parts.append(K.sphere(name + '_in', 0.09 * s, (0, -0.28 * s, 0.62 * s), scale=(1, 0.4, 1),
                          mat=K.plastic(name + '_in', '#7ab8ff', '#3a6fe0', rough=0.3, coat=1, sss=0)))
    fin = [(0.2, 0.05), (0.62, -0.12), (0.6, 0.12), (0.3, 0.5), (0.2, 0.5)]
    for k in range(3):
        a = 90 + 120 * k
        parts.append(K.extrude(f'{name}_fin{k}', [(x * s, y * s) for x, y in fin], 0.08 * s, (0, 0, 0),
                               rot=(90, 0, a), bevel=0.03 * s, mat=fin_m))
    parts.append(K.cyl(name + '_nozzle', 0.16 * s, 0.14 * s, (0, 0, -0.05 * s), mat=metal, bevel=0.03 * s))
    flame_o = K.lathe(name + '_flame', [(0, 0.0), (0.13, -0.08), (0.12, -0.25), (0.05, -0.5), (0, -0.6)],
                      mat=K.emissive(name + '_fl', '#ffc35a', 9.0), smooth=3, scale=(s, s, s))
    flame_i = K.lathe(name + '_flame2', [(0, 0.0), (0.07, -0.06), (0.06, -0.18), (0, -0.32)],
                      mat=K.emissive(name + '_fl2', '#fff4d6', 14.0), smooth=3, scale=(s, s, s))
    flame_o.location.z = -0.1 * s
    flame_i.location.z = -0.1 * s
    parts += [flame_o, flame_i]
    return K.group(name + '_g', parts, loc, rot)


def performance(p, holiday):
    """A stopwatch-style gauge with a deep bezel, ticks, a coloured speed band and a glass cover, a yellow bolt
    leaning on it and a rocket lifting off from a puff of smoke."""
    body = K.plastic('gauge', p['top'], p['bot'], rough=0.24, coat=1.0, sss=0.12, axis='Z', lo=0.05, hi=0.95)
    face_m = K.plastic('face', '#ffffff', '#e4defd', rough=0.2, coat=1.0, sss=0.3, axis='Z')
    tick_m = K.plastic('tick', '#8b7ee8', rough=0.3, coat=0.6, sss=0.1)
    needle_m = K.plastic('needle', '#ff8fa8', '#ec4f74', rough=0.2, coat=1.0, sss=0.15)
    metal = K.metal('hub', '#efeaff', rough=0.16, coat=0.6)
    R = 1.3
    zc = 1.62
    gy = 0.1
    prof = [(0, -0.3), (1.2, -0.3), (1.42, -0.2), (1.5, 0.02), (1.44, 0.2), (1.3, 0.3), (1.18, 0.26), (1.12, 0.12),
            (1.08, 0.0), (0, 0.0)]
    K.lathe('gauge', prof, (0, gy, zc), rot=(90, 0, 0), mat=body, smooth=4)
    K.cyl('face', 1.09, 0.04, (0, gy - 0.01, zc), rot=(90, 0, 0), mat=face_m, bevel=0.015)
    y = gy - 0.04
    a0, a1 = 215, -35
    for i in range(25):
        a = math.radians(a0 + (a1 - a0) * i / 24)
        big = i % 4 == 0
        rr = R * (0.66 if big else 0.69)
        K.rbox(f'tick{i}', (0.05 if big else 0.03, 0.03, 0.17 if big else 0.08),
               (rr * math.cos(a), y, zc + rr * math.sin(a)), rot=(0, 90 - math.degrees(a), 0), r=0.012, mat=tick_m)
    cols = [('#8fe3b9', '#3fbf82'), ('#ffe39a', '#f2b544'), ('#ff9fb4', '#ec5b7c')]
    for k in range(3):
        s0 = a0 + (a1 - a0) * k / 3 + 1.5
        s1 = a0 + (a1 - a0) * (k + 1) / 3 - 1.5
        pts = [(R * 0.78 * math.cos(math.radians(s0 + (s1 - s0) * t / 12)), y,
                zc + R * 0.78 * math.sin(math.radians(s0 + (s1 - s0) * t / 12))) for t in range(13)]
        K.tube(f'band{k}', pts, 0.05, K.plastic(f'band{k}', *cols[k], rough=0.22, coat=1.0, sss=0.15))
    # readout pill under the hub
    K.rbox('readout', (0.62, 0.04, 0.22), (0, y - 0.01, zc - 0.55), r=0.1, mat=glow_mat('readout', '#b3a6ff',
                                                                                        strength=0.8))
    for i in range(3):
        K.rbox(f'digit{i}', (0.1, 0.03, 0.12), (-0.16 + 0.16 * i, y - 0.035, zc - 0.55), r=0.03,
               mat=white_glyph_mat())
    L = R * 0.7
    needle = [(0, -0.07), (L, -0.018), (L + 0.02, 0), (L, 0.018), (0, 0.07), (-0.2, 0.035), (-0.2, -0.035)]
    K.extrude('needle', needle, 0.06, (0, y - 0.07, zc), rot=(90, -18, 0), bevel=0.025, mat=needle_m)
    K.cyl('hub', 0.17, 0.12, (0, y - 0.1, zc), rot=(90, 0, 0), mat=metal, bevel=0.05)
    K.cyl('hubcap', 0.08, 0.06, (0, y - 0.16, zc), rot=(90, 0, 0), mat=needle_m, bevel=0.025)
    K.lathe('dome', [(0, 0.0), (1.1, 0.0), (1.1, 0.03), (0.8, 0.14), (0, 0.2)], (0, gy - 0.02, zc), rot=(90, 0, 0),
            mat=K.glass('dome', '#ffffff', 0.02, 1.45), smooth=3, subj=False)
    # stopwatch crown and side buttons
    K.cyl('crown_neck', 0.13, 0.25, (0, gy, zc + R + 0.28), mat=metal, bevel=0.04)
    K.lathe('crown', [(0, 0), (0.26, 0), (0.3, 0.06), (0.3, 0.16), (0.26, 0.22), (0, 0.22)],
            (0, gy, zc + R + 0.38), mat=body, smooth=2)
    for side in (-1, 1):
        a = math.radians(90 + side * 42)
        K.cyl(f'btn{side}', 0.11, 0.24, (1.48 * math.cos(a), gy, zc + 1.48 * math.sin(a)),
              rot=(0, 90 - math.degrees(a), 0), mat=metal, bevel=0.035)
    # foot
    foot = K.plastic('foot', '#d6cdff', '#8f7ff0', rough=0.22, coat=1.0, sss=0.2)
    K.lathe('foot', [(0, 0), (1.05, 0), (1.12, 0.07), (1.02, 0.16), (0.5, 0.2), (0.38, 0.4), (0, 0.42)],
            (0, gy + 0.05, 0), mat=foot, scale=(1, 0.6, 1))
    # bolt leaning on the right
    bolt_m = K.plastic('bolt', '#ffe46a', '#f0901a', rough=0.18, coat=1.0, sss=0.1, axis='Y')
    bolt = [(0.12, 0.7), (-0.34, -0.06), (-0.04, -0.06), (-0.18, -0.7), (0.36, 0.12), (0.05, 0.12), (0.24, 0.7)]
    K.extrude('bolt', bolt, 0.26, (1.7, -0.5, 0.78), rot=(84, 10, -20), bevel=0.09, mat=bolt_m)
    # rocket lifting off on the left, from a cloud of smoke
    rocket('rk', 1.05, (-1.75, -0.45, 0.55), (0, -22, 10))
    smoke = K.plastic('smoke', '#ffffff', '#ece8ff', rough=0.5, coat=0.1, sss=0.6)
    rng = random.Random(7)
    puff = [(-1.6 + rng.uniform(-0.45, 0.45), -0.5 + rng.uniform(-0.25, 0.25), rng.uniform(0.08, 0.2),
             rng.uniform(0.16, 0.26)) for _ in range(9)]
    K.blobs('smoke', puff, smoke, resolution=0.02)
    bubbles('bub', [((2.1, 0.0, 1.8), 0.12), ((-2.15, -0.1, 2.1), 0.09)])
    if holiday:
        path = K.helix_path((0, 0.1, 0), 1.6, 0.55, 0.4, 2.9, turns=1.6, phase=-2.0, n=48, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=36, seed=9)
        K.snow_arc('snow', (0, gy, zc), 1.48, 32, 70, thick=0.08, depth=0.45, seed=6)
        K.snow_arc('snow2', (0, gy, zc), 1.48, 110, 148, thick=0.08, depth=0.45, seed=7)
        K.gingerbread('gb', 0.4, (0.85, -1.0, 0.32), rot=(80, 0, -12))
        K.bauble('bb1', 0.15, (-0.75, -1.05, 0.15), '#d7263d')
        K.fir_sprig('fir', 0.8, (1.4, 0.6, 0.0), rot=(0, 0, 200))
    return dict(az=-14, el=12, target=(0, 0, 1.45), fill=0.93)


def applications(p, holiday):
    """An open carton with four flaps, a label and packing tape, full of app tiles; more tiles fly in and lie
    around it."""
    box_m = K.plastic('box', '#8fd0ff', '#2a7fd6', rough=0.28, coat=0.8, sss=0.08, axis='Z', lo=0.0, hi=1.0)
    flap_m = K.plastic('flap', '#b2dcff', '#4794e4', rough=0.28, coat=0.8, sss=0.08, axis='Z')
    inner = K.plastic('box_in', '#7fbff0', '#3f8fd8', rough=0.35, coat=0.4, sss=0.1)
    tape = K.plastic('tape', '#fff7e0', '#f5e2b0', rough=0.15, coat=1.0, sss=0.3)
    w, d, h = 2.5, 1.6, 1.05
    open_box('box', w, d, h, 0.1, box_m, (0, 0.1, 0), (0, 0, 0))
    K.rbox('box_floor', (w - 0.22, d - 0.22, 0.05), (0, 0.1, 0.14), r=0.02, mat=inner)
    hinged('flap_f', (w - 0.06, 0.07, 0.62), (0, 0.1 - d / 2 + 0.035, h), (128, 0, 0), flap_m)
    hinged('flap_b', (w - 0.06, 0.07, 0.62), (0, 0.1 + d / 2 - 0.035, h), (-22, 0, 0), flap_m)
    hinged('flap_l', (0.07, d - 0.08, 0.55), (-w / 2 + 0.035, 0.1, h), (0, -118, 0), flap_m)
    hinged('flap_r', (0.07, d - 0.08, 0.55), (w / 2 - 0.035, 0.1, h), (0, 112, 0), flap_m)
    # label on the front with a 2x2 grid mark, and a strip of tape over the left flap edge
    K.rbox('label', (0.95, 0.04, 0.48), (0.45, 0.1 - d / 2 - 0.035, 0.48), r=0.06,
           mat=K.plastic('label', '#ffffff', '#eaf4ff', rough=0.3, coat=0.8, sss=0.25))
    for i in range(4):
        K.rbox(f'lbl{i}', (0.13, 0.03, 0.13), (0.2 + (i % 2) * 0.17, 0.1 - d / 2 - 0.06, 0.56 - (i // 2) * 0.17),
               r=0.04, mat=K.plastic(f'lbl{i}', TILE_COLORS[i][1], rough=0.25, coat=1, sss=0.1))
    for i in range(2):
        K.rbox(f'lbl_ln{i}', (0.3 - 0.1 * i, 0.03, 0.05), (0.72, 0.1 - d / 2 - 0.06, 0.58 - 0.13 * i), r=0.02,
               mat=K.plastic('lbl_ln', '#9fc6ea', rough=0.3, coat=0.6, sss=0))
    K.rbox('tape', (0.34, 0.03, 0.62), (-0.7, 0.1 - d / 2 - 0.03, h - 0.25), r=0.012, mat=tape)
    tiles = [(-0.68, 0.35, 1.38, (-8, 0, -16), 0, 'note'), (0.08, 0.42, 1.6, (-4, 0, 3), 2, 'ring'),
             (0.75, 0.32, 1.34, (-10, 0, 16), 1, 'bars'), (-0.32, -0.05, 1.12, (8, 0, -8), 3, 'heart'),
             (0.45, -0.06, 1.1, (10, 0, 10), 4, 'play')]
    for i, (x, y, z, r, c, g) in enumerate(tiles):
        app_tile(f'tile{i}', 0.76 if i < 3 else 0.64, (x, y, z), (90 + r[0], r[1], r[2]), TILE_COLORS[c], g)
    app_tile('tile_fly', 0.58, (1.55, -0.3, 2.25), (70, 10, 28), TILE_COLORS[5], 'cloud')
    app_tile('tile_fly2', 0.44, (-1.45, -0.2, 2.15), (74, -8, -24), TILE_COLORS[4], 'grid')
    app_tile('tile_g1', 0.56, (-1.75, -0.85, 0.28), (74, 0, 22), TILE_COLORS[5], 'circle')
    app_tile('tile_g2', 0.5, (1.55, -1.05, 0.06), (2, 0, -18), TILE_COLORS[1], 'note', depth=0.11)
    app_tile('tile_g3', 0.42, (2.0, -0.45, 0.24), (76, 0, -30), TILE_COLORS[3], 'play')
    bubbles('bub', [((2.05, 0.3, 0.9), 0.12), ((-2.1, -0.25, 1.0), 0.09)])
    if holiday:
        path = K.helix_path((0, 0.1, 0), 1.45, 0.95, 0.12, 1.0, turns=1.15, phase=-2.6, n=40, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=32, seed=5)
        K.snow_cap('snow_b', -1.2, 1.2, 0.1 + d / 2, h + 0.01, depth=0.12, thick=0.05, seed=9)
        K.gingerbread('gb', 0.4, (0.75, -1.25, 0.32), rot=(80, 0, -10))
        K.bauble('bb1', 0.15, (-0.85, -1.2, 0.15), '#d7263d')
        K.bauble('bb2', 0.11, (-0.4, -1.3, 0.11), '#e8b84a')
        K.fir_sprig('fir', 0.85, (-2.0, 0.7, 0.0), rot=(0, 0, -40))
    return dict(az=-18, el=18, target=(0, 0, 1.0), fill=0.93)


def folder(name, w, h, d, col, loc, rot, papers=2, photo=False, tab_left=True):
    """An upright file folder: back plate with a tab, papers with text lines peeking out, a front cover."""
    back_m = K.plastic(name + '_bm', col[1], col[2], rough=0.26, coat=0.9, sss=0.12, axis='Y')
    front_m = K.plastic(name + '_fm', col[0], col[1], rough=0.24, coat=1.0, sss=0.12, axis='Y')
    paper_m = K.plastic('paper', '#ffffff', '#eef0f6', rough=0.4, coat=0.3, sss=0.2)
    line_m = K.plastic(name + '_ln', col[2], rough=0.3, coat=0.4, sss=0.1)
    tx = (-w / 2 + w * 0.2) if tab_left else (w / 2 - w * 0.2)
    parts = [K.rbox(name + '_back', (w, d, h), (0, 0, h / 2), r=min(0.1, d * 0.48), mat=back_m),
             K.rbox(name + '_tab', (w * 0.36, d, 0.42), (tx, 0, h + 0.02), r=min(0.1, d * 0.48), mat=back_m)]
    for i in range(papers):
        ph = h * (0.98 - 0.06 * i) + 0.1
        y = -d / 2 - 0.03 - 0.04 * i
        sx = (0.05 if i % 2 else -0.04) * w
        tilt = -3 if i % 2 else 2.5
        parts.append(K.rbox(f'{name}_p{i}', (w * (0.86 - 0.05 * i), 0.025, ph), (sx, y, ph / 2 + 0.06),
                            rot=(0, tilt, 0), r=0.012, mat=paper_m))
        for j in range(4):
            parts.append(K.rbox(f'{name}_p{i}l{j}', (w * (0.55 - 0.12 * (j % 2)), 0.012, 0.045),
                                (sx - 0.1 * w, y - 0.018, ph - 0.1 - 0.1 * j), rot=(0, tilt, 0), r=0.01, mat=line_m))
    yf = -d / 2 - 0.07 - 0.04 * papers - d / 2
    parts.append(K.rbox(name + '_front', (w, d, h * 0.72), (0, yf, h * 0.36), rot=(-5, 0, 0), r=min(0.1, d * 0.48),
                        mat=front_m))
    # a lighter rolled lip along the front cover's top edge, and a small label slot
    parts.append(K.rbox(name + '_lip', (w - 0.04, d + 0.03, 0.07), (0, yf - 0.06 * math.sin(math.radians(5)) * 0,
                                                                       h * 0.72 - 0.03), rot=(-5, 0, 0), r=0.03,
                        mat=K.plastic(name + '_lp', col[0], rough=0.2, coat=1.0, sss=0.1)))
    parts.append(K.rbox(name + '_slot', (w * 0.3, 0.03, 0.14), (w * 0.22, yf - d / 2 - 0.01, h * 0.5),
                        rot=(-5, 0, 0), r=0.05, mat=K.plastic(name + '_sl', '#ffffff', rough=0.3, coat=0.8,
                                                               sss=0.25)))
    if photo:
        frame_m = K.plastic('photo_f', '#ffffff', rough=0.3, coat=0.7, sss=0.15)
        sky = K.plastic('photo_p', '#ffd9a0', '#7ec4ff', rough=0.2, coat=0.9, sss=0.1)
        hill = K.plastic('photo_h', '#7fe0ae', '#27ad6c', rough=0.25, coat=0.9, sss=0.1)
        sun = K.plastic('photo_s', '#fff6d8', rough=0.2, coat=0.6, sss=0.2)
        ph_parts = [K.rbox(name + '_ph', (0.8, 0.035, 0.66), (0, 0, 0), r=0.025, mat=frame_m),
                    K.rbox(name + '_pp', (0.66, 0.02, 0.5), (0, -0.02, 0.04), r=0.012, mat=sky),
                    K.extrude(name + '_hill', [(-0.33, -0.21), (-0.1, 0.05), (0.05, -0.06), (0.2, 0.1), (0.33, -0.04),
                                               (0.33, -0.21)], 0.02, (0, -0.035, 0.04), rot=(90, 0, 0),
                              bevel=0.008, mat=hill),
                    K.sphere(name + '_sun', 0.07, (-0.16, -0.04, 0.18), scale=(1, 0.3, 1), mat=sun)]
        parts.append(K.group(name + '_photo', ph_parts, (w * 0.18, yf - 0.1, h * 0.72 + 0.1), (0, -12, 0)))
    return K.group(name + '_g', parts, loc, rot)


def clutter(p, holiday):
    """Three fanned file folders stuffed with papers, a photo print and a sticky note, with clips and a crumpled
    page on the floor."""
    cols = [('#86eadb', '#22b0a0', '#0f8478'), ('#dcd2ff', '#a994f2', '#7a5fe0'), ('#9fd6ff', '#4ea6ee', '#2a7ad8')]
    folder('f1', 2.0, 1.7, 0.16, cols[2], (0.75, 0.75, 0.0), (0, 0, 14), papers=1, tab_left=False)
    folder('f2', 2.05, 1.85, 0.16, cols[1], (-0.55, 0.35, 0.0), (0, 0, -10), papers=2)
    folder('f3', 2.25, 1.62, 0.18, cols[0], (0.1, -0.3, 0.0), (0, 0, 3), papers=2, photo=True)
    # sticky note on the front folder
    note = K.plastic('note', '#fff3a6', '#ffd95a', rough=0.35, coat=0.4, sss=0.3)
    K.rbox('note', (0.5, 0.03, 0.5), (-0.55, -0.68, 0.75), rot=(-5, 0, 8), r=0.02, mat=note)
    for j in range(3):
        K.rbox(f'note_l{j}', (0.3 - 0.06 * (j % 2), 0.012, 0.035), (-0.57, -0.705, 0.85 - 0.1 * j), rot=(-5, 0, 8),
               r=0.012, mat=K.plastic('note_ln', '#e7b33a', rough=0.3, coat=0.3, sss=0))
    # binder clip on the front folder's top edge
    clip_b = K.plastic('binder', '#2f3a5c', '#1d2440', rough=0.2, coat=1.0, sss=0)
    clip_m = K.metal('clip', '#eceaf6', rough=0.15)
    K.rbox('binder', (0.36, 0.26, 0.2), (0.85, -0.42, 1.24), rot=(-5, 0, 0), r=0.06, mat=clip_b)
    for side in (-1, 1):
        K.tube(f'bind_w{side}', [(0.85 + side * 0.12, -0.42 + side * 0.08, 1.3), (0.85 + side * 0.13,
                                                                                  -0.42 + side * 0.2, 1.55),
                                 (0.85, -0.42 + side * 0.22, 1.62), (0.85 - side * 0.13, -0.42 + side * 0.2, 1.55),
                                 (0.85 - side * 0.12, -0.42 + side * 0.08, 1.3)], 0.022, clip_m)
    # paper clips and a crumpled page on the floor
    clip = [(0, 0), (0.5, 0), (0.56, 0.06), (0.5, 0.12), (0.06, 0.12), (0.02, 0.09), (0.06, 0.04), (0.42, 0.04)]
    K.tube('clip', [(x * 1.3 - 1.75, y * 1.3 - 1.0, 0.025) for x, y in clip], 0.024, clip_m)
    K.tube('clip2', [(-x * 1.1 + 1.35, y * 1.1 - 1.25, 0.022) for x, y in clip], 0.022,
           K.metal('clip2', '#ffd27a', rough=0.18))
    paper_ball('crumple', 0.24, (1.75, -0.75, 0.22), seed=4)
    doc_m = K.plastic('doc', '#ffffff', '#eef0f6', rough=0.4, coat=0.3, sss=0.2)
    K.rbox('doc', (0.75, 0.95, 0.03), (-1.55, -0.55, 0.015), rot=(0, 0, 24), r=0.02, mat=doc_m)
    for j in range(4):
        K.rbox(f'doc_l{j}', (0.45 - 0.1 * (j % 2), 0.05, 0.012), (0, 0.25 - 0.14 * j, 0.035),
               r=0.012, mat=K.plastic('doc_ln', '#a8d8ff', rough=0.3, coat=0.3, sss=0), subj=True)
        o = K.SUBJECT[-1]
        o.location = (-1.55 + o.location.x, -0.55 + o.location.y, 0.035)
    # a loose page floating out of the back folder
    K.rbox('loose', (0.7, 0.025, 0.9), (-1.3, 0.15, 1.75), rot=(8, -20, -14), r=0.015,
           mat=K.plastic('loose', '#ffffff', '#e9f3ff', rough=0.4, coat=0.3, sss=0.2))
    bubbles('bub', [((-2.0, -0.6, 0.14), 0.14), ((2.1, -0.2, 0.95), 0.1)])
    if holiday:
        path = K.helix_path((0.1, 0.25, 0), 1.5, 0.95, 0.15, 1.85, turns=1.4, phase=-2.2, n=44, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=34, seed=8)
        K.snow_cap('snow1', -1.45, -0.15, 0.5, 2.0, depth=0.2, thick=0.07, seed=5)
        K.snow_cap('snow2', -0.0, 1.5, 0.95, 1.72, depth=0.2, thick=0.06, seed=6)
        K.gingerbread('gb', 0.4, (-0.55, -1.2, 0.32), rot=(80, 0, 12))
        K.bauble('bb1', 0.16, (2.05, -1.1, 0.16), '#d7263d')
        K.fir_sprig('fir', 0.8, (-2.0, 1.0, 0.0), rot=(0, 0, -30))
    return dict(az=-16, el=16, target=(0, 0, 1.0), fill=0.93)


def sector(name, r0, r1, a0, a1, h, mat, z=0.0):
    n = max(6, int(abs(a1 - a0) / 4))
    pts = [(r1 * math.cos(math.radians(a0 + (a1 - a0) * i / n)), r1 * math.sin(math.radians(a0 + (a1 - a0) * i / n)))
           for i in range(n + 1)]
    pts += [(r0 * math.cos(math.radians(a1 - (a1 - a0) * i / n)), r0 * math.sin(math.radians(a1 - (a1 - a0) * i / n)))
            for i in range(n + 1)]
    return K.extrude(name, pts, h, (0, 0, z + h / 2), bevel=min(0.05, h * 0.4, (r1 - r0) * 0.3), mat=mat)


def lens(p, holiday):
    """A big magnifier over a stepped sunburst disk chart on a soft round tray, with a few data blocks lifted off
    the chart."""
    pal = [('#fff1d6', '#ffcf80'), ('#ffc94a', '#ee9010'), ('#ffa040', '#e2620e'), ('#ffdc80', '#f2aa2a'),
           ('#ff8f5a', '#de5222')]
    mats = [K.plastic(f'ring{i}', a, b, rough=0.22, coat=1.0, sss=0.04) for i, (a, b) in enumerate(pal)]
    tray = K.plastic('tray', '#fff6e8', '#f3d9b4', rough=0.22, coat=1.0, sss=0.2)
    K.lathe('tray', [(0, 0), (2.0, 0), (2.08, 0.07), (2.02, 0.16), (1.92, 0.18), (0, 0.18)], (0, 0, 0), mat=tray)
    rng = random.Random(3)
    base = 0.18
    K.lathe('core', [(0, base), (0.44, base), (0.46, base + 0.6), (0.36, base + 0.72), (0, base + 0.74)], (0, 0, 0),
            mat=mats[0])
    K.cyl('core_cap', 0.22, 0.05, (0, 0, base + 0.75), mat=glow_mat('core_glow', '#fff4dc', strength=1.0),
          bevel=0.02)
    rings = [(0.5, 0.9, 4, 0.5), (0.95, 1.35, 7, 0.32), (1.4, 1.8, 11, 0.2)]
    for ri, (r0, r1, n, h) in enumerate(rings):
        a = rng.uniform(0, 40)
        for k in range(n):
            a1 = a + 360 / n - 3.0
            hh = h * rng.uniform(0.7, 1.35)
            sector(f's{ri}_{k}', r0, r1, a, a1, hh, mats[1 + (k + ri) % 4], z=base)
            a = a1 + 3.0
    # lifted data blocks
    for i, (x, y, z, s, c) in enumerate(((1.45, -0.9, 1.25, 0.3, 1), (1.9, -0.3, 1.75, 0.22, 4),
                                         (-1.75, -0.6, 1.1, 0.24, 2))):
        K.rbox(f'blk{i}', (s, s, s), (x, y, z), rot=(rng.uniform(10, 40), rng.uniform(10, 40), rng.uniform(0, 60)),
               r=s * 0.22, mat=mats[c])
    # magnifier, built lying in XY with the handle along +X, then tilted towards the camera
    rim_m = K.plastic('rim', '#ffffff', '#f1e6ff', rough=0.18, coat=1.0, sss=0.2)
    handle_m = K.plastic('handle', '#ffb060', '#d8640c', rough=0.22, coat=1.0, sss=0.12)
    grip_m = K.plastic('grip', '#5a3a8c', '#3a2264', rough=0.35, coat=0.6, sss=0)
    metal = K.metal('ferrule', '#f4ecdf', rough=0.2, coat=0.5)
    lens_m = K.glass('lens', '#fff6ea', 0.04, 1.3, thin=True)
    parts = [K.torus('mg_rim', 0.95, 0.15, (0, 0, 0), mat=rim_m, scale=(1, 1, 0.85)),
             K.torus('mg_rim_in', 0.82, 0.03, (0, 0, 0.09), mat=metal),
             K.cyl('mg_glass', 0.9, 0.05, (0, 0, 0), mat=lens_m, bevel=0.02),
             K.cyl('mg_neck', 0.16, 0.36, (1.2, 0, 0), rot=(0, 90, 0), mat=metal, bevel=0.05),
             K.lathe('mg_handle', [(0, 0), (0.17, 0), (0.2, 0.15), (0.19, 0.9), (0.16, 1.1), (0, 1.12)],
                     (1.36, 0, 0), rot=(0, 90, 0), mat=handle_m, smooth=3)]
    for i in range(3):
        parts.append(K.torus(f'mg_grip{i}', 0.19, 0.035, (1.9 + 0.17 * i, 0, 0), rot=(0, 90, 0), mat=grip_m))
    K.group('mg', parts, (-0.35, -0.75, 1.35), (30, 8, -30), scale=0.9)
    bubbles('bub', [((-2.1, -0.4, 0.5), 0.12), ((2.15, 0.5, 0.45), 0.1)])
    if holiday:
        path = K.helix_path((0, 0, 0), 2.05, 2.05, 0.12, 0.45, turns=1.0, phase=-2.4, n=44, wobble=0.04)
        K.fairy_lights('fl', path, bulbs=34, seed=1)
        K.snow_cap('snow', -0.32, 0.32, 0.0, base + 0.76, depth=0.6, thick=0.08, seed=2, count=6)
        K.gingerbread('gb', 0.42, (1.3, -1.55, 0.34), rot=(80, 0, -24))
        K.bauble('bb1', 0.16, (-0.6, -1.95, 0.16), '#d7263d')
        K.fir_sprig('fir', 0.85, (-2.2, 1.0, 0.0), rot=(0, 0, -20))
    return dict(az=-12, el=26, target=(0, 0, 0.8), fill=0.93)


def gear(name, R, teeth, depth, mat, loc, rot, hub_mat=None):
    pts = []
    for i in range(teeth * 4):
        a = 2 * math.pi * i / (teeth * 4)
        r = R if (i % 4) in (1, 2) else R * 0.8
        pts.append((r * math.cos(a), r * math.sin(a)))
    g = K.extrude(name, pts, depth, (0, 0, 0), bevel=depth * 0.3, mat=mat)
    hm = hub_mat or K.plastic(name + '_h', '#ffffff', rough=0.25, coat=1.0, sss=0.3)
    hub = K.cyl(name + '_hub', R * 0.34, depth * 1.2, (0, 0, 0), mat=hm, bevel=depth * 0.2)
    hole = K.cyl(name + '_hole', R * 0.13, depth * 1.3, (0, 0, 0.01), mat=mat, bevel=depth * 0.05)
    parts = [g, hub, hole]
    for k in range(5):
        a = 2 * math.pi * k / 5
        parts.append(K.cyl(f'{name}_win{k}', R * 0.09, depth * 1.05, (R * 0.56 * math.cos(a), R * 0.56 * math.sin(a),
                                                                      0.005), mat=hm, bevel=depth * 0.05))
    return K.group(name + '_g', parts, loc, rot)


def knob(name, r, loc, mat, cap_mat, mark_mat):
    """A ribbed rotary knob (local +Z = top)."""
    pts = []
    for i in range(96):
        a = 2 * math.pi * i / 96
        rr = r * (1 + 0.04 * math.cos(24 * a))
        pts.append((rr * math.cos(a), rr * math.sin(a)))
    parts = [K.extrude(name, pts, r * 0.7, (0, 0, r * 0.35), bevel=r * 0.12, mat=mat),
             K.cyl(name + '_cap', r * 0.8, r * 0.16, (0, 0, r * 0.72), mat=cap_mat, bevel=r * 0.07),
             K.rbox(name + '_mark', (r * 0.12, r * 0.5, r * 0.08), (0, r * 0.42, r * 0.8), r=r * 0.05, mat=mark_mat)]
    return K.group(name + '_g', parts, loc)


def wrench(name, s, loc, rot, mat):
    """An open-ended wrench lying flat (local XY), head at the origin, handle along +X."""
    pts = []
    for i in range(41):
        a = math.radians(35 + 290 * i / 40)
        pts.append((0.34 * math.cos(a) * s, 0.34 * math.sin(a) * s))
    # jaw: notch cut back in towards the centre
    pts = [(0.12 * s, -0.11 * s), (0.12 * s, 0.11 * s)] + [pts[0]] + pts[1:-1] + [pts[-1]]
    head = K.extrude(name + '_head', [(x, y) for x, y in reversed(pts)], 0.12 * s, (0, 0, 0), bevel=0.04 * s, mat=mat)
    handle = K.rbox(name + '_handle', (1.5 * s, 0.24 * s, 0.1 * s), (-1.0 * s, 0, 0), r=0.05 * s, mat=mat)
    ring = K.torus(name + '_ring', 0.17 * s, 0.07 * s, (-1.82 * s, 0, 0), mat=mat, scale=(1, 1, 0.75))
    return K.group(name + '_g', [head, handle, ring], loc, rot)


def tweaks(p, holiday):
    """A tilted control console with sliders, toggles, knobs, LEDs and screws, two meshing gears and a wrench."""
    panel = K.plastic('panel', '#fbfaff', '#d9d6f2', rough=0.2, coat=1.0, sss=0.12, axis='Y')
    frame_m = K.plastic('frame', '#b7b3ec', '#55529a', rough=0.24, coat=1.0, sss=0.05, axis='Y')
    track = K.plastic('track', '#d4d9e8', '#bcc4d8', rough=0.35, coat=0.6, sss=0.1)
    fill = K.plastic('fill', '#b9a6ff', '#7a62f0', rough=0.22, coat=1.0, sss=0.15)
    knob_m = K.plastic('knob', '#ffffff', '#eef0f8', rough=0.16, coat=1.0, sss=0.3)
    on_m = K.plastic('on', '#8fe3b9', '#3fbf82', rough=0.2, coat=1.0, sss=0.15)
    screw_m = K.metal('screw', '#e9edf8', rough=0.2, coat=0.5)
    W, H = 3.2, 2.2
    parts = [K.rbox('frame', (W, H, 0.3), (0, 0, 0), r=0.16, mat=frame_m),
             K.rbox('panel', (W - 0.2, H - 0.2, 0.1), (0, 0, 0.13), r=0.08, mat=panel)]
    z = 0.18
    for i, v in enumerate((0.72, 0.35, 0.58)):
        y = 0.6 - i * 0.42
        x0, x1 = -1.2, 0.05
        parts.append(K.rbox(f'track{i}', (x1 - x0, 0.1, 0.05), ((x0 + x1) / 2, y, z), r=0.045, mat=track))
        xv = x0 + (x1 - x0) * v
        parts.append(K.rbox(f'fill{i}', (xv - x0, 0.1, 0.06), ((x0 + xv) / 2, y, z + 0.005), r=0.045, mat=fill))
        parts.append(K.rbox(f'knob{i}', (0.2, 0.26, 0.14), (xv, y, z + 0.07), r=0.07, mat=knob_m))
        parts.append(K.rbox(f'kline{i}', (0.03, 0.16, 0.02), (xv, y, z + 0.145), r=0.01, mat=fill))
    for i, on in enumerate((True, False, True)):
        y = 0.6 - i * 0.42
        parts.append(K.rbox(f'tog{i}', (0.5, 0.26, 0.08), (0.6, y, z), r=0.12, mat=on_m if on else track))
        parts.append(K.sphere(f'togk{i}', 0.105, (0.6 + (0.12 if on else -0.12), y, z + 0.06),
                              scale=(1, 1, 0.75), mat=knob_m))
        led = glow_mat(f'led{i}', '#7dffb6' if on else '#ffc46b', strength=4.0 if on else 2.5)
        parts.append(K.sphere(f'led{i}', 0.045, (1.05, y, z + 0.01), scale=(1, 1, 0.6), mat=led))
    # bottom row: two ribbed knobs and a short label strip
    for i, x in enumerate((-0.85, -0.25)):
        k = knob(f'dial{i}', 0.2, (x, -0.58, z), knob_m, fill if i == 0 else on_m, frame_m)
        k.rotation_euler.z = math.radians(-40 + 70 * i)
        parts.append(k)
    parts.append(K.rbox('strip', (0.9, 0.14, 0.04), (0.6, -0.58, z), r=0.06, mat=track))
    parts.append(K.rbox('strip_f', (0.55, 0.14, 0.05), (0.425, -0.58, z + 0.004), r=0.06, mat=on_m))
    for i, (x, y) in enumerate(((-W / 2 + 0.17, H / 2 - 0.17), (W / 2 - 0.17, H / 2 - 0.17),
                                (-W / 2 + 0.17, -H / 2 + 0.17), (W / 2 - 0.17, -H / 2 + 0.17))):
        parts.append(K.screw(f'scr{i}', 0.055, (x, y, 0.155), mat=screw_m))
    K.group('panel_g', parts, (0, 0.15, 1.38), (70, 0, 0))
    K.lathe('stand', [(0, 0), (0.95, 0), (1.0, 0.06), (0.92, 0.16), (0.42, 0.2), (0.3, 0.55), (0, 0.6)],
            (0, 0.5, 0), mat=frame_m, scale=(1, 0.55, 1))
    gm = K.plastic('gear', '#c9bfff', '#7f68ee', rough=0.22, coat=1.0, sss=0.15)
    gear('gear', 0.62, 11, 0.22, gm, (-1.6, -0.55, 0.63), (78, 0, 18))
    gear('gear2', 0.36, 8, 0.16, K.plastic('gear2', '#ffd27a', '#f0a030', rough=0.22, coat=1.0, sss=0.12),
         (-0.85, -0.95, 0.41), (80, 0, 28))
    wrench('wr', 1.0, (1.62, -0.42, 1.98), (90, -100, 0), K.metal('wrench', '#e4e6f2', rough=0.2, coat=0.6))
    bubbles('bub', [((1.95, -0.3, 1.6), 0.12), ((-1.95, -0.1, 1.6), 0.09)])
    if holiday:
        path = K.helix_path((0, 0.2, 0), 1.65, 0.6, 0.45, 2.3, turns=1.5, phase=-2.0, n=46, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=36, seed=3)
        top_z = 1.38 + math.sin(math.radians(70)) * H / 2
        top_y = 0.15 + math.cos(math.radians(70)) * H / 2
        K.snow_cap('snow', -W / 2 + 0.1, W / 2 - 0.1, top_y, top_z + 0.04, depth=0.24, thick=0.07, seed=4)
        K.gingerbread('gb', 0.4, (0.55, -1.2, 0.32), rot=(80, 0, -12))
        K.bauble('bb1', 0.15, (-0.45, -1.25, 0.15), '#d7263d')
        K.fir_sprig('fir', 0.8, (1.4, 0.85, 0.0), rot=(0, 0, 210))
    return dict(az=-14, el=14, target=(0, 0, 1.2), fill=0.93)


def pillow(name, W, D, H, loc, rot, mat, n=48):
    """A soft cushion: puffed top and bottom that pinch to a seam all round, with corded piping on the seam."""
    import bmesh
    import bpy
    bm = bmesh.new()
    grid = {}
    for side in (1, -1):
        for i in range(n + 1):
            for j in range(n + 1):
                u, v = -1 + 2 * i / n, -1 + 2 * j / n
                f = max(0.0, (1 - abs(u) ** 5)) ** 0.45 * max(0.0, (1 - abs(v) ** 5)) ** 0.45
                edge = i in (0, n) or j in (0, n)
                key = (i, j, 0 if edge else side)
                if key not in grid:
                    # corners pull in a little so the outline is a soft rounded rectangle
                    k = 1 - 0.06 * (abs(u) * abs(v)) ** 2
                    grid[key] = bm.verts.new((W / 2 * u * k, D / 2 * v * k, side * H / 2 * f))
        for i in range(n):
            for j in range(n):
                q = [grid[(a, b, 0 if (a in (0, n) or b in (0, n)) else side)]
                     for a, b in ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))]
                bm.faces.new(q if side > 0 else list(reversed(q)))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    K._finish(o, mat)
    ring = []
    for t in range(4 * n):
        i_, j_ = [(t, 0), (n, t - n), (3 * n - t, n), (0, 4 * n - t)][min(t // n, 3)]
        u, v = -1 + 2 * i_ / n, -1 + 2 * j_ / n
        k = 1 - 0.06 * (abs(u) * abs(v)) ** 2
        ring.append((W / 2 * u * k, D / 2 * v * k, 0))
    pipe = K.tube(name + '_pipe', ring, 0.045, K.plastic(name + '_pipe', '#fff4fb', '#e9d6ff', rough=0.3, coat=0.8,
                                                           sss=0.3), closed=True, smooth=False)
    return K.group(name + '_g', [o, pipe], loc, rot)


MASK = [(0, 0.28), (0.4, 0.42), (0.85, 0.42), (1.15, 0.22), (1.18, -0.08), (0.95, -0.38), (0.55, -0.45),
        (0.18, -0.28), (0, -0.18), (-0.18, -0.28), (-0.55, -0.45), (-0.95, -0.38), (-1.18, -0.08), (-1.15, 0.22),
        (-0.85, 0.42), (-0.4, 0.42)]


def privacy(p, holiday):
    """A puffy stitched sleep mask with embroidered closed eyes resting on a satin pillow, a padlock and a key in
    front, a small eye-slash badge beside them."""
    mask_m = K.plastic('mask', '#ff9cc0', '#c8336c', rough=0.42, coat=0.4, sss=0.15, axis='Y', sheen=0.35)
    trim = K.plastic('trim', '#fff2f7', rough=0.3, coat=0.8, sss=0.35)
    piping = K.plastic('piping', '#ffe0eb', '#ffb6cf', rough=0.3, coat=0.8, sss=0.3)
    pillow_m = K.plastic('pillow', '#e6d2ff', '#a985e6', rough=0.32, coat=0.5, sss=0.2, sheen=0.25)
    S = 1.3
    zc = 1.5
    # pillow: a soft subdivided cushion lying behind
    pillow('pillow', 3.6, 1.7, 0.95, (0, 0.6, 0.47), (12, 0, 0), pillow_m)
    for side in (-1, 1):
        K.sphere(f'pil_btn{side}', 0.07, (side * 0.85, 0.42, 0.98), scale=(1, 1, 0.5), rot=(14, 0, 0),
                 mat=K.plastic('pil_btn', '#b49be8', rough=0.3, coat=0.8, sss=0.2))
    # mask
    pts = [(x * S, y * S) for x, y in MASK]
    rot = (78, 0, 0)
    K.extrude('mask', pts, 0.34, (0, 0.12, zc), rot=rot, bevel=0.15, mat=mask_m, smooth_curve=True)
    K.SUBJECT[-1].modifiers.new('subd', 'SUBSURF').levels = 1
    # piping round the edge and stitches inside it, both on the front face
    import bpy
    from mathutils import Euler, Vector
    rm = Euler(tuple(math.radians(a) for a in rot)).to_matrix()

    def to_world(x, y, z):
        v = rm @ Vector((x, y, z))
        return (v.x, 0.12 + v.y, zc + v.z)

    edge = K.outline_offset(pts, -0.06)
    K.tube('piping', [to_world(x, y, 0.17) for x, y in edge], 0.045, piping, closed=True)
    st = K.seam('stitch', K.outline_offset(pts, -0.2), 0.0, 0.02, trim, dash=0.08, gap=0.06)
    st.location = (0, 0.12, zc)
    st.rotation_euler = tuple(math.radians(a) for a in rot)
    st.location = Vector(st.location) + rm @ Vector((0, 0, 0.175))
    for side in (-1, 1):
        cx = side * 0.62 * S
        arc = [to_world(cx + 0.32 * math.cos(math.radians(a)), 0.02 + 0.14 * math.sin(math.radians(a)), 0.19)
               for a in range(200, 341, 20)]
        K.tube(f'eye{side}', arc, 0.04, trim)
        for j, a in enumerate((225, 270, 315)):
            x = cx + 0.32 * math.cos(math.radians(a))
            yy = 0.02 + 0.14 * math.sin(math.radians(a))
            K.tube(f'lash{side}{j}', [to_world(x, yy, 0.19), to_world(x + 0.06 * math.cos(math.radians(a)),
                                                                     yy - 0.11, 0.19)], 0.028, trim, smooth=False)
    # small bow at the bridge
    bow_m = K.plastic('bow', '#ffffff', '#ffd6e6', rough=0.25, coat=1.0, sss=0.3)
    for side in (-1, 1):
        K.sphere(f'bow{side}', 0.13, to_world(side * 0.13, 0.18, 0.2), scale=(1.2, 0.7, 0.45), rot=(78, 0, side * 20),
                 mat=bow_m)
    K.sphere('bow_c', 0.07, to_world(0, 0.18, 0.24), mat=bow_m)
    strap = [(-1.45, 0.3, zc + 0.05), (-1.4, 0.7, zc + 0.05), (0, 1.0, zc + 0.25), (1.4, 0.7, zc + 0.05),
             (1.45, 0.3, zc + 0.05)]
    K.tube('strap', strap, 0.07, K.plastic('strap', p['bot'], rough=0.4, coat=0.3, sss=0.2))
    padlock('lock', 0.95, (1.3, -0.7, 0.42), (0, 0, -14), acc=p['acc'])
    key_prop('key', 0.95, (-1.75, -0.85, 0.06), (0, -6, 24))
    # eye-slash badge
    bm = K.plastic('eb', '#c9b0ff', '#7d5ce8', rough=0.22, coat=1.0, sss=0.12, axis='Y')
    badge = [K.cyl('eb', 0.34, 0.14, (0, 0, 0), mat=bm, bevel=0.05)]
    eye = [(0.2 * math.cos(math.radians(a)), 0.11 * math.sin(math.radians(a)), 0.08) for a in range(0, 361, 20)]
    badge.append(K.tube('eb_eye', eye, 0.025, white_glyph_mat(), closed=True))
    badge.append(K.cyl('eb_pupil', 0.05, 0.03, (0, 0, 0.08), mat=white_glyph_mat(), bevel=0.01))
    badge.append(K.tube('eb_slash', [(-0.2, -0.2, 0.1), (0.2, 0.2, 0.1)], 0.028, white_glyph_mat(), smooth=False))
    K.group('eb_g', badge, (-0.2, -1.05, 0.34), (78, 0, 6))
    bubbles('bub', [((2.05, 0.0, 1.5), 0.12), ((-2.05, -0.2, 1.55), 0.1)])
    if holiday:
        path = K.helix_path((0, 0.35, 0), 1.75, 0.7, 0.25, 1.3, turns=1.2, phase=-2.0, n=44, wobble=0.03)
        K.fairy_lights('fl', path, bulbs=34, seed=7)
        K.snow_cap('snow_l', -1.3, -0.35, 0.12, zc + 0.52, depth=0.3, thick=0.06, seed=1)
        K.snow_cap('snow_r', 0.35, 1.3, 0.12, zc + 0.52, depth=0.3, thick=0.06, seed=2)
        K.gingerbread('gb', 0.38, (0.55, -1.25, 0.3), rot=(80, 0, -10))
        K.bauble('bb1', 0.15, (2.05, -0.95, 0.15), '#e8b84a')
        K.fir_sprig('fir', 0.8, (-2.1, 0.75, 0.0), rot=(0, 0, -30))
    return dict(az=-14, el=13, target=(0, 0, 1.2), fill=0.93)


SUBJECTS = {'smart': smart, 'cleanup': cleanup, 'protection': protection, 'performance': performance,
            'applications': applications, 'clutter': clutter, 'lens': lens, 'tweaks': tweaks, 'privacy': privacy}


def main():
    import bpy
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    a = {'--res': '1024', '--samples': '160'}
    flags = set()
    i = 0
    while i < len(argv):
        if argv[i] in ('--holiday', '--preview'):
            flags.add(argv[i])
            i += 1
        else:
            a[argv[i]] = argv[i + 1]
            i += 2
    key = a['--key']
    K.reset(int(a['--res']), int(a['--samples']))
    p = PAL[key]
    K.world()
    cam_kw = SUBJECTS[key](p, '--holiday' in flags)
    # less fill and top light than the sidebar glyphs: the shaded side stays in colour, so forms model
    K.studio(rim=p['rim'], target=cam_kw.get('target', (0, 0, 1)), fill_power=float(os.environ.get('SPRUCE_FILL', 40)),
             top_power=float(os.environ.get('SPRUCE_TOP', 80)))
    K.shadow_catcher()
    cam = K.camera(az=cam_kw.get('az', -16), el=cam_kw.get('el', 14), target=cam_kw.get('target', (0, 0, 1)))
    K.frame(cam, fill=cam_kw.get('fill', 0.8))
    K.no_glass_shadows()
    if '--blend' in a:
        bpy.ops.wm.save_as_mainfile(filepath=a['--blend'])
    K.render(a['--out'])
    if '--holiday' in flags:
        K.render_bulb_mask(a['--out'].rsplit('.', 1)[0] + '.bulbs.png')


if __name__ == '__main__':
    main()
