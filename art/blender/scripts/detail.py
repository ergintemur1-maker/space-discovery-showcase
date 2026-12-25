"""Facade and street detail for the Galata street (Plan 2a, Task 3).

Builds on blockout.py without changing its massing. Run the whole pipeline
with build_scene.py; by hand:
    nb = {}; exec(open(r"<repo>/art/blender/scripts/blockout.py").read(), nb)
    nd = {}; exec(open(r"<repo>/art/blender/scripts/detail.py").read(), nd)
    nb["DETAIL"] = nd["Detailer"](nb); nb["build"]()

blockout.make_lot calls Detailer.decorate(bm, P) for every house, in the
house's local frame: X along the facade, Y into the house (front wall at
y = 0), Z up from the ground at the facade centre. decorate() models the
front walls with real openings (reveals, frames, glass), stone surrounds,
cornice detail, cumba bay windows, balconies with iron railings, shutters,
roll-down shop shutters, doors and drainpipes. post() rebuilds the Galata
Tower with masonry detail (same profile), adds cables (thin=True), bollards
and UVs. All randomness is seeded per house name (crc32), so it never
touches the layout rng in blockout.py.

Mesh attributes for the shaders:
  wrand (face)  0..1 random per window / door / shutter (Task 4 lights some
                windows by thresholding it on material Glass)
  dirt  (point) 1 under window sills fading to 0 1.6 m lower (rain streaks)
"""
import bpy
import bmesh
import math
import random
import zlib
from mathutils import Vector, Matrix

SEED = 2611

# material slots of every house mesh
LOT_MATS = ["<facade>", "Trim", "Roof", "Window", "Glass", "FrameWood", "CumbaWood", "Iron",
            "ShopShutter", "ShutterWood", "DoorWood", "Pipe", "Ashlar", "Pot", "Plant", "Plastic"]
(M_FACADE, M_TRIM, M_ROOF, M_WIN, M_GLASS, M_FRAME, M_CUMBA, M_IRON, M_SHOP, M_SHUT,
 M_DOOR, M_PIPE, M_ASHLAR, M_POT, M_PLANT, M_PLASTIC) = range(16)

PLACEHOLDER_RGB = {
    "Glass": (0.03, 0.035, 0.04), "FrameWood": (0.7, 0.68, 0.62), "CumbaWood": (0.45, 0.4, 0.33),
    "Iron": (0.03, 0.03, 0.03), "ShopShutter": (0.4, 0.4, 0.4), "ShutterWood": (0.25, 0.3, 0.25),
    "DoorWood": (0.2, 0.12, 0.07), "Pipe": (0.3, 0.3, 0.3), "Pot": (0.5, 0.25, 0.15),
    "Plant": (0.08, 0.15, 0.05), "TowerCap": (0.1, 0.12, 0.15), "Concrete": (0.5, 0.5, 0.5),
    "Cable": (0.02, 0.02, 0.02), "Kerb": (0.55, 0.55, 0.53), "Ashlar": (0.7, 0.68, 0.64),
    "Plastic": (0.8, 0.8, 0.78),
}

# Beyoğlu facade colours (sRGB): ochre, salmon, pale yellow, faded rose,
# grey-blue, mint, cream, terracotta, warm grey, faded peach
PLASTER_SRGB = ["#cda56a", "#d29a7e", "#e3cf98", "#c98e88", "#a6adb0", "#b0bba8", "#e4d8c0",
                "#b97a5a", "#bdb7ab", "#dbb595", "#cfc6a2", "#b5a48a"]
STONE_SRGB = ["#e6dfd2", "#ddd3c2", "#d6d0c6", "#e0d6c4"]
CUMBA_SRGB = ["#8a6a4a", "#6d5038", "#9c8f7c", "#c8c0b0", "#7c8579", "#a08060", "#5a4a3c"]
SHUTTER_SRGB = ["#4b5e4a", "#5d4636", "#6c7a80", "#d8d2c6", "#3f4a52", "#7a5a3a"]
FRAME_SRGB = ["#e8e4da", "#d9d0bd", "#5a4030", "#3e4a40", "#8a8a84", "#ece9e2"]


def srgb(h):
    h = h.lstrip("#")
    c = [int(h[i:i + 2], 16) / 255.0 for i in (0, 2, 4)]
    return tuple(x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c)


