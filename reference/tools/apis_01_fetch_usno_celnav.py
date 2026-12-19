"""Fetch USNO celestial navigation data (api/celnav) for a fixed plan of (date, UT1 time, place).

Run from anywhere:  python -I reference/tools/apis_01_fetch_usno_celnav.py
Stdlib only. Re-runnable: existing raw files are kept, only missing ones are fetched.
Saves each response byte-for-byte to reference/raw/usno_celnav/<date>T<hhmmss>_<lat>_<lon>.json
and appends (raw_path, url, retrieved_utc, sha256) to reference/raw/usno_celnav/fetch_log.tsv.
Also saves the two USNO documentation pages that define the returned quantities, and a
published navigational-star list used only to cross-check USNO's nav_star_number.

The query times were chosen (outside this repo, with a rough solar formula) to fall in
twilight, so the Sun (shown while Hc > -12 deg) appears with the stars. That planning
produced no expected value; every value comes from the saved responses.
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
RAW = os.path.join(ROOT, "reference", "raw", "usno_celnav")
LOG = os.path.join(RAW, "fetch_log.tsv")
UA = "landfall-reference-harvester/1.0 (stdlib urllib)"
API = "https://aa.usno.navy.mil/api/celnav"
USER_ID = "lndfl"

# (date, time UT1, lat N+, lon E+)
PLAN = [
    ("2001-02-11", "23:05:00", 40.7, -74.0),
    ("2004-08-23", "04:46:01", -33.9, 18.4),
    ("2008-11-06", "05:01:14", 0.0, -160.0),
    ("2012-03-27", "05:54:27", 64.1, -21.9),
    ("2015-06-19", "21:28:40", -54.8, -68.3),
    ("2018-10-01", "20:06:17", 35.7, 139.7),
    ("2021-01-15", "04:48:18", 21.3, -157.9),
    ("2023-05-07", "21:27:31", -77.8, 166.7),
    ("2024-01-29", "18:33:20", -33.9, 18.4),
    ("2024-07-17", "09:01:33", 40.7, -74.0),
    ("2024-10-09", "15:55:10", 0.0, -160.0),
    ("2025-02-21", "09:09:59", 35.7, 139.7),
    ("2025-04-30", "11:07:36", -54.8, -68.3),
    ("2025-09-13", "21:18:37", 64.1, -21.9),
    ("2026-03-06", "16:17:14", 21.3, -157.9),
    ("2026-08-26", "06:52:27", -77.8, 166.7),
    ("2026-12-11", "22:17:52", 40.7, -74.0),
    ("2027-05-24", "04:55:53", -33.9, 18.4),
    ("2027-11-15", "08:12:18", 35.7, 139.7),
    ("2028-02-04", "05:23:43", 0.0, -160.0),
    ("2028-09-28", "23:34:32", -54.8, -68.3),
    ("2029-03-18", "21:04:33", 64.1, -21.9),
    ("2029-12-01", "16:25:10", 21.3, -157.9),
    ("2030-06-07", "16:22:35", -33.9, 18.4),
    ("2030-10-21", "10:25:48", 40.7, -74.0),
    ("2033-04-12", "16:04:25", 0.0, -160.0),
    ("2035-12-27", "06:14:14", -54.8, -68.3),
    ("2037-07-08", "18:51:51", 35.7, 139.7),
    ("2039-01-22", "09:23:52", 64.1, -21.9),
    ("2040-09-04", "04:16:17", -33.9, 18.4),
    # Daytime calls: in twilight the Sun is below the horizon and the service returns no
    # altitude corrections for it ("---"), so these give Sun refraction/SD/PA values.
    ("2005-05-13", "23:03:23", 35.7, 139.7),
    ("2016-09-30", "14:43:58", -33.9, 18.4),
    ("2024-12-03", "18:12:33", 21.3, -157.9),
    ("2026-06-21", "15:26:56", 64.1, -21.9),
    ("2028-11-19", "11:57:55", -54.8, -68.3),
    ("2031-03-03", "01:10:06", 0.0, -160.0),
]

# Documentation pages (raw HTML) and the cross-check star list.
DOCS = [
    ("doc_usno_api.html", "https://aa.usno.navy.mil/data/api"),
    ("doc_usno_celnav.html", "https://aa.usno.navy.mil/data/celnav"),
    ("navstar_list_wikipedia.wikitext",
     "https://en.wikipedia.org/w/index.php?title=List_of_stars_for_navigation&action=raw"),
]

_last = [0.0]


def get(url):
    """GET with >= 1.1 s spacing between requests and exponential backoff on failure."""
    delay = 2.0
    for attempt in range(6):
        wait = 1.1 - (time.monotonic() - _last[0])
        if wait > 0:
            time.sleep(wait)
        _last[0] = time.monotonic()
        try:
            req = urllib.request.Request(url, headers={"User-Agent": UA})
            with urllib.request.urlopen(req, timeout=60) as r:
                return r.read()
        except (urllib.error.URLError, TimeoutError, ConnectionError) as e:
            print(f"  attempt {attempt + 1} failed: {e}", file=sys.stderr)
            time.sleep(delay)
            delay *= 2
    raise RuntimeError(f"giving up on {url}")


def save(path, data, url):
    with open(path, "wb") as f:
        f.write(data)
    new = not os.path.exists(LOG)
    with open(LOG, "a", encoding="utf-8") as f:
        if new:
            f.write("raw_path\turl\tretrieved_utc\tsha256\n")
        rel = os.path.relpath(path, ROOT)
        stamp = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        f.write(f"{rel}\t{url}\t{stamp}\t{hashlib.sha256(data).hexdigest()}\n")


def raw_name(date, tm, lat, lon):
    return f"{date}T{tm.replace(':', '')}_{lat:.1f}_{lon:.1f}.json"


def celnav_url(date, tm, lat, lon):
    q = urllib.parse.urlencode({"date": date, "time": tm, "coords": f"{lat:.1f},{lon:.1f}", "ID": USER_ID},
                               safe=":,")
    return f"{API}?{q}"


def main():
    os.makedirs(RAW, exist_ok=True)
    for name, url in DOCS:
        path = os.path.join(RAW, name)
        if not os.path.exists(path):
            print("doc", url)
            save(path, get(url), url)
    for date, tm, lat, lon in PLAN:
        path = os.path.join(RAW, raw_name(date, tm, lat, lon))
        if os.path.exists(path):
            continue
        url = celnav_url(date, tm, lat, lon)
        print("celnav", url)
        data = get(url)
        if b'"error"' in data[:400]:
            raise RuntimeError(f"service error for {url}: {data[:400]!r}")
        save(path, data, url)
    print("done;", len(PLAN), "planned calls")


if __name__ == "__main__":
    main()
