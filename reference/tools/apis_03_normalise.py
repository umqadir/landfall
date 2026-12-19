"""Normalise the saved USNO celnav and JPL Horizons captures into test fixtures.

Run from anywhere:  python -I reference/tools/apis_03_normalise.py
Stdlib only. Reads ONLY files under reference/raw/usno_celnav/ and reference/raw/horizons/
(no network). Writes:
  Assets/Landfall/Core.Tests/Fixtures/usno_celnav.tsv
  Assets/Landfall/Core.Tests/Fixtures/usno_star_names.tsv
  Assets/Landfall/Core.Tests/Fixtures/horizons_geocentric.tsv
  Assets/Landfall/Core.Tests/Fixtures/horizons_topocentric.tsv
  reference/SOURCES.apis.part.tsv
Numbers are copied as the source printed them (no float round trip). Definitions in the
fixture headers are copied programmatically from the saved responses and documentation pages.
"""
import collections
import glob
import html
import json
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
RAW_U = os.path.join(ROOT, "reference", "raw", "usno_celnav")
RAW_H = os.path.join(ROOT, "reference", "raw", "horizons")
FIX = os.path.join(ROOT, "Assets", "Landfall", "Core.Tests", "Fixtures")
MONTHS = {m: i + 1 for i, m in enumerate("Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec".split())}
SOLAR = ["Sun", "Moon", "Venus", "Mars", "Jupiter", "Saturn"]


def rel(path):
    return os.path.relpath(path, ROOT)


def html_text(path):
    t = open(path, encoding="utf-8").read()
    t = re.sub(r"(?s)<script.*?</script>|<style.*?</style>", "", t)
    t = re.sub(r"<[^>]+>", " ", t)
    t = html.unescape(t)
    return re.sub(r"\s+", " ", t)


def between(text, start, end):
    i = text.index(start)
    j = text.index(end, i + len(start))
    return text[i:j].strip()


def wrap(text, width=100):
    out, line = [], ""
    for w in text.split():
        if line and len(line) + 1 + len(w) > width:
            out.append(line)
            line = w
        else:
            line = f"{line} {w}" if line else w
    if line:
        out.append(line)
    return out


def comment_lines(lines):
    return ["#" + ("" if not s else " " + s) for s in lines]


def write_tsv(path, header_comments, columns, rows):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        for c in header_comments:
            f.write(c.rstrip() + "\n")
        f.write("\t".join(columns) + "\n")
        for r in rows:
            f.write("\t".join(r) + "\n")


# ----------------------------------------------------------------------------- USNO

USNO_NAME = re.compile(r"^(\d{4}-\d{2}-\d{2})T(\d{6})_(-?\d+\.\d)_(-?\d+\.\d)\.json$")


def num(v):
    """JSON value (parsed with numbers kept as source text) -> fixture cell."""
    if v is None:
        return ""
    if isinstance(v, bool):
        return "true" if v else "false"
    if v == "---":
        return ""
    return str(v)


