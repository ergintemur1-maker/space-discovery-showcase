"""Galata street block-out (Plan 2a, Task 2).

Run inside Blender 5.1 (through the Blender MCP):
    ns = {}; exec(open(r"<repo>/art/blender/scripts/blockout.py").read(), ns); result = ns["build"]()

Real-world metres. Eye at (0, 0, 1.70). +Y = North, +X = East, Z up.
Azimuth is measured from North through East.

Layout: the eye stands at the south edge of a small, irregular square at
the top of the hill. Tall 4-6 storey houses close the square to the N, E
and W (the high roofline). To the south the square ends at a retaining
wall with a balustrade and stairs; below it the ground falls toward
az ~175 and a 7.5 m street leaves with a gentle bend toward the Galata
Tower (az 160, 125 m). Lower ground plus a capped roofline keep the
SE -> SW gap low; the tower rises above it.

Collections: Pano (everything in the panoramas), Foreground (bench,
notebook, nearest lamp, cobbles within 4 m), Lights, Camera.
"""
import bpy
import bmesh
import math
import random
from mathutils import Vector, Matrix

EYE = Vector((0.0, 0.0, 1.70))
SEED = 2611

# ---------------------------------------------------------------- terrain
DOWN_AZ = 175.0        # the hill falls toward this azimuth
TERRACE_S = 13.0       # square edge (retaining wall), metres along DOWN_AZ
STAIR_END_S = 19.0     # bottom of the stairs
DROP = 3.0             # retaining wall height
SLOPE = 0.065          # fall of the lower town per metre
STAIR_T = 3.0          # stairs centre along the wall (top of the stairs at az ~162)
STAIR_W = 9.0

TOWER_AZ = 160.0
TOWER_DIST = 125.0

GF = 4.2               # ground floor height (shop fronts)
FL = 3.6               # upper floor height
GAP_CAP_DEG = 16.0     # roofline cap for the lower town (SE -> SW gap)

# Task 3 hook: detail.py sets this to its Detailer before build(). When set,
# make_lot leaves out the block-out stand-ins (window panels, plain bay boxes,
# the front wall faces) and the Detailer models them instead. It never draws
# from the layout rng, so the massing stays identical to the approved one.
DETAIL = None
SCENE_INFO = {}


def az_vec(az):
    r = math.radians(az)
    return Vector((math.sin(r), math.cos(r)))


U = az_vec(DOWN_AZ)          # down-hill axis (s)
T = az_vec(DOWN_AZ - 90.0)   # along the wall, toward the east (t)


def s_of(p):
    return p[0] * U.x + p[1] * U.y


def st_xy(s, t):
    return U * s + T * t


def ground_s(s):
    if s <= TERRACE_S:
        return 0.0
    return -DROP - SLOPE * max(0.0, s - STAIR_END_S)


def ground_z(p):
    return ground_s(s_of(p))


def azimuth(p):
    return math.degrees(math.atan2(p[0], p[1])) % 360.0


TOWER_XY = az_vec(TOWER_AZ) * TOWER_DIST


# ---------------------------------------------------------------- helpers
def new_coll(name):
    c = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(c)
    return c


MATS = {}


def mat(name, rgb, rough=0.8):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (*rgb, 1.0)
    b.inputs["Roughness"].default_value = rough
    m.diffuse_color = (*rgb, 1.0)
    MATS[name] = m
    return m


def add_box(bm, x0, x1, y0, y1, z0, z1, mi=0, skip=()):
    """Axis-aligned box, outward normals. skip: face indices to leave out
    (0 bottom, 1 top, 2 front -Y, 3 +X, 4 back +Y, 5 -X)."""
    c = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
         (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    v = [bm.verts.new(p) for p in c]
    out = []
    for k, f in enumerate(((0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7))):
        if k in skip:
            continue
        fa = bm.faces.new([v[i] for i in f])
        fa.material_index = mi
        out.append(fa)
    return out


def add_hip(bm, x0, x1, y0, y1, z0, rh, mi):
    """Low-pitched hip roof over the rectangle, ridge along the long side."""
    w, d = x1 - x0, y1 - y0
    b = [bm.verts.new(p) for p in ((x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0))]
    zr = z0 + rh
    if w >= d:
        hl = max(0.02, (w - d) / 2.0)
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        r0, r1 = bm.verts.new((cx - hl, cy, zr)), bm.verts.new((cx + hl, cy, zr))
        faces = [(b[0], b[1], r1, r0), (b[2], b[3], r0, r1), (b[1], b[2], r1), (b[3], b[0], r0)]
    else:
        hl = max(0.02, (d - w) / 2.0)
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        r0, r1 = bm.verts.new((cx, cy - hl, zr)), bm.verts.new((cx, cy + hl, zr))
        faces = [(b[1], b[2], r1, r0), (b[3], b[0], r0, r1), (b[0], b[1], r0), (b[2], b[3], r1)]
    faces.append((b[0], b[3], b[2], b[1]))
    for f in faces:
        bm.faces.new(f).material_index = mi


def add_cyl(bm, r1, r2, z0, z1, mi, segs=48, center=(0, 0)):
    mtx = Matrix.Translation((center[0], center[1], (z0 + z1) / 2))
    ret = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segs,
                                radius1=r1, radius2=r2, depth=(z1 - z0), matrix=mtx)
    for f in {f for v in ret["verts"] for f in v.link_faces}:
        f.material_index = mi


