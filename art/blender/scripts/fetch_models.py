"""Fetch the CC0 Poly Haven models used by props.py (Plan 2a, Task 3 polish).

Run with plain Python from the repo root (not inside Blender):
    python -I art/blender/scripts/fetch_models.py

Downloads the glTF version (1k textures) of each model from the Poly Haven
API (https://api.polyhaven.com/files/<asset>) into art/models/polyhaven/<asset>/.
Only .gltf / .bin / .jpg / .png files are written; nothing is executed.
"""
import json
import os
import posixpath
import urllib.parse
import urllib.request

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "models", "polyhaven"))
UA = {"User-Agent": "asset-fetch/1.0"}
MODELS = ["jacaranda_tree", "outdoor_table_chair_set_01", "plastic_monobloc_chair_01", "metal_trash_can",
          "street_lamp_01"]
OK_EXT = (".gltf", ".bin", ".jpg", ".png")
# Standing download approval covers these two sources only.
ALLOWED_HOSTS = ("api.polyhaven.com", "dl.polyhaven.org", "polyhaven.com", "ambientcg.com")
ALLOWED_SUFFIXES = (".polyhaven.org", ".ambientcg.com")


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
    with OPENER.open(urllib.request.Request(check_host(url), headers=UA), timeout=300) as r:
        check_host(r.geturl())           # redirects must stay on the allow-list too
        return r.read()


def safe_join(base, rel):
    rel = posixpath.normpath(rel.replace("\\", "/"))
    if rel.startswith("/") or rel.startswith("..") or ":" in rel or not rel.lower().endswith(OK_EXT):
        raise RuntimeError(f"refusing path {rel}")
    return os.path.join(base, *rel.split("/"))


def fetch(asset, res="1k"):
    out = os.path.join(ROOT, asset)
    os.makedirs(out, exist_ok=True)
    files = json.loads(get(f"https://api.polyhaven.com/files/{asset}"))
    entry = files["gltf"][res]["gltf"]
    main = entry["url"].rsplit("/", 1)[1]
    jobs = [(main, entry["url"], entry.get("size"))] + [(k, v["url"], v.get("size"))
                                                         for k, v in entry.get("include", {}).items()]
    got = []
    for rel, url, size in jobs:
        dst = safe_join(out, rel)
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        # re-fetch missing files and files whose size differs from the API (truncated downloads)
        if not os.path.exists(dst) or (size is not None and os.path.getsize(dst) != size):
            data = get(url)
            if size is not None and len(data) != size:
                raise RuntimeError(f"{rel}: got {len(data)} bytes, API says {size}")
            with open(dst, "wb") as f:
                f.write(data)
        got.append(rel)
    return got


if __name__ == "__main__":
    for a in MODELS:
        print(a, fetch(a), flush=True)
