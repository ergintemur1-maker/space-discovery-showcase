"""Galata foreground -> Unity (Plan 2a, Task 8). Never saves the .blend.

    blender.exe -b art/blender/galata_street.blend --python art/blender/scripts/export_foreground.py

or through the Blender MCP, one step per call (each step keeps its result in TMP as .npy):
    ns = {"__file__": p, "__name__": "fg"}; exec(open(p, encoding="utf-8").read(), ns)
    ns["prepare"](); ns["bake"]("Cobbles"); ns["bake"]("Bench"); ...; ns["export"](); ns["cleanup"]()

What it makes (game/Assets/Art/Galata/Foreground):
  galata_foreground.glb   bench, notebook, Lamp_Near head + pole, cobble disc (r 4 m). glTF +Y up. One UV set
                          (BakeUV, a fresh non-overlapping unwrap); per object a baked PBR set: base colour,
                          metallic/roughness (G/B), tangent normal map, and the NIGHT radiance as the emissive
                          texture (KHR_materials_emissive_strength carries its scale).
  galata_foreground.json  Lamp_Near (position, colour, Cycles power, IES table, fitted Unity intensity), emission
                          scales, bake settings and the seam check against the night panorama.

Light bake (the "Blender bake" choice, Task 8): night state (lighting.apply("night")), Cycles COMBINED bake seen
from the eye (view_from ACTIVE_CAMERA = EyeCam at (0, 0, 1.70), the panorama camera), every light on EXCEPT
Lamp_Near, Lamp_Near's glass dark. The bake is exactly the night radiance Cycles put into the panorama for those
lights, glossy reflections of the far lamps on the cobbles included (a diffuse-only bake left the disc at 0.33-0.9 of
the panorama toward each lamp). Bakes include Cycles film exposure (checked: EMIT and DIFFUSE scale with it), so
the EMIT albedo/metal are divided by it and the radiance is kept as is.
Lamp_Near is the real URP light in Unity (moving shadows, off by day); its Unity intensity is fitted from two DIFFUSE
light bakes of the disc, Lamp_Near on and off: (on - off) = I0 * IES(theta) * cos / d^2 (URP's diffuse has no 1/pi).
The cobble disc's colour/normal/roughness is baked FROM the Pano "Ground" plane (selected to active), so its
pattern matches the panorama's ground at the r = 4 m seam texel for texel.
"""
import json
import math
import os
import struct
import tempfile
import time
import zlib

import bpy
import numpy as np

# This scripts folder; exec() without "__file__" in its namespace: the scripts/ folder next to the open .blend
# ($STAR_DISCOVERY_REPO below wins over both).
HERE = (os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals()
        else os.path.join(os.path.dirname(bpy.data.filepath), "scripts"))
REPO = os.environ.get("STAR_DISCOVERY_REPO") or os.path.abspath(os.path.join(HERE, "..", "..", ".."))
OUT = os.path.join(REPO, "game", "Assets", "Art", "Galata", "Foreground")
TMP = os.path.join(tempfile.gettempdir(), "galata_foreground_bake")
GLB = "galata_foreground.glb"
EYE = (0.0, 0.0, 1.70)

# object -> export name, texture size (all maps), source for colour/normal/roughness (selected to active)
OBJECTS = {
    "Cobbles": dict(name="FG_Cobbles", res=4096, source="Ground"),
    "Bench": dict(name="FG_Bench", res=2048, source=None),
    "Notebook": dict(name="FG_Notebook", res=512, source=None),
    "Lamp_Near_Head": dict(name="FG_LampNear", res=1024, source=None),
}
LAMP = "Lamp_Near"
GLASS = "LampGlass"
RAD_SAMPLES = 512        # COMBINED night radiance (emission)
FIT_RES, FIT_SAMPLES = 512, 256   # Cobbles: DIFFUSE light, Lamp_Near on/off (intensity fit)
CHECK_RES = 1024         # Cobbles: COMBINED with Lamp_Near on (seam check against the panorama)
GLOSS_RES = 2048         # Cobbles: Lamp_Near's glossy sheen seen from the eye (baked; URP adds only its diffuse)
LAMP_GLOSS = ("Cobbles",)
MAT_SAMPLES = 8
MARGIN = 8
UV = "BakeUV"


