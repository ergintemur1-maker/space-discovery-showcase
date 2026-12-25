"""Telescope-view extras for the Galata panorama (Plan 2a, Task 10). Render-only: never saves the .blend.

Run inside Blender 5.1 with galata_street.blend open (through the Blender MCP), one step per call:
    p = r"<repo>/art/blender/scripts/render_scope.py"
    ns = {"__file__": p, "__name__": "scope"}; exec(open(p, encoding="utf-8").read(), ns)
    ns["depth"]()                       # galata_depth.exr
    ns["inset"]("night"); ns["inset"]("dusk"); ns["inset"]("day")
    ns["restore"]()                     # revert the unmodified .blend (or put every setting back); never saves
or headless:  blender.exe -b art/blender/galata_street.blend --python art/blender/scripts/render_scope.py -- all

Same camera as the colour panoramas (render_panos.py): EyeCam at the eye, equirect, Foreground excluded, lighting
first (lighting.apply(state)), then explicit render settings.

1. depth() -> game/Assets/Art/Panoramas/galata_depth.exr, 4096 x 2048 equirect, same mapping as the colour
   panoramas (column x -> az = (x + 0.5) * 360 / W, North at the left edge; row y -> alt = 90 - (y + 0.5) * 180 / H).
   Cycles Z pass of the panoramic camera = distance from the eye (m); one sample, so no anti-aliasing mixes depths.
   RGB half float, ZIP:
     R = distance in metres, sky (no hit) = SKY_M (65504, the half-float maximum: "infinity").
     G = blur distance: the nearest distance whose defocus blur reaches this texel, i.e. min over neighbours n of
         d_n where the angular distance to n <= blur radius(d_n) (+ DILATE_MARGIN_TEX texels when this texel is
         sky, R = SKY_M: the bilinear roof/sky boundary; solid texels get no margin). The blur radius is
         0.5 * D_MAX_M / d (a telescope focused at infinity blurs an object at d by about D / d radians). The
         telescope shader reads G, so a sharp sky (or tower) pixel next to a near roof gets the roof's blur and the
         roof's soft edge spreads over it (a gather blur needs the foreground's circle at the background pixel).
     B = 0.
2. inset(state) -> galata_tower_<state> (night: .exr RGBA half + _alpha.png; dusk/day: premultiplied 8-bit .png),
   an equirect crop of the same camera (longitude/latitude range of EyeCam) over INSET (az 150..170, alt 8..28)
   at INSET_PX_PER_DEG = 204.8 px/deg -> 4096 x 4096. Crop uv is linear in (az, alt):
       u = (az - az0) / (az1 - az0), v = (alt - alt0) / (alt1 - alt0) (v = 0 bottom row in Unity).
   Lighting, samples, denoise and post (premultiply / alpha mask) exactly as render_panos.render(state).
"""
import json
import math
import os
import sys
import time

import bpy
import numpy as np

# This scripts folder; exec() without "__file__" in its namespace: the scripts/ folder next to the open .blend
# ($STAR_DISCOVERY_REPO below wins over both).
HERE = (os.path.dirname(os.path.abspath(__file__)) if "__file__" in globals()
        else os.path.join(os.path.dirname(bpy.data.filepath), "scripts"))
REPO = (os.environ.get("STAR_DISCOVERY_REPO") or os.path.abspath(os.path.join(HERE, "..", "..", ".."))).replace("\\", "/")
SCRIPTS = REPO + "/art/blender/scripts"
OUT = REPO + "/game/Assets/Art/Panoramas"
LOG = REPO + "/art/renders/panos"
TMP = REPO + "/art/blender/out/tmp_scope"

DEPTH_W, DEPTH_H = 4096, 2048
SKY_M = 65504.0                 # half-float max: no hit
D_MAX_M = 0.080                 # largest aperture in the game (scope_80): widest blur the dilation must cover
DILATE_MARGIN_TEX = 1.5         # extra reach in depth texels (bilinear depth between a roof and the sky)
DILATE_MAX_TEX = 8              # window half-size cap
INSET = {"az0": 150.0, "az1": 170.0, "alt0": 8.0, "alt1": 28.0}
INSET_PX_PER_DEG = 204.8         # -> 4096 x 4096: power of two, so Unity can BC6H/BC7-compress it (NPOT fell back to RGB24)

_found = {}


def _panos():
    """render_panos.py as a module (lighting, GPU, Foreground exclusion, premultiply, tools)."""
    path = SCRIPTS + "/render_panos.py"
    ns = {"__name__": "galata_render_panos", "__file__": path}
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
    return ns


