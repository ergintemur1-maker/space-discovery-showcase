"""Home view for Live sky (Plan 3, Task 6): a generic rooftop terrace with a low parapet and an open horizon.

Our own scene, built from code (no downloads; textures are the Poly Haven sets already in art/textures/polyhaven).
It lives in its own file, art/blender/home_view.blend; galata_street.blend is never opened or saved by this script.

Through the Blender MCP (interactive Blender 5.1):
    p = r"<repo>/art/blender/scripts/home_view.py"
    ns = {"__file__": p, "__name__": "home_view"}; exec(open(p, encoding="utf-8").read(), ns)
    ns["build"](); ns["save"]()               # new scene from scratch -> art/blender/home_view.blend
    ns["apply"]("night"); ns["preview"]("night", r"...png", 1024)
Final panoramas (background Blender, so the interactive session stays free):
    blender.exe -b art/blender/home_view.blend --python art/blender/scripts/home_view.py -- --render night
Output (game/Assets/Art/Panoramas), 4096 x 2048, same conventions as the Galata panoramas (render_panos.py):
    night -> home_night.exr (RGBA half float, ZIP; premultiplied) + home_night_alpha.png (8-bit, = EXR alpha)
    dusk  -> home_dusk.png  (RGBA 8-bit, premultiplied in linear light by tools/panorama_premultiply.py)
    day   -> home_day.png   (same)
Orientation: column x -> az = (x + 0.5) * 360 / W, North at the left edge, 180 in the centre; row y -> elevation
90 - (y + 0.5) / H * 180. Blender +Y = North, +X = East, eye at (0, 0, 1.70) above the terrace floor (z = 0).

Layout (metres): terrace 14 x 12 (x -7..7, y -6..6), parapet 1.0 high all round; stair kiosk in the north-east corner
(top 2.1, its nearest corner 4.96 m away: 4.6 deg); the building is ~5 floors up, so the neighbours' roofs sit below the
parapet line and the distant city and hills make the horizon (<= ~1.5 deg). Keep clear: the telescope stands 1 m away
at az 145 (Location.ScopeStand).
Mask: horizon_mask() (1 deg, 360 values) -> art/blender/out/home_mask.json, via mask_raycast.py.
"""
import json
import math
import os
import random
import sys
import time

import bmesh
import bpy
from mathutils import Vector

HERE = (os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals()
        else os.path.join(os.path.dirname(bpy.data.filepath), "scripts"))
REPO = (os.environ.get("STAR_DISCOVERY_REPO") or os.path.abspath(os.path.join(HERE, "..", "..", ".."))).replace("\\", "/")
SCRIPTS = REPO + "/art/blender/scripts"
TEX = REPO + "/art/textures/polyhaven"
OUT = REPO + "/game/Assets/Art/Panoramas"
BLEND = REPO + "/art/blender/home_view.blend"
W, H = 4096, 2048
SEED = 2511
EYE_Z = 1.70
STREET_Z = -15.0                     # street level below the terrace (5 floors)
HORIZON_MAX_DEG = 1.6                # the city stays below this from the eye (hills ~1.3 deg)
SAMPLES = {"night": 384, "dusk": 256, "day": 160}
STATES = ("night", "dusk", "day")

NIGHT_GLOW = (0.319, 0.214, 0.133)   # the game's glow colour, linear (as lighting.py)
STATE = {
    "night": dict(world="night", glow=0.45, sun=None, film=1.6, look="AgX - High Contrast",
                  lamp=1.0, win_frac=0.22, win_strength=1.0, city_lights=1.0, street=1.0,
                  haze=dict(amt=0.75, dist=1800.0, col=NIGHT_GLOW, str=0.07)),
    "dusk": dict(world="dusk", sky_strength=7.0, sun_el=-4.5, sun_az=255.0, sun=None, film=1.3,
                 look="AgX - Base Contrast", lamp=1.0, win_frac=0.10, win_strength=1.0, city_lights=0.6, street=0.7,
                 haze=dict(amt=0.7, dist=1800.0, col=(0.22, 0.24, 0.34), str=0.35)),
    "day": dict(world="day", sky_strength=0.42, sky_sat=0.5, fill_warm=(1.0, 0.9, 0.78), sun_el=38.0, sun_az=225.0,
                sun=dict(energy=3.8, color=(1.0, 0.93, 0.84), angle=math.radians(4.0)), film=1.0,
                look="AgX - Medium High Contrast", view_exposure=-0.6, wb=6900.0,
                lamp=0.0, win_frac=0.0, win_strength=0.0, city_lights=0.0, street=0.0,
                haze=dict(amt=0.65, dist=2200.0, col=(0.66, 0.70, 0.76), str=1.1)),
}
LAMP_W = 45.0
LAMP_RGB = (1.0, 0.62, 0.34)         # ~2700 K warm white (linear)
WIN_EMIT = 0.8


# ----------------------------------------------------------------- helpers
def _coll(name, parent=None):
    c = bpy.data.collections.get(name) or bpy.data.collections.new(name)
    par = parent or bpy.context.scene.collection
    if c.name not in [x.name for x in par.children]:
        par.children.link(c)
    return c


def _obj(name, mesh, coll, mats):
    o = bpy.data.objects.new(name, mesh)
    coll.objects.link(o)
    for m in mats:
        o.data.materials.append(m)
    return o


