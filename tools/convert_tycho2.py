"""Convert the Tycho-2 catalogue (CDS VizieR I/259) to the game's sky-tile star file.

Usage: python -I tools/convert_tycho2.py <tycho2_dir> <bsc5.csv> <out.bin>
  tycho2_dir holds tyc2.dat.00.gz .. tyc2.dat.19.gz and suppl_1.dat.gz (fetch: tools/fetch_tycho2.sh).
  Inputs are untrusted downloads: they are only parsed as fixed-width text, nothing in them is executed.

Per star (ReadMe I/259, byte-by-byte layout of tyc2.dat):
  position  RAmdeg/DEmdeg (bytes 16-27 / 29-40, ICRS, epoch J2000); rows with pflag 'X' (no mean position) use the
            observed RAdeg/DEdeg (153-164 / 166-177; epoch ~1991.5, no proper motion available).
  colour    V = VT - 0.090 (BT - VT), B-V = 0.850 (BT - VT) (ReadMe note 7); BT blank -> V = VT, B-V = 0.6.
            Rows without VT are skipped.
suppl_1.dat (bright Hipparcos/Tycho-1 stars missing from the main catalogue): RAdeg/DEdeg at J1991.25 moved to J2000
  with pmRA/pmDE where given; mflag 'H' (Hp instead of VT) uses Hp as V with B-V 0.6; rows without VT/Hp are skipped.
  A supplement star is kept only if it is not already present: no main-catalogue star within 2" and 1 mag.
De-duplication against BSC5 (layer 0, game/Assets/Resources/Data/bsc5.csv): a Tycho star within 1' of a BSC5 star
  with |V_tycho - V_bsc5| < 1.0 is dropped (every match, so both components of a double BSC5 lists as one go), and so
  is any Tycho star within 10" of a BSC5 star whatever its V: that is the same star (Tycho photometry of very bright
  stars is saturated: Arcturus has Tycho V 3.5), or a pair too close to split that BSC5 already lists as one.
Stars with V > 12 are dropped (the faintest layer ends at 12; deeper layers come from IDeepStarLayer later).

Tiling: HEALPix (Gorski et al. 2005, ApJ 622, 759), NESTED scheme, nside 16 = 3072 equal-area tiles of 13.4 deg2.
Layers (V): L1 V <= 9 (6.5 < V <= 9, plus ~600 Tycho stars of V 5.8-6.5 that BSC5 does not list, nearly all isolated
            stars at BSC5's incomplete faint end; the game draws them as the "bright gap" once a limit passes them),
            L2 9 < V <= 10.5, L3 10.5 < V <= 12. BSC5 stays layer 0 (its own CSV).

File layout (little-endian), read by StarDiscovery.Core.StarTiles:
  char[8]  magic "SDTILES1"
  int32    version (1), nside (16), tileCount (3072), layerCount (3), recordSize (6)
  float32  posScale (gnomonic tangent units per int16 step), vStep (0.05), vMin (0), bvStep (0.02)
  float32  layerUpper[layerCount] (9, 10.5, 12)
  int32    stats[12] (see STAT_NAMES)
  tileCount x float32[10]  tile centre c, east axis e1, north axis e2 (unit vectors, J2000 equatorial xyz),
                           tile radius (rad, max angle from c to any point of the tile, from a fine sampling + margin)
  layerCount x tileCount x (uint32 firstRecord, uint32 count)   index, layer-major
  records, layer-major then tile, each chunk sorted by V:
           int16 x, int16 y   gnomonic offsets: dir = normalize(c + x*posScale*e1 + y*posScale*e2)
           uint8 vq           V = vMin + vq*vStep
           int8  bvq          B-V = bvq*bvStep
  Any tile/layer chunk is read with one seek: offset = recordsStart + firstRecord*recordSize.
"""
import gzip
import math
import os
import struct
import sys

import numpy as np

