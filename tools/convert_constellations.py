"""Convert d3-celestial constellation data to constellations.json for the star chart.

Usage: python -I tools/convert_constellations.py <constellations.lines.json> <constellations.json> <out.json>

Inputs are GeoJSON from https://github.com/ofrohn/d3-celestial (data/ folder).
Longitude there is -180..180 degrees; the output uses RA 0..360 degrees.
Output: { "lines": [[[ra,dec],...],...], "labels": [{ "name", "ra", "dec" }] }
Labels use the official IAU (Latin) name from properties.name, never the descriptive
properties.en ("Big Dipper" etc.), at the feature's Point position. Names are made plain
ASCII: non-ASCII spaces become a normal space, accents are stripped (Bootes).
d3-celestial has 89 entries because Serpens is split into Serpens Caput and Serpens Cauda;
the IAU has one Serpens, so they are merged into a single "Serpens" label placed at
Caput's position (the lines are kept as they are). The result must be 88 unique labels.
Invariant-culture numbers, LF line endings.
"""
import json
import sys
import unicodedata


def ra(lon):
    return round(lon % 360.0, 4)


def clean_name(n):
    n = n.replace("�", "o").replace("ö", "o")  # Bo?tes: the source has a mangled o-umlaut
    n = unicodedata.normalize("NFKD", n)
    n = "".join(ch for ch in n if not unicodedata.combining(ch))
    n = " ".join(n.split())  # also folds U+2005 and other odd spaces
    return n


def convert(lines_path, names_path, out_path):
    with open(lines_path, encoding="utf-8") as f:
        lines_gj = json.load(f)
    with open(names_path, encoding="utf-8") as f:
        names_gj = json.load(f)

    lines = []
    for feat in lines_gj["features"]:
        g = feat["geometry"]
        parts = g["coordinates"] if g["type"] == "MultiLineString" else [g["coordinates"]]
        for part in parts:
            lines.append([[ra(p[0]), round(p[1], 4)] for p in part])

    labels = []
    for feat in names_gj["features"]:
        lon, lat = feat["geometry"]["coordinates"]
        name = clean_name(feat["properties"]["name"])
        if name == "Serpens Cauda":
            continue  # merged into Serpens (Caput position)
        if name == "Serpens Caput":
            name = "Serpens"
        labels.append({"name": name, "ra": ra(lon), "dec": round(lat, 4)})

    names = [l["name"] for l in labels]
    assert len(names) == 88 and len(set(names)) == 88, "expected 88 unique IAU labels, got %d" % len(set(names))
    assert all(n.isascii() for n in names), "non-ASCII label"

    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"lines": lines, "labels": labels}, f, separators=(",", ":"), ensure_ascii=False)
        f.write("\n")
    print("lines:", len(lines), "labels:", len(labels))


if __name__ == "__main__":
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    convert(*sys.argv[1:])
