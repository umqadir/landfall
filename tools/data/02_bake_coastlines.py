# /// script
# requires-python = ">=3.11"
# dependencies = ["pyshp==2.3.1", "numpy==2.3.4", "pillow==12.0.0"]
# ///
"""Bake Natural Earth coastlines (1:110m, 1:50m, 1:10m) into the binary polylines Coastlines.Load reads.

Input: artifacts/data-cache/ne_*_coastline/ (from 01). Output:
Assets/Landfall/Data/Desk/Resources/Desk/Coast{110,50,10}m.bytes, and equirectangular debug plots in
artifacts/data-debug/.

Processing, per source line part:
- a closed ring (last point equals first) loses its repeated last point and is flagged Closed;
- segments longer than 1 degree are subdivided linearly in latitude/longitude (Natural Earth lines are
  straight in plate carree, so the line itself is unchanged), so a globe can draw them as chords;
- a segment that crosses the antimeridian (longitude jump over 180 degrees) is split there; a closed
  ring that crosses becomes open pieces;
- longitudes are stored in (-180, 180]: a vertex on the antimeridian is +180 when it lies on the
  eastern side of its line and -179.99998 (the float32 just above -180) on the western side, so no
  stored segment spans more than 1 degree of longitude.

File layout (little-endian): "LFCO", int32 version=1, int32 scale (110/50/10), int32 polylineCount P,
int32 vertexCount V, int32 start[P+1], uint8 closed[P] padded to a multiple of 4, float32 lat[V],
float32 lon[V].

    uv run --script tools/data/02_bake_coastlines.py
"""
import struct
import sys
import time
from pathlib import Path

import numpy as np
import shapefile
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
CACHE = ROOT / "artifacts" / "data-cache"
OUT = ROOT / "Assets" / "Landfall" / "Data" / "Desk" / "Resources" / "Desk"
DEBUG = ROOT / "artifacts" / "data-debug"
LEVELS = [(110, "ne_110m_coastline"), (50, "ne_50m_coastline"), (10, "ne_10m_coastline")]
MAX_STEP_DEG = 1.0
WEST_OF_180 = float(np.nextafter(np.float32(-180.0), np.float32(0.0)))


def densify(lat, lon, closed):
    """Subdivide segments longer than MAX_STEP_DEG (in lat/lon). Antimeridian crossings are left alone."""
    n = len(lat)
    seg_end = n if closed else n - 1
    out_lat, out_lon = [], []
    for i in range(seg_end):
        j = (i + 1) % n
        out_lat.append(lat[i])
        out_lon.append(lon[i])
        dlon = lon[j] - lon[i]
        if abs(dlon) > 180:
            continue
        steps = int(np.ceil(max(abs(lat[j] - lat[i]), abs(dlon)) / MAX_STEP_DEG - 1e-9))
        for k in range(1, steps):
            t = k / steps
            out_lat.append(lat[i] + t * (lat[j] - lat[i]))
            out_lon.append(lon[i] + t * dlon)
    if not closed:
        out_lat.append(lat[-1])
        out_lon.append(lon[-1])
    return np.array(out_lat), np.array(out_lon)


def split_antimeridian(lat, lon, closed):
    """Return [(lat, lon, closed)] pieces with no segment jumping more than 180 degrees of longitude."""
    n = len(lat)
    seg_count = n if closed else n - 1
    jumps = [i for i in range(seg_count) if abs(lon[(i + 1) % n] - lon[i]) > 180]
    if not jumps:
        return [(lat, lon, closed)]
    if closed:
        # Rotate so the ring starts just after the first crossing and ends just before it.
        s = jumps[0] + 1
        lat = np.concatenate([lat[s:], lat[:s], lat[s:s + 1]])
        lon = np.concatenate([lon[s:], lon[:s], lon[s:s + 1]])
        n = len(lat)
        jumps = [i for i in range(n - 1) if abs(lon[i + 1] - lon[i]) > 180]
    pieces = []
    cur_lat, cur_lon = [lat[0]], [lon[0]]
    for i in range(n - 1):
        a, b = i, i + 1
        if abs(lon[b] - lon[a]) > 180:
            # Crossing point: unwrap b next to a, interpolate latitude at the meridian.
            lb = lon[b] + (360 if lon[a] > 0 else -360)
            edge = 180.0 if lon[a] > 0 else -180.0
            t = (edge - lon[a]) / (lb - lon[a])
            mid = lat[a] + t * (lat[b] - lat[a])
            cur_lat.append(mid)
            cur_lon.append(edge)
            pieces.append((np.array(cur_lat), np.array(cur_lon), False))
            cur_lat, cur_lon = [mid, lat[b]], [-edge, lon[b]]
        else:
            cur_lat.append(lat[b])
            cur_lon.append(lon[b])
    pieces.append((np.array(cur_lat), np.array(cur_lon), False))
    return [p for p in pieces if len(p[0]) >= 2]


def to_stored_lon(lon):
    """Map source longitudes to float32 in (-180, 180]; the western side of the antimeridian is WEST_OF_180."""
    out = np.clip(lon, -180.0, 180.0).astype(np.float32)
    out[out <= -180.0] = WEST_OF_180
    return out