NSIDE = 16
NTILES = 12 * NSIDE * NSIDE
LAYER_UPPER = (9.0, 10.5, 12.0)
V_STEP, V_MIN, BV_STEP = 0.05, 0.0, 0.02
POS_LIMIT_TAN = math.tan(math.radians(4.0))  # every tile fits within 4 deg of its centre (checked below)
POS_SCALE = POS_LIMIT_TAN / 32767.0
BSC_MATCH_DEG = 1.0 / 60.0
BSC_MATCH_DMAG = 1.0
BSC_SAME_STAR_DEG = 10.0 / 3600.0
SUPPL_MATCH_DEG = 2.0 / 3600.0
DEFAULT_BV = 0.6
STAT_NAMES = ("main_rows", "main_no_vt", "main_faint", "main_bsc_dup", "suppl_rows", "suppl_no_v", "suppl_faint",
              "suppl_bsc_dup", "suppl_main_dup", "stored", "pflag_x_used", "bt_missing")


# ---------------------------------------------------------------- HEALPix (nested), after healpix_base.cc

def _spread_bits(v):
    v = v.astype(np.int64)
    r = np.zeros_like(v)
    for b in range(16):
        r |= ((v >> b) & 1) << (2 * b)
    return r


def _compress_bits(v):
    v = v.astype(np.int64)
    r = np.zeros_like(v)
    for b in range(16):
        r |= ((v >> (2 * b)) & 1) << b
    return r


def ang2pix_nest(nside, x, y, z):
    """Unit vectors (arrays) -> nested pixel index. Same arithmetic as healpix_base loc2pix (NEST)."""
    x = np.asarray(x, np.float64); y = np.asarray(y, np.float64); z = np.asarray(z, np.float64)
    za = np.abs(z)
    phi = np.arctan2(y, x)
    tt = np.mod(phi / (0.5 * math.pi), 4.0)
    tt = np.where(tt >= 4.0, 0.0, tt)
    # equatorial belt
    t1 = nside * (0.5 + tt)
    t2 = nside * (z * 0.75)
    jp = np.floor(t1 - t2).astype(np.int64)
    jm = np.floor(t1 + t2).astype(np.int64)
    ifp = jp // nside
    ifm = jm // nside
    face_eq = np.where(ifp == ifm, ifp | 4, np.where(ifp < ifm, ifp, ifm + 8))
    ix_eq = jm & (nside - 1)
    iy_eq = nside - (jp & (nside - 1)) - 1
    # polar caps
    ntt = np.minimum(3, np.floor(tt).astype(np.int64))
    tp = tt - ntt
    tmp = nside * np.sqrt(np.maximum(0.0, 3.0 * (1.0 - za)))
    jp2 = np.minimum(np.floor(tp * tmp).astype(np.int64), nside - 1)
    jm2 = np.minimum(np.floor((1.0 - tp) * tmp).astype(np.int64), nside - 1)
    north = z > 0
    face_p = np.where(north, ntt, ntt + 8)
    ix_p = np.where(north, nside - jm2 - 1, jp2)
    iy_p = np.where(north, nside - jp2 - 1, jm2)
    eq = za <= 2.0 / 3.0
    face = np.where(eq, face_eq, face_p)
    ix = np.where(eq, ix_eq, ix_p)
    iy = np.where(eq, iy_eq, iy_p)
    return face * nside * nside + _spread_bits(ix) + (_spread_bits(iy) << 1)


JRLL = np.array([2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4])
JPLL = np.array([1, 3, 5, 7, 0, 2, 4, 6, 1, 3, 5, 7])


