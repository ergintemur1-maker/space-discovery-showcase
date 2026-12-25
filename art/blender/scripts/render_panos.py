"""Final 8K equirectangular panoramas (Plan 2a, Task 5). Render-only: never saves the .blend.

    blender.exe -b art/blender/galata_street.blend --python art/blender/scripts/render_panos.py -- --state night

Per state: lighting.apply(state) first, then explicit render settings
(Cycles, OptiX GPU, adaptive sampling, OptiX denoise (OpenImageDenoise on the CUDA fallback), 8192x4096,
transparent film),
EyeCam as a full-sphere equirect camera, Foreground collection excluded.
Output (game/Assets/Art/Panoramas):
    night -> galata_night.exr (RGBA half float, ZIP) + galata_night_alpha.png (8-bit mask, = EXR alpha)
    dusk  -> galata_dusk.png  (RGBA, premultiplied in linear light by tools/panorama_premultiply.py, 8-bit)
    day   -> galata_day.png   (same)
Orientation: column x of W -> az = (x+0.5)*360/W, az 0 (North) at the left edge, 180 in the centre,
increasing left to right; row y -> elevation 90 - (y+0.5)/H*180.
"""
import json
import math
import os
import sys
import time

import bpy

# This scripts folder; exec() without "__file__" in its namespace: the scripts/ folder next to the open .blend
# ($STAR_DISCOVERY_REPO below wins over both).
HERE = (os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals()
        else os.path.join(os.path.dirname(bpy.data.filepath), "scripts"))
REPO = (os.environ.get("STAR_DISCOVERY_REPO") or os.path.abspath(os.path.join(HERE, "..", "..", ".."))).replace("\\", "/")
SCRIPTS = REPO + "/art/blender/scripts"
OUT = REPO + "/game/Assets/Art/Panoramas"
W, H = 8192, 4096
SAMPLES = {"night": 512, "dusk": 384, "day": 256}


def _lighting():
    path = SCRIPTS + "/lighting.py"
    ns = {"__name__": "galata_lighting", "__file__": path}
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
    return ns


def _gpu():
    """Select OptiX (else CUDA) GPUs; returns the device type. A backend this build/driver lacks is skipped."""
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


def denoiser_for(gpu):
    """OptiX denoiser only on an OptiX device; on the CUDA fallback use OpenImageDenoise."""
    return "OPTIX" if gpu == "OPTIX" else "OPENIMAGEDENOISE"


def rel(path):
    """Repo-relative path with forward slashes, for the JSON logs (no machine paths in committed files)."""
    return os.path.relpath(path, REPO).replace("\\", "/")


def _check_state(state):
    if state not in SAMPLES:
        raise ValueError(f"state must be one of {sorted(SAMPLES)}, got {state!r}")


def _exclude_foreground():
    def walk(lc):
        for c in lc.children:
            if c.name == "Foreground":
                c.exclude = True
                return True
            if walk(c):
                return True
        return False
    if not walk(bpy.context.view_layer.layer_collection):
        raise RuntimeError("Foreground collection not found")


def _camera():
    sc = bpy.context.scene
    cam = bpy.data.objects["EyeCam"]
    cd = cam.data
    cd.type = "PANO"
    for owner in (cd, getattr(cd, "cycles", None)):
        if owner is not None and hasattr(owner, "panorama_type"):
            owner.panorama_type = "EQUIRECTANGULAR"
    cd.latitude_min, cd.latitude_max = -math.pi / 2, math.pi / 2
    cd.longitude_min, cd.longitude_max = -math.pi, math.pi
    types = [getattr(o, "panorama_type") for o in (cd, getattr(cd, "cycles", None))
             if o is not None and hasattr(o, "panorama_type")]
    if not types or any(t != "EQUIRECTANGULAR" for t in types):
        raise RuntimeError(f"EyeCam is not an equirect panorama camera: {types}")
    sc.camera = cam
    return {"loc": list(cam.location), "rot": [round(math.degrees(a), 3) for a in cam.rotation_euler]}