def frame_matrix(origin_xy, into_xy, z):
    """Local X along the facade, local Y into the building, Z up."""
    iy = Vector((into_xy.x, into_xy.y, 0)).normalized()
    ix = Vector((iy.y, -iy.x, 0))
    m = Matrix.Identity(4)
    m[0][0], m[1][0], m[2][0] = ix.x, ix.y, 0
    m[0][1], m[1][1], m[2][1] = iy.x, iy.y, 0
    m[0][2], m[1][2], m[2][2] = 0, 0, 1
    m[0][3], m[1][3], m[2][3] = origin_xy.x, origin_xy.y, z
    return m


def finish(bm, name, coll, mats, matrix=None, recalc=True):
    if recalc:
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in mats:
        me.materials.append(m)
    ob = bpy.data.objects.new(name, me)
    if matrix is not None:
        ob.matrix_world = matrix
    coll.objects.link(ob)
    return ob


def elev_deg(dist, top_z):
    return math.degrees(math.atan2(top_z - EYE.z, max(dist, 0.1)))


# ---------------------------------------------------------------- buildings
LOTS = []


def lot_top(n, roof):
    h = GF + FL * (n - 1)
    return h + (0.3 + (2.2 if roof == "hip" else 0.9)) + 1.6  # roof + chimney


def add_windows(bm, w2, n, top_floor, bays):
    """Dark window and shop-front panels on the street face (4 cm proud)."""
    cols = max(1, int((2 * w2 - 1.2) / 2.3))
    pitch = (2 * w2) / cols
    xs = [-w2 + pitch * (i + 0.5) for i in range(cols)]
    for x in xs:
        if any(a < x + 0.5 and x - 0.5 < b for a, b in bays):
            continue
        for f in range(1, top_floor + 1):
            zf = GF + FL * (f - 1) + 0.9
            add_box(bm, x - 0.5, x + 0.5, -0.04, 0.0, zf, zf + 1.9, 3)
    shops = max(1, int(2 * w2 / 3.6))
    sp = (2 * w2) / shops
    for i in range(shops):
        x = -w2 + sp * (i + 0.5)
        add_box(bm, x - min(1.3, sp / 2 - 0.4), x + min(1.3, sp / 2 - 0.4), -0.04, 0.0, 0.25, 3.3, 3)


