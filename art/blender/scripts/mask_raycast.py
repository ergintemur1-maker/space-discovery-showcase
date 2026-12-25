"""Horizon mask from the eye (Plan 2a; created in Task 2, rerun in Task 6).

Run inside Blender 5.1 with galata_street.blend open (through the Blender MCP):
    ns = {}; exec(open(r"<repo>/art/blender/scripts/mask_raycast.py").read(), ns); result = ns["run"]()
    result = ns["run"](step=0.1)        # 3600 samples -> art/blender/out/galata_mask_0p1.json

For azimuth 0..359 (step 1, or i * step for i < 360 / step; 0 = +Y North, 90 = +X East) finds the highest elevation
(0..90 deg, 0.02 deg resolution) at which a ray from the eye (0, 0, 1.70)
hits any mesh in collections Pano or Foreground. Objects with custom
property thin=True are skipped (the ray continues through them).
Writes art/blender/out/galata_mask.json (360 numbers, 3 decimals; step 0.1: galata_mask_0p1.json,
3600 numbers, sample i at az = i * 0.1) and lists lamps (collection Lights, lamp=True) within 15 m of the eye.
Pano and Foreground must be enabled in the view layer (ray_cast only sees what the depsgraph evaluates):
render_scope / render_panos exclude Foreground in memory, so revert the .blend after them before a mask run.
"""
import bpy
import json
import math
import os
from mathutils import Vector

EYE = Vector((0.0, 0.0, 1.70))
COLLS = ("Pano", "Foreground")
COARSE = 0.5      # deg, top-down scan
FINE = 0.02       # deg, final resolution
MAX_DIST = 5000.0
LAMP_RADIUS = 15.0


def _find_lc(lc, name):
    for c in lc.children:
        if c.name == name:
            return c
        r = _find_lc(c, name)
        if r is not None:
            return r
    return None


def _assert_enabled():
    """ray_cast sees only what the view layer evaluates: Pano and Foreground must be in it and visible."""
    root = bpy.context.view_layer.layer_collection
    bad = []
    for cn in COLLS:
        lc = _find_lc(root, cn)
        if lc is None or lc.exclude or lc.hide_viewport or lc.collection.hide_viewport:
            bad.append(cn)
    if bad:
        raise RuntimeError(f"collections not enabled in the view layer: {bad} (revert the .blend?)")


def _allowed():
    names = set()
    for cn in COLLS:
        c = bpy.data.collections.get(cn)
        if c is None:
            raise RuntimeError(f"missing collection {cn}")
        for o in c.all_objects:
            if o.type == "MESH" and not o.get("thin", False):
                names.add(o.name)
    return names


def _blocked(scene, dg, direction, allowed):
    origin = EYE.copy()
    left = MAX_DIST
    for _ in range(64):
        hit, loc, _n, _i, ob, _m = scene.ray_cast(dg, origin, direction, distance=left)
        if not hit:
            return False
        name = ob.original.name if ob is not None and ob.original is not None else None
        if name in allowed:
            return True
        step = (loc - origin).length + 1e-3
        left -= step
        if left <= 0:
            return False
        origin = loc + direction * 1e-3
    return False


def _dir(az, el):
    a, e = math.radians(az), math.radians(el)
    return Vector((math.sin(a) * math.cos(e), math.cos(a) * math.cos(e), math.sin(e)))


def mask_at(scene, dg, az, allowed):
    el = 90.0
    while el >= 0.0 and not _blocked(scene, dg, _dir(az, el), allowed):
        el -= COARSE
    if el < 0.0:
        return 0.0
    lo, hi = el, min(90.0, el + COARSE)        # lo blocked, hi free (or 90)
    if lo >= 90.0:
        return 90.0
    while hi - lo > FINE:
        mid = (lo + hi) / 2
        if _blocked(scene, dg, _dir(az, mid), allowed):
            lo = mid
        else:
            hi = mid
    return lo


def near_lamps():
    out = []
    c = bpy.data.collections.get("Lights")
    for o in (c.all_objects if c else []):
        if not o.get("lamp", False):
            continue
        p = o.matrix_world.translation
        d = math.hypot(p.x - EYE.x, p.y - EYE.y)
        if d <= LAMP_RADIUS:
            az = math.degrees(math.atan2(p.x - EYE.x, p.y - EYE.y)) % 360.0
            out.append({"name": o.name, "az": round(az, 1), "dist": round(d, 2), "z": round(p.z, 2)})
    return sorted(out, key=lambda r: r["az"])


def run(out_path=None, step=1.0):
    n = int(round(360.0 / step))
    if n < 360 or abs(n * step - 360.0) > 1e-9:
        raise ValueError("step must divide 360 and be <= 1 deg")
    _assert_enabled()
    scene = bpy.context.scene
    dg = bpy.context.evaluated_depsgraph_get()
    allowed = _allowed()
    mask = [round(mask_at(scene, dg, i * step, allowed), 3) for i in range(n)]
    if out_path is None:
        base = os.path.dirname(bpy.data.filepath)
        if not base:
            raise RuntimeError("save the .blend first (output goes next to it under out/)")
        name = "galata_mask.json" if n == 360 else "galata_mask_" + f"{step:g}".replace(".", "p") + ".json"
        out_path = os.path.join(base, "out", name)
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "w", newline="\n") as f:
        json.dump(mask, f)
        f.write("\n")
    sectors = []
    per = n // 360
    for s in range(0, 360, 30):
        seg = mask[s * per:(s + 30) * per]
        sectors.append({"az": f"{s}-{s + 29}", "min": min(seg), "max": max(seg)})
    lamps = near_lamps()
    if n == 360:
        print("MASK", json.dumps(mask))
    for r in sectors:
        print(f"  az {r['az']:>7}: min {r['min']:6.2f}  max {r['max']:6.2f}")
    print("LAMPS within 15 m:", lamps)
    return {"out": out_path, "n": n, "step": step, "sectors": sectors, "lamps": lamps,
            "mask": mask if n == 360 else None}


if __name__ == "__main__":
    run()
