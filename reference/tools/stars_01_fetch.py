"""Fetch the raw star data behind NavStars.cs and Assets/Landfall/Data/bright_stars.txt.

Run from anywhere:  python -I reference/tools/stars_01_fetch.py
Stdlib only. Re-runnable: existing raw files are kept, only missing ones are fetched.
Everything lands in reference/raw/stars/ byte-for-byte; reference/SOURCES.stars.part.tsv is
rewritten from the files on disk (id, url, page, retrieved, sha256, raw_path).

Sources:
  * SIMBAD via the CDS Sesame resolver (all identifiers, -oxpI): HIP and HD numbers for each
    navigational star, resolved twice: by the USNO service name (usno_star_names.tsv) and by
    the Wikipedia article title of the same Almanac number (navstar_list_wikipedia.wikitext).
  * VizieR I/311/hip2 (Hipparcos new reduction, van Leeuwen 2007): ICRS position at J1991.25,
    proper motion, parallax.
  * VizieR I/239/hip_main (Hipparcos 1997): V, B-V, HD number, multiplicity fields.
  * VizieR III/252/table8 (Pulkovo radial velocities, Gontcharov 2006): radial velocity.
  * VizieR V/50 (Yale Bright Star Catalogue, 5th rev. ed.): ReadMe and catalog.gz.
  * VizieR rules-of-usage page (via the Internet Archive; cds.unistra.fr was serving an
    'unavailable' page on the retrieval date).
  * ERFA (BSD-licensed C port of IAU SOFA): source files whose constants StarPlace uses
    (frame bias, Schwarzschild radius of the Sun, aberration and light-deflection formulas).

The CDS main VizieR host (vizier.cds.unistra.fr) answered with an 'unavailable' page on the
retrieval date, so the VizieR mirror at vizier.cfa.harvard.edu is used; Sesame on
cds.unistra.fr redirects to the mirror at vizier.idia.ac.za and the final URL is recorded.
"""
import hashlib
import os
import re
import sys
import time
import urllib.parse
import urllib.request
from datetime import datetime, timezone

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
RAW = os.path.join(ROOT, "reference", "raw", "stars")
LOG = os.path.join(RAW, "fetch_log.tsv")
PART = os.path.join(ROOT, "reference", "SOURCES.stars.part.tsv")
NAMES_TSV = os.path.join(ROOT, "Assets", "Landfall", "Core.Tests", "Fixtures", "usno_star_names.tsv")
WIKI = os.path.join(ROOT, "reference", "raw", "usno_celnav", "navstar_list_wikipedia.wikitext")
UA = "landfall-reference-harvester/1.0 (stdlib urllib)"
VIZ = "https://vizier.cfa.harvard.edu/viz-bin/asu-tsv"
VIZ_FALLBACK = "https://vizier.idia.ac.za/viz-bin/asu-tsv"
SESAME = "https://cds.unistra.fr/cgi-bin/nph-sesame/-oxpI/S?"

# Extra Hipparcos entries fetched for double-star decisions (component B of alpha Centauri).
EXTRA_HIP = [71681]

_last = [0.0]


def get(url):
    wait = 1.0 - (time.time() - _last[0])
    if wait > 0:
        time.sleep(wait)
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=120) as r:
        body = r.read()
        final = r.geturl()
    _last[0] = time.time()
    if b"Page unavailable" in body[:4000]:
        raise RuntimeError("service unavailable page from " + final)
    if b"QUERY_STATUS=ERROR" in body:
        raise RuntimeError("VizieR query error from " + final)
    return body, final


def log_entries():
    out = {}
    if os.path.exists(LOG):
        for line in open(LOG, encoding="utf-8"):
            p = line.rstrip("\n").split("\t")
            if len(p) == 5 and p[0] != "raw_path":
                out[p[0]] = p
    return out


def fetch(rel, url, page):
    path = os.path.join(RAW, rel)
    entries = log_entries()
    if os.path.exists(path) and rel in entries:
        return open(path, "rb").read()
    os.makedirs(os.path.dirname(path), exist_ok=True)
    try:
        body, final = get(url)
    except RuntimeError as err:
        if not url.startswith(VIZ):
            raise
        # Mirror database errors seen on the retrieval date: try the next VizieR mirror.
        print(err, "- retrying on", VIZ_FALLBACK)
        body, final = get(VIZ_FALLBACK + url[len(VIZ):])
    with open(path, "wb") as f:
        f.write(body)
    day = datetime.now(timezone.utc).strftime("%Y-%m-%d")
    entries[rel] = [rel, final, page, day, hashlib.sha256(body).hexdigest()]
    with open(LOG, "w", encoding="utf-8") as f:
        f.write("raw_path\turl\tpage\tretrieved\tsha256\n")
        for k in sorted(entries):
            f.write("\t".join(entries[k]) + "\n")
    print("fetched", rel, len(body), "bytes")
    return body


