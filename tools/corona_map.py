"""Bake the game's solar corona from a NASA total-eclipse photo (public domain).

Input (untrusted download: only read as image data, nothing in it is executed; size and mode are checked from the
header before any pixel is decoded, and PIL's decompression-bomb limit stays on):
  art/sources/nasa/corona/NHQ201708210100_orig.tif  3186x2527 RGB, NASA/Aubrey Gemignani, total solar eclipse of
  2017-08-21 above Madras, Oregon (https://images.nasa.gov/details/NHQ201708210100), 1/8 s at 600 mm.

What it does: finds the Moon's dark disc (centre and radius from the dark pixels inside the bright ring), takes the
sky level from the frame's corners and subtracts it, crops a square centred on the Moon CROP_RADII Moon radii each
way, fades the corona to 0 over the outer FADE_FROM..1 of that half-width (the photo's edge never shows), sets the
Moon's disc itself to black (the game draws its own Moon in front), and writes it at OUT_SIZE.
The photo's Moon radius is then MOON_UV = 0.5 / CROP_RADII of the texture's width (SolarSystemRenderer.CoronaMoonUv).

Output: game/Assets/Art/Sky/corona_2017.png  1024x1024 RGB (Unity: sRGB, mips, clamp).
Usage: python -I tools/corona_map.py <photo.tif> <out.png>
"""
import sys

import numpy as np
from PIL import Image

SRC_SIZE, SRC_MODES = (3186, 2527), ("RGB",)
Image.MAX_IMAGE_PIXELS = SRC_SIZE[0] * SRC_SIZE[1]
CROP_RADII = 2.2
FADE_FROM = 0.78
OUT_SIZE = 1024


def main(src, dst):
    im = Image.open(src)
    if im.size != SRC_SIZE or im.mode not in SRC_MODES:
        raise SystemExit(f"unexpected image {im.size} {im.mode}")
    a = np.asarray(im.convert("RGB"), dtype=np.float32) / 255.0
    h, w, _ = a.shape
    lum = a @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)

    # Sky level: median of the four corners (64 px squares).
    c = 64
    sky = float(np.median(np.concatenate([lum[:c, :c].ravel(), lum[:c, -c:].ravel(), lum[-c:, :c].ravel(), lum[-c:, -c:].ravel()])))

    # The Moon: dark pixels in the middle half of the frame (the corona around it is bright).
    yy, xx = np.mgrid[0:h, 0:w]
    mid = (abs(xx - w / 2) < w / 4) & (abs(yy - h / 2) < h / 4)
    dark = mid & (lum < sky + 0.08)
    n = int(dark.sum())
    cx, cy = float(xx[dark].mean()), float(yy[dark].mean())
    r = (n / np.pi) ** 0.5
    print(f"sky {sky:.3f}; Moon centre ({cx:.1f}, {cy:.1f}) radius {r:.1f} px; dark pixels {n}")

    half = CROP_RADII * r
    if cx - half < 0 or cy - half < 0 or cx + half > w or cy + half > h:
        print("note: the crop runs past the frame; outside is filled with the sky level (faded to 0 anyway)")
    # Resample: output pixel -> source position.
    g = (np.arange(OUT_SIZE, dtype=np.float32) + 0.5) / OUT_SIZE * 2.0 - 1.0  # -1..1
    gx, gy = np.meshgrid(g, g)
    sx = cx + gx * half
    sy = cy + gy * half
    x0 = np.clip(np.floor(sx).astype(int), 0, w - 2)
    y0 = np.clip(np.floor(sy).astype(int), 0, h - 2)
    fx = np.clip(sx - x0, 0, 1)[..., None]
    fy = np.clip(sy - y0, 0, 1)[..., None]
    out = (a[y0, x0] * (1 - fx) * (1 - fy) + a[y0, x0 + 1] * fx * (1 - fy)
           + a[y0 + 1, x0] * (1 - fx) * fy + a[y0 + 1, x0 + 1] * fx * fy)
    inside = (sx >= 0) & (sx <= w - 1) & (sy >= 0) & (sy <= h - 1)
    out[~inside] = sky

    rad = np.sqrt(gx * gx + gy * gy)  # 1 = the crop's half-width
    out = np.clip(out - sky, 0.0, None) / max(1e-6, 1.0 - sky)
    t = np.clip((rad - FADE_FROM) / (1.0 - FADE_FROM), 0.0, 1.0)
    fade = 1.0 - t * t * (3.0 - 2.0 * t)
    out *= fade[..., None]
    out[rad * CROP_RADII < 1.0] = 0.0  # the Moon's disc
    Image.fromarray((np.clip(out, 0, 1) * 255.0 + 0.5).astype(np.uint8), "RGB").save(dst, optimize=True)
    print(f"wrote {dst} {OUT_SIZE}x{OUT_SIZE}; Moon radius = {0.5 / CROP_RADII:.4f} of the width")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    main(sys.argv[1], sys.argv[2])
