"""QC for the API fixtures: re-read random fixture rows straight from the raw files.

Run from anywhere:  python -I reference/tools/apis_04_qc.py [seed]
Stdlib only, no network. For each sampled row it prints the fixture values next to the raw
text it came from, located independently of apis_03_normalise.py (plain json.loads for USNO,
a text search on the time tag for Horizons), and asserts they agree. It also checks
Sum = Refr + SD + PA, and that USNO Hc/Zn follow from the listed GHA/Dec at the assumed
position by the standard sight-reduction formulas (which shows Hc carries no refraction or
parallax). These checks compute nothing that becomes an expected value.
"""
import json
import math
import os
import random
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
FIX = os.path.join(ROOT, "Assets", "Landfall", "Core.Tests", "Fixtures")
RAW_U = os.path.join(ROOT, "reference", "raw", "usno_celnav")
RAW_H = os.path.join(ROOT, "reference", "raw", "horizons")
MON = "Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec".split()


def load(name):
    with open(os.path.join(FIX, name), encoding="utf-8") as f:
        lines = [ln.rstrip("\n") for ln in f if not ln.startswith("#")]
    cols = lines[0].split("\t")
    return [dict(zip(cols, ln.split("\t"))) for ln in lines[1:]]


def hz_line(fname, iso):
    date, tm = iso.split("T")
    y, m, d = date.split("-")
    tag = f" {y}-{MON[int(m) - 1]}-{d} {tm},"
    with open(os.path.join(RAW_H, fname), encoding="utf-8") as f:
        hits = [ln.rstrip("\n") for ln in f if ln.startswith(tag)]
    assert len(hits) == 1, (fname, tag)
    return hits[0]


def main():
    rng = random.Random(int(sys.argv[1]) if len(sys.argv) > 1 else 7)
    usno, geo, topo = load("usno_celnav.tsv"), load("horizons_geocentric.tsv"), load("horizons_topocentric.tsv")
    picks = [("usno", r) for r in rng.sample(usno, 4)] + [("geo", r) for r in rng.sample(geo, 3)] + \
            [("topo", r) for r in rng.sample(topo, 3)]
    for kind, r in picks:
        if kind == "usno":
            d = json.load(open(os.path.join(RAW_U, r["raw_file"]), encoding="utf-8"))
            o = [x for x in d["properties"]["data"] if x["object"] == r["body"]]
            aries = [x for x in d["properties"]["data"] if x["object"] == "ARIES"][0]
            assert len(o) == 1
            a, c = o[0]["almanac_data"], o[0]["altitude_corrections"]
            print(f"USNO {r['raw_file']} {r['body']}")
            print(f"  raw    : {json.dumps(o[0], sort_keys=True)}  ARIES {aries['almanac_data']['gha']}")
            print(f"  fixture: gha {r['gha_deg']} dec {r['dec_deg']} hc {r['hc_deg']} zn {r['zn_deg']} "
                  f"refr {r['corr_refr_deg']} sd {r['corr_sd_deg']} pa {r['corr_pa_deg']} sum {r['corr_sum_deg']} "
                  f"aries {r['gha_aries_deg']}")
            for k in ("gha", "dec", "hc", "zn"):
                assert float(r[k + "_deg"]) == a[k]
            assert float(r["gha_aries_deg"]) == aries["almanac_data"]["gha"]
            for k in ("refr", "sd", "pa", "sum"):
                v = c.get(k)
                assert (r["corr_" + k + "_deg"] == "") if v in (None, "---") else float(r["corr_" + k + "_deg"]) == v
        else:
            line = hz_line(r["raw_file"], r["utc_iso"])
            print(f"Horizons {r['raw_file']} {r['body']} {r['utc_iso']}")
            print(f"  raw    : {line.strip()}")
            cells = [x.strip() for x in line.split(",")]
            if kind == "geo":
                g = hz_line(r["raw_file_gast"], r["utc_iso"])
                print(f"  raw    : {g.strip()}  ({r['raw_file_gast']})")
                gc = [x.strip() for x in g.split(",")]
                want = [r["jd_ut"], "", "", r["ra_app_deg"], r["dec_app_deg"], r["vmag"], None, r["ang_diam_arcsec"],
                        r["range_au"], r["range_rate_km_s"], r["tdb_minus_ut_s"]]
                print(f"  fixture: ra {r['ra_app_deg']} dec {r['dec_app_deg']} gast {r['gast_hours']} dut1 {r['dut1_s']} "
                      f"mag {r['vmag']} diam {r['ang_diam_arcsec']} range {r['range_au']}")
                for i, w in enumerate(want):
                    if w is not None:
                        assert cells[i + 1] == w, (i, cells[i + 1], w)
                assert gc[1] == r["jd_ut"] and gc[4] == r["gast_hours"] and gc[6] == r["dut1_s"]
            else:
                lr = hz_line(r["raw_file_refracted"], r["utc_iso"])
                print(f"  raw    : {lr.strip()}  ({r['raw_file_refracted']})")
                rc = [x.strip() for x in lr.split(",")]
                print(f"  fixture: ra {r['ra_app_deg']} dec {r['dec_app_deg']} az {r['az_deg']} "
                      f"el {r['el_airless_deg']} el_refr {r['el_refracted_deg']}")
                assert cells[1] == r["jd_ut"] and cells[4] == r["ra_app_deg"] and cells[5] == r["dec_app_deg"]
                assert cells[6] == r["az_deg"] and cells[7] == r["el_airless_deg"] and rc[7] == r["el_refracted_deg"]
    print("10 sampled rows match their raw files")

    # Sum and Hc/Zn consistency over every USNO row.
    worst_sum = worst_hc = worst_zn = 0.0
    for r in usno:
        if r["corr_sum_deg"]:
            s = float(r["corr_refr_deg"]) + float(r["corr_sd_deg"]) + float(r["corr_pa_deg"])
            worst_sum = max(worst_sum, abs(s - float(r["corr_sum_deg"])))
        lat, dec = math.radians(float(r["lat_deg"])), math.radians(float(r["dec_deg"]))
        lha = math.radians(float(r["gha_deg"]) + float(r["lon_deg"]))
        hc = math.asin(math.sin(lat) * math.sin(dec) + math.cos(lat) * math.cos(dec) * math.cos(lha))
        zn = math.degrees(math.atan2(-math.cos(dec) * math.sin(lha),
                                     math.cos(lat) * math.sin(dec) - math.sin(lat) * math.cos(dec) * math.cos(lha))) % 360
        worst_hc = max(worst_hc, abs(math.degrees(hc) - float(r["hc_deg"])))
        dz = abs(zn - float(r["zn_deg"]))
        worst_zn = max(worst_zn, min(dz, 360 - dz))
    print(f"USNO |Refr+SD+PA-Sum| max {worst_sum:.2e} deg")
    print(f"USNO Hc from listed GHA/Dec: max diff {worst_hc * 3600:.4f} arcsec; Zn max diff {worst_zn * 3600:.4f} arcsec")


if __name__ == "__main__":
    main()
