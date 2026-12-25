"""The starter telescope: a 50 mm f/12 refractor on a light alt-az tripod (Plan 2b, Task 3).

Through the Blender MCP, one step per call:
    p = r"<repo>/art/blender/scripts/telescope_50.py"
    ns = {"__file__": p, "__name__": "scope50"}; exec(open(p, encoding="utf-8").read(), ns)
    ns["build"]()                  # new empty file -> the model, saved as art/blender/telescopes.blend
    ns["check"]()                  # sizes, hierarchy, closed-shell volumes
    ns["export"]()                 # telescopes.blend -> game/Assets/Art/Telescopes/scope_50.glb
    ns["render_start"](["a", "b", "c"])   # opens galata_street.blend, appends the scope, renders on a timer,
                                          # then reverts the street file (never saved); poll the status json
or headless:  blender.exe -b --python art/blender/scripts/telescope_50.py -- build export

Hand-made from real sizes (metres), no reference downloads. Blender: +Z up, +Y north. Node tree (Unity relies on
these names; the GLB importer maps Blender (x, y, z) -> Unity (x, z, y), so Blender +Y = Unity forward, +Z = up):

    Mount            empty at the tripod head (1.10 m above the feet); the GLB root
      Tripod         three legs (two sections, clamps, rubber feet), head, spreader + accessory tray
      AzPivot        az base + side arm; turns about up (Blender Z)
        SlowMotion   worm block + 0.25 m flexible cable with its knob
        AltPivot     alt hub, saddle, two tube rings; turns about its local right axis (Blender X), 0.20 m above the head
          Tube       white tube, rear cell, objective cell; optical axis = local +Y (Unity forward), 0.088 m right of the arm
            DewShield, Objective, SolarFilm (front cap with solar film, hidden by default), Finder, FinderBracket
            Focuser  rack-and-pinion focuser (draw tube, rack, holder)
              FocusKnobL, FocusKnobR   (origin on the pinion axis)
              Diagonal                 1.25" star diagonal, origin at the 90 degree turn, output up (+Z)
                Eyepiece_ep_25, Eyepiece_ep_10, Eyepiece_ep_6   (origin on the holder's top face; only ep_25 renders)

Rest pose: every node unrotated, tube level and pointing +Y (north). Aim (az clockwise from north, alt up):
AzPivot rotation_z = -az, AltPivot rotation_x = +alt (Blender). Legs point to local az 25 / 145 / 265 deg, so the gap
between two legs faces az 325 = toward the player when the stand is at az 145 from the eye (Istanbul default view 180).

Materials (Principled, glTF-exportable): TS_PaintWhite (gloss white; roughness + normal derived from ambientCG
PaintedMetal004, CC0, scratches toned far down), TS_BlackAnod, TS_BlackPlastic, TS_Rubber, TS_Chrome, TS_Aluminium,
TS_Glass (dark coated glass, thin-film green/magenta), TS_Flock, TS_SolarFilm. Only TS_PaintWhite has textures;
the GLB importer clamps UVs, so the paint UVs stay inside 0..1.
"""
import json
import math
import os
import sys
import time

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

# This scripts folder; exec() without "__file__" in its namespace: $STAR_DISCOVERY_REPO, then scripts/ next to the
# open .blend.
if "__file__" in globals():
    HERE = os.path.dirname(os.path.abspath(__file__))
elif os.environ.get("STAR_DISCOVERY_REPO"):
    HERE = os.path.join(os.environ["STAR_DISCOVERY_REPO"], "art", "blender", "scripts")
else:
    HERE = os.path.join(os.path.dirname(bpy.data.filepath), "scripts")
REPO = os.environ.get("STAR_DISCOVERY_REPO") or os.path.abspath(os.path.join(HERE, "..", "..", ".."))
BLEND = os.path.join(REPO, "art", "blender", "telescopes.blend")
STREET = os.path.join(REPO, "art", "blender", "galata_street.blend")
GLB_DIR = os.path.join(REPO, "game", "Assets", "Art", "Telescopes")
GLB = "scope_50.glb"
RENDERS = os.path.join(REPO, "art", "renders", "telescope")
PAINT_SRC = os.path.join(REPO, "art", "textures", "ambientcg", "PaintedMetal004", "PaintedMetal004_2K-JPG_")
COLL = "Scope50"

TAU = 2.0 * math.pi
X, Y, Z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))

# ------------------------------------------------------------------ real sizes (m)
HEAD_H = 1.10            # tripod head above the feet
ALT_H = 0.20             # alt axis above the head
TUBE_X = 0.088           # tube axis right of the az axis (side-arm mount)
TUBE_R = 0.030           # tube 60 mm
DEW_R, DEW_Y0, DEW_Y1 = 0.034, 0.25, 0.37      # dew shield 68 mm, 0.12 long; tube + shield = 0.62 (rear cell -0.25)
TUBE_Y0, TUBE_Y1 = -0.236, 0.272
OBJ_R = 0.025            # objective glass 50 mm
FOC_Y = -0.25            # focuser seat (rear cell back face)
DRAW_LEN = 0.10          # rack / draw tube
KNOB_R = 0.0125          # focus knobs 25 mm
BARREL_R = 0.0159        # 1.25" = 31.75 mm
DIAG_Y = -0.139          # diagonal turn, focuser local
HOLDER_TOP = 0.044       # diagonal holder top above the turn
FINDER_LEN, FINDER_R, FINDER_D = 0.17, 0.015, 0.068   # 5x24, 30 mm body, axis 68 mm from the tube axis
FINDER_DIR = Vector((-math.sqrt(0.5), 0.0, math.sqrt(0.5)))   # upper left seen from behind
LEG_R = 0.0125           # legs 25 mm
LEG_AZ = (25.0, 145.0, 265.0)
FOOT_RAD = 0.47          # feet from the centre
SPREAD_Z = -0.56         # spreader below the head
CABLE_LEN = 0.25
STAND_AZ, STAND_DIST = 145.0, 1.0    # Istanbul: default view az 180 - 35, 1 m from the eye

PAINT_NORMAL = 0.08       # share of the source normal detail kept (gloss paint is nearly flat)
PAINT_UV = 1.9           # UV units per metre on the painted parts (tube u 0..0.36, v 0..0.97; shield u 0.40..0.81)

MATS = {
    "TS_PaintWhite": dict(base=(0.80, 0.80, 0.79), metal=0.0, rough=0.12),
    "TS_BlackAnod": dict(base=(0.032, 0.032, 0.035), metal=1.0, rough=0.38),
    "TS_BlackPlastic": dict(base=(0.022, 0.022, 0.023), metal=0.0, rough=0.42),
    "TS_Rubber": dict(base=(0.016, 0.016, 0.016), metal=0.0, rough=0.82),
    "TS_Chrome": dict(base=(0.92, 0.92, 0.92), metal=1.0, rough=0.07),
    "TS_Aluminium": dict(base=(0.80, 0.81, 0.82), metal=1.0, rough=0.42),
    "TS_Glass": dict(base=(0.004, 0.009, 0.006), metal=0.0, rough=0.0, ior=1.52, film=430.0, film_ior=1.38),
    "TS_Flock": dict(base=(0.006, 0.006, 0.006), metal=0.0, rough=1.0, spec=0.0),   # flocking: no sheen
    "TS_SolarFilm": dict(base=(0.86, 0.86, 0.87), metal=1.0, rough=0.16),
}
PAINT, ANOD, PLAST, RUB, CHR, ALU, GLASS, FLOCK, FILM = MATS.keys()


# ------------------------------------------------------------------ small geometry helpers
def frame(axis, origin=(0, 0, 0)):
    """Right-handed frame whose local Z is `axis`, at `origin`."""
    a = Vector(axis).normalized()
    u = (Z if abs(a.z) < 0.9 else X).cross(a).normalized()
    v = a.cross(u)
    m = Matrix((u, v, a)).transposed().to_4x4()
    m.translation = Vector(origin)
    return m