def make_lot(name, front_mid, facing, width, depth, n, rng, coll, cap_deg=None,
             facade_mat=None, lamp=False):
    """A house: front face centred on front_mid, facing the street (unit 2D)."""
    into = -facing
    along = Vector((into.y, -into.x))
    corners = [front_mid + along * sx * width / 2 + into * dy for sx in (-1, 1) for dy in (0, depth)]
    g = ground_z(front_mid)
    gmin = min(ground_z(c) for c in corners + [front_mid + into * depth / 2])
    roof = "hip" if rng.random() < 0.5 else "flat"
    if cap_deg is not None:
        dmin = min(c.length for c in corners[0::2] + [front_mid]) - 0.8
        while n > 2 and elev_deg(dmin, g + lot_top(n, roof)) > cap_deg:
            n -= 1
        if elev_deg(dmin, g + lot_top(n, roof)) > cap_deg:
            roof = "flat"
            if elev_deg(dmin, g + lot_top(n, roof)) > cap_deg:
                return None
    bm = bmesh.new()
    zb = gmin - g - 0.6
    h = GF + FL * (n - 1)
    setback = n >= 5 and rng.random() < 0.25
    h_main = h - FL if setback else h
    w2 = width / 2
    det = DETAIL is not None
    front = (2,) if det else ()
    eye_l = frame_matrix(front_mid, into, g).inverted() @ EYE
    side = -1 if eye_l.x < -w2 else (1 if eye_l.x > w2 else 0)
    skip_main = front + (((5,) if side < 0 else (3,)) if (det and side) else ())
    add_box(bm, -w2, w2, 0, depth, zb, h_main, 0, skip=skip_main)
    # string course over the shop floor, cornice at the eaves
    add_box(bm, -w2, w2, -0.15, 0.02, GF - 0.12, GF + 0.12, 1)
    add_box(bm, -w2 - 0.05, w2 + 0.05, -0.45, 0.6, h_main - 0.1, h_main + 0.3, 1)
    y_top0, z_roof = 0.0, h_main + 0.3
    if setback:
        add_box(bm, -w2 + 0.3, w2 - 0.3, 1.8, depth - 0.3, h_main, h, 0, skip=front)
        add_box(bm, -w2 + 0.25, w2 - 0.25, 1.4, depth - 0.25, h - 0.1, h + 0.25, 1)
        y_top0, z_roof = 1.8, h + 0.25
    # bay windows (cumba) on the upper floors
    bays = []
    top_floor = n - 1 if not setback else n - 2
    if n >= 3 and rng.random() < 0.65:
        nb = 1 if width < 8.5 else 2
        for i in range(nb):
            bw = rng.uniform(2.6, 3.2)
            cx = 0.0 if nb == 1 else (-1 if i == 0 else 1) * width / 4
            cx += rng.uniform(-0.4, 0.4)
            z1 = GF + FL * top_floor - 0.35
            bays.append((cx - bw / 2 - 0.2, cx + bw / 2 + 0.2))
            if det:
                continue
            add_box(bm, cx - bw / 2, cx + bw / 2, -0.95, 0.02, GF + 0.35, z1, 1)
            add_box(bm, cx - bw / 2 - 0.1, cx + bw / 2 + 0.1, -1.05, 0.02, z1, z1 + 0.18, 1)
            for f in range(1, top_floor + 1):
                zf = GF + FL * (f - 1) + 0.9
                for wx in (cx - bw / 4, cx + bw / 4):
                    add_box(bm, wx - 0.45, wx + 0.45, -0.99, -0.95, zf, zf + 1.8, 3)
    if not det:
        add_windows(bm, w2, n, top_floor, bays)
    # roof
    rx0, rx1, ry0, ry1 = -w2 + 0.05, w2 - 0.05, y_top0 + 0.05, depth - 0.05
    if setback:
        rx0, rx1, ry0, ry1 = -w2 + 0.35, w2 - 0.35, 1.45, depth - 0.3
    if roof == "hip":
        rh = min(2.2, 0.36 * min(rx1 - rx0, ry1 - ry0) / 2)
        add_hip(bm, rx0 - 0.25, rx1 + 0.25, ry0 - 0.25, ry1 + 0.25, z_roof, rh, 2)
        ch_z = z_roof + rh * 0.6
    else:
        pt = 0.3
        add_box(bm, rx0, rx1, ry0, ry0 + pt, z_roof, z_roof + 0.9, 0)
        add_box(bm, rx0, rx1, ry1 - pt, ry1, z_roof, z_roof + 0.9, 0)
        add_box(bm, rx0, rx0 + pt, ry0, ry1, z_roof, z_roof + 0.9, 0)
        add_box(bm, rx1 - pt, rx1, ry0, ry1, z_roof, z_roof + 0.9, 0)
        ch_z = z_roof
        if rng.random() < 0.35 and (rx1 - rx0) > 6:
            sx = rng.uniform(rx0 + 1.5, rx1 - 4.0)
            sy = rng.uniform(ry0 + 2.5, max(ry0 + 2.6, ry1 - 4.0))
            add_box(bm, sx, sx + 2.4, sy, sy + 3.0, z_roof, z_roof + 2.5, 0)
    for _ in range(rng.randint(1, 3)):
        cx = rng.uniform(rx0 + 0.8, rx1 - 0.8)
        cy = rng.uniform(ry0 + 2.0, max(ry0 + 2.1, ry1 - 1.5))
        add_box(bm, cx - 0.32, cx + 0.32, cy - 0.28, cy + 0.28, ch_z - 0.5, ch_z + 1.6, 1)
        add_box(bm, cx - 0.4, cx + 0.4, cy - 0.36, cy + 0.36, ch_z + 1.6, ch_z + 1.75, 1)
    fm = facade_mat or MATS[rng.choice(["Facade_A", "Facade_B", "Facade_C"])]
    mats = [fm, MATS["Trim"], MATS["Roof"], MATS["Window"]]
    if det:
        P = {"name": name, "width": width, "depth": depth, "n": n, "roof": roof,
             "setback": setback, "h": h, "h_main": h_main, "top_floor": top_floor, "zb": zb,
             "bays": [((a + b) / 2, (b - a) - 0.4) for a, b in bays],
             "bay_z0": GF + 0.35, "bay_z1": GF + FL * top_floor - 0.35,
             "g_left": ground_z(front_mid - along * w2) - g, "g_right": ground_z(front_mid + along * w2) - g,
             "facade": fm.name, "side": side, "eye_local": tuple(eye_l)}
        mats = DETAIL.decorate(bm, P)
    ob = finish(bm, name, coll, mats, frame_matrix(front_mid, into, g), recalc=not det)
    if det:
        DETAIL.after(ob, P)
    LOTS.append({"name": name, "n": n, "roof": roof})
    if lamp:
        return ob, front_mid + facing * 0.75, g + 4.7
    return ob, None, None