# ---------------------------------------------------------------- small helpers
def _lighting():
    path = os.path.join(HERE, "lighting.py")
    ns = {"__name__": "galata_lighting", "__file__": path}
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
    return ns


def _gpu():
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for t in ("OPTIX", "CUDA"):
        prefs.compute_device_type = t
        prefs.get_devices()
        if any(d.type == t for d in prefs.devices):
            for d in prefs.devices:
                d.use = d.type == t
            return t
    raise RuntimeError("no GPU device")


def write_png(path, a8):
    """8-bit PNG (gray, RGB or RGBA; rows top-down), filter 0, zlib 6."""
    h, w = a8.shape[:2]
    ch = 1 if a8.ndim == 2 else a8.shape[2]
    ctype = {1: 0, 3: 2, 4: 6}[ch]
    raw = np.empty((h, w * ch + 1), np.uint8)
    raw[:, 0] = 0
    raw[:, 1:] = a8.reshape(h, w * ch)

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    with open(path, "wb") as f:
        f.write(bytes([137, 80, 78, 71, 13, 10, 26, 10]) + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, ctype, 0, 0, 0))
                + chunk(b"IDAT", zlib.compress(raw.tobytes(), 6)) + chunk(b"IEND", b""))


def lin_to_srgb(c):
    c = np.clip(c, 0.0, 1.0)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.maximum(c, 0.0031308), 1 / 2.4) - 0.055)


def to8(x):
    return np.round(np.clip(x, 0.0, 1.0) * 255.0).astype(np.uint8)


def _npy(obj, kind):
    return os.path.join(TMP, f"{obj}_{kind}.npy")


def _select(objs, active):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active


def _image(name, res, float_buffer=True):
    old = bpy.data.images.get(name)
    if old is not None:
        bpy.data.images.remove(old)
    img = bpy.data.images.new(name, res, res, alpha=True, float_buffer=float_buffer, is_data=True)
    img.colorspace_settings.name = "Non-Color"
    return img