def basis(cx, cy, cz, origin=(0, 0, 0)):
    m = Matrix((Vector(cx), Vector(cy), Vector(cz))).transposed().to_4x4()
    m.translation = Vector(origin)
    return m


def rounded(poly, rad, n=4, closed=True):
    """Replace each corner of a 2-D polyline by a quadratic-Bezier arc of `rad` (open ends kept)."""
    out = []
    pts = [Vector(p[:2]) for p in poly]
    k = len(pts)
    for i, p in enumerate(pts):
        extra = tuple(poly[i][2:])
        if not closed and (i == 0 or i == k - 1):
            out.append((p.x, p.y) + extra)
            continue
        a, b = pts[i - 1], pts[(i + 1) % k]
        ra = min(rad, (a - p).length * 0.45)
        rb = min(rad, (b - p).length * 0.45)
        p0 = p + (a - p).normalized() * ra
        p2 = p + (b - p).normalized() * rb
        for s in range(n + 1):
            t = s / n
            q = (1 - t) ** 2 * p0 + 2 * (1 - t) * t * p + t * t * p2
            out.append((q.x, q.y) + extra)
    return out


class Part:
    """One object's mesh, built in its local frame; materials by name."""

    def __init__(self):
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.mats = []

    def mi(self, name):
        if name not in self.mats:
            self.mats.append(name)
        return self.mats.index(name)

    def _face(self, vs, mat, uvs=None):
        f = self.bm.faces.new(vs)
        f.material_index = self.mi(mat)
        f.smooth = True
        if uvs:
            for lp, uv in zip(f.loops, uvs):
                lp[self.uv].uv = uv
        return f

    def lathe(self, prof, seg=48, M=None, closed=False, uv=None, knurl=(0, 0.0), phase=0.0):
        """Revolve prof [(r, h, mat[, knurled])] about local Z (then M). Walk it with the solid on the left
        (outer wall going +h); mat is for the segment that starts at the point. uv = (u0, v0, per_m, r_ref, h_ref)."""
        M = M or Matrix()
        if knurl[0] and any(len(p) > 3 and p[3] for p in prof):
            q = 6 * knurl[0]                     # six vertices per ridge, or the ridges alias / facet
            seg = max(q, -(-seg // q) * q)
        rings = []
        for p in prof:
            r, h = p[0], p[1]
            kn = len(p) > 3 and p[3]
            if r < 1e-9:
                rings.append([self.bm.verts.new(M @ Vector((0, 0, h)))])
                continue
            ring = []
            for j in range(seg):
                t = phase + TAU * j / seg
                rr = r - (knurl[1] * 0.5 * (1 - math.cos(knurl[0] * t)) if kn and knurl[0] else 0.0)
                ring.append(self.bm.verts.new(M @ Vector((rr * math.cos(t), rr * math.sin(t), h))))
            rings.append(ring)
        n = len(prof)
        for i in range(n if closed else n - 1):
            i1 = (i + 1) % n
            a, b = rings[i], rings[i1]
            if len(a) == 1 and len(b) == 1:
                continue
            for j in range(seg):
                j1 = (j + 1) % seg
                if len(a) == 1:
                    vs, ids = [a[0], b[j1], b[j]], [(j + .5, i), (j + 1, i1), (j, i1)]
                elif len(b) == 1:
                    vs, ids = [a[j], a[j1], b[0]], [(j, i), (j + 1, i), (j + .5, i1)]
                else:
                    vs, ids = [a[j], a[j1], b[j1], b[j]], [(j, i), (j + 1, i), (j + 1, i1), (j, i1)]
                uvs = None
                if uv:
                    u0, v0, per_m, r_ref, h_ref = uv
                    uvs = [(u0 + jj / seg * TAU * r_ref * per_m, v0 + (prof[ii][1] - h_ref) * per_m) for jj, ii in ids]
                self._face(vs, prof[i][2], uvs)

    def box(self, x0, x1, y0, y1, z0, z1, mat, bev=0.0, bseg=2, M=None):
        M = M or Matrix()
        T = M @ Matrix.Translation(((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2)) @ Matrix.Diagonal(
            (x1 - x0, y1 - y0, z1 - z0, 1.0))
        vs = bmesh.ops.create_cube(self.bm, size=1.0, matrix=T)["verts"]
        self._finish_piece(vs, mat, bev, bseg)

    def prism(self, poly, z0, z1, mat, bev=0.0, bseg=2, M=None):
        """A 2-D polygon (local x, y; any winding) extruded from z0 to z1, then M."""
        M = M or Matrix()
        bot = [self.bm.verts.new(M @ Vector((a, b, z0))) for a, b in poly]
        top = [self.bm.verts.new(M @ Vector((a, b, z1))) for a, b in poly]
        k = len(poly)
        fs = [self.bm.faces.new(list(reversed(bot))), self.bm.faces.new(top)]
        for i in range(k):
            fs.append(self.bm.faces.new([bot[i], bot[(i + 1) % k], top[(i + 1) % k], top[i]]))
        bmesh.ops.recalc_face_normals(self.bm, faces=fs)
        self._finish_piece(bot + top, mat, bev, bseg)

    def _finish_piece(self, vs, mat, bev, bseg):
        mi = self.mi(mat)
        fs = {f for v in vs for f in v.link_faces}
        for f in fs:
            f.material_index = mi
            f.smooth = True
        if bev > 0:
            es = list({e for v in vs for e in v.link_edges})
            out = bmesh.ops.bevel(self.bm, geom=es, offset=bev, segments=bseg, profile=0.5, affect="EDGES",
                                  clamp_overlap=True)
            for f in out["faces"]:
                f.material_index = mi
                f.smooth = True

    def path_tube(self, pts, radius, mat_of, seg=16):
        """Sweep a circle along pts (parallel transport); radius(s) and mat_of(s) by arc length; capped ends."""
        P = [Vector(p) for p in pts]
        s, acc = [0.0], 0.0
        for i in range(1, len(P)):
            acc += (P[i] - P[i - 1]).length
            s.append(acc)
        tang = []
        for i in range(len(P)):
            a, b = P[max(i - 1, 0)], P[min(i + 1, len(P) - 1)]
            tang.append((b - a).normalized())
        n = (Z if abs(tang[0].z) < 0.9 else X).cross(tang[0]).normalized()
        rings = []
        for i, p in enumerate(P):
            if i:
                axis = tang[i - 1].cross(tang[i])
                if axis.length > 1e-9:
                    ang = tang[i - 1].angle(tang[i])
                    n = Matrix.Rotation(ang, 3, axis.normalized()) @ n
            b = tang[i].cross(n)
            r = radius(s[i])
            rings.append([self.bm.verts.new(p + r * (math.cos(TAU * j / seg) * n + math.sin(TAU * j / seg) * b))
                          for j in range(seg)])
        for i in range(len(P) - 1):
            a, b = rings[i], rings[i + 1]
            for j in range(seg):
                j1 = (j + 1) % seg
                self._face([a[j], a[j1], b[j1], b[j]], mat_of((s[i] + s[i + 1]) / 2))
        c0 = self.bm.verts.new(P[0])
        c1 = self.bm.verts.new(P[-1])
        for j in range(seg):
            j1 = (j + 1) % seg
            self._face([c0, rings[0][j1], rings[0][j]], mat_of(0.0))
            self._face([rings[-1][j], rings[-1][j1], c1], mat_of(s[-1]))
        # winding: the sweep's ring order may be either handedness; make it outward
        return s[-1]

    def add_mesh(self, me, mat, M=None):
        M = M or Matrix()
        vs = [self.bm.verts.new(M @ v.co) for v in me.vertices]
        for p in me.polygons:
            self._face([vs[i] for i in p.vertices], mat)

    def to_object(self, name, coll, parent=None, loc=(0, 0, 0), sharp_deg=38.0, fix_normals=False):
        if fix_normals:
            bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces[:])
        me = bpy.data.meshes.new(name + "_mesh")
        self.bm.to_mesh(me)
        self.bm.free()
        for m in self.mats:
            me.materials.append(bpy.data.materials[m])
        me.set_sharp_from_angle(angle=math.radians(sharp_deg))
        ob = bpy.data.objects.new(name, me)
        coll.objects.link(ob)
        ob.parent = parent
        ob.location = loc
        return ob


def ring_prof(r_in, r_out, h0, h1, mat, inner_mat=None, rad=0.0006, n=2):
    """Closed annulus cross-section (solid ring between r_in and r_out, h0..h1), corners rounded."""
    im = inner_mat or mat
    p = [(r_in, h0, mat), (r_out, h0, mat), (r_out, h1, mat), (r_in, h1, im)]
    return rounded(p, rad, n)


# ------------------------------------------------------------------ materials and the paint maps
def _paint_maps():
    """Gloss-white paint micro-detail from ambientCG PaintedMetal004 (CC0): roughness remapped to a glossy 0.07..0.15
    (scratches only dull the gloss a little), normal flattened to PAINT_NORMAL. 2048 px, packed into the .blend."""
    out = {}
    for key, src, conv in (("rough", "Roughness.jpg", "r"), ("normal", "NormalGL.jpg", "n")):
        name = "TS_Paint_" + key
        old = bpy.data.images.get(name)
        if old:
            bpy.data.images.remove(old)
        im = bpy.data.images.load(PAINT_SRC + src, check_existing=False)
        im.colorspace_settings.name = "Non-Color"
        w, h = im.size
        a = np.empty(w * h * 4, np.float32)
        im.pixels.foreach_get(a)
        a = a.reshape(h, w, 4)
        bpy.data.images.remove(im)
        if conv == "r":
            r = np.clip(0.08 + 0.25 * (a[..., 0] - 0.10), 0.07, 0.15)
            a[..., 0] = a[..., 1] = a[..., 2] = r
        else:
            nx, ny = (a[..., 0] * 2 - 1) * PAINT_NORMAL, (a[..., 1] * 2 - 1) * PAINT_NORMAL
            nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0, 1))
            a[..., 0], a[..., 1], a[..., 2] = nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5
        a[..., 3] = 1.0
        img = bpy.data.images.new(name, w, h, alpha=False, float_buffer=False, is_data=True)
        img.colorspace_settings.name = "Non-Color"
        img.pixels.foreach_set(a.ravel())
        img.file_format = "PNG"
        img.pack()
        out[key] = img
    # an explicit all-zero metallic map, same size: the exporter then packs B = 0 (metallicFactor 1) into the
    # metallicRoughness image; with a constant 0 it writes B = 1 x factor 0, and GlbImporter reads the map's B as is
    name = "TS_Paint_metal"
    old = bpy.data.images.get(name)
    if old:
        bpy.data.images.remove(old)
    w, h = out["rough"].size
    img = bpy.data.images.new(name, w, h, alpha=False, float_buffer=False, is_data=True)
    img.colorspace_settings.name = "Non-Color"
    z = np.zeros((h, w, 4), np.float32)
    z[..., 3] = 1.0
    img.pixels.foreach_set(z.ravel())
    img.file_format = "PNG"
    img.pack()
    out["metal"] = img
    return out


