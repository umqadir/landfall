# /// script
# requires-python = ">=3.11"
# dependencies = ["pyshp==2.3.1", "numpy==2.3.4", "scipy==1.16.3", "shapely==2.1.2", "pillow==12.0.0"]
# ///
"""Bake a signed-distance land mask cubemap from Natural Earth 1:50m land polygons.

Input: artifacts/data-cache/ne_50m_land/ (from 01). Output:
Assets/Landfall/Data/Desk/Resources/Desk/LandMask50m.bytes, read by Coastlines.LoadLandMask, and debug plots
in artifacts/data-debug/.

Value per texel: great-circle distance in degrees from the texel-centre direction to the nearest land
boundary point, positive over land, negative over sea, stored as IEEE half floats (Unity RHalf).
Boundary points are the polygon edges densified to 0.02 degree spacing, so the distance is exact to about
0.01 degree; artificial polygon edges (the antimeridian cuts and the edge along the South Pole) are left
out of the distance. Land/sea is decided by point-in-polygon on the plate carree polygons.

Directions: earth-fixed unit vector e = (cos lat cos lon, cos lat sin lon, sin lat) maps to the Unity
cubemap direction d = (e.x, e.z, e.y) (north pole is +Y, longitude 0 is +X, 90 E is +Z). Faces are in
Unity CubemapFace order +X, -X, +Y, -Y, +Z, -Z; within a face, row 0 is the first row in memory and texel
(col, row) has centre sc = 2 (col + 0.5) / N - 1, tc = 2 (row + 0.5) / N - 1 with the standard cube map
table (+X: d = (1, -tc, -sc); -X: (-1, -tc, sc); +Y: (sc, 1, tc); -Y: (sc, -1, -tc); +Z: (sc, -tc, 1);
-Z: (-sc, -tc, -1)).

File layout (little-endian): "LFLM", int32 version=1, int32 face size N, int32 format (1 = RHalf),
then 6 faces of N*N float16.

    uv run --script tools/data/03_bake_land_mask.py [--size 1024]
"""
import struct
import sys
import time
from pathlib import Path

import numpy as np
import shapefile
import shapely
from PIL import Image
from scipy.spatial import cKDTree
from shapely.geometry import shape as to_shape

ROOT = Path(__file__).resolve().parents[2]
CACHE = ROOT / "artifacts" / "data-cache"
OUT = ROOT / "Assets" / "Landfall" / "Data" / "Desk" / "Resources" / "Desk"
DEBUG = ROOT / "artifacts" / "data-debug"
LAYER = "ne_50m_land"
SPACING_DEG = 0.02


def face_directions(face, n):
    """Unity cube directions (unnormalised) for every texel centre of one face, shape (n, n, 3), [row, col]."""
    c = (np.arange(n) + 0.5) * 2.0 / n - 1.0
    sc, tc = np.meshgrid(c, c)  # sc varies along columns, tc along rows
    one = np.ones_like(sc)
    table = [
        (one, -tc, -sc), (-one, -tc, sc),
        (sc, one, tc), (sc, -one, -tc),
        (sc, -tc, one), (-sc, -tc, -one),
    ]
    return np.stack(table[face], axis=-1)


def direction_to_texel(d, n):
    """Inverse of face_directions for unit-ish vectors d (..., 3): returns face, row, col (nearest texel)."""
    x, y, z = d[..., 0], d[..., 1], d[..., 2]
    ax, ay, az = np.abs(x), np.abs(y), np.abs(z)
    face = np.where((ax >= ay) & (ax >= az), np.where(x > 0, 0, 1),
                    np.where(ay >= az, np.where(y > 0, 2, 3), np.where(z > 0, 4, 5)))
    sc = np.select([face == 0, face == 1, face == 2, face == 3, face == 4], [-z, z, x, x, x], -x)
    tc = np.select([face == 0, face == 1, face == 2, face == 3, face == 4], [-y, -y, z, -z, -y], -y)
    ma = np.select([face < 2, face < 4], [ax, ay], az)
    col = np.clip(((sc / ma + 1) * 0.5 * n).astype(int), 0, n - 1)
    row = np.clip(((tc / ma + 1) * 0.5 * n).astype(int), 0, n - 1)
    return face, row, col


def earth_unit(lat_deg, lon_deg):
    la, lo = np.radians(lat_deg), np.radians(lon_deg)
    return np.stack([np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)], axis=-1)


def load_land():
    reader = shapefile.Reader(str(CACHE / LAYER / f"{LAYER}.shp"))
    geoms, rings = [], []
    for shp in reader.shapes():
        if shp.shapeType != shapefile.POLYGON:
            raise SystemExit(f"{LAYER}: unexpected shape type {shp.shapeType}")
        geoms.append(to_shape(shp.__geo_interface__))
        pts = np.asarray(shp.points, dtype=np.float64)
        parts = list(shp.parts) + [len(pts)]
        rings.extend(pts[a:b] for a, b in zip(parts[:-1], parts[1:]))
    land = shapely.union_all(geoms)
    shapely.prepare(land)
    return land, rings


