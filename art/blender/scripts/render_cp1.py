"""Checkpoint 1 renders of the Galata block-out (Plan 2a, Task 2).

Run inside Blender 5.1 with galata_street.blend open:
    ns = {}; exec(open(r"<repo>/art/blender/scripts/render_cp1.py").read(), ns); result = ns["run"]()

Four 1600x900 perspective stills (70 deg FOV) from the eye (S pitch +10;
N/E/W pitch +20 so the 27-40 deg walls show their roofline) plus a 4096x2048
equirectangular preview (left edge az 0, az grows to the right, centre az 180),
Cycles GPU, transparent sky, PNG RGBA -> art/renders/cp1/.
"""
import bpy
import math
import os
import time

STILLS = [("cp1_N", 0.0, 20.0), ("cp1_E", 90.0, 20.0), ("cp1_S_tower", 160.0, 10.0), ("cp1_W", 270.0, 20.0)]
SAMPLES = 96


def _rot(az, pitch):
    return (math.radians(90 + pitch), 0.0, math.radians(-az))


def run(out_dir=None):
    sc = bpy.context.scene
    if out_dir is None:
        out_dir = os.path.normpath(os.path.join(os.path.dirname(bpy.data.filepath), "..", "renders", "cp1"))
    os.makedirs(out_dir, exist_ok=True)
    sc.render.engine = "CYCLES"
    sc.cycles.device = "GPU"
    sc.cycles.samples = SAMPLES
    sc.cycles.use_denoising = True
    sc.render.film_transparent = True
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    fg = bpy.context.view_layer.layer_collection.children.get("Foreground")
    times = {}
    st = bpy.data.objects["StillCam"]
    sc.camera = st
    sc.render.resolution_x, sc.render.resolution_y = 1600, 900
    for name, az, pitch in STILLS:
        st.rotation_euler = _rot(az, pitch)
        sc.render.filepath = os.path.join(out_dir, name + ".png")
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        times[name] = round(time.time() - t0, 1)
    sc.camera = bpy.data.objects["EyeCam"]
    sc.render.resolution_x, sc.render.resolution_y = 4096, 2048
    sc.render.filepath = os.path.join(out_dir, "cp1_equirect.png")
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    times["cp1_equirect"] = round(time.time() - t0, 1)
    st.rotation_euler = _rot(160.0, 10.0)
    return {"out": out_dir, "times_s": times, "foreground_in_view": fg is not None and not fg.exclude}