def nav_names():
    """(number, usno_name, wikipedia_title) for the 58 stars."""
    usno = {}
    for line in open(NAMES_TSV, encoding="utf-8"):
        if line.startswith("#") or line.startswith("service_name") or not line.strip():
            continue
        p = line.rstrip("\n").split("\t")
        usno[int(p[1])] = p[0]
    wiki = {}
    text = open(WIKI, encoding="utf-8").read()
    for m in re.finditer(r"^\| (\d+) \{\{anchor\|\d+\}\}\n\| \[\[([^]|]+)", text, re.M):
        # Article titles disambiguated as 'X (star)' are resolved as 'X'.
        wiki[int(m.group(1))] = m.group(2).replace(" (star)", "")
    m = re.search(r"\{\{anchor\|polaris\}\}.*?\n\| \[\[([^]|]+)", text, re.S)
    wiki[0] = m.group(1)
    return [(n, usno[n], wiki[n]) for n in range(58)]


def slug(s):
    return re.sub(r"[^A-Za-z0-9]+", "_", s).strip("_")


def hip_of(xml):
    m = re.search(rb"<alias>HIP (\d+)</alias>", xml)
    return int(m.group(1)) if m else None


def main():
    os.makedirs(RAW, exist_ok=True)
    hips = []
    for n, usno, wiki in nav_names():
        a = fetch("sesame/usno_%02d_%s.xml" % (n, slug(usno)), SESAME + urllib.parse.quote(usno.title()),
                  "SIMBAD via Sesame (all identifiers) for '%s'" % usno.title())
        b = fetch("sesame/wiki_%02d_%s.xml" % (n, slug(wiki)), SESAME + urllib.parse.quote(wiki),
                  "SIMBAD via Sesame (all identifiers) for '%s'" % wiki)
        ha, hb = hip_of(a), hip_of(b)
        print(n, usno, wiki, ha, hb)
        if ha is not None and ha not in hips:
            hips.append(ha)
        if hb is not None and hb not in hips:
            hips.append(hb)
    for h in EXTRA_HIP:
        if h not in hips:
            hips.append(h)
    hiplist = ",".join(str(h) for h in sorted(hips))
    fetch("hip2_navstars.tsv",
          VIZ + "?-source=I/311/hip2&-out.max=unlimited&-out.all&HIP=" + hiplist,
          "VizieR I/311/hip2 rows for the navigational-star HIP numbers")
    fetch("hip_main_navstars.tsv",
          VIZ + "?-source=I/239/hip_main&-out.max=unlimited&-out=HIP,RAICRS,DEICRS,Vmag,B-V,HD,Plx,pmRA,pmDE,"
          "CCDM,Nsys,Ncomp,MultFlag,m_HIP&HIP=" + hiplist,
          "VizieR I/239/hip_main rows (V, B-V, HD, multiplicity) for the navigational-star HIP numbers")
    fetch("pulkovo_rv_navstars.tsv",
          VIZ + "?-source=III/252/table8&-out.max=unlimited&-out.all&HIP=" + hiplist,
          "VizieR III/252/table8 (Pulkovo radial velocities) rows for the navigational-star HIP numbers")
    fetch("bsc5/ReadMe", "https://vizier.cfa.harvard.edu/ftp/cats/V/50/ReadMe",
          "VizieR V/50 Bright Star Catalogue 5th rev. ed., ReadMe")
    fetch("bsc5/catalog.gz", "https://vizier.cfa.harvard.edu/ftp/cats/V/50/catalog.gz",
          "VizieR V/50 Bright Star Catalogue 5th rev. ed., catalog.gz")
    fetch("vizier_licences.html",
          "https://web.archive.org/web/20261025102348id_/https://cds.unistra.fr/vizier-org/licences_vizier.html",
          "CDS 'Rules of usage of VizieR data' (Internet Archive capture 2026-10-25)")
    for f in ("bi00.c", "bp00.c", "rx.c", "ry.c", "rz.c", "ab.c", "ld.c", "ldsun.c", "erfam.h"):
        fetch("erfa/" + f, "https://raw.githubusercontent.com/liberfa/erfa/master/src/" + f,
              "ERFA source " + f + " (liberfa/erfa master)")

    entries = log_entries()
    with open(PART, "w", encoding="utf-8") as f:
        f.write("id\turl\tpage\tretrieved\tsha256\traw_path\n")
        for rel in sorted(entries):
            raw_path, url, page, day, sha = entries[rel]
            body = open(os.path.join(RAW, rel), "rb").read()
            if hashlib.sha256(body).hexdigest() != sha:
                sys.exit("sha256 mismatch for " + rel)
            f.write("\t".join(["stars_" + slug(rel), url, page, day, sha, "reference/raw/stars/" + rel]) + "\n")
    print("wrote", PART, len(entries), "sources")


if __name__ == "__main__":
    main()
