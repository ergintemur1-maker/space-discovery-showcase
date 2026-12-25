"""PBR materials for the Galata street (Plan 2a, Task 3).

Run after blockout.py + detail.py (build_scene.py does it):
    nm = {}; exec(open(r"<repo>/art/blender/scripts/materials.py").read(), nm); nm["apply"](r"<repo>/art/textures")

Rewrites the node trees of the scene's named materials with CC0 texture
sets from art/textures (Poly Haven, ambientCG; see CREDITS.md). Mapping is
the "UVMap" layer in metres (detail.planar_uv / cylinder_uv), divided by the
asset's real-world size, plus a random per-object offset so neighbouring
houses never repeat. Variation and wear:
  * per-house colour: object colour (facade), custom props cumba/shut/frame
  * per-window: face attribute wrand (frame colour, curtains, glass)
  * rain streaks under sills: point attribute dirt x stretched noise
  * dirt in corners: Cycles AO; splash dirt along the base; large blotches
Glass is opaque (reflection over a dark interior), so Task 4 can light
chosen windows through its emission.
"""
import os

import bpy
import numpy as np

# asset -> (folder, real-world size in metres)
SETS = {
    "plaster": ("polyhaven/painted_plaster_wall", 2.0),
    "plaster_worn": ("polyhaven/worn_plaster_wall", 1.8),
    "trim": ("polyhaven/beige_wall_001", 3.0),
    "ashlar": ("polyhaven/white_sandstone_blocks_02", 2.0),
    "cobbles": ("polyhaven/cobblestone_floor_08", 2.0),
    "roof": ("polyhaven/ceramic_roof_01", 3.5),
    "rubble": ("polyhaven/castle_wall_slates", 2.5),
    "shutter": ("polyhaven/painted_metal_shutter", 2.0),
    "planks": ("polyhaven/distressed_painted_planks", 1.6),
    "concrete": ("polyhaven/concrete_floor_worn_001", 3.0),
    "asphalt": ("polyhaven/worn_asphalt", 2.0),
    "metal": ("ambientcg/PaintedMetal004", 1.0),
    # polish pass (Checkpoint 2b)
    "setts": ("polyhaven/cobblestone_square", 1.4),       # ~12 cm granite setts
    "tower_ashlar": ("polyhaven/medieval_blocks_03", 2.6),  # ~50 cm cut-stone courses
    "bricks": ("polyhaven/red_bricks_04", 2.5),
}
MAPS = {"diff": ("_diff_", "_Color."), "rough": ("_rough_", "_Roughness."),
        "nor": ("_nor_gl_", "_NormalGL."), "disp": ("_disp_", "_Displacement."),
        "metal": ("_Metalness.",)}

ROOT = None
_MEAN = {}


def _srgb(h):
    h = h.lstrip("#")
    c = [int(h[i:i + 2], 16) / 255.0 for i in (0, 2, 4)]
    return tuple(x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c)


def _file(key, m):
    folder = os.path.join(ROOT, SETS[key][0])
    for f in sorted(os.listdir(folder)):
        if any(tag in f for tag in MAPS[m]):
            return os.path.join(folder, f)
    return None


def _image(path, data):
    img = bpy.data.images.load(path, check_existing=True)
    img.colorspace_settings.name = "Non-Color" if data else "sRGB"
    try:
        img.filepath = bpy.path.relpath(path)
    except ValueError:
        pass
    return img


def _mean_lum(key):
    """Mean linear luminance of a diffuse map (to normalise before tinting)."""
    if key in _MEAN:
        return _MEAN[key]
    img = _image(_file(key, "diff"), False)
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(-1, 4)[::97, :3]
    lum = float((px @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)).mean())
    _MEAN[key] = max(lum, 0.02)
    return _MEAN[key]