def _pixels(img):
    w, h = img.size
    a = np.empty(w * h * 4, np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(h, w, 4)[::-1].copy()          # top-down


def _target_nodes(obj, img):
    """Active image node in every material of obj (the bake target). Returns (material, node) to remove later."""
    added = []
    for s in obj.material_slots:
        m = s.material
        if m is None or any(m is a for a, _ in added):
            continue
        n = m.node_tree.nodes.new("ShaderNodeTexImage")
        n.name = "FG_BAKE_TARGET"
        n.image = img
        m.node_tree.nodes.active = n
        added.append((m, n))
    return added


def _remove_nodes(added):
    for m, n in added:
        m.node_tree.nodes.remove(n)


def _output(m):
    for n in m.node_tree.nodes:
        if n.bl_idname == "ShaderNodeOutputMaterial" and n.is_active_output:
            return n
    return next(n for n in m.node_tree.nodes if n.bl_idname == "ShaderNodeOutputMaterial")


def _bsdf(m):
    return next((n for n in m.node_tree.nodes if n.bl_idname == "ShaderNodeBsdfPrincipled"), None)


def _emit_trick(mats, socket):
    """Route Principled input `socket` (its link or value) to an Emission shader on the output. Returns undo info."""
    undo = []
    for m in mats:
        nt = m.node_tree
        out = _output(m)
        surf = out.inputs["Surface"]
        prev = surf.links[0].from_socket if surf.links else None
        em = nt.nodes.new("ShaderNodeEmission")
        em.name = "FG_BAKE_EMIT"
        em.inputs["Strength"].default_value = 1.0
        b = _bsdf(m)
        src = b.inputs[socket] if b is not None else None
        if src is not None and src.is_linked:
            nt.links.new(src.links[0].from_socket, em.inputs["Color"])
        elif src is not None:
            v = src.default_value
            em.inputs["Color"].default_value = (v[0], v[1], v[2], 1.0) if hasattr(v, "__len__") else (v, v, v, 1.0)
        else:
            em.inputs["Color"].default_value = (0, 0, 0, 1)
        nt.links.new(em.outputs["Emission"], surf)
        undo.append((m, em, prev))
    return undo


def _emit_undo(undo):
    for m, em, prev in undo:
        nt = m.node_tree
        nt.nodes.remove(em)
        if prev is not None:
            nt.links.new(prev, _output(m).inputs["Surface"])


def _bake(kind, obj, res, samples, source=None, pass_filter=None, from_camera=False):
    sc = bpy.context.scene
    sc.cycles.samples = samples
    sc.cycles.use_adaptive_sampling = False
    sc.cycles.use_denoising = False
    img = _image(f"FG_{obj.name}_{kind}", res)
    added = _target_nodes(obj, img)
    try:
        b = sc.render.bake
        b.margin, b.margin_type = MARGIN, "EXTEND"
        b.view_from = "ACTIVE_CAMERA" if from_camera else "ABOVE_SURFACE"
        kw = dict(type=kind, margin=MARGIN, margin_type="EXTEND", uv_layer=UV, target="IMAGE_TEXTURES", use_clear=True)
        if kind == "NORMAL":
            kw.update(normal_space="TANGENT", normal_r="POS_X", normal_g="POS_Y", normal_b="POS_Z")
        if pass_filter:
            kw["pass_filter"] = pass_filter
        if source is not None:
            _select([source, obj], obj)
            kw.update(use_selected_to_active=True, cage_extrusion=0.05, max_ray_distance=0.2)
        else:
            _select([obj], obj)
            kw.update(use_selected_to_active=False)
        bpy.ops.object.bake(**kw)
        px = _pixels(img)
    finally:
        _remove_nodes(added)
        bpy.data.images.remove(img)
    return px


# ---------------------------------------------------------------- steps
def prepare():
    """Night lighting, GPU, BakeUV on every foreground object. Returns a summary."""
    os.makedirs(TMP, exist_ok=True)
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    info = _lighting()["apply"]("night")
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "GPU"
    gpu = _gpu()
    # every collection the panorama sees, plus Foreground (shadows between foreground objects)
    def walk(lc):
        for c in lc.children:
            if c.name in ("Pano", "Props", "Foreground", "Lights"):
                c.exclude = False
            walk(c)
    walk(bpy.context.view_layer.layer_collection)
    out = {"gpu": gpu, "lamps_on": info.get("lamps_on"), "film_exposure": sc.cycles.film_exposure, "uv": {}}
    for name in OBJECTS:
        o = bpy.data.objects[name]
        me = o.data
        render_uv = next((u.name for u in me.uv_layers if u.active_render), None)
        if UV in me.uv_layers:
            me.uv_layers.remove(me.uv_layers[UV])
        uv = me.uv_layers.new(name=UV, do_init=False)
        me.uv_layers.active = uv
        if render_uv:
            me.uv_layers[render_uv].active_render = True   # materials keep sampling their own UVs
        if name == "Cobbles":
            # top projection of the 8 m disc (world = object xy; the object sits at z 0.012, no rotation)
            r = 4.0
            co = np.empty(len(me.vertices) * 3, np.float32)
            me.vertices.foreach_get("co", co)
            co = co.reshape(-1, 3)
            li = np.empty(len(me.loops), np.int32)
            me.loops.foreach_get("vertex_index", li)
            xy = (co[li, :2] + r) / (2 * r)
            uv.data.foreach_set("uv", xy.ravel())
        else:
            _select([o], o)
            bpy.ops.object.mode_set(mode="EDIT")
            bpy.ops.mesh.select_all(action="SELECT")
            bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.02, area_weight=0.0,
                                     correct_aspect=True, scale_to_bounds=True)
            bpy.ops.object.mode_set(mode="OBJECT")
        out["uv"][name] = len(uv.data)
    return out


