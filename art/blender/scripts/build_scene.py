"""Build the detailed, textured Galata street (Plan 2a, Task 3).

Run inside Blender 5.1 (through the Blender MCP):
    p = r"<repo>/art/blender/scripts/build_scene.py"
    ns = {"__file__": p}; exec(open(p, encoding="utf-8").read(), ns); result = ns["run"](save=True)
Without "__file__" in ns the scripts folder is $STAR_DISCOVERY_REPO/art/blender/scripts or next to the open .blend.

blockout.py (approved massing) -> detail.py (facade and street detail)
-> materials.py (CC0 PBR materials from art/textures) -> save galata_street.blend.
"""
import os
import time

import bpy


def _scripts_dir():
    """This scripts folder: from __file__; exec() without "__file__" in its namespace falls back to
    $STAR_DISCOVERY_REPO/art/blender/scripts, then to scripts/ next to the open .blend."""
    if "__file__" in globals():
        return os.path.dirname(os.path.abspath(__file__))
    repo = os.environ.get("STAR_DISCOVERY_REPO")
    if repo:
        return os.path.join(repo, "art", "blender", "scripts")
    if bpy.data.filepath:
        return os.path.join(os.path.dirname(bpy.data.filepath), "scripts")
    raise RuntimeError('pass {"__file__": <path>} to exec() or set STAR_DISCOVERY_REPO')


HERE = _scripts_dir()


def _load(name, scripts):
    ns = {"__name__": "galata_" + name, "__file__": os.path.join(scripts, name + ".py")}
    path = os.path.join(scripts, name + ".py")
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
    return ns


def run(save=True, scripts=None, materials=True):
    scripts = scripts or HERE
    t0 = time.time()
    nb = _load("blockout", scripts)
    nd = _load("detail", scripts)
    det = nd["Detailer"](nb)
    nb["DETAIL"] = det
    res = nb["build"]()
    res["detail"] = det.stats
    npr = _load("props", scripts)
    res["props"] = npr["place"](bpy.data.collections["Pano"], bpy.data.collections["Lights"], nb, scripts)
    res["t_build_s"] = round(time.time() - t0, 1)
    if materials:
        nm = _load("materials", scripts)
        res["materials"] = nm["apply"](os.path.normpath(os.path.join(scripts, "..", "..", "textures")))
    res["polys"] = sum(len(o.data.polygons) for o in bpy.data.objects if o.type == "MESH")
    if save:
        blend = os.path.normpath(os.path.join(scripts, "..", "galata_street.blend"))
        bpy.ops.wm.save_as_mainfile(filepath=blend, relative_remap=True)
        res["saved"] = blend
    res["t_total_s"] = round(time.time() - t0, 1)
    return res