def make_materials():
    maps = _paint_maps()
    for name, p in MATS.items():
        m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        m.use_nodes = True
        nt = m.node_tree
        nt.nodes.clear()
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        outn = nt.nodes.new("ShaderNodeOutputMaterial")
        outn.location = (300, 0)
        nt.links.new(bsdf.outputs["BSDF"], outn.inputs["Surface"])
        bsdf.inputs["Base Color"].default_value = (*p["base"], 1.0)
        bsdf.inputs["Metallic"].default_value = p["metal"]
        bsdf.inputs["Roughness"].default_value = p["rough"]
        if "ior" in p:
            bsdf.inputs["IOR"].default_value = p["ior"]
        if "spec" in p:
            bsdf.inputs["Specular IOR Level"].default_value = p["spec"]
        if "film" in p:
            bsdf.inputs["Thin Film Thickness"].default_value = p["film"]
            bsdf.inputs["Thin Film IOR"].default_value = p["film_ior"]
        m.diffuse_color = (*p["base"], 1.0)
        if name == PAINT:
            tr = nt.nodes.new("ShaderNodeTexImage")
            tr.image = maps["rough"]
            tr.location = (-500, -100)
            nt.links.new(tr.outputs["Color"], bsdf.inputs["Roughness"])
            tm = nt.nodes.new("ShaderNodeTexImage")
            tm.image = maps["metal"]
            tm.location = (-500, 200)
            nt.links.new(tm.outputs["Color"], bsdf.inputs["Metallic"])
            tn = nt.nodes.new("ShaderNodeTexImage")
            tn.image = maps["normal"]
            tn.location = (-500, -400)
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nm.location = (-200, -400)
            nt.links.new(tn.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])


# ------------------------------------------------------------------ the parts
def _leg_geom():
    """Per leg: azimuth unit e, tangent t, hinge P0, foot P1, direction d, length L."""
    out = []
    for az in LEG_AZ:
        a = math.radians(az)
        e = Vector((math.sin(a), math.cos(a), 0))
        t = Vector((math.cos(a), -math.sin(a), 0))
        p0 = e * 0.058 + Vector((0, 0, -0.026))
        p1 = e * FOOT_RAD + Vector((0, 0, -HEAD_H))
        d = (p1 - p0).normalized()
        out.append(dict(az=az, e=e, t=t, p0=p0, p1=p1, d=d, L=(p1 - p0).length))
    return out


def build_tripod(coll, mount):
    P = Part()
    # head hub
    P.lathe(rounded([(0, -0.042, ANOD), (0.040, -0.042, ANOD), (0.046, -0.036, ANOD), (0.046, -0.004, ANOD),
                     (0.044, 0.0, ANOD), (0, 0.0, ANOD)], 0.0015, 2), seg=64)
    for g in _leg_geom():
        e, t, d, L = g["e"], g["t"], g["d"], g["L"]
        lug = basis(t, e, Z)
        for sx in (-1, 1):
            x0, x1 = (0.0092, 0.0130) if sx > 0 else (-0.0130, -0.0092)
            P.box(x0, x1, 0.026, 0.072, -0.041, -0.011, ANOD, bev=0.0012, M=lug)
        legf = basis(t, d.cross(t), d, g["p0"])
        # leg top fitting (between the lugs), hinge bolt, wing knob
        P.box(-0.0088, 0.0088, -0.0115, 0.0115, -0.014, 0.050, PLAST, bev=0.0018, M=legf)
        bolt = basis(e, Z, t, g["p0"])
        P.lathe([(0, -0.0165, CHR), (0.0046, -0.0165, CHR), (0.0046, -0.0132, CHR), (0.0021, -0.0132, CHR),
                 (0.0021, 0.0132, PLAST), (0.0065, 0.0132, PLAST, 1), (0.0065, 0.0185, PLAST, 1),
                 (0.0050, 0.0195, PLAST), (0, 0.0195, PLAST)], seg=32, M=bolt, knurl=(8, 0.0012))
        # two-section aluminium leg, length clamp, rubber foot
        hc = 0.70 * L
        P.lathe([(0, 0.040, ALU), (LEG_R, 0.040, ALU), (LEG_R, hc, ALU), (0, hc, ALU)], seg=32, M=frame(d, g["p0"]))
        P.lathe(rounded([(0, hc - 0.006, PLAST), (0.0162, hc - 0.006, PLAST), (0.0162, hc + 0.045, PLAST),
                         (0.0108, hc + 0.050, ALU), (0, hc + 0.050, ALU)], 0.002, 2), seg=32, M=frame(d, g["p0"]))
        # clamp lever
        cl = basis(t, d.cross(t), d, g["p0"])
        P.box(-0.004, 0.004, 0.014, 0.030, hc + 0.010, hc + 0.034, PLAST, bev=0.0015, M=cl)
        P.lathe([(0, hc + 0.045, ALU), (0.0100, hc + 0.045, ALU), (0.0100, L - 0.035, ALU), (0, L - 0.035, ALU)],
                seg=28, M=frame(d, g["p0"]))
        P.lathe(rounded([(0, L - 0.042, RUB), (0.0135, L - 0.042, RUB), (0.0135, L - 0.004, RUB), (0.010, L, RUB),
                         (0, L, RUB)], 0.003, 3), seg=28, M=frame(d, g["p0"]))
        # spreader arm to this leg + its clamp
        hs = (SPREAD_Z - g["p0"].z) / d.z
        q = g["p0"] + d * hs
        rq = Vector((q.x, q.y, 0)).length
        arm = basis(t, e, Z)
        P.box(-0.0065, 0.0065, 0.014, rq - 0.012, SPREAD_Z - 0.006, SPREAD_Z + 0.006, ALU, bev=0.0012, M=arm)
        P.lathe(ring_prof(LEG_R - 0.0002, 0.0158, hs - 0.010, hs + 0.010, PLAST), seg=28, M=frame(d, g["p0"]),
                closed=True)
    # spreader hub
    P.lathe(rounded([(0, SPREAD_Z - 0.013, PLAST), (0.018, SPREAD_Z - 0.013, PLAST), (0.018, SPREAD_Z + 0.013, PLAST),
                     (0, SPREAD_Z + 0.013, PLAST)], 0.002, 2), seg=32)
    _tray(P)
    return P.to_object("Tripod", coll, mount)