def lots_along(prefix, pts, offset, side, rng, coll, nrange, depth=(12, 14), width=(6, 10.5),
               start_skip=0.0, end_skip=0.0, cap_deg=None, lamp_every=0):
    """Houses along a polyline. side=+1: right of travel, -1: left."""
    made, lamps = 0, []
    since_lamp = lamp_every * 0.5
    for si in range(len(pts) - 1):
        p0, p1 = Vector(pts[si]), Vector(pts[si + 1])
        L = (p1 - p0).length
        d = (p1 - p0) / L
        right = Vector((d.y, -d.x))
        nrm = right * side                 # from street toward the houses
        pos = start_skip if si == 0 else 0.0
        stop = L - (end_skip if si == len(pts) - 2 else 0.0)
        while pos + 4.0 <= stop:
            w = min(rng.uniform(*width), stop - pos)
            fm = p0 + d * (pos + w / 2) + nrm * offset
            n = rng.choice(nrange)
            want_lamp = lamp_every and since_lamp >= lamp_every
            r = make_lot(f"{prefix}_{made:02d}", fm, -nrm, w, rng.uniform(*depth), n, rng, coll,
                         cap_deg=cap_deg, lamp=want_lamp)
            if r is not None:
                made += 1
                if r[1] is not None:
                    lamps.append((r[1], r[2], -nrm))
                    since_lamp = 0.0
            since_lamp += w
            pos += w
    return made, lamps


# ---------------------------------------------------------------- lamps
LAMP_OBJS = []


def make_lamp(name, head_xy, head_z, facing_xy, mesh_coll, light_coll, wall=True, power=60.0):
    bm = bmesh.new()
    if wall:
        # bracket from the wall plus a lantern
        add_box(bm, -0.03, 0.03, 0.0, 0.75, 0.42, 0.48, 1)
        add_cyl(bm, 0.12, 0.2, -0.05, 0.35, 0, segs=6)
        add_cyl(bm, 0.2, 0.05, 0.35, 0.55, 0, segs=6)
        into = -facing_xy
        mtx = frame_matrix(head_xy, into, head_z)
    else:
        add_cyl(bm, 0.12, 0.09, -head_z, -head_z + 0.6, 0, segs=12)
        add_cyl(bm, 0.07, 0.06, -head_z + 0.6, -0.1, 0, segs=12)
        add_cyl(bm, 0.12, 0.2, -0.1, 0.35, 0, segs=6)
        add_cyl(bm, 0.22, 0.04, 0.35, 0.6, 0, segs=6)
        mtx = Matrix.Translation((head_xy.x, head_xy.y, head_z))
    ob = finish(bm, name + "_Head", mesh_coll, [MATS["Metal"], MATS["Metal"]], mtx)
    ld = bpy.data.lights.new(name, "POINT")
    ld.energy = power
    ld.color = (1.0, 0.78, 0.5)
    ld.shadow_soft_size = 0.12
    lo = bpy.data.objects.new(name, ld)
    lo.location = (head_xy.x, head_xy.y, head_z + 0.15)
    lo["lamp"] = True
    light_coll.objects.link(lo)
    LAMP_OBJS.append(lo)
    return ob, lo


