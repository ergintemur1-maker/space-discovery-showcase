"""Resize NASA's Blue Marble (public domain) for the Live sky spot picker.

Input (untrusted download: only read as image data; size and mode are checked from the header before any pixel is
decoded, and PIL's decompression-bomb limit stays on):
  art/sources/nasa/bluemarble/world.topo.bathy.200412.3x5400x2700.jpg  5400x2700 RGB, Blue Marble Next Generation,
  topography + bathymetry, December 2004 (NASA Earth Observatory, Reto Stoeckli).

The map is equirectangular: column x -> longitude -180 + (x + 0.5) * 360 / W (west edge at the left), row y ->
latitude 90 - (y + 0.5) * 180 / H (north at the top). Resizing keeps that mapping.

Output: game/Assets/Art/Maps/bluemarble_4096.jpg  4096x2048 RGB, JPEG quality 90 (Unity: sRGB, no mips, clamp).
Usage: python -I tools/bluemarble_map.py <src.jpg> <out.jpg>
"""
import sys

from PIL import Image

SRC_SIZE, SRC_MODES = (5400, 2700), ("RGB",)
Image.MAX_IMAGE_PIXELS = SRC_SIZE[0] * SRC_SIZE[1]
OUT_SIZE = (4096, 2048)


def main(src, dst):
    im = Image.open(src)
    if im.format != "JPEG" or im.size != SRC_SIZE or im.mode not in SRC_MODES:
        raise SystemExit(f"unexpected image {im.format} {im.size} {im.mode}")
    out = im.convert("RGB").resize(OUT_SIZE, Image.LANCZOS)
    out.save(dst, "JPEG", quality=90, optimize=True)
    print(f"{dst}: {out.size[0]}x{out.size[1]} {out.mode}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    main(sys.argv[1], sys.argv[2])
