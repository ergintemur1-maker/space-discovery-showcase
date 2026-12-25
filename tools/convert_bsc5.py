"""Convert the Yale Bright Star Catalogue (CDS V/50 catalog.gz) to bsc5.csv.

Usage: python -I tools/convert_bsc5.py <catalog.gz> <out.csv>

Byte positions (1-based, from the V/50 ReadMe): HR 1-4, RAh 76-77, RAm 78-79,
RAs 80-83, DE- 84, DEd 85-86, DEm 87-88, DEs 89-90, Vmag 103-107, B-V 110-114.
Rows without a position (removed novae etc.) are skipped. Missing B-V -> 0.65.
Output is J2000, invariant-culture numbers, LF line endings.
"""
import gzip
import sys

DEFAULT_BV = "0.65"


def field(line, a, b):
    return line[a - 1:b].strip()


def convert(src, dst):
    kept = skipped = 0
    out = ["hr,ra_deg,dec_deg,vmag,bv"]
    with gzip.open(src, "rt", encoding="ascii", errors="replace") as f:
        for line in f:
            line = line.rstrip("\r\n")
            if not line.strip():
                continue
            hr = field(line, 1, 4)
            rah, ram, ras = field(line, 76, 77), field(line, 78, 79), field(line, 80, 83)
            sign, ded, dem, des = line[83:84], field(line, 85, 86), field(line, 87, 88), field(line, 89, 90)
            vmag, bv = field(line, 103, 107), field(line, 110, 114)
            if not (hr and rah and ram and ras and ded and dem and des and sign in "+-" and sign.strip() and vmag):
                skipped += 1
                print("skip HR", hr, file=sys.stderr)
                continue
            ra = (int(rah) + int(ram) / 60.0 + float(ras) / 3600.0) * 15.0
            dec = int(ded) + int(dem) / 60.0 + int(des) / 3600.0
            if sign == "-":
                dec = -dec
            out.append("%d,%.5f,%.5f,%s,%s" % (int(hr), ra, dec, "%.2f" % float(vmag), "%.2f" % float(bv) if bv else DEFAULT_BV))
            kept += 1
    with open(dst, "w", encoding="ascii", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    print("kept", kept, "skipped", skipped)


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    convert(sys.argv[1], sys.argv[2])