def usno():
    files = sorted(f for f in os.listdir(RAW_U) if USNO_NAME.match(f))
    rows, coverage, star_numbers = [], collections.Counter(), {}
    for fname in files:
        raw = open(os.path.join(RAW_U, fname), "rb").read()
        d = json.loads(raw, parse_float=str, parse_int=str)
        p = d["properties"]
        lon, lat = d["geometry"]["coordinates"]
        utc = f"{p['year']}-{int(p['month']):02d}-{int(p['day']):02d}T{p['time']}"
        objs = p["data"]
        aries = [o for o in objs if o["object"] == "ARIES"]
        assert len(aries) == 1, fname
        gha_aries = aries[0]["almanac_data"]["gha"]
        for o in objs:
            if o["object"] == "ARIES":
                continue
            a, c = o["almanac_data"], o["altitude_corrections"]
            nsn = o.get("nav_star_number")
            if nsn not in (None, ""):
                star_numbers.setdefault(o["object"], set()).add(nsn)
            coverage[o["object"]] += 1
            rows.append([utc, lat, lon, o["object"], num(nsn), a["gha"], a["dec"], a["hc"], a["zn"],
                         num(c.get("isCorrected")), num(c.get("refr")), num(c.get("sd")), num(c.get("pa")),
                         num(c.get("sum")), gha_aries, fname])
    api = html_text(os.path.join(RAW_U, "doc_usno_api.html"))
    page = html_text(os.path.join(RAW_U, "doc_usno_celnav.html"))
    api_def = between(api, '"object" — the name of the celestial object', '"type" — the GeoJSON object type')
    api_time = between(api, '"time" — the time (given in UT1)', '"moon_phase"')
    page_time = between(page, "Use UT (Universal Time).", "Date Format")
    page_intro = between(page, "The output table gives both almanac data", "The assumed position that you enter")
    page_notes = between(page, "Notes on the Data:", "Application Programming Interface")
    hdr = [
        "# USNO Astronomical Applications Dept., Celestial Navigation Data for Assumed Position and Time.",
        "# Source: https://aa.usno.navy.mil/api/celnav?date=..&time=..&coords=LAT,LON&ID=lndfl (one call per raw_file,",
        "# raw responses in reference/raw/usno_celnav/, URLs and SHA-256 in reference/SOURCES.apis.part.tsv).",
        "#",
        "# Columns (one row per call and returned object; the ARIES entry becomes column gha_aries_deg):",
        "#   utc_iso      query date and time exactly as echoed by the service; the service treats it as UT1",
        "#   lat_deg      latitude, north positive, as echoed in geometry.coordinates[1]",
        "#   lon_deg      longitude, east positive, as echoed in geometry.coordinates[0]",
        "#   body         'object' exactly as returned (stars in the service's mixed case; map with usno_star_names.tsv)",
        "#   nav_star_number  the service's 'nav_star_number' (1..57; empty for Polaris and solar-system bodies)",
        "#   gha_deg dec_deg hc_deg zn_deg    almanac_data.gha/dec/hc/zn, decimal degrees",
        "#   corr_is_corrected  altitude_corrections.isCorrected",
        "#   corr_refr_deg corr_sd_deg corr_pa_deg corr_sum_deg   altitude_corrections.refr/sd/pa/sum, DECIMAL DEGREES",
        "#                (not arcmin). Empty where the service returned '---' (isCorrected false: the body is below",
        "#                the horizon, which in this set happens for the Sun in every twilight call).",
        "#   gha_aries_deg  almanac_data.gha of the ARIES entry of the same call",
        "#   raw_file     file under reference/raw/usno_celnav/",
        "#",
        "# Interpretation (from the documentation quoted below):",
        "#   * Time argument is UT1 (form: 'the program assumes UT1'; API: time 'given in UT1'). The library's UT1 input",
        "#     maps to utc_iso directly. The documentation does not state the delta-T (TT-UT1) the service uses for",
        "#     future dates.",
        "#   * GHA and Dec are almanac (geocentric apparent, of date) values; Venus is phase-corrected (centre of light).",
        "#   * Hc is the 'computed geocentric altitude' at the assumed position and Zn the computed azimuth: the",
        "#     sight-reduction values, with no refraction, no parallax, no semi-diameter and no dip. Sea level assumed.",
        "#   * Corrections convert apparent altitude ha (sextant minus IE and dip) to observed altitude: Ho = ha + Sum,",
        "#     Sum = Refr + SD + PA. Refr is negative (standard atmosphere, sea level); SD is for the LOWER limb and is",
        "#     non-zero only for Sun and Moon (Moon SD includes augmentation); PA is parallax in altitude (zero for",
        "#     stars). They are evaluated for an observation made from the assumed position.",
        "#   * Objects are listed when Hc >= +1 deg (stars, planets), Hc > -12 deg (Sun), Hc > -3 deg (Moon).",
        "#   * Precision: values are printed to 1e-6 deg (0.0036 arcsec), except ARIES GHA which is a full double.",
        "#     The documentation warns: 'the given precision may exceed the accuracy of the values displayed on the",
        "#     webpage'. Values are copied here as printed.",
        "#",
        "# Quoted from https://aa.usno.navy.mil/data/api (saved as reference/raw/usno_celnav/doc_usno_api.html):",
    ]
    hdr += comment_lines(["  " + s for s in wrap(api_time + " ... " + api_def)])
    hdr += ["#", "# Quoted from https://aa.usno.navy.mil/data/celnav (saved as reference/raw/usno_celnav/doc_usno_celnav.html):"]
    hdr += comment_lines(["  " + s for s in wrap(page_time)])
    hdr += comment_lines(["  " + s for s in wrap(page_intro)])
    hdr += comment_lines(["  " + s for s in wrap(page_notes)])
    cols = ["utc_iso", "lat_deg", "lon_deg", "body", "nav_star_number", "gha_deg", "dec_deg", "hc_deg", "zn_deg",
            "corr_is_corrected", "corr_refr_deg", "corr_sd_deg", "corr_pa_deg", "corr_sum_deg", "gha_aries_deg",
            "raw_file"]
    write_tsv(os.path.join(FIX, "usno_celnav.tsv"), hdr, cols, rows)

    # Star names -> Almanac number. Primary: USNO's own nav_star_number field in the responses.
    # Cross-check: the numbered list on Wikipedia "List of stars for navigation" (numbers from the
    # Nautical Almanac per that page), saved as navstar_list_wikipedia.wikitext.
    wiki = open(os.path.join(RAW_U, "navstar_list_wikipedia.wikitext"), encoding="utf-8").read()
    wnames = {}
    for n, cell in re.findall(r"\n\| (\d+) \{\{anchor\|\d+\}\}\s*\n\|\s*(.+)", wiki):
        m = re.match(r"\[\[(?:[^|\]]*\|)?([^\]]+)\]\]", cell.strip())
        wnames[n] = (m.group(1) if m else cell).strip()
    srows = []
    for name, nums in star_numbers.items():
        assert len(nums) == 1, (name, nums)
        n = next(iter(nums))
        w = wnames.get(n, "")
        agree = re.sub(r"[^a-z]", "", w.lower()) == re.sub(r"[^a-z]", "", name.lower())
        srows.append([name, n, w, "yes" if agree else "spelling differs", str(coverage[name])])
    srows.sort(key=lambda r: int(r[1]))
    pol = [k for k in coverage if k.upper() == "POLARIS"]
    for k in pol:
        srows.insert(0, [k, "0", "", "n/a", str(coverage[k])])
    shdr = [
        "# Service star name (as returned by USNO api/celnav) -> Nautical Almanac navigational star number.",
        "# almanac_number: USNO's own 'nav_star_number' field in the saved responses (reference/raw/usno_celnav/*.json);",
        "#   the 57 numbers follow the Almanac order of decreasing SHA (1 Alpheratz ... 57 Markab).",
        "#   Polaris has an empty nav_star_number in the service; it is given 0 here, which is the library's star",
        "#   index for Polaris, not an Almanac number.",
        "# crosscheck_name: the name listed under the same number in Wikipedia 'List of stars for navigation'",
        "#   (https://en.wikipedia.org/w/index.php?title=List_of_stars_for_navigation&action=raw, saved as",
        "#   reference/raw/usno_celnav/navstar_list_wikipedia.wikitext; that page states its numbers are the",
        "#   Nautical Almanac's). names_agree compares letters only; 'spelling differs' rows were checked by eye.",
        "# appearances: number of rows for this name in usno_celnav.tsv.",
    ]
    write_tsv(os.path.join(FIX, "usno_star_names.tsv"), shdr,
              ["service_name", "almanac_number", "crosscheck_name", "names_agree", "appearances"], srows)
    return coverage, star_numbers, len(files), len(rows)


