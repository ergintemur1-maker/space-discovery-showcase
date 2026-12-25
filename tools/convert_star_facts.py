"""Build star_facts.csv: one row per HR of bsc5.csv, with parallax and a B-V-known flag.

Usage: python -I tools/convert_star_facts.py <bsc5 catalog.gz> <bsc5.csv> <hip_main.dat> <hip2.dat.gz> <out.csv>

Output header: hr,parallax_mas,parallax_err_mas,bv_known (rows in bsc5.csv order,
invariant-culture numbers, LF line endings). bv_known = 1 when the BSC5 B-V field
is not blank (bsc5.csv itself fills blanks with 0.65).

Byte positions (1-based, from each ReadMe):
  V/50 catalog.gz:   HR 1-4, HD 26-31, B-V 110-114
  I/239 hip_main.dat: HIP 9-14, HD 391-396
  I/311 hip2.dat:    HIP 1-6, Plx 44-50 (mas), e_Plx 84-89 (mas)

Join: BSC5 HR -> HD -> HIP (I/239) -> Plx, e_Plx (I/311). An HD with several HIP
numbers keeps the one with the smallest e_Plx. Stars with no HD, no HIP, no I/311
entry or a parallax <= 0 get empty parallax fields.
"""
import gzip
import sys


def field(line, a, b):
    return line[a - 1:b].strip()


def read_bsc5(src):
    """Return {hr: (hd or None, bv_known)} from the V/50 catalog.gz."""
    out = {}
    with gzip.open(src, "rt", encoding="ascii", errors="replace") as f:
        for n, line in enumerate(f, 1):
            line = line.rstrip()
            if not line.strip():
                continue
            hr = field(line, 1, 4)
            if not hr:
                sys.exit("catalog.gz line %d: no HR number" % n)
            hd = field(line, 26, 31)
            out[int(hr)] = (int(hd) if hd else None, 1 if field(line, 110, 114) else 0)
    return out


def read_hr_order(csv_path):
    with open(csv_path, "r", encoding="ascii") as f:
        next(f)
        return [int(l.split(",", 1)[0]) for l in f if l.strip()]


def read_hd_to_hips(path):
    """Return {hd: [hip, ...]} from hip_main.dat."""
    out = {}
    with open(path, "r", encoding="ascii", errors="replace") as f:
        for n, line in enumerate(f, 1):
            hd, hip = field(line, 391, 396), field(line, 9, 14)
            if hd and hip:
                try:
                    out.setdefault(int(hd), []).append(int(hip))
                except ValueError:
                    sys.exit("hip_main.dat line %d: bad HIP/HD numbers %r %r" % (n, hip, hd))
    return out


def read_hip2(path):
    """Return {hip: (plx_mas, e_plx_mas)} from hip2.dat.gz."""
    out = {}
    with gzip.open(path, "rt", encoding="ascii", errors="replace") as f:
        for n, line in enumerate(f, 1):
            plx, err, hip = field(line, 44, 50), field(line, 84, 89), field(line, 1, 6)
            if not (hip and plx and err):
                continue
            try:
                out[int(hip)] = (float(plx), float(err))
            except ValueError:
                sys.exit("hip2.dat line %d: bad HIP/Plx/e_Plx %r %r %r" % (n, hip, plx, err))
    return out


def convert(catalog_gz, bsc5_csv, hip_main, hip2, dst):
    bsc = read_bsc5(catalog_gz)
    order = read_hr_order(bsc5_csv)
    hd_hips = read_hd_to_hips(hip_main)
    plx_by_hip = read_hip2(hip2)
    out = ["hr,parallax_mas,parallax_err_mas,bv_known"]
    with_plx = no_hip = bv_unknown = 0
    for hr in order:
        if hr not in bsc:
            sys.exit("HR %d is in %s but not in %s" % (hr, bsc5_csv, catalog_gz))
        hd, known = bsc[hr]
        bv_unknown += 1 - known
        cands = [plx_by_hip[h] + (h,) for h in hd_hips.get(hd, []) if h in plx_by_hip] if hd else []
        if not cands:
            no_hip += 1
        best = min(cands, key=lambda c: (c[1], c[2])) if cands else None
        if best and best[0] > 0:
            with_plx += 1
            out.append("%d,%.2f,%.2f,%d" % (hr, best[0], best[1], known))
        else:
            out.append("%d,,,%d" % (hr, known))
    with open(dst, "w", encoding="ascii", newline=chr(10)) as f:
        f.write(chr(10).join(out) + chr(10))
    print("rows", len(order), "with parallax", with_plx, "no HIP", no_hip, "B-V unknown", bv_unknown)


if __name__ == "__main__":
    if len(sys.argv) != 6:
        sys.exit(__doc__)
    convert(*sys.argv[1:])