class Detailer:
    def __init__(self, nb):
        self.B = nb
        self.GF = nb["GF"]
        self.FL = nb["FL"]
        self.stats = {"windows": 0, "cumba": 0, "balconies": 0, "shops": 0, "doors": 0,
                      "pipes": 0, "shutters": 0}

    # ------------------------------------------------------------ helpers
    def mats(self, facade_name):
        B = self.B
        out = []
        for n in LOT_MATS:
            if n == "<facade>":
                n = facade_name
            if n not in B["MATS"]:
                B["mat"](n, PLACEHOLDER_RGB.get(n, (0.5, 0.5, 0.5)))
            out.append(B["MATS"][n])
        return out

    def box(self, x0, x1, y0, y1, z0, z1, mi, wr=0.0, skip=()):
        if x1 < x0:
            x0, x1 = x1, x0
        if y1 < y0:
            y0, y1 = y1, y0
        if z1 < z0:
            z0, z1 = z1, z0
        fs = self.B["add_box"](self.bm, x0, x1, y0, y1, z0, z1, mi, skip=skip)
        for f in fs:
            f[self.WR] = wr
        return fs

    def face(self, pts, mi, want, wr=0.0):
        vs = [self.bm.verts.new(p) for p in pts]
        f = self.bm.faces.new(vs)
        f.normal_update()
        if f.normal.dot(want) < 0:
            f.normal_flip()
        f.material_index = mi
        f[self.WR] = wr
        return f

    def cyl(self, r1, r2, z0, z1, mi, segs, cx, cy):
        before = set(self.bm.faces)
        self.B["add_cyl"](self.bm, r1, r2, z0, z1, mi, segs=segs, center=(cx, cy))
        return [f for f in self.bm.faces if f not in before]

    # a plane in house space: point(u, v, w) = o + U*u + V*v - N*w (w = depth into the wall)
    @staticmethod
    def plane(o, U, N):
        return (Vector(o), Vector(U), Vector((0, 0, 1)), Vector(N))

    @staticmethod
    def P(pl, u, v, w=0.0):
        o, U, V, N = pl
        return o + U * u + V * v - N * w

    def pbox(self, pl, u0, u1, v0, v1, w0, w1, mi, wr=0.0):
        a, b = self.P(pl, u0, v0, w0), self.P(pl, u1, v1, w1)
        return self.box(a.x, b.x, a.y, b.y, a.z, b.z, mi, wr)

    # ------------------------------------------------------------ walls with openings
    def wall(self, pl, u0, u1, v0, v1, holes, mi_fn, dirt_holes=(), eave=0.0):
        """Wall rectangle with rectangular holes. holes: (u0, u1, v0, v1).
        eave > 0: rain staining running down from the top edge (dirt up to eave)."""
        us = {round(u0, 3), round(u1, 3)}
        vs = {round(v0, 3), round(v1, 3)}
        if eave:
            vs.add(round(v1 - 2.6, 3))
        for h in holes:
            us.update((round(h[0], 3), round(h[1], 3)))
            vs.update((round(h[2], 3), round(h[3], 3)))
        for h in dirt_holes:
            vs.add(round(h[2] - 1.6, 3))
        us = sorted(u for u in us if u0 - 1e-6 <= u <= u1 + 1e-6)
        vs = sorted(v for v in vs if v0 - 1e-6 <= v <= v1 + 1e-6)

        def merge(xs):
            out = []
            for x in xs:
                if not out or x - out[-1] > 0.015:
                    out.append(x)
            return out
        us, vs = merge(us), merge(vs)
        cache = {}

        def vert(i, j):
            k = (i, j)
            if k not in cache:
                v = self.bm.verts.new(self.P(pl, us[i], vs[j]))
                d = 0.0
                for h in dirt_holes:
                    if h[0] - 0.02 <= us[i] <= h[1] + 0.02 and h[2] - 1.62 <= vs[j] <= h[2] + 0.02:
                        d = max(d, min(1.0, (vs[j] - (h[2] - 1.6)) / 1.6))
                if eave and vs[j] > v1 - 2.61:
                    d = max(d, eave * (vs[j] - (v1 - 2.6)) / 2.6)
                v[self.DIRT] = d
                cache[k] = v
            return cache[k]
        N = pl[3]
        for i in range(len(us) - 1):
            for j in range(len(vs) - 1):
                cu, cv = (us[i] + us[i + 1]) / 2, (vs[j] + vs[j + 1]) / 2
                if any(h[0] < cu < h[1] and h[2] < cv < h[3] for h in holes):
                    continue
                f = self.bm.faces.new((vert(i, j), vert(i + 1, j), vert(i + 1, j + 1), vert(i, j + 1)))
                f.normal_update()
                if f.normal.dot(N) < 0:
                    f.normal_flip()
                f.material_index = mi_fn(cv)
                f[self.WR] = 0.0

    def reveal(self, pl, u0, u1, v0, v1, d, mi, wr=0.0):
        P = self.P
        U, V = pl[1], pl[2]
        self.face([P(pl, u0, v0, 0), P(pl, u1, v0, 0), P(pl, u1, v0, d), P(pl, u0, v0, d)], mi, V, wr)
        self.face([P(pl, u0, v1, 0), P(pl, u1, v1, 0), P(pl, u1, v1, d), P(pl, u0, v1, d)], mi, -V, wr)
        self.face([P(pl, u0, v0, 0), P(pl, u0, v1, 0), P(pl, u0, v1, d), P(pl, u0, v0, d)], mi, U, wr)
        self.face([P(pl, u1, v0, 0), P(pl, u1, v1, 0), P(pl, u1, v1, d), P(pl, u1, v0, d)], mi, -U, wr)

    def sash(self, pl, u0, u1, v0, v1, d, wr, fw=0.07, transom=0.72, panes=None):
        """Frame + glass at depth d inside an opening."""
        P = self.P
        N = pl[3]
        self.face([P(pl, u0, v0, d), P(pl, u1, v0, d), P(pl, u1, v1, d), P(pl, u0, v1, d)], M_GLASS, N, wr)
        a, b = d - 0.075, d - 0.005
        self.pbox(pl, u0, u1, v0, v0 + fw, a, b, M_FRAME, wr)
        self.pbox(pl, u0, u1, v1 - fw, v1, a, b, M_FRAME, wr)
        self.pbox(pl, u0, u0 + fw, v0, v1, a, b, M_FRAME, wr)
        self.pbox(pl, u1 - fw, u1, v0, v1, a, b, M_FRAME, wr)
        W, H = u1 - u0, v1 - v0
        if transom:
            vt = v0 + H * transom
            self.pbox(pl, u0, u1, vt - 0.03, vt + 0.03, a, b, M_FRAME, wr)
        else:
            vt = v1
        if W > 0.7:
            um = (u0 + u1) / 2
            self.pbox(pl, um - 0.03, um + 0.03, v0, vt, a + 0.01, b, M_FRAME, wr)
        if panes:   # extra glazing bars (cumba, older sashes)
            for k in range(1, panes):
                vv = v0 + (vt - v0) * k / panes
                self.pbox(pl, u0, u1, vv - 0.012, vv + 0.012, a + 0.02, b - 0.01, M_FRAME, wr)

    def louvre(self, pl, u0, u1, v0, v1, w0, w1, wr):
        """A closed louvred shutter pair."""
        um = (u0 + u1) / 2
        self.pbox(pl, u0, um - 0.006, v0, v1, w0, w1, M_SHUT, wr)
        self.pbox(pl, um + 0.006, u1, v0, v1, w0, w1, M_SHUT, wr)
        self.stats["shutters"] += 1

    # ------------------------------------------------------------ the house
    def decorate(self, bm, P):
        self.bm = bm
        self.WR = bm.faces.layers.float.new("wrand")
        self.DIRT = bm.verts.layers.float.new("dirt")
        name = P["name"]
        r = random.Random(zlib.crc32(name.encode()) ^ SEED)
        self.r = r
        GF, FL = self.GF, self.FL
        w2 = P["width"] / 2
        n, top_floor, h_main = P["n"], P["top_floor"], P["h_main"]
        far = name.startswith("Town")

        # style
        roll = r.random()
        style = "stone" if roll < 0.2 else ("ornate" if roll < 0.55 else "plain")
        facade = "Facade_C" if style == "stone" else ("Facade_A" if r.random() < 0.55 else "Facade_B")
        self.acs = 0
        shutters = style == "plain" and r.random() < 0.55
        P.update({"style": style, "facade": facade, "shutters": shutters})

        def gz(x):
            t = (x + w2) / (2 * w2)
            return P["g_left"] + (P["g_right"] - P["g_left"]) * t

        front = self.plane((0, 0, 0), (1, 0, 0), (0, -1, 0))
        bays = [(cx - bw / 2, cx + bw / 2) for cx, bw in P["bays"]]

        def in_bay(a, b, pad=0.0):
            return any(a < y1 + pad and x0 - pad < b for x0, y1 in bays)

        # ---- upper floor windows (same grid as the block-out)
        cols = max(1, int((2 * w2 - 1.2) / 2.3))
        pitch = (2 * w2) / cols
        xs = [-w2 + pitch * (i + 0.5) for i in range(cols)]
        WW = 1.05
        xs = [x for x in xs if not in_bay(x - WW / 2, x + WW / 2, 0.2)]
        # balconies: which floors, single or full width
        balc = {}
        p_balc = 0.55 if style in ("ornate", "stone") else 0.3
        if top_floor >= 1 and xs and r.random() < p_balc:
            floors = [1] if r.random() < 0.6 else list(range(1, top_floor + 1))
            if r.random() < 0.3 and top_floor >= 2:
                floors = [1, 2]
            kind = "full" if (len(xs) >= 2 and not bays and r.random() < 0.6) else "single"
            for f in floors:
                balc[f] = kind
        holes, dirt = [], []
        wins = []
        for f in range(1, top_floor + 1):
            zf = GF + FL * (f - 1)
            for x in xs:
                door = f in balc
                v0 = zf + (0.08 if door else 0.85)
                v1 = zf + 2.85
                wins.append((x - WW / 2, x + WW / 2, v0, v1, f, door))
        # setback top floor (its own wall at y = 1.8)
        sb_wins = []
        if P["setback"]:
            zf = h_main
            sw2 = w2 - 0.3
            c2 = max(1, int((2 * sw2 - 1.2) / 2.3))
            p2 = (2 * sw2) / c2
            for i in range(c2):
                x = -sw2 + p2 * (i + 0.5)
                sb_wins.append((x - 0.55, x + 0.55, zf + 0.1, zf + 2.6, n, True))

        # ---- ground floor: shops and one entrance
        gwins = []
        nb = max(1, int(round(2 * w2 / 3.3)))
        sp = 2 * w2 / nb
        door_i = r.randrange(nb) if (nb >= 2 or r.random() < 0.35) else -1
        for i in range(nb):
            cx = -w2 + sp * (i + 0.5)
            if i == door_i and sp >= 2.2:
                g0 = max(gz(cx - 0.75), gz(cx + 0.75))
                gwins.append(("door", cx - 0.75, cx + 0.75, g0 + 0.15, min(GF - 0.45, g0 + 3.25)))
            else:
                hw = min(1.45, sp / 2 - 0.4)
                if hw < 0.6:
                    continue
                g0 = max(gz(cx - hw), gz(cx + hw))
                gwins.append(("shop", cx - hw, cx + hw, g0 + 0.03, min(GF - 0.6, 3.35)))

        mi_wall = (lambda v: M_ASHLAR if v < GF - 0.1 else M_FACADE) if style == "ornate" else \
            (lambda v: M_FACADE)
        holes = [(a, b, v0, v1) for a, b, v0, v1, _, _ in wins] + [(g[1], g[2], g[3], g[4]) for g in gwins]
        self.wall(front, -w2, w2, P["zb"], h_main, holes, mi_wall,
                  dirt_holes=[(a, b, v0, v1) for a, b, v0, v1, f, d in wins], eave=r.uniform(0.3, 0.9))

        # ---- windows
        for (a, b, v0, v1, f, door) in wins:
            wr = r.random()
            self.window(front, a, b, v0, v1, wr, style, door, shutters, far)
            if not door and not far and r.random() < 0.25:
                side = -1 if r.random() < 0.5 else 1
                x = (a - 0.62) if side < 0 else (b + 0.62)
                if -w2 + 0.5 < x < w2 - 0.5 and not in_bay(x - 0.45, x + 0.45, 0.1):
                    self.ac_unit(front, x, v0 + 0.2, r.random())
        # ---- balconies
        for f, kind in balc.items():
            zf = GF + FL * (f - 1)
            row = [w for w in wins if w[4] == f]
            if kind == "full":
                self.balcony(front, row[0][0] - 0.55, row[-1][1] + 0.55, zf, 0.85, far)
            else:
                for (a, b, *_rest) in row:
                    self.balcony(front, a - 0.3, b + 0.3, zf, 0.55, far)
        # ---- setback floor
        if P["setback"]:
            sbp = self.plane((0, 1.8, 0), (1, 0, 0), (0, -1, 0))
            sw2 = w2 - 0.3
            self.wall(sbp, -sw2, sw2, h_main, P["h"], [(a, b, v0, v1) for a, b, v0, v1, _, _ in sb_wins],
                      lambda v: M_FACADE)
            for (a, b, v0, v1, f, door) in sb_wins:
                self.window(sbp, a, b, v0, v1, r.random(), "plain", True, False, far)
            if not far:   # terrace railing on the cornice
                self.railing(-sw2 + 0.1, sw2 - 0.1, -0.3, -0.3, h_main + 0.3, 1.0)
        # ---- ground floor openings
        for g in gwins:
            if g[0] == "shop":
                self.shop(front, g[1], g[2], g[3], g[4], r.random(), far)
            else:
                self.door(front, g[1], g[2], g[3], g[4], r.random(), style, far)
        # ---- the side wall that faces the eye (gable ends seen down the street)
        if P.get("side"):
            self.side_wall(P, r, style, far)
        # ---- cumba bay windows
        for cx, bw in P["bays"]:
            self.cumba(cx, bw, P["bay_z0"], P["bay_z1"], top_floor, far)
        # ---- facade dressing
        if style in ("ornate", "stone"):
            for f in range(2, top_floor + 1):
                zf = GF + FL * (f - 1)
                self.box(-w2, w2, -0.06, 0.0, zf - 0.1, zf + 0.08, M_TRIM)
            # frieze and modillions under the eaves cornice
            self.box(-w2, w2, -0.05, 0.0, h_main - 0.55, h_main - 0.1, M_TRIM)
            if not far:
                k = int(2 * w2 / 0.6)
                for i in range(k):
                    x = -w2 + (i + 0.5) * 2 * w2 / k
                    self.box(x - 0.07, x + 0.07, -0.4, -0.05, h_main - 0.3, h_main - 0.1, M_TRIM)
            # corner pilasters
            for xa, xb in ((-w2, -w2 + 0.32), (w2 - 0.32, w2)):
                if not in_bay(xa, xb, 0.05):
                    self.box(xa, xb, -0.07, 0.0, GF + 0.12, h_main - 0.55, M_TRIM)
        # plinth course along the base, between openings
        for xa, xb in self._piers(-w2, w2, [(g[1], g[2]) for g in gwins]):
            self.box(xa, xb, -0.05, 0.0, P["zb"], min(gz(xa), gz(xb)) + 0.45, M_TRIM)
        # drainpipe at one edge
        if r.random() < 0.5:
            x = (w2 - 0.13) if r.random() < 0.5 else (-w2 + 0.13)
            if not in_bay(x - 0.1, x + 0.1, 0.05):
                self.pipe(x, gz(x), h_main)

        # UVs (metres) and normals for the shaders
        planar_uv(bm)
        return self.mats(facade)

    def side_wall(self, P, r, style, far):
        GF, FL = self.GF, self.FL
        sgn = P["side"]
        w2, depth, h_main = P["width"] / 2, P["depth"], P["h_main"]
        pl = self.plane((sgn * w2, 0, 0), (0, 1, 0), (sgn, 0, 0))
        cols = [2.0] + ([depth - 2.6] if depth > 8.5 else [])
        wins = []
        for c in cols:
            p_col = r.uniform(0.55, 0.95)
            for f in range(1, P["top_floor"] + 1):
                if r.random() < p_col:
                    zf = GF + FL * (f - 1)
                    wins.append((c - 0.45, c + 0.45, zf + 0.95, zf + 2.75))
        self.wall(pl, 0.0, depth, P["zb"], h_main, [w[:4] for w in wins],
                  (lambda v: M_ASHLAR if v < GF - 0.1 else M_FACADE) if style == "ornate" else (lambda v: M_FACADE),
                  dirt_holes=wins, eave=r.uniform(0.4, 1.0))
        for (a, b, v0, v1) in wins:
            self.window(pl, a, b, v0, v1, r.random(), "plain", False, P["shutters"], far)
        if style in ("ornate", "stone"):
            for f in range(2, P["top_floor"] + 1):
                zf = GF + FL * (f - 1)
                self.pbox(pl, 0.0, depth, zf - 0.1, zf + 0.08, -0.06, 0.0, M_TRIM)
        if r.random() < 0.6:   # a drainpipe on the gable
            u = depth - 0.4
            p = self.P(pl, u, 0, -0.12)
            self.stats["pipes"] += 1
            self.cyl(0.055, 0.055, 0.1, h_main - 0.45, M_PIPE, 8, p.x, p.y)

    @staticmethod
    def _piers(a, b, spans):
        out, x = [], a
        for s0, s1 in sorted(spans):
            if s0 - x > 0.05:
                out.append((x, s0))
            x = max(x, s1)
        if b - x > 0.05:
            out.append((x, b))
        return out

    # ------------------------------------------------------------ parts
    def window(self, pl, a, b, v0, v1, wr, style, door, shutters, far):
        self.stats["windows"] += 1
        d = 0.24
        self.reveal(pl, a, b, v0, v1, d, M_TRIM if style == "stone" else M_FACADE, 0.0)
        closed = shutters and wr < 0.25
        if closed:
            self.louvre(pl, a, b, v0, v1, d - 0.07, d - 0.03, wr)
            self.face([self.P(pl, a, v0, d), self.P(pl, b, v0, d), self.P(pl, b, v1, d), self.P(pl, a, v1, d)],
                      M_GLASS, pl[3], wr)
        else:
            self.sash(pl, a, b, v0, v1, d, wr, transom=(0.78 if door else 0.72),
                      panes=(0 if far else (2 if wr > 0.8 else 0)))
        if style in ("ornate", "stone"):
            t = 0.15
            self.pbox(pl, a - t, a, v0 - (0.0 if door else 0.0), v1 + t, -0.07, 0.0, M_TRIM)
            self.pbox(pl, b, b + t, v0, v1 + t, -0.07, 0.0, M_TRIM)
            self.pbox(pl, a - t, b + t, v1, v1 + t, -0.07, 0.0, M_TRIM)
            # hood moulding
            self.pbox(pl, a - 0.3, b + 0.3, v1 + t + 0.03, v1 + t + 0.2, -0.17, 0.0, M_TRIM)
            self.pbox(pl, a - 0.2, b + 0.2, v1 + t, v1 + t + 0.03, -0.1, 0.0, M_TRIM)
            if not door:
                self.pbox(pl, a - 0.22, b + 0.22, v0 - 0.1, v0, -0.13, 0.0, M_TRIM)
                if not far:
                    for uu in (a - 0.12, b + 0.04):
                        self.pbox(pl, uu, uu + 0.08, v0 - 0.4, v0 - 0.1, -0.1, 0.0, M_TRIM)
        else:
            t = 0.1
            self.pbox(pl, a - t, a, v0, v1 + t, -0.03, 0.0, M_TRIM)
            self.pbox(pl, b, b + t, v0, v1 + t, -0.03, 0.0, M_TRIM)
            self.pbox(pl, a - t, b + t, v1, v1 + t, -0.03, 0.0, M_TRIM)
            if not door:
                self.pbox(pl, a - 0.12, b + 0.12, v0 - 0.07, v0, -0.1, 0.0, M_TRIM)
            if shutters and not closed and not far:
                lw = (b - a) / 2 - 0.02
                ang = wr * 7.0 % 1.0
                if ang < 0.8:   # leaves folded back against the wall
                    self.pbox(pl, a - 0.12 - lw, a - 0.12, v0, v1, -0.05, -0.01, M_SHUT, wr)
                    self.pbox(pl, b + 0.12, b + 0.12 + lw, v0, v1, -0.05, -0.01, M_SHUT, wr)
                    self.stats["shutters"] += 1

    def balcony(self, pl, a, b, zf, D, far):
        self.stats["balconies"] += 1
        self.pbox(pl, a, b, zf - 0.04, zf + 0.12, -D, 0.0, M_TRIM)
        k = max(2, int((b - a) / 1.3) + 1)
        for i in range(k):
            u = a + 0.25 + (b - a - 0.5) * i / (k - 1)
            self.pbox(pl, u - 0.08, u + 0.08, zf - 0.42, zf - 0.04, -D * 0.85, 0.0, M_TRIM)
        o, U, V, N = pl
        pa, pb = self.P(pl, a + 0.05, 0, -(D - 0.06)), self.P(pl, b - 0.05, 0, -(D - 0.06))
        # railing: front plus two returns to the wall
        y_front = pa.y
        self.railing(pa.x, pb.x, y_front, y_front, zf + 0.12, 1.0, far)
        self.railing(pa.x, pa.x, y_front, -0.02, zf + 0.12, 1.0, far)
        self.railing(pb.x, pb.x, y_front, -0.02, zf + 0.12, 1.0, far)
        if not far and self.r.random() < 0.35:
            for _ in range(self.r.randint(1, 3)):
                x = self.r.uniform(a + 0.3, b - 0.3)
                y = y_front + 0.2
                self.cyl(0.13, 0.17, zf + 0.12, zf + 0.42, M_POT, 10, x, y)
                ret = bmesh.ops.create_icosphere(self.bm, subdivisions=1, radius=1.0,
                                                 matrix=Matrix.Translation((x, y, zf + 0.6)) @
                                                 Matrix.Diagonal((0.24, 0.22, 0.2 + self.r.random() * 0.12, 1)))
                for f in {f for v in ret["verts"] for f in v.link_faces}:
                    f.material_index = M_PLANT

    def railing(self, x0, x1, y0, y1, z0, h, far=False):
        """Wrought-iron railing along a straight line (x or y) from z0."""
        L = math.hypot(x1 - x0, y1 - y0)
        if L < 0.05:
            return
        dx, dy = (x1 - x0) / L, (y1 - y0) / L
        t = 0.025

        def seg(za, zb, th):
            if abs(dx) > abs(dy):
                self.box(x0, x1, y0 - th, y0 + th, za, zb, M_IRON)
            else:
                self.box(x0 - th, x0 + th, y0, y1, za, zb, M_IRON)
        seg(z0 + h - 0.05, z0 + h, 0.03)          # hand rail
        seg(z0 + 0.06, z0 + 0.1, t)               # bottom rail
        seg(z0 + h - 0.2, z0 + h - 0.17, 0.015)   # upper band
        if far:
            return
        k = int(L / 0.11)
        for i in range(k + 1):
            s = L * i / max(k, 1)
            x, y = x0 + dx * s, y0 + dy * s
            self.box(x - 0.008, x + 0.008, y - 0.008, y + 0.008, z0 + 0.06, z0 + h - 0.05, M_IRON)
        # simple scroll band: small rings between the upper rails
        for i in range(int(L / 0.22)):
            s = 0.11 + 0.22 * i
            x, y = x0 + dx * s, y0 + dy * s
            self.box(x - 0.05 * abs(dx) - 0.006, x + 0.05 * abs(dx) + 0.006,
                     y - 0.05 * abs(dy) - 0.006, y + 0.05 * abs(dy) + 0.006,
                     z0 + h - 0.17, z0 + h - 0.16, M_IRON)

    def shop(self, pl, a, b, v0, v1, wr, far):
        self.stats["shops"] += 1
        d = 0.28
        self.reveal(pl, a, b, v0, v1, d, M_TRIM, 0.0)
        P = self.P
        sh_top = v1 - 0.34
        # the roll-down curtain
        self.face([P(pl, a, v0, 0.2), P(pl, b, v0, 0.2), P(pl, b, sh_top, 0.2), P(pl, a, sh_top, 0.2)],
                  M_SHOP, pl[3], wr)
        self.pbox(pl, a, b, sh_top, v1, 0.02, 0.27, M_SHOP, wr)              # roller box
        self.pbox(pl, a, a + 0.06, v0, sh_top, 0.12, 0.24, M_IRON)            # guide rails
        self.pbox(pl, b - 0.06, b, v0, sh_top, 0.12, 0.24, M_IRON)
        self.pbox(pl, a + 0.06, b - 0.06, v0, v0 + 0.05, 0.15, 0.2, M_IRON)   # bottom bar
        self.pbox(pl, a - 0.05, b + 0.05, v0 - 0.3, v0, -0.1, d, M_TRIM)      # threshold
        # plain fascia band above (no signs)
        self.pbox(pl, a - 0.12, b + 0.12, v1, v1 + 0.08, -0.05, 0.0, M_TRIM)

    def door(self, pl, a, b, v0, v1, wr, style, far):
        self.stats["doors"] += 1
        d = 0.32
        self.reveal(pl, a, b, v0, v1, d, M_TRIM, 0.0)
        vt = v0 + 2.4
        um = (a + b) / 2
        P = self.P
        self.face([P(pl, a, v0, d), P(pl, b, v0, d), P(pl, b, v1, d), P(pl, a, v1, d)], M_GLASS, pl[3], wr)
        self.pbox(pl, a, b, vt, vt + 0.1, d - 0.12, d, M_DOOR, wr)
        self.pbox(pl, a, a + 0.08, vt, v1, d - 0.1, d, M_DOOR, wr)
        self.pbox(pl, b - 0.08, b, vt, v1, d - 0.1, d, M_DOOR, wr)
        self.pbox(pl, um - 0.025, um + 0.025, vt, v1, d - 0.08, d, M_DOOR, wr)
        for la, lb in ((a, um - 0.005), (um + 0.005, b)):
            self.pbox(pl, la, lb, v0, vt, d - 0.08, d, M_DOOR, wr)
            if not far:
                for pa, pb in ((v0 + 0.15, v0 + 0.95), (v0 + 1.1, vt - 0.15)):
                    self.pbox(pl, la + 0.12, lb - 0.12, pa, pb, d - 0.1, d - 0.08, M_DOOR, wr)
        self.pbox(pl, a - 0.2, b + 0.2, v0 - 0.4, v0, -0.4, d, M_TRIM)        # step
        t = 0.2 if style in ("ornate", "stone") else 0.12
        self.pbox(pl, a - t, a, v0, v1 + t, -0.08, 0.0, M_TRIM)
        self.pbox(pl, b, b + t, v0, v1 + t, -0.08, 0.0, M_TRIM)
        self.pbox(pl, a - t, b + t, v1, v1 + t, -0.08, 0.0, M_TRIM)
        if style in ("ornate", "stone"):
            self.pbox(pl, a - 0.4, b + 0.4, v1 + t, v1 + t + 0.2, -0.22, 0.0, M_TRIM)

    def cumba(self, cx, bw, z0, z1, top_floor, far):
        """Wooden bay window: same outer box as the block-out bay (y -0.95..0, z0..z1)."""
        self.stats["cumba"] += 1
        GF, FL = self.GF, self.FL
        x0, x1 = cx - bw / 2, cx + bw / 2
        D = 0.95
        zb = z0 + 0.7       # the corbelled underside rises from z0 at the wall to zb at the front
        # underside slope and side triangles
        self.face([(x0, 0, z0), (x1, 0, z0), (x1, -D, zb), (x0, -D, zb)], M_CUMBA, Vector((0, -0.6, -1)))
        self.face([(x0, 0, z0), (x0, -D, zb), (x0, 0, zb)], M_CUMBA, Vector((-1, 0, 0)))
        self.face([(x1, 0, z0), (x1, -D, zb), (x1, 0, zb)], M_CUMBA, Vector((1, 0, 0)))
        # brackets under the slope
        if not far:
            for xx in (x0 + 0.15, cx, x1 - 0.15):
                self.face([(xx - 0.05, 0, z0 - 0.25), (xx - 0.05, -D + 0.08, zb - 0.06), (xx - 0.05, 0, zb - 0.06)],
                          M_FRAME, Vector((-1, 0, 0)))
                self.face([(xx + 0.05, 0, z0 - 0.25), (xx + 0.05, -D + 0.08, zb - 0.06), (xx + 0.05, 0, zb - 0.06)],
                          M_FRAME, Vector((1, 0, 0)))
                self.face([(xx - 0.05, 0, z0 - 0.25), (xx + 0.05, 0, z0 - 0.25),
                           (xx + 0.05, -D + 0.08, zb - 0.06), (xx - 0.05, -D + 0.08, zb - 0.06)],
                          M_FRAME, Vector((0, -0.4, -1)))
        fr = self.plane((0, -D, 0), (1, 0, 0), (0, -1, 0))
        lf = self.plane((x0, 0, 0), (0, -1, 0), (-1, 0, 0))    # u = distance out from the wall
        rt = self.plane((x1, 0, 0), (0, -1, 0), (1, 0, 0))
        nf = 3 if bw >= 2.9 else 2
        post = 0.14
        ww = (bw - 0.24 - (nf - 1) * post) / nf
        fwins, swins = [], []
        for f in range(1, top_floor + 1):
            zf = GF + FL * (f - 1)
            s0 = max(zf + 0.9, zb + 0.25)
            s1 = min(zf + 2.8, z1 - 0.3)
            if s1 - s0 < 1.0:
                continue
            for i in range(nf):
                u = x0 + 0.12 + i * (ww + post)
                fwins.append((u, u + ww, s0, s1))
            swins.append((0.22, 0.73, s0, s1))
        self.wall(fr, x0, x1, zb, z1, fwins, lambda v: M_CUMBA)
        self.wall(lf, 0.0, D, zb, z1, swins, lambda v: M_CUMBA)
        self.wall(rt, 0.0, D, zb, z1, swins, lambda v: M_CUMBA)
        for pl, ws in ((fr, fwins), (lf, swins), (rt, swins)):
            for (a, b, v0, v1) in ws:
                wr = self.r.random()
                self.reveal(pl, a, b, v0, v1, 0.07, M_FRAME, wr)
                self.sash(pl, a, b, v0, v1, 0.07, wr, fw=0.05, transom=0.7, panes=(0 if far else 2))
                # sill board and the panel band below
                self.pbox(pl, a - 0.04, b + 0.04, v0 - 0.06, v0, -0.06, 0.0, M_FRAME, wr)
        if not far:
            # horizontal boards at each floor line and the moulded head
            for f in range(2, top_floor + 1):
                zf = GF + FL * (f - 1)
                if zb < zf < z1:
                    self.box(x0 - 0.02, x1 + 0.02, -D - 0.04, 0.0, zf - 0.08, zf + 0.08, M_FRAME)
            # raised panels below each front window
            for (a, b, v0, v1) in fwins:
                lo = v0 - 0.75
                if lo > zb + 0.05:
                    self.pbox(fr, a + 0.06, b - 0.06, lo, v0 - 0.15, -0.025, 0.0, M_FRAME)
        self.box(x0 - 0.04, x1 + 0.04, -D - 0.05, 0.0, z1 - 0.14, z1, M_FRAME)
        self.box(x0 - 0.1, x1 + 0.1, -1.05, 0.02, z1, z1 + 0.18, M_CUMBA)

    def ac_unit(self, pl, u, v, wr):
        """Wall-mounted air-conditioner outdoor unit on two brackets."""
        self.stats["ac"] = self.stats.get("ac", 0) + 1
        self.pbox(pl, u - 0.4, u + 0.4, v, v + 0.55, -0.3, -0.03, M_PLASTIC, wr)
        c = self.P(pl, u - 0.08, v + 0.27, -0.305)
        ret = bmesh.ops.create_circle(self.bm, cap_ends=True, segments=16, radius=0.19,
                                      matrix=Matrix.Translation(c) @ Matrix.Rotation(math.pi / 2, 4, "X"))
        for f in {f for vv in ret["verts"] for f in vv.link_faces}:
            f.material_index = M_IRON
            f.normal_update()
            if f.normal.dot(pl[3]) < 0:
                f.normal_flip()
        for uu in (u - 0.3, u + 0.26):
            self.pbox(pl, uu, uu + 0.04, v - 0.06, v, -0.34, 0.0, M_IRON)
        # condensate pipe
        self.pbox(pl, u + 0.3, u + 0.32, v - 1.2, v, -0.06, -0.04, M_PLASTIC)

    def pipe(self, x, g, h_main):
        self.stats["pipes"] += 1
        y = -0.12
        self.cyl(0.055, 0.055, g + 0.25, h_main - 0.45, M_PIPE, 8, x, y)
        self.box(x - 0.12, x + 0.12, y - 0.13, 0.0, h_main - 0.5, h_main - 0.18, M_PIPE)   # hopper
        self.box(x - 0.07, x + 0.07, y - 0.2, y + 0.06, g + 0.02, g + 0.3, M_PIPE)          # shoe
        k = int((h_main - 1.0) / 2.0)
        for i in range(k):
            z = g + 1.2 + i * 2.0
            self.box(x - 0.075, x + 0.075, y - 0.07, 0.0, z, z + 0.05, M_PIPE)              # clips

    def after(self, ob, P):
        r = random.Random(zlib.crc32(P["name"].encode()) ^ (SEED * 7))
        if P["style"] == "stone":
            c = srgb(r.choice(STONE_SRGB))
        else:
            c = srgb(r.choice(PLASTER_SRGB))
        ob.color = (*c, 1.0)
        ob["cumba"] = srgb(r.choice(CUMBA_SRGB))
        ob["shut"] = srgb(r.choice(SHUTTER_SRGB))
        ob["frame"] = srgb(r.choice(FRAME_SRGB[:4] if P["style"] != "plain" else FRAME_SRGB))
        ob["style"] = P["style"]
        ob["h_top"] = float(P["h_main"])      # facade top (soot and eave grime in materials.py)
        ob["lot_n"] = P["n"]

    # ------------------------------------------------------------ after the build
    def post(self, info):
        B = self.B
        pano = info["pano"]
        self.build_tower(pano)
        self.balustrade(pano)
        self.cables(info["street"], pano)
        self.bollards(pano)
        # materials for non-house objects
        stairs = bpy.data.objects.get("Stairs")
        if stairs:
            if "Concrete" not in B["MATS"]:
                B["mat"]("Concrete", PLACEHOLDER_RGB["Concrete"])
            stairs.data.materials[0] = B["MATS"]["Concrete"]
        if "Kerb" not in B["MATS"]:
            B["mat"]("Kerb", PLACEHOLDER_RGB["Kerb"])
        for nm in ("Kerb_W", "Kerb_E"):
            o = bpy.data.objects.get(nm)
            if o:
                o.data.materials[0] = B["MATS"]["Kerb"]
        for cn in ("Pano", "Foreground"):
            for o in bpy.data.collections[cn].all_objects:
                if o.type != "MESH" or o.name == "GalataTower" or o.data.uv_layers:
                    continue
                bm = bmesh.new()
                bm.from_mesh(o.data)
                planar_uv(bm)
                bm.to_mesh(o.data)
                bm.free()
        return self.stats

    def balustrade(self, coll):
        """Turned stone balusters along the retaining wall (same footprint as the block-out)."""
        B = self.B
        old = bpy.data.objects.get("Balustrade")
        if old is None:
            return
        mw = old.matrix_world.copy()
        me = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        bpy.data.meshes.remove(me)
        bm = bmesh.new()
        self.bm = bm
        self.WR = bm.faces.layers.float.new("wrand")
        self.DIRT = bm.verts.layers.float.new("dirt")
        ST, TR = 0, 1
        se_t, sw_t = 25.5, -24.0
        st, sw_ = B["STAIR_T"], B["STAIR_W"]
        for t0, t1 in ((st + sw_ / 2 + 0.4, se_t), (sw_t, st - sw_ / 2 - 0.4)):
            B["add_box"](bm, t0, t1, -0.25, 0.0, -B["DROP"] - 0.3, 0.0, ST)       # retaining wall face
            B["add_box"](bm, t0, t1, 0.0, 0.3, -0.2, 0.18, TR)                      # plinth
            B["add_box"](bm, t0 - 0.05, t1 + 0.05, -0.08, 0.38, 0.95, 1.08, TR)    # coping
            B["add_box"](bm, t0, t1, 0.03, 0.27, 0.86, 0.95, TR)                    # top rail
            L = t1 - t0
            npier = max(1, int(round(L / 2.6)))
            piers = [t0 + L * i / npier for i in range(npier + 1)]
            for pt in piers:
                a = max(t0, pt - 0.2)
                b = min(t1, pt + 0.2)
                B["add_box"](bm, a, b, -0.02, 0.32, 0.18, 0.95, TR)
            for i in range(npier):
                a, b = piers[i] + 0.2, piers[i + 1] - 0.2
                k = max(1, int((b - a) / 0.27))
                for j in range(k):
                    x = a + (b - a) * (j + 0.5) / k
                    for r1, r2, z0, z1 in ((0.075, 0.075, 0.18, 0.24), (0.06, 0.095, 0.24, 0.42),
                                           (0.095, 0.05, 0.42, 0.72), (0.05, 0.075, 0.72, 0.8),
                                           (0.075, 0.075, 0.8, 0.86)):
                        B["add_cyl"](bm, r1, r2, z0, z1, TR, segs=10, center=(x, 0.15))
        bm.normal_update()
        planar_uv(bm)
        ob = B["finish"](bm, "Balustrade", coll, [B["MATS"]["Stone"], B["MATS"]["Trim"]], mw, recalc=False)
        return ob

    def build_tower(self, coll):
        """Galata Tower: same profile as the block-out, plus masonry, windows, consoles, cap."""
        B = self.B
        old = bpy.data.objects.get("GalataTower")
        txy = B["TOWER_XY"]
        if old is not None:
            me = old.data
            bpy.data.objects.remove(old, do_unlink=True)
            bpy.data.meshes.remove(me)
        for n in ("TowerCap", "Glass"):
            if n not in B["MATS"]:
                B["mat"](n, PLACEHOLDER_RGB[n])
        mats = [B["MATS"]["TowerStone"], B["MATS"]["Trim"], B["MATS"]["TowerCap"], B["MATS"]["Glass"],
                B["MATS"]["Metal"]]
        T_STONE, T_TRIM, T_CAP, T_GLASS, T_METAL = range(5)
        g = B["ground_z"](txy) - 0.4
        bm = bmesh.new()
        self.bm = bm
        self.WR = bm.faces.layers.float.new("wrand")
        self.DIRT = bm.verts.layers.float.new("dirt")
        r = random.Random(SEED + 63)
        cyl = B["add_cyl"]
        cyl(bm, 9.7, 9.7, g - 1.5, g + 2.6, T_TRIM, segs=64)            # plinth
        cyl(bm, 9.85, 9.85, g + 2.3, g + 2.75, T_TRIM, segs=64)         # plinth coping
        cyl(bm, 9.0, 8.3, g + 2.6, g + 45.0, T_STONE, segs=96)          # shaft
        for zb in (16.0, 31.0):
            rr = 9.0 - 0.7 * (zb - 2.6) / 42.4 + 0.25
            cyl(bm, rr, rr, g + zb, g + zb + 0.6, T_TRIM, segs=96)       # string courses
        cyl(bm, 8.3, 9.2, g + 45.0, g + 47.4, T_STONE, segs=96)         # corbel band (consoles below)
        cyl(bm, 9.6, 9.6, g + 47.4, g + 48.6, T_TRIM, segs=96)          # gallery parapet
        cyl(bm, 9.68, 9.68, g + 48.45, g + 48.65, T_TRIM, segs=96)      # parapet coping
        # consoles under the gallery
        to_eye = math.atan2(-txy.x, -txy.y)
        for k in range(40):
            a = 2 * math.pi * k / 40
            ca, sa = math.sin(a), math.cos(a)
            t = Vector((sa, -ca, 0))
            rr = Vector((ca, sa, 0))
            c = Vector((txy.x * 0, 0, 0))
            p0, p1 = 8.35, 9.58
            pts = []
            for rad, z in ((p0, g + 45.3), (p1, g + 47.4), (p0, g + 47.4)):
                pts.append(rr * rad + Vector((0, 0, z)))
            for side in (-0.2, 0.2):
                self.face([p + t * side for p in pts], T_TRIM, t * (1 if side > 0 else -1))
            self.face([pts[0] - t * 0.2, pts[0] + t * 0.2, pts[1] + t * 0.2, pts[1] - t * 0.2], T_TRIM,
                      rr - Vector((0, 0, 1)))
        # upper drum: 16 arched windows between stone piers
        nwin = 16
        cyl(bm, 7.42, 7.42, g + 48.6, g + 52.4, T_GLASS, segs=64)
        cyl(bm, 7.78, 7.78, g + 47.4, g + 48.7, T_TRIM, segs=64)
        for k in range(nwin):
            a0 = 2 * math.pi * (k + 0.5) / nwin
            rr = Vector((math.sin(a0), math.cos(a0), 0))
            t = Vector((rr.y, -rr.x, 0))
            pier = 0.7
            # pier between windows
            c = rr * 7.6
            corners = [c + t * s + rr * d for s in (-pier / 2, pier / 2) for d in (-0.18, 0.18)]
            self._obox(corners, g + 48.6, g + 52.4, T_TRIM)
            # arch spandrel over the bay (bay centre at a0 + half step)
            a1 = 2 * math.pi * (k + 1) / nwin
            rc = Vector((math.sin(a1), math.cos(a1), 0))
            tc = Vector((rc.y, -rc.x, 0))
            half = 7.7 * math.sin(math.pi / nwin) - pier / 2
            spring = g + 51.0
            o = rc * 7.75
            prev = None
            for i in range(9):
                th = math.pi * i / 8
                u = -half * math.cos(th)
                z = spring + half * math.sin(th) * 0.9
                cur = (o + tc * u + Vector((0, 0, z)), o + tc * u + Vector((0, 0, g + 52.4)))
                if prev is not None:
                    self.face([prev[0], cur[0], cur[1], prev[1]], T_TRIM, rc)
                prev = cur
            # mullion and transom
            mb = o - rc * 0.25
            self._obox([mb + tc * s + rc * d for s in (-0.04, 0.04) for d in (-0.05, 0.05)],
                       g + 48.6, spring + half * 0.9, T_METAL)
            self._obox([mb + tc * s + rc * d for s in (-half, half) for d in (-0.04, 0.04)],
                       spring - 0.05, spring + 0.03, T_METAL)
            # sill
            self._obox([o + tc * s + rc * d for s in (-half, half) for d in (-0.1, 0.12)],
                       g + 48.55, g + 48.7, T_TRIM)
        cyl(bm, 7.85, 7.85, g + 52.15, g + 52.4, T_TRIM, segs=64)
        cyl(bm, 8.4, 8.4, g + 52.4, g + 52.8, T_TRIM, segs=64)          # eave
        cyl(bm, 8.3, 0.25, g + 52.8, g + 62.0, T_CAP, segs=96)          # conical cap
        cyl(bm, 0.32, 0.25, g + 61.7, g + 62.05, T_METAL, segs=16)      # collar
        cyl(bm, 0.14, 0.05, g + 62.0, g + 63.0, T_METAL, segs=12)       # finial
        ret = bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=0.17,
                                        matrix=Matrix.Translation((0, 0, g + 62.35)))
        for f in {f for v in ret["verts"] for f in v.link_faces}:
            f.material_index = T_METAL
        # shaft windows: small arched openings in a few vertical lines
        for col, da in enumerate((-38.0, -8.0, 26.0, 70.0, 140.0, 200.0, 250.0, 300.0)):
            a = to_eye + math.radians(da)
            rr = Vector((math.sin(a), math.cos(a), 0))
            t = Vector((rr.y, -rr.x, 0))
            levels = (7.5, 13.0, 21.0, 26.5, 36.0, 41.0) if col % 2 == 0 else (10.0, 19.5, 24.0, 34.0, 39.5)
            for zc in levels:
                if r.random() < 0.15:
                    continue
                rs = 9.0 - 0.7 * (zc - 2.6) / 42.4
                w = 0.75 if zc < 30 else 1.0
                hgt = 1.5 if zc < 30 else 2.0
                o = rr * (rs + 0.02)
                z0, z1 = g + zc, g + zc + hgt
                self.face([o - t * w / 2 + Vector((0, 0, z0)), o + t * w / 2 + Vector((0, 0, z0)),
                           o + t * w / 2 + Vector((0, 0, z1)), o - t * w / 2 + Vector((0, 0, z1))],
                          T_GLASS, rr, r.random())
                prev = None
                for i in range(7):     # arched head
                    th = math.pi * i / 6
                    u = -w / 2 * math.cos(th)
                    cur = o + t * u + Vector((0, 0, z1 + w / 2 * math.sin(th)))
                    if prev is not None:
                        self.face([o + Vector((0, 0, z1)), prev, cur], T_GLASS, rr, 0.0)
                    prev = cur
                fr = 0.16
                ob = rr * (rs - 0.05)
                for s0, s1, za, zb2 in ((-w / 2 - fr, -w / 2, z0 - fr, z1 + w / 2),
                                        (w / 2, w / 2 + fr, z0 - fr, z1 + w / 2),
                                        (-w / 2 - fr, w / 2 + fr, z0 - fr - 0.06, z0)):
                    self._obox([ob + t * s + rr * d for s in (s0, s1) for d in (0.0, 0.16)], za, zb2, T_TRIM)
                self._obox([ob + t * s + rr * d for s in (-w / 2 - fr, w / 2 + fr) for d in (0.0, 0.16)],
                           z1 + w / 2, z1 + w / 2 + fr, T_TRIM)
        bm.normal_update()
        cylinder_uv(bm)
        ob = B["finish"](bm, "GalataTower", coll, mats, Matrix.Translation((txy.x, txy.y, 0.0)), recalc=False)
        ob.color = (*srgb("#b9ad9c"), 1.0)
        return ob

    def _obox(self, c4, z0, z1, mi):
        """Box from 4 floor corners (order a0 a1 b0 b1 as produced by s x d loops)."""
        a0, a1, b0, b1 = c4
        ring = [a0, b0, b1, a1]
        lo = [self.bm.verts.new(p + Vector((0, 0, z0))) for p in ring]
        hi = [self.bm.verts.new(p + Vector((0, 0, z1))) for p in ring]
        cen = sum(ring, Vector()) / 4 + Vector((0, 0, (z0 + z1) / 2))
        fs = [lo[::-1], hi] + [[lo[i], lo[(i + 1) % 4], hi[(i + 1) % 4], hi[i]] for i in range(4)]
        for vs in fs:
            f = self.bm.faces.new(vs)
            f.normal_update()
            fc = f.calc_center_median()
            if f.normal.dot(fc - cen) < 0:
                f.normal_flip()
            f.material_index = mi
            f[self.WR] = 0.0

    def cables(self, street, coll):
        """A few overhead cables across and along the street (thin=True: the mask ignores them)."""
        B = self.B
        if "Cable" not in B["MATS"]:
            B["mat"]("Cable", PLACEHOLDER_RGB["Cable"])
        r = random.Random(SEED + 5)
        pts = [Vector(p) for p in street]
        lens = [(pts[i + 1] - pts[i]).length for i in range(len(pts) - 1)]
        total = sum(lens)

        def at(s):
            for i, L in enumerate(lens):
                if s <= L:
                    d = (pts[i + 1] - pts[i]) / L
                    return pts[i] + d * s, d
                s -= L
            d = (pts[-1] - pts[-2]).normalized()
            return pts[-1], d
        made = 0
        cd = bpy.data.curves.new("Cables", "CURVE")
        cd.dimensions = "3D"
        cd.bevel_depth = 0.011
        cd.bevel_resolution = 1
        cd.materials.append(B["MATS"]["Cable"])
        for s in (9.0, 16.0, 27.0, 38.0, 51.0, 66.0, 80.0):
            if s > total - 5:
                break
            p, d = at(s)
            rgt = Vector((d.y, -d.x))
            s2 = s + r.uniform(-3.0, 3.0)
            q, _ = at(s2)
            a = p + rgt * 3.6
            b = q - rgt * 3.6
            za = B["ground_z"](a) + r.uniform(5.5, 8.5)
            zb = B["ground_z"](b) + r.uniform(5.5, 8.5)
            for k in range(1 if r.random() < 0.6 else 2):
                self._catenary(cd, a, za - 0.25 * k, b, zb - 0.3 * k, r.uniform(0.25, 0.55))
                made += 1
        # two runs along the facades of the square's west side
        for a, b, z in (((-25.4, -6.0), (-25.0, 6.5), 6.2), ((25.4, -9.0), (25.6, 4.0), 6.6)):
            self._catenary(cd, Vector(a), z, Vector(b), z + 0.1, 0.35)
            made += 1
        ob = bpy.data.objects.new("Cables", cd)
        ob["thin"] = True
        coll.objects.link(ob)
        return made

    @staticmethod
    def _catenary(cd, a, za, b, zb, sag, n=16):
        sp = cd.splines.new("POLY")
        sp.points.add(n)
        for i in range(n + 1):
            t = i / n
            p = a.lerp(b, t)
            z = za + (zb - za) * t - sag * 4 * t * (1 - t)
            sp.points[i].co = (p.x, p.y, z, 1.0)

    def bollards(self, coll):
        """Cast-iron bollards in front of the stairs (beyond the 4 m foreground)."""
        B = self.B
        bm = bmesh.new()
        self.bm = bm
        self.WR = bm.faces.layers.float.new("wrand")
        self.DIRT = bm.verts.layers.float.new("dirt")
        st_xy = B["st_xy"]
        spots = [st_xy(B["TERRACE_S"] - 1.4, B["STAIR_T"] + o) for o in (-3.6, -1.2, 1.2, 3.6)]
        for p in spots:
            B["add_cyl"](bm, 0.11, 0.11, 0.0, 0.08, 0, segs=12, center=(p.x, p.y))
            B["add_cyl"](bm, 0.085, 0.07, 0.08, 0.78, 0, segs=12, center=(p.x, p.y))
            B["add_cyl"](bm, 0.095, 0.095, 0.6, 0.66, 0, segs=12, center=(p.x, p.y))
            ret = bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=6, radius=0.085,
                                            matrix=Matrix.Translation((p.x, p.y, 0.78)))
            for f in {f for v in ret["verts"] for f in v.link_faces}:
                f.material_index = 0
        bm.normal_update()
        planar_uv(bm)
        return B["finish"](bm, "Bollards", coll, [B["MATS"]["Metal"]], recalc=False)