# ----------------------------------------------------------------------------- Horizons

def hz_parse(path):
    """Return (header_lines, columns, rows, footer_text) for a CSV observer table."""
    text = open(path, encoding="utf-8").read()
    lines = text.split("\n")
    soe = lines.index("$$SOE")
    eoe = lines.index("$$EOE")
    col_line = lines[soe - 2]
    cols = [c.strip() for c in col_line.split(",")]
    rows = []
    for ln in lines[soe + 1:eoe]:
        cells = [c.strip() for c in ln.split(",")]
        rows.append(dict(zip(cols, cells)))
    header = lines[:soe - 3]
    footer = "\n".join(lines[eoe + 1:])
    return header, cols, rows, footer


def hz_blocks(footer):
    """Split the 'Column meaning' footer into {label: [lines]}."""
    body = footer.split("Column meaning:", 1)[1].split("Computations by", 1)[0]
    blocks, cur = collections.OrderedDict(), None
    for ln in body.split("\n"):
        m = re.match(r"^\s*'(.+?)'\s*=\s*$", ln)
        if m or re.match(r"^[A-Z][A-Z ]+$", ln.strip()) and ln.strip() == ln.rstrip() and ln[:1] != " " * 1:
            cur = m.group(1) if m else ln.strip()
            blocks[cur] = []
        if cur is not None:
            blocks[cur].append(ln.rstrip())
    for k in blocks:
        while blocks[k] and not blocks[k][-1].strip():
            blocks[k].pop()
    return blocks