def boundary_points(rings):
    """Densified boundary points (lat, lon) without the artificial antimeridian and polar edges."""
    lats, lons = [], []
    for r in rings:
        lo, la = r[:, 0], r[:, 1]
        a_lo, b_lo, a_la, b_la = lo[:-1], lo[1:], la[:-1], la[1:]
        artificial = ((np.abs(a_lo) >= 179.9999) & (np.abs(b_lo) >= 179.9999)) | ((a_la < -89.9) & (b_la < -89.9))
        for i in np.nonzero(~artificial)[0]:
            steps = max(1, int(np.ceil(max(abs(b_la[i] - a_la[i]), abs(b_lo[i] - a_lo[i])) / SPACING_DEG)))
            t = np.arange(steps + 1) / steps
            lats.append(a_la[i] + t * (b_la[i] - a_la[i]))
            lons.append(a_lo[i] + t * (b_lo[i] - a_lo[i]))
    return np.concatenate(lats), np.concatenate(lons)


def main() -> int:
    n = 1024
    if "--size" in sys.argv:
        n = int(sys.argv[sys.argv.index("--size") + 1])
    OUT.mkdir(parents=True, exist_ok=True)
    DEBUG.mkdir(parents=True, exist_ok=True)
    t0 = time.time()
    land, rings = load_land()
    blat, blon = boundary_points(rings)
    tree = cKDTree(earth_unit(blat, blon))
    print(f"{len(rings)} rings, {len(blat)} boundary points ({time.time() - t0:.1f} s)")

    faces = []
    for f in range(6):
        d = face_directions(f, n).reshape(-1, 3)
        d /= np.linalg.norm(d, axis=1, keepdims=True)
        e = np.stack([d[:, 0], d[:, 2], d[:, 1]], axis=1)  # Unity cube direction -> earth-fixed
        chord, _ = tree.query(e, workers=-1)
        dist = np.degrees(2 * np.arcsin(np.clip(chord / 2, 0, 1)))
        lat = np.degrees(np.arcsin(np.clip(e[:, 2], -1, 1)))
        lon = np.degrees(np.arctan2(e[:, 1], e[:, 0]))
        inside = shapely.contains_xy(land, lon, np.clip(lat, -89.99, 89.99))
        faces.append(np.where(inside, dist, -dist).astype(np.float16).reshape(n, n))
        print(f"face {f}: land {inside.mean() * 100:.1f}% ({time.time() - t0:.1f} s)")

    path = OUT / "LandMask50m.bytes"
    with path.open("wb") as fh:
        fh.write(b"LFLM")
        fh.write(struct.pack("<3i", 1, n, 1))
        for face in faces:
            fh.write(face.astype("<f2").tobytes())
    cube = np.stack(faces).astype(np.float32)
    print(f"wrote {path} ({path.stat().st_size} bytes), range {cube.min():.2f} .. {cube.max():.2f} deg")

    # Debug: sample the cube back on an equirectangular grid through the inverse mapping.
    w, h = 3600, 1800
    lat = 90 - (np.arange(h) + 0.5) * 180 / h
    lon = -180 + (np.arange(w) + 0.5) * 360 / w
    lo, la = np.meshgrid(lon, lat)
    e = earth_unit(la, lo)
    face, row, col = direction_to_texel(np.stack([e[..., 0], e[..., 2], e[..., 1]], axis=-1), n)
    v = cube[face, row, col]
    img = np.zeros((h, w, 3), np.uint8)
    land_t = np.clip(v / 10, 0, 1)[..., None]
    sea_t = np.clip(-v / 20, 0, 1)[..., None]
    img[:] = np.where(v[..., None] > 0, (90 + 140 * land_t) * np.array([1.0, 0.85, 0.6]),
                      (200 - 160 * sea_t) * np.array([0.3, 0.55, 1.0])).astype(np.uint8)
    contour = (np.abs(v) % 2.0) < 0.08
    img[contour] = (img[contour] * 0.6).astype(np.uint8)
    Image.fromarray(img).save(DEBUG / "landmask_world.png")
    # Close-up of the Strait of Gibraltar (all on the +X face), bilinear like the GPU, with the edge drawn
    # as a shader would (one-pixel smoothstep on the zero contour) and the true coast points in red.
    h, w = 800, 1200
    la, lo = np.meshgrid(38 - (np.arange(h) + 0.5) * 4 / h, -8 + (np.arange(w) + 0.5) * 6 / w, indexing="ij")
    e = earth_unit(la, lo)
    d = np.stack([e[..., 0], e[..., 2], e[..., 1]], axis=-1)
    s = (-d[..., 2] / d[..., 0] + 1) * 0.5 * n - 0.5
    t = (-d[..., 1] / d[..., 0] + 1) * 0.5 * n - 0.5
    c0, r0 = np.floor(s).astype(int), np.floor(t).astype(int)
    fs, ft = s - c0, t - r0
    f0 = cube[0]
    v = ((1 - ft) * ((1 - fs) * f0[r0, c0] + fs * f0[r0, c0 + 1]) + ft * ((1 - fs) * f0[r0 + 1, c0] + fs * f0[r0 + 1, c0 + 1]))
    px = 4 / h  # degrees per pixel
    a = np.clip(0.5 + v / px, 0, 1)[..., None]
    img = (a * np.array([200, 175, 130]) + (1 - a) * np.array([50, 90, 160])).astype(np.uint8)
    sel = (blat > 34) & (blat < 38) & (blon > -8) & (blon < -2)
    img[((38 - blat[sel]) / px).astype(int), ((blon[sel] + 8) / px).astype(int)] = (220, 30, 30)
    Image.fromarray(img).save(DEBUG / "landmask_gibraltar.png")
    print(f"land mask bake took {time.time() - t0:.1f} s")
    return 0


if __name__ == "__main__":
    sys.exit(main())