def _tray(P):
    """Rounded-triangle accessory tray on the spreader, three 1.25" eyepiece holes and three small ones."""
    corners = []
    for az in LEG_AZ:
        a = math.radians(az)
        corners.append((0.205 * math.sin(a), 0.205 * math.cos(a)))
    outline = [(x, y) for x, y in rounded(corners, 0.07, 10)]
    top = SPREAD_Z + 0.0105
    tmp = Part()
    tmp.prism(outline, top - 0.004, top, PLAST)
    me = bpy.data.meshes.new("_tray_tmp")
    tmp.bm.to_mesh(me)
    tmp.bm.free()
    cut = Part()
    for az in LEG_AZ:
        for da, rr, hr in ((60.0, 0.088, 0.0168), (0.0, 0.140, 0.0065)):
            a = math.radians(az + da)
            cut.lathe([(0, top - 0.01, PLAST), (hr, top - 0.01, PLAST), (hr, top + 0.01, PLAST), (0, top + 0.01, PLAST)],
                      seg=40, M=Matrix.Translation((rr * math.sin(a), rr * math.cos(a), 0)))
    cme = bpy.data.meshes.new("_tray_cut")
    cut.bm.to_mesh(cme)
    cut.bm.free()
    to = bpy.data.objects.new("_tray_tmp", me)
    co = bpy.data.objects.new("_tray_cut", cme)
    sc = bpy.context.scene.collection
    sc.objects.link(to)
    sc.objects.link(co)
    mod = to.modifiers.new("cut", "BOOLEAN")
    mod.operation = "DIFFERENCE"
    mod.solver = "EXACT"
    mod.object = co
    dg = bpy.context.evaluated_depsgraph_get()
    res = bpy.data.meshes.new_from_object(to.evaluated_get(dg))
    P.add_mesh(res, PLAST)
    # bevel-ish: none (4 mm moulded plate); clean up
    for o in (to, co):
        bpy.data.objects.remove(o)
    for m in (me, cme, res):
        bpy.data.meshes.remove(m)


def build_az(coll, mount):
    P = Part()
    P.lathe(rounded([(0, 0.0, ANOD), (0.042, 0.0, ANOD), (0.042, 0.004, ANOD), (0.036, 0.006, ANOD),
                     (0.036, 0.028, ANOD), (0.033, 0.031, ANOD), (0, 0.031, ANOD)], 0.0012, 2), seg=64)
    # az lock knob, observer side (-Y)
    P.lathe([(0, 0.030, CHR), (0.0030, 0.030, CHR), (0.0030, 0.044, CHR), (0.0090, 0.044, PLAST, 1),
             (0.0090, 0.056, PLAST, 1), (0.0070, 0.058, PLAST), (0, 0.058, PLAST)], seg=48,
            M=basis(X, Z, -Y, (0, 0, 0.017)), knurl=(12, 0.0012))
    # side arm with a rounded top around the alt axis
    P.box(-0.012, 0.012, -0.020, 0.020, 0.026, ALT_H, ANOD, bev=0.003, bseg=3)
    P.lathe(rounded([(0, -0.012, ANOD), (0.020, -0.012, ANOD), (0.020, 0.012, ANOD), (0, 0.012, ANOD)], 0.003, 3),
            seg=48, M=basis(Y, Z, X, (0, 0, ALT_H)))
    # alt lock knob (-X side): six-lobed
    P.lathe([(0, 0.0, CHR), (0.0045, 0.0, CHR), (0.0045, 0.010, CHR), (0.0160, 0.010, PLAST, 1),
             (0.0165, 0.012, PLAST, 1), (0.0165, 0.023, PLAST, 1), (0.0140, 0.026, PLAST, 1), (0, 0.026, PLAST)],
            seg=72, M=basis(Z, Y, -X, (-0.012, 0, ALT_H)), knurl=(6, 0.0045))
    return P.to_object("AzPivot", coll, mount)


def build_slow_motion(coll, az):
    P = Part()
    zb = ALT_H - 0.050
    P.box(-0.009, 0.009, -0.033, -0.019, zb, ALT_H - 0.026, ANOD, bev=0.0015)
    s = Vector((0.0, -0.026, zb))
    ctrl = [s + Vector(v) for v in ((0, 0, 0.004), (0, 0, -0.004), (0, -0.008, -0.032), (0.004, -0.030, -0.080),
                                    (0.010, -0.068, -0.128), (0.016, -0.108, -0.166), (0.020, -0.146, -0.200),
                                    (0.022, -0.180, -0.232))]
    pts = _spline(ctrl, CABLE_LEN, 0.002)
    ferrule, knob = 0.016, 0.034

    def radius(t):
        if t < ferrule:
            return 0.0042
        if t > CABLE_LEN - knob:
            u = (t - (CABLE_LEN - knob)) / knob
            return 0.0042 + 0.0050 * min(1.0, u * 6) - 0.0025 * max(0.0, u - 0.85) / 0.15
        return 0.0029 + 0.00025 * math.cos(TAU * t / 0.004)   # coiled spring under the sheath

    def mat(t):
        return CHR if t < ferrule else (PLAST if t > CABLE_LEN - knob else RUB)

    P.path_tube(pts, radius, mat, seg=20)
    return P.to_object("SlowMotion", coll, az, fix_normals=True)


def _spline(ctrl, length, step):
    """Catmull-Rom through ctrl, resampled every `step` m and cut at `length` m of arc."""
    dense = []
    for i in range(len(ctrl) - 1):
        p0, p1, p2, p3 = ctrl[max(i - 1, 0)], ctrl[i], ctrl[i + 1], ctrl[min(i + 2, len(ctrl) - 1)]
        for k in range(40):
            t = k / 40
            dense.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                                + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
    dense.append(ctrl[-1])
    out, acc, nxt = [dense[0]], 0.0, step
    for i in range(1, len(dense)):
        seg = (dense[i] - dense[i - 1]).length
        while acc + seg >= nxt and nxt <= length + 1e-9:
            f = (nxt - acc) / seg
            out.append(dense[i - 1].lerp(dense[i], f))
            nxt += step
        acc += seg
    if acc < length - 1e-6:
        raise RuntimeError(f"cable control path too short: {acc:.3f} m")
    return out