# ---------------------------------------------------------------- node helpers
class G:
    def __init__(self, m):
        m.use_nodes = True
        self.m = m
        self.nt = m.node_tree
        self.nt.nodes.clear()
        self.x = -1600
        self.out = self.n("ShaderNodeOutputMaterial")
        self.out.location = (600, 0)
        self.bsdf = self.n("ShaderNodeBsdfPrincipled")
        self.bsdf.location = (300, 0)
        self.link(self.bsdf.outputs[0], self.out.inputs["Surface"])
        self._uv = None
        self._oi = None
        self._tc = None

    def n(self, t, **kw):
        node = self.nt.nodes.new(t)
        node.location = (self.x, 0)
        self.x += 30
        for k, v in kw.items():
            setattr(node, k, v)
        return node

    def link(self, a, b):
        self.nt.links.new(a, b)

    def val(self, v):
        if isinstance(v, (int, float)):
            node = self.n("ShaderNodeValue")
            node.outputs[0].default_value = float(v)
            return node.outputs[0]
        return v

    def rgb(self, c):
        node = self.n("ShaderNodeRGB")
        node.outputs[0].default_value = (*c, 1.0)
        return node.outputs[0]

    def _in(self, node, name, typ=None, idx=0):
        socks = [s for s in node.inputs if s.name == name and (typ is None or s.type == typ)]
        return socks[idx]

    def _outp(self, node, name, typ=None):
        return [s for s in node.outputs if s.name == name and (typ is None or s.type == typ)][0]

    def feed(self, sock, v):
        if isinstance(v, (int, float)):
            sock.default_value = v
        elif isinstance(v, tuple):
            sock.default_value = (*v, 1.0) if len(sock.default_value) == 4 and len(v) == 3 else v
        else:
            self.link(v, sock)

    def math(self, op, a, b=None, clamp=False):
        node = self.n("ShaderNodeMath", operation=op, use_clamp=clamp)
        self.feed(node.inputs[0], a)
        if b is not None:
            self.feed(node.inputs[1], b)
        return node.outputs[0]

    def vmath(self, op, a, b):
        node = self.n("ShaderNodeVectorMath", operation=op)
        self.feed(node.inputs[0], a)
        self.feed(node.inputs[1], b)
        return node.outputs[0]

    def mix(self, fac, a, b, blend="MIX"):
        node = self.n("ShaderNodeMix", data_type="RGBA", blend_type=blend)
        self.feed(self._in(node, "Factor", "VALUE"), fac)
        self.feed(self._in(node, "A", "RGBA"), a)
        self.feed(self._in(node, "B", "RGBA"), b)
        return self._outp(node, "Result", "RGBA")

    def mixf(self, fac, a, b):
        node = self.n("ShaderNodeMix", data_type="FLOAT")
        self.feed(self._in(node, "Factor", "VALUE"), fac)
        self.feed(self._in(node, "A", "VALUE"), a)
        self.feed(self._in(node, "B", "VALUE"), b)
        return self._outp(node, "Result", "VALUE")

    def maprange(self, v, a, b, c=0.0, d=1.0, clamp=True, interp="LINEAR"):
        node = self.n("ShaderNodeMapRange", clamp=clamp, interpolation_type=interp)
        self.feed(node.inputs["Value"], v)
        node.inputs["From Min"].default_value = a
        node.inputs["From Max"].default_value = b
        node.inputs["To Min"].default_value = c
        node.inputs["To Max"].default_value = d
        return node.outputs["Result"]

    def hsv(self, col, h=0.5, s=1.0, v=1.0):
        node = self.n("ShaderNodeHueSaturation")
        self.feed(node.inputs["Hue"], h)
        self.feed(node.inputs["Saturation"], s)
        self.feed(node.inputs["Value"], v)
        self.feed(node.inputs["Color"], col)
        return node.outputs["Color"]

    def ramp(self, fac, stops, interp="LINEAR"):
        node = self.n("ShaderNodeValToRGB")
        cr = node.color_ramp
        cr.interpolation = interp
        while len(cr.elements) > 1:
            cr.elements.remove(cr.elements[-1])
        for i, (pos, col) in enumerate(stops):
            e = cr.elements[0] if i == 0 else cr.elements.new(pos)
            e.position = pos
            e.color = (*col, 1.0) if len(col) == 3 else col
        self.feed(node.inputs["Fac"], fac)
        return node.outputs["Color"]

    def noise(self, vec, scale, detail=4.0, rough=0.55, dist=0.0):
        node = self.n("ShaderNodeTexNoise", noise_dimensions="3D")
        if vec is not None:
            self.link(vec, node.inputs["Vector"])
        node.inputs["Scale"].default_value = scale
        node.inputs["Detail"].default_value = detail
        node.inputs["Roughness"].default_value = rough
        node.inputs["Distortion"].default_value = dist
        return node.outputs["Fac"]

    def attr(self, name, kind="GEOMETRY", out="Fac"):
        node = self.n("ShaderNodeAttribute", attribute_type=kind, attribute_name=name)
        return node.outputs[out]

    @property
    def objinfo(self):
        if self._oi is None:
            self._oi = self.n("ShaderNodeObjectInfo")
        return self._oi

    @property
    def tc(self):
        if self._tc is None:
            self._tc = self.n("ShaderNodeTexCoord")
        return self._tc

    @property
    def uv(self):
        if self._uv is None:
            node = self.n("ShaderNodeUVMap")
            node.uv_map = "UVMap"
            self._uv = node.outputs["UV"]
        return self._uv

    def obj_coords(self):
        return self.tc.outputs["Object"]

    def obj_coords_var(self):
        """Object coordinates shifted in x/y by the object's random value, so
        procedural wear never repeats from one house to the next (z kept)."""
        if getattr(self, "_ocv", None) is None:
            off = self.vmath("MULTIPLY", self.objinfo.outputs["Random"], (37.3, 17.9, 0.0))
            self._ocv = self.vmath("ADD", self.obj_coords(), off)
        return self._ocv

    def world_coords(self):
        node = self.n("ShaderNodeNewGeometry")
        return node.outputs["Position"]

    # a texture set sampled at UV (metres) / size, randomly offset per object
    def pbr(self, key, size_mul=1.0, offset=True, rot90=False):
        size = SETS[key][1] * size_mul
        sc = self.n("ShaderNodeVectorMath", operation="SCALE")
        self.link(self.uv, sc.inputs[0])
        sc.inputs["Scale"].default_value = 1.0 / size
        vec = sc.outputs[0]
        if rot90:
            sep = self.n("ShaderNodeSeparateXYZ")
            self.link(vec, sep.inputs[0])
            comb = self.n("ShaderNodeCombineXYZ")
            self.link(sep.outputs["Y"], comb.inputs["X"])
            self.link(sep.outputs["X"], comb.inputs["Y"])
            vec = comb.outputs[0]
        if offset:
            off = self.vmath("MULTIPLY", self.objinfo.outputs["Random"], (17.31, 29.77, 0.0))
            vec = self.vmath("ADD", vec, off)
        out = {}
        for m in ("diff", "rough", "nor", "disp", "metal"):
            f = _file(key, m)
            if f is None:
                continue
            node = self.n("ShaderNodeTexImage")
            node.image = _image(f, m != "diff")
            node.interpolation = "Linear"
            self.link(vec, node.inputs["Vector"])
            out[m] = node.outputs["Color"]
        if "nor" in out:
            nm = self.n("ShaderNodeNormalMap", uv_map="UVMap")
            self.link(out["nor"], nm.inputs["Color"])
            out["normal"] = nm.outputs["Normal"]
            out["nm_node"] = nm
        out["vec"] = vec
        return out

    def to_bsdf(self, color=None, rough=None, normal=None, metal=None, **kw):
        b = self.bsdf
        if color is not None:
            self.feed(b.inputs["Base Color"], color)
        if rough is not None:
            self.feed(b.inputs["Roughness"], rough)
        if normal is not None:
            self.link(normal, b.inputs["Normal"])
        if metal is not None:
            self.feed(b.inputs["Metallic"], metal)
        for k, v in kw.items():
            self.feed(b.inputs[k], v)