def _foreground_lc():
    def walk(lc):
        for c in lc.children:
            if c.name == "Foreground":
                return c
            r = walk(c)
            if r is not None:
                return r
        return None
    return walk(bpy.context.view_layer.layer_collection)


def _remember():
    """Keep everything this script touches so restore() can put it back (first call only)."""
    if _found:
        return
    sc = bpy.context.scene
    cd = bpy.data.objects["EyeCam"].data
    im = sc.render.image_settings
    vl = bpy.context.view_layer
    fg = _foreground_lc()
    prefs = bpy.context.preferences.addons["cycles"].preferences
    _found.update({
        "was_clean": bool(bpy.data.filepath) and not bpy.data.is_dirty,
        "res": (sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage),
        "cam": (cd.longitude_min, cd.longitude_max, cd.latitude_min, cd.latitude_max),
        "scene_camera": sc.camera.name if sc.camera else None,
        "img": (im.media_type, im.file_format, im.color_mode, im.color_depth, im.exr_codec, im.compression),
        "filepath": sc.render.filepath, "use_pass_z": vl.use_pass_z,
        "engine": sc.render.engine, "device": sc.cycles.device, "film_transparent": sc.render.film_transparent,
        "samples": sc.cycles.samples, "adaptive": sc.cycles.use_adaptive_sampling,
        "adaptive_threshold": sc.cycles.adaptive_threshold,
        "denoise": sc.cycles.use_denoising, "denoiser": sc.cycles.denoiser, "filter": sc.cycles.filter_width,
        "fg_exclude": fg.exclude if fg is not None else None,
        "lighting_state": sc.get("lighting_state"),          # stamped by lighting.apply()
        "compute_device_type": prefs.compute_device_type,      # user preference, not in the .blend
    })


def restore(revert=True):
    """Put back what _remember() saw.

    revert=True and the .blend was saved and unmodified when this script first touched it: revert it from disk
    (exact: lighting state, world, lamps, render and output settings; nothing is saved). Otherwise restore the
    settings one by one: lighting state (lighting.apply of the stamped state, if one was stamped), engine, device,
    film, sampling, denoiser, camera range, resolution, output format and compression, Z pass, Foreground exclusion.
    The Cycles compute device preference is restored either way.
    """
    if not _found:
        return {"restored": False}
    found = dict(_found)
    _found.clear()
    prefs = bpy.context.preferences.addons["cycles"].preferences
    try:
        prefs.compute_device_type = found["compute_device_type"]
    except (TypeError, ValueError):
        pass
    if revert and found["was_clean"]:
        bpy.ops.wm.revert_mainfile()
        return {"restored": "reverted", "is_dirty": bpy.data.is_dirty}
    sc = bpy.context.scene
    lit = found["lighting_state"]
    if lit:
        _panos()["_lighting"]()["apply"](lit)          # lighting first: it sets film, view and samples itself
    cd = bpy.data.objects["EyeCam"].data
    im = sc.render.image_settings
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = found["res"]
    cd.longitude_min, cd.longitude_max, cd.latitude_min, cd.latitude_max = found["cam"]
    if found["scene_camera"]:
        sc.camera = bpy.data.objects[found["scene_camera"]]
    im.media_type = found["img"][0]
    im.file_format, im.color_mode, im.color_depth = found["img"][1:4]
    if im.file_format.startswith("OPEN_EXR"):
        im.exr_codec = found["img"][4]
    im.compression = found["img"][5]
    sc.render.filepath = found["filepath"]
    bpy.context.view_layer.use_pass_z = found["use_pass_z"]
    sc.render.engine = found["engine"]
    sc.cycles.device = found["device"]
    sc.render.film_transparent = found["film_transparent"]
    sc.cycles.samples = found["samples"]
    sc.cycles.use_adaptive_sampling = found["adaptive"]
    sc.cycles.adaptive_threshold = found["adaptive_threshold"]
    sc.cycles.use_denoising = found["denoise"]
    sc.cycles.denoiser = found["denoiser"]
    sc.cycles.filter_width = found["filter"]
    fg = _foreground_lc()
    if fg is not None and found["fg_exclude"] is not None:
        fg.exclude = found["fg_exclude"]
    return {"restored": "settings", "lighting_state": lit, "is_dirty": bpy.data.is_dirty}