def bake(name):
    """All bakes for one object -> TMP/<name>_<kind>.npy (top-down float RGBA)."""
    cfg = OBJECTS[name]
    o = bpy.data.objects[name]
    src = bpy.data.objects[cfg["source"]] if cfg["source"] else None
    head = bpy.data.objects["Lamp_Near_Head"]
    lamp = bpy.data.objects[LAMP]
    t0 = time.time()
    mats = {s.material for s in o.material_slots if s.material}
    if src is not None:
        mats |= {s.material for s in src.material_slots if s.material}
    res = cfg["res"]
    for kind, socket in (("albedo", "Base Color"), ("metal", "Metallic")):
        undo = _emit_trick(mats, socket)
        try:
            np.save(_npy(name, kind), _bake("EMIT", o, res, MAT_SAMPLES, src))
        finally:
            _emit_undo(undo)
    np.save(_npy(name, "rough"), _bake("ROUGHNESS", o, res, MAT_SAMPLES, src))
    np.save(_npy(name, "normal"), _bake("NORMAL", o, res, MAT_SAMPLES, src))
    lit0, hid0 = head.get("lit", 0.0), lamp.hide_render
    cam0 = bpy.context.scene.camera
    try:
        bpy.context.scene.camera = bpy.data.objects["EyeCam"]
        head["lit"] = 0.0
        head.update_tag()
        lamp.hide_render = True
        np.save(_npy(name, "rad"), _bake("COMBINED", o, res, RAD_SAMPLES, from_camera=True))
        if name == "Cobbles":
            np.save(_npy(name, "light"), _bake("DIFFUSE", o, FIT_RES, FIT_SAMPLES, None, {"DIRECT", "INDIRECT"}))
            lamp.hide_render = False
            np.save(_npy(name, "light_on"), _bake("DIFFUSE", o, FIT_RES, FIT_SAMPLES, None, {"DIRECT", "INDIRECT"}))
            np.save(_npy(name, "rad_on"), _bake("COMBINED", o, CHECK_RES, RAD_SAMPLES, from_camera=True))
    finally:
        bpy.context.scene.camera = cam0
        head["lit"] = lit0
        head.update_tag()
        lamp.hide_render = hid0
    if name in LAMP_GLOSS:
        bake_lamp_gloss(name)
    return {"object": name, "seconds": round(time.time() - t0, 1)}


def bake_lamp_gloss(name):
    """GLOSSY (direct + indirect + colour) from the eye, with and without Lamp_Near: their difference is the lamp's
    view-dependent sheen on the wet-looking cobbles toward the lamp, which URP's GGX on a rough material does not
    reproduce. It goes into the emission; the cobble material has specular highlights off in Unity, so the URP
    lamp adds its diffuse light only (no double sheen)."""
    o = bpy.data.objects[name]
    head = bpy.data.objects["Lamp_Near_Head"]
    lamp = bpy.data.objects[LAMP]
    lit0, hid0 = head.get("lit", 0.0), lamp.hide_render
    cam0 = bpy.context.scene.camera
    pf = {"DIRECT", "INDIRECT", "COLOR"}
    try:
        bpy.context.scene.camera = bpy.data.objects["EyeCam"]
        head["lit"] = 0.0
        head.update_tag()
        lamp.hide_render = True
        np.save(_npy(name, "gloss_off"), _bake("GLOSSY", o, GLOSS_RES, RAD_SAMPLES, None, pf, from_camera=True))
        lamp.hide_render = False
        np.save(_npy(name, "gloss_on"), _bake("GLOSSY", o, GLOSS_RES, RAD_SAMPLES, None, pf, from_camera=True))
    finally:
        bpy.context.scene.camera = cam0
        head["lit"] = lit0
        head.update_tag()
        lamp.hide_render = hid0
    return {"object": name, "gloss": True}


def _up2(a, res):
    """Bilinear-ish upsample (repeat then 3x3 box) of a smooth (h, w, c) map to res x res."""
    f = res // a.shape[0]
    if f <= 1:
        return a
    u = np.repeat(np.repeat(a, f, axis=0), f, axis=1)
    k = f
    c = np.cumsum(np.cumsum(np.pad(u, ((k, k), (k, k), (0, 0)), mode="edge"), axis=0), axis=1)
    box = (c[2 * k:, 2 * k:] - c[:-2 * k, 2 * k:] - c[2 * k:, :-2 * k] + c[:-2 * k, :-2 * k]) / (2 * k) ** 2
    return box[:res, :res].astype(np.float32)


