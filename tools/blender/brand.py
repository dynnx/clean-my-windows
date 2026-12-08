"""
Clean My Windows mark (app icon): a glossy magenta-to-violet app tile with a white window glyph and two shine
stripes on its pane. Geometry is shared with brandkit.py through brandgeo.py.

  blender -b --factory-startup -P tools/blender/brand.py -- --variant mark --out file.png [--res 1024] [--samples 128]

Variants:
  mark            the full mark (About, onboarding, .ico 40 px and up)
  mark-holiday    the same with a small Santa hat on the top-left corner
  tile            the tile alone (no glyph): brandkit.py draws a pixel-hinted glyph on it for 16-32 px
  tile-holiday    the tile alone with the hat
"""
import os
import sys

sys.dont_write_bytecode = True  # keep tools/blender free of __pycache__
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import brandgeo as G  # noqa: E402
import spruce3d as K  # noqa: E402
import heroes as H  # noqa: E402

DEPTH = 0.34          # tile thickness
FACE_Y = -DEPTH / 2   # tile front face (camera looks from -Y)


def tile_mat():
    """Glossy candy plastic with a diagonal three-stop gradient, magenta top left to violet bottom right."""
    m, nt, b = K._new_mat('tile')
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    # extruded in the XY plane: local X right, local Y up; fac = (1 - x + y) / 2 -> 1 at top left
    sub = nt.nodes.new('ShaderNodeMath')
    sub.operation = 'SUBTRACT'
    nt.links.new(sep.outputs['Y'], sub.inputs[0])
    nt.links.new(sep.outputs['X'], sub.inputs[1])
    fac = nt.nodes.new('ShaderNodeMapRange')
    fac.inputs['From Min'].default_value = -0.85
    fac.inputs['From Max'].default_value = 0.85
    nt.links.new(sub.outputs[0], fac.inputs['Value'])
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.interpolation = 'EASE'
    ramp.color_ramp.elements[0].position = 0.0
    ramp.color_ramp.elements[0].color = K.srgb(G.TILE_BOT)
    ramp.color_ramp.elements[1].position = 1.0
    ramp.color_ramp.elements[1].color = K.srgb(G.TILE_TOP)
    mid = ramp.color_ramp.elements.new(0.5)
    mid.color = K.srgb(G.TILE_MID)
    nt.links.new(fac.outputs['Result'], ramp.inputs['Fac'])
    nt.links.new(ramp.outputs['Color'], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = 0.26
    b.inputs['Coat Weight'].default_value = 1.0
    b.inputs['Coat Roughness'].default_value = 0.06
    b.inputs['Subsurface Weight'].default_value = 0.12
    b.inputs['Subsurface Radius'].default_value = (1.0, 0.55, 0.75)
    b.inputs['Subsurface Scale'].default_value = 0.05
    return m


def face(name, pts, depth, z_front, mat, bevel):
    """A flat 2D outline on the tile face, standing `z_front` in front of it, `depth` thick."""
    y = FACE_Y - z_front + depth / 2
    return K.extrude(name, pts, depth, (0, y, 1.0), rot=(90, 0, 0), bevel=bevel, mat=mat, bevel_res=4)


def build(variant):
    K.squircle('tile', 2.0, 2.0, DEPTH, (0, 0, 1.0), rot=(90, 0, 0), r=G.TILE_R, edge=0.13, mat=tile_mat())
    if not variant.startswith('tile'):
        white = K.plastic('glyph', '#ffffff', '#f4eeff', rough=0.22, coat=0.9, sss=0.3, axis='Y')
        wb = white.node_tree.nodes.get('Principled BSDF')
        wb.inputs['Emission Color'].default_value = K.srgb('#ffffff')
        wb.inputs['Emission Strength'].default_value = 0.25
        pane = K.plastic('pane', '#6a2fcf', '#3b1890', rough=0.12, coat=1.0, sss=0.0, axis='Y')
        face('window', G.window_outer(), 0.12, 0.10, white, 0.045)
        face('pane', G.pane(), 0.06, 0.11, pane, 0.02)
        for i, s in enumerate(G.stripes()):
            face(f'shine{i}', s, 0.05, 0.14, white, 0.018)
    if variant.endswith('holiday'):
        H.santa_hat('hat', 0.62, (-0.72, -0.05, 1.86), rot=(0, -28, 0))


def main():
    argv = sys.argv[sys.argv.index('--') + 1:]
    a = dict(zip(argv[0::2], argv[1::2]))
    K.reset(int(a.get('--res', 1024)), int(a.get('--samples', 128)))
    K.world(strength=0.5)
    variant = a.get('--variant', 'mark')
    build(variant)
    K.studio(rim='#d9c4ff', rim_power=520, target=(0, 0, 1.0), fill_power=120, top_power=200)
    cam = K.camera(az=-5, el=6, target=(0, 0, 1.0), lens=120, dist=20)
    # the plain tile keeps the same framing as the mark so the hinted glyph lands where the 3D one sits
    objs = [o for o in K.SUBJECT if o.name == 'tile'] if not variant.endswith('holiday') else None
    K.frame(cam, fill=float(a.get('--fill', 0.94)), objs=objs)
    K.render(a['--out'])


if __name__ == '__main__':
    main()
