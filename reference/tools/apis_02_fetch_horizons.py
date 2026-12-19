"""Fetch JPL Horizons observer tables (geocentric and topocentric) for a fixed list of UT instants.

Run from anywhere:  python -I reference/tools/apis_02_fetch_horizons.py
Stdlib only. Re-runnable: existing raw files are kept, only missing ones are fetched.
Each response (format=text) is saved exactly as returned to reference/raw/horizons/<name>.txt,
the exact request URL to <name>.url, and (raw_path, url, retrieved_utc, sha256) is appended to
reference/raw/horizons/fetch_log.tsv.

TLS: ssd.jpl.nasa.gov chains to "Sectigo Public Server Authentication Root R46", which is missing
from macOS's /etc/ssl/cert.pem (Python's default bundle there). If verification fails, export the
system roots and point OpenSSL at them, e.g.
  security find-certificate -a -p /System/Library/Keychains/SystemRootCertificates.keychain > roots.pem
  SSL_CERT_FILE=roots.pem python -I reference/tools/apis_02_fetch_horizons.py

Times are sent as calendar dates with TIME_TYPE='UT'. Horizons' "UT" is UT1 before 1962 and
UTC from 1962 on (see the TIME block in each response footer).
"""
import hashlib
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime, timezone

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
RAW = os.path.join(ROOT, "reference", "raw", "horizons")
LOG = os.path.join(RAW, "fetch_log.tsv")
UA = "landfall-reference-harvester/1.0 (stdlib urllib)"
API = "https://ssd.jpl.nasa.gov/api/horizons.api"

# Planet ids x99 are the planet centres (bodies); 2/4/5/6 would be system barycentres.
BODIES = [("sun", "10"), ("moon", "301"), ("venus", "299"), ("mars", "499"), ("jupiter", "599"), ("saturn", "699")]

# 60 irregular UT instants, 1991-2050, denser 2024-2030 (drawn once from a seeded RNG, then fixed).
INSTANTS = [
    "1991-01-01 13:25:11", "1993-01-08 15:52:44", "1995-06-11 07:43:28", "1995-11-25 20:42:11",
    "1996-04-29 01:38:32", "2002-11-04 08:26:06", "2003-03-23 18:13:18", "2006-10-21 12:38:17",
    "2008-05-08 13:47:19", "2009-01-26 08:58:05", "2009-08-03 21:18:15", "2012-04-14 20:00:12",
    "2015-01-16 03:57:25", "2015-09-07 21:51:30", "2017-08-28 12:16:55", "2019-01-11 12:00:32",
    "2020-07-15 12:19:36", "2022-10-29 16:31:37", "2024-05-19 14:20:21", "2024-06-05 16:20:28",
    "2024-06-13 22:54:35", "2024-07-07 14:37:31", "2024-08-17 10:03:35", "2024-11-09 12:17:45",
    "2024-12-10 01:27:59", "2025-08-31 15:46:01", "2025-12-31 23:16:05", "2026-04-24 00:59:25",
    "2026-04-25 13:30:19", "2026-05-25 21:58:40", "2026-10-11 22:52:04", "2026-11-28 23:59:35",
    "2027-08-11 21:59:41", "2027-12-20 21:07:14", "2028-01-03 18:08:47", "2028-01-22 15:07:36",
    "2028-10-22 03:50:50", "2029-01-05 20:42:16", "2029-07-20 15:16:37", "2029-07-26 09:28:23",
    "2029-08-15 10:06:06", "2029-09-25 05:19:29", "2030-03-04 17:32:15", "2030-03-09 12:36:56",
    "2030-06-09 23:28:47", "2030-06-13 02:13:22", "2030-11-02 10:20:49", "2030-12-29 21:07:51",
    "2032-08-13 06:44:00", "2034-11-18 14:54:19", "2041-12-11 20:04:02", "2043-08-02 03:16:30",
    "2044-05-21 15:22:13", "2044-10-04 09:59:04", "2044-12-10 05:25:22", "2045-04-05 15:28:44",
    "2048-06-05 23:21:56", "2048-08-24 06:26:37", "2049-04-14 14:34:53", "2050-10-25 03:52:23",
]

TOPO_INSTANTS = [
    "1995-06-11 07:43:28", "2009-08-03 21:18:15", "2024-06-13 22:54:35", "2025-08-31 15:46:01",
    "2026-11-28 23:59:35", "2028-10-22 03:50:50", "2030-03-04 17:32:15", "2044-05-21 15:22:13",
]
TOPO_BODIES = [("sun", "10"), ("moon", "301"), ("venus", "299")]
# name, east longitude deg, geodetic latitude deg, altitude km (above the reference ellipsoid)
SITES = [
    ("nyc", -74.0, 40.7, 0.0),
    ("capetown", 18.4, -33.9, 0.0),
    ("eqpacific", -160.0, 0.0, 0.0),
    ("reykjavik", -21.9, 64.1, 0.05),
]