def _box(bm, x0, y0, z0, x1, y1, z1, mat=0, top_mat=None, layer=None, val=0.0):
    vs = [bm.verts.new(v) for v in ((x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
                                    (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1))]
    faces = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    out = []
    for i, f in enumerate(faces):
        face = bm.faces.new([vs[k] for k in f])
        face.material_index = top_mat if (i == 1 and top_mat is not None) else mat
        if layer is not None:
            face[layer] = val
        out.append(face)
    return out


def _mesh_from(bm, name):
    me = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = False
    return me


class G:
    """Tiny node-graph helper."""

    def __init__(self, m):
        m.use_nodes = True
        self.nt = m.node_tree
        self.nt.nodes.clear()
        self.out = self.n("ShaderNodeOutputMaterial")
        self.bsdf = self.n("ShaderNodeBsdfPrincipled")
        self.link(self.bsdf.outputs[0], self.out.inputs["Surface"])

    def n(self, t, **kw):
        node = self.nt.nodes.new(t)
        for k, v in kw.items():
            setattr(node, k, v)
        return node

    def link(self, a, b):
        self.nt.links.new(a, b)

    def math(self, op, a, b=None, clamp=False):
        m = self.n("ShaderNodeMath", operation=op, use_clamp=clamp)
        for i, v in enumerate((a, b)):
            if v is None:
                continue
            if isinstance(v, (int, float)):
                m.inputs[i].default_value = v
            else:
                self.link(v, m.inputs[i])
        return m.outputs[0]

    def mix(self, fac, a, b, blend="MIX"):
        m = self.n("ShaderNodeMix", data_type="RGBA", blend_type=blend)
        for sock, v in ((m.inputs[0], fac), (m.inputs[6], a), (m.inputs[7], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            elif isinstance(v, tuple):
                sock.default_value = (*v, 1.0) if len(v) == 3 else v
            else:
                self.link(v, sock)
        return m.outputs[2]

    def world_pos(self, scale):
        geo = self.n("ShaderNodeNewGeometry")
        mp = self.n("ShaderNodeMapping")
        mp.inputs["Scale"].default_value = (scale, scale, scale)
        self.link(geo.outputs["Position"], mp.inputs["Vector"])
        return mp.outputs[0], geo

    def pbr(self, key, size_m, tint=None, rough_add=0.0, nstr=1.0):
        """Box-projected Poly Haven set at size_m metres per tile, world space."""
        vec, _ = self.world_pos(1.0 / size_m)
        out = {}
        for kind, cs in (("diff", "sRGB"), ("rough", "Non-Color"), ("nor_gl", "Non-Color")):
            path = f"{TEX}/{key}/{key}_{kind}_2k.jpg"
            img = bpy.data.images.load(path, check_existing=True)
            img.colorspace_settings.name = cs
            t = self.n("ShaderNodeTexImage", image=img, projection="BOX", projection_blend=0.25)
            self.link(vec, t.inputs["Vector"])
            out[kind] = t.outputs["Color"]
        col = out["diff"]
        if tint is not None:
            col = self.mix(1.0, col, tint, "MULTIPLY")
        nm = self.n("ShaderNodeNormalMap")
        nm.inputs["Strength"].default_value = nstr
        self.link(out["nor_gl"], nm.inputs["Color"])
        rough = self.math("ADD", out["rough"], rough_add, clamp=True) if rough_add else out["rough"]
        return col, rough, nm.outputs[0]

    def finish(self, col, rough, normal=None):
        self.link(col, self.bsdf.inputs["Base Color"])
        if isinstance(rough, (int, float)):
            self.bsdf.inputs["Roughness"].default_value = rough
        else:
            self.link(rough, self.bsdf.inputs["Roughness"])
        if normal is not None:
            self.link(normal, self.bsdf.inputs["Normal"])


def _mat(name):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    return m


def _grime(g, col, low_z, high_z, dark=0.62):
    """Darker toward the bottom of walls (rain splash, dirt) with a little noise."""
    _, geo = g.world_pos(1.0)
    sep = g.n("ShaderNodeSeparateXYZ")
    g.link(geo.outputs["Position"], sep.inputs[0])
    mr = g.n("ShaderNodeMapRange", clamp=True)
    mr.inputs["From Min"].default_value = low_z
    mr.inputs["From Max"].default_value = high_z
    g.link(sep.outputs["Z"], mr.inputs["Value"])
    nz = g.n("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = 2.5
    g.link(geo.outputs["Position"], nz.inputs["Vector"])
    f = g.math("MULTIPLY", mr.outputs[0], nz.outputs["Fac"])
    f = g.math("MULTIPLY", f, 1.6, clamp=True)
    return g.mix(f, g.mix(1.0, col, (dark, dark * 0.97, dark * 0.93), "MULTIPLY"), col)


# ----------------------------------------------------------------- materials
def materials():
    M = {}
    # terrace floor: worn concrete with 40 cm tile joints
    m = _mat("HV_Floor"); g = G(m)
    col, rough, nor = g.pbr("concrete_floor_worn_001", 2.0, tint=(0.86, 0.82, 0.76))
    vec, _ = g.world_pos(1.0)
    br = g.n("ShaderNodeTexBrick", offset=0.0, squash=1.0)
    br.inputs["Scale"].default_value = 1.0
    br.inputs["Mortar Size"].default_value = 0.004
    br.inputs["Brick Width"].default_value = 0.4
    br.inputs["Row Height"].default_value = 0.4
    br.inputs["Color1"].default_value = (1, 1, 1, 1)
    br.inputs["Color2"].default_value = (0.93, 0.93, 0.93, 1)
    br.inputs["Mortar"].default_value = (0.55, 0.52, 0.48, 1)
    g.link(vec, br.inputs["Vector"])
    col = g.mix(1.0, col, br.outputs["Color"], "MULTIPLY")
    g.finish(col, g.math("ADD", rough, 0.05, clamp=True), nor)
    M["floor"] = m
    # parapet and kiosk: painted plaster, off-white with grime low down
    m = _mat("HV_Plaster"); g = G(m)
    col, rough, nor = g.pbr("painted_plaster_wall", 2.5, tint=(0.93, 0.89, 0.82), nstr=0.8)
    g.finish(_grime(g, col, 0.5, 0.0), rough, nor)
    M["plaster"] = m
    # coping on the parapet
    m = _mat("HV_Coping"); g = G(m)
    col, rough, nor = g.pbr("concrete_floor_worn_001", 1.2, tint=(0.78, 0.76, 0.72))
    g.finish(col, rough, nor)
    M["coping"] = m
    # kiosk door: painted metal
    m = _mat("HV_Door"); g = G(m)
    col, rough, nor = g.pbr("painted_metal_shutter", 1.5, tint=(0.35, 0.42, 0.40), nstr=0.6)
    g.finish(col, rough, nor)
    g.bsdf.inputs["Metallic"].default_value = 0.4
    M["door"] = m
    # terracotta pots
    m = _mat("HV_Pot"); g = G(m)
    g.bsdf.inputs["Base Color"].default_value = (0.42, 0.17, 0.08, 1)
    g.bsdf.inputs["Roughness"].default_value = 0.8
    M["pot"] = m
    # leaves
    m = _mat("HV_Leaves"); g = G(m)
    vec, _ = g.world_pos(1.0)
    nz = g.n("ShaderNodeTexNoise"); nz.inputs["Scale"].default_value = 14.0
    g.link(vec, nz.inputs["Vector"])
    cr = g.n("ShaderNodeValToRGB")
    cr.color_ramp.elements[0].color = (0.035, 0.07, 0.025, 1)
    cr.color_ramp.elements[1].color = (0.12, 0.2, 0.06, 1)
    g.link(nz.outputs["Fac"], cr.inputs[0])
    bump = g.n("ShaderNodeBump"); bump.inputs["Strength"].default_value = 0.6
    g.link(nz.outputs["Fac"], bump.inputs["Height"])
    g.finish(cr.outputs[0], 0.6, bump.outputs[0])
    g.bsdf.inputs["Subsurface Weight"].default_value = 0.1
    M["leaves"] = m
    # wood (bench, table top)
    m = _mat("HV_Wood"); g = G(m)
    col, rough, nor = g.pbr("distressed_painted_planks", 1.0, tint=(0.75, 0.62, 0.48), nstr=0.7)
    g.finish(col, rough, nor)
    M["wood"] = m
    # dark metal (chair and table frames, lamp)
    m = _mat("HV_Metal"); g = G(m)
    g.bsdf.inputs["Base Color"].default_value = (0.03, 0.03, 0.03, 1)
    g.bsdf.inputs["Metallic"].default_value = 0.6
    g.bsdf.inputs["Roughness"].default_value = 0.45
    M["metal"] = m
    # lamp glass: emission driven by object property "lit"
    m = _mat("HV_LampGlass"); g = G(m)
    g.bsdf.inputs["Base Color"].default_value = (0.9, 0.85, 0.75, 1)
    g.bsdf.inputs["Roughness"].default_value = 0.3
    g.bsdf.inputs["Emission Color"].default_value = (*LAMP_RGB, 1)
    at = g.n("ShaderNodeAttribute", attribute_type="OBJECT", attribute_name="lit")
    g.link(at.outputs["Fac"], g.bsdf.inputs["Emission Strength"])
    M["lampglass"] = m
    M.update(city_materials())
    return M


FACADE_SETS = (  # (Poly Haven set, metres per tile, upper brand bound): one per building by its "brand"
    ("beige_wall_001", 3.0, 0.34),
    ("painted_plaster_wall", 2.5, 0.58),
    ("worn_plaster_wall", 2.5, 0.74),
    ("red_bricks_04", 2.2, 0.86),
    ("white_sandstone_blocks_02", 2.6, 1.01),
)


def _haze(g, key="city"):
    """Aerial perspective: blend the surface toward an emissive haze colour with distance from the camera
    (value nodes HV_HazeAmt, HV_HazeDist and RGB HV_HazeCol, HV_HazeStr set per state by apply())."""
    cam = g.n("ShaderNodeCameraData")
    dist = g.n("ShaderNodeValue"); dist.name = "HV_HazeDist"; dist.outputs[0].default_value = 2500.0
    amt = g.n("ShaderNodeValue"); amt.name = "HV_HazeAmt"; amt.outputs[0].default_value = 0.5
    fog = g.math("SUBTRACT", 1.0, g.math("EXPONENT", g.math("MULTIPLY", -1.0,
                                                               g.math("DIVIDE", cam.outputs["View Distance"], dist.outputs[0]))))
    fac = g.math("MULTIPLY", fog, amt.outputs[0], clamp=True)
    col = g.n("ShaderNodeRGB"); col.name = "HV_HazeCol"; col.outputs[0].default_value = (*NIGHT_GLOW, 1.0)
    strength = g.n("ShaderNodeValue"); strength.name = "HV_HazeStr"; strength.outputs[0].default_value = 0.05
    em = g.n("ShaderNodeEmission")
    g.link(col.outputs[0], em.inputs["Color"]); g.link(strength.outputs[0], em.inputs["Strength"])
    mx = g.n("ShaderNodeMixShader")
    g.link(fac, mx.inputs[0])
    g.link(g.bsdf.outputs[0], mx.inputs[1])
    g.link(em.outputs[0], mx.inputs[2])
    g.link(mx.outputs[0], g.out.inputs["Surface"])


def _facade_textures(g, brand):
    """The five facade sets mixed per building by brand (hard switches, box-projected, world space)."""
    col = rough = nor = None
    lo = 0.0
    for key, size, hi in FACADE_SETS:
        c, r, n = g.pbr(key, size, nstr=0.6)
        if col is None:
            col, rough, nor = c, r, n
        else:
            on = g.math("GREATER_THAN", brand, lo)
            col = g.mix(on, col, c)
            rough = g.mix(on, rough, r)
            nm = g.n("ShaderNodeMix", data_type="VECTOR")
            g.link(on, nm.inputs[0]); g.link(nor, nm.inputs[4]); g.link(n, nm.inputs[5])
            nor = nm.outputs[1]
        lo = hi
    return col, rough, nor


def city_materials():
    M = {}
    # facades: five real wall textures with a per-building tint; an irregular window grid (size per building, a few
    # bays blank, light frames); a share of lit windows, warm or cool, many with curtains or blinds (value nodes
    # HV_WinFrac, HV_WinStrength per state); haze with distance.
    m = _mat("HV_Facade"); g = G(m)
    rnd = g.n("ShaderNodeAttribute", attribute_type="GEOMETRY", attribute_name="brand")
    brand = rnd.outputs["Fac"]
    col, rough, nor = _facade_textures(g, brand)
    pal = g.n("ShaderNodeValToRGB")
    els = pal.color_ramp.elements
    els[0].color = (0.86, 0.82, 0.76, 1); els[0].position = 0.0
    els[1].color = (0.80, 0.74, 0.68, 1); els[1].position = 1.0
    for pos, c in ((0.12, (0.95, 0.93, 0.88, 1)), (0.22, (0.82, 0.70, 0.58, 1)), (0.45, (0.90, 0.86, 0.80, 1)),
                   (0.52, (0.78, 0.80, 0.78, 1)), (0.66, (0.92, 0.84, 0.72, 1)), (0.80, (0.85, 0.85, 0.85, 1))):
        e = els.new(pos); e.color = c
    pal.color_ramp.interpolation = "CONSTANT"
    g.link(g.math("FRACT", g.math("MULTIPLY", brand, 3.7)), pal.inputs[0])
    wall = g.mix(1.0, col, pal.outputs[0], "MULTIPLY")
    _, geo = g.world_pos(1.0)
    sep = g.n("ShaderNodeSeparateXYZ"); g.link(geo.outputs["Position"], sep.inputs[0])
    nsep = g.n("ShaderNodeSeparateXYZ"); g.link(geo.outputs["Normal"], nsep.inputs[0])
    vert = g.math("LESS_THAN", g.math("ABSOLUTE", nsep.outputs["Z"]), 0.5)
    b2 = g.math("FRACT", g.math("MULTIPLY", brand, 7.31))
    b3 = g.math("FRACT", g.math("MULTIPLY", brand, 13.7))
    bay = g.math("ADD", 2.6, g.math("MULTIPLY", b3, 1.1))                 # 2.6 - 3.7 m bays
    u = g.math("DIVIDE", g.math("ADD", sep.outputs["X"], sep.outputs["Y"]), bay)
    v = g.math("DIVIDE", g.math("SUBTRACT", sep.outputs["Z"], STREET_Z), 3.0)
    fu, fv = g.math("FRACT", u), g.math("FRACT", v)
    hw = g.math("ADD", 0.14, g.math("MULTIPLY", b2, 0.12))                # window half width (of the bay)
    top = g.math("ADD", 0.72, g.math("MULTIPLY", b3, 0.12))               # lintel 0.72 - 0.84 of the floor
    du = g.math("ABSOLUTE", g.math("SUBTRACT", fu, 0.5))
    inu = g.math("LESS_THAN", du, hw)
    inv = g.math("MULTIPLY", g.math("GREATER_THAN", fv, 0.30), g.math("LESS_THAN", fv, top))
    frame_u = g.math("LESS_THAN", du, g.math("SUBTRACT", hw, 0.025))
    frame_v = g.math("MULTIPLY", g.math("GREATER_THAN", fv, 0.32), g.math("LESS_THAN", fv, g.math("SUBTRACT", top, 0.02)))
    cell = g.n("ShaderNodeCombineXYZ")
    g.link(g.math("FLOOR", u), cell.inputs[0]); g.link(g.math("FLOOR", v), cell.inputs[1]); g.link(brand, cell.inputs[2])
    wn = g.n("ShaderNodeTexWhiteNoise", noise_dimensions="3D")
    g.link(cell.outputs[0], wn.inputs["Vector"])
    wc = g.n("ShaderNodeSeparateColor"); g.link(wn.outputs["Color"], wc.inputs[0])
    colcell = g.n("ShaderNodeCombineXYZ")
    g.link(g.math("FLOOR", u), colcell.inputs[0]); g.link(brand, colcell.inputs[2])
    wcol = g.n("ShaderNodeTexWhiteNoise", noise_dimensions="3D")           # per column: blank bays (stairs, party walls)
    g.link(colcell.outputs[0], wcol.inputs["Vector"])
    bayon = g.math("GREATER_THAN", wcol.outputs["Value"], 0.13)
    abovegf = g.math("GREATER_THAN", v, 1.0)
    keep = g.math("MULTIPLY", g.math("MULTIPLY", vert, abovegf), bayon)
    opening = g.math("MULTIPLY", g.math("MULTIPLY", inu, inv), keep)
    glass = g.math("MULTIPLY", g.math("MULTIPLY", frame_u, frame_v), keep)
    frac = g.n("ShaderNodeValue"); frac.name = "HV_WinFrac"; frac.outputs[0].default_value = 0.2
    strength = g.n("ShaderNodeValue"); strength.name = "HV_WinStrength"; strength.outputs[0].default_value = 1.0
    lit = g.math("MULTIPLY", glass, g.math("LESS_THAN", wn.outputs["Value"], frac.outputs[0]))
    # light colour: mostly warm incandescent/LED, some cool LED or a TV's blue
    warm = g.n("ShaderNodeValToRGB")
    we = warm.color_ramp.elements
    we[0].color = (1.0, 0.50, 0.20, 1); we[1].color = (1.0, 0.80, 0.56, 1)
    g.link(wc.outputs[0], warm.inputs[0])
    cool = g.n("ShaderNodeValToRGB")
    ce = cool.color_ramp.elements
    ce[0].color = (0.62, 0.74, 1.0, 1); ce[1].color = (0.92, 0.94, 1.0, 1)
    g.link(wc.outputs[0], cool.inputs[0])
    iscool = g.math("GREATER_THAN", wc.outputs[1], 0.78)
    light = g.mix(iscool, warm.outputs[0], cool.outputs[0])
    # curtains from the sides (open share per window) or a blind from the top; light through fabric is dim and tinted
    openw = g.math("MULTIPLY", hw, g.math("ADD", 0.15, g.math("MULTIPLY", wc.outputs[2], 1.2)))
    side = g.math("GREATER_THAN", du, openw)
    blind = g.math("MULTIPLY", g.math("GREATER_THAN", wc.outputs[1], 0.55),
                   g.math("GREATER_THAN", fv, g.math("SUBTRACT", top, g.math("MULTIPLY", wc.outputs[2], 0.3))))
    covered = g.math("MAXIMUM", side, blind)
    fabric = g.mix(g.math("FRACT", g.math("MULTIPLY", wc.outputs[0], 5.3)), (0.9, 0.55, 0.35), (0.85, 0.75, 0.55))
    through = g.mix(covered, (1.0, 1.0, 1.0), fabric)
    emit_col = g.mix(1.0, light, through, "MULTIPLY")
    dim = g.math("SUBTRACT", 1.0, g.math("MULTIPLY", covered, 0.72))   # fabric lets ~28 % through
    frame_col = (0.62, 0.60, 0.56)
    dark_glass = (0.025, 0.028, 0.032)
    surf = g.mix(opening, wall, frame_col)
    surf = g.mix(glass, surf, dark_glass)
    g.finish(surf, g.mix(glass, rough, (0.12, 0.12, 0.12)), nor)
    g.link(emit_col, g.bsdf.inputs["Emission Color"])
    vary = g.math("ADD", 0.35, wc.outputs[2])
    em = g.math("MULTIPLY", g.math("MULTIPLY", lit, strength.outputs[0]), g.math("MULTIPLY", vary, WIN_EMIT))
    g.link(g.math("MULTIPLY", em, dim), g.bsdf.inputs["Emission Strength"])
    _haze(g)
    M["facade"] = m
    # roofs: grey concrete; tiles: terracotta; metal: tanks, panels, dishes, antennas, AC units; parapets: plain wall
    m = _mat("HV_Roof"); g = G(m)
    col, rough, nor = g.pbr("concrete_floor_worn_001", 4.0, tint=(0.62, 0.60, 0.57))
    g.finish(col, rough, nor); _haze(g)
    M["roof"] = m
    m = _mat("HV_Tank"); g = G(m)
    col, rough, nor = g.pbr("painted_metal_shutter", 1.2, tint=(0.62, 0.63, 0.64), nstr=0.4)
    g.finish(col, rough, nor)
    g.bsdf.inputs["Metallic"].default_value = 0.35
    _haze(g)
    M["tank"] = m
    m = _mat("HV_Tiles"); g = G(m)
    col, rough, nor = g.pbr("ceramic_roof_01", 2.0, tint=(0.85, 0.72, 0.62))
    g.finish(col, rough, nor); _haze(g)
    M["tiles"] = m
    m = _mat("HV_CityWall"); g = G(m)
    rnd = g.n("ShaderNodeAttribute", attribute_type="GEOMETRY", attribute_name="brand")
    col, rough, nor = _facade_textures(g, rnd.outputs["Fac"])
    g.finish(col, rough, nor); _haze(g)
    M["citywall"] = m
    # street level: dark asphalt with pools of street light between the blocks (value node HV_StreetLights)
    m = _mat("HV_Ground"); g = G(m)
    col, rough, nor = g.pbr("worn_asphalt", 6.0, tint=(0.35, 0.35, 0.35))
    vec, _ = g.world_pos(1.0 / 28.0)
    vor = g.n("ShaderNodeTexVoronoi", feature="F1")
    g.link(vec, vor.inputs["Vector"])
    pool = g.math("POWER", g.math("SUBTRACT", 1.0, g.math("DIVIDE", vor.outputs["Distance"], 0.32), clamp=True), 2.0)
    vc = g.n("ShaderNodeSeparateColor"); g.link(vor.outputs["Color"], vc.inputs[0])
    lamp_on = g.math("LESS_THAN", vc.outputs[1], 0.8)
    sl = g.n("ShaderNodeValue"); sl.name = "HV_StreetLights"; sl.outputs[0].default_value = 1.0
    sodium = g.mix(g.math("GREATER_THAN", vc.outputs[0], 0.55), (1.0, 0.45, 0.12), (1.0, 0.86, 0.66))
    g.finish(col, rough, nor)
    g.link(sodium, g.bsdf.inputs["Emission Color"])
    g.link(g.math("MULTIPLY", g.math("MULTIPLY", pool, lamp_on), g.math("MULTIPLY", sl.outputs[0], 2.5)),
           g.bsdf.inputs["Emission Strength"])
    _haze(g)
    M["ground"] = m
    # street lamp heads (small bright points over the pools)
    m = _mat("HV_StreetLamp"); g = G(m)
    g.bsdf.inputs["Base Color"].default_value = (0.2, 0.2, 0.2, 1)
    g.bsdf.inputs["Emission Color"].default_value = (1.0, 0.62, 0.3, 1)
    sl = g.n("ShaderNodeValue"); sl.name = "HV_StreetLights"; sl.outputs[0].default_value = 1.0
    g.link(g.math("MULTIPLY", sl.outputs[0], 25.0), g.bsdf.inputs["Emission Strength"])
    _haze(g)
    M["streetlamp"] = m
    m = _mat("HV_Hills"); g = G(m)
    vec, geo = g.world_pos(1.0 / 400.0)
    nz = g.n("ShaderNodeTexNoise"); nz.inputs["Scale"].default_value = 3.0
    g.link(vec, nz.inputs["Vector"])
    cr = g.n("ShaderNodeValToRGB")
    cr.color_ramp.elements[0].color = (0.10, 0.10, 0.08, 1)
    cr.color_ramp.elements[1].color = (0.24, 0.22, 0.17, 1)
    g.link(nz.outputs["Fac"], cr.inputs[0])
    vec2, _ = g.world_pos(1.0 / 6.0)
    vor = g.n("ShaderNodeTexVoronoi", feature="F1")
    vor.inputs["Scale"].default_value = 1.0
    g.link(vec2, vor.inputs["Vector"])
    dot = g.math("LESS_THAN", vor.outputs["Distance"], 0.09)
    sepc = g.n("ShaderNodeSeparateColor"); g.link(vor.outputs["Color"], sepc.inputs[0])
    keep = g.math("LESS_THAN", sepc.outputs[0], 0.4)
    town = g.math("GREATER_THAN", nz.outputs["Fac"], 0.5)
    cl = g.n("ShaderNodeValue"); cl.name = "HV_CityLights"; cl.outputs[0].default_value = 1.0
    e = g.math("MULTIPLY", g.math("MULTIPLY", dot, keep), g.math("MULTIPLY", town, cl.outputs[0]))
    g.finish(cr.outputs[0], 0.9)
    g.bsdf.inputs["Emission Color"].default_value = (1.0, 0.7, 0.4, 1)
    g.link(g.math("MULTIPLY", e, 6.0), g.bsdf.inputs["Emission Strength"])
    _haze(g)
    M["hills"] = m
    return M


# ----------------------------------------------------------------- geometry
def terrace(M, pano):
    bm = bmesh.new()
    _box(bm, -7.0, -6.0, -0.3, 7.0, 6.0, 0.0)
    _obj("HV_Deck", _mesh_from(bm, "HV_Deck"), pano, [M["floor"]])
    # parapet (1.0 m, 0.25 thick, coping 0.32 wide)
    bm = bmesh.new(); cap = bmesh.new()
    for (x0, y0, x1, y1) in ((-7.25, -6.25, 7.25, -6.0), (-7.25, 6.0, 7.25, 6.25),
                             (-7.25, -6.0, -7.0, 6.0), (7.0, -6.0, 7.25, 6.0)):
        _box(bm, x0, y0, -0.3, x1, y1, 0.94)
        _box(cap, x0 - 0.035, y0 - 0.035, 0.94, x1 + 0.035, y1 + 0.035, 1.0)
    _obj("HV_Parapet", _mesh_from(bm, "HV_Parapet"), pano, [M["plaster"]])
    _obj("HV_Coping", _mesh_from(cap, "HV_Coping"), pano, [M["coping"]])
    # the building's own outer wall down to the street (seen only far below the parapet)
    bm = bmesh.new()
    _box(bm, -7.3, -6.3, STREET_Z, 7.3, 6.3, -0.3)
    _obj("HV_Building", _mesh_from(bm, "HV_Building"), pano, [M["plaster"]])
    # stair kiosk with a door and a wall lamp
    bm = bmesh.new()
    _box(bm, 3.3, 3.8, 0.0, 5.9, 6.0, 2.05)
    _box(bm, 3.25, 3.75, 2.05, 5.95, 6.0, 2.1)
    _obj("HV_Kiosk", _mesh_from(bm, "HV_Kiosk"), pano, [M["plaster"]])
    bm = bmesh.new()
    _box(bm, 3.9, 3.76, 0.02, 4.8, 3.8, 1.94)
    _obj("HV_Door", _mesh_from(bm, "HV_Door"), pano, [M["door"]])
    bm = bmesh.new()
    _box(bm, 5.1, 3.67, 1.78, 5.28, 3.8, 1.98)
    lamp = _obj("HV_LampHead", _mesh_from(bm, "HV_LampHead"), pano, [M["lampglass"]])
    lamp["lit"] = 0.0
    return lamp


def furniture(M, pano, rng):
    # bench along the east parapet
    bm = bmesh.new()
    _box(bm, 6.3, -2.2, 0.42, 6.75, 0.4, 0.47)
    for y in (-2.0, 0.2):
        _box(bm, 6.35, y - 0.04, 0.0, 6.7, y + 0.04, 0.42)
    _obj("HV_Bench", _mesh_from(bm, "HV_Bench"), pano, [M["wood"]])
    # round table and two chairs, west side (clear of the telescope at az 145)
    _cyl(pano, "HV_TableTop", (-3.0, -0.6, 0.72), 0.38, 0.03, M["wood"])
    _cyl(pano, "HV_TableLeg", (-3.0, -0.6, 0.36), 0.03, 0.72, M["metal"])
    _cyl(pano, "HV_TableFoot", (-3.0, -0.6, 0.01), 0.22, 0.02, M["metal"])
    for i, (cx, cy, rot) in enumerate(((-3.7, -0.4, 0.3), (-2.5, -1.25, 2.4))):
        bm = bmesh.new()
        _box(bm, -0.2, -0.2, 0.44, 0.2, 0.2, 0.47)
        _box(bm, -0.2, 0.17, 0.47, 0.2, 0.2, 0.88)
        for lx, ly in ((-0.18, -0.18), (0.18, -0.18), (-0.18, 0.18), (0.18, 0.18)):
            _box(bm, lx - 0.012, ly - 0.012, 0.0, lx + 0.012, ly + 0.012, 0.44)
        o = _obj(f"HV_Chair{i}", _mesh_from(bm, f"HV_Chair{i}"), pano, [M["metal"]])
        o.location = (cx, cy, 0.0)
        o.rotation_euler = (0.0, 0.0, rot)
    # potted plants in three corners and by the kiosk
    for i, (px, py, r, h) in enumerate(((-6.4, -5.4, 0.3, 0.55), (-6.45, 5.4, 0.28, 0.5), (6.4, -5.4, 0.32, 0.6),
                                        (2.8, 5.5, 0.22, 0.42), (-5.8, -5.5, 0.2, 0.36))):
        _cyl(pano, f"HV_Pot{i}", (px, py, h / 2), r, h, M["pot"], r_top=r * 1.18)
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=4, radius=r * 1.5, location=(px, py, h + r * 0.95))
        o = bpy.context.active_object
        o.name = f"HV_Plant{i}"
        o.scale = (1.0, 1.0, 1.25)
        tex = bpy.data.textures.get("HV_LeafNoise") or bpy.data.textures.new("HV_LeafNoise", "CLOUDS")
        tex.noise_scale = 0.18
        d = o.modifiers.new("disp", "DISPLACE"); d.texture = tex; d.strength = r * 0.6
        o.data.materials.append(M["leaves"])
        for c in o.users_collection:
            c.objects.unlink(o)
        pano.objects.link(o)


def _cyl(coll, name, loc, r, h, mat, r_top=None):
    bpy.ops.mesh.primitive_cone_add(vertices=40, radius1=r, radius2=r_top if r_top else r, depth=h, location=loc)
    o = bpy.context.active_object
    o.name = name
    o.data.materials.append(mat)
    for c in o.users_collection:
        c.objects.unlink(o)
    coll.objects.link(o)
    bpy.ops.object.shade_smooth()
    return o


# city mesh material slots
MAT_WALL, MAT_ROOF, MAT_TILES, MAT_METAL, MAT_PLAIN = 0, 1, 2, 3, 4


def _faces(bm, faces, lay, val, mat=None):
    for f in faces:
        if mat is not None:
            f.material_index = mat
        f[lay] = val


def _parapet(bm, x0, y0, x1, y1, z, h, lay, val, t=0.22):
    for bx in ((x0, y0, x1, y0 + t), (x0, y1 - t, x1, y1), (x0, y0 + t, x0 + t, y1 - t), (x1 - t, y0 + t, x1, y1 - t)):
        _faces(bm, _box(bm, bx[0], bx[1], z, bx[2], bx[3], z + h), lay, val, MAT_PLAIN)


def _balconies(bm, cx, cy, w, d, floors, rng, lay, val):
    """Balcony slabs with metal railings on one or two faces, one per floor above the ground floor."""
    faces = rng.sample(("n", "s", "e", "w"), rng.choice((1, 1, 2)))
    for fl in range(1, floors):
        z = STREET_Z + fl * 3.0
        for side in faces:
            if side in ("n", "s"):
                span = w * rng.uniform(0.35, 0.8)
                x0, x1 = cx - span / 2, cx + span / 2
                yf = cy + d / 2 if side == "n" else cy - d / 2
                y0, y1 = (yf, yf + 0.9) if side == "n" else (yf - 0.9, yf)
                _faces(bm, _box(bm, x0, y0, z - 0.15, x1, y1, z), lay, val, MAT_ROOF)
                ry = y1 - 0.04 if side == "n" else y0
                _faces(bm, _box(bm, x0, ry, z, x1, ry + 0.04, z + 1.0), lay, val, MAT_METAL)
            else:
                span = d * rng.uniform(0.35, 0.8)
                y0, y1 = cy - span / 2, cy + span / 2
                xf = cx + w / 2 if side == "e" else cx - w / 2
                x0, x1 = (xf, xf + 0.9) if side == "e" else (xf - 0.9, xf)
                _faces(bm, _box(bm, x0, y0, z - 0.15, x1, y1, z), lay, val, MAT_ROOF)
                rx = x1 - 0.04 if side == "e" else x0
                _faces(bm, _box(bm, rx, y0, z, rx + 0.04, y1, z + 1.0), lay, val, MAT_METAL)


def _dish(bm, cx, cy, z, lay, val, az, n=10):
    """Satellite dish: a stub and a shallow tilted disc (0.8 m) facing az (south-ish)."""
    _faces(bm, _box(bm, cx - 0.03, cy - 0.03, z, cx + 0.03, cy + 0.03, z + 0.7), lay, val, MAT_METAL)
    r = 0.4
    a = math.radians(az)
    fx, fy = math.sin(a), math.cos(a)            # facing direction (horizontal)
    tilt = math.radians(50.0)                    # elevation of the dish axis
    ax = Vector((fx * math.cos(tilt), fy * math.cos(tilt), math.sin(tilt)))
    u = Vector((-fy, fx, 0.0))
    w = ax.cross(u).normalized()
    c = Vector((cx, cy, z + 0.75))
    rim = [bm.verts.new(c + r * (math.cos(2 * math.pi * k / n) * u + math.sin(2 * math.pi * k / n) * w)) for k in range(n)]
    back = bm.verts.new(c - 0.12 * ax)
    for k in range(n):
        f = bm.faces.new((rim[k], rim[(k + 1) % n], back))
        f.material_index = MAT_METAL
        f[lay] = val
    f = bm.faces.new(rim)
    f.material_index = MAT_METAL
    f[lay] = val


def _antenna(bm, cx, cy, z, h, lay, val, rng):
    _faces(bm, _box(bm, cx - 0.025, cy - 0.025, z, cx + 0.025, cy + 0.025, z + h), lay, val, MAT_METAL)
    for k in range(rng.choice((2, 3))):
        zz = z + h * (0.55 + 0.15 * k)
        L = rng.uniform(0.5, 0.9) * (1.0 - 0.2 * k)
        if rng.random() < 0.5:
            _faces(bm, _box(bm, cx - L, cy - 0.012, zz, cx + L, cy + 0.012, zz + 0.025), lay, val, MAT_METAL)
        else:
            _faces(bm, _box(bm, cx - 0.012, cy - L, zz, cx + 0.012, cy + L, zz + 0.025), lay, val, MAT_METAL)


def city(M, pano, rng):
    """Neighbourhood from 14 m to 1.6 km, roofs mostly below the terrace (this house is 5 floors up): varied heights
    and setbacks, flat roofs with parapets, tanks, solar heaters, dishes, antennas, AC units, stair kiosks, pitched
    tile roofs, balconies; every top stays under HORIZON_MAX_DEG from the eye (with the room it needs)."""
    bm = bmesh.new()
    lay = bm.faces.layers.float.new("brand")
    lamps = bmesh.new()
    n = 0
    r = 14.0
    tan_cap = math.tan(math.radians(HORIZON_MAX_DEG))
    while r < 1600.0:
        step = 9.0 + r * 0.035
        circ = 2 * math.pi * r
        k = int(circ / step)
        for i in range(k):
            a = (i + rng.random() * 0.6) / k * 2 * math.pi
            cx, cy = r * math.sin(a), r * math.cos(a)
            if rng.random() < 0.12:            # a street or a gap: a street lamp there
                if r < 900.0:
                    _box(lamps, cx - 0.25, cy - 0.25, STREET_Z + 5.2, cx + 0.25, cy + 0.25, STREET_Z + 5.5)
                continue
            if abs(cx) < 9.5 and abs(cy) < 8.5:
                continue
            w = step * rng.uniform(0.5, 0.88)
            d = step * rng.uniform(0.5, 0.88)
            limit = EYE_Z + r * tan_cap                       # nothing may rise above this
            floors = rng.choice((2, 3, 4, 4, 5, 5, 6, 6, 7, 8, 9)) if r > 60 else rng.choice((3, 4, 4, 5))
            while floors > 2 and STREET_Z + floors * 3.0 + 0.6 > limit - 2.4:
                floors -= 1
            top = STREET_Z + floors * 3.0 + rng.uniform(-0.4, 0.6)
            val = rng.random()
            _faces(bm, _box(bm, cx - w / 2, cy - d / 2, STREET_Z - 2.0, cx + w / 2, cy + d / 2, top, mat=MAT_WALL,
                            top_mat=MAT_ROOF), lay, val)
            n += 1
            if r < 350.0 and rng.random() < 0.4:
                _balconies(bm, cx, cy, w, d, floors, rng, lay, val)
            room = limit - top
            roof = rng.random()
            if r > 25.0 and roof < 0.3 and room > 1.6:          # pitched tile roof
                _gable(bm, cx, cy, w, d, top, min(room - 0.1, rng.uniform(1.4, 2.6)), lay, val,
                       along_x=rng.random() < 0.5)
                continue
            if room > 3.4 and rng.random() < 0.25 and r > 40.0:  # a set-back top floor
                sw, sd = w * rng.uniform(0.5, 0.75), d * rng.uniform(0.5, 0.75)
                ox, oy = rng.uniform(-(w - sw) / 2, (w - sw) / 2), rng.uniform(-(d - sd) / 2, (d - sd) / 2)
                _parapet(bm, cx - w / 2, cy - d / 2, cx + w / 2, cy + d / 2, top, 0.9, lay, val)
                _faces(bm, _box(bm, cx + ox - sw / 2, cy + oy - sd / 2, top, cx + ox + sw / 2, cy + oy + sd / 2, top + 3.0,
                                mat=MAT_WALL, top_mat=MAT_ROOF), lay, val)
                top += 3.0
                room = limit - top
                w, d, cx, cy = sw, sd, cx + ox, cy + oy
            if rng.random() < 0.7 and room > 1.0:               # flat roof with a parapet
                _parapet(bm, cx - w / 2, cy - d / 2, cx + w / 2, cy + d / 2, top, min(0.9, room - 0.1), lay, val)
            if r < 450.0 and room > 1.4:                        # roof clutter
                for _ in range(rng.choice((0, 1, 1, 2, 3))):
                    tx, ty = cx + rng.uniform(-w / 3, w / 3), cy + rng.uniform(-d / 3, d / 3)
                    _tank(bm, tx, ty, top, rng.uniform(0.45, 0.6), min(room - 0.1, rng.uniform(0.9, 1.3)), lay, val)
                if rng.random() < 0.45:
                    _panel(bm, cx + rng.uniform(-w / 4, w / 4), cy + rng.uniform(-d / 4, d / 4), top, lay, val)
                if rng.random() < 0.35:
                    _dish(bm, cx + rng.uniform(-w / 3, w / 3), cy + rng.uniform(-d / 3, d / 3), top, lay, val,
                          rng.uniform(150.0, 210.0))
                if rng.random() < 0.4:
                    for _ in range(rng.choice((1, 2, 3))):
                        ax, ay = cx + rng.uniform(-w / 2.5, w / 2.5), cy + rng.uniform(-d / 2.5, d / 2.5)
                        _faces(bm, _box(bm, ax - 0.4, ay - 0.25, top, ax + 0.4, ay + 0.25, top + 0.6), lay, val, MAT_METAL)
                if rng.random() < 0.3 and room > 2.4:
                    _antenna(bm, cx + rng.uniform(-w / 3, w / 3), cy + rng.uniform(-d / 3, d / 3), top,
                             min(room - 0.1, rng.uniform(1.6, 2.6)), lay, val, rng)
            if rng.random() < 0.3 and room > 2.4:               # stair kiosk
                s = rng.uniform(1.8, 2.6)
                ox, oy = rng.uniform(-w / 4, w / 4), rng.uniform(-d / 4, d / 4)
                _faces(bm, _box(bm, cx + ox - s / 2, cy + oy - s / 2, top, cx + ox + s / 2, cy + oy + s / 2,
                                top + min(2.3, room - 0.1), mat=MAT_PLAIN, top_mat=MAT_ROOF), lay, val)
        r += step
    _obj("HV_City", _mesh_from(bm, "HV_City"), pano,
         [M["facade"], M["roof"], M["tiles"], M["tank"], M["citywall"]])
    _obj("HV_StreetLamps", _mesh_from(lamps, "HV_StreetLamps"), pano, [M["streetlamp"]])
    # street level
    bm = bmesh.new()
    _box(bm, -2600, -2600, STREET_Z - 2.5, 2600, 2600, STREET_Z - 2.0)
    _obj("HV_Ground", _mesh_from(bm, "HV_Ground"), pano, [M["ground"]])
    return n


def _tank(bm, cx, cy, z, r, h, lay, val, n=12):
    """Rooftop water tank: an n-sided cylinder on the roof (metal)."""
    bot = [bm.verts.new((cx + r * math.cos(2 * math.pi * i / n), cy + r * math.sin(2 * math.pi * i / n), z)) for i in range(n)]
    top = [bm.verts.new((v.co.x, v.co.y, z + h)) for v in bot]
    faces = [bm.faces.new(top)] + [bm.faces.new((bot[i], bot[(i + 1) % n], top[(i + 1) % n], top[i])) for i in range(n)]
    _faces(bm, faces, lay, val, MAT_METAL)


def _panel(bm, cx, cy, z, lay, val):
    """Solar water heater: a 2 x 1 m panel tilted 35 deg to the south on a frame, with its tank on top."""
    t = math.radians(35.0)
    y0, y1 = cy - 0.5 * math.cos(t), cy + 0.5 * math.cos(t)
    z0, z1 = z + 0.25, z + 0.25 + math.sin(t)
    _faces(bm, _box(bm, cx - 1.0, y0, z0 - 0.06, cx + 1.0, y1, z0), lay, val, MAT_METAL)
    v = [bm.verts.new(p) for p in ((cx - 1.0, y0, z0), (cx + 1.0, y0, z0), (cx + 1.0, y1, z1), (cx - 1.0, y1, z1))]
    _faces(bm, [bm.faces.new(v)], lay, val, MAT_METAL)


def _gable(bm, cx, cy, w, d, z, h, lay, val, along_x=False):
    x0, x1, y0, y1 = cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2
    if along_x:   # ridge along x
        v = [bm.verts.new(p) for p in ((x0, y0, z), (x1, y0, z), (x1, y1, z), (x0, y1, z), (x0, cy, z + h), (x1, cy, z + h))]
        quads = (((0, 1, 5, 4), MAT_TILES), ((2, 3, 4, 5), MAT_TILES), ((3, 0, 4), MAT_PLAIN), ((1, 2, 5), MAT_PLAIN))
    else:
        v = [bm.verts.new(p) for p in ((x0, y0, z), (x1, y0, z), (x1, y1, z), (x0, y1, z), (cx, y0, z + h), (cx, y1, z + h))]
        quads = (((0, 1, 4), MAT_PLAIN), ((2, 3, 5), MAT_PLAIN), ((1, 2, 5, 4), MAT_TILES), ((3, 0, 4, 5), MAT_TILES))
    for idx, mat in quads:
        f = bm.faces.new([v[k] for k in idx])
        f.material_index = mat
        f[lay] = val


def hills(M, pano, rng):
    """Low hills in a ring 2.6 - 7 km away, tops <= ~1.3 deg up from the eye."""
    bm = bmesh.new()
    na, nr = 720, 14
    r0, r1 = 2600.0, 7000.0
    ph = [rng.uniform(0, 2 * math.pi) for _ in range(4)]
    grid = []
    for j in range(nr):
        rr = r0 + (r1 - r0) * j / (nr - 1)
        row = []
        for i in range(na):
            a = i / na * 2 * math.pi
            hgt = (55 + 40 * math.sin(3 * a + ph[0]) + 25 * math.sin(7 * a + ph[1]) + 12 * math.sin(17 * a + ph[2])
                   + 6 * math.sin(41 * a + ph[3]))
            hgt *= min(1.0, j / 3.0) * (1.0 + 0.6 * j / nr)
            row.append(bm.verts.new((rr * math.sin(a), rr * math.cos(a), STREET_Z - 2.0 + max(0.0, hgt))))
        grid.append(row)
    for j in range(nr - 1):
        for i in range(na):
            i2 = (i + 1) % na
            bm.faces.new((grid[j][i], grid[j][i2], grid[j + 1][i2], grid[j + 1][i]))
    _obj("HV_Hills", _mesh_from(bm, "HV_Hills"), pano, [M["hills"]])


def build():
    """New scene from scratch in the open (untitled) file: everything in it is removed first. Refuses a saved file
    other than home_view.blend, so galata_street.blend can never be emptied by mistake."""
    if bpy.data.filepath and os.path.abspath(bpy.data.filepath) != os.path.abspath(BLEND):
        raise RuntimeError("build() runs in an untitled file or home_view.blend, not " + bpy.data.filepath)
    _clear()
    sc = bpy.context.scene
    sc.name = "HomeView"
    sc.unit_settings.system = "METRIC"
    rng = random.Random(SEED)
    pano = _coll("Pano")
    _coll("Foreground")                    # empty: mask_raycast.py expects it
    lights = _coll("Lights")
    M = materials()
    lamp_head = terrace(M, pano)
    furniture(M, pano, rng)
    n = city(M, pano, rng)
    hills(M, pano, rng)
    # wall lamp light (point, small, warm)
    ld = bpy.data.lights.new("HV_Lamp", "POINT")
    ld.shadow_soft_size = 0.05
    lo = bpy.data.objects.new("HV_Lamp", ld)
    lo.location = (5.19, 3.62, 1.87)
    lo["lamp"] = True
    lights.objects.link(lo)
    # sun
    sd = bpy.data.lights.new("Sun", "SUN")
    so = bpy.data.objects.new("Sun", sd)
    lights.objects.link(so)
    # eye camera: full-sphere equirect, North at the left edge (as render_panos.py)
    cd = bpy.data.cameras.new("EyeCam")
    cam = bpy.data.objects.new("EyeCam", cd)
    cam.location = (0.0, 0.0, EYE_Z)
    cam.rotation_euler = (math.radians(90.0), 0.0, math.radians(-180.0))
    sc.collection.objects.link(cam)
    sc.camera = cam
    cd.type = "PANO"
    cd.panorama_type = "EQUIRECTANGULAR"
    cd.latitude_min, cd.latitude_max = -math.pi / 2, math.pi / 2
    cd.longitude_min, cd.longitude_max = -math.pi, math.pi
    sc.world = bpy.data.worlds.new("HomeWorld")
    return {"buildings": n, "objects": len(bpy.data.objects), "lamp_head": lamp_head.name}


def _clear():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for coll in (bpy.data.collections, bpy.data.meshes, bpy.data.materials, bpy.data.lights, bpy.data.cameras,
                 bpy.data.textures, bpy.data.worlds, bpy.data.images):
        for d in list(coll):
            coll.remove(d)


def save():
    bpy.ops.wm.save_as_mainfile(filepath=BLEND, check_existing=False, compress=True)
    return BLEND


# ----------------------------------------------------------------- lighting states
def _world(p):
    w = bpy.context.scene.world
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputWorld")
    bg = nt.nodes.new("ShaderNodeBackground")
    nt.links.new(bg.outputs[0], out.inputs["Surface"])
    if p["world"] == "night":
        tc = nt.nodes.new("ShaderNodeTexCoord")
        sep = nt.nodes.new("ShaderNodeSeparateXYZ")
        nt.links.new(tc.outputs["Generated"], sep.inputs[0])
        mr = nt.nodes.new("ShaderNodeMapRange")
        mr.inputs["To Min"].default_value = 1.6
        mr.inputs["To Max"].default_value = 0.55
        nt.links.new(sep.outputs["Z"], mr.inputs["Value"])
        mx = nt.nodes.new("ShaderNodeMix")
        mx.data_type, mx.blend_type = "RGBA", "MULTIPLY"
        mx.inputs[0].default_value = 1.0
        mx.inputs[6].default_value = (*NIGHT_GLOW, 1.0)
        nt.links.new(mr.outputs[0], mx.inputs[7])
        nt.links.new(mx.outputs[2], bg.inputs["Color"])
        bg.inputs["Strength"].default_value = p["glow"]
    else:
        sky = nt.nodes.new("ShaderNodeTexSky")
        sky.sky_type = "MULTIPLE_SCATTERING"
        sky.sun_disc = False
        sky.sun_elevation = math.radians(p["sun_el"])
        sky.sun_rotation = math.radians(p["sun_az"])   # 0 = toward +Y (North), clockwise
        sky.altitude = 100.0
        col = sky.outputs["Color"]
        if "sky_sat" in p:                             # the Galata day grade: less blue, a little warmer
            hs = nt.nodes.new("ShaderNodeHueSaturation")
            hs.inputs["Saturation"].default_value = p["sky_sat"]
            nt.links.new(col, hs.inputs["Color"])
            mx = nt.nodes.new("ShaderNodeMix")
            mx.data_type, mx.blend_type = "RGBA", "MULTIPLY"
            mx.inputs[0].default_value = 1.0
            mx.inputs[7].default_value = (*p["fill_warm"], 1.0)
            nt.links.new(hs.outputs["Color"], mx.inputs[6])
            col = mx.outputs[2]
        nt.links.new(col, bg.inputs["Color"])
        bg.inputs["Strength"].default_value = p["sky_strength"]


def apply(state):
    if state not in STATES:
        raise ValueError(f"state must be one of {STATES}")
    p = STATE[state]
    sc = bpy.context.scene
    _world(p)
    so = bpy.data.objects["Sun"]
    on = p["sun"] is not None
    so.hide_render = so.hide_viewport = not on
    if on:
        so.data.energy = p["sun"]["energy"]
        so.data.color = p["sun"]["color"]
        so.data.angle = p["sun"]["angle"]
        so.rotation_euler = (math.radians(90.0 - p["sun_el"]), 0.0, math.radians(180.0 - p["sun_az"]))
    lo = bpy.data.objects["HV_Lamp"]
    lo.hide_render = lo.hide_viewport = p["lamp"] <= 0
    lo.data.energy = LAMP_W * p["lamp"]
    lo.data.color = LAMP_RGB
    head = bpy.data.objects["HV_LampHead"]
    head["lit"] = 4.0 * p["lamp"]
    head.update_tag()
    nt = bpy.data.materials["HV_Facade"].node_tree
    nt.nodes["HV_WinFrac"].outputs[0].default_value = p["win_frac"]
    nt.nodes["HV_WinStrength"].outputs[0].default_value = p["win_strength"]
    bpy.data.materials["HV_Hills"].node_tree.nodes["HV_CityLights"].outputs[0].default_value = p["city_lights"]
    hz = p["haze"]
    for mat in bpy.data.materials:
        nodes = mat.node_tree.nodes if mat.use_nodes and mat.node_tree else None
        if nodes is None:
            continue
        if "HV_StreetLights" in nodes:
            nodes["HV_StreetLights"].outputs[0].default_value = p["street"]
        if "HV_HazeAmt" in nodes:
            nodes["HV_HazeAmt"].outputs[0].default_value = hz["amt"]
            nodes["HV_HazeDist"].outputs[0].default_value = hz["dist"]
            nodes["HV_HazeCol"].outputs[0].default_value = (*hz["col"], 1.0)
            nodes["HV_HazeStr"].outputs[0].default_value = hz["str"]
    sc.render.engine = "CYCLES"
    sc.render.film_transparent = True
    sc.cycles.film_exposure = p["film"]
    vs = sc.view_settings
    vs.view_transform = "AgX"
    vs.look = p["look"]
    vs.exposure = p.get("view_exposure", 0.0)
    vs.gamma = 1.0
    vs.use_curve_mapping = False
    vs.use_white_balance = "wb" in p
    if "wb" in p:
        vs.white_balance_temperature = p["wb"]
    sc.display_settings.display_device = "sRGB"
    sc["lighting_state"] = state
    return {"state": state, "film": p["film"], "look": p["look"], "win_frac": p["win_frac"]}


def _gpu():
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for t in ("OPTIX", "CUDA"):
        try:
            prefs.compute_device_type = t
            prefs.get_devices()
        except (TypeError, ValueError, RuntimeError):
            continue
        if any(d.type == t for d in prefs.devices):
            for d in prefs.devices:
                d.use = d.type == t
            return t
    raise RuntimeError("no GPU device")


def _settings(state, w, samples):
    sc = bpy.context.scene
    gpu = _gpu()
    sc.cycles.device = "GPU"
    sc.cycles.samples = samples
    sc.cycles.use_adaptive_sampling = True
    sc.cycles.adaptive_threshold = 0.01
    sc.cycles.use_denoising = True
    sc.cycles.denoiser = "OPTIX" if gpu == "OPTIX" else "OPENIMAGEDENOISE"
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = w, w // 2, 100
    return gpu


def preview(state, path, w=1024, samples=64):
    """Quick tone-mapped PNG of the whole sphere (look checks)."""
    info = apply(state)
    _settings(state, w, samples)
    im = bpy.context.scene.render.image_settings
    im.file_format, im.color_mode, im.color_depth = "PNG", "RGBA", "8"
    bpy.context.scene.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    info.update({"file": path, "seconds": round(time.time() - t0, 1)})
    return info


def _tool(name):
    import importlib.util
    path = REPO + "/tools/" + name + ".py"
    spec = importlib.util.spec_from_file_location(name, path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def rel(path):
    return os.path.relpath(path, REPO).replace("\\", "/")


def render(state):
    info = apply(state)
    gpu = _settings(state, W, SAMPLES[state])
    sc = bpy.context.scene
    im = sc.render.image_settings
    if state == "night":
        im.file_format, im.color_mode, im.color_depth, im.exr_codec = "OPEN_EXR", "RGBA", "16", "ZIP"
        path = f"{OUT}/home_night.exr"
    else:
        im.file_format, im.color_mode, im.color_depth = "PNG", "RGBA", "16"
        im.compression = 15
        path = f"{OUT}/home_{state}.png"
    os.makedirs(OUT, exist_ok=True)
    sc.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    res = {"state": state, "file": rel(path), "seconds": round(time.time() - t0, 1), "samples": sc.cycles.samples,
           "gpu": gpu, "bytes": os.path.getsize(path), "apply": info}
    if state == "night":
        out = OUT + "/home_night_alpha.png"
        st = _tool("panorama_alpha_from_exr").alpha_png_from_exr(path, out)
        st["mask_file"] = rel(out)
        res["alpha"] = st
    else:
        import subprocess
        tmp = path[:-4] + "_straight.png"
        os.replace(path, tmp)
        try:
            r = subprocess.run(["python", "-I", REPO + "/tools/panorama_premultiply.py", tmp, path],
                               capture_output=True, text=True, check=True)
        except (OSError, subprocess.CalledProcessError) as e:
            os.replace(tmp, path)
            raise RuntimeError("premultiply failed: " + (getattr(e, "stderr", None) or str(e))) from e
        os.remove(tmp)
        res["premultiply"] = r.stdout.strip().replace(path, rel(path))
    return res


def horizon_mask():
    """1 deg mask (360 values) from the eye, by mask_raycast.py -> art/blender/out/home_mask.json."""
    path = SCRIPTS + "/mask_raycast.py"
    ns = {"__name__": "mask_raycast", "__file__": path}
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
    return ns["run"](out_path=REPO + "/art/blender/out/home_mask.json", step=1.0)


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--render" in argv:
        st = argv[argv.index("--render") + 1]
        r = render(st)
        os.makedirs(REPO + "/art/renders/panos", exist_ok=True)
        with open(f"{REPO}/art/renders/panos/render_home_{st}.json", "w", newline="\n") as f:
            json.dump(r, f, indent=1, default=str)
        print("PANO_DONE", json.dumps(r, default=str))
