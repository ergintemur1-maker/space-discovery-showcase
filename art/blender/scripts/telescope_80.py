"""The second telescope: an 80 mm f/11 refractor (880 mm) on a sturdier alt-az mount and steel tripod (Plan 2b, Task 5).

Through the Blender MCP, one step per call:
    p = r"<repo>/art/blender/scripts/telescope_80.py"
    ns = {"__file__": p, "__name__": "scope80"}; exec(open(p, encoding="utf-8").read(), ns)
    ns["build"]()                  # new empty file -> the model, saved as art/blender/telescope_80.blend
    ns["check"]()                  # sizes, hierarchy, closed-shell volumes
    ns["clearance"]()              # the swinging parts against the tripod over a sweep of aims
    ns["export"]()                 # telescope_80.blend -> game/Assets/Art/Telescopes/scope_80.glb
    ns["render_start"](["b", "c"]) # opens galata_street.blend, appends Scope80, renders on a timer, reverts
or headless:  blender.exe -b --python art/blender/scripts/telescope_80.py -- build export

Shares telescope_50.py: that script is run into its own namespace (B) and its generic parts are reused as they are
(Part and the lathe / box / prism / sweep helpers, the materials and paint maps, the 1.25" star diagonal and the three
eyepieces, the accessory tray, the preview set, check / export / street placement / Cycles renders). Its module
constants are re-pointed in that namespace (file names, collection, head height, ...), so its functions work on the
80 mm; telescope_50.py itself is untouched and the 50 mm builds as before.

Real sizes (metres): tube 95 mm, 0.95 long including the dew shield (105 mm); objective 80 mm; 2"-style rack-and-pinion
focuser with a 1.25" adapter; 6x30 finder 0.20 long, body 36 mm; alt-az head with an alt and an az slow-motion cable;
stainless-steel tripod, legs 32 mm (lower sections 25 mm), head 1.15 m above the feet.

Node tree: the same names as the 50 mm (Unity relies on them):

    Mount            empty at the tripod head, 1.15 m above the feet (the GLB root is the ground under the centre)
      Tripod
      AzPivot        az housing + side arm; turns about up
        SlowMotion   alt and az worm blocks, two flexible cables with knobs
        AltPivot     0.24 m above the head: alt hub, dovetail clamp + bar, two tube rings
          Tube       0.130 m right of the arm, 0.07 ahead of the alt axis; optical axis = local +Y (Unity forward)
            DewShield, Objective, SolarFilm (hidden by default), Finder, FinderBracket
            Focuser  (y -0.405: the rear cell's back face)
              FocusKnobL, FocusKnobR
              Diagonal (1.25", the 50 mm's), Eyepiece_ep_25 / _ep_10 / _ep_6 under it

Rest pose as the 50 mm: every node unrotated, tube level, pointing +Y (north); legs at local az 25 / 145 / 265.
"""
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

if "__file__" in globals():
    HERE = os.path.dirname(os.path.abspath(__file__))
elif os.environ.get("STAR_DISCOVERY_REPO"):
    HERE = os.path.join(os.environ["STAR_DISCOVERY_REPO"], "art", "blender", "scripts")
else:
    HERE = os.path.join(os.path.dirname(bpy.data.filepath), "scripts")
REPO = os.environ.get("STAR_DISCOVERY_REPO") or os.path.abspath(os.path.join(HERE, "..", "..", ".."))

# ------------------------------------------------------------------ the 50 mm's script, as a library
BASE_PATH = os.path.join(HERE, "telescope_50.py")
B = {"__file__": BASE_PATH, "__name__": "scope50_base"}
exec(compile(open(BASE_PATH, encoding="utf-8").read(), BASE_PATH, "exec"), B)

Part, rounded, ring_prof, basis, frame = B["Part"], B["rounded"], B["ring_prof"], B["basis"], B["frame"]
X, Y, Z, TAU = B["X"], B["Y"], B["Z"], B["TAU"]
PAINT, ANOD, PLAST, RUB, CHR, ALU, GLASS, FLOCK, FILM = (B[k] for k in (
    "PAINT", "ANOD", "PLAST", "RUB", "CHR", "ALU", "GLASS", "FLOCK", "FILM"))
STEEL = "TS_Steel"
B["MATS"][STEEL] = dict(base=(0.64, 0.64, 0.62), metal=1.0, rough=0.24)   # brushed stainless tripod legs

BLEND = os.path.join(REPO, "art", "blender", "telescope_80.blend")
COLL = "Scope80"