def _fit_lamp():
    """Unity intensity for Lamp_Near: light_on - light_off (DIFFUSE light, film included) = I0 * IES(theta) * cos / d^2.
    Robust: 16x16 block means (the bump shading averages out), inside r 3.5 m, the bench's shadow left out."""
    lamp = bpy.data.objects[LAMP]
    L = _lighting()
    d = (np.load(_npy("Cobbles", "light_on"))[..., :3] - np.load(_npy("Cobbles", "light"))[..., :3]).mean(axis=2)
    B = 16
    m = d.shape[0] // B
    d = d.reshape(m, B, m, B).mean(axis=(1, 3))
    c = (np.arange(m) + 0.5) / m * 8.0 - 4.0
    X, Y = np.meshgrid(c, -c)                              # rows top-down -> y decreasing
    inside = X ** 2 + Y ** 2 < 3.5 ** 2
    lx, ly, lz = lamp.location
    dz = lz - 0.012
    dist2 = (X - lx) ** 2 + (Y - ly) ** 2 + dz * dz
    cos = dz / np.sqrt(dist2)
    theta = np.degrees(np.arccos(cos))                     # from straight down
    ies = np.interp(theta, L["IES_ANGLES"], L["IES_CD"])
    r_ies, r_pt = d / (ies * cos / dist2), d / (cos / dist2)
    lit = inside & (r_ies > 0.6 * np.median(r_ies[inside]))
    v, w = r_ies[lit], r_pt[lit]
    return {"I0": float(np.median(v)), "cv_with_ies": float(v.std() / v.mean()), "cv_plain_point": float(w.std() / w.mean()),
            "theta_range_deg": [float(theta[inside].min()), float(theta[inside].max())],
            "ies_angles": L["IES_ANGLES"], "ies_cd": L["IES_CD"],
            "note": "Unity: radiance / albedo = I0 * IES(theta) * cos / d^2 (theta from straight down), film exposure included"}


def _seam_check(film):
    """Mean radiance of the panorama ground just outside the disc vs the baked cobbles just inside (Lamp_Near on)."""
    import importlib.util
    spec = importlib.util.spec_from_file_location("pexr", os.path.join(REPO, "tools", "panorama_alpha_from_exr.py"))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    ch, W, H = mod.read_exr(os.path.join(REPO, "game", "Assets", "Art", "Panoramas", "galata_night.exr"))
    pano = np.stack([ch["R"], ch["G"], ch["B"]], axis=-1)
    rad = np.load(_npy("Cobbles", "rad_on"))[..., :3]     # COMBINED from the eye, Lamp_Near on: the panorama's ground
    n = rad.shape[0]
    rows = []
    for az in range(0, 360, 10):
        a = math.radians(az)
        p_out, p_in = [], []
        for k in range(40):
            daz = math.radians((k / 40.0 - 0.5) * 10.0)
            for rr, dst in ((4.15, p_out), (3.85, p_in)):
                x, y = rr * math.sin(a + daz), rr * math.cos(a + daz)
                if dst is p_out:
                    alt = -math.degrees(math.atan2(EYE[2], rr))
                    azd = math.degrees(a + daz) % 360.0
                    col = int(azd / 360.0 * W) % W
                    row = int((90.0 - alt) / 180.0 * H)
                    dst.append(pano[row, col])
                else:
                    i = int((4.0 - y) / 8.0 * n)
                    j = int((x + 4.0) / 8.0 * n)
                    dst.append(rad[i, j])
        po, pi = np.mean(p_out, axis=0), np.mean(p_in, axis=0)
        rows.append({"az": az, "pano_out": [round(float(v), 5) for v in po], "bake_in": [round(float(v), 5) for v in pi],
                     "ratio": round(float(pi.mean() / max(po.mean(), 1e-9)), 3)})
    ratios = [r["ratio"] for r in rows]
    return {"rows": rows, "ratio_median": float(np.median(ratios)), "ratio_min": float(min(ratios)), "ratio_max": float(max(ratios))}