def hz_header_value(header, key):
    for ln in header:
        if ln.startswith(key):
            return ln.split(":", 1)[1].strip()
    raise KeyError(key)


def iso(cal):
    # ' 2024-Mar-15 18:23:07.000' -> '2024-03-15T18:23:07.000'
    date, tm = cal.split()
    y, mo, d = date.split("-")
    return f"{y}-{MONTHS[mo]:02d}-{d}T{tm}"


def first_col(cols, prefix):
    c = [x for x in cols if x.startswith(prefix)]
    assert len(c) == 1, (prefix, cols)
    return c[0]


def manual_quotes():
    t = html_text(os.path.join(RAW_H, "doc_horizons_manual.html"))
    q = []
    q.append(between(t, "The program computes approximate refraction angles", "Both Moon and Sun rise/set"))
    q.append(between(t, "Universal Time (TDB -> UT Conversion)", "As one progresses to earlier times"))
    q.append(between(t, "Greenwich Mean Sidereal Time", "... where delta_PSI"))
    return q


def horizons():
    geo_files = sorted(glob.glob(os.path.join(RAW_H, "geo_*_[ab].txt")))
    gast = {}
    gast_blocks = None
    for f in sorted(glob.glob(os.path.join(RAW_H, "gast_lon0_lat0_[ab].txt"))):
        h, cols, rows, foot = hz_parse(f)
        gast_blocks = hz_blocks(foot)
        cl = first_col(cols, "L_Ap_Sid_Time")
        cd = first_col(cols, "UT1-UTC")
        for r in rows:
            gast[r["Date_________JDUT"]] = (r[cl], r[cd], os.path.basename(f))
    grows = []
    geo_header = geo_blocks = None
    bodies = collections.Counter()
    for f in geo_files:
        h, cols, rows, foot = hz_parse(f)
        if geo_header is None:
            geo_header, geo_blocks = h, hz_blocks(foot)
        body = re.match(r"(\S+) \(", hz_header_value(h, "Target body name")).group(1)
        cra, cdec = first_col(cols, "R.A."), first_col(cols, "DEC")
        for r in rows:
            jd = r["Date_________JDUT"]
            g = gast[jd]
            bodies[body] += 1
            grows.append([iso(r["Date__(UT)__HR:MN:SC.fff"]), jd, body, r[cra], r[cdec], g[0], g[1],
                          r["APmag"], r["Ang-diam"], r["delta"], r["deldot"], r["TDB-UT"],
                          os.path.basename(f), g[2]])
    order = {b: i for i, b in enumerate(SOLAR)}
    grows.sort(key=lambda r: (r[1], order[r[2]]))
    quotes = manual_quotes()
    keep = ["Target body name", "Center body name", "Center-site name", "Center pole/equ", "Center radii",
            "Rel. light bend", "Atmos refraction", "EOP file", "EOP coverage", "Units conversion"]
    hdr = [
        "# JPL Horizons API (https://ssd.jpl.nasa.gov/api/horizons.api), EPHEM_TYPE=OBSERVER, format=text, CSV_FORMAT=YES,",
        "# geocentric CENTER='500@399', TIME_TYPE='UT', TLIST of 60 calendar instants (two requests of 30 per body),",
        "# ANG_FORMAT=DEG, EXTRA_PREC=YES, QUANTITIES='2,9,13,20,30'. GAST from a separate request at",
        "# CENTER='coord@399', SITE_COORD='0,0,0' (0 E, 0 N, 0 km), QUANTITIES='7,30,49', because Horizons gives",
        "# local apparent sidereal time for topocentric sites only. Raw files and request URLs: reference/raw/horizons/.",
        "# Bodies: Sun 10, Moon 301, planet centres 299/499/599/699 (not the system barycentres 2/4/5/6; those differ",
        "# from the centres only by the satellite-induced offset, nil for Venus).",
        "#",
        "# Columns:",
        "#   utc_iso   Horizons 'Date__(UT)' converted to ISO. For these dates (all after 1962) Horizons' UT is UTC.",
        "#   jd_ut     Horizons 'Date_________JDUT' (JD on the same UT (=UTC) scale)",
        "#   body      from the response header 'Target body name'",
        "#   ra_app_deg dec_app_deg   'R.A.__(a-app)' 'DEC___(a-app)': airless apparent RA/Dec, true equator and",
        "#             equinox of date (definition below)",
        "#   gast_hours  'L_Ap_Sid_Time' at 0 E 0 N = Greenwich apparent sidereal time, decimal hours, at the UTC tag",
        "#   dut1_s    'UT1-UTC' seconds at that instant (from the GAST request). The library's argument is UT1, so a",
        "#             test of GAST/GHA against this row should evaluate at UT1 = utc_iso + dut1_s.",
        "#   vmag      'APmag' (n.a. where Horizons gives none)",
        "#   ang_diam_arcsec  'Ang-diam', equatorial full-disk angular width, arcsec (SD = half)",
        "#   range_au  'delta' (light-time aberrated range), au; range_rate_km_s 'deldot'",
        "#             Horizons has no horizontal-parallax quantity: HP = asin(6378.137 km / (range_au * 1 au)),",
        "#             with the radius and au from the header below.",
        "#   tdb_minus_ut_s  'TDB-UT' seconds (TDB-UTC for these dates)",
        "#   raw_file raw_file_gast   files under reference/raw/horizons/",
        "#",
        "# Time scale: Horizons 'UT' = UT1 before 1962, UTC from 1962 on. For dates after the EOP prediction span",
        "# (see EOP coverage below) Horizons keeps the last leap second and the last DUT1 prediction constant, so",
        "# for future instants TDB-UTC is frozen (~69.18 s) and UT1-UTC is a constant; that is Horizons' implied",
        "# delta-T for the future, not a forecast. Tests comparing future instants are therefore partly comparing",
        "# delta-T models; the frozen value is in tdb_minus_ut_s.",
        "#",
        "# Response header (from " + os.path.basename(geo_files[0]) + "; per-body target lines differ):",
    ]
    hdr += ["#   " + ln.rstrip() for ln in geo_header if any(ln.startswith(k) for k in keep)]
    hdr += ["#", "# Column definitions copied from the response footers:"]
    for k, v in geo_blocks.items():
        hdr += ["#  " + ln for ln in v]
    for k in ("L_Ap_Sid_Time,", "UT1-UTC,"):
        hdr += ["#  " + ln for ln in gast_blocks[k]]
    hdr += ["#", "# Quoted from the Horizons manual (https://ssd.jpl.nasa.gov/horizons/manual.html, saved as",
            "# reference/raw/horizons/doc_horizons_manual.html):"]
    for q in quotes[1:]:
        hdr += comment_lines(["  " + s for s in wrap(q)])
    cols = ["utc_iso", "jd_ut", "body", "ra_app_deg", "dec_app_deg", "gast_hours", "dut1_s", "vmag",
            "ang_diam_arcsec", "range_au", "range_rate_km_s", "tdb_minus_ut_s", "raw_file", "raw_file_gast"]
    write_tsv(os.path.join(FIX, "horizons_geocentric.tsv"), hdr, cols, grows)

    # Topocentric
    trows = []
    air_files = sorted(glob.glob(os.path.join(RAW_H, "topo_*_airless.txt")))
    air_blocks = ref_blocks = topo_header = None
    for fa in air_files:
        fr = fa.replace("_airless.txt", "_refracted.txt")
        ha, ca, ra, foota = hz_parse(fa)
        hr, cr, rr, footr = hz_parse(fr)
        if air_blocks is None:
            air_blocks, ref_blocks, topo_header = hz_blocks(foota), hz_blocks(footr), ha
        assert "AIRLESS" in hz_header_value(ha, "Atmos refraction")
        assert hz_header_value(hr, "Atmos refraction").startswith("YES")
        geod = hz_header_value(ha, "Center geodetic").split("{")[0]
        assert geod == hz_header_value(hr, "Center geodetic").split("{")[0]
        lon_s, lat_s, alt_s = [x.strip() for x in geod.split(",")]
        lon = float(lon_s)
        lon_e = lon_s if lon <= 180 else repr(round(lon - 360.0, 10))  # Horizons prints 0..360 E
        body = re.match(r"(\S+) \(", hz_header_value(ha, "Target body name")).group(1)
        rmap = {r["Date_________JDUT"]: r for r in rr}
        cra, cdec = first_col(ca, "R.A."), first_col(ca, "DEC")
        caz, cel = first_col(ca, "Azimuth"), first_col(ca, "Elevation")
        raz, rel_ = first_col(cr, "Azimuth"), first_col(cr, "Elevation")
        for r in ra:
            jd = r["Date_________JDUT"]
            q = rmap[jd]
            assert q[raz] == r[caz], (fa, jd)
            trows.append([iso(r["Date__(UT)__HR:MN:SC.fff"]), jd, lat_s, lon_e, alt_s, body, r[cra], r[cdec],
                          r[caz], r[cel], q[rel_], os.path.basename(fa), os.path.basename(fr)])
    trows.sort(key=lambda r: (r[1], float(r[2]), float(r[3]), order[r[5]]))
    thdr = [
        "# JPL Horizons API, EPHEM_TYPE=OBSERVER, format=text, CSV_FORMAT=YES, topocentric CENTER='coord@399',",
        "# COORD_TYPE=GEODETIC, SITE_COORD='lonE,lat,alt_km', TIME_TYPE='UT', ANG_FORMAT=DEG, EXTRA_PREC=YES,",
        "# QUANTITIES='2,4'; one request with APPARENT='AIRLESS' and one with APPARENT='REFRACTED' per site and body.",
        "# 8 of the 60 geocentric instants x 4 sites x Sun/Moon/Venus. Raw files and URLs: reference/raw/horizons/.",
        "#",
        "# Columns:",
        "#   utc_iso jd_ut   as in horizons_geocentric.tsv (UT = UTC for these dates)",
        "#   lat_deg lon_deg alt_km   site from the response header 'Center geodetic' (geodetic on the Earth",
        "#             ellipsoid in 'Center radii'); Horizons prints longitude 0..360 E, converted here to (-180,180] E",
        "#   body",
        "#   ra_app_deg dec_app_deg   topocentric airless apparent RA/Dec, equator and equinox of date (APPARENT=AIRLESS)",
        "#   az_deg    airless apparent azimuth, clockwise from north (identical in the REFRACTED response; checked)",
        "#   el_airless_deg   airless apparent elevation of the target centre (parallax included, no refraction)",
        "#   el_refracted_deg Horizons' refracted elevation. COMPARISON ONLY, not a pass/fail reference: the model",
        "#             (quoted below) is approximate, for 10 C, 1010 mb, and Horizons applies it at every elevation,",
        "#             including below the horizon, where the value has no physical meaning.",
        "#   raw_file raw_file_refracted",
        "#",
        "# Response header (from " + os.path.basename(air_files[0]) + "):",
    ]
    thdr += ["#   " + ln.rstrip() for ln in topo_header if any(ln.startswith(k) for k in keep)]
    thdr += ["#", "# Column definitions copied from the AIRLESS response footer:"]
    for k, v in air_blocks.items():
        thdr += ["#  " + ln for ln in v]
    thdr += ["#", "# From the REFRACTED response footer:"]
    for k, v in ref_blocks.items():
        if "Azimuth" in k or "Elevation" in k:
            thdr += ["#  " + ln for ln in v]
    thdr += ["#", "# Refraction model, quoted from the Horizons manual (doc_horizons_manual.html):"]
    thdr += comment_lines(["  " + s for s in wrap(quotes[0])])
    tcols = ["utc_iso", "jd_ut", "lat_deg", "lon_deg", "alt_km", "body", "ra_app_deg", "dec_app_deg", "az_deg",
             "el_airless_deg", "el_refracted_deg", "raw_file", "raw_file_refracted"]
    write_tsv(os.path.join(FIX, "horizons_topocentric.tsv"), thdr, tcols, trows)
    return bodies, len(grows), len(trows)