# ------------------------------------------------------------------ real sizes (m)
HEAD_H = 1.15            # tripod head above the feet
PIER_H = 0.25            # steel extension pier on the head: the mount stands on it (the long tube clears the legs)
ALT_H = 0.24             # alt axis above the mount's base (the pier top)
TUBE_X = 0.130           # tube axis right of the az axis
TUBE_SHIFT = 0.07        # tube centre ahead of the alt axis (slid forward in its rings, so the back end clears the legs)
TUBE_R = 0.0475          # tube 95 mm
TUBE_Y0, TUBE_Y1 = -0.388, 0.368
REAR_Y = -0.405          # rear cell back face = focuser seat; the dew shield front is 0.95 ahead of it
DEW_R, DEW_RI, DEW_Y0, DEW_Y1 = 0.0525, 0.0508, 0.345, 0.545    # dew shield 105 mm, 0.20 long
OBJ_R = 0.040            # objective glass 80 mm
RING_Y = 0.115           # tube rings at +-
KNOB_R = 0.016           # focus knobs 32 mm
DRAW_OUT = 0.060         # draw tube out of the focuser body
FINDER_LEN, FINDER_R, FINDER_D, FINDER_Y = 0.20, 0.018, 0.093, -0.100   # 6x30, body 36 mm
FINDER_DIR = Vector((-0.5, 0.0, math.sqrt(0.75)))   # 30 deg left of the top seen from behind (clears the dovetail clamp)
LEG_R, LEG2_R = 0.016, 0.0125   # legs 32 mm, lower sections 25 mm
HINGE_R = 0.074
FOOT_RAD = 0.50
SPREAD_Z = -0.60
CABLE_LEN = 0.30
PAINT_UV = 1.2           # UV units per metre on the paint (tube u 0..0.36, v 0..0.91; shield u 0.42..0.82)

# the shared functions read these from their own namespace
B.update(BLEND=BLEND, COLL=COLL, GLB="scope_80.glb", HEAD_H=HEAD_H, SPREAD_Z=SPREAD_Z,
         RENDERS=os.path.join(REPO, "art", "renders", "telescope"))


# ------------------------------------------------------------------ tripod
def _leg_geom():
    out = []
    for az in B["LEG_AZ"]:
        a = math.radians(az)
        e = Vector((math.sin(a), math.cos(a), 0))
        t = Vector((math.cos(a), -math.sin(a), 0))
        p0 = e * HINGE_R + Vector((0, 0, -0.034))
        p1 = e * FOOT_RAD + Vector((0, 0, -HEAD_H))
        d = (p1 - p0).normalized()
        out.append(dict(az=az, e=e, t=t, p0=p0, p1=p1, d=d, L=(p1 - p0).length))
    return out


