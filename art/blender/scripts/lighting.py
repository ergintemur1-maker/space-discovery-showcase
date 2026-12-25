"""Night, dusk and day lighting for the Galata street (Plan 2a, Task 4).

Run inside Blender 5.1 with galata_street.blend open (through the Blender MCP):
    p = r"<repo>/art/blender/scripts/lighting.py"
    ns = {"__file__": p}; exec(open(p, encoding="utf-8").read(), ns); ns["apply"]("night")

One scene, one view layer; the state is switched by apply(state), state in
{"night", "dusk", "day"}. apply() first runs setup() (idempotent: it rebuilds
everything it owns, so it also works after build_scene.py) and then sets EVERY
look parameter explicitly, so no state leaks into the next one and nothing
relies on render_cp2.daylight()/undo_daylight():

  * Sun object: render visibility, strength, colour, angle, rotation.
  * World: node tree rebuilt from scratch (day: CP2b sky + grade; dusk:
    blue-hour multiple-scattering sky, Sun below the horizon; night: the
    game's NELM 3 light-pollution colour as a dim dome, brighter low down).
  * Film: transparent, Cycles film exposure; view: AgX, look, view exposure,
    white balance on/off + temperature, gamma, curve mapping off.
  * Lights collection: every street lamp (lamp=True) on/off, energy, colour
    temperature; tower floodlights on/off; lamp-head glass emission (object
    property "lit"); lit windows (Glass material, value nodes WL_Frac and
    WL_Strength).

What setup() owns (all lighting data, no geometry is moved or added):
  * Text "LampIES": a synthetic type-C IES profile (lantern with a mild
    batwing, little light above the horizontal), used by every lamp.
  * Material "LampGlass": frosted, emissive lantern glass, transparent to
    shadow rays so the light inside the lantern gets out. The lantern side
    and bottom faces of the Lamp_*_Head meshes get it (material slot only),
    and the Poly Haven lamp posts get it as an object-level override of their
    glass and bulb slots.
  * Spot lights TowerFlood_00..11 (ring at the tower foot, grazing the
    ashlar) and TowerFlood_Hi_0..3 (from neighbouring roofs, upper drum and
    cap), ~3500 K, in collection Lights (lamp=False, flood=True).
  * Glass material: nodes WL_* that light a seeded share of the windows
    (warm interiors, varied brightness and colour, some with curtains or
    blinds partly drawn), shown behind the glass reflection. Per-house
    activity is object property "win_act" (seeded from the object name).

  * Material TowerCap: nodes LT_CapGrey / LT_CapWarm and the BSDF metallic / specular (see CAP_DUSK).

Light objects are never visible to the camera (the emissive heads are).

White balance: night and dusk keep the view white balance OFF and bake a
3900 K camera balance into the light colours (kelvin_rgb), so the
scene-linear EXR and the tone-mapped PNG agree (the EXR is what Unity gets).
The brightening for night/dusk is Cycles film exposure (in the EXR), with
view exposure 0. Day keeps the approved CP2b view settings (WB 6900 K, view
exposure -0.6), since its panorama is an LDR PNG.
"""
import math
import random
import zlib

import bpy
from mathutils import Vector

SEED = 2611
STATES = ("night", "dusk", "day")
TOWER = "GalataTower"

# ---------------------------------------------------------------- state tables
# Day = the approved Checkpoint 2b look (render_cp2.daylight() values).
DAY_SKY = dict(sky_type="MULTIPLE_SCATTERING", sun_disc=False, sun_size=0.009512044489383698, sun_intensity=1.0,
               sun_elevation=0.6632251143455505, sun_rotation=0.0, altitude=100.0, air_density=1.0,
               aerosol_density=1.0, ozone_density=1.0)

STATE = {
    "day": dict(
        sun=dict(on=True, energy=3.8, color=(1.0, 0.93, 0.84), angle=0.06981316953897476,
                 rot=(0.9075711965560913, 0.0, -0.7853982448577881)),
        world="day", world_strength=0.42, sky_sat=0.5, fill_warm=(1.0, 0.9, 0.78),
        film_exposure=1.0, view_exposure=-0.6, look="AgX - Medium High Contrast", wb=True, wb_temp=6900.0,
        lamps="off", lamp_energy=0.0, floods=False, flood_scale=0.0, head=0.0,
        win_frac=0.0, win_strength=0.0, samples=128),
    "dusk": dict(
        sun=dict(on=False, energy=0.0, color=(1.0, 0.93, 0.84), angle=0.06981316953897476,
                 rot=(0.9075711965560913, 0.0, -0.7853982448577881)),
        world="dusk", world_strength=8.0, sun_el_deg=-4.5, sun_az_deg=285.0,
        film_exposure=1.3, view_exposure=0.0, look="AgX - Base Contrast", wb=False, wb_temp=6500.0,
        lamps="half", lamp_energy=1.0, floods=True, flood_scale=1.0, head=1.0,
        win_frac=0.08, win_strength=1.0, samples=256),
    "night": dict(
        sun=dict(on=False, energy=0.0, color=(1.0, 0.93, 0.84), angle=0.06981316953897476,
                 rot=(0.9075711965560913, 0.0, -0.7853982448577881)),
        world="night", world_strength=1.0,
        film_exposure=1.6, view_exposure=0.0, look="AgX - High Contrast", wb=False, wb_temp=6500.0,
        lamps="all", lamp_energy=1.0, floods=True, flood_scale=1.0, head=1.0,
        win_frac=0.21, win_strength=1.0, samples=384),
}