def build_alt(coll, az):
    P = Part()
    P.lathe(rounded([(0, 0.012, ANOD), (0.019, 0.012, ANOD), (0.019, 0.031, ANOD), (0, 0.031, ANOD)], 0.002, 2),
            seg=48, M=basis(Y, Z, X))
    P.box(0.029, 0.050, -0.076, 0.076, -0.011, 0.011, ANOD, bev=0.002, bseg=3)
    for yc in (-0.055, 0.055):
        P.box(0.048, 0.058, yc - 0.0068, yc + 0.0068, -0.008, 0.008, ANOD, bev=0.001)
        P.lathe(ring_prof(TUBE_R + 0.0001, 0.0345, -0.007, 0.007, ANOD, rad=0.001), seg=72,
                M=basis(Z, X, Y, (TUBE_X, yc, 0)), closed=True)
        P.box(0.0335 + TUBE_X - 0.003, 0.0445 + TUBE_X, yc - 0.0068, yc + 0.0068, -0.0065, 0.0065, ANOD, bev=0.001)
        # clamp thumbscrew through the ear
        P.lathe([(0, 0.0, CHR), (0.0018, 0.0, CHR), (0.0018, 0.012, CHR), (0.0058, 0.012, CHR, 1),
                 (0.0058, 0.017, CHR, 1), (0.0045, 0.0185, CHR), (0, 0.0185, CHR)], seg=40,
                M=Matrix.Translation((TUBE_X + 0.040, yc, 0.0060)), knurl=(12, 0.0006))
    return P.to_object("AltPivot", coll, az, loc=(0, 0, ALT_H))


def build_tube(coll, alt):
    tube_frame = basis(Z, X, Y)       # lathe Z -> tube Y (optical axis)
    P = Part()
    P.lathe([(0, TUBE_Y0, FLOCK), (TUBE_R, TUBE_Y0, PAINT), (TUBE_R, TUBE_Y1, FLOCK), (0, TUBE_Y1, FLOCK)], seg=96,
            M=tube_frame, uv=(0.0, 0.0, PAINT_UV, TUBE_R, TUBE_Y0))
    # rear cell
    P.lathe(rounded([(0, -0.2505, ANOD), (0.0315, -0.2505, ANOD), (0.0315, -0.2330, ANOD), (0, -0.2330, ANOD)],
                    0.0015, 2), seg=96, M=tube_frame)
    # objective cell with its retaining lip
    P.lathe(ring_prof(0.0245, 0.0322, 0.262, 0.2845, ANOD, rad=0.0008), seg=96, M=tube_frame, closed=True)
    tube = P.to_object("Tube", coll, alt, loc=(TUBE_X, 0, 0))

    D = Part()
    D.lathe(rounded([(0.0325, DEW_Y0, FLOCK), (DEW_R, DEW_Y0, PAINT), (DEW_R, DEW_Y1, PAINT), (0.0325, DEW_Y1, FLOCK)],
                    0.0007, 3), seg=96, M=tube_frame, closed=True, uv=(0.40, 0.0, PAINT_UV, DEW_R, DEW_Y0))
    D.to_object("DewShield", coll, tube)

    O = Part()
    O.lathe([(0, 0.2740, GLASS), (OBJ_R, 0.2740, GLASS), (OBJ_R, 0.2778, GLASS), (0.020, 0.2786, GLASS),
             (0.012, 0.2792, GLASS), (0, 0.2795, GLASS)], seg=96, M=tube_frame)
    O.to_object("Objective", coll, tube)

    S = Part()
    S.lathe(rounded([(0.0346, 0.3400, PLAST), (0.0372, 0.3400, PLAST), (0.0372, 0.3778, PLAST),
                     (0.0262, 0.3778, PLAST), (0.0262, 0.3758, PLAST), (0.0346, 0.3758, PLAST)], 0.0006, 2), seg=96,
            M=tube_frame, closed=True)
    # crinkled solar film: rings with a little seeded wobble in y
    rng = np.random.default_rng(50)
    prof = [(0.0, 0.37665, FILM)] + [(0.0262 * k / 8, 0.37665, FILM) for k in range(1, 9)]
    film_start = len(S.bm.verts)
    S.lathe(list(reversed(prof)), seg=64, M=tube_frame)
    S.bm.verts.ensure_lookup_table()
    for v in S.bm.verts[film_start:]:
        rr = math.hypot(v.co.x, v.co.z)
        if rr < 0.0255:
            v.co.y += float(rng.normal(0, 0.00018)) * (1 - rr / 0.0262)
    film = S.to_object("SolarFilm", coll, tube)
    film.hide_render = True
    return tube


def build_focuser(coll, tube):
    yf = basis(Z, X, Y)
    P = Part()
    P.lathe(rounded([(0.0185, -0.036, ANOD), (0.024, -0.036, ANOD), (0.024, -0.008, ANOD), (0.0315, -0.006, ANOD),
                     (0.0315, -0.0005, ANOD), (0.0185, -0.0005, ANOD)], 0.0010, 2), seg=72, M=yf, closed=True)
    P.box(-0.0165, 0.0165, -0.033, -0.005, -0.038, -0.016, ANOD, bev=0.0018, bseg=3)
    # draw tube (rack 0.10: 0.035 inside the body), rack teeth underneath
    P.lathe(ring_prof(0.0165, 0.0183, -0.030 - (DRAW_LEN - 0.035) + 0.0, -0.030, ANOD, rad=0.0004), seg=72, M=yf,
            closed=True)
    y_end = -0.030 - (DRAW_LEN - 0.035)
    P.box(-0.0032, 0.0032, y_end + 0.002, -0.030, -0.0200, -0.0176, ALU)
    ty = y_end + 0.003
    while ty < -0.031:
        P.box(-0.0032, 0.0032, ty, ty + 0.0008, -0.0214, -0.0199, ALU)
        ty += 0.0016
    # eyepiece-side holder with its thumbscrew
    P.lathe(ring_prof(0.0162, 0.0205, y_end - 0.012, y_end + 0.001, ANOD, rad=0.0012), seg=72, M=yf, closed=True)
    P.lathe([(0, 0.0195, CHR), (0.0016, 0.0195, CHR), (0.0016, 0.0255, CHR), (0.0048, 0.0255, CHR, 1),
             (0.0048, 0.0305, CHR, 1), (0.0036, 0.0318, CHR), (0, 0.0318, CHR)], seg=40,
            M=Matrix.Translation((0, y_end - 0.006, 0)), knurl=(12, 0.0005))
    # pinion shaft
    P.lathe([(0, -0.0195, CHR), (0.0025, -0.0195, CHR), (0.0025, 0.0195, CHR), (0, 0.0195, CHR)], seg=24,
            M=basis(Y, Z, X, (0, -0.019, -0.027)))
    # focus lock screw on the housing (bottom)
    P.lathe([(0, 0.0, CHR), (0.0015, 0.0, CHR), (0.0015, 0.006, CHR), (0.0045, 0.006, PLAST, 1),
             (0.0045, 0.012, PLAST, 1), (0, 0.012, PLAST)], seg=32, M=basis(Y, X, -Z, (0, -0.012, -0.036)),
            knurl=(10, 0.0006))
    foc = P.to_object("Focuser", coll, tube, loc=(0, FOC_Y, 0))

    knob = [(0, -0.0160, CHR), (0.0058, -0.0160, CHR), (0.0068, -0.0157, PLAST), (KNOB_R - 0.0004, -0.0150, PLAST, 1),
            (KNOB_R, -0.0145, PLAST, 1), (KNOB_R, -0.0055, PLAST, 1), (KNOB_R - 0.0005, -0.0048, PLAST, 1),
            (0.0090, -0.0042, PLAST), (0.0060, -0.0040, ANOD), (0.0060, 0.0, ANOD), (0, 0.0, ANOD)]
    for name, sx in (("FocusKnobL", -1), ("FocusKnobR", 1)):
        K = Part()
        prof = knob if sx < 0 else [(p[0], -p[1]) + tuple(p[2:]) for p in reversed(knob)]
        if sx > 0:  # reversed walk: each segment's material belongs to its start point
            prof = [(p[0], p[1], prof[min(i + 1, len(prof) - 1)][2]) + tuple(p[3:]) for i, p in enumerate(prof)]
        K.lathe(prof, seg=96, M=basis(Y, Z, X), knurl=(24, 0.0009))
        K.to_object(name, coll, foc, loc=(sx * 0.0165, -0.019, -0.027))
    return foc


