"""Checkpoint 3 renders: night, dusk and day lighting (Plan 2a, Task 4).

Run inside Blender 5.1 with galata_street.blend open (through the Blender MCP):
    p = r"<repo>/art/blender/scripts/render_cp3.py"
    ns = {"__file__": p}; exec(open(p, encoding="utf-8").read(), ns); ns["start"](["night", "dusk", "day"])

Long renders time out an MCP call, so start() queues the jobs on a
bpy.app.timers callback and returns at once; progress and timings are written
to art/renders/cp3/cp3_status.json (poll it). run_state() renders one state
synchronously (fine for short test renders).

Per state (lighting.apply(state) sets every look parameter first):
four 1600x900 stills from StillCam (N/E/W pitch +20, S toward the tower pitch
+10, 70 deg FOV, as Checkpoints 1-2) and a 4096x2048 equirect preview from
EyeCam, Cycles GPU (OptiX), OptiX denoise, transparent film, PNG RGBA
(tone-mapped, AgX) -> art/renders/cp3/cp3_<state>_<N|E|S_tower|W|equirect>.png.
Night also writes cp3_night_equirect.exr (scene-linear, float, RGBA).
"""
import json
import math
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
VIEWS = [("N", 0.0, 20.0), ("E", 90.0, 20.0), ("S_tower", 160.0, 10.0), ("W", 270.0, 20.0)]


def _load(name):
    path = os.path.join(HERE, name + ".py")
    ns = {"__name__": "galata_" + name, "__file__": path}
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
    return ns


LIGHTING = _load("lighting")


def _rot(az, pitch):
    return (math.radians(90 + pitch), 0.0, math.radians(-az))


def _gpu():
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for t in ("OPTIX", "CUDA"):
        prefs.compute_device_type = t
        prefs.get_devices()
        if any(d.type == t for d in prefs.devices):
            for d in prefs.devices:
                d.use = d.type == t
            return t
    return "NONE"


def out_dir():
    return os.path.normpath(os.path.join(os.path.dirname(bpy.data.filepath), "..", "renders", "cp3"))


def _render_settings(samples):
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "GPU"
    sc.cycles.samples = samples
    sc.cycles.use_adaptive_sampling = True
    sc.cycles.adaptive_threshold = 0.01
    sc.cycles.use_denoising = True
    sc.cycles.denoiser = "OPTIX"
    sc.render.film_transparent = True
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.render.image_settings.color_depth = "8"


def jobs_for(state, views=None, equirect=True, scale=100, prefix="cp3", folder=None):
    d = folder or out_dir()
    js = []
    for name, az, pitch in VIEWS:
        if views is None or name in views:
            js.append(dict(state=state, kind="still", name=name, az=az, pitch=pitch, scale=scale,
                           path=os.path.join(d, f"{prefix}_{state}_{name}.png")))
    if equirect:
        js.append(dict(state=state, kind="equirect", name="equirect", scale=scale,
                       path=os.path.join(d, f"{prefix}_{state}_equirect.png"), exr=(state == "night")))
    return js


def render_job(j, applied):
    sc = bpy.context.scene
    if applied.get("state") != j["state"]:
        applied.clear()
        applied.update(LIGHTING["apply"](j["state"]))
        _render_settings(sc.cycles.samples)
    sc.render.resolution_percentage = j["scale"]
    if j["kind"] == "still":
        st = bpy.data.objects["StillCam"]
        sc.camera = st
        st.rotation_euler = _rot(j["az"], j["pitch"])
        sc.render.resolution_x, sc.render.resolution_y = 1600, 900
    else:
        sc.camera = bpy.data.objects["EyeCam"]
        sc.render.resolution_x, sc.render.resolution_y = 4096, 2048
    os.makedirs(os.path.dirname(j["path"]), exist_ok=True)
    sc.render.filepath = j["path"]
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    out = {"file": os.path.basename(j["path"]), "s": round(time.time() - t0, 1), "samples": sc.cycles.samples}
    if j.get("exr"):
        im = sc.render.image_settings
        im.file_format = "OPEN_EXR"
        im.color_mode = "RGBA"
        im.color_depth = "32"
        im.exr_codec = "ZIP"
        exr = os.path.splitext(j["path"])[0] + ".exr"
        bpy.data.images["Render Result"].save_render(exr, scene=sc)
        im.file_format = "PNG"
        im.color_mode = "RGBA"
        im.color_depth = "8"
        out["exr"] = os.path.basename(exr)
    return out


def run_state(state, **kw):
    _gpu()
    applied = {}
    return [render_job(j, applied) for j in jobs_for(state, **kw)]


def start(states=("night", "dusk", "day"), status_path=None, **kw):
    _gpu()
    queue = [j for s in states for j in jobs_for(s, **kw)]
    status_path = status_path or os.path.join(out_dir(), "cp3_status.json")
    os.makedirs(os.path.dirname(status_path), exist_ok=True)
    st = {"done": [], "left": len(queue), "running": None, "error": None, "t0": time.time(), "apply": {}}
    applied = {}

    def dump():
        with open(status_path, "w") as f:
            json.dump(st, f, indent=1, default=str)

    def tick():
        if not queue:
            st["running"] = None
            st["finished"] = round(time.time() - st["t0"], 1)
            sc = bpy.context.scene
            sc.camera = bpy.data.objects["EyeCam"]
            bpy.data.objects["StillCam"].rotation_euler = _rot(160.0, 10.0)
            sc.render.resolution_percentage = 100
            dump()
            return None
        j = queue.pop(0)
        st["running"] = os.path.basename(j["path"])
        dump()
        try:
            r = render_job(j, applied)
            if applied.get("state") and applied["state"] not in st["apply"]:
                a = dict(applied)
                a.pop("setup", None)
                st["apply"][applied["state"]] = a
            st["done"].append(r)
        except Exception as e:      # keep the error visible in the status file
            st["error"] = f"{j['path']}: {e!r}"
            queue.clear()
        st["left"] = len(queue)
        dump()
        return 0.5

    dump()
    bpy.app.timers.register(tick, first_interval=0.5)
    return {"queued": st["left"], "status": status_path}
