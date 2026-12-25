"""Fetch the CC0 PBR texture sets used by materials.py (Plan 2a, Task 3).

Run with plain Python from the repo root (not inside Blender):
    python -I art/blender/scripts/fetch_textures.py

Sources (standing approval: polyhaven.com and ambientcg.com only):
  * Poly Haven API  https://api.polyhaven.com/files/<asset>  -> 2K JPG maps
  * ambientCG       https://ambientcg.com/get?file=<Asset>_2K-JPG.zip
Only image files (.jpg/.png) are written; nothing downloaded is executed.
Files land in art/textures/<polyhaven|ambientcg>/<asset>/ (Git LFS).
"""
import io
import json
import os
import sys
import urllib.parse
import urllib.request
import zipfile

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "textures"))
UA = {"User-Agent": "asset-fetch/1.0"}
# Standing download approval covers these two sources only.
ALLOWED_HOSTS = ("api.polyhaven.com", "dl.polyhaven.org", "polyhaven.com", "ambientcg.com")
ALLOWED_SUFFIXES = (".polyhaven.org", ".ambientcg.com")
MAX_MEMBER = 200 * 1024 * 1024      # bytes; larger zip members are refused

# asset -> (resolution, maps); maps are Poly Haven map keys
POLYHAVEN = {
    "painted_plaster_wall": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "worn_plaster_wall": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "beige_wall_001": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "white_sandstone_blocks_02": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "cobblestone_floor_08": ("2k", ["Diffuse", "Rough", "nor_gl", "Displacement"]),
    "ceramic_roof_01": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "castle_wall_slates": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "painted_metal_shutter": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "distressed_painted_planks": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "concrete_floor_worn_001": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "worn_asphalt": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    # polish pass (Checkpoint 2b)
    "cobblestone_square": ("2k", ["Diffuse", "Rough", "nor_gl", "Displacement"]),
    "medieval_blocks_03": ("2k", ["Diffuse", "Rough", "nor_gl"]),
    "red_bricks_04": ("2k", ["Diffuse", "Rough", "nor_gl"]),
}
AMBIENTCG = ["PaintedMetal004"]
ACG_KEEP = ("_Color.", "_Roughness.", "_NormalGL.", "_Metalness.", "_Displacement.")


def check_host(url):
    u = urllib.parse.urlsplit(url)
    host = (u.hostname or "").lower()
    if u.scheme != "https" or not (host in ALLOWED_HOSTS or host.endswith(ALLOWED_SUFFIXES)):
        raise RuntimeError(f"refusing download host {host!r} ({url})")
    return url


class _CheckedRedirects(urllib.request.HTTPRedirectHandler):
    """Check every redirect target against the allow-list BEFORE following it."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        check_host(newurl)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


OPENER = urllib.request.build_opener(_CheckedRedirects)


def get(url):
    with OPENER.open(urllib.request.Request(check_host(url), headers=UA), timeout=120) as r:
        final = r.geturl()
        check_host(final)                # redirects must stay on the allow-list too
        return r.read()


def fetch_polyhaven(asset, res, maps):
    out = os.path.join(ROOT, "polyhaven", asset)
    os.makedirs(out, exist_ok=True)
    files = json.loads(get(f"https://api.polyhaven.com/files/{asset}"))
    got = []
    for m in maps:
        if m not in files and m == "Rough":
            continue
        entry = files[m][res]["jpg"]
        name = entry["url"].rsplit("/", 1)[1]
        if not name.lower().endswith((".jpg", ".png")):
            raise RuntimeError(f"unexpected file {name}")
        dst = os.path.join(out, name)
        if not os.path.exists(dst) or os.path.getsize(dst) != entry["size"]:
            data = get(entry["url"])
            if len(data) != entry["size"]:      # truncated download: do not keep it
                raise RuntimeError(f"{name}: got {len(data)} bytes, API says {entry['size']}")
            with open(dst, "wb") as f:
                f.write(data)
        got.append(name)
    return got


def fetch_ambientcg(asset):
    out = os.path.join(ROOT, "ambientcg", asset)
    os.makedirs(out, exist_ok=True)
    data = get(f"https://ambientcg.com/get?file={asset}_2K-JPG.zip")
    got = []
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        for info in z.infolist():
            base = os.path.basename(info.filename)
            if base != info.filename or not base.lower().endswith((".jpg", ".png")):
                continue
            if not any(k in base for k in ACG_KEEP):
                continue
            if info.file_size > MAX_MEMBER:
                raise RuntimeError(f"{base}: zip member {info.file_size} bytes exceeds cap")
            with open(os.path.join(out, base), "wb") as f:
                f.write(z.read(info))
            got.append(base)
    return got


def main():
    report = {}
    for a, (res, maps) in POLYHAVEN.items():
        report[a] = fetch_polyhaven(a, res, maps)
        print(a, report[a], flush=True)
    for a in AMBIENTCG:
        report[a] = fetch_ambientcg(a)
        print(a, report[a], flush=True)
    return report


if __name__ == "__main__":
    main()
    sys.exit(0)