# ---------------------------------------------------------------- wear
def wear(g, color, rough, strength=1.0, streaks=True, base=True, ao_dist=0.6):
    """Corner dirt (AO), rain streaks under sills, splash at the base, blotches."""
    dirt_col = g.rgb(_srgb("#3b342b"))
    ao = g.n("ShaderNodeAmbientOcclusion", samples=8, only_local=True)
    ao.inputs["Distance"].default_value = ao_dist
    occl = g.math("SUBTRACT", 1.0, ao.outputs["AO"], clamp=True)
    occl = g.math("POWER", occl, 1.4)
    amt = g.math("MULTIPLY", occl, 0.55 * strength)
    oc = g.obj_coords_var()
    # blotchy large-scale weathering
    blot = g.noise(oc, 0.35, 6.0, 0.6)
    blot = g.maprange(blot, 0.42, 0.8, 0.0, 0.3 * strength)
    amt = g.math("ADD", amt, blot)
    if streaks:
        sv = g.vmath("MULTIPLY", oc, (5.0, 5.0, 0.35))
        st = g.noise(sv, 1.0, 5.0, 0.6)
        st = g.maprange(st, 0.4, 0.75, 0.15, 1.0)
        d = g.attr("dirt")
        amt = g.math("ADD", amt, g.math("MULTIPLY", g.math("MULTIPLY", d, st), 0.9 * strength))
    if base:
        sep = g.n("ShaderNodeSeparateXYZ")
        g.link(oc, sep.inputs[0])
        bz = g.maprange(sep.outputs["Z"], 0.0, 1.3, 0.45 * strength, 0.0)
        bn = g.noise(oc, 3.0, 4.0, 0.6)
        bz = g.math("MULTIPLY", bz, g.maprange(bn, 0.3, 0.7, 0.5, 1.2))
        amt = g.math("ADD", amt, bz)
    amt = g.math("MINIMUM", amt, 0.85)
    col = g.mix(amt, color, g.mix(0.75, g.mix(1.0, color, (0.3, 0.27, 0.24), "MULTIPLY"), dirt_col))
    rgh = g.mixf(amt, rough, 0.95) if rough is not None else None
    return col, rgh


def tinted(g, t, key, tint, desat=0.25, gain_mul=1.0, contrast=1.0):
    """Texture albedo normalised to mean 1, partly desaturated, times a tint.
    contrast < 1 pulls the texture's own light/dark pattern toward flat."""
    gain = gain_mul / _mean_lum(key)
    c = g.hsv(t["diff"], 0.5, desat, 1.0)
    c = g.mix(1.0, c, (gain, gain, gain), "MULTIPLY")
    if contrast < 1.0:
        c = g.mix(1.0 - contrast, c, (gain_mul, gain_mul, gain_mul))
    return g.mix(1.0, c, tint, "MULTIPLY")


