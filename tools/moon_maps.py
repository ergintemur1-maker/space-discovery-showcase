"""Bake the game's Moon maps from NASA SVS CGI Moon Kit sources (https://svs.gsfc.nasa.gov/4720, public domain).

Inputs (untrusted downloads: only read as image data, nothing in them is executed; size and mode are checked from
the header before any pixel is decoded, and PIL's decompression-bomb limit stays on):
  colour  art/sources/nasa/lroc_color_poles_8k.tif  8192x4096 RGB, LRO LROC WAC colour mosaic
  height  art/sources/nasa/ldem_16_uint.tif         5760x2880 uint16, LOLA heights in half-metres + 20000
Both are equirectangular, north at the top, longitude 0 at the image centre, east to the right (checked: Mare
Crisium (17 N, 59 E) is dark and low, Tycho (43.3 S, 11.2 W) bright and sunk, at those pixels). That matches
SphereMesh (u = 0.5 at longitude 0, +u east, +v north), so neither map is shifted or flipped.

Outputs (game/Assets/Art/Planets/):
  moon_lroc_8k.jpg     colour, 8192x4096, JPEG q95 (Unity: sRGB, BC7, mips)
  moon_normal_4k.png   tangent-space normal map, 4096x2048 (Unity: Normal map, linear)
Normal map axes: R = east (+u), G = north (+v, OpenGL / Unity convention), B = out. Slopes use the real metres per
pixel at each latitude (2 pi R cos(lat) / width east-west, pi R / height north-south, R = 1737.4 km); cos(lat) is
held at 0.05 or more (the last 3 degrees at the poles) so the polar rows don't blow up. Heights are exaggerated by
--exaggeration (default 2.0): the 1.9 km/pixel LOLA grid smooths crater walls, and the game has no cast shadows.

Usage: python -I tools/moon_maps.py <colour.tif> <height.tif> <out_dir> [--exaggeration 2.0]
"""
import argparse
import math
import os

import numpy as np
from PIL import Image

COLOUR_SIZE, COLOUR_MODES = (8192, 4096), ("RGB",)
HEIGHT_SIZE, HEIGHT_MODES = (5760, 2880), ("I;16", "I;16L")
# Keep PIL's decompression-bomb guard, raised just to the largest source we read (it errors at 2x this, warns above).
Image.MAX_IMAGE_PIXELS = COLOUR_SIZE[0] * COLOUR_SIZE[1]
MOON_RADIUS_M = 1737400.0
NORMAL_SIZE = (4096, 2048)


def _open_checked(src, size, modes, what):
    """Open lazily (header only) and check size and mode before any pixel is decoded."""
    im = Image.open(src)
    if im.size != size or im.mode not in modes:
        im.close()
        raise SystemExit("unexpected %s map %s %s (want %s %s)" % (what, im.size, im.mode, size, "/".join(modes)))
    return im


def bake_colour(src, out_path):
    im = _open_checked(src, COLOUR_SIZE, COLOUR_MODES, "colour")
    im.save(out_path, "JPEG", quality=95, subsampling=0, optimize=True)
    print("colour ->", out_path, os.path.getsize(out_path) // 1024, "KiB")


def bake_normal(src, out_path, exaggeration):
    im = _open_checked(src, HEIGHT_SIZE, HEIGHT_MODES, "height")
    h = np.asarray(im, dtype=np.float32)
    if h.ndim != 2:
        raise SystemExit("height map must be single-channel")
    hm = (h - 20000.0) * 0.5 * exaggeration  # metres (exaggerated)
    rows, cols = hm.shape
    lat = np.radians(90.0 - (np.arange(rows) + 0.5) * 180.0 / rows)
    coslat = np.maximum(np.cos(lat), 0.05)[:, None]
    dx = 2.0 * math.pi * MOON_RADIUS_M * coslat / cols  # metres per pixel, east-west
    dy = math.pi * MOON_RADIUS_M / rows                 # metres per pixel, north-south
    # Central differences; longitude wraps, the polar rows use one-sided differences.
    gx = (np.roll(hm, -1, axis=1) - np.roll(hm, 1, axis=1)) / (2.0 * dx)  # dh/d(east)
    up = np.vstack([hm[:1], hm[:-1]])    # the row to the north
    down = np.vstack([hm[1:], hm[-1:]])  # the row to the south
    span = np.full((rows, 1), 2.0 * dy, dtype=np.float32)
    span[0] = span[-1] = dy
    gy = (up - down) / span              # dh/d(north)
    del up, down, hm
    # Area-average the slopes down to the game size, then build unit normals.
    gx = np.asarray(Image.fromarray(gx.astype(np.float32), "F").resize(NORMAL_SIZE, Image.BOX), dtype=np.float32)
    gy = np.asarray(Image.fromarray(gy.astype(np.float32), "F").resize(NORMAL_SIZE, Image.BOX), dtype=np.float32)
    inv = 1.0 / np.sqrt(gx * gx + gy * gy + 1.0)
    n = np.stack([-gx * inv, -gy * inv, inv], axis=-1)
    slope = np.degrees(np.arccos(inv))
    print("slope deg (exaggerated): median %.2f, p99 %.2f, max %.1f" % (np.median(slope), np.percentile(slope, 99), slope.max()))
    rgb = np.clip(np.rint((n * 0.5 + 0.5) * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(rgb, "RGB").save(out_path, "PNG", optimize=True)
    print("normal ->", out_path, os.path.getsize(out_path) // 1024, "KiB")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("colour")
    ap.add_argument("height")
    ap.add_argument("out_dir")
    ap.add_argument("--exaggeration", type=float, default=2.0)
    a = ap.parse_args()
    if not 1.0 <= a.exaggeration <= 2.0:
        raise SystemExit("exaggeration must be 1-2")
    bake_colour(a.colour, os.path.join(a.out_dir, "moon_lroc_8k.jpg"))
    bake_normal(a.height, os.path.join(a.out_dir, "moon_normal_4k.png"), a.exaggeration)


if __name__ == "__main__":
    main()