# ---------------------------------------------------------------- world, cameras, render
def setup_render():
    sc = bpy.context.scene
    sc.unit_settings.system = "METRIC"
    sc.render.engine = "CYCLES"
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for t in ("OPTIX", "CUDA"):
        try:
            prefs.compute_device_type = t
            prefs.get_devices()
        except (TypeError, ValueError, RuntimeError):     # backend not in this build / driver
            continue
        if any(d.type == t for d in prefs.devices):
            for d in prefs.devices:
                d.use = d.type == t
            break
    sc.cycles.device = "GPU"
    sc.cycles.samples = 96
    sc.cycles.use_denoising = True
    sc.render.film_transparent = True
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.render.image_settings.color_depth = "8"
    sc.render.resolution_percentage = 100
    sc.view_settings.exposure = -0.7


def setup_world():
    sc = bpy.context.scene
    w = bpy.data.worlds.new("Daylight")
    sc.world = w
    w.use_nodes = True
    nt = w.node_tree
    bg = nt.nodes.get("Background")
    sky = nt.nodes.new("ShaderNodeTexSky")
    ok = None
    for st in ("MULTIPLE_SCATTERING", "SINGLE_SCATTERING", "NISHITA", "HOSEK_WILKIE"):
        try:
            sky.sky_type = st
            ok = st
            break
        except TypeError:
            continue
    try:
        sky.sun_disc = False
    except AttributeError:
        pass
    try:
        sky.sun_elevation = math.radians(38)
    except AttributeError:
        pass
    nt.links.new(sky.outputs["Color"], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 0.35
    # soft sun from the south-west, lighting the tower's near side
    sd = bpy.data.lights.new("Sun", "SUN")
    sd.energy = 3.0
    sd.angle = math.radians(4.0)
    sd.color = (1.0, 0.96, 0.9)
    so = bpy.data.objects.new("Sun", sd)
    az, el = math.radians(225), math.radians(38)
    to_sun = Vector((math.sin(az) * math.cos(el), math.cos(az) * math.cos(el), math.sin(el)))
    so.rotation_euler = (-to_sun).to_track_quat("-Z", "Y").to_euler()
    return so, ok


def still_rotation(az, pitch):
    return (math.radians(90 + pitch), 0.0, math.radians(-az))


def setup_cameras(coll):
    cd = bpy.data.cameras.new("EyeCam")
    cd.type = "PANO"
    cd.panorama_type = "EQUIRECTANGULAR"
    # full sphere, pinned (the panoramas' mapping relies on it; render_scope crops it temporarily)
    cd.latitude_min, cd.latitude_max = -math.pi / 2, math.pi / 2
    cd.longitude_min, cd.longitude_max = -math.pi, math.pi
    cd.clip_start = 0.05
    cd.clip_end = 3000
    eye = bpy.data.objects.new("EyeCam", cd)
    eye.location = EYE
    # image centre = az 180 (south): left edge az 0, az increases to the right
    eye.rotation_euler = still_rotation(180.0, 0.0)
    coll.objects.link(eye)
    sd = bpy.data.cameras.new("StillCam")
    sd.type = "PERSP"
    sd.sensor_fit = "HORIZONTAL"
    sd.angle = math.radians(70)
    sd.clip_start = 0.05
    sd.clip_end = 3000
    st = bpy.data.objects.new("StillCam", sd)
    st.location = EYE
    st.rotation_euler = still_rotation(TOWER_AZ, 10)
    coll.objects.link(st)
    bpy.context.scene.camera = eye
    return eye, st


# ---------------------------------------------------------------- scene parts
def clear_scene():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for c in list(bpy.data.collections):
        bpy.data.collections.remove(c)
    for blocks in (bpy.data.meshes, bpy.data.materials, bpy.data.lights, bpy.data.cameras,
                   bpy.data.worlds):
        for b in list(blocks):
            blocks.remove(b)
    for lib in list(bpy.data.libraries):      # linked prop meshes (props.py) are re-linked
        bpy.data.libraries.remove(lib)
    # what the removed materials / worlds / lights used (textures, node groups, IES text) is now unused
    bpy.data.orphans_purge(do_local_ids=True, do_linked_ids=True, do_recursive=True)
    MATS.clear()
    LOTS.clear()
    LAMP_OBJS.clear()


def build_ground(coll):
    s_vals = [-200, -120, -70, -40, -25, -12, -4, 4, 10, TERRACE_S, TERRACE_S + 0.05, STAIR_END_S]
    s_vals += list(range(25, 205, 10)) + [250, 320, 420]
    t_vals = list(range(-420, 430, 15))
    verts, faces = [], []
    for s in s_vals:
        for t in t_vals:
            p = st_xy(s, t)
            verts.append((p.x, p.y, ground_s(s)))
    nt = len(t_vals)
    for i in range(len(s_vals) - 1):
        for j in range(nt - 1):
            a = i * nt + j
            faces.append((a, a + 1, a + nt + 1, a + nt))
    me = bpy.data.meshes.new("Ground")
    me.from_pydata(verts, [], faces)
    me.validate()
    me.materials.append(MATS["Ground"])
    ob = bpy.data.objects.new("Ground", me)
    coll.objects.link(ob)
    # make the faces point up
    bm = bmesh.new()
    bm.from_mesh(me)
    for f in bm.faces:
        f.normal_update()
        if f.normal.z < 0:
            f.normal_flip()
    bm.to_mesh(me)
    bm.free()
    return ob


def build_terrace(coll):
    """Stairs down from the square, balustrade along the wall."""
    bm = bmesh.new()
    steps = 18
    tread = (STAIR_END_S - TERRACE_S) / steps
    rise = DROP / steps
    for i in range(steps):
        add_box(bm, -STAIR_W / 2, STAIR_W / 2, i * tread, STAIR_END_S - TERRACE_S + 0.3,
                -DROP - 0.3, -(i + 1) * rise, 0)
    # newels at the top of the stairs
    for sx in (-1, 1):
        x = sx * (STAIR_W / 2 + 0.2)
        add_box(bm, x - 0.25, x + 0.25, -0.5, 0.0, -0.2, 1.15, 1)
    origin = st_xy(TERRACE_S, STAIR_T)
    finish(bm, "Stairs", coll, [MATS["Stone"], MATS["Trim"]], frame_matrix(origin, U, 0.0))
    # balustrade either side of the stairs
    se_t, sw_t = 25.5, -24.0
    bm = bmesh.new()
    for t0, t1 in ((STAIR_T + STAIR_W / 2 + 0.4, se_t), (sw_t, STAIR_T - STAIR_W / 2 - 0.4)):
        add_box(bm, t0, t1, 0.0, 0.3, -0.2, 0.95, 0)
        add_box(bm, t0 - 0.05, t1 + 0.05, -0.08, 0.38, 0.95, 1.08, 1)
        # retaining wall face below
        add_box(bm, t0, t1, -0.25, 0.0, -DROP - 0.3, 0.0, 0)
    # frame: x along +T (to match t), y up-hill (-U): right-handed
    m = Matrix.Identity(4)
    m[0][0], m[1][0] = T.x, T.y
    m[0][1], m[1][1] = -U.x, -U.y
    m[0][3], m[1][3] = st_xy(TERRACE_S, 0).x, st_xy(TERRACE_S, 0).y
    finish(bm, "Balustrade", coll, [MATS["Stone"], MATS["Trim"]], m)
    return st_xy(TERRACE_S, se_t), st_xy(TERRACE_S, sw_t)


def ribbon(name, pts, offset, width, height, coll, mi_mat, step=2.0):
    """A kerb strip following the ground along a polyline."""
    path = []
    for i in range(len(pts) - 1):
        p0, p1 = Vector(pts[i]), Vector(pts[i + 1])
        L = (p1 - p0).length
        n = max(1, int(L / step))
        for k in range(n + (1 if i == len(pts) - 2 else 0)):
            path.append(p0 + (p1 - p0) * (k / n))
    verts, faces = [], []
    for i, p in enumerate(path):
        q = path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]
        q.normalize()
        r = Vector((q.y, -q.x))
        a = p + r * (offset - width / 2)
        b = p + r * (offset + width / 2)
        z = ground_z(p)
        verts += [(a.x, a.y, z - 0.1), (b.x, b.y, z - 0.1), (b.x, b.y, z + height), (a.x, a.y, z + height)]
    for i in range(len(path) - 1):
        o, nx = i * 4, i * 4 + 4
        for k in range(4):
            k2 = (k + 1) % 4
            faces.append((o + k, o + k2, nx + k2, nx + k))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.materials.append(mi_mat)
    ob = bpy.data.objects.new(name, me)
    coll.objects.link(ob)
    return ob