# Tunables shared by dusk and night (scaled per state by the factors above).
LAMP_W = 18.0                 # W per street lamp (IES-shaped)
LAMP_W_NEAR = 20.0            # the one lamp within 15 m
LAMP_TEMPS = (2200.0, 3000.0)  # high-pressure sodium, warm LED
SODIUM_SHARE = 0.25
# Street lamps on at dusk besides Lamp_Near: 7 of the 14 others. Pinned (it was random.Random(SEED + 7).sample over
# the sorted names, which the dusk panorama was rendered with), so adding or renaming a lamp cannot reshuffle it.
DUSK_ON = ("Lamp_03", "Lamp_04", "Lamp_05", "Lamp_07", "Lamp_10", "Lamp_12", "Lamp_13")
HEAD_EMIT = 2.0               # lantern glass radiance when lit (linear, before film exposure)
FLOOD_W = 12000.0             # W per ring spot at the tower foot (grazing, so most is lost)
FLOOD_HI_W = 30000.0          # W per spot from the roofs (~32 m throw)
FLOOD_K = 3500.0
FLOOD_RING_DEG = 40.0         # ring spots: cone angle (soft edge, blend 1)
FLOOD_HI_DEG = 40.0           # roof spots: broad soft wash, no hot spots
WIN_EMIT = 1.5                # lit window radiance at brightness 1 (linear, before film exposure)
ACT_BASE, ACT_GAIN = 0.55, 0.9  # per-house window activity: share = frac * (base + gain * win_act)
WHITE_K = 3900.0              # camera white balance baked into light colours (see kelvin_rgb)
# Tower cap at dusk: the lead cone is lit by the blue-hour sky only (the floods stop below it), and its slate-blue
# paint plus metallic 0.55 turned it a saturated blue. Dusk only: grey the paint, warm it, less metal and specular.
# Night and day keep the material as built (the nodes pass through, CAP_BASE values).
CAP_MAT = "TowerCap"
CAP_BASE = dict(sat_fac=0.0, warm_fac=0.0, warm=(1.0, 1.0, 1.0), metallic=0.55, specular=0.5)
CAP_DUSK = dict(sat_fac=1.0, warm_fac=1.0, warm=(1.6, 1.1, 0.62), metallic=0.15, specular=0.3)
NIGHT_GLOW = (0.319, 0.214, 0.133)   # game GlowColor (0.60, 0.50, 0.40) sRGB -> linear
NIGHT_GLOW_STRENGTH = 0.04           # dim dome; it lights, never shows (film transparent)

# Synthetic type-C IES profile: candela by vertical angle (0 = straight down).
IES_ANGLES = [0, 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90,
              95, 100, 105, 110, 120, 135, 150, 165, 180]
IES_CD = [0.60, 0.61, 0.62, 0.65, 0.68, 0.72, 0.76, 0.81, 0.86, 0.91, 0.95, 0.98, 1.00, 0.95, 0.80, 0.58,
          0.36, 0.22, 0.15, 0.115, 0.095, 0.08, 0.07, 0.055, 0.04, 0.03, 0.025, 0.02]


def _blackbody_rgb(kelvin):
    """Linear Rec.709 colour of a blackbody (Planck spectrum, CIE 1931 fit of Wyman et al. 2013)."""
    def g(x, mu, s1, s2):
        t = (x - mu) / (s1 if x < mu else s2)
        return math.exp(-0.5 * t * t)
    X = Y = Z = 0.0
    for nm in range(380, 781, 5):
        lam = nm * 1e-9
        e = 1.0 / (lam ** 5 * (math.exp(1.4388e-2 / (lam * kelvin)) - 1.0))
        X += e * (1.056 * g(nm, 599.8, 37.9, 31.0) + 0.362 * g(nm, 442.0, 16.0, 26.7) - 0.065 * g(nm, 501.1, 20.4, 26.2))
        Y += e * (0.821 * g(nm, 568.8, 46.9, 40.5) + 0.286 * g(nm, 530.9, 16.3, 31.1))
        Z += e * (1.217 * g(nm, 437.0, 11.8, 36.0) + 0.681 * g(nm, 459.0, 26.0, 13.8))
    r = 3.2406 * X - 1.5372 * Y - 0.4986 * Z
    gg = -0.9689 * X + 1.8758 * Y + 0.0415 * Z
    b = 0.0557 * X - 0.2040 * Y + 1.0570 * Z
    return [max(r, 0.0), max(gg, 0.0), max(b, 0.0)]