def _setup(P, state, w, h, crop=None):
    _remember()
    info = P["_lighting"]()["apply"](state)          # lighting FIRST, then explicit settings
    sc = bpy.context.scene
    gpu = P["_gpu"]()
    sc.render.engine = "CYCLES"
    sc.cycles.device = "GPU"
    sc.render.film_transparent = True
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = w, h, 100
    cam = P["_camera"]()                              # full-sphere equirect EyeCam
    if crop is not None:
        cd = bpy.data.objects["EyeCam"].data
        # Equirect longitude = az - 180 deg (full range -pi..pi puts az 0 at the left edge, az 180 in the centre).
        cd.longitude_min = math.radians(crop["az0"] - 180.0)
        cd.longitude_max = math.radians(crop["az1"] - 180.0)
        cd.latitude_min = math.radians(crop["alt0"])
        cd.latitude_max = math.radians(crop["alt1"])
    P["_exclude_foreground"]()
    return info, gpu, cam


def _blur_radius_deg(d):
    return np.degrees(0.5 * D_MAX_M / np.maximum(d, 1e-3))


def dilate(d):
    """G channel: nearest distance whose blur circle (D_MAX_M) reaches each texel (see module doc)."""
    h, w = d.shape
    s = 360.0 / w                                     # deg per texel (same both ways: 2:1 equirect)
    alt = 90.0 - (np.arange(h) + 0.5) * 180.0 / h
    cos = np.cos(np.radians(alt))[:, None].astype(np.float32)
    reach = _blur_radius_deg(d).astype(np.float32)   # each source texel's own blur radius
    # The bilinear-depth margin only where the receiving texel is sky: a sky texel next to a roof must take the
    # roof's blur, but a solid texel (the tower base behind a near roof) keeps its own unless the blur reaches it.
    margin = np.where(d >= SKY_M, DILATE_MARGIN_TEX * s, 0.0).astype(np.float32)
    out = d.copy()
    k = DILATE_MAX_TEX
    for dy in range(-k, k + 1):
        rows = np.clip(np.arange(h) + dy, 0, h - 1)
        src_d_rows = d[rows]
        src_r_rows = reach[rows]
        for dx in range(-k, k + 1):
            if dx == 0 and dy == 0:
                continue
            sd = np.roll(src_d_rows, -dx, axis=1)    # value at (y + dy, x + dx), wrapping in azimuth
            sr = np.roll(src_r_rows, -dx, axis=1)
            dist = np.sqrt((dx * s * cos) ** 2 + (dy * s) ** 2)
            hit = (dist <= sr + margin) & (sd < out)
            out[hit] = sd[hit]
    return out


def _read_exr_channels(path):
    import OpenImageIO as oiio
    out, w, h = {}, 0, 0
    n_sub = oiio.ImageBuf(path).nsubimages          # Blender writes one part per pass
    for si in range(n_sub):
        buf = oiio.ImageBuf(path, si, 0)
        spec = buf.spec()
        px = buf.get_pixels(oiio.FLOAT).reshape(spec.height, spec.width, spec.nchannels)
        out.update({n: px[:, :, i] for i, n in enumerate(spec.channelnames)})
        w, h = spec.width, spec.height
    return out, w, h


def _write_exr_rgb_half(path, rgb):
    import OpenImageIO as oiio
    h, w, _ = rgb.shape
    spec = oiio.ImageSpec(w, h, 3, oiio.HALF)
    spec.channelnames = ("R", "G", "B")
    spec.attribute("compression", "zip")
    out = oiio.ImageOutput.create(path)
    if out is None or not out.open(path, spec):
        raise RuntimeError("cannot write " + path + ": " + oiio.geterror())
    ok = out.write_image(np.ascontiguousarray(rgb, dtype=np.float32))
    out.close()
    if not ok:
        raise RuntimeError("write failed: " + path)


def sample_dir(ch_r, az, alt):
    """Texel of an equirect array (rows top-down) at (az, alt) degrees, nearest."""
    h, w = ch_r.shape
    x = int(az / 360.0 * w) % w
    y = min(h - 1, max(0, int((90.0 - alt) / 180.0 * h)))
    return float(ch_r[y, x])


