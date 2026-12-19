# /// script
# requires-python = ">=3.11"
# dependencies = []
# ///
"""Fetch the pinned Natural Earth shapefiles into artifacts/data-cache/ and verify their SHA-256.

Source: the official GitHub mirror nvkelso/natural-earth-vector at tag v5.1.2 (commit pinned below).
Each layer goes into its own directory, artifacts/data-cache/<layer>/. Files already present with the
expected hash are not downloaded again. Writes artifacts/data-cache/fetched.tsv (url, file, sha256,
retrieval date, layer version), which 02/03 read to write NaturalEarth_SOURCE.txt.

    uv run --script tools/data/01_fetch_natural_earth.py [--print-hashes]
"""
import hashlib
import sys
import urllib.request
from datetime import date
from pathlib import Path

TAG = "v5.1.2"
COMMIT = "f1890d9f152c896d250a77557a5751a93d494776"
BASE = f"https://raw.githubusercontent.com/nvkelso/natural-earth-vector/{COMMIT}"
USER_AGENT = "landfall-data-bake/1.0"

LAYERS = {
    "ne_110m_coastline": "110m_physical",
    "ne_50m_coastline": "50m_physical",
    "ne_10m_coastline": "10m_physical",
    "ne_50m_land": "50m_physical",
}
EXTS = ["shp", "shx", "dbf", "prj", "VERSION.txt"]

# SHA-256 of every file at the pinned commit (recorded on first fetch, 2026-11-23).
EXPECTED = {
    "ne_110m_coastline.shp": "a1f8285d0e0a4858392cd78fc74fa3ee4cd9088947cf6e3693729dc852d70b60",
    "ne_110m_coastline.shx": "53d8c141edfb7e05c59feecc7bb64b0e22bc2e282dfa1024d20ae54c3ef7b01e",
    "ne_110m_coastline.dbf": "ac7e59083a862bafc20b86d73595fdf2a7c0693a411cf3ba91910a5de9df9bc3",
    "ne_110m_coastline.prj": "3259f0e55290a82b1350646f604e8a7ee1e2136c0320a40fad838ab40819fff8",
    "ne_110m_coastline.VERSION.txt": "3b10b6ad566eadbcacadb33c591f1ec629593d6adf47442e56e0f61996829ef7",
    "ne_50m_coastline.shp": "797d675af9613f80b51ab6049fa32e589974d7a97c6497ca56772965f179ed26",
    "ne_50m_coastline.shx": "0ff1792f2d16b58246d074215edd9d12fa280880ecaad61a91b9382fee854065",
    "ne_50m_coastline.dbf": "f100fa5a99786c63ec9eb2cd430e389bc6235b8e26d2712d33f9bfd6cb6aadfc",
    "ne_50m_coastline.prj": "98aaf3d1c0ecadf1a424a4536de261c3daf4e373697cb86c40c43b989daf52eb",
    "ne_50m_coastline.VERSION.txt": "3b10b6ad566eadbcacadb33c591f1ec629593d6adf47442e56e0f61996829ef7",
    "ne_10m_coastline.shp": "459a4a97c09db19aadf5244026612de9d43748be27f83a360242b99f7fabb3c1",
    "ne_10m_coastline.shx": "f873afee7f56779ce52253f740ec251c2f12244aea911dc40f0a85d75de8d5f2",
    "ne_10m_coastline.dbf": "9ccc214342fe400bf8c7d91d7a5b276b0457b0ada03e8d4be16ac5ba13037f3b",
    "ne_10m_coastline.prj": "a02a27b1d1982c8516d83398e85a3c8b1aef1713c13ef4d84d7bde17430c07c4",
    "ne_10m_coastline.VERSION.txt": "65172e02b490b9f5076e1a7127e85325542a6ce2b5b06b0725008930309d81ca",
    "ne_50m_land.shp": "140d1419f7ace66bf0ea8ceb068cab544d413170f4e8c48e0a11bde6c978b319",
    "ne_50m_land.shx": "c1b93ee40fe83d6322197251517c141c2c91970915ac61d7bf7a4821fc2a68d7",
    "ne_50m_land.dbf": "d082add78c82e01b9bf422df3143ad6fbe43ca1bcb798d12a334f9e001b67bc0",
    "ne_50m_land.prj": "98aaf3d1c0ecadf1a424a4536de261c3daf4e373697cb86c40c43b989daf52eb",
    "ne_50m_land.VERSION.txt": "3b10b6ad566eadbcacadb33c591f1ec629593d6adf47442e56e0f61996829ef7",
}