def export():
    """PNG maps from the bakes, export copies with plain PBR materials, GLB + JSON. Returns the summary."""
    os.makedirs(OUT, exist_ok=True)
    sc = bpy.context.scene
    L = _lighting()
    film = float(sc.cycles.film_exposure)
    lamp = bpy.data.objects[LAMP]
    head = bpy.data.objects["Lamp_Near_Head"]
    coll = bpy.data.collections.get("FG_Export") or bpy.data.collections.new("FG_Export")
    if coll.name not in sc.collection.children:
        sc.collection.children.link(coll)
    summary = {"objects": {}, "film_exposure": film}
    made = []
    for name, cfg in OBJECTS.items():
        alb = np.load(_npy(name, "albedo"))[..., :3] / film   # EMIT bakes carry the film exposure
        res = alb.shape[0]
        metal = np.load(_npy(name, "metal"))[..., 0] / film
        rough = np.load(_npy(name, "rough"))[..., 0]
        nrm = np.load(_npy(name, "normal"))[..., :3]
        em = np.load(_npy(name, "rad"))[..., :3]          # night radiance from the eye, all lights but Lamp_Near
        if name in LAMP_GLOSS:                             # + Lamp_Near's glossy sheen (its diffuse is the URP light)
            g = np.load(_npy(name, "gloss_on"))[..., :3] - np.load(_npy(name, "gloss_off"))[..., :3]
            em = em + _up2(g, res)
        em = np.maximum(em, 0.0)
        S = float(max(np.percentile(em, 99.95), 1e-4))  # emission PNG scale (clips only fireflies)
        files = {}
        mr = np.stack([np.zeros(rough.shape, np.uint8), to8(rough), to8(metal)], axis=-1)  # glTF: G rough, B metal
        for kind, arr in (("albedo", to8(lin_to_srgb(alb))), ("emission", to8(lin_to_srgb(em / S))),
                          ("normal", to8(nrm)), ("mr", mr)):
            p = os.path.join(TMP, f"{cfg['name']}_{kind}.png")
            write_png(p, arr)
            files[kind] = p
        # export copy
        cp = bpy.data.objects.get(cfg["name"])
        if cp is not None:
            bpy.data.objects.remove(cp)
        cp = bpy.data.objects[name].copy()
        cp.data = bpy.data.objects[name].data.copy()
        cp.name = cfg["name"]
        for c in list(cp.users_collection):
            c.objects.unlink(cp)
        coll.objects.link(cp)
        for u in [u for u in cp.data.uv_layers if u.name != UV]:
            cp.data.uv_layers.remove(u)
        cp.data.uv_layers[UV].name = "UVMap"
        for k in list(cp.keys()):
            del cp[k]
        mat = _pbr_material("M_" + cfg["name"], files, S)
        glass = None
        for i, s in enumerate(cp.material_slots):
            if s.material is not None and s.material.name == GLASS:
                if glass is None:
                    glass = _glass_material(head)
                s.material = glass
            else:
                s.material = mat
        made.append(cp)
        summary["objects"][name] = {"export": cfg["name"], "res": res, "emission_scale": S, "lamp_gloss_baked": name in LAMP_GLOSS,
                                    "emission_mean": float(em.mean()), "location": list(cp.location),
                                    "rotation_euler": list(cp.rotation_euler), "polys": len(cp.data.polygons)}
    _select(made, made[0])
    path = os.path.join(OUT, GLB)
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True,
                              export_apply=False, export_texcoords=True, export_normals=True, export_tangents=False,
                              export_materials="EXPORT", export_image_format="AUTO", export_lights=False,
                              export_cameras=False, export_extras=False, export_animations=False)
    summary["glb"] = {"file": os.path.relpath(path, REPO).replace("\\", "/"), "bytes": os.path.getsize(path)}
    lc = list(lamp.data.color)
    summary["lamp"] = {
        "name": LAMP, "blender_location": list(lamp.location), "power_w": lamp.data.energy,
        "radius_m": lamp.data.shadow_soft_size, "temperature_k": L["lamp_temp"](lamp), "white_balance_k": L["WHITE_K"],
        "color_linear": lc, "eye": list(EYE),
        "az_deg": (math.degrees(math.atan2(lamp.location.x - EYE[0], lamp.location.y - EYE[1])) + 360.0) % 360.0,
        "dist_m": math.hypot(lamp.location.x - EYE[0], lamp.location.y - EYE[1]),
        "glass_emission": L["HEAD_EMIT"] * film * 1.1, "glass_color_linear": list(head.get("lcol", lc)),
        "on_states": ["night", "dusk"],
        "fit": _fit_lamp(),
    }
    summary["seam"] = _seam_check(film)
    summary["bake"] = {"method": "Cycles COMBINED from EyeCam (view_from ACTIVE_CAMERA), night, all lights but Lamp_Near",
                       "rad_samples": RAD_SAMPLES, "fit": [FIT_RES, FIT_SAMPLES], "check_res": CHECK_RES, "mat_samples": MAT_SAMPLES,
                       "margin_px": MARGIN, "blender": bpy.app.version_string}
    with open(os.path.join(OUT, "galata_foreground.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=1)
    return summary


def _img(path, colorspace):
    img = bpy.data.images.load(path, check_existing=False)
    img.colorspace_settings.name = colorspace
    return img


def _pbr_material(name, files, emission_scale):
    old = bpy.data.materials.get(name)
    if old is not None:
        bpy.data.materials.remove(old)
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    b = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(b.outputs[0], out.inputs["Surface"])
    t_alb = nt.nodes.new("ShaderNodeTexImage"); t_alb.image = _img(files["albedo"], "sRGB")
    nt.links.new(t_alb.outputs["Color"], b.inputs["Base Color"])
    t_mr = nt.nodes.new("ShaderNodeTexImage"); t_mr.image = _img(files["mr"], "Non-Color")
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(t_mr.outputs["Color"], sep.inputs["Color"])
    nt.links.new(sep.outputs["Green"], b.inputs["Roughness"])
    nt.links.new(sep.outputs["Blue"], b.inputs["Metallic"])
    t_n = nt.nodes.new("ShaderNodeTexImage"); t_n.image = _img(files["normal"], "Non-Color")
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(t_n.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], b.inputs["Normal"])
    t_e = nt.nodes.new("ShaderNodeTexImage"); t_e.image = _img(files["emission"], "sRGB")
    nt.links.new(t_e.outputs["Color"], b.inputs["Emission Color"])
    b.inputs["Emission Strength"].default_value = emission_scale
    return m


def _glass_material(head):
    name = "M_FG_LampGlass"
    old = bpy.data.materials.get(name)
    if old is not None:
        bpy.data.materials.remove(old)
    L = _lighting()
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.bl_idname == "ShaderNodeBsdfPrincipled")
    b.inputs["Base Color"].default_value = (0.62, 0.6, 0.55, 1.0)
    b.inputs["Roughness"].default_value = 0.35
    c = list(head.get("lcol", (1.0, 0.75, 0.44)))
    b.inputs["Emission Color"].default_value = (c[0], c[1], c[2], 1.0)
    b.inputs["Emission Strength"].default_value = L["HEAD_EMIT"] * bpy.context.scene.cycles.film_exposure * 1.1
    return m