# ---------------------------------------------------------------- UVs
def planar_uv(bm):
    """Per-face planar UVs in metres: u along the face's horizontal tangent, v up the face."""
    uv = bm.loops.layers.uv.get("UVMap") or bm.loops.layers.uv.new("UVMap")
    Z = Vector((0, 0, 1))
    X = Vector((1, 0, 0))
    for f in bm.faces:
        f.normal_update()
        n = f.normal
        t = Z.cross(n)
        if t.length < 1e-3:
            t = X.copy()
        t.normalize()
        b = n.cross(t)
        for lp in f.loops:
            p = lp.vert.co
            lp[uv].uv = (p.dot(t), p.dot(b))


def cylinder_uv(bm):
    """Tower: arc length around the axis and height (metres); caps and flats get planar UVs."""
    uv = bm.loops.layers.uv.get("UVMap") or bm.loops.layers.uv.new("UVMap")
    Z = Vector((0, 0, 1))
    X = Vector((1, 0, 0))
    for f in bm.faces:
        n = f.normal
        c = f.calc_center_median()
        radial = Vector((c.x, c.y, 0))
        if abs(n.z) < 0.7 and radial.length > 1.0 and abs(Vector((n.x, n.y, 0)).normalized().dot(radial.normalized())) > 0.9:
            rad = radial.length
            ac = math.atan2(c.x, c.y)
            for lp in f.loops:
                p = lp.vert.co
                a = math.atan2(p.x, p.y)
                da = (a - ac + math.pi) % (2 * math.pi) - math.pi
                lp[uv].uv = ((ac + da) * rad, p.z)
        else:
            t = Z.cross(n)
            if t.length < 1e-3:
                t = X.copy()
            t.normalize()
            b = n.cross(t)
            for lp in f.loops:
                p = lp.vert.co
                lp[uv].uv = (p.dot(t), p.dot(b))