def pix2vec_nest(nside, pix):
    """Nested pixel index -> unit vector of the pixel centre (healpix_base pix2loc, NEST)."""
    pix = np.asarray(pix, np.int64)
    npface = nside * nside
    npix = 12 * npface
    face = pix // npface
    p = pix & (npface - 1)
    ix = _compress_bits(p)
    iy = _compress_bits(p >> 1)
    jr = JRLL[face] * nside - ix - iy - 1
    fact2 = 4.0 / npix
    fact1 = 2 * nside * fact2
    nr = np.where(jr < nside, jr, np.where(jr > 3 * nside, 4 * nside - jr, nside))
    z = np.where(jr < nside, 1.0 - nr * nr * fact2,
                 np.where(jr > 3 * nside, nr * nr * fact2 - 1.0, (2 * nside - jr) * fact1))
    t = JPLL[face] * nr + ix - iy
    t = np.where(t < 0, t + 8 * nr, t)
    phi = np.where(nr == nside, 0.75 * (0.5 * math.pi) * t * fact1, (0.5 * (0.5 * math.pi) * t) / nr)
    st = np.sqrt(np.maximum(0.0, 1.0 - z * z))
    return np.stack([st * np.cos(phi), st * np.sin(phi), z], axis=1)


def radec_to_vec(ra_deg, dec_deg):
    a = np.radians(ra_deg); d = np.radians(dec_deg)
    cd = np.cos(d)
    return np.stack([cd * np.cos(a), cd * np.sin(a), np.sin(d)], axis=1)


# ---------------------------------------------------------------- parsing

def _f(s):
    s = s.strip()
    return float(s) if s else None


def read_main(src_dir, stats):
    ra, dec, v, bv = [], [], [], []
    for i in range(20):
        path = os.path.join(src_dir, "tyc2.dat.%02d.gz" % i)
        with gzip.open(path, "rt", encoding="ascii", errors="replace") as f:
            for line in f:
                stats["main_rows"] += 1
                vt = _f(line[123:129])
                if vt is None:
                    stats["main_no_vt"] += 1
                    continue
                bt = _f(line[110:116])
                if line[13] == "X":
                    r, d = float(line[152:164]), float(line[165:177])
                    stats["pflag_x_used"] += 1
                else:
                    r, d = float(line[15:27]), float(line[28:40])
                if bt is None:
                    stats["bt_missing"] += 1
                    vv, cc = vt, DEFAULT_BV
                else:
                    vv, cc = vt - 0.090 * (bt - vt), 0.850 * (bt - vt)
                ra.append(r); dec.append(d); v.append(vv); bv.append(cc)
    return np.array(ra), np.array(dec), np.array(v), np.array(bv)


def read_suppl(src_dir, stats):
    ra, dec, v, bv = [], [], [], []
    dt = 2000.0 - 1991.25
    with gzip.open(os.path.join(src_dir, "suppl_1.dat.gz"), "rt", encoding="ascii", errors="replace") as f:
        for line in f:
            stats["suppl_rows"] += 1
            vt = _f(line[96:102])
            if vt is None:
                stats["suppl_no_v"] += 1
                continue
            bt = _f(line[83:89])
            r, d = float(line[15:27]), float(line[28:40])
            pmra, pmde = _f(line[41:48]), _f(line[49:56])
            if pmra is not None and pmde is not None:
                d += pmde * dt / 3.6e6
                r += pmra * dt / 3.6e6 / max(1e-6, math.cos(math.radians(d)))
            if bt is None:  # includes mflag 'H' (Hp given as VT)
                vv, cc = vt, DEFAULT_BV
            else:
                vv, cc = vt - 0.090 * (bt - vt), 0.850 * (bt - vt)
            ra.append(r % 360.0); dec.append(d); v.append(vv); bv.append(cc)
    return np.array(ra), np.array(dec), np.array(v), np.array(bv)


def read_bsc5(path):
    data = np.loadtxt(path, delimiter=",", skiprows=1, usecols=(1, 2, 3))
    return data[:, 0], data[:, 1], data[:, 2]