def build_tripod(coll, mount):
    P = Part()
    # cast head
    P.lathe(rounded([(0, -0.056, ANOD), (0.050, -0.056, ANOD), (0.060, -0.046, ANOD), (0.060, -0.006, ANOD),
                     (0.057, 0.0, ANOD), (0, 0.0, ANOD)], 0.002, 2), seg=72)
    P.lathe(rounded([(0, -0.064, ANOD), (0.022, -0.064, ANOD), (0.022, -0.054, ANOD), (0, -0.054, ANOD)], 0.002, 2),
            seg=40)
    for g in _leg_geom():
        e, t, d, L = g["e"], g["t"], g["d"], g["L"]
        lug = basis(t, e, Z)
        for sx in (-1, 1):
            x0, x1 = (0.0190, 0.0235) if sx > 0 else (-0.0235, -0.0190)
            P.box(x0, x1, 0.032, 0.090, -0.052, -0.016, ANOD, bev=0.0015, M=lug)
        legf = basis(t, d.cross(t), d, g["p0"])
        P.box(-0.0185, 0.0185, -0.0190, 0.0190, -0.018, 0.064, ANOD, bev=0.0025, M=legf)   # leg top casting
        bolt = basis(e, Z, t, g["p0"])
        P.lathe([(0, -0.0285, CHR), (0.0058, -0.0285, CHR), (0.0058, -0.0240, CHR), (0.0026, -0.0240, CHR),
                 (0.0026, 0.0240, PLAST), (0.0082, 0.0240, PLAST, 1), (0.0082, 0.0315, PLAST, 1),
                 (0.0064, 0.0328, PLAST), (0, 0.0328, PLAST)], seg=36, M=bolt, knurl=(8, 0.0015))
        # upper section (steel, 32 mm), clamp collar + knob, lower section (25 mm), rubber foot
        hc = 0.62 * L
        P.lathe([(0, 0.055, STEEL), (LEG_R, 0.055, STEEL), (LEG_R, hc, STEEL), (0, hc, STEEL)], seg=36,
                M=frame(d, g["p0"]))
        P.lathe(rounded([(0, hc - 0.008, PLAST), (0.0200, hc - 0.008, PLAST), (0.0200, hc + 0.052, PLAST),
                         (0.0140, hc + 0.058, STEEL), (0, hc + 0.058, STEEL)], 0.0025, 2), seg=36, M=frame(d, g["p0"]))
        kn = frame(t, g["p0"] + d * (hc + 0.024))           # clamp knob out to the leg's side
        P.lathe([(0, 0.019, CHR), (0.0030, 0.019, CHR), (0.0030, 0.026, CHR), (0.0105, 0.026, PLAST, 1),
                 (0.0105, 0.038, PLAST, 1), (0.0085, 0.041, PLAST), (0, 0.041, PLAST)], seg=48, M=kn, knurl=(6, 0.0030))
        P.lathe([(0, hc + 0.058, STEEL), (LEG2_R, hc + 0.058, STEEL), (LEG2_R, L - 0.040, STEEL), (0, L - 0.040, STEEL)],
                seg=32, M=frame(d, g["p0"]))
        P.lathe(rounded([(0, L - 0.050, RUB), (0.0170, L - 0.050, RUB), (0.0170, L - 0.005, RUB), (0.0130, L, RUB),
                         (0, L, RUB)], 0.003, 3), seg=32, M=frame(d, g["p0"]))
        # spreader arm (steel strip) to this leg + its clamp ring
        hs = (SPREAD_Z - g["p0"].z) / d.z
        q = g["p0"] + d * hs
        rq = Vector((q.x, q.y, 0)).length
        P.box(-0.0085, 0.0085, 0.016, rq - 0.016, SPREAD_Z - 0.006, SPREAD_Z + 0.006, STEEL, bev=0.0012, M=lug)
        P.lathe(ring_prof(LEG_R - 0.0002, 0.0200, hs - 0.012, hs + 0.012, PLAST), seg=36, M=frame(d, g["p0"]),
                closed=True)
    P.lathe(rounded([(0, SPREAD_Z - 0.015, PLAST), (0.022, SPREAD_Z - 0.015, PLAST), (0.022, SPREAD_Z + 0.015, PLAST),
                     (0, SPREAD_Z + 0.015, PLAST)], 0.002, 2), seg=36)
    B["_tray"](P)                     # the 50 mm's rounded-triangle tray, at this SPREAD_Z
    if PIER_H > 0:                    # extension pier: flanged steel column, bolted to the head
        P.lathe(rounded([(0, 0.0, ANOD), (0.054, 0.0, ANOD), (0.054, 0.012, ANOD), (0.040, 0.016, STEEL),
                         (0.040, PIER_H - 0.016, STEEL), (0.050, PIER_H - 0.012, ANOD), (0.050, PIER_H, ANOD),
                         (0, PIER_H, ANOD)], 0.0018, 2), seg=72)
        for k in range(3):
            a = math.radians(85.0 + 120.0 * k)
            P.lathe([(0, 0.0, CHR), (0.0052, 0.0, CHR), (0.0052, 0.0045, CHR), (0, 0.0050, CHR)], seg=6,
                    M=Matrix.Translation((0.045 * math.sin(a), 0.045 * math.cos(a), 0.012)))
    return P.to_object("Tripod", coll, mount)


# ------------------------------------------------------------------ mount
def build_az(coll, mount):
    P = Part()
    P.lathe(rounded([(0, 0.0, ANOD), (0.058, 0.0, ANOD), (0.058, 0.006, ANOD), (0.052, 0.009, ANOD),
                     (0.052, 0.040, ANOD), (0.047, 0.045, ANOD), (0, 0.045, ANOD)], 0.0015, 2), seg=72)
    # az lock knob, front (+Y)
    P.lathe([(0, 0.050, CHR), (0.0036, 0.050, CHR), (0.0036, 0.060, CHR), (0.0115, 0.060, PLAST, 1),
             (0.0115, 0.075, PLAST, 1), (0.0090, 0.078, PLAST), (0, 0.078, PLAST)], seg=48,
            M=basis(X, -Z, Y, (0, 0, 0.024)), knurl=(12, 0.0014))
    # side arm, rounded top around the alt axis
    P.box(-0.016, 0.016, -0.034, 0.034, 0.038, ALT_H, ANOD, bev=0.004, bseg=3)
    P.lathe(rounded([(0, -0.016, ANOD), (0.034, -0.016, ANOD), (0.034, 0.016, ANOD), (0, 0.016, ANOD)], 0.004, 3),
            seg=64, M=basis(Y, Z, X, (0, 0, ALT_H)))
    # alt lock knob (-X side): six-lobed
    P.lathe([(0, 0.0, CHR), (0.0055, 0.0, CHR), (0.0055, 0.012, CHR), (0.0200, 0.012, PLAST, 1),
             (0.0205, 0.0145, PLAST, 1), (0.0205, 0.028, PLAST, 1), (0.0175, 0.032, PLAST, 1), (0, 0.032, PLAST)],
            seg=72, M=basis(Z, Y, -X, (-0.016, 0, ALT_H)), knurl=(6, 0.0055))
    return P.to_object("AzPivot", coll, mount, loc=(0, 0, PIER_H))