# ---------------------------------------------------------------- materials
def facade(m, key, desat=0.3, nstr=1.0, wear_k=1.0, contrast=1.0, size_mul=1.0, peel=0.0):
    """Painted plaster or stone facade, tinted per house, with layered wear:
    faded uneven paint, rain streaks (sills, eaves), a damp base band,
    soot toward the top, and (peel > 0) flaked plaster showing brick on
    that share of the houses."""
    g = G(m)
    t = g.pbr(key, size_mul)
    oc = g.obj_coords_var()
    rnd = g.objinfo.outputs["Random"]
    tint = g.hsv(g.objinfo.outputs["Color"], 0.5, 0.82, 1.0)
    col = tinted(g, t, key, tint, desat, 1.0, contrast)
    # faded, uneven paint: broad saturation/value drift plus repainted patches
    fade = g.noise(oc, 0.22, 3.0, 0.5)
    col = g.hsv(col, 0.5, g.maprange(fade, 0.3, 0.7, 0.62, 1.12), g.maprange(fade, 0.3, 0.7, 1.06, 0.9))
    patch = g.maprange(g.noise(oc, 0.7, 2.0, 0.4), 0.6, 0.62, 0.0, 1.0)
    col = g.hsv(col, 0.5, g.mixf(patch, 1.0, 1.12), g.mixf(patch, 1.0, 1.05))
    mott = g.maprange(g.noise(oc, 1.2, 3.0, 0.5), 0.3, 0.7, 0.9, 1.06)
    col = g.hsv(col, 0.5, 1.0, mott)
    rough = t["rough"]
    nrm = t["normal"]
    t["nm_node"].inputs["Strength"].default_value = nstr
    sep = g.n("ShaderNodeSeparateXYZ")
    g.link(g.obj_coords(), sep.inputs[0])
    z = sep.outputs["Z"]
    if peel > 0:
        b = g.pbr("bricks")
        gate = g.math("LESS_THAN", rnd, peel)                     # only some houses peel
        pn = g.noise(oc, 0.32, 8.0, 0.66, 0.1)
        low = g.maprange(z, 0.5, 9.0, 0.06, 0.0)                  # a little more near the base
        pn = g.math("ADD", pn, low)
        hole = g.math("MULTIPLY", g.maprange(pn, 0.695, 0.705), gate)
        rim = g.math("MULTIPLY", g.maprange(pn, 0.665, 0.695), gate)
        scratch = g.rgb(_srgb("#b4a894"))                          # bare base coat around the flakes
        col = g.mix(g.math("MULTIPLY", rim, 0.85), col, scratch)
        brick = g.hsv(b["diff"], 0.5, 0.8, 0.85)
        col = g.mix(hole, col, brick)
        rough = g.mixf(g.math("MAXIMUM", hole, rim), rough, 0.92)
        vm = g.n("ShaderNodeMix", data_type="VECTOR")
        g.feed(g._in(vm, "Factor", "VALUE"), hole)
        g.link(nrm, g._in(vm, "A", "VECTOR"))
        g.link(b["normal"], g._in(vm, "B", "VECTOR"))
        bump = g.n("ShaderNodeBump")
        bump.inputs["Strength"].default_value = 0.6
        bump.inputs["Distance"].default_value = 0.01
        g.link(g.math("SUBTRACT", 1.0, g.math("MAXIMUM", hole, g.math("MULTIPLY", rim, 0.5))),
               bump.inputs["Height"])
        g.link(g._outp(vm, "Result", "VECTOR"), bump.inputs["Normal"])
        nrm = bump.outputs["Normal"]
    col, rough = wear(g, col, rough, wear_k)
    # damp zone along the base: about 1 m with a ragged upper edge
    edge = g.math("ADD", 0.75, g.math("MULTIPLY", g.noise(oc, 1.8, 4.0, 0.6), 0.6))
    damp = g.math("SUBTRACT", 1.0, g.math("GREATER_THAN", z, edge))
    wetc = g.mix(1.0, col, (0.5, 0.48, 0.45), "MULTIPLY")
    col = g.mix(g.math("MULTIPLY", damp, 0.7), col, wetc)
    rough = g.mixf(damp, rough, 0.78)
    # soot and grime toward the top of the facade (below the cornice), streaky
    htop = g.attr("h_top", "OBJECT", "Fac")
    top = g.maprange(g.math("SUBTRACT", z, htop), -3.2, -0.2, 0.0, 1.0)
    sv = g.vmath("MULTIPLY", oc, (3.0, 3.0, 0.25))
    soot = g.math("MULTIPLY", top, g.maprange(g.noise(sv, 1.0, 5.0, 0.6), 0.35, 0.7, 0.25, 1.0))
    col = g.mix(g.math("MULTIPLY", soot, 0.55), col, g.rgb(_srgb("#2a2824")))
    g.to_bsdf(col, rough, nrm)
    return g