ROOT = Path(__file__).resolve().parents[2]
CACHE = ROOT / "artifacts" / "data-cache"


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def main() -> int:
    print_hashes = "--print-hashes" in sys.argv
    old = {}
    tsv = CACHE / "fetched.tsv"
    if tsv.exists():
        for line in tsv.read_text().splitlines()[1:]:
            url, name, digest, when, version = line.split("\t")
            old[name] = (digest, when)
    rows = []
    ok = True
    for layer, folder in LAYERS.items():
        out_dir = CACHE / layer
        out_dir.mkdir(parents=True, exist_ok=True)
        for ext in EXTS:
            name = f"{layer}.{ext}"
            url = f"{BASE}/{folder}/{name}"
            dest = out_dir / name
            want = EXPECTED.get(name)
            when = old.get(name, (None, None))[1]
            if not (dest.exists() and want and sha256(dest) == want):
                req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
                with urllib.request.urlopen(req, timeout=120) as r:
                    data = r.read()
                tmp = dest.with_suffix(dest.suffix + ".part")
                tmp.write_bytes(data)
                tmp.replace(dest)
                when = date.today().isoformat()
                print(f"fetched {url} ({len(data)} bytes)")
            got = sha256(dest)
            if print_hashes:
                print(f'    "{name}": "{got}",')
            elif got != want:
                print(f"SHA-256 mismatch for {name}: got {got}, expected {want}", file=sys.stderr)
                ok = False
            rows.append((url, name, got, when or date.today().isoformat()))
    versions = {}
    for layer in LAYERS:
        versions[layer] = (CACHE / layer / f"{layer}.VERSION.txt").read_text().strip()
    with tsv.open("w") as f:
        f.write("url\tfile\tsha256\tretrieved\tlayer_version\n")
        for url, name, digest, when in rows:
            layer = name.split(".")[0]
            f.write(f"{url}\t{name}\t{digest}\t{when}\t{versions[layer]}\n")
    print(f"wrote {tsv}")
    if ok and not print_hashes:
        write_source(rows, versions)
    return 0 if ok or print_hashes else 1


def write_source(rows, versions):
    """Write NaturalEarth_SOURCE.txt beside the baked assets."""
    out = ROOT / "Assets" / "Landfall" / "Data" / "Desk" / "Resources" / "Desk" / "NaturalEarth_SOURCE.txt"
    out.parent.mkdir(parents=True, exist_ok=True)
    lines = [
        "Coast110m.bytes, Coast50m.bytes, Coast10m.bytes, LandMask50m.bytes - source and terms of use",
        "",
        "Data: Natural Earth physical vectors (naturalearthdata.com), from the official GitHub mirror",
        f"nvkelso/natural-earth-vector, release {TAG} (commit {COMMIT}).",
        "Coast110m <- ne_110m_coastline, Coast50m <- ne_50m_coastline, Coast10m <- ne_10m_coastline,",
        "LandMask50m <- ne_50m_land. Baked by tools/data/0_run_all.sh (02_bake_coastlines.py, 03_bake_land_mask.py).",
        "Layer versions (each layer's VERSION.txt at that commit): "
        + ", ".join(f"{k} {v}" for k, v in versions.items()) + ".",
        "",
        "Licence: public domain. Natural Earth terms of use (https://www.naturalearthdata.com/about/terms-of-use/):",
        "\"All versions of Natural Earth raster + vector map data found on this website are in the public domain.\"",
        "No permission is needed and crediting is optional; suggested credit: \"Made with Natural Earth.\"",
        "",
        "Files fetched (url, sha256, retrieved):",
    ]
    for url, name, digest, when in rows:
        lines.append(f"{url}\n    sha256 {digest}  retrieved {when}")
    out.write_text("\n".join(lines) + "\n")
    print(f"wrote {out}")


if __name__ == "__main__":
    sys.exit(main())