def _cable(P, ctrl, length):
    pts = B["_spline"]([Vector(c) for c in ctrl], length, 0.002)
    ferrule, knob = 0.018, 0.038

    def radius(t):
        if t < ferrule:
            return 0.0046
        if t > length - knob:
            u = (t - (length - knob)) / knob
            return 0.0046 + 0.0056 * min(1.0, u * 6) - 0.0028 * max(0.0, u - 0.85) / 0.15
        return 0.0031 + 0.00025 * math.cos(TAU * t / 0.004)

    def mat(t):
        return CHR if t < ferrule else (PLAST if t > length - knob else RUB)

    P.path_tube(pts, radius, mat, seg=20)


def build_slow_motion(coll, az):
    P = Part()
    # alt worm block on the arm's back, its cable hanging back and a little left
    za = ALT_H - 0.060
    P.box(-0.012, 0.012, -0.050, -0.033, za - 0.010, ALT_H - 0.032, ANOD, bev=0.0018)
    _cable(P, [(-0.0, -0.046, za), (-0.0, -0.054, za), (-0.004, -0.074, za - 0.010), (-0.012, -0.094, za - 0.040),
               (-0.020, -0.112, za - 0.090), (-0.028, -0.126, za - 0.150), (-0.034, -0.136, za - 0.210),
               (-0.038, -0.142, za - 0.270), (-0.040, -0.146, za - 0.340)], CABLE_LEN)
    # az worm block on the housing's back, its cable out and down a little right
    P.box(-0.013, 0.013, -0.074, -0.050, 0.010, 0.036, ANOD, bev=0.0018)
    _cable(P, [(0.0, -0.070, 0.022), (0.0, -0.080, 0.022), (0.004, -0.100, 0.016), (0.010, -0.124, -0.006),
               (0.018, -0.148, -0.046), (0.026, -0.168, -0.096), (0.032, -0.182, -0.150), (0.036, -0.190, -0.210),
               (0.038, -0.194, -0.280)], CABLE_LEN)
    return P.to_object("SlowMotion", coll, az, fix_normals=True)


def build_alt(coll, az):
    P = Part()
    P.lathe(rounded([(0, 0.016, ANOD), (0.030, 0.016, ANOD), (0.030, 0.040, ANOD), (0, 0.040, ANOD)], 0.0025, 2),
            seg=64, M=basis(Y, Z, X))
    # dovetail clamp, its knob underneath, the dovetail bar
    P.box(0.040, 0.060, -0.055, 0.055, -0.030, 0.030, ANOD, bev=0.003, bseg=3)
    P.lathe([(0, 0.0, CHR), (0.0030, 0.0, CHR), (0.0030, 0.010, CHR), (0.0115, 0.010, PLAST, 1),
             (0.0115, 0.024, PLAST, 1), (0.0092, 0.027, PLAST), (0, 0.027, PLAST)], seg=48,
            M=basis(X, -Y, -Z, (0.051, 0.034, -0.030)), knurl=(10, 0.0012))   # under the clamp: the finder rides above
    P.box(0.060, 0.068, -0.170, 0.170, -0.021, 0.021, ANOD, bev=0.0015)
    for yb in (-0.150, 0.150):     # bar end screws
        P.lathe([(0, 0.0, CHR), (0.0042, 0.0, CHR), (0.0042, 0.0025, CHR), (0, 0.0030, CHR)], seg=24,
                M=basis(Y, Z, X, (0.068, yb, 0)))
    for yc in (-RING_Y, RING_Y):
        P.box(0.066, TUBE_X - 0.051, yc - 0.010, yc + 0.010, -0.011, 0.011, ANOD, bev=0.0015)
        P.lathe(ring_prof(TUBE_R + 0.0002, 0.0535, -0.0085, 0.0085, ANOD, rad=0.0012), seg=96,
                M=basis(Z, X, Y, (TUBE_X, yc, 0)), closed=True)
        P.box(TUBE_X + 0.050, TUBE_X + 0.065, yc - 0.0085, yc + 0.0085, -0.0085, 0.0085, ANOD, bev=0.0012)
        P.lathe([(0, 0.0, CHR), (0.0022, 0.0, CHR), (0.0022, 0.014, CHR), (0.0072, 0.014, CHR, 1),
                 (0.0072, 0.020, CHR, 1), (0.0056, 0.0218, CHR), (0, 0.0218, CHR)], seg=40,
                M=Matrix.Translation((TUBE_X + 0.0585, yc, 0.0085)), knurl=(12, 0.0007))
    return P.to_object("AltPivot", coll, az, loc=(0, 0, ALT_H))


