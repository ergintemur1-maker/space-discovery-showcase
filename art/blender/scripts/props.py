"""Square props for the Galata street (Plan 2a, Task 3 polish pass).

Two steps:
  * make_library(): imports the CC0 Poly Haven glTF models from art/models
    (fetch_models.py), bakes each part's transform into its mesh and writes
    the meshes to art/blender/props_lib.blend. Run once (the tree takes ~30 s).
  * place(pano, lights): links those meshes into the open scene (library
    link, so galata_street.blend stays small) and places them, plus a few
    props modelled here (tree grates, scooters, a bench). build_scene.py
    calls place() after detail.py.

Everything sits in collection Props (inside Pano) and at least 9 m from the
eye (the 4 m Foreground zone stays empty), and below the roofline seen from
the eye (check with mask_raycast.py). New lamp posts carry point lights
(lamp=True) and stand more than 15 m from the eye, so the glare-lamp list
is unchanged.
"""
import math
import os
import random

import bpy
import bmesh
from mathutils import Matrix, Vector

SEED = 2611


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
MODELS = ["jacaranda_tree", "outdoor_table_chair_set_01", "plastic_monobloc_chair_01", "metal_trash_can",
          "street_lamp_01"]


def _paths(scripts):
    scripts = scripts or HERE
    art = os.path.normpath(os.path.join(scripts, "..", ".."))
    return os.path.join(art, "models", "polyhaven"), os.path.join(art, "blender", "props_lib.blend")