def depth():
    """Render the Z pass (1 sample) and write galata_depth.exr (R distance, G blur distance)."""
    P = _panos()
    info, gpu, cam = _setup(P, "night", DEPTH_W, DEPTH_H)
    sc = bpy.context.scene
    sc.cycles.samples = 1
    sc.cycles.use_adaptive_sampling = False
    sc.cycles.use_denoising = False
    bpy.context.view_layer.use_pass_z = True
    im = sc.render.image_settings
    im.media_type = "MULTI_LAYER_IMAGE"
    im.file_format = "OPEN_EXR_MULTILAYER"
    im.color_depth = "32"
    im.exr_codec = "ZIP"
    os.makedirs(TMP, exist_ok=True)
    raw = TMP + "/depth_raw.exr"
    sc.render.filepath = raw
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    t_render = time.time() - t0
    ch, w, h = _read_exr_channels(raw)
    zname = next(n for n in ch if n.endswith("Depth.Z") or n == "Z")
    d = ch[zname].astype(np.float32)
    d = np.where(np.isfinite(d) & (d < 1e6), d, SKY_M).astype(np.float32)
    d = np.minimum(d, SKY_M)
    t1 = time.time()
    g = dilate(d)
    t_dilate = time.time() - t1
    rgb = np.stack([d, g, np.zeros_like(d)], axis=2)
    path = OUT + "/galata_depth.exr"
    _write_exr_rgb_half(path, rgb)
    os.remove(raw)
    spots = {
        "tower_az160_alt18": sample_dir(d, 160.0, 18.0), "tower_az158_alt15": sample_dir(d, 158.0, 15.0),
        "roof_az250_alt27": sample_dir(d, 250.0, 27.0), "roof_az250_alt27_blur": sample_dir(g, 250.0, 27.0),
        "sky_az250_alt29_blur": sample_dir(g, 250.0, 29.0), "sky_az160_alt30": sample_dir(d, 160.0, 30.0),
    }
    res = {"file": P["rel"](path), "w": w, "h": h, "channel": zname, "render_s": round(t_render, 1),
           "dilate_s": round(t_dilate, 1), "gpu": gpu, "cam": cam, "bytes": os.path.getsize(path),
           "sky_frac": float((d >= SKY_M).mean()), "min_m": float(d.min()),
           "dilated_frac": float((g < d).mean()), "spots": spots,
           "params": {"D_MAX_M": D_MAX_M, "DILATE_MARGIN_TEX": DILATE_MARGIN_TEX, "DILATE_MAX_TEX": DILATE_MAX_TEX,
                      "SKY_M": SKY_M}}
    _log("depth", res)
    return res


def inset_size():
    return (int(round((INSET["az1"] - INSET["az0"]) * INSET_PX_PER_DEG)),
            int(round((INSET["alt1"] - INSET["alt0"]) * INSET_PX_PER_DEG)))


def inset(state, scale=1.0, samples=None, out_dir=None):
    """High-res tower crop for one lighting state (scale/samples/out_dir only for quick checks)."""
    P = _panos()
    w, h = inset_size()
    w, h = int(w * scale) // 4 * 4, int(h * scale) // 4 * 4
    info, gpu, cam = _setup(P, state, w, h, crop=INSET)
    sc = bpy.context.scene
    sc.cycles.samples = samples or P["SAMPLES"][state]
    sc.cycles.use_adaptive_sampling = True
    sc.cycles.adaptive_threshold = 0.01
    sc.cycles.use_denoising = True
    sc.cycles.denoiser = P["denoiser_for"](gpu)
    bpy.context.view_layer.use_pass_z = False
    im = sc.render.image_settings
    im.media_type = "IMAGE"
    out_dir = out_dir or OUT
    os.makedirs(out_dir, exist_ok=True)
    if state == "night":
        im.file_format, im.color_mode, im.color_depth, im.exr_codec = "OPEN_EXR", "RGBA", "16", "ZIP"
        path = f"{out_dir}/galata_tower_night.exr"
    else:
        im.file_format, im.color_mode, im.color_depth = "PNG", "RGBA", "16"
        im.compression = 15
        path = f"{out_dir}/galata_tower_{state}.png"
    sc.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    res = {"state": state, "file": P["rel"](path), "w": w, "h": h, "seconds": round(time.time() - t0, 1),
           "samples": sc.cycles.samples, "gpu": gpu, "inset": INSET, "px_per_deg": INSET_PX_PER_DEG * scale,
           "bytes": os.path.getsize(path), "apply": {k: v for k, v in info.items() if k != "setup"}}
    if state == "night":
        res["alpha"] = P["_tool"]("panorama_alpha_from_exr").alpha_png_from_exr(
            path, path[:-4] + "_alpha.png")
        res["alpha"]["mask_file"] = P["rel"](path[:-4] + "_alpha.png")
    else:
        res["premultiply"] = P["premultiply"](path)
    if out_dir == OUT:
        _log("tower_" + state, res)
    return res


def _log(name, res):
    os.makedirs(LOG, exist_ok=True)
    with open(f"{LOG}/render_{name}.json", "w", newline="\n") as f:
        json.dump(res, f, indent=1, default=str)


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    what = argv[0] if argv else "all"
    results = []
    if what in ("all", "depth"):
        results.append(depth())
    for st in ("night", "dusk", "day"):
        if what in ("all", st):
            results.append(inset(st))
    results.append(restore())
    print("SCOPE_DONE", json.dumps(results, default=str))