# ------------------------------------------------------------------ optical tube
def build_tube(coll, alt):
    tf = basis(Z, X, Y)
    P = Part()
    P.lathe([(0, TUBE_Y0, FLOCK), (TUBE_R, TUBE_Y0, PAINT), (TUBE_R, TUBE_Y1, FLOCK), (0, TUBE_Y1, FLOCK)], seg=128,
            M=tf, uv=(0.0, 0.0, PAINT_UV, TUBE_R, TUBE_Y0))
    P.lathe(rounded([(0, REAR_Y, ANOD), (0.0495, REAR_Y, ANOD), (0.0495, -0.384, ANOD), (0, -0.384, ANOD)], 0.0018, 2),
            seg=128, M=tf)
    P.lathe(ring_prof(OBJ_R, 0.0505, 0.360, 0.405, ANOD, rad=0.0009), seg=128, M=tf, closed=True)
    tube = P.to_object("Tube", coll, alt, loc=(TUBE_X, TUBE_SHIFT, 0))

    D = Part()
    D.lathe(rounded([(DEW_RI, DEW_Y0, FLOCK), (DEW_R, DEW_Y0, PAINT), (DEW_R, DEW_Y1, PAINT), (DEW_RI, DEW_Y1, FLOCK)],
                    0.0008, 3), seg=128, M=tf, closed=True, uv=(0.42, 0.0, PAINT_UV, DEW_R, DEW_Y0))
    D.to_object("DewShield", coll, tube)

    O = Part()
    O.lathe([(0, 0.392, GLASS), (OBJ_R, 0.392, GLASS), (OBJ_R, 0.3965, GLASS), (0.032, 0.3976, GLASS),
             (0.019, 0.3985, GLASS), (0, 0.3990, GLASS)], seg=128, M=tf)
    O.to_object("Objective", coll, tube)

    S = Part()   # full-aperture solar filter cap over the dew shield front
    S.lathe(rounded([(0.0530, 0.515, PLAST), (0.0558, 0.515, PLAST), (0.0558, 0.5575, PLAST),
                     (0.0420, 0.5575, PLAST), (0.0420, 0.5555, PLAST), (0.0530, 0.5555, PLAST)], 0.0007, 2), seg=128,
            M=tf, closed=True)
    rng = np.random.default_rng(80)
    prof = [(0.0, 0.5565, FILM)] + [(0.0420 * k / 10, 0.5565, FILM) for k in range(1, 11)]
    start = len(S.bm.verts)
    S.lathe(list(reversed(prof)), seg=80, M=tf)
    S.bm.verts.ensure_lookup_table()
    for v in S.bm.verts[start:]:
        rr = math.hypot(v.co.x, v.co.z)
        if rr < 0.041:
            v.co.y += float(rng.normal(0, 0.00022)) * (1 - rr / 0.0420)
    S.to_object("SolarFilm", coll, tube).hide_render = True
    return tube


def _knob_prof(r, s):
    """The 50 mm's focus knob profile at radius r, lengths x s (walks from the outer face in to the shaft)."""
    return [(0, -0.0160 * s, CHR), (0.0058 * s, -0.0160 * s, CHR), (0.0068 * s, -0.0157 * s, PLAST),
            (r - 0.0004, -0.0150 * s, PLAST, 1), (r, -0.0145 * s, PLAST, 1), (r, -0.0055 * s, PLAST, 1),
            (r - 0.0005, -0.0048 * s, PLAST, 1), (0.0090 * s, -0.0042 * s, PLAST), (0.0060 * s, -0.0040 * s, ANOD),
            (0.0060 * s, 0.0, ANOD), (0, 0.0, ANOD)]


