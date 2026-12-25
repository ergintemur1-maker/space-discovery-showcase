"""Horizon mask at 0.1 deg (3600 samples) from the night panorama's alpha edge: what the player sees IS the rule.

    python -I tools/mask_from_alpha.py [--write-content]

Reads game/Assets/Art/Panoramas/galata_night_alpha.png (8192 x 4096, 8-bit, one channel, rows top-down; the same
geometry as dusk and day). Per column: alpha below 0.05 is sky (the Panorama shader's _AlphaCut), the edge is the
first alpha = 0.5 crossing from the top, interpolated between row centres (as PanoramaTests.EdgeAlt does).
Column x -> az = (x + 0.5) * 360 / W; row y -> alt = 90 - (y + 0.5) * 180 / H (the panorama convention).
Sample i (az = i * 0.1) is the edge interpolated linearly between the two columns around it (wrapping at North).

Writes art/blender/out/galata_mask_alpha_0p1.json (3600 numbers, 3 decimals). With --write-content also replaces
istanbul_street.HorizonMaskDeg in game/Assets/Resources/Data/content.json (10 values per line, one line per degree;
the rest of the file is kept byte for byte).
Cross-check against the Blender raycast (art/blender/out/galata_mask.json, 1 deg, and galata_mask_0p1.json at
0.1 deg when present): printed, and asserted in PanoramaTests.
"""
import json
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.environ.get("STAR_DISCOVERY_REPO") or os.path.dirname(HERE)
ALPHA = os.path.join(REPO, "game", "Assets", "Art", "Panoramas", "galata_night_alpha.png")
CONTENT = os.path.join(REPO, "game", "Assets", "Resources", "Data", "content.json")
OUT = os.path.join(REPO, "art", "blender", "out", "galata_mask_alpha_0p1.json")
RAY_1 = os.path.join(REPO, "art", "blender", "out", "galata_mask.json")
RAY_01 = os.path.join(REPO, "art", "blender", "out", "galata_mask_0p1.json")

W_EXPECTED, H_EXPECTED = 8192, 4096
SAMPLES = 3600
ALPHA_CUT = 0.05
EDGE = 0.5
LOCATION = "istanbul_street"


def load_alpha(path):
    Image.MAX_IMAGE_PIXELS = W_EXPECTED * H_EXPECTED  # the guard stays, raised only to this file's size
    with Image.open(path) as im:
        if im.size != (W_EXPECTED, H_EXPECTED):
            raise ValueError("expected %dx%d, got %s" % (W_EXPECTED, H_EXPECTED, im.size))
        if im.mode not in ("L", "LA", "RGB", "RGBA"):
            raise ValueError("unexpected mode " + im.mode)
        a = np.asarray(im.convert("L"), dtype=np.float32) / 255.0
    a[a < ALPHA_CUT] = 0.0
    return a


def column_edges(a):
    """Edge altitude (deg) per column: first alpha >= 0.5 from the top, interpolated between row centres."""
    h, w = a.shape
    solid = a >= EDGE
    if not solid.any(axis=0).all():
        raise ValueError("a column has no roof at all")
    r = np.argmax(solid, axis=0)
    cols = np.arange(w)
    v = a[r, cols]
    prev = np.where(r > 0, a[np.maximum(r - 1, 0), cols], 0.0)
    rr = np.where(r == 0, 0.0, (r - 1) + (EDGE - prev) / np.maximum(v - prev, 1e-6))
    return 90.0 - (rr + 0.5) * 180.0 / h


def sample(edges, n=SAMPLES):
    w = edges.size
    caz = (np.arange(w) + 0.5) * 360.0 / w
    x = np.concatenate([caz - 360.0, caz, caz + 360.0])
    y = np.concatenate([edges, edges, edges])
    return np.interp(np.arange(n) * 360.0 / n, x, y)


def at(mask, az):
    n = mask.size
    pos = (np.asarray(az) % 360.0) / 360.0 * n
    i = np.floor(pos).astype(int) % n
    f = pos - np.floor(pos)
    return mask[i] + (mask[(i + 1) % n] - mask[i]) * f


def write_content(mask):
    text = open(CONTENT, encoding="utf-8").read()
    loc = text.index('"Id": "%s"' % LOCATION)
    key = text.index('"HorizonMaskDeg": [', loc)
    start = text.index("[", key) + 1
    end = text.index("]", start)
    line_start = text.rfind("\n", 0, key) + 1
    indent = text[line_start:key]
    inner = indent + "  "
    rows = [", ".join("%.3f" % v for v in mask[d * 10:(d + 1) * 10]) for d in range(SAMPLES // 10)]
    body = "\n" + ",\n".join(inner + r for r in rows) + "\n" + indent
    text = text[:start] + body + text[end:]
    json.loads(text)  # still valid
    with open(CONTENT, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def main(argv):
    a = load_alpha(ALPHA)
    edges = column_edges(a)
    mask = np.round(sample(edges), 3)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump([float(v) for v in mask], f)
        f.write("\n")
    print("wrote", os.path.relpath(OUT, REPO), mask.size, "samples, min %.3f max %.3f" % (mask.min(), mask.max()))

    w = edges.size
    caz = (np.arange(w) + 0.5) * 360.0 / w
    vert = np.abs(edges - at(mask, caz))
    print("vertical gap per column: > 0.25 deg %.2f %%, max %.2f (wall corners between samples)"
          % (100.0 * (vert > 0.25).mean(), vert.max()))
    for path, n in ((RAY_1, 360), (RAY_01, 3600)):
        if not os.path.exists(path):
            print("no", os.path.relpath(path, REPO))
            continue
        ray = np.array(json.load(open(path)), dtype=np.float64)
        if ray.size != n:
            print(os.path.relpath(path, REPO), "has", ray.size, "values, expected", n)
            continue
        d = np.abs(at(mask, np.arange(n) * 360.0 / n) - ray)
        print("raycast %s: within 0.5 deg %.2f %%, max %.3f, mean %.4f"
              % (os.path.relpath(path, REPO), 100.0 * (d <= 0.5).mean(), d.max(), d.mean()))
    if "--write-content" in argv:
        write_content(mask)
        print("updated", os.path.relpath(CONTENT, REPO), LOCATION + ".HorizonMaskDeg")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