def build_diagonal(coll, foc):
    P = Part()
    yf = basis(Z, X, Y)
    P.lathe([(0, 0.028, CHR), (BARREL_R, 0.028, CHR), (BARREL_R, 0.062, CHR), (0, 0.062, CHR)], seg=64, M=yf)
    P.lathe(rounded([(0, 0.020, ANOD), (0.0195, 0.020, ANOD), (0.0195, 0.0315, ANOD), (0, 0.0315, ANOD)], 0.0012, 2),
            seg=64, M=yf)
    poly = [(0.023, -0.021), (0.023, 0.021), (-0.021, 0.021), (-0.021, 0.015), (0.015, -0.021)]   # (y, z)
    P.prism([(a, b) for a, b in poly], -0.021, 0.021, ANOD, bev=0.0022, bseg=3, M=basis(Y, Z, X))
    P.lathe(rounded([(0.0162, 0.020, ANOD), (0.0212, 0.020, ANOD), (0.0212, 0.025, ANOD), (0.0200, 0.026, ANOD),
                     (0.0200, HOLDER_TOP, ANOD), (0.0162, HOLDER_TOP, ANOD)], 0.0009, 2), seg=64, closed=True)
    P.lathe([(0, 0.0195, CHR), (0.0016, 0.0195, CHR), (0.0016, 0.0250, CHR), (0.0046, 0.0250, CHR, 1),
             (0.0046, 0.0295, CHR, 1), (0.0034, 0.0308, CHR), (0, 0.0308, CHR)], seg=40,
            M=basis(Y, Z, X, (0, 0, 0.034)), knurl=(12, 0.0005))
    return P.to_object("Diagonal", coll, foc, loc=(0, DIAG_Y, 0))


EYEPIECES = {
    # name: profile above the holder top (r, z, mat[, knurled]); barrel below is common. Heights 45 / 42 / 50 mm.
    "ep_25": [(0.0172, 0.0, ANOD), (0.0172, 0.004, ANOD), (0.0180, 0.005, ANOD), (0.0180, 0.011, RUB),
              (0.0183, 0.0115, RUB, 1), (0.0183, 0.0265, ANOD, 1), (0.0180, 0.027, ALU), (0.0180, 0.0295, ANOD),
              (0.0176, 0.0300, RUB), (0.0172, 0.0305, RUB), (0.0172, 0.0432, RUB), (0.0162, 0.0450, RUB),
              (0.0108, 0.0450, RUB), (0.0101, 0.0440, ANOD), (0.0101, 0.0410, GLASS), (0.0060, 0.0414, GLASS),
              (0, 0.0416, GLASS)],
    "ep_10": [(0.0172, 0.0, ANOD), (0.0172, 0.004, ANOD), (0.0172, 0.006, ANOD), (0.0175, 0.008, ANOD),
              (0.0175, 0.014, ANOD), (0.0178, 0.0145, RUB, 1), (0.0178, 0.0285, ANOD, 1), (0.0172, 0.029, ALU),
              (0.0172, 0.031, ANOD), (0.0160, 0.033, RUB), (0.0160, 0.0405, RUB), (0.0150, 0.0420, RUB),
              (0.0082, 0.0420, RUB), (0.0070, 0.0410, ANOD), (0.0070, 0.0395, ANOD), (0.0052, 0.0392, GLASS),
              (0.0030, 0.0394, GLASS), (0, 0.0395, GLASS)],
    "ep_6": [(0.0172, 0.0, ANOD), (0.0172, 0.005, ANOD), (0.0165, 0.007, ANOD), (0.0160, 0.009, ANOD),
             (0.0160, 0.018, RUB), (0.0163, 0.0185, RUB, 1), (0.0163, 0.0300, ANOD, 1), (0.0158, 0.0305, ALU),
             (0.0158, 0.0325, ANOD), (0.0150, 0.0335, RUB), (0.0150, 0.0380, RUB), (0.0170, 0.0400, RUB),
             (0.0170, 0.0485, RUB), (0.0160, 0.0500, RUB), (0.0130, 0.0500, RUB), (0.0125, 0.0485, ANOD),
             (0.0125, 0.0440, ANOD), (0.0040, 0.0440, GLASS), (0.0022, 0.0442, GLASS), (0, 0.0443, GLASS)],
}


def build_eyepieces(coll, diag):
    out = {}
    for key, top in EYEPIECES.items():
        P = Part()
        prof = [(0, -0.023, CHR), (BARREL_R - 0.0004, -0.023, CHR), (BARREL_R, -0.0225, CHR), (BARREL_R, -0.006, CHR),
                (BARREL_R - 0.0007, -0.0055, CHR), (BARREL_R - 0.0007, -0.0035, CHR), (BARREL_R, -0.003, CHR),
                (BARREL_R, 0.0, ANOD)] + top
        P.lathe(prof, seg=72, knurl=(36, 0.0005))
        ob = P.to_object("Eyepiece_" + key, coll, diag, loc=(0, 0, HOLDER_TOP))
        ob.hide_render = key != "ep_25"
        out[key] = ob
    return out


def build_finder(coll, tube):
    yf = basis(Z, X, Y)
    L2 = FINDER_LEN / 2
    P = Part()
    prof = [(0, -L2 + 0.0012, GLASS), (0.0040, -L2 + 0.0010, GLASS), (0.0046, -L2 + 0.0008, RUB),
            (0.0052, -L2, RUB), (0.0108, -L2, RUB), (0.0118, -L2 + 0.0015, RUB), (0.0118, -L2 + 0.010, RUB),
            (0.0108, -L2 + 0.011, ANOD), (0.0113, -L2 + 0.0115, PLAST, 1), (0.0113, -L2 + 0.0215, PLAST, 1),
            (0.0106, -L2 + 0.022, ANOD), (0.0106, -0.058, ANOD), (FINDER_R, -0.050, ANOD), (FINDER_R, 0.058, ANOD),
            (0.0170, 0.062, ANOD), (0.0170, L2 - 0.0005, ANOD), (0.0164, L2, ANOD), (0.0136, L2, ANOD),
            (0.0128, L2 - 0.0015, ANOD), (0.0122, L2 - 0.0040, GLASS), (0.0060, L2 - 0.0034, GLASS),
            (0, L2 - 0.0032, GLASS)]
    P.lathe(prof, seg=64, M=yf, knurl=(30, 0.0006))
    P.to_object("Finder", coll, tube, loc=FINDER_DIR * FINDER_D)

    B = Part()
    o = FINDER_DIR
    p = Y.cross(o)
    base = basis(p, Y, o, o * TUBE_R)
    B.box(-0.0085, 0.0085, -0.043, 0.043, -0.0012, 0.0034, ANOD, bev=0.0012)
    for yb in (-0.035, 0.035):
        B.lathe([(0, 0.0034, CHR), (0.0032, 0.0034, CHR), (0.0028, 0.0050, CHR), (0, 0.0056, CHR)], seg=24,
                M=base @ Matrix.Translation((0, yb, 0)))
    ring_c = FINDER_D - TUBE_R           # finder axis above the base plane
    for yr in (-0.030, 0.030):
        B.box(-0.0050, 0.0050, yr - 0.0040, yr + 0.0040, 0.0030, ring_c - 0.0200, ANOD, bev=0.0010, M=base)
        B.lathe(ring_prof(0.0185, 0.0218, -0.0040, 0.0040, ANOD, rad=0.0008), seg=56,
                M=base @ basis(X, Z, -Y, (0, yr, ring_c)), closed=True)
        for ang in (0.0, 120.0, 240.0):
            a = math.radians(ang)
            dirv = (math.cos(a) * o + math.sin(a) * p).normalized()
            centre = o * FINDER_D + Y * yr
            B.lathe([(0, FINDER_R, CHR), (0.0015, FINDER_R, CHR), (0.0015, 0.0290, CHR), (0.0040, 0.0290, CHR, 1),
                     (0.0040, 0.0335, CHR, 1), (0.0030, 0.0345, CHR), (0, 0.0345, CHR)], seg=24,
                    M=frame(dirv, centre), knurl=(12, 0.0005))
    B.to_object("FinderBracket", coll, tube)