def build_focuser(coll, tube):
    """2"-style rack-and-pinion: wide body + flange on the rear cell, 2" draw tube with a compression holder, and a
    1.25" adapter in it holding the diagonal. Returns (focuser, y of the adapter's back face)."""
    yf = basis(Z, X, Y)
    P = Part()
    P.lathe(rounded([(0.0300, -0.075, ANOD), (0.0360, -0.075, ANOD), (0.0360, -0.014, ANOD), (0.0490, -0.011, ANOD),
                     (0.0490, -0.0005, ANOD), (0.0300, -0.0005, ANOD)], 0.0012, 2), seg=96, M=yf, closed=True)
    hy0, hy1, hz = -0.072, -0.014, -0.042     # rack housing, pinion height
    P.box(-0.020, 0.020, hy0, hy1, -0.054, -0.026, ANOD, bev=0.0022, bseg=3)
    y_end = -0.075 - DRAW_OUT
    P.lathe(ring_prof(0.0272, 0.0292, y_end, -0.040, ANOD, rad=0.0004), seg=96, M=yf, closed=True)
    P.box(-0.0042, 0.0042, y_end + 0.003, -0.040, -0.0312, -0.0286, ALU)
    ty = y_end + 0.004
    while ty < -0.074:
        P.box(-0.0042, 0.0042, ty, ty + 0.0009, -0.0328, -0.0310, ALU)
        ty += 0.0018
    # 2" compression holder, its thumbscrew
    P.lathe(ring_prof(0.0262, 0.0335, y_end - 0.016, y_end + 0.002, ANOD, rad=0.0012), seg=96, M=yf, closed=True)
    P.lathe([(0, 0.0325, CHR), (0.0020, 0.0325, CHR), (0.0020, 0.0390, CHR), (0.0062, 0.0390, CHR, 1),
             (0.0062, 0.0455, CHR, 1), (0.0048, 0.0470, CHR), (0, 0.0470, CHR)], seg=40,
            M=Matrix.Translation((0, y_end - 0.008, 0)), knurl=(12, 0.0006))
    # 1.25" adapter: flange on the holder, body, bore; its thumbscrew
    y_a = y_end - 0.046
    P.lathe(rounded([(0.0162, y_a, ANOD), (0.0195, y_a, ANOD), (0.0205, y_a + 0.001, ANOD),
                     (0.0205, y_end - 0.020, ANOD), (0.0300, y_end - 0.020, ANOD), (0.0300, y_end - 0.016, ANOD),
                     (0.0162, y_end - 0.016, ANOD)], 0.0007, 2), seg=72, M=yf, closed=True)
    P.lathe([(0, 0.0195, CHR), (0.0016, 0.0195, CHR), (0.0016, 0.0255, CHR), (0.0048, 0.0255, CHR, 1),
             (0.0048, 0.0305, CHR, 1), (0.0036, 0.0318, CHR), (0, 0.0318, CHR)], seg=40,
            M=Matrix.Translation((0, y_a + 0.012, 0)), knurl=(12, 0.0005))
    # pinion shaft, focus lock screw under the housing
    P.lathe([(0, -0.024, CHR), (0.0030, -0.024, CHR), (0.0030, 0.024, CHR), (0, 0.024, CHR)], seg=24,
            M=basis(Y, Z, X, (0, -0.043, hz)))
    P.lathe([(0, 0.0, CHR), (0.0018, 0.0, CHR), (0.0018, 0.007, CHR), (0.0055, 0.007, PLAST, 1),
             (0.0055, 0.014, PLAST, 1), (0, 0.014, PLAST)], seg=32, M=basis(Y, X, -Z, (0, -0.024, -0.054)),
            knurl=(10, 0.0007))
    foc = P.to_object("Focuser", coll, tube, loc=(0, REAR_Y, 0))

    knob = _knob_prof(KNOB_R, 1.25)
    for name, sx in (("FocusKnobL", -1), ("FocusKnobR", 1)):
        K = Part()
        prof = knob if sx < 0 else [(p[0], -p[1]) + tuple(p[2:]) for p in reversed(knob)]
        if sx > 0:  # reversed walk: each segment's material belongs to its start point
            prof = [(p[0], p[1], prof[min(i + 1, len(prof) - 1)][2]) + tuple(p[3:]) for i, p in enumerate(prof)]
        K.lathe(prof, seg=120, M=basis(Y, Z, X), knurl=(30, 0.0010))
        K.to_object(name, coll, foc, loc=(sx * 0.020, -0.043, hz))
    return foc, y_a


