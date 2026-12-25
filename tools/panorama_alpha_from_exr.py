"""Write game/Assets/Art/Panoramas/galata_night_alpha.png (8-bit, one channel, rows top-down) from the alpha of
galata_night.exr. Unity's BC6H drops alpha, so the Panorama shader reads night alpha from this PNG.

Plan 2a Task 7: render_panos.alpha_mask() saved an all-zero PNG (Blender save_render of a new byte image);
this rebuilds it outside Blender. Needs numpy only (own minimal EXR reader: scanline, NONE/ZIPS/ZIP, HALF/FLOAT
channels; own 8-bit greyscale PNG writer), so render_panos.alpha_mask() runs the same code inside Blender (Task 8).

    python -I tools/panorama_alpha_from_exr.py [night.exr] [out.png]
"""
import os
import struct
import sys
import zlib

import numpy as np


def read_exr(path):
    f = open(path, 'rb').read()
    assert struct.unpack_from('<i', f, 0)[0] == 20000630
    p = 8; hdr = {}
    while True:
        e = f.index(b'\0', p); name = f[p:e].decode(); p = e + 1
        if not name: break
        e = f.index(b'\0', p); typ = f[p:e].decode(); p = e + 1
        size = struct.unpack_from('<i', f, p)[0]; p += 4
        hdr[name] = (typ, f[p:p+size]); p += size
    ch = []; d = hdr['channels'][1]; q = 0
    while d[q] != 0:
        e = d.index(b'\0', q); n = d[q:e].decode(); q = e + 1
        pt, = struct.unpack_from('<i', d, q); q += 16
        ch.append((n, pt))
    comp = hdr['compression'][1][0]
    x0, y0, x1, y1 = struct.unpack('<4i', hdr['dataWindow'][1])
    W, H = x1 - x0 + 1, y1 - y0 + 1
    lpb = {0: 1, 2: 1, 3: 16}[comp]
    nblk = (H + lpb - 1) // lpb
    offs = struct.unpack_from('<%dQ' % nblk, f, p)
    out = {n: np.empty((H, W), np.float32) for n, _ in ch}
    for b, o in enumerate(offs):
        y, sz = struct.unpack_from('<ii', f, o)
        raw = f[o+8:o+8+sz]
        nl = min(lpb, y1 - y + 1)
        bpp = sum(2 if t == 1 else 4 for _, t in ch)
        exp = nl * W * bpp
        if comp != 0 and len(raw) < exp:
            t = np.frombuffer(zlib.decompress(raw), np.uint8).astype(np.int32)
            t = np.cumsum(np.concatenate([[t[0]], (t[1:] - 128)])) & 0xFF  # predictor
            t = t.astype(np.uint8)
            h = (len(t) + 1) // 2
            r = np.empty_like(t); r[0::2] = t[:h]; r[1::2] = t[h:]
            raw = r.tobytes()
        q = 0; row = y - y0
        for l in range(nl):
            for n, t in ch:
                if t == 1:
                    v = np.frombuffer(raw, '<f2', W, q).astype(np.float32); q += 2 * W
                else:
                    v = np.frombuffer(raw, '<f4', W, q); q += 4 * W
                out[n][row + l] = v
    return out, W, H


def write_png_gray(path, a8):
    """8-bit greyscale PNG (rows top-down), filter 0 on every row, zlib level 9."""
    h, w = a8.shape
    raw = np.empty((h, w + 1), np.uint8)
    raw[:, 0] = 0
    raw[:, 1:] = a8

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    png = (bytes([137, 80, 78, 71, 13, 10, 26, 10]) + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 0, 0, 0, 0))
           + chunk(b"IDAT", zlib.compress(raw.tobytes(), 9)) + chunk(b"IEND", b""))
    with open(path, "wb") as f:
        f.write(png)


def alpha_png_from_exr(src, dst):
    """Write dst (8-bit alpha mask, = round(clip(A) * 255)) from src's A channel; return stats."""
    ch, w, h = read_exr(src)
    a = np.clip(ch["A"], 0.0, 1.0)
    write_png_gray(dst, np.round(a * 255.0).astype(np.uint8))
    return {"w": w, "h": h, "frac_alpha0": float((a < 1e-4).mean()), "frac_alpha_lt_half": float((a < 0.5).mean()),
            "mean": float(a.mean()), "mask_file": dst, "mask_bytes": os.path.getsize(dst)}


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    pano = os.path.join(here, "..", "game", "Assets", "Art", "Panoramas")
    src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(pano, "galata_night.exr")
    dst = sys.argv[2] if len(sys.argv) > 2 else os.path.join(pano, "galata_night_alpha.png")
    st = alpha_png_from_exr(src, dst)
    print(f"{dst}: {st['w']}x{st['h']}, alpha=0 fraction {st['frac_alpha0']:.4f}, mean {st['mean']:.4f}")


if __name__ == "__main__":
    main()
