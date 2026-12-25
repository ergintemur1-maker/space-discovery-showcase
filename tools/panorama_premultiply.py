"""Premultiply the dusk/day panoramas (straight-alpha sRGB PNG from Cycles) so the Panorama shader treats every
state the same way as night (premultiplied colour, one code path).

Why: with straight alpha the fully transparent sky texels carry rgb = 0; bilinear/mip filtering mixes that black
into the roof edge before the shader multiplies by alpha, which leaves a dark (or, after the 0.05 cut, a bright)
fringe. Premultiplied texels filter correctly.

The multiply happens in linear light: out_srgb = srgb(linear(c) * a), so the GPU's sRGB decode gives
linear(c) * a exactly as the shader wants. Alpha is kept as is. Output: 8-bit RGBA PNG (Unity stores BC7 anyway)
with a text chunk "premultiplied=1"; a file that already carries it is refused, so the tool can't run twice.

    python -I tools/panorama_premultiply.py                 # both game/Assets/Art/Panoramas/galata_{dusk,day}.png
    python -I tools/panorama_premultiply.py src.png dst.png
Needs numpy and Pillow.
"""
import os
import sys

import numpy as np
from PIL import Image, PngImagePlugin

TAG = "premultiplied"


def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def linear_to_srgb(c):
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.maximum(c, 0.0031308), 1.0 / 2.4) - 0.055)


def is_premultiplied(path):
    with Image.open(path) as im:
        return im.info.get(TAG) == "1"


def premultiply(src, dst, rows=256):
    if is_premultiplied(src):
        raise SystemExit(f"{src} is already premultiplied (text chunk {TAG}=1); use the straight original")
    with Image.open(src) as im:
        im.load()
        if im.mode != "RGBA":
            raise SystemExit(f"{src}: expected RGBA, got {im.mode}")
        px = np.asarray(im, dtype=np.uint8)
    h, w, _ = px.shape
    out = np.empty_like(px)
    for y in range(0, h, rows):                       # chunks keep the float arrays small (8K x 4K)
        c = px[y:y + rows].astype(np.float32) / 255.0
        a = c[..., 3:4]
        lin = srgb_to_linear(c[..., :3]) * a
        out[y:y + rows, :, :3] = np.round(np.clip(linear_to_srgb(lin), 0.0, 1.0) * 255.0).astype(np.uint8)
        out[y:y + rows, :, 3] = px[y:y + rows, :, 3]
    meta = PngImagePlugin.PngInfo()
    meta.add_text(TAG, "1")
    Image.fromarray(out, "RGBA").save(dst, pnginfo=meta, compress_level=9)
    a = px[..., 3]
    bad = int(((a == 0) & (out[..., :3].max(axis=2) > 0)).sum())
    print(f"{dst}: {w}x{h}, alpha 0: {(a == 0).mean():.4f}, rgb>0 where alpha 0 after: {bad}")
    return bad


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    pano = os.path.join(here, "..", "game", "Assets", "Art", "Panoramas")
    if len(sys.argv) == 3:
        premultiply(sys.argv[1], sys.argv[2])
    else:
        for n in ("galata_dusk", "galata_day"):
            p = os.path.join(pano, n + ".png")
            premultiply(p, p)


if __name__ == "__main__":
    main()