def kelvin_rgb(kelvin, white=None):
    """Linear RGB of a blackbody at `kelvin` as a camera balanced to `white` K would record it.

    The white balance is baked into the light colours (not the view transform), so the
    scene-linear EXR and the tone-mapped PNG agree. Max channel = 1.
    """
    white = WHITE_K if white is None else white
    c, w = _blackbody_rgb(kelvin), _blackbody_rgb(white)
    rgb = [x / max(y, 1e-12) for x, y in zip(c, w)]
    m = max(rgb)
    return tuple(round(x / m, 4) for x in rgb)


def _crc(name, salt=0):
    return zlib.crc32(name.encode("utf-8")) ^ (SEED + salt)


# ---------------------------------------------------------------- helpers
def _lights_coll():
    c = bpy.data.collections.get("Lights")
    if c is None:
        raise RuntimeError("collection Lights missing")
    return c


def street_lamps():
    """Light objects with lamp=True, sorted by name (Lamp_00..Lamp_14, Lamp_Near)."""
    return sorted((o for o in _lights_coll().all_objects if o.type == "LIGHT" and o.get("lamp")),
                  key=lambda o: o.name)


def floods():
    return sorted((o for o in _lights_coll().all_objects if o.type == "LIGHT" and o.get("flood")),
                  key=lambda o: o.name)


def lamp_temp(o):
    """Seeded: about a third of the lamps are old sodium, the rest warm LED."""
    if o.name == "Lamp_Near":
        return LAMP_TEMPS[1]
    return LAMP_TEMPS[0] if random.Random(_crc(o.name, 1)).random() < SODIUM_SHARE else LAMP_TEMPS[1]


def dusk_on(o):
    """Half of the street lamps is on at dusk (the near lamp too): the pinned DUSK_ON list."""
    return o.name == "Lamp_Near" or o.name in DUSK_ON


def _head_objects(light):
    """Mesh objects whose lantern belongs to this light."""
    out = []
    h = bpy.data.objects.get(light.name + "_Head")
    if h is not None:
        out.append(h)
    for o in bpy.data.objects:
        if o.get("lamp_light") == light.name:
            out.append(o)
    return out


# ---------------------------------------------------------------- setup
def _ies_text():
    t = bpy.data.texts.get("LampIES") or bpy.data.texts.new("LampIES")
    lines = ["IESNA:LM-63-2002", "[TEST] synthetic profile for Plan 2a (not a real luminaire)",
             "[LUMCAT] lantern, mild batwing", "TILT=NONE",
             f"1 -1 1000 {len(IES_ANGLES)} 1 1 2 0.3 0.3 0.4", "1.0 1.0 60",
             " ".join(str(a) for a in IES_ANGLES), "0", " ".join(f"{c:.3f}" for c in IES_CD)]
    t.from_string("\n".join(lines) + "\n")
    return t


def _lamp_light_nodes(ld, ies):
    ld.use_nodes = True
    nt = ld.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputLight")
    em = nt.nodes.new("ShaderNodeEmission")
    tex = nt.nodes.new("ShaderNodeTexIES")
    tex.mode = "INTERNAL"
    tex.ies = ies
    tex.inputs["Strength"].default_value = 1.0
    nt.links.new(tex.outputs["Fac"], em.inputs["Strength"])
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])