def cleanup():
    """Remove the export copies, their materials/images and the BakeUV layers; the .blend is left as it was."""
    coll = bpy.data.collections.get("FG_Export")
    if coll is not None:
        for o in list(coll.objects):
            me = o.data
            bpy.data.objects.remove(o)
            if me is not None and me.users == 0:
                bpy.data.meshes.remove(me)
        bpy.data.collections.remove(coll)
    for m in [m for m in bpy.data.materials if m.name.startswith("M_FG_")]:
        bpy.data.materials.remove(m)
    for i in [i for i in bpy.data.images if i.filepath and TMP.replace("\\", "/").lower() in i.filepath.replace("\\", "/").lower()]:
        bpy.data.images.remove(i)
    for name in OBJECTS:
        me = bpy.data.objects[name].data
        if UV in me.uv_layers:
            me.uv_layers.remove(me.uv_layers[UV])
    for m in bpy.data.materials:
        if m.node_tree:
            for n in [n for n in m.node_tree.nodes if n.name.startswith("FG_BAKE")]:
                m.node_tree.nodes.remove(n)
    return {"is_dirty": bpy.data.is_dirty}


def main():
    t0 = time.time()
    log = {"prepare": prepare()}
    for name in OBJECTS:
        log[name] = bake(name)
    log["export"] = {k: v for k, v in export().items() if k != "seam"}
    log["cleanup"] = cleanup()
    log["seconds"] = round(time.time() - t0, 1)
    print("FG_DONE", json.dumps(log, default=str))


if __name__ == "__main__":
    main()