def match_mask(ra, dec, v, ref_ra, ref_dec, ref_v, radius_deg, dmag):
    """Stars within radius_deg of a reference star with |dV| < dmag (dec-sorted band search, loop over references).
    Returns (star_hit, ref_hit): which stars have a matching reference star, and which references have a star."""
    order = np.argsort(dec)
    sdec = dec[order]
    vec = radec_to_vec(ra[order], sdec)
    cos_r = math.cos(math.radians(radius_deg))
    hit = np.zeros(len(ra), bool)
    ref_hit = np.zeros(len(ref_ra), bool)
    rvec = radec_to_vec(ref_ra, ref_dec)
    for k in range(len(ref_ra)):
        lo = np.searchsorted(sdec, ref_dec[k] - radius_deg, "left")
        hi = np.searchsorted(sdec, ref_dec[k] + radius_deg, "right")
        if hi <= lo:
            continue
        close = vec[lo:hi] @ rvec[k] >= cos_r
        close &= np.abs(v[order[lo:hi]] - ref_v[k]) < dmag
        if close.any():
            hit[order[lo:hi][close]] = True
            ref_hit[k] = True
    return hit, ref_hit


# ---------------------------------------------------------------- tiles

def tile_frames():
    c = pix2vec_nest(NSIDE, np.arange(NTILES))
    zax = np.array([0.0, 0.0, 1.0])
    e1 = np.cross(zax, c)
    e1 /= np.linalg.norm(e1, axis=1)[:, None]
    e2 = np.cross(c, e1)
    # Round to float32 now, so the encoder uses exactly the frame the reader will.
    return c.astype(np.float32).astype(np.float64), e1.astype(np.float32).astype(np.float64), e2.astype(np.float32).astype(np.float64)


def tile_radii(c):
    """Max angle (rad) from each tile centre to points of the tile, from nside-1024 pixel centres + their size."""
    ns = 1024
    sub = 12 * ns * ns
    rad = np.zeros(NTILES)
    step = 1 << 20
    for s0 in range(0, sub, step):
        p = np.arange(s0, min(sub, s0 + step))
        tile = p >> (2 * 6)  # nested: nside 1024 = 16 * 2^6, parent index drops 2*6 bits
        vec = pix2vec_nest(ns, p)
        ang = np.arccos(np.clip(np.sum(vec * c[tile], axis=1), -1.0, 1.0))
        np.maximum.at(rad, tile, ang)
    return rad + math.radians(0.12)  # + one nside-1024 pixel radius (about 0.06 deg), doubled