# ----------------------------------------------------------------------------- SOURCES

def sources():
    out = []
    for log, prefix in ((os.path.join(RAW_U, "fetch_log.tsv"), "usno_celnav"),
                        (os.path.join(RAW_H, "fetch_log.tsv"), "horizons")):
        latest = collections.OrderedDict()
        with open(log, encoding="utf-8") as f:
            next(f)
            for ln in f:
                path, url, stamp, sha = ln.rstrip("\n").split("\t")
                latest[path] = (url, stamp, sha)
        for path, (url, stamp, sha) in latest.items():
            full = os.path.join(ROOT, path)
            if not os.path.exists(full):
                continue
            import hashlib
            actual = hashlib.sha256(open(full, "rb").read()).hexdigest()
            assert actual == sha, f"{path}: file changed since fetch"
            stem = os.path.splitext(os.path.basename(path))[0]
            base = os.path.basename(path)
            if prefix == "usno_celnav":
                if base.startswith("doc_usno_api"):
                    page = "USNO AA Dept. API documentation page (HTML), section Celestial Navigation Data"
                elif base.startswith("doc_usno_celnav"):
                    page = "USNO AA Dept. Celestial Navigation Data form page (HTML), Notes on the Data"
                elif base.startswith("navstar_list"):
                    page = "Wikipedia, List of stars for navigation (wikitext), cross-check of star numbers"
                else:
                    page = "USNO api/celnav JSON, all returned objects incl. ARIES"
            else:
                if base.startswith("doc_horizons_manual"):
                    page = "JPL Horizons System Manual (HTML): refraction, TDB->UT conversion, sidereal time"
                elif base.startswith("doc_horizons_api"):
                    page = "JPL Horizons API documentation (HTML)"
                elif base.startswith("geo_"):
                    page = "Horizons observer table, geocentric, quantities 2,9,13,20,30"
                elif base.startswith("gast_"):
                    page = "Horizons observer table, site 0E 0N 0km, quantities 7,30,49"
                else:
                    mode = "AIRLESS" if "airless" in base else "REFRACTED"
                    page = f"Horizons observer table, topocentric, quantities 2,4, APPARENT={mode}"
            out.append([f"{prefix}_{stem}", url, page, stamp[:10], sha, path])
    with open(os.path.join(ROOT, "reference", "SOURCES.apis.part.tsv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("id\turl\tpage\tretrieved\tsha256\traw_path\n")
        for r in out:
            f.write("\t".join(r) + "\n")
    return len(out)


def main():
    os.makedirs(FIX, exist_ok=True)
    cov, stars, ncalls, nrows = usno()
    print(f"USNO: {ncalls} calls, {nrows} rows")
    for b in SOLAR:
        print(f"  {b}: {cov.get(b, 0)}")
    pol = sum(v for k, v in cov.items() if k.upper() == "POLARIS")
    print(f"  Polaris: {pol}")
    nums = {next(iter(v)) for v in stars.values()}
    counts = sorted((cov[k], k) for k in stars)
    print(f"  distinct star numbers: {len(nums)}; min appearances {counts[0]}")
    ok = (len(nums) == 57 and counts[0][0] >= 2 and pol >= 2 and all(cov.get(b, 0) >= 6 for b in SOLAR))
    print("  coverage OK" if ok else "  COVERAGE NOT MET")
    bodies, ng, nt = horizons()
    print(f"Horizons: geocentric {ng} rows {dict(bodies)}, topocentric {nt} rows")
    print(f"SOURCES.apis.part.tsv: {sources()} rows")
    if not ok:
        sys.exit(1)


if __name__ == "__main__":
    main()