def build_tower(coll):
    g = ground_z(TOWER_XY) - 0.4
    bm = bmesh.new()
    add_cyl(bm, 9.7, 9.7, g - 1.5, g + 2.6, 1)          # plinth
    add_cyl(bm, 9.0, 8.3, g + 2.6, g + 45.0, 0)         # stone shaft
    for zb in (16.0, 31.0):
        r = 9.0 - 0.7 * (zb - 2.6) / 42.4 + 0.25
        add_cyl(bm, r, r, g + zb, g + zb + 0.6, 1)      # string courses
    add_cyl(bm, 8.3, 9.6, g + 45.0, g + 47.4, 1)        # corbels under the gallery
    add_cyl(bm, 9.6, 9.6, g + 47.4, g + 48.6, 1)        # gallery parapet
    add_cyl(bm, 7.7, 7.7, g + 47.4, g + 52.4, 0)        # top drum
    add_cyl(bm, 8.4, 8.4, g + 52.4, g + 52.8, 1)        # eave
    add_cyl(bm, 8.3, 0.25, g + 52.8, g + 62.0, 2)       # conical cap
    add_cyl(bm, 0.14, 0.05, g + 62.0, g + 63.0, 1, segs=12)  # finial
    ob = finish(bm, "GalataTower", coll, [MATS["TowerStone"], MATS["Trim"], MATS["Roof"]],
                Matrix.Translation((TOWER_XY.x, TOWER_XY.y, 0.0)))
    return ob, g + 63.0