def build():
    """Fresh empty file -> the whole telescope in collection Scope50; saves art/blender/telescopes.blend."""
    t0 = time.time()
    bpy.ops.wm.read_homefile(use_empty=True)
    sc = bpy.context.scene
    sc.unit_settings.system = "METRIC"
    sc.unit_settings.scale_length = 1.0
    make_materials()
    coll = bpy.data.collections.new(COLL)
    sc.collection.children.link(coll)
    mount = bpy.data.objects.new("Mount", None)
    mount.empty_display_type = "ARROWS"
    mount.empty_display_size = 0.15
    coll.objects.link(mount)
    mount.location = (0, 0, HEAD_H)
    build_tripod(coll, mount)
    az = build_az(coll, mount)
    build_slow_motion(coll, az)
    alt = build_alt(coll, az)
    tube = build_tube(coll, alt)
    foc = build_focuser(coll, tube)
    diag = build_diagonal(coll, foc)
    build_eyepieces(coll, diag)
    build_finder(coll, tube)
    _preview_setup()
    for m in list(bpy.data.meshes):
        if m.users == 0:
            bpy.data.meshes.remove(m)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND, compress=True)
    return {"saved": BLEND, "s": round(time.time() - t0, 1), "objects": len(coll.all_objects)}


def _preview_setup():
    """A ground disc, sun + sky and a camera in telescopes.blend for quick look checks (not exported)."""
    sc = bpy.context.scene
    pv = bpy.data.collections.new("Preview")
    sc.collection.children.link(pv)
    gme = bpy.data.meshes.new("PreviewGround")
    bm = bmesh.new()
    bmesh.ops.create_circle(bm, cap_ends=True, segments=64, radius=3.0)
    bm.to_mesh(gme)
    bm.free()
    g = bpy.data.objects.new("PreviewGround", gme)
    pv.objects.link(g)
    gm = bpy.data.materials.new("PreviewGround")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.18, 0.17, 0.16, 1)
    gm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.8
    g.data.materials.append(gm)
    sun = bpy.data.objects.new("PreviewSun", bpy.data.lights.new("PreviewSun", "SUN"))
    sun.data.energy = 4.0
    sun.data.angle = math.radians(1.0)
    sun.rotation_euler = (math.radians(50), 0, math.radians(-35))
    pv.objects.link(sun)
    w = bpy.data.worlds.new("PreviewWorld")
    w.use_nodes = True
    nt = w.node_tree
    sky = nt.nodes.new("ShaderNodeTexSky")
    nt.links.new(sky.outputs["Color"], nt.nodes["Background"].inputs["Color"])
    nt.nodes["Background"].inputs["Strength"].default_value = 0.3
    sc.world = w
    cam = bpy.data.objects.new("PreviewCam", bpy.data.cameras.new("PreviewCam"))
    pv.objects.link(cam)
    sc.camera = cam
    cam.data.lens = 50
    _look(cam, Vector((1.6, -1.7, 1.45)), Vector((0.05, 0.0, 1.05)))
    sc.render.engine = "CYCLES"
    sc.view_settings.view_transform = "AgX"


def _look(cam, pos, target, roll=0.0):
    cam.location = pos
    d = (target - pos).normalized()
    cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    if roll:
        cam.rotation_euler.rotate_axis("Z", roll)


# ------------------------------------------------------------------ checks
NODES = ("Mount", "AzPivot", "AltPivot", "Tube", "DewShield", "Objective", "Focuser", "FocusKnobL", "FocusKnobR",
         "Diagonal", "Eyepiece_ep_25", "Eyepiece_ep_10", "Eyepiece_ep_6", "Finder", "FinderBracket", "SolarFilm",
         "Tripod", "SlowMotion")


def _volume(me):
    v = 0.0
    co = [x.co for x in me.vertices]
    for p in me.polygons:
        a = co[p.vertices[0]]
        for i in range(1, len(p.vertices) - 1):
            v += a.dot(co[p.vertices[i]].cross(co[p.vertices[i + 1]])) / 6.0
    return v


def check():
    out = {"missing": [n for n in NODES if n not in bpy.data.objects], "objects": {}}
    tris = 0
    for n in NODES:
        o = bpy.data.objects.get(n)
        if not o:
            continue
        info = {"parent": o.parent.name if o.parent else None,
                "loc_world": [round(c, 4) for c in o.matrix_world.translation]}
        if o.type == "MESH":
            me = o.data
            me.calc_loop_triangles()
            info["tris"] = len(me.loop_triangles)
            tris += info["tris"]
            info["vol_cm3"] = round(_volume(me) * 1e6, 2)
            info["dims"] = [round(d, 4) for d in o.dimensions]
            info["mats"] = [m.name for m in me.materials]
        out["objects"][n] = info
    out["tris"] = tris
    tube = bpy.data.objects["Tube"]
    dew = bpy.data.objects["DewShield"]
    out["tube_diam"] = round(tube.dimensions.x, 4)
    ys = [(tube.matrix_world @ v.co).y for v in tube.data.vertices] + [(dew.matrix_world @ v.co).y for v in dew.data.vertices]
    out["tube_len_incl_dew"] = round(max(ys) - min(ys), 4)
    tri = bpy.data.objects["Tripod"]
    zs = [(tri.matrix_world @ v.co).z for v in tri.data.vertices]
    out["feet_z"] = round(min(zs), 4)
    out["head_z"] = round(bpy.data.objects["Mount"].matrix_world.translation.z, 4)
    return out


# ------------------------------------------------------------------ export
def export(path=None):
    """telescopes.blend -> scope_50.glb (same exporter + settings as galata_foreground.glb; SolarFilm and the spare
    eyepieces are exported, Unity hides them)."""
    if os.path.normcase(bpy.data.filepath) != os.path.normcase(BLEND):
        bpy.ops.wm.open_mainfile(filepath=BLEND)
    os.makedirs(GLB_DIR, exist_ok=True)
    path = path or os.path.join(GLB_DIR, GLB)
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    objs = [bpy.data.objects[n] for n in NODES]
    for o in bpy.data.collections[COLL].all_objects:
        if o.name not in NODES:
            raise RuntimeError(f"unexpected object {o.name} in {COLL}")
    for o in objs:
        o.hide_set(False)
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    wins = bpy.context.window_manager.windows
    ctx = dict(window=wins[0], screen=wins[0].screen) if wins else {}   # just after open_mainfile the context has none
    with bpy.context.temp_override(**ctx):
        bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True,
                                  export_apply=False, export_texcoords=True, export_normals=True, export_tangents=False,
                                  export_materials="EXPORT", export_image_format="AUTO", export_lights=False,
                                  export_cameras=False, export_extras=False, export_animations=False)
    with open(path, "rb") as f:
        b = f.read()
    jl = int.from_bytes(b[12:16], "little")
    js = json.loads(b[20:20 + jl])
    names = [n.get("name") for n in js["nodes"]]
    return {"glb": path, "bytes": len(b), "nodes": names, "missing": [n for n in NODES if n not in names],
            "materials": [m["name"] for m in js.get("materials", [])],
            "images": [(i.get("name"), i.get("mimeType")) for i in js.get("images", [])],
            "extensionsUsed": js.get("extensionsUsed", []), "extensionsRequired": js.get("extensionsRequired", [])}


# ------------------------------------------------------------------ renders (Checkpoint A)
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


def _lighting():
    path = os.path.join(HERE, "lighting.py")
    ns = {"__name__": "galata_lighting", "__file__": path}
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"), ns)
    return ns


def stand_xy():
    a = math.radians(STAND_AZ)
    return Vector((STAND_DIST * math.sin(a), STAND_DIST * math.cos(a)))