def build_finder(coll, tube):
    """6x30 straight-through finder: the 50 mm's 5x24 profile, radii x 1.2, length 0.20; two-ring bracket."""
    s, a = FINDER_R / 0.015, FINDER_LEN / 0.17
    L2 = FINDER_LEN / 2
    prof = [(0, -L2 + 0.0012 * s, GLASS), (0.0040 * s, -L2 + 0.0010 * s, GLASS), (0.0046 * s, -L2 + 0.0008 * s, RUB),
            (0.0052 * s, -L2, RUB), (0.0108 * s, -L2, RUB), (0.0118 * s, -L2 + 0.0015 * s, RUB),
            (0.0118 * s, -L2 + 0.010 * s, RUB), (0.0108 * s, -L2 + 0.011 * s, ANOD),
            (0.0113 * s, -L2 + 0.0115 * s, PLAST, 1), (0.0113 * s, -L2 + 0.0215 * s, PLAST, 1),
            (0.0106 * s, -L2 + 0.022 * s, ANOD), (0.0106 * s, -0.058 * a, ANOD), (FINDER_R, -0.050 * a, ANOD),
            (FINDER_R, 0.058 * a, ANOD), (0.0170 * s, 0.062 * a, ANOD), (0.0170 * s, L2 - 0.0005 * s, ANOD),
            (0.0164 * s, L2, ANOD), (0.0136 * s, L2, ANOD), (0.0128 * s, L2 - 0.0015 * s, ANOD),
            (0.0122 * s, L2 - 0.0040 * s, GLASS), (0.0060 * s, L2 - 0.0034 * s, GLASS), (0, L2 - 0.0032 * s, GLASS)]
    P = Part()
    P.lathe(prof, seg=72, M=basis(Z, X, Y), knurl=(30, 0.0007))
    P.to_object("Finder", coll, tube, loc=FINDER_DIR * FINDER_D + Y * FINDER_Y)

    Bk = Part()
    o = FINDER_DIR
    p = Y.cross(o)
    base = basis(p, Y, o, o * TUBE_R + Y * FINDER_Y)
    Bk.box(-0.0100, 0.0100, -0.052, 0.052, -0.0015, 0.0038, ANOD, bev=0.0014)
    for yb in (-0.043, 0.043):
        Bk.lathe([(0, 0.0038, CHR), (0.0036, 0.0038, CHR), (0.0032, 0.0056, CHR), (0, 0.0062, CHR)], seg=24,
                 M=base @ Matrix.Translation((0, yb, 0)))
    ring_c = FINDER_D - TUBE_R
    r_in, r_out = 0.0222, 0.0262
    for yr in (-0.035, 0.035):
        Bk.box(-0.0060, 0.0060, yr - 0.0048, yr + 0.0048, 0.0034, ring_c - 0.0245, ANOD, bev=0.0012, M=base)
        Bk.lathe(ring_prof(r_in, r_out, -0.0048, 0.0048, ANOD, rad=0.0009), seg=64,
                 M=base @ basis(X, Z, -Y, (0, yr, ring_c)), closed=True)
        for ang in (0.0, 120.0, 240.0):
            t = math.radians(ang)
            dirv = (math.cos(t) * o + math.sin(t) * p).normalized()
            centre = o * FINDER_D + Y * (FINDER_Y + yr)
            Bk.lathe([(0, FINDER_R, CHR), (0.0017, FINDER_R, CHR), (0.0017, 0.0350, CHR), (0.0047, 0.0350, CHR, 1),
                      (0.0047, 0.0402, CHR, 1), (0.0036, 0.0414, CHR), (0, 0.0414, CHR)], seg=24,
                     M=frame(dirv, centre), knurl=(12, 0.0006))
    Bk.to_object("FinderBracket", coll, tube)


# ------------------------------------------------------------------ build / check / export / renders
def build():
    """Fresh empty file -> the 80 mm in collection Scope80; saves art/blender/telescope_80.blend."""
    import time
    t0 = time.time()
    bpy.ops.wm.read_homefile(use_empty=True)
    sc = bpy.context.scene
    sc.unit_settings.system = "METRIC"
    sc.unit_settings.scale_length = 1.0
    B["make_materials"]()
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
    foc, y_a = build_focuser(coll, tube)
    B["DIAG_Y"] = y_a - 0.0315          # the diagonal's nose ring against the adapter's back face
    diag = B["build_diagonal"](coll, foc)
    B["build_eyepieces"](coll, diag)
    build_finder(coll, tube)
    B["_preview_setup"]()
    cam = bpy.data.objects["PreviewCam"]
    B["_look"](cam, Vector((2.0, -2.1, 1.6)), Vector((0.06, 0.0, 1.05)))
    for m in list(bpy.data.meshes):
        if m.users == 0:
            bpy.data.meshes.remove(m)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND, compress=True)
    return {"saved": BLEND, "s": round(time.time() - t0, 1), "objects": len(coll.all_objects)}