def make_library(scripts=None):
    models, lib = _paths(scripts)
    tmp = bpy.data.collections.new("PropImport")
    bpy.context.scene.collection.children.link(tmp)
    bpy.context.view_layer.active_layer_collection = bpy.context.view_layer.layer_collection.children[tmp.name]
    meshes = set()
    for a in MODELS:
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=os.path.join(models, a, a + "_1k.gltf"))
        for o in [o for o in bpy.data.objects if o not in before]:
            if o.type != "MESH":
                continue
            if a == "metal_trash_can" and "rust" not in o.name:
                continue        # keep the rusty variant only
            me = o.data
            me.transform(o.matrix_world)
            me.name = f"{a}|{o.name}"
            me.use_fake_user = True
            meshes.add(me)
    bpy.data.libraries.write(lib, meshes, path_remap="RELATIVE_ALL", fake_user=True, compress=True)
    for o in list(tmp.all_objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.collections.remove(tmp)
    for me in list(meshes):
        me.use_fake_user = False
        if me.users == 0:
            bpy.data.meshes.remove(me)
    return {"lib": lib, "meshes": len(meshes)}


def _link_meshes(lib):
    with bpy.data.libraries.load(lib, link=True, relative=True) as (src, dst):
        dst.meshes = [m for m in src.meshes if "|" in m]
    by = {}
    for me in dst.meshes:
        if me is None:
            continue
        model = me.name.split("|", 1)[0]
        by.setdefault(model, []).append(me)
    return by


def _place(coll, parts, name, loc, rot_deg=0.0, scale=1.0):
    m = Matrix.Translation(Vector(loc)) @ Matrix.Rotation(math.radians(rot_deg), 4, "Z") @ Matrix.Scale(scale, 4)
    out = []
    for i, me in enumerate(parts):
        o = bpy.data.objects.new(f"{name}_{i}", me)
        o.matrix_world = m
        coll.objects.link(o)
        out.append(o)
    return out


def _mat(name, rgb, rough=0.5, metal=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes.get("Principled BSDF")
    b.inputs["Base Color"].default_value = (*rgb, 1.0)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    m.diffuse_color = (*rgb, 1.0)
    return m


def _finish(bm, name, coll, mats, mtx):
    me = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    for m in mats:
        me.materials.append(m)
    o = bpy.data.objects.new(name, me)
    o.matrix_world = mtx
    coll.objects.link(o)
    return o


def _cyl_x(bm, r, w, cx, cz, mi, segs=20):
    """Cylinder along local X (a wheel)."""
    ret = bmesh.ops.create_cone(bm, cap_ends=True, segments=segs, radius1=r, radius2=r, depth=w,
                                matrix=Matrix.Translation((0, cx, cz)) @ Matrix.Rotation(math.pi / 2, 4, "Y"))
    for f in {f for v in ret["verts"] for f in v.link_faces}:
        f.material_index = mi


def scooter(coll, nb, name, loc, heading_deg, paint):
    """A parked step-through scooter (about 1.8 m), modelled from boxes and cylinders.
    Local +Y = forward."""
    add_box, add_cyl = nb["add_box"], nb["add_cyl"]
    bm = bmesh.new()
    P, RUB, MET, SEAT, LENS = 0, 1, 2, 3, 4
    for y in (-0.62, 0.62):                                  # wheels and hubs
        _cyl_x(bm, 0.25, 0.11, y, 0.25, RUB)
        _cyl_x(bm, 0.12, 0.125, y, 0.25, MET)
    add_box(bm, -0.13, 0.13, -0.35, 0.42, 0.24, 0.32, P)      # floorboard
    add_box(bm, -0.11, 0.11, 0.40, 0.55, 0.28, 0.98, P)       # leg shield
    add_box(bm, -0.06, 0.06, 0.48, 0.62, 0.30, 0.58, MET)     # fork
    add_box(bm, -0.14, 0.14, 0.48, 0.72, 0.42, 0.56, P)       # front fender
    add_box(bm, -0.04, 0.04, 0.50, 0.58, 0.95, 1.12, MET)     # steering column
    add_box(bm, -0.36, 0.36, 0.52, 0.58, 1.08, 1.12, MET)     # handlebar
    add_box(bm, -0.09, 0.09, 0.56, 0.64, 1.0, 1.12, P)        # headset
    add_box(bm, -0.06, 0.06, 0.63, 0.66, 1.03, 1.09, LENS)    # headlamp
    add_box(bm, -0.19, 0.19, -0.8, -0.3, 0.38, 0.72, P)       # rear body
    add_box(bm, -0.16, 0.16, -0.76, -0.24, 0.72, 0.8, SEAT)   # seat
    add_box(bm, -0.03, 0.03, -0.3, -0.24, 0.0, 0.3, MET)      # side stand
    add_box(bm, -0.09, 0.09, -0.86, -0.8, 0.5, 0.58, LENS)    # tail lamp
    mats = [paint, _mat("ScooterRubber", (0.02, 0.02, 0.02), 0.8), _mat("ScooterMetal", (0.35, 0.35, 0.36), 0.35, 1.0),
            _mat("ScooterSeat", (0.03, 0.025, 0.02), 0.55), _mat("ScooterLens", (0.6, 0.6, 0.58), 0.1)]
    mtx = Matrix.Translation(Vector(loc)) @ Matrix.Rotation(math.radians(-heading_deg), 4, "Z") @ \
        Matrix.Rotation(math.radians(-4), 4, "Y")            # leaning on its stand
    return _finish(bm, name, coll, mats, mtx)


def tree_grate(coll, name, loc, iron):
    """Round cast-iron tree grate (r 0.9 m) flush with the cobbles, with soil in the slots."""
    bm = bmesh.new()
    ret = bmesh.ops.create_circle(bm, cap_ends=True, segments=40, radius=0.92,
                                  matrix=Matrix.Translation((0, 0, 0.008)))
    for f in {f for v in ret["verts"] for f in v.link_faces}:
        f.material_index = 1
    for r0, r1 in ((0.16, 0.22), (0.42, 0.47), (0.66, 0.71), (0.86, 0.92)):
        ret = bmesh.ops.create_cone(bm, cap_ends=True, segments=40, radius1=r1, radius2=r1, depth=0.02,
                                    matrix=Matrix.Translation((0, 0, 0.018)))
        for f in {f for v in ret["verts"] for f in v.link_faces}:
            f.material_index = 0
    for k in range(18):
        a = 2 * math.pi * k / 18
        c, s = math.cos(a), math.sin(a)
        verts = []
        for rr, side in ((0.2, -1), (0.9, -1), (0.9, 1), (0.2, 1)):
            verts.append((c * rr - s * 0.018 * side, s * rr + c * 0.018 * side, 0.03))
        f = bm.faces.new([bm.verts.new(v) for v in verts])
        f.material_index = 0
    soil = _mat("TreeSoil", (0.035, 0.028, 0.02), 0.95)
    return _finish(bm, name, coll, [iron, soil], Matrix.Translation(Vector(loc)))


# props: (model, location, rotation, scale); all 9+ m from the eye, N/E/W sides only
TREES = [((-15.5, 12.5, 0.0), 20.0), ((14.5, 12.0, 0.0), 145.0), ((-18.5, -5.0, 0.0), 260.0)]
TREE_SCALE = 0.32           # jacaranda_tree is ~19.5 m tall -> ~6.2 m
CAFE = [((-4.6, 21.0, 0.0), 8.0), ((-1.2, 21.2, 0.0), -12.0)]
MONOBLOC = [((2.4, 21.3, 0.0), 200.0), ((3.3, 21.0, 0.0), 150.0)]
TRASH = [((-18.6, 8.2, 0.0), 30.0)]
LAMP_POSTS = [(-17.0, 15.5), (17.5, 9.5), (19.5, -4.0)]
SCOOTERS = [((23.0, -1.6, 0.0), 95.0, "#8a1f1c"), ((23.1, -3.0, 0.0), 82.0, "#d9d5cc")]
BENCH2 = ((-12.5, 9.2, 0.0), 0.0)


def place(pano, lights, nb, scripts=None):
    models, lib = _paths(scripts)
    if not os.path.exists(lib):
        make_library(scripts)
    props = bpy.data.collections.new("Props")
    pano.children.link(props)
    by = _link_meshes(lib)
    made = []
    for i, (loc, rot) in enumerate(TREES):
        made += _place(props, by["jacaranda_tree"], f"Tree_{i}", loc, rot, TREE_SCALE)
        iron = bpy.data.materials.get("Iron")
        made.append(tree_grate(props, f"TreeGrate_{i}", loc, iron))
    for i, (loc, rot) in enumerate(CAFE):
        made += _place(props, by["outdoor_table_chair_set_01"], f"Cafe_{i}", loc, rot)
    for i, (loc, rot) in enumerate(MONOBLOC):
        made += _place(props, by["plastic_monobloc_chair_01"], f"Monobloc_{i}", loc, rot)
    for i, (loc, rot) in enumerate(TRASH):
        made += _place(props, by["metal_trash_can"], f"TrashBin_{i}", loc, rot)
    n0 = len([o for o in lights.objects if o.get("lamp")])
    lamp_h = max(v.co.z for me in by["street_lamp_01"] for v in me.vertices)
    for i, (x, y) in enumerate(LAMP_POSTS):
        rot = math.degrees(math.atan2(-x, -y))
        made += _place(props, by["street_lamp_01"], f"LampPost_{i}", (x, y, 0.0), rot)
        ld = bpy.data.lights.new(f"Lamp_{n0 + i:02d}", "POINT")
        ld.energy = 60.0
        ld.color = (1.0, 0.78, 0.5)
        ld.shadow_soft_size = 0.12
        lo = bpy.data.objects.new(ld.name, ld)
        lo.location = (x, y, lamp_h - 0.45)
        lo["lamp"] = True
        lights.objects.link(lo)
    for i, (loc, hd, col) in enumerate(SCOOTERS):
        h = col.lstrip("#")
        rgb = tuple((int(h[k:k + 2], 16) / 255.0) ** 2.2 for k in (0, 2, 4))
        made.append(scooter(props, nb, f"Scooter_{i}", loc, hd, _mat(f"ScooterPaint_{i}", rgb, 0.25)))
    bench = bpy.data.objects.get("Bench")
    if bench is not None:
        b2 = bpy.data.objects.new("Bench_Square", bench.data)
        (x, y, z), rot = BENCH2
        # the foreground bench mesh is centred at x = -1.35; recentre on the new spot
        b2.matrix_world = Matrix.Translation((x, y, z)) @ Matrix.Rotation(math.radians(rot), 4, "Z") @ \
            Matrix.Translation((1.35, 0, 0))
        props.objects.link(b2)
        made.append(b2)
    near = [o.name for o in made if (o.matrix_world.translation.xy.length < 9.0)]
    return {"props": len(made), "too_near": near, "lamp_h": round(lamp_h, 2)}