def place_in_street(aim_az=165.0, aim_alt=32.0):
    """In the open galata_street.blend: append Scope50 (once), stand it at (STAND_AZ, STAND_DIST) from the eye on the
    ground (ray-cast), aim it. Nothing is saved."""
    if os.path.normcase(bpy.data.filepath) != os.path.normcase(STREET):
        raise RuntimeError("open galata_street.blend first")
    if COLL not in bpy.data.collections:
        with bpy.data.libraries.load(BLEND, link=False) as (src, dst):
            dst.collections = [COLL]
        bpy.context.scene.collection.children.link(bpy.data.collections[COLL])
    xy = stand_xy()
    dg = bpy.context.evaluated_depsgraph_get()
    scope = set(bpy.data.collections[COLL].all_objects)
    zs = []
    for dx, dy in ((0, 0), (0.3, 0), (-0.3, 0), (0, 0.3), (0, -0.3)):
        origin = Vector((xy.x + dx, xy.y + dy, 3.0))
        hit, loc, nrm, idx, ob, mtx = bpy.context.scene.ray_cast(dg, origin, Vector((0, 0, -1)))
        while hit and ob in scope:
            hit, loc, nrm, idx, ob, mtx = bpy.context.scene.ray_cast(dg, loc + Vector((0, 0, -1e-4)), Vector((0, 0, -1)))
        if hit:
            zs.append(loc.z)
    gz = max(zs) if zs else 0.0
    m = bpy.data.objects["Mount"]
    m.location = (xy.x, xy.y, gz + HEAD_H)
    bpy.data.objects["AzPivot"].rotation_euler = (0, 0, -math.radians(aim_az))
    bpy.data.objects["AltPivot"].rotation_euler = (math.radians(aim_alt), 0, 0)
    bpy.context.view_layer.update()
    return {"mount": [round(c, 3) for c in m.location], "ground_z": round(gz, 4)}


SHOTS = {
    # a: night, from the eye toward the scope (front-left of the default view), lit by the near lamp
    "a": dict(state="night", file="cp-a-night-beside-you.png", lens=18.0, aim=(112.0, 38.0), samples=512,
              cam="eye", target="scope_mid"),
    # b: close-up of focuser + diagonal + eyepiece (daylight, shallow depth of field)
    "b": dict(state="day", file="cp-a-focuser-closeup.png", lens=55.0, aim=(165.0, 32.0), samples=384,
              cam="closeup", target="diagonal", fstop=8.0),
    # c: daylight three-quarter view of the whole telescope
    "c": dict(state="day", file="cp-a-day-three-quarter.png", lens=35.0, aim=(150.0, 28.0), cam_az=228.0, samples=384,
              cam="three_quarter", target="scope_mid"),
}


def _shot_camera(j):
    sc = bpy.context.scene
    cam = bpy.data.objects.get("CPA_Cam")
    if cam is None:
        cam = bpy.data.objects.new("CPA_Cam", bpy.data.cameras.new("CPA_Cam"))
        sc.collection.objects.link(cam)
    cam.data.lens = j["lens"]
    cam.data.sensor_width = 36.0
    cam.data.clip_start = 0.02
    cam.data.dof.use_dof = "fstop" in j
    mount = bpy.data.objects["Mount"].matrix_world.translation
    diag = bpy.data.objects["Diagonal"].matrix_world.translation
    mid = mount + Vector((0, 0, -0.30))
    if j["cam"] == "eye":   # the player's eye, looking a little left of the scope and down 22 deg
        pos = Vector((0.0, 0.0, 1.70))
        a, pitch = math.radians(STAND_AZ + 6.0), math.radians(-22.0)
        tgt = pos + Vector((math.sin(a) * math.cos(pitch), math.cos(a) * math.cos(pitch), math.sin(pitch)))
    elif j["cam"] == "closeup":   # outer side (+X, away from the arm), behind and above the diagonal
        tube = bpy.data.objects["Tube"].matrix_world.to_3x3()
        fwd, side, up = (tube @ Y).normalized(), (tube @ X).normalized(), (tube @ Z).normalized()
        tgt = diag + fwd * 0.055 + up * 0.030
        pos = tgt + side * 0.30 - fwd * 0.16 + up * 0.10
    else:   # three-quarter view from the south-west (the bench stays out of the background), 2.7 m out
        a = math.radians(j["cam_az"])
        pos = mount + Vector((2.7 * math.sin(a), 2.7 * math.cos(a), 0.0))
        pos.z = 1.35
        tgt = mid + Vector((0, 0, 0.12))
    _look(cam, pos, tgt)
    if "fstop" in j:
        cam.data.dof.focus_distance = (tgt - pos).length
        cam.data.dof.aperture_fstop = j["fstop"]
    sc.camera = cam
    return {"cam": [round(c, 3) for c in pos], "target": [round(c, 3) for c in tgt]}


def render_shot(key, scale=100, samples=None, path=None):
    """One CP-A shot, synchronously, in the open street file (lighting.apply(state), Scope50 appended + placed)."""
    j = dict(SHOTS[key])
    sc = bpy.context.scene
    info = {"shot": key, "device": _gpu()}
    _lighting()["apply"](j["state"])
    info.update(place_in_street(*j["aim"]))
    info.update(_shot_camera(j))
    sc.render.engine = "CYCLES"
    sc.cycles.device = "GPU"
    sc.cycles.samples = samples or j["samples"]
    sc.cycles.use_adaptive_sampling = True
    sc.cycles.adaptive_threshold = 0.01
    sc.cycles.use_denoising = True
    sc.cycles.denoiser = "OPTIX"
    sc.render.film_transparent = False
    sc.render.resolution_x, sc.render.resolution_y = 1920, 1080
    sc.render.resolution_percentage = scale
    im = sc.render.image_settings
    im.file_format = "PNG"
    im.color_mode = "RGB"
    im.color_depth = "8"
    path = path or os.path.join(RENDERS, j["file"])
    os.makedirs(os.path.dirname(path), exist_ok=True)
    sc.render.filepath = path
    t0 = time.time()
    bpy.ops.render.render(write_still=True)
    info.update(file=path, s=round(time.time() - t0, 1), samples=sc.cycles.samples, scale=scale)
    return info


def render_start(keys=("a", "b", "c"), scale=100, revert=True, status_path=None):
    """Open galata_street.blend (if clean or already open), render the shots on a timer (MCP calls would time out),
    then revert the street file. Progress: art/renders/telescope/cp-a_status.json."""
    if os.path.normcase(bpy.data.filepath) != os.path.normcase(STREET):
        if bpy.data.is_dirty:
            raise RuntimeError("current file has unsaved changes")
        bpy.ops.wm.open_mainfile(filepath=STREET)
    if bpy.data.is_dirty and COLL not in bpy.data.collections:
        raise RuntimeError("galata_street.blend has unsaved changes; not touching it")
    status_path = status_path or os.path.join(RENDERS, "cp-a_status.json")
    os.makedirs(os.path.dirname(status_path), exist_ok=True)
    queue = list(keys)
    st = {"done": [], "left": list(queue), "error": None, "t0": time.time(), "reverted": False}

    def dump():
        with open(status_path, "w") as f:
            json.dump(st, f, indent=1, default=str)

    def tick():
        try:
            if queue:
                k = queue.pop(0)
                st["running"] = k
                dump()
                st["done"].append(render_shot(k, scale=scale))
                st["left"] = list(queue)
                st["running"] = None
                dump()
                return 0.2
            if revert:
                bpy.ops.wm.revert_mainfile()
                st["reverted"] = True
            st["finished"] = time.time()
            dump()
            return None
        except Exception as ex:  # report and stop; revert so the street file stays as on disk
            import traceback
            st["error"] = traceback.format_exc()
            try:
                if revert:
                    bpy.ops.wm.revert_mainfile()
                    st["reverted"] = True
            except Exception:
                pass
            dump()
            return None

    dump()
    bpy.app.timers.register(tick, first_interval=0.5)
    return {"queued": keys, "status": status_path}


if __name__ == "__main__" and "--" in sys.argv:
    for step in sys.argv[sys.argv.index("--") + 1:]:
        print(step, globals()[step]())
