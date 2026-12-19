"""Derive Assets/Landfall/Data/bright_stars.txt from the Yale Bright Star Catalogue (VizieR V/50).

Run from anywhere:  python -I reference/tools/stars_03_bright.py
Stdlib only, no network. Input: reference/raw/stars/bsc5/catalog.gz (saved by stars_01_fetch.py), read with the
byte layout of reference/raw/stars/bsc5/ReadMe. Keeps every entry with a J2000 position and V <= 6.5.
RA and Dec are converted from sexagesimal to degrees (6 decimals, finer than the catalog's 0.1 s / 1");
proper motions, V and B-V are copied as printed.
"""
import gzip
import hashlib
import os

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
SRC = os.path.join(ROOT, "reference", "raw", "stars", "bsc5", "catalog.gz")
OUT = os.path.join(ROOT, "Assets", "Landfall", "Data", "bright_stars.txt")
VMAX = 6.5


def field(line, a, b):
    """Bytes a..b (1-based, inclusive) as in the ReadMe."""
    return line[a - 1:b].strip()


def num(s):
    """Copy a printed number, normalising only a bare leading sign/point form like '-.012' to '-0.012'."""
    if s.startswith("."):
        return "0" + s
    if s.startswith("-.") or s.startswith("+."):
        return s[0] + "0" + s[1:]
    return s


def main():
    raw = open(SRC, "rb").read()
    sha = hashlib.sha256(raw).hexdigest()
    lines = gzip.decompress(raw).decode("ascii").split("\n")
    out = []
    skipped_nopos = skipped_faint = 0
    for line in lines:
        if not line.strip():
            continue
        line = line.ljust(197)
        hr = int(field(line, 1, 4))
        if not field(line, 76, 77):
            skipped_nopos += 1
            continue
        v = field(line, 103, 107)
        if not v or float(v) > VMAX:
            skipped_faint += 1
            continue
        ra = 15.0 * (int(field(line, 76, 77)) + int(field(line, 78, 79)) / 60.0 + float(field(line, 80, 83)) / 3600.0)
        dec = int(field(line, 85, 86)) + int(field(line, 87, 88)) / 60.0 + int(field(line, 89, 90)) / 3600.0
        if field(line, 84, 84) == "-":
            dec = -dec
        name = " ".join(field(line, 5, 14).split())
        out.append("\t".join([
            str(hr), field(line, 26, 31), name, "%.6f" % ra, "%.6f" % dec,
            num(field(line, 149, 154)), num(field(line, 155, 160)), num(v), num(field(line, 110, 114)),
        ]))
    head = [
        "# Bright stars for the sky renderer, V <= %.1f." % VMAX,
        "# Source: The Bright Star Catalogue, 5th Revised Ed. (Preliminary Version), Hoffleit D., Warren Jr W.H.,",
        "#   Astronomical Data Center, NSSDC/ADC (1991); CDS/VizieR catalogue V/50, file catalog.gz",
        "#   (sha256 %s)." % sha,
        "# Derived by reference/tools/stars_03_bright.py; terms of use in bright_stars_LICENCE.txt beside this file.",
        "# Kept: %d entries with a J2000 position and V <= %.1f. Dropped: %d without a position (novae and other"
        % (len(out), VMAX, skipped_nopos),
        "#   objects removed from the catalog), %d fainter than V %.1f or without V." % (skipped_faint, VMAX),
        "# Columns, tab-separated:",
        "#   HR      Harvard Revised number",
        "#   HD      Henry Draper number (empty if none)",
        "#   name    Flamsteed number and Bayer designation as in BSC5 (may be empty)",
        "#   ra      right ascension, equinox and epoch J2000 (FK5), degrees (from the catalog's h m s, 0.1 s)",
        "#   dec     declination, equinox and epoch J2000 (FK5), degrees (from the catalog's d m s, 1 arcsec)",
        "#   pmra    proper motion in RA times cos(dec), arcsec/yr (as printed)",
        "#   pmdec   proper motion in Dec, arcsec/yr (as printed)",
        "#   v       V magnitude (as printed)",
        "#   bv      B-V colour index, magnitudes (as printed; empty if none)",
        "#HR\tHD\tname\tra\tdec\tpmra\tpmdec\tv\tbv",
    ]
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="ascii", newline="\n") as f:
        f.write("\n".join(head + out) + "\n")
    print("wrote", OUT, len(out), "stars;", skipped_nopos, "without position;", skipped_faint, "faint")


if __name__ == "__main__":
    main()