def _radius_by_mat(ob, mat, lo=None, hi=None):
    """Largest distance from the optical axis (local Y) of the faces with that material, between y lo..hi."""
    me = ob.data
    mi = [m.name for m in me.materials].index(mat)
    r = 0.0
    for p in me.polygons:
        if p.material_index != mi:
            continue
        for i in p.vertices:
            c = me.vertices[i].co
            if (lo is None or c.y >= lo) and (hi is None or c.y <= hi):
                r = max(r, math.hypot(c.x, c.z))
    return r


def check():
    out = B["check"]()
    tube, dew, fnd = (bpy.data.objects[n] for n in ("Tube", "DewShield", "Finder"))
    out["tube_diam"] = round(2 * _radius_by_mat(tube, PAINT), 4)
    out["dew_diam"] = round(2 * _radius_by_mat(dew, PAINT), 4)
    out["objective_diam"] = round(bpy.data.objects["Objective"].dimensions.x, 4)
    out["finder_len"] = round(fnd.dimensions.y, 4)
    out["finder_body_diam"] = round(2 * _radius_by_mat(fnd, ANOD, -0.07, 0.07), 4)
    tri = bpy.data.objects["Tripod"]
    out["leg_diam"] = round(2 * LEG_R, 4)
    out["tripod_materials"] = [m.name for m in tri.data.materials]
    out["foot_radius"] = round(max(math.hypot(*(tri.matrix_world @ v.co).xy) for v in tri.data.vertices
                                   if (tri.matrix_world @ v.co).z < 0.01), 3)
    return out


SWING = ("SlowMotion", "Tube", "DewShield", "Focuser", "FocusKnobL", "FocusKnobR", "Diagonal", "Eyepiece_ep_25",
         "Finder", "FinderBracket")
_MESH = {}


def _bvh(ob):
    """World-space BVH of ob's mesh as it stands (local vertices cached)."""
    if ob.name not in _MESH:
        me = ob.data
        co = np.empty(len(me.vertices) * 3, np.float64)
        me.vertices.foreach_get("co", co)
        _MESH[ob.name] = (co.reshape(-1, 3), [tuple(p.vertices) for p in me.polygons])
    co, polys = _MESH[ob.name]
    m = np.array(ob.matrix_world)
    w = co @ m[:3, :3].T + m[:3, 3]
    return BVHTree.FromPolygons(w.tolist(), polys)


def clearance(alts=(-5.0, 0.0, 30.0, 55.0, 60.0, 65.0, 70.0, 75.0, 80.0, 85.0, 88.0), azs=range(0, 120, 10)):
    """Aims where a swinging part (tube side, the 25 mm eyepiece) touches the tripod or the az housing/arm. The legs
    repeat every 120 deg, so az 0..120 covers every aim. The pose is reset after."""
    _MESH.clear()
    az, alt = bpy.data.objects["AzPivot"], bpy.data.objects["AltPivot"]
    fixed = _bvh(bpy.data.objects["Tripod"])
    hits = []
    for a in alts:
        for z in azs:
            az.rotation_euler = (0, 0, -math.radians(z))
            alt.rotation_euler = (math.radians(a), 0, 0)
            bpy.context.view_layer.update()
            arm = _bvh(az)
            for n in SWING:
                t = _bvh(bpy.data.objects[n])
                if t.overlap(fixed):
                    hits.append((a, z, n, "Tripod"))
                if n != "SlowMotion" and t.overlap(arm):   # the worm blocks sit on the arm
                    hits.append((a, z, n, "AzPivot"))
    az.rotation_euler = (0, 0, 0)
    alt.rotation_euler = (0, 0, 0)
    bpy.context.view_layer.update()
    return {"poses": len(alts) * len(azs), "hits": hits[:40], "n_hits": len(hits)}


def export(path=None):
    return B["export"](path)


B["SHOTS"] = {
    "a": dict(state="night", file="cp-b-80-night-beside-you.png", lens=18.0, aim=(112.0, 38.0), samples=512,
              cam="eye", target="scope_mid"),
    "b": dict(state="day", file="cp-b-80-focuser-closeup.png", lens=55.0, aim=(165.0, 32.0), samples=384,
              cam="closeup", target="diagonal", fstop=8.0),
    "c": dict(state="day", file="cp-b-80-day-three-quarter.png", lens=24.0, aim=(150.0, 28.0), cam_az=228.0,
              samples=384, cam="three_quarter", target="scope_mid"),
}


def render_start(keys=("b", "c"), scale=100, revert=True):
    return B["render_start"](keys, scale=scale, revert=revert,
                             status_path=os.path.join(B["RENDERS"], "cp-b-80_status.json"))


if __name__ == "__main__" and "--" in sys.argv:
    for step in sys.argv[sys.argv.index("--") + 1:]:
        print(step, globals()[step]())