def _lamp_glass():
    m = bpy.data.materials.get("LampGlass") or bpy.data.materials.new("LampGlass")
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    N = nt.nodes.new
    L = nt.links.new
    out = N("ShaderNodeOutputMaterial")
    bsdf = N("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = (0.62, 0.6, 0.55, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.35
    bsdf.inputs["Coat Weight"].default_value = 0.5
    lit = N("ShaderNodeAttribute")
    lit.attribute_type = "OBJECT"
    lit.attribute_name = "lit"
    lcol = N("ShaderNodeAttribute")
    lcol.attribute_type = "OBJECT"
    lcol.attribute_name = "lcol"
    # a little brighter at the bottom of the lantern (the source sits low)
    geo = N("ShaderNodeNewGeometry")
    sep = N("ShaderNodeSeparateXYZ")
    L(geo.outputs["Normal"], sep.inputs[0])
    mr = N("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = -1.0
    mr.inputs["From Max"].default_value = 1.0
    mr.inputs["To Min"].default_value = 1.4
    mr.inputs["To Max"].default_value = 0.8
    L(sep.outputs["Z"], mr.inputs["Value"])
    mul = N("ShaderNodeMath")
    mul.operation = "MULTIPLY"
    L(lit.outputs["Fac"], mul.inputs[0])
    L(mr.outputs["Result"], mul.inputs[1])
    L(lcol.outputs["Color"], bsdf.inputs["Emission Color"])
    L(mul.outputs["Value"], bsdf.inputs["Emission Strength"])
    # shadow rays pass through the glass, so the light inside the lantern gets out
    lp = N("ShaderNodeLightPath")
    tr = N("ShaderNodeBsdfTransparent")
    mix = N("ShaderNodeMixShader")
    L(lp.outputs["Is Shadow Ray"], mix.inputs[0])
    L(bsdf.outputs[0], mix.inputs[1])
    L(tr.outputs[0], mix.inputs[2])
    L(mix.outputs[0], out.inputs["Surface"])
    return m


def _assign_lantern(head, lg):
    """Lantern side + bottom faces of a Lamp_*_Head mesh get LampGlass (slot only, no geometry change)."""
    me = head.data
    names = [s.material.name if s.material else None for s in head.material_slots]
    if "LampGlass" not in names:
        me.materials.append(lg)
        names.append("LampGlass")
    gi = names.index("LampGlass")
    n = 0
    for p in me.polygons:
        zs = [me.vertices[v].co.z for v in p.vertices]
        rs = [math.hypot(me.vertices[v].co.x, me.vertices[v].co.y) for v in p.vertices]
        c = p.center
        if -0.11 <= min(zs) and max(zs) <= 0.352 and c.z < 0.34 and max(rs) <= 0.205 and min(rs) >= 0.115:
            p.material_index = gi
            n += 1
        elif p.material_index == gi:
            p.material_index = 0
    return n


def _posts(lg):
    """Poly Haven lamp posts: object-level LampGlass override on glass and bulb; link to their light."""
    done = []
    lamps = street_lamps()
    for o in bpy.data.objects:
        if not o.name.startswith("LampPost_") or o.type != "MESH":
            continue
        # nearest lamp light above the post
        best = min(lamps, key=lambda L: (Vector(L.location[:2]) - Vector(o.location[:2])).length)
        o["lamp_light"] = best.name
        for s in o.material_slots:
            base = s.material.name if s.material else ""
            if "glass" in base or "bulb" in base or s.link == "OBJECT":
                s.link = "OBJECT"
                s.material = lg
        done.append((o.name, best.name))
    return done


def _floods():
    """Warm-white spots: a ring grazing the tower shaft from its foot plus four from the roofs."""
    coll = _lights_coll()
    t = bpy.data.objects[TOWER]
    c = t.matrix_world.translation
    sc = bpy.context.scene
    dg = bpy.context.evaluated_depsgraph_get()
    made = []

    def spot(name, pos, aim, size_deg, blend, energy, radius):
        ld = bpy.data.lights.get(name) or bpy.data.lights.new(name, "SPOT")
        ld.type = "SPOT"
        ld.spot_size = math.radians(size_deg)
        ld.spot_blend = blend
        ld.shadow_soft_size = radius
        ld.use_nodes = False
        ld["base_energy"] = energy
        ob = bpy.data.objects.get(name)
        if ob is None:
            ob = bpy.data.objects.new(name, ld)
            coll.objects.link(ob)
        ob.data = ld
        ob.location = pos
        d = (Vector(aim) - Vector(pos)).normalized()
        ob.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
        ob["flood"] = True
        ob["lamp"] = False
        made.append(ob.name)
        return ob

    n_ring = 12
    for i in range(n_ring):
        a = 2 * math.pi * (i + 0.5) / n_ring
        dx, dy = math.sin(a), math.cos(a)
        probe = Vector((c.x + 11.4 * dx, c.y + 11.4 * dy, 60.0))
        hit, loc, _n, _i, _o, _m = sc.ray_cast(dg, probe, Vector((0, 0, -1)))
        gz = loc.z if hit else -9.5
        pos = (c.x + 11.2 * dx, c.y + 11.2 * dy, gz + 0.25)
        aim = (c.x + 8.3 * dx, c.y + 8.3 * dy, 24.0)
        spot(f"TowerFlood_{i:02d}", pos, aim, FLOOD_RING_DEG, 1.0, FLOOD_W, 0.2)
    # four high spots on surrounding roofs, toward the eye side (tower az 160 from the eye)
    to_eye = Vector((-c.x, -c.y, 0)).normalized()
    side = Vector((to_eye.y, -to_eye.x, 0))
    for i, (along, off) in enumerate(((32.0, -16.0), (32.0, -6.0), (32.0, 6.0), (32.0, 16.0))):
        p = c + to_eye * along + side * off
        probe = Vector((p.x, p.y, 80.0))
        hit, loc, _n, _i, _o, _m = sc.ray_cast(dg, probe, Vector((0, 0, -1)))
        gz = (loc.z if hit else 5.0) + 1.2
        aim = (c.x, c.y, 34.0 if i in (1, 2) else 22.0)
        spot(f"TowerFlood_Hi_{i}", (p.x, p.y, gz), aim, FLOOD_HI_DEG, 1.0, FLOOD_HI_W, 0.5)
    return made


def _window_nodes():
    """Rebuild the WL_* nodes in material Glass (lit windows behind the reflection)."""
    m = bpy.data.materials["Glass"]
    nt = m.node_tree
    for n in [n for n in nt.nodes if n.name.startswith("WL_")]:
        nt.nodes.remove(n)
    em = nt.nodes["WindowLight"]
    add = next(n for n in nt.nodes if n.type == "ADD_SHADER")
    mixs = add.inputs[0].links[0].from_node
    fac_src = mixs.inputs[0].links[0].from_socket          # Fresnel weight of the reflection
    x0, y0 = em.location.x - 1800, em.location.y - 400

    def N(t, name, dx=0, dy=0, **kw):
        n = nt.nodes.new(t)
        n.name = n.label = "WL_" + name
        n.location = (x0 + dx, y0 + dy)
        for k, v in kw.items():
            setattr(n, k, v)
        return n

    L = nt.links.new

    def math_(op, a, b=None, name="", clamp=False, dx=0, dy=0):
        n = N("ShaderNodeMath", name or op.lower(), dx, dy, operation=op, use_clamp=clamp)
        for i, v in enumerate((a, b)):
            if v is None:
                continue
            if isinstance(v, (int, float)):
                n.inputs[i].default_value = v
            else:
                L(v, n.inputs[i])
        return n.outputs[0]

    def fract_of(scale, off, name):
        return math_("FRACT", math_("ADD", math_("MULTIPLY", wr, scale), off), name=name)

    frac = N("ShaderNodeValue", "Frac", 0, 400)
    frac.outputs[0].default_value = 0.0
    strength = N("ShaderNodeValue", "Strength", 0, 300)
    strength.outputs[0].default_value = 0.0
    wra = N("ShaderNodeAttribute", "wrand", 0, 200, attribute_type="GEOMETRY", attribute_name="wrand")
    wr = wra.outputs["Fac"]
    act = N("ShaderNodeAttribute", "act", 0, 100, attribute_type="OBJECT", attribute_name="win_act")
    # lit = fract(13 wrand + .37) < frac * (ACT_BASE + ACT_GAIN act)
    thr = math_("MULTIPLY", frac.outputs[0],
                math_("ADD", math_("MULTIPLY", act.outputs["Fac"], ACT_GAIN), ACT_BASE), name="thr")
    lit = math_("LESS_THAN", fract_of(13.0, 0.37, "h_lit"), thr, name="lit")
    # brightness 0.4..1, skewed low (many dim rooms, a few bright ones)
    b = math_("ADD", math_("MULTIPLY", math_("POWER", fract_of(29.7, 0.11, "h_b"), 1.5), 0.6), 0.4, name="bright")
    # colour: incandescent / warm LED / neutral LED / TV blue
    cls = fract_of(53.3, 0.21, "h_col")
    ramp = N("ShaderNodeValToRGB", "col", 600, 200)
    cr = ramp.color_ramp
    cr.interpolation = "CONSTANT"
    while len(cr.elements) > 1:
        cr.elements.remove(cr.elements[-1])
    keys = [(0.0, kelvin_rgb(2500.0)), (0.4, kelvin_rgb(2800.0)), (0.72, kelvin_rgb(3200.0)),
            (0.95, kelvin_rgb(4000.0)), (0.99, (0.62, 0.7, 1.0))]
    cr.elements[0].position = keys[0][0]
    cr.elements[0].color = (*keys[0][1], 1.0)
    for p, c in keys[1:]:
        e = cr.elements.new(p)
        e.color = (*c, 1.0)
    L(cls, ramp.inputs["Fac"])
    # coverings: bare (<.4), curtains (.4-.75), blinds / shutters partly down (>.75)
    cov = fract_of(71.1, 0.53, "h_cov")
    oc = N("ShaderNodeTexCoord", "tc", 0, -200)
    sepo = N("ShaderNodeSeparateXYZ", "sepo", 200, -200)
    L(oc.outputs["Object"], sepo.inputs[0])
    wpos = N("ShaderNodeNewGeometry", "geo", 0, -400)
    sepw = N("ShaderNodeSeparateXYZ", "sepw", 200, -400)
    L(wpos.outputs["Position"], sepw.inputs[0])
    seedw = math_("MULTIPLY", wr, 97.0, name="seedw")
    # horizontal-only coordinate (along the facade) -> vertical bands
    along = math_("ADD", math_("MULTIPLY", sepo.outputs["X"], 0.73), math_("MULTIPLY", sepo.outputs["Y"], 0.68),
                  name="along")
    cv = N("ShaderNodeCombineXYZ", "cv", 400, -200)
    L(along, cv.inputs[0])
    L(seedw, cv.inputs[1])
    nband = N("ShaderNodeTexNoise", "nband", 600, -200)
    nband.noise_dimensions = "3D"
    nband.inputs["Scale"].default_value = 2.2
    nband.inputs["Detail"].default_value = 0.0
    L(cv.outputs[0], nband.inputs["Vector"])
    gap = math_("GREATER_THAN", nband.outputs["Fac"], 0.56, name="gap")
    folds = math_("ADD", math_("MULTIPLY", math_("SINE", math_("MULTIPLY", along, 42.0)), 0.18), 0.42,
                  name="folds")
    curtain = math_("ADD", math_("MULTIPLY", gap, math_("SUBTRACT", 1.0, folds)), folds, name="curtain")
    # blinds: 4 cm slats over a seeded lowered part (world z noise)
    cz = N("ShaderNodeCombineXYZ", "cz", 400, -400)
    L(sepw.outputs["Z"], cz.inputs[0])
    L(seedw, cz.inputs[1])
    nz = N("ShaderNodeTexNoise", "nz", 600, -400)
    nz.noise_dimensions = "3D"
    nz.inputs["Scale"].default_value = 0.9
    nz.inputs["Detail"].default_value = 0.0
    L(cz.outputs[0], nz.inputs["Vector"])
    down = math_("GREATER_THAN", nz.outputs["Fac"], 0.47, name="down")
    slat = math_("ADD", math_("MULTIPLY", math_("GREATER_THAN", math_("FRACT", math_("MULTIPLY", sepw.outputs["Z"],
                                                                                         25.0)), 0.7), 0.35), 0.1,
                 name="slat")
    blind = math_("ADD", math_("MULTIPLY", down, math_("SUBTRACT", slat, 1.0)), 1.0, name="blind")
    # bare rooms: a soft interior falloff (ceiling light, furniture)
    nb = N("ShaderNodeTexNoise", "nbare", 600, -600)
    nb.noise_dimensions = "4D"
    nb.inputs["Scale"].default_value = 3.0
    nb.inputs["Detail"].default_value = 2.0
    L(oc.outputs["Object"], nb.inputs["Vector"])
    L(seedw, nb.inputs["W"])
    bare = math_("ADD", math_("MULTIPLY", nb.outputs["Fac"], 0.9), 0.35, name="bare")
    is_cur = math_("MULTIPLY", math_("GREATER_THAN", cov, 0.4), math_("LESS_THAN", cov, 0.75), name="is_cur")
    is_bl = math_("GREATER_THAN", cov, 0.75, name="is_bl")
    is_bare = math_("LESS_THAN", cov, 0.4, name="is_bare")
    pat = math_("ADD", math_("ADD", math_("MULTIPLY", is_cur, curtain), math_("MULTIPLY", is_bl, blind)),
                math_("MULTIPLY", is_bare, bare), name="pattern")
    # curtain fabric tints the light (cream / rose / ochre)
    tint = N("ShaderNodeMix", "tint", 800, 0, data_type="RGBA", blend_type="MIX")
    tint.inputs["A"].default_value = (1.0, 1.0, 1.0, 1.0)
    tint.inputs["B"].default_value = (1.0, 0.78, 0.55, 1.0)
    L(math_("MULTIPLY", is_cur, math_("SUBTRACT", 1.0, gap)), tint.inputs["Factor"])
    colm = N("ShaderNodeMix", "colm", 1000, 100, data_type="RGBA", blend_type="MULTIPLY")
    colm.inputs["Factor"].default_value = 1.0
    L(ramp.outputs["Color"], colm.inputs["A"])
    L(tint.outputs["Result"], colm.inputs["B"])
    # strength = lit * bright * pattern * WIN_EMIT * state strength * (1 - reflection weight)
    s = math_("MULTIPLY", lit, b)
    s = math_("MULTIPLY", s, pat)
    s = math_("MULTIPLY", s, strength.outputs[0])
    s = math_("MULTIPLY", s, WIN_EMIT)
    s = math_("MULTIPLY", s, math_("SUBTRACT", 1.0, fac_src), name="strength_out")
    L(colm.outputs["Result"], em.inputs["Color"])
    L(s, em.inputs["Strength"])
    return m


def _win_act():
    """Seeded per-house activity 0..1 (the tower's gallery windows are always lit when windows are)."""
    n = 0
    for o in bpy.data.objects:
        if o.type != "MESH" or not any(s.material and s.material.name == "Glass" for s in o.material_slots):
            continue
        o["win_act"] = 5.0 if o.name == TOWER else random.Random(_crc(o.name, 3)).random()
        n += 1
    return n


def setup():
    ies = _ies_text()
    lg = _lamp_glass()
    heads = {}
    for lo in street_lamps():
        _lamp_light_nodes(lo.data, ies)
        lo.visible_camera = False
        h = bpy.data.objects.get(lo.name + "_Head")
        if h is not None:
            heads[h.name] = _assign_lantern(h, lg)
    posts = _posts(lg)
    fl = _floods()
    for o in floods():
        o.visible_camera = False
    _window_nodes()
    houses = _win_act()
    return {"lamps": len(street_lamps()), "heads": heads, "posts": posts, "floods": len(fl), "houses": houses}


def _cap(state):
    """Per-state grade of the tower cap (CAP_DUSK at dusk, pass-through otherwise). Idempotent: nodes LT_CapGrey
    (saturation 0) and LT_CapWarm (multiply) sit between the cap's colour and the BSDF base colour."""
    m = bpy.data.materials.get(CAP_MAT)
    if m is None or not m.use_nodes:
        raise RuntimeError(f"material {CAP_MAT} missing")
    nt = m.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    grey, warm = nt.nodes.get("LT_CapGrey"), nt.nodes.get("LT_CapWarm")
    if grey is None or warm is None:
        if not bsdf.inputs["Base Color"].is_linked:
            raise RuntimeError(f"{CAP_MAT}: base colour has no input to grade")
        src = bsdf.inputs["Base Color"].links[0].from_socket
        grey = nt.nodes.new("ShaderNodeHueSaturation")
        grey.name = grey.label = "LT_CapGrey"
        grey.inputs["Saturation"].default_value = 0.0
        warm = nt.nodes.new("ShaderNodeMix")
        warm.name = warm.label = "LT_CapWarm"
        warm.data_type, warm.blend_type = "RGBA", "MULTIPLY"
        grey.location = (bsdf.location.x - 500, bsdf.location.y - 300)
        warm.location = (bsdf.location.x - 250, bsdf.location.y - 300)
        nt.links.new(src, grey.inputs["Color"])
        nt.links.new(grey.outputs["Color"], warm.inputs["A"])
        nt.links.new(warm.outputs["Result"], bsdf.inputs["Base Color"])
    c = CAP_DUSK if state == "dusk" else CAP_BASE
    next(i for i in grey.inputs if i.name in ("Fac", "Factor")).default_value = c["sat_fac"]
    warm.inputs["Factor"].default_value = c["warm_fac"]
    warm.inputs["B"].default_value = (*c["warm"], 1.0)
    bsdf.inputs["Metallic"].default_value = c["metallic"]
    bsdf.inputs["Specular IOR Level"].default_value = c["specular"]
    return "dusk grade" if state == "dusk" else "as built"


# ---------------------------------------------------------------- world
def _world(state, p):
    sc = bpy.context.scene
    w = sc.world
    if w is None:                               # a scene without a world: make the one this module owns
        w = bpy.data.worlds.get("Daylight") or bpy.data.worlds.new("Daylight")
        sc.world = w
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    N = nt.nodes.new
    L = nt.links.new
    out = N("ShaderNodeOutputWorld")
    bg = N("ShaderNodeBackground")
    bg.name = "Background"
    bg.inputs["Strength"].default_value = p["world_strength"]
    L(bg.outputs[0], out.inputs["Surface"])
    if state == "day":
        sky = N("ShaderNodeTexSky")
        for k, v in DAY_SKY.items():
            setattr(sky, k, v)
        hs = N("ShaderNodeHueSaturation")
        hs.name = "DayGrade_Sat"
        hs.inputs["Saturation"].default_value = p["sky_sat"]
        mx = N("ShaderNodeMix")
        mx.name = "DayGrade_Warm"
        mx.data_type = "RGBA"
        mx.blend_type = "MULTIPLY"
        mx.inputs["Factor"].default_value = 1.0
        mx.inputs["B"].default_value = (*p["fill_warm"], 1.0)
        L(sky.outputs["Color"], hs.inputs["Color"])
        L(hs.outputs["Color"], mx.inputs["A"])
        L(mx.outputs["Result"], bg.inputs["Color"])
    elif state == "dusk":
        sky = N("ShaderNodeTexSky")
        for k, v in DAY_SKY.items():
            setattr(sky, k, v)
        sky.sun_elevation = math.radians(p["sun_el_deg"])
        # sky texture: sun_rotation 0 puts the Sun toward +Y (north); azimuth grows clockwise (east)
        sky.sun_rotation = math.radians(p["sun_az_deg"])
        L(sky.outputs["Color"], bg.inputs["Color"])
    else:
        # dim dome in the game's NELM 3 glow colour, brighter toward the horizon
        tc = N("ShaderNodeTexCoord")
        sep = N("ShaderNodeSeparateXYZ")
        L(tc.outputs["Generated"], sep.inputs[0])
        mr = N("ShaderNodeMapRange")
        mr.inputs["From Min"].default_value = 0.0
        mr.inputs["From Max"].default_value = 1.0
        mr.inputs["To Min"].default_value = 1.6
        mr.inputs["To Max"].default_value = 0.55
        L(sep.outputs["Z"], mr.inputs["Value"])
        col = N("ShaderNodeMix")
        col.data_type = "RGBA"
        col.blend_type = "MULTIPLY"
        col.inputs["Factor"].default_value = 1.0
        col.inputs["A"].default_value = (*NIGHT_GLOW, 1.0)
        L(mr.outputs["Result"], col.inputs["B"])
        L(col.outputs["Result"], bg.inputs["Color"])
        bg.inputs["Strength"].default_value = NIGHT_GLOW_STRENGTH * p["world_strength"]


# ---------------------------------------------------------------- apply
def apply(state, do_setup=True):
    if state not in STATES:
        raise ValueError(f"state must be one of {STATES}")
    p = STATE[state]
    info = {"state": state}
    if do_setup:
        info["setup"] = setup()
    sc = bpy.context.scene
    # Sun
    so = bpy.data.objects.get("Sun")
    if so is not None and (so.type != "LIGHT" or so.data.type != "SUN"):
        raise RuntimeError(f"object 'Sun' is not a sun light ({so.type})")
    if so is None and p["sun"]["on"]:
        raise RuntimeError(f"state {state} needs the 'Sun' light object")
    info["sun"] = "missing" if so is None else ("on" if p["sun"]["on"] else "off")
    if so is not None:
        s = p["sun"]
        so.hide_render = not s["on"]
        so.hide_viewport = not s["on"]
        so.data.energy = s["energy"]
        so.data.color = s["color"]
        so.data.angle = s["angle"]
        so.data.use_temperature = False
        so.rotation_euler = s["rot"]
    _world(state, p)
    info["cap"] = _cap(state)
    # film and view
    sc.render.film_transparent = True
    sc.cycles.film_exposure = p["film_exposure"]
    vs = sc.view_settings
    vs.view_transform = "AgX"
    vs.look = p["look"]
    vs.exposure = p["view_exposure"]
    vs.gamma = 1.0
    vs.use_curve_mapping = False
    vs.use_white_balance = p["wb"]
    vs.white_balance_temperature = p["wb_temp"]
    sc.display_settings.display_device = "sRGB"
    sc.sequencer_colorspace_settings.name = "sRGB"
    # street lamps
    names = {lo.name for lo in street_lamps()}
    if state == "dusk" and not set(DUSK_ON) <= names:
        raise RuntimeError(f"DUSK_ON lamps missing from the scene: {sorted(set(DUSK_ON) - names)}")
    on_names = []
    for lo in street_lamps():
        on = p["lamps"] == "all" or (p["lamps"] == "half" and dusk_on(lo))
        lo.hide_render = not on
        lo.hide_viewport = not on
        ld = lo.data
        ld.use_temperature = False
        ld.temperature = lamp_temp(lo)
        ld.color = kelvin_rgb(ld.temperature)
        ld.energy = (LAMP_W_NEAR if lo.name == "Lamp_Near" else LAMP_W) * p["lamp_energy"] if on else 0.0
        for h in _head_objects(lo):
            h["lit"] = HEAD_EMIT * p["head"] if on else 0.0
            h["ltemp"] = ld.temperature
            h["lcol"] = list(ld.color)
        if on:
            on_names.append(lo.name)
    # tower floodlights
    for fo in floods():
        on = p["floods"]
        fo.hide_render = not on
        fo.hide_viewport = not on
        fo.data.use_temperature = False
        fo.data.temperature = FLOOD_K
        fo.data.color = kelvin_rgb(FLOOD_K)
        fo.data.energy = fo.data.get("base_energy", FLOOD_W) * p["flood_scale"] if on else 0.0
    # windows
    nt = bpy.data.materials["Glass"].node_tree
    nt.nodes["WL_Frac"].outputs[0].default_value = p["win_frac"]
    nt.nodes["WL_Strength"].outputs[0].default_value = p["win_strength"]
    for o in bpy.data.objects:          # refresh object-property shading
        if o.get("lamp_light") or o.name.endswith("_Head"):
            o.update_tag()
    sc.cycles.samples = p["samples"]
    sc["lighting_state"] = state                # render_scope.restore() re-applies it when it cannot revert
    info.update({"lamps_on": len(on_names), "lamps_total": len(street_lamps()), "lamps_on_names": on_names,
                 "floods_on": len(floods()) if p["floods"] else 0, "lit_windows": lit_windows(p["win_frac"]),
                 "film_exposure": p["film_exposure"], "view_exposure": p["view_exposure"], "look": p["look"],
                 "wb": p["wb"], "wb_temp": p["wb_temp"]})
    return info


def lit_windows(frac):
    """Count lit windows with the same rule as the WL_ nodes (one Glass face = one window)."""
    lit = total = 0
    for o in bpy.data.objects:
        if o.type != "MESH" or o.data.library:
            continue
        names = [s.material.name if s.material else None for s in o.material_slots]
        if "Glass" not in names:
            continue
        gi = {i for i, n in enumerate(names) if n == "Glass"}
        wr = o.data.attributes.get("wrand")
        thr = frac * (ACT_BASE + ACT_GAIN * float(o.get("win_act", 0.0)))
        for p in o.data.polygons:
            if p.material_index not in gi:
                continue
            total += 1
            h = (wr.data[p.index].value * 13.0 + 0.37) % 1.0 if wr is not None else 1.0
            if h < thr:
                lit += 1
    return {"lit": lit, "total": total, "share": round(lit / total, 3) if total else 0.0}