def build_foreground(coll, light_coll):
    # bench west of the eye, facing south toward the tower
    bm = bmesh.new()
    L, bx = 1.8, -1.35
    add_box(bm, bx - L / 2, bx + L / 2, -0.22, 0.22, 0.42, 0.47, 0)
    for k in range(3):
        add_box(bm, bx - L / 2, bx + L / 2, 0.22 + 0.01, 0.27, 0.55 + k * 0.13, 0.64 + k * 0.13, 0)
    for lx in (bx - L / 2 + 0.12, bx + L / 2 - 0.12):
        add_box(bm, lx - 0.04, lx + 0.04, -0.2, 0.2, 0.0, 0.42, 1)
        add_box(bm, lx - 0.04, lx + 0.04, 0.2, 0.28, 0.0, 0.95, 1)
    finish(bm, "Bench", coll, [MATS["Wood"], MATS["Metal"]])
    bm = bmesh.new()
    add_box(bm, -0.105, 0.105, -0.075, 0.075, 0.0, 0.018, 0)
    nb = finish(bm, "Notebook", coll, [MATS["Paper"]],
                Matrix.Translation((bx + 0.45, -0.02, 0.47)) @ Matrix.Rotation(math.radians(12), 4, "Z"))
    # cobble patch (radius 4 m) a hair above the ground
    bm = bmesh.new()
    bmesh.ops.create_circle(bm, cap_ends=True, segments=48, radius=4.0)
    for f in bm.faces:
        f.material_index = 0
    cob = finish(bm, "Cobbles", coll, [MATS["Ground"]], Matrix.Translation((0, 0, 0.012)))
    # the one lamp within 15 m: a pole lamp NW of the eye (high-wall side)
    near_xy = Vector((-6.5, 9.0))
    make_lamp("Lamp_Near", near_xy, 4.3, Vector((0, -1)), coll, light_coll, wall=False, power=80.0)
    return nb, cob


SQUARE_SEGS = None