def render(state):
    _check_state(state)
    L = _lighting()
    info = L["apply"](state)                      # lighting FIRST, then explicit settings
    sc = bpy.context.scene
    gpu = _gpu()
    sc.render.engine = "CYCLES"
    sc.cycles.device = "GPU"
    sc.cycles.samples = SAMPLES[state]
    sc.cycles.use_adaptive_sampling = True
    sc.cycles.adaptive_threshold = 0.01
    sc.cycles.use_denoising = True
    sc.cycles.denoiser = denoiser_for(gpu)
    sc.render.film_transparent = True
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = W, H, 100
    cam = _camera()
    _exclude_foreground()
    im = sc.render.image_settings
    if state == "night":
        im.file_format, im.color_mode, im.color_depth, im.exr_codec = "OPEN_EXR", "RGBA", "16", "ZIP"
        path = f"{OUT}/galata_night.exr"
    else:
        im.file_format, im.color_mode, im.color_depth = "PNG", "RGBA", "16"
        im.compression = 15
        path = f"{OUT}/galata_{state}.png"
    os.makedirs(OUT, exist_ok=True)
    sc.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    res = {"state": state, "file": rel(path), "seconds": round(time.time() - t0, 1), "samples": sc.cycles.samples,
           "gpu": gpu, "cam": cam, "bytes": os.path.getsize(path),
           "apply": {k: v for k, v in info.items() if k != "setup"}}
    if state == "night":
        res["alpha"] = alpha_mask(path)
    else:
        res["premultiply"] = premultiply(path)
    return res


def _tool(name):
    """Import tools/<name>.py (numpy-only helpers shared with the command line)."""
    import importlib.util
    path = REPO + "/tools/" + name + ".py"
    spec = importlib.util.spec_from_file_location(name, path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def alpha_mask(exr):
    """Write galata_night_alpha.png (8-bit, one channel) from the EXR alpha; return stats.

    Task 8: the old version saved a new byte image with save_render and wrote an all-zero PNG. It now runs
    tools/panorama_alpha_from_exr.py (numpy-only EXR reader + PNG writer), the same code that rebuilt the mask.
    """
    out = OUT + "/galata_night_alpha.png"
    stats = _tool("panorama_alpha_from_exr").alpha_png_from_exr(exr, out)
    stats["mask_file"] = rel(out)
    if stats["frac_alpha0"] < 0.05 or stats["frac_alpha0"] > 0.95:
        raise RuntimeError(f"alpha mask looks wrong: {stats}")
    stats["expected"] = {name: {"expected_col": round(az / 360.0 * W - 0.5, 1), "expected_frac": round(az / 360.0, 4)}
                         for name, az in (("tower", 160.0), ("near_lamp", 324.2))}
    return stats


def premultiply(png):
    """Dusk/day: Cycles writes straight alpha; the Panorama shader wants premultiplied (one path with night).
    Pillow is not in Blender's Python, so the tool runs in the system Python (python -I on PATH)."""
    import subprocess
    tmp = png[:-4] + "_straight.png"
    os.replace(png, tmp)
    try:
        r = subprocess.run(["python", "-I", REPO + "/tools/panorama_premultiply.py", tmp, png],
                           capture_output=True, text=True, check=True)
    except (OSError, subprocess.CalledProcessError) as e:   # python missing (FileNotFoundError) or the tool failed
        os.replace(tmp, png)                                  # put the straight render back under its own name
        err = getattr(e, "stderr", None) or str(e)
        raise RuntimeError("premultiply failed, straight PNG restored at " + png + ": " + err) from e
    os.remove(tmp)
    return r.stdout.strip().replace(png, rel(png))


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--state" not in argv or argv.index("--state") + 1 >= len(argv):
        raise SystemExit("usage: ... render_panos.py -- --state night|dusk|day")
    state = argv[argv.index("--state") + 1]
    _check_state(state)
    r = render(state)
    os.makedirs(REPO + "/art/renders/panos", exist_ok=True)
    with open(f"{REPO}/art/renders/panos/render_{state}.json", "w", newline="\n") as f:
        json.dump(r, f, indent=1, default=str)
    print("PANO_DONE", json.dumps(r, default=str))