def main(src_dir, bsc_csv, out_path):
    stats = {k: 0 for k in STAT_NAMES}
    ra, dec, v, bv = read_main(src_dir, stats)
    print("main stars with VT:", len(ra))
    sra, sdec, sv, sbv = read_suppl(src_dir, stats)
    print("suppl stars with V:", len(sra))
    bra, bdec, bv5 = read_bsc5(bsc_csv)

    dup, _ = match_mask(ra, dec, v, bra, bdec, bv5, BSC_MATCH_DEG, BSC_MATCH_DMAG)
    dup |= match_mask(ra, dec, v, bra, bdec, bv5, BSC_SAME_STAR_DEG, 99.0)[0]
    stats["main_bsc_dup"] = int(dup.sum())
    sdup, _ = match_mask(sra, sdec, sv, bra, bdec, bv5, BSC_MATCH_DEG, BSC_MATCH_DMAG)
    sdup |= match_mask(sra, sdec, sv, bra, bdec, bv5, BSC_SAME_STAR_DEG, 99.0)[0]
    stats["suppl_bsc_dup"] = int(sdup.sum())
    keep_s = np.nonzero(~sdup)[0]
    # A supplement star already in the main catalogue: a main star within 2" and 1 mag (loop over the few suppl stars).
    _, near = match_mask(ra, dec, v, sra[keep_s], sdec[keep_s], sv[keep_s], SUPPL_MATCH_DEG, 1.0)
    stats["suppl_main_dup"] = int(near.sum())
    sidx = keep_s[~near]

    ra = np.concatenate([ra[~dup], sra[sidx]])
    dec = np.concatenate([dec[~dup], sdec[sidx]])
    v = np.concatenate([v[~dup], sv[sidx]])
    bv = np.concatenate([bv[~dup], sbv[sidx]])
    n_main_kept = int((~dup).sum())
    faint = v > LAYER_UPPER[-1]
    stats["main_faint"] = int(faint[:n_main_kept].sum())
    stats["suppl_faint"] = int(faint[n_main_kept:].sum())
    ra, dec, v, bv = ra[~faint], dec[~faint], v[~faint], bv[~faint]

    vec = radec_to_vec(ra, dec)
    tile = ang2pix_nest(NSIDE, vec[:, 0], vec[:, 1], vec[:, 2])
    layer = np.searchsorted(np.array(LAYER_UPPER), v, side="left")  # V <= 9 -> 0, <= 10.5 -> 1, <= 12 -> 2
    c, e1, e2 = tile_frames()
    # self-check: the centre of every tile maps back to it
    assert np.array_equal(ang2pix_nest(NSIDE, c[:, 0], c[:, 1], c[:, 2]), np.arange(NTILES))
    radii = tile_radii(c)
    assert radii.max() < math.radians(3.9), radii.max()

    cd = np.sum(vec * c[tile], axis=1)
    gx = np.sum(vec * e1[tile], axis=1) / cd
    gy = np.sum(vec * e2[tile], axis=1) / cd
    assert np.abs(gx).max() < POS_LIMIT_TAN and np.abs(gy).max() < POS_LIMIT_TAN
    qx = np.round(gx / POS_SCALE).astype(np.int16)
    qy = np.round(gy / POS_SCALE).astype(np.int16)
    qv = np.clip(np.round((v - V_MIN) / V_STEP), 0, 255).astype(np.uint8)
    qbv = np.clip(np.round(bv / BV_STEP), -128, 127).astype(np.int8)

    order = np.lexsort((qv, tile, layer))
    rec = np.zeros(len(order), dtype=[("x", "<i2"), ("y", "<i2"), ("v", "u1"), ("bv", "i1")])
    rec["x"], rec["y"], rec["v"], rec["bv"] = qx[order], qy[order], qv[order], qbv[order]
    key = layer[order] * NTILES + tile[order]
    counts = np.bincount(key, minlength=3 * NTILES).astype(np.uint32)
    first = np.concatenate([[0], np.cumsum(counts)[:-1]]).astype(np.uint32)
    stats["stored"] = len(rec)

    with open(out_path, "wb") as f:
        f.write(b"SDTILES1")
        f.write(struct.pack("<5i", 1, NSIDE, NTILES, len(LAYER_UPPER), 6))
        f.write(struct.pack("<4f", POS_SCALE, V_STEP, V_MIN, BV_STEP))
        f.write(struct.pack("<%df" % len(LAYER_UPPER), *LAYER_UPPER))
        f.write(struct.pack("<%di" % len(STAT_NAMES), *[stats[k] for k in STAT_NAMES]))
        frames = np.concatenate([c, e1, e2, radii[:, None]], axis=1).astype("<f4")
        f.write(frames.tobytes())
        idx = np.stack([first, counts], axis=1).astype("<u4")
        f.write(idx.tobytes())
        f.write(rec.tobytes())
    print("stats:", stats)
    per_tile = counts.reshape(3, NTILES)
    print("per layer:", per_tile.sum(axis=1), "max per tile/layer:", per_tile.max(axis=1),
          "max per tile:", per_tile.sum(axis=0).max())
    print("tile radius deg: min %.3f max %.3f" % (math.degrees(radii.min()), math.degrees(radii.max())))
    print("wrote", out_path, os.path.getsize(out_path), "bytes")


if __name__ == "__main__":
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2], sys.argv[3])