def build(save_path=None):
    rng = random.Random(SEED)
    clear_scene()
    pano, fg, lights, camc = (new_coll(n) for n in ("Pano", "Foreground", "Lights", "Camera"))
    mat("Facade_A", (0.62, 0.62, 0.61))
    mat("Facade_B", (0.70, 0.70, 0.68))
    mat("Facade_C", (0.55, 0.55, 0.55))
    mat("Trim", (0.78, 0.78, 0.76))
    mat("Roof", (0.40, 0.40, 0.40))
    mat("Ground", (0.30, 0.29, 0.28), 0.9)
    mat("Stone", (0.58, 0.57, 0.55))
    mat("TowerStone", (0.60, 0.59, 0.57))
    mat("Metal", (0.12, 0.12, 0.12), 0.5)
    mat("Wood", (0.35, 0.35, 0.35))
    mat("Paper", (0.85, 0.85, 0.83))
    mat("Window", (0.16, 0.16, 0.17), 0.4)
    setup_render()
    sun, sky_type = setup_world()
    lights.objects.link(sun)
    setup_cameras(camc)

    build_ground(pano)
    se, sw = build_terrace(pano)

    # the square: facade lines and storeys (CW from the north-west)
    sq = [((-20, 18), (-8, 24), (5, 6)), ((-8, 24), (8, 24), (5,)), ((8, 24), (20, 17), (5, 6)),
          ((20, 17), (26, 6), (5,)), ((26, 6), (27, -12), (4,)),
          ((sw.x, sw.y), (-27, -4), (4,)), ((-27, -4), (-26, 8), (4,)), ((-26, 8), (-20, 18), (5,))]
    square_lamps = []
    for i, (a, b, ns) in enumerate(sq):
        a, b = Vector(a), Vector(b)
        L = (b - a).length
        d = (b - a) / L
        nrm = Vector((d.y, -d.x))
        mid = (a + b) / 2
        if nrm.dot(mid) < 0:
            nrm = -nrm                      # point away from the eye
        k = max(1, round(L / 8.0))
        for j in range(k):
            fm = a + d * (L * (j + 0.5) / k)
            lamp = (j == k // 2) and i in (0, 2, 4, 6)
            r = make_lot(f"Sq{i}_{j}", fm, -nrm, L / k, rng.uniform(12, 15), rng.choice(ns), rng,
                         pano, lamp=lamp)
            if r[1] is not None:
                square_lamps.append((r[1], r[2], -nrm))

    # main street from the stairs toward the tower, gentle bend
    A = st_xy(STAIR_END_S + 0.5, STAIR_T)
    # the street bends onto the eye -> tower line, so it frames the tower
    B, C = az_vec(TOWER_AZ) * 45.0, az_vec(TOWER_AZ) * 72.0
    D = az_vec(TOWER_AZ) * (TOWER_DIST - 27.0)
    street = [A, B, C, D]
    street_lamps = []
    for side in (1, -1):
        _, sl = lots_along("St" + ("W" if side > 0 else "E"), street, 3.75, side, rng, pano,
                           (4, 4, 5, 5, 6), start_skip=4.5, cap_deg=GAP_CAP_DEG, lamp_every=22)
        street_lamps += sl
    for side in (1, -1):
        ribbon(f"Kerb_{'W' if side > 0 else 'E'}", street, 2.4 * side, 0.25, 0.15, pano, MATS["Stone"])

    # lower town filling the gap (seeded jittered grid)
    fill = 0
    for s in range(30, 262, 15):
        for t in range(-210, 215, 15):
            if rng.random() < 0.14:
                continue
            c = st_xy(s + rng.uniform(-1.5, 1.5), t + rng.uniform(-1.5, 1.5))
            az = azimuth(c)
            if not (100 <= az <= 262):
                continue
            if (c - TOWER_XY).length < 30:
                continue
            dmin = min(dist_seg(c, street[i], street[i + 1]) for i in range(len(street) - 1))
            if dmin < 24:
                continue
            ang = math.radians(rng.uniform(-6, 6))
            facing = (-U).copy()
            facing.rotate(Matrix.Rotation(ang, 2))
            dep = rng.uniform(9, 13)
            fm = c - (-facing) * dep / 2
            r = make_lot(f"Town_{fill:03d}", fm, facing, rng.uniform(9, 13), dep,
                         rng.choice((3, 4, 4, 5, 5, 6)), rng, pano, cap_deg=GAP_CAP_DEG)
            if r is not None:
                fill += 1

    tower, tower_top = build_tower(pano)
    SCENE_INFO.update({"street": [p.copy() for p in street], "se": se, "sw": sw, "pano": pano, "fg": fg})

    # lamps: square facades, street, top of the stairs
    li = 0
    for (p, z, f) in square_lamps + street_lamps:
        make_lamp(f"Lamp_{li:02d}", p, z, f, pano, lights)
        li += 1
    for t in (STAIR_T + 13.0, STAIR_T - 13.0):
        make_lamp(f"Lamp_{li:02d}", st_xy(TERRACE_S - 0.7, t), 4.3, -U, pano, lights, wall=False)
        li += 1

    build_foreground(fg, lights)
    if DETAIL is not None:
        DETAIL.post(SCENE_INFO)

    if save_path:
        bpy.ops.wm.save_as_mainfile(filepath=save_path)
    return {
        "sky": sky_type, "lots": len(LOTS), "town": fill, "lamps": len(LAMP_OBJS),
        "tower_xy": [round(TOWER_XY.x, 2), round(TOWER_XY.y, 2)], "tower_top_z": round(tower_top, 2),
        "tower_ground": round(ground_z(TOWER_XY), 2),
        "street": [[round(p.x, 2), round(p.y, 2)] for p in street],
        "objects": len(bpy.data.objects),
    }


def dist_seg(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / ab.length_squared))
    return (p - (a + ab * t)).length


if __name__ == "__main__":
    build()