def trim(m, tint_hex="#d8cfbd", key="trim", size_mul=1.0, obj_mix=0.12, nstr=1.2, contrast=1.0):
    g = G(m)
    t = g.pbr(key, size_mul)
    base = g.rgb(_srgb(tint_hex))
    tint = g.mix(obj_mix, base, g.objinfo.outputs["Color"])
    col = tinted(g, t, key, tint, 0.2, 1.0, contrast)
    col, rough = wear(g, col, t["rough"], 1.1, ao_dist=0.4)
    t["nm_node"].inputs["Strength"].default_value = nstr
    g.to_bsdf(col, rough, t["normal"])


def stone(m, key, tint_hex, size_mul=1.0, desat=0.5, obj_tint=False):
    g = G(m)
    t = g.pbr(key, size_mul)
    tint = g.objinfo.outputs["Color"] if obj_tint else g.rgb(_srgb(tint_hex))
    col = tinted(g, t, key, tint, desat)
    col, rough = wear(g, col, t["rough"], 0.8, streaks=False, base=not obj_tint)
    g.to_bsdf(col, rough, t["normal"])


def roof(m):
    g = G(m)
    t = g.pbr("roof")
    r = g.objinfo.outputs["Random"]
    col = g.hsv(t["diff"], g.maprange(r, 0.0, 1.0, 0.48, 0.52), g.maprange(r, 0.0, 1.0, 1.0, 1.3),
                g.maprange(r, 0.0, 1.0, 0.85, 1.15))
    col = g.mix(0.35, col, g.rgb(_srgb("#a4563a")), "MULTIPLY")
    col, rough = wear(g, col, g.maprange(t["rough"], 0.0, 1.0, 0.7, 0.98), 0.6, streaks=False, base=False,
                      ao_dist=0.3)
    g.to_bsdf(col, rough, t["normal"])


def painted_metal(m, tint, metal_k=0.6, rough_add=0.0, palette=None):
    g = G(m)
    t = g.pbr("metal")
    if palette:
        tc = g.ramp(g.objinfo.outputs["Random"], [(i / len(palette), _srgb(h)) for i, h in enumerate(palette)],
                    "CONSTANT")
    else:
        tc = g.rgb(_srgb(tint))
    col = tinted(g, t, "metal", tc, 0.15)
    rough = g.math("ADD", t["rough"], rough_add, clamp=True)
    col, rough = wear(g, col, rough, 0.6, streaks=False, base=False, ao_dist=0.25)
    g.to_bsdf(col, rough, t["normal"], g.math("MULTIPLY", t["metal"], metal_k))


def shop_shutter(m):
    g = G(m)
    t = g.pbr("shutter")
    pal = ["#8d9295", "#6f7f86", "#7d8a74", "#a49b88", "#6b6f72", "#9aa0a2", "#7a6a5c"]
    tc = g.ramp(g.objinfo.outputs["Random"], [(i / len(pal), _srgb(h)) for i, h in enumerate(pal)], "CONSTANT")
    tc2 = g.ramp(g.attr("wrand"), [(i / len(pal), _srgb(h)) for i, h in enumerate(pal)], "CONSTANT")
    tint = g.mix(g.maprange(g.attr("wrand"), 0.6, 0.61, 0.0, 1.0), tc, tc2)
    col = tinted(g, t, "shutter", tint, 0.2)
    oc = g.obj_coords_var()
    # grime: vertical run-off streaks, rust blooms, dirty lower part
    st = g.noise(g.vmath("MULTIPLY", oc, (7.0, 7.0, 0.5)), 1.0, 5.0, 0.6)
    col = g.mix(g.maprange(st, 0.45, 0.75, 0.0, 0.45), col, g.mix(1.0, col, (0.35, 0.32, 0.28), "MULTIPLY"))
    rust = g.maprange(g.noise(oc, 2.5, 6.0, 0.65), 0.64, 0.72, 0.0, 0.8)
    col = g.mix(rust, col, g.rgb(_srgb("#5c3a24")))
    col, rough = wear(g, col, t["rough"], 1.5, streaks=False, base=True, ao_dist=0.3)
    g.to_bsdf(col, rough, t["normal"], 0.25)


def wood(m, color_src, key="planks", louvre=False, gloss=False, frame=False):
    g = G(m)
    t = g.pbr(key)
    col = tinted(g, t, key, color_src, 0.1)
    rough = t["rough"]
    if gloss:
        rough = g.math("MULTIPLY", rough, 0.7)
    col, rough = wear(g, col, rough, 0.7, streaks=False, base=False, ao_dist=0.2)
    nrm = t["normal"]
    if louvre:
        sep = g.n("ShaderNodeSeparateXYZ")
        g.link(g.uv, sep.inputs[0])
        wave = g.math("FRACT", g.math("MULTIPLY", sep.outputs["Y"], 1.0 / 0.055))
        bump = g.n("ShaderNodeBump")
        bump.inputs["Strength"].default_value = 0.9
        bump.inputs["Distance"].default_value = 0.02
        g.link(wave, bump.inputs["Height"])
        g.link(nrm, bump.inputs["Normal"])
        nrm = bump.outputs["Normal"]
    g.to_bsdf(col, rough, nrm)
    return g