def load_polylines(layer):
    reader = shapefile.Reader(str(CACHE / layer / f"{layer}.shp"))
    polylines = []
    for shape in reader.shapes():
        if shape.shapeType != shapefile.POLYLINE:
            raise SystemExit(f"{layer}: unexpected shape type {shape.shapeType}")
        pts = np.asarray(shape.points, dtype=np.float64)
        parts = list(shape.parts) + [len(pts)]
        for a, b in zip(parts[:-1], parts[1:]):
            p = pts[a:b]
            # Drop consecutive duplicate points.
            keep = np.ones(len(p), bool)
            keep[1:] = np.any(np.diff(p, axis=0) != 0, axis=1)
            p = p[keep]
            closed = len(p) >= 4 and np.array_equal(p[0], p[-1])
            if closed:
                p = p[:-1]
            if len(p) < 2:
                continue
            lon, lat = p[:, 0], p[:, 1]
            lat, lon = densify(lat, lon, closed)
            polylines.extend(split_antimeridian(lat, lon, closed))
    return polylines


def write_level(scale, polylines, path):
    starts = [0]
    for lat, _, _ in polylines:
        starts.append(starts[-1] + len(lat))
    lat_all = np.concatenate([p[0] for p in polylines]).astype(np.float32)
    lon_all = to_stored_lon(np.concatenate([p[1] for p in polylines]))
    closed = np.array([1 if p[2] else 0 for p in polylines], np.uint8)
    pc, vc = len(polylines), len(lat_all)
    assert np.all(np.abs(lat_all) <= 90) and np.all(lon_all > -180) and np.all(lon_all <= 180)
    with path.open("wb") as f:
        f.write(b"LFCO")
        f.write(struct.pack("<4i", 1, scale, pc, vc))
        f.write(np.asarray(starts, "<i4").tobytes())
        f.write(closed.tobytes())
        f.write(b"\0" * ((-pc) % 4))
        f.write(lat_all.astype("<f4").tobytes())
        f.write(lon_all.astype("<f4").tobytes())
    # Largest longitude step between consecutive stored vertices (open segments and closing segments).
    max_dlon = 0.0
    for p in range(pc):
        s, e = starts[p], starts[p + 1]
        lo = lon_all[s:e].astype(np.float64)
        d = np.abs(np.diff(lo))
        if closed[p]:
            d = np.append(d, abs(lo[-1] - lo[0]))
        max_dlon = max(max_dlon, float(d.max()) if len(d) else 0.0)
    return pc, vc, int(closed.sum()), max_dlon, lat_all, lon_all, starts, closed


def plot(lat_all, lon_all, starts, closed, path, width, box=None):
    """Equirectangular plot; box = (minLat, minLon, maxLat, maxLon) crops to a region."""
    min_lat, min_lon, max_lat, max_lon = box or (-90, -180, 90, 180)
    height = int(round(width * (max_lat - min_lat) / (max_lon - min_lon)))
    img = Image.new("RGB", (width, height), (12, 24, 48))
    draw = ImageDraw.Draw(img)
    sx = width / (max_lon - min_lon)
    sy = height / (max_lat - min_lat)
    x = (lon_all.astype(np.float64) - min_lon) * sx
    y = (max_lat - lat_all.astype(np.float64)) * sy
    for g in range(-180, 181, 30):
        gx = (g - min_lon) * sx
        draw.line([(gx, 0), (gx, height)], fill=(40, 60, 90))
    for g in range(-90, 91, 30):
        gy = (max_lat - g) * sy
        draw.line([(0, gy), (width, gy)], fill=(40, 60, 90))
    for p in range(len(starts) - 1):
        s, e = starts[p], starts[p + 1]
        pts = list(zip(x[s:e], y[s:e]))
        if closed[p]:
            pts.append(pts[0])
        draw.line(pts, fill=(235, 225, 190), width=1)
    img.save(path)


def main() -> int:
    OUT.mkdir(parents=True, exist_ok=True)
    DEBUG.mkdir(parents=True, exist_ok=True)
    t0 = time.time()
    for scale, layer in LEVELS:
        polylines = load_polylines(layer)
        path = OUT / f"Coast{scale}m.bytes"
        pc, vc, nclosed, max_dlon, lat_all, lon_all, starts, closed = write_level(scale, polylines, path)
        print(f"Coast{scale}m: {pc} polylines ({nclosed} closed), {vc} vertices, "
              f"max lon step {max_dlon:.3f} deg, {path.stat().st_size} bytes")
        plot(lat_all, lon_all, starts, closed, DEBUG / f"coast_{scale}m_world.png", 3600)
        plot(lat_all, lon_all, starts, closed, DEBUG / f"coast_{scale}m_gibraltar.png", 1600,
             (34.5, -7.5, 37.5, -3.5))
        plot(lat_all, lon_all, starts, closed, DEBUG / f"coast_{scale}m_antimeridian.png", 1600,
             (60.0, 170.0, 72.0, 180.0))
    print(f"coastline bake took {time.time() - t0:.1f} s")
    return 0


if __name__ == "__main__":
    sys.exit(main())