COMMON = {
    "format": "text",
    "OBJ_DATA": "'NO'",
    "MAKE_EPHEM": "'YES'",
    "EPHEM_TYPE": "'OBSERVER'",
    "TLIST_TYPE": "'CAL'",
    "TIME_TYPE": "'UT'",
    "TIME_DIGITS": "'FRACSEC'",
    "CAL_FORMAT": "'BOTH'",
    "ANG_FORMAT": "'DEG'",
    "EXTRA_PREC": "'YES'",
    "CSV_FORMAT": "'YES'",
}

_last = [0.0]


def get(url):
    delay = 2.0
    for attempt in range(6):
        wait = 1.1 - (time.monotonic() - _last[0])
        if wait > 0:
            time.sleep(wait)
        _last[0] = time.monotonic()
        try:
            req = urllib.request.Request(url, headers={"User-Agent": UA})
            with urllib.request.urlopen(req, timeout=120) as r:
                return r.read()
        except (urllib.error.URLError, TimeoutError, ConnectionError) as e:
            print(f"  attempt {attempt + 1} failed: {e}", file=sys.stderr)
            time.sleep(delay)
            delay *= 2
    raise RuntimeError(f"giving up on {url}")


def build_url(params):
    return API + "?" + urllib.parse.urlencode(params, quote_via=urllib.parse.quote, safe="")


def tlist(instants):
    return " ".join(f"'{t}'" for t in instants)


def requests():
    out = []
    # The GET API returns 502 for a 60-entry TLIST (URL ~2400 chars); 30 entries work,
    # so the 60 instants go in two parts, a (first 30) and b (last 30).
    parts = [("a", INSTANTS[:30]), ("b", INSTANTS[30:])]
    for name, cmd in BODIES:
        for part, inst in parts:
            p = dict(COMMON, COMMAND=f"'{cmd}'", CENTER="'500@399'", TLIST=tlist(inst),
                     QUANTITIES="'2,9,13,20,30'")
            out.append((f"geo_{name}_{cmd}_{part}", p))
    # Local apparent sidereal time is "TOPOCENTRIC ONLY" in Horizons, so GAST is taken as
    # LAST for a site at 0 E, 0 N, 0 km. The target does not affect quantity 7. Quantity 49
    # (UT1-UTC) is captured so tests can relate Horizons' UTC time tags to the UT1 argument.
    for part, inst in parts:
        p = dict(COMMON, COMMAND="'10'", CENTER="'coord@399'", COORD_TYPE="'GEODETIC'",
                 SITE_COORD="'0,0,0'", TLIST=tlist(inst), QUANTITIES="'7,30,49'")
        out.append((f"gast_lon0_lat0_{part}", p))
    for site, lon, lat, alt in SITES:
        for name, cmd in TOPO_BODIES:
            for mode in ("AIRLESS", "REFRACTED"):
                p = dict(COMMON, COMMAND=f"'{cmd}'", CENTER="'coord@399'", COORD_TYPE="'GEODETIC'",
                         SITE_COORD=f"'{lon},{lat},{alt}'", TLIST=tlist(TOPO_INSTANTS),
                         QUANTITIES="'2,4'", APPARENT=f"'{mode}'")
                out.append((f"topo_{site}_{name}_{cmd}_{mode.lower()}", p))
    return out


# Documentation pages (raw HTML): the manual gives the refraction model, the TDB-UT
# ("delta-T") policy for past and future dates, and the sidereal-time model.
DOCS = [
    ("doc_horizons_manual.html", "https://ssd.jpl.nasa.gov/horizons/manual.html"),
    ("doc_horizons_api.html", "https://ssd-api.jpl.nasa.gov/doc/horizons.html"),
]


def save(path, data, url):
    with open(path, "wb") as f:
        f.write(data)
    with open(os.path.splitext(path)[0] + ".url", "w", encoding="utf-8") as f:
        f.write(url + "\n")
    new = not os.path.exists(LOG)
    with open(LOG, "a", encoding="utf-8") as f:
        if new:
            f.write("raw_path\turl\tretrieved_utc\tsha256\n")
        stamp = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        f.write(f"{os.path.relpath(path, ROOT)}\t{url}\t{stamp}\t{hashlib.sha256(data).hexdigest()}\n")


def main():
    os.makedirs(RAW, exist_ok=True)
    for fname, url in DOCS:
        path = os.path.join(RAW, fname)
        if not os.path.exists(path):
            print(fname)
            save(path, get(url), url)
    reqs = requests()
    for name, params in reqs:
        path = os.path.join(RAW, name + ".txt")
        if os.path.exists(path):
            continue
        url = build_url(params)
        print(name)
        data = get(url)
        if b"$$SOE" not in data:
            raise RuntimeError(f"no ephemeris in response for {name}: {data[:800]!r}")
        save(path, data, url)
    print("done;", len(reqs), "requests planned")


if __name__ == "__main__":
    main()
