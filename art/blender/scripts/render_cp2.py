"""Checkpoint 2 renders: facades and materials in neutral daylight (Plan 2a, Task 3).

Run inside Blender 5.1 with galata_street.blend open:
    ns = {}; exec(open(r"<repo>/art/blender/scripts/render_cp2.py").read(), ns); result = ns["run"]()

Same views as Checkpoint 1: four 1600x900 perspective stills (70 deg FOV)
from the eye (S toward the tower pitch +10; N/E/W pitch +20) plus a
4096x2048 equirectangular preview (left edge az 0, az grows to the right,
centre az 180). Cycles GPU (OptiX), OptiX denoise, transparent sky,
PNG RGBA -> art/renders/cp2/.
"""
import bpy
import math
import os
import time

STILLS = [("cp2_N", 0.0, 20.0), ("cp2_E", 90.0, 20.0), ("cp2_S_tower", 160.0, 10.0), ("cp2_W", 270.0, 20.0)]
SAMPLES = 128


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


def daylight(temp=6900, look="AgX - Medium High Contrast", sun=3.8, sky=0.42, exposure=-0.6,
             sky_sat=0.5, fill_warm=(1.0, 0.9, 0.78), sun_rgb=(1.0, 0.93, 0.84)):
    """Daylight look for the checkpoint renders (soft-sun Istanbul afternoon).

    Daylight-only settings, all applied here (Task 4 sets its own night/dusk):
      * Sun lamp: strength `sun`, slightly warm colour `sun_rgb` (az 225, el 38 kept)
      * World: Background strength `sky`; a grade between the Sky Texture and
        the Background (nodes "DayGrade_Sat", "DayGrade_Warm") desaturates the
        sky light (`sky_sat`) and warms it (`fill_warm`) so shaded walls do not
        go blue-green. undo_daylight() removes the grade.
      * View: AgX + `look`, white balance `temp` K, exposure `exposure`.
    """
    sc = bpy.context.scene
    so = bpy.data.objects.get("Sun")
    if so is not None:
        so.data.energy = sun
        so.data.color = sun_rgb
    nt = sc.world.node_tree
    bg = nt.nodes.get("Background")
    sky_n = next((n for n in nt.nodes if n.type == "TEX_SKY"), None)
    if bg is not None:
        bg.inputs["Strength"].default_value = sky
    if bg is not None and sky_n is not None:
        hs = nt.nodes.get("DayGrade_Sat") or nt.nodes.new("ShaderNodeHueSaturation")
        hs.name = "DayGrade_Sat"
        mx = nt.nodes.get("DayGrade_Warm") or nt.nodes.new("ShaderNodeMix")
        mx.name = "DayGrade_Warm"
        mx.data_type = "RGBA"
        mx.blend_type = "MULTIPLY"
        hs.inputs["Saturation"].default_value = sky_sat
        fac = [x for x in mx.inputs if x.name == "Factor" and x.type == "VALUE"][0]
        a = [x for x in mx.inputs if x.name == "A" and x.type == "RGBA"][0]
        b = [x for x in mx.inputs if x.name == "B" and x.type == "RGBA"][0]
        res = [x for x in mx.outputs if x.name == "Result" and x.type == "RGBA"][0]
        fac.default_value = 1.0
        b.default_value = (*fill_warm, 1.0)
        nt.links.new(sky_n.outputs["Color"], hs.inputs["Color"])
        nt.links.new(hs.outputs["Color"], a)
        nt.links.new(res, bg.inputs["Color"])
    vs = sc.view_settings
    vs.exposure = exposure
    vs.view_transform = "AgX"
    try:
        vs.look = look
    except TypeError:
        vs.look = "None"
    vs.use_white_balance = True
    vs.white_balance_temperature = temp
    return {"look": vs.look, "wb": temp, "exposure": exposure, "sun": sun, "sky": sky, "sky_sat": sky_sat,
            "fill_warm": fill_warm}


def undo_daylight():
    """Remove the daylight grade from the world (sky straight into Background)."""
    nt = bpy.context.scene.world.node_tree
    sky_n = next((n for n in nt.nodes if n.type == "TEX_SKY"), None)
    for n in ("DayGrade_Sat", "DayGrade_Warm"):
        if nt.nodes.get(n):
            nt.nodes.remove(nt.nodes[n])
    if sky_n is not None:
        nt.links.new(sky_n.outputs["Color"], nt.nodes["Background"].inputs["Color"])
    bpy.context.scene.view_settings.use_white_balance = False


def run(out_dir=None, samples=SAMPLES, views=None, equirect=True, scale=100, prefix="cp2"):
    sc = bpy.context.scene
    if out_dir is None:
        out_dir = os.path.normpath(os.path.join(os.path.dirname(bpy.data.filepath), "..", "renders", prefix))
    os.makedirs(out_dir, exist_ok=True)
    dev = _gpu()
    light = daylight()
    sc.render.engine = "CYCLES"
    sc.cycles.device = "GPU"
    sc.cycles.samples = samples
    sc.cycles.use_denoising = True
    try:
        sc.cycles.denoiser = "OPTIX"
    except TypeError:
        pass
    sc.render.film_transparent = True
    sc.render.resolution_percentage = scale
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    times = {}
    st = bpy.data.objects["StillCam"]
    sc.camera = st
    sc.render.resolution_x, sc.render.resolution_y = 1600, 900
    for name, az, pitch in STILLS:
        if views is not None and name not in views:
            continue
        st.rotation_euler = _rot(az, pitch)
        sc.render.filepath = os.path.join(out_dir, name.replace("cp2", prefix, 1) + ".png")
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        times[name] = round(time.time() - t0, 1)
    if equirect:
        sc.camera = bpy.data.objects["EyeCam"]
        sc.render.resolution_x, sc.render.resolution_y = 4096, 2048
        sc.render.filepath = os.path.join(out_dir, prefix + "_equirect.png")
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        times[prefix + "_equirect"] = round(time.time() - t0, 1)
    st.rotation_euler = _rot(160.0, 10.0)
    sc.render.resolution_percentage = 100
    return {"out": out_dir, "device": dev, "samples": samples, "light": light, "times_s": times}