def frame_wood(m):
    g = G(m)
    t = g.pbr("planks", 0.6)
    base = g.attr("frame", "OBJECT", "Color")
    pvc = g.rgb(_srgb("#eeeeea"))
    wr = g.attr("wrand")
    tint = g.mix(g.maprange(wr, 0.88, 0.881, 0.0, 1.0), base, pvc)
    col = tinted(g, t, "planks", tint, 0.0)
    col = g.mix(0.6, col, tint)       # mostly paint colour, a little grain
    col, rough = wear(g, col, g.maprange(t["rough"], 0.0, 1.0, 0.35, 0.7), 0.6, streaks=False, base=False,
                      ao_dist=0.15)
    t["nm_node"].inputs["Strength"].default_value = 0.4
    g.to_bsdf(col, rough, t["normal"])


def glass(m):
    """Opaque window: glossy reflection over a dark interior (curtains on some)."""
    g = G(m)
    nt = g.nt
    nt.nodes.remove(g.bsdf)
    wr = g.attr("wrand")
    interior = g.ramp(wr, [(0.0, _srgb("#0b0c0d")), (0.25, _srgb("#121110")), (0.4, _srgb("#5a5248")),
                           (0.52, _srgb("#141515")), (0.6, _srgb("#8a8478")), (0.66, _srgb("#0e0f10")),
                           (0.9, _srgb("#1a1714"))], "CONSTANT")
    # interior depth: darker toward the middle of the pane
    nz = g.noise(g.obj_coords(), 6.0, 2.0, 0.5)
    interior = g.mix(g.maprange(nz, 0.3, 0.7, 0.0, 0.35), interior, (0.0, 0.0, 0.0))
    dif = g.n("ShaderNodeBsdfDiffuse")
    g.link(interior, dif.inputs["Color"])
    gl = g.n("ShaderNodeBsdfGlossy")
    gl.inputs["Roughness"].default_value = 0.02
    gl.inputs["Color"].default_value = (0.8, 0.82, 0.84, 1.0)
    # slight waviness in old panes
    bump = g.n("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.08
    g.link(g.noise(g.obj_coords(), 2.5, 2.0, 0.5), bump.inputs["Height"])
    g.link(bump.outputs["Normal"], gl.inputs["Normal"])
    fr = g.n("ShaderNodeFresnel")
    fr.inputs["IOR"].default_value = 1.52
    g.link(bump.outputs["Normal"], fr.inputs["Normal"])
    fac = g.math("ADD", g.math("MULTIPLY", fr.outputs["Fac"], 0.75), 0.015, clamp=True)
    mixs = g.n("ShaderNodeMixShader")
    g.link(fac, mixs.inputs[0])
    g.link(dif.outputs[0], mixs.inputs[1])
    g.link(gl.outputs[0], mixs.inputs[2])
    # Task 4 hook: emission strength 0 for now
    em = g.n("ShaderNodeEmission")
    em.name = "WindowLight"
    em.inputs["Strength"].default_value = 0.0
    em.inputs["Color"].default_value = (1.0, 0.72, 0.42, 1.0)
    add = g.n("ShaderNodeAddShader")
    g.link(mixs.outputs[0], add.inputs[0])
    g.link(em.outputs[0], add.inputs[1])
    g.link(add.outputs[0], g.out.inputs["Surface"])


def ground(m):
    """Granite setts (~12 cm) with dark, damp joints; asphalt patches in the lower town."""
    g = G(m)
    c = g.pbr("setts", offset=False)
    a = g.pbr("asphalt", offset=False)
    oc = g.world_coords()
    sep = g.n("ShaderNodeSeparateXYZ")
    g.link(oc, sep.inputs[0])
    lower = g.maprange(sep.outputs["Z"], -2.6, -3.2, 0.0, 1.0)
    pn = g.noise(oc, 0.12, 3.0, 0.6, 0.4)
    patch = g.math("MULTIPLY", g.maprange(pn, 0.52, 0.56), lower)
    h = c["disp"]
    joint = g.maprange(h, 0.22, 0.42, 1.0, 0.0)                 # 1 in the joints
    ccol = g.hsv(c["diff"], 0.5, 0.55, 0.62)                    # dark grey granite / basalt
    ccol = g.mix(g.math("MULTIPLY", joint, 0.85), ccol, g.mix(1.0, ccol, (0.22, 0.2, 0.18), "MULTIPLY"))
    blot = g.noise(oc, 0.5, 5.0, 0.6)
    ccol = g.mix(g.maprange(blot, 0.45, 0.75, 0.0, 0.3), ccol, g.mix(1.0, ccol, (0.55, 0.52, 0.48), "MULTIPLY"))
    acol = g.hsv(a["diff"], 0.5, 0.6, 1.0)
    col = g.mix(patch, ccol, acol)
    crough = g.mixf(joint, g.maprange(c["rough"], 0.0, 1.0, 0.42, 0.78), 0.3)   # worn tops, wet joints
    rough = g.mixf(patch, crough, a["rough"])
    bump = g.n("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 1.0
    bump.inputs["Distance"].default_value = 0.018
    g.link(h, bump.inputs["Height"])
    g.link(c["normal"], bump.inputs["Normal"])
    nrm = g.n("ShaderNodeMix", data_type="VECTOR")
    g.feed(g._in(nrm, "Factor", "VALUE"), patch)
    g.link(bump.outputs["Normal"], g._in(nrm, "A", "VECTOR"))
    g.link(a["normal"], g._in(nrm, "B", "VECTOR"))
    col, rough = wear(g, col, rough, 0.5, streaks=False, base=False, ao_dist=0.5)
    g.to_bsdf(col, rough, g._outp(nrm, "Result", "VECTOR"))


def concrete(m, tint_hex="#b9b4aa"):
    g = G(m)
    t = g.pbr("concrete")
    col = tinted(g, t, "concrete", g.rgb(_srgb(tint_hex)), 0.4)
    col, rough = wear(g, col, t["rough"], 0.9, streaks=False, base=False, ao_dist=0.4)
    g.to_bsdf(col, rough, t["normal"])


def tower_stone(m):
    """Galata Tower: neat cut ashlar, warm grey-beige limestone, darker and damp at the base."""
    g = G(m)
    t = g.pbr("tower_ashlar")
    tint = g.mix(0.25, g.rgb(_srgb("#c9bca6")), g.objinfo.outputs["Color"])
    col = tinted(g, t, "tower_ashlar", tint, 0.45, 1.0, 0.85)
    oc = g.obj_coords()
    sep = g.n("ShaderNodeSeparateXYZ")
    g.link(oc, sep.inputs[0])
    z = sep.outputs["Z"]            # tower origin at z 0; its ground is near z -9.6
    base = g.maprange(z, -10.0, -2.0, 0.6, 0.0)
    base = g.math("MULTIPLY", base, g.maprange(g.noise(oc, 1.5, 4.0, 0.6), 0.3, 0.7, 0.6, 1.2))
    col = g.mix(base, col, g.mix(1.0, col, (0.42, 0.42, 0.38), "MULTIPLY"))
    # long rain streaks down the shaft
    st = g.noise(g.vmath("MULTIPLY", oc, (2.0, 2.0, 0.08)), 1.0, 5.0, 0.6)
    col = g.mix(g.maprange(st, 0.5, 0.78, 0.0, 0.35), col, g.mix(1.0, col, (0.55, 0.53, 0.5), "MULTIPLY"))
    col, rough = wear(g, col, t["rough"], 0.6, streaks=False, base=False, ao_dist=0.6)
    g.to_bsdf(col, rough, t["normal"])


def tower_cap(m):
    g = G(m)
    t = g.pbr("metal", 2.0)
    col = tinted(g, t, "metal", g.rgb(_srgb("#46505b")), 0.1)
    # standing seams running up the cone
    oc = g.obj_coords()
    sep = g.n("ShaderNodeSeparateXYZ")
    g.link(oc, sep.inputs[0])
    ang = g.math("ARCTAN2", sep.outputs["X"], sep.outputs["Y"])
    seams = g.math("FRACT", g.math("MULTIPLY", ang, 72 / 6.283185))
    seams = g.maprange(seams, 0.0, 0.08, 1.0, 0.0)
    bump = g.n("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.8
    bump.inputs["Distance"].default_value = 0.03
    g.link(seams, bump.inputs["Height"])
    g.link(t["normal"], bump.inputs["Normal"])
    # pale streaks of oxidation running down
    st = g.noise(g.vmath("MULTIPLY", oc, (3.0, 3.0, 0.15)), 1.0, 4.0, 0.6)
    col = g.mix(g.maprange(st, 0.5, 0.8, 0.0, 0.4), col, g.rgb(_srgb("#7d878c")))
    g.to_bsdf(col, g.maprange(t["rough"], 0.0, 1.0, 0.35, 0.65), bump.outputs["Normal"], 0.55)


def simple(m, hexcol, rough=0.6, noise_k=0.15, metal=0.0):
    g = G(m)
    c = g.rgb(_srgb(hexcol))
    n = g.noise(g.obj_coords(), 8.0, 3.0, 0.6)
    col = g.hsv(c, 0.5, 1.0, g.maprange(n, 0.3, 0.7, 1 - noise_k, 1 + noise_k))
    g.to_bsdf(col, rough, None, metal)


def plant(m):
    g = G(m)
    n = g.noise(g.obj_coords(), 14.0, 4.0, 0.7)
    col = g.ramp(n, [(0.3, _srgb("#1c2b12")), (0.55, _srgb("#3c5a22")), (0.75, _srgb("#6b7f35"))])
    bump = g.n("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.8
    g.link(n, bump.inputs["Height"])
    g.to_bsdf(col, 0.6, bump.outputs["Normal"])
    g.bsdf.inputs["Subsurface Weight"].default_value = 0.15


def apply(tex_root):
    global ROOT
    ROOT = tex_root
    done = []

    def have(n):
        m = bpy.data.materials.get(n)
        if m is not None:
            done.append(n)
        return m
    if (m := have("Facade_A")):
        facade(m, "plaster", 0.25, 1.0, 1.4, contrast=0.8, peel=0.35)
    if (m := have("Facade_B")):
        facade(m, "plaster_worn", 0.3, 0.7, 1.3, contrast=0.4, size_mul=1.6, peel=0.45)
    if (m := have("Facade_C")):
        facade(m, "ashlar", 0.6, 0.3, 1.1, contrast=0.5, size_mul=2.2)
    if (m := have("Trim")):
        trim(m)
    if (m := have("Ashlar")):
        trim(m, "#d6ccba", "ashlar", 2.2, 0.08, 0.45, 0.6)
    if (m := have("Plastic")):
        simple(m, "#d9d8d2", 0.45, 0.06)
    if (m := have("Roof")):
        roof(m)
    if (m := have("Stone")):
        stone(m, "rubble", "#b3a998", 1.0, 0.5)
    if (m := have("TowerStone")):
        tower_stone(m)
    if (m := have("TowerCap")):
        tower_cap(m)
    if (m := have("Ground")):
        ground(m)
    if (m := have("Concrete")):
        concrete(m)
    if (m := have("Kerb")):
        concrete(m, "#9a978f")
    if (m := have("Glass")):
        glass(m)
    if (m := have("Window")):
        simple(m, "#151617", 0.3)
    if (m := have("FrameWood")):
        frame_wood(m)
    if (m := have("CumbaWood")):
        _cumba(m)
    if (m := have("ShutterWood")):
        _attr_wood(m, "shut", louvre=True)
    if (m := have("DoorWood")):
        _door_wood(m)
    if (m := have("ShopShutter")):
        shop_shutter(m)
    if (m := have("Iron")):
        painted_metal(m, "#1d201e", 0.5, 0.05)
    if (m := have("Metal")):
        painted_metal(m, "#202322", 0.5, 0.0)
    if (m := have("Pipe")):
        painted_metal(m, "#8a8780", 0.3, 0.1, palette=["#8a8780", "#6b6a66", "#9b8f7a", "#5c5f60"])
    if (m := have("Cable")):
        simple(m, "#101010", 0.5, 0.05)
    if (m := have("Pot")):
        simple(m, "#9a5236", 0.8, 0.2)
    if (m := have("Plant")):
        plant(m)
    if (m := have("Wood")):
        g = G(m)
        t = g.pbr("planks")
        col = tinted(g, t, "planks", g.rgb(_srgb("#8a6a48")), 0.6)
        g.to_bsdf(col, t["rough"], t["normal"])
    if (m := have("Paper")):
        simple(m, "#e6e1d4", 0.8, 0.03)
    return {"materials": done, "images": len(bpy.data.images)}


def _cumba(m):
    g = G(m)
    t = g.pbr("planks")
    tint = g.attr("cumba", "OBJECT", "Color")
    col = tinted(g, t, "planks", tint, 0.25)
    col, rough = wear(g, col, t["rough"], 0.9, streaks=False, base=False, ao_dist=0.3)
    g.to_bsdf(col, rough, t["normal"])


def _attr_wood(m, prop, louvre=False):
    g = G(m)
    t = g.pbr("planks", 0.7, rot90=True)
    tint = g.attr(prop, "OBJECT", "Color")
    col = tinted(g, t, "planks", tint, 0.3)
    col, rough = wear(g, col, t["rough"], 0.7, streaks=False, base=False, ao_dist=0.15)
    nrm = t["normal"]
    if louvre:
        sep = g.n("ShaderNodeSeparateXYZ")
        g.link(g.uv, sep.inputs[0])
        wave = g.math("FRACT", g.math("MULTIPLY", sep.outputs["Y"], 1.0 / 0.055))
        bump = g.n("ShaderNodeBump")
        bump.inputs["Strength"].default_value = 0.9
        bump.inputs["Distance"].default_value = 0.015
        g.link(wave, bump.inputs["Height"])
        g.link(nrm, bump.inputs["Normal"])
        nrm = bump.outputs["Normal"]
    g.to_bsdf(col, rough, nrm)


def _door_wood(m):
    g = G(m)
    t = g.pbr("planks", 0.8)
    pal = ["#4a2e1c", "#3a2a1e", "#2f3a30", "#5a3a22", "#283038", "#6a4a2c"]
    tint = g.ramp(g.objinfo.outputs["Random"], [(i / len(pal), _srgb(h)) for i, h in enumerate(pal)], "CONSTANT")
    col = tinted(g, t, "planks", tint, 0.2, 1.4)
    col, rough = wear(g, col, g.math("MULTIPLY", t["rough"], 0.75), 0.6, streaks=False, base=True, ao_dist=0.2)
    g.to_bsdf(col, rough, t["normal"])
