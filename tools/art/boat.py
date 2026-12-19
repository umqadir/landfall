"""Boat: the afterdeck of a small classic wooden yacht (about 11.7 m on deck) with the chart table.

Run: tools/art/build.sh boat  ->  Assets/Landfall/Art/Instruments/Resources/Instruments/Models/Boat.fbx
Optional script args after "--": --no-preview, --quick (small fast previews), shot names to render only those.

Frame: Unity BoatRoot space, metres. The player stands at the origin on the deck floor (y = 0) facing +Z,
which is the boat's STERN. Sea level is y = -2.0 (the hull is modelled down to y = -2.35, no water).

Nodes (every transform is identity; all positions below are BoatRoot coordinates):
  Boat                      root empty at the origin
    Boat_<Material>         static boat meshes, one per material slot: Teak, Caulk, Wood, Paint, Brass,
                            BrassDark, Steel, Rope, Canvas, Glass, Enamel, Silver
    Table                   empty at the origin: the chart table group
      Table_Wood, Table_Brass   table meshes (pedestal locker, top, fiddles, hardware, chart lamp)
      LampLens              red lens of the chart lamp (LampRed), domed disc of radius 19 mm
      LampLight             empty at the lamp bulb; the beam axis is LAMP_AIM (unit vector, below)
      TableTopCentre        empty (0, 0.92, 0.60)
      SextantCradlePos      empty (0.40, 0.92, 0.46)
      ChronometerPos        empty (0.44, 0.92, 0.70)

Key dimensions:
  Deck: laid teak planks 50 mm wide with 5 mm black seams running fore and aft, 150 mm king plank,
    varnished margin board 130 mm wide inside a 45 mm bulwark, planks nibbed into the margin.
    Flat y = 0 for z in [-1.40, 1.30] and |x| < 0.70; sheer rises to +0.45 at the stem and +0.08 at the
    transom; camber drops 35 mm toward the deck edge.
  Plan: stem at z = -9.00, beam 3.36 m at the player (z = 0), max 3.60 m at z = -3.0, transom 1.72 m
    wide at z = 2.62 (sides) to 2.70 (centre). Hull topsides painted, varnished rubbing strake and
    transom, closed below to y = -2.35 (counter stern rises to y = -0.78 at the transom).
  Bulwark 0.16 m with a varnished cap rail (top 0.194 m above the deck edge). Taffrail on turned
    stanchions from z = -2.25 aft round the stern: rail top 0.575 m above the local deck edge
    (0.54 m at the player's beam, 0.655 m above the origin at the transom).
  Cockpit coamings: varnished boards 30 mm thick at |x| = 1.0, 0.27 m high from the trunk's aft corners to
    z = 0.45, swept down into the deck by z = 1.55. Lifelines: two wires each side from the taffrail's forward
    stanchion over bronze stanchions on the cap rail to a bow pulpit.
  Chart table: top y = 0.92, x [-0.60, 0.60], z [0.35, 0.85], 32 mm thick; fiddle lips 12 mm high,
    16 mm wide, inside the edge with open corners (clear flat top x [-0.575, 0.575], z [0.367, 0.833]).
    Pedestal locker x [-0.54, 0.54], z [0.40, 0.81] on a recessed plinth, chart drawer and two
    panelled doors facing the player, brass knobs, hinges and bail pulls.
  Chart lamp: brass post on a bracket behind the table's far-left corner at (-0.565, 0.89..0.96, 0.875),
    gooseneck to a shade whose lens centre is at LAMP_LENS, top of shade below y = 1.04.
  Cabin trunk: aft face z = -1.85 (companionway with drop boards and sliding hatch), forward face
    z = -5.00, about 2.0 m wide, roof crown 0.51 m above the deck. Gallows at z = -1.70
    (legs on the coamings), boom resting on it at y = 1.57; mast at z = -5.60 on the centreline, 15 m above
    the deck. No backstay: running backstays are stowed forward against the aft lower shrouds.
  Horizon: nothing solid rises above y = 1.05 within azimuth +-135 degrees of +Z seen from the origin;
    the check in this script prints the worst elevation per eye height and fails the build otherwise.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy  # noqa: E402
from mathutils import Vector  # noqa: E402

import lf_common as lf  # noqa: E402

ARGS = lf.script_args()

# ----------------------------------------------------------------------------------------------- parameters
Z_STEM, Z_TR_SIDE, Z_TR_C = -9.00, 2.62, 2.70          # stem, transom corners, transom centre (deck level)
PLAN = [(-9.00, 0.00), (-8.70, 0.40), (-8.20, 0.80), (-7.40, 1.18), (-6.40, 1.50), (-5.20, 1.71),
        (-4.20, 1.78), (-3.00, 1.80), (-1.60, 1.765), (0.00, 1.68), (0.90, 1.56), (1.70, 1.34),
        (2.25, 1.10), (2.62, 0.86)]                     # (z, half-breadth at the sheer)
KEEL = [(-9.00, 0.20), (-8.70, -0.80), (-8.20, -1.60), (-7.40, -2.15), (-6.60, -2.35), (0.30, -2.35),
        (1.00, -2.10), (1.70, -1.55), (2.25, -1.05), (2.62, -0.78)]   # (z, hull bottom closure y)
SECTION = [(0.00, 1.000), (0.06, 0.998), (0.15, 0.993), (0.32, 0.980), (0.50, 0.958), (0.65, 0.928),
           (0.78, 0.885), (0.88, 0.80), (0.95, 0.62), (0.99, 0.33), (1.00, 0.0)]  # (depth frac, breadth frac)
TRANSOM_ARC, TRANSOM_RAKE = 0.08, 0.12
SHEER_FWD, SHEER_AFT, FLAT_F, FLAT_A = 0.45, 0.08, -1.40, 1.30
CAMBER = 0.035
BULW_H, BULW_T = 0.16, 0.045
CAP_W, CAP_T = 0.115, 0.034
MARGIN_W = 0.13
PLANK_W, SEAM, KING_W, NIB = 0.050, 0.005, 0.15, 0.40
RAIL_H, RAIL_FWD_Z, RAIL_DROP = 0.575, -2.25, 0.45
TA, TF = -1.85, -5.00                                   # cabin trunk aft / forward faces
TRUNK_SIDE_DECK, TRUNK_H, ROOF_C, TUMBLE = 0.72, 0.42, 0.09, 0.03
MAST_Z, MAST_TOP, HOUNDS = -5.60, 15.0, 8.0
GOOSE_Y, BOOM_END_Z, GALLOWS_Z = 1.30, -1.55, -1.70
TOP_Y, TX0, TX1, TZ0, TZ1 = 0.92, -0.60, 0.60, 0.35, 0.85
LAMP_POST = (-0.565, 0.875)
LAMP_TARGET = (0.0, 0.92, 0.55)
HORIZON_LIMIT_Y = 1.05


# ----------------------------------------------------------------------------------------------- math
def smoothstep(e0, e1, x):
    t = min(1.0, max(0.0, (x - e0) / (e1 - e0)))
    return t * t * (3.0 - 2.0 * t)


def lerp(a, b, t):
    return a + (b - a) * t


def pchip(pts):
    """Monotone cubic interpolation through (x, y) pairs (no overshoot)."""
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    n = len(xs)
    h = [xs[i + 1] - xs[i] for i in range(n - 1)]
    d = [(ys[i + 1] - ys[i]) / h[i] for i in range(n - 1)]
    m = [d[0]] + [0.0] * (n - 2) + [d[-1]]
    for i in range(1, n - 1):
        if d[i - 1] * d[i] > 0:
            w1, w2 = 2 * h[i] + h[i - 1], h[i] + 2 * h[i - 1]
            m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i])

    def f(x):
        if x <= xs[0]:
            return ys[0] + m[0] * (x - xs[0])
        if x >= xs[-1]:
            return ys[-1] + m[-1] * (x - xs[-1])
        lo, hi = 0, n - 1
        while hi - lo > 1:
            mid = (lo + hi) // 2
            if xs[mid] <= x:
                lo = mid
            else:
                hi = mid
        i = lo
        t = (x - xs[i]) / h[i]
        t2, t3 = t * t, t * t * t
        return ((2 * t3 - 3 * t2 + 1) * ys[i] + (t3 - 2 * t2 + t) * h[i] * m[i]
                + (-2 * t3 + 3 * t2) * ys[i + 1] + (t3 - t2) * h[i] * m[i + 1])
    return f


B = pchip(PLAN)
KEEL_Y = pchip(KEEL)


def dB(z, e=1e-3):
    return (B(z + e) - B(z - e)) / (2 * e)


def y_c(z):
    if z < FLAT_F:
        return SHEER_FWD * ((FLAT_F - z) / (FLAT_F - Z_STEM)) ** 2
    if z > FLAT_A:
        return SHEER_AFT * ((z - FLAT_A) / (Z_TR_C - FLAT_A)) ** 2
    return 0.0


def y_deck(x, z):
    return y_c(z) - CAMBER * smoothstep(0.70, 1.80, abs(x))


def z_arc(x):
    bt = B(Z_TR_SIDE)
    return Z_TR_SIDE + TRANSOM_ARC * (1.0 - (x / bt) ** 2)


def bezier(p0, p1, p2, p3, n):
    out = []
    for i in range(n + 1):
        t = i / n
        u = 1 - t
        out.append(Vector(p0) * u ** 3 + Vector(p1) * 3 * u * u * t + Vector(p2) * 3 * u * t * t + Vector(p3) * t ** 3)
    return out


def sag_line(a, b, sag, n):
    a, b = Vector(a), Vector(b)
    return [a.lerp(b, i / n) - Vector((0, sag * 4 * (i / n) * (1 - i / n), 0)) for i in range(n + 1)]


# ----------------------------------------------------------------------------------------------- 2D polylines (x, z)
def dist2(a, b):
    return math.hypot(b[0] - a[0], b[1] - a[1])


def chaikin(pts, iters):
    for _ in range(iters):
        out = [pts[0]]
        for i in range(len(pts) - 1):
            a, b = pts[i], pts[i + 1]
            q = (0.75 * a[0] + 0.25 * b[0], 0.75 * a[1] + 0.25 * b[1])
            r = (0.25 * a[0] + 0.75 * b[0], 0.25 * a[1] + 0.75 * b[1])
            if i > 0:
                out.append(q)
            if i < len(pts) - 2:
                out.append(r)
        out.append(pts[-1])
        pts = out
    return pts


def resample(poly, spacing):
    out = [poly[0]]
    acc = 0.0
    target = spacing(poly[0])
    for i in range(len(poly) - 1):
        a, b = poly[i], poly[i + 1]
        seg = dist2(a, b)
        pos = 0.0
        while seg - pos >= target - acc and seg > 0:
            pos += target - acc
            t = pos / seg
            p = (lerp(a[0], b[0], t), lerp(a[1], b[1], t))
            out.append(p)
            acc = 0.0
            target = spacing(p)
        acc += seg - pos
    if dist2(out[-1], poly[-1]) < 0.35 * target:
        out[-1] = poly[-1]
    else:
        out.append(poly[-1])
    return out


def simplify(poly, tol, max_len):
    """Ramer-Douglas-Peucker on a 2D polyline, keeping segments no longer than max_len."""
    keep = [False] * len(poly)
    keep[0] = keep[-1] = True
    stack = [(0, len(poly) - 1)]
    while stack:
        i, j = stack.pop()
        a, b = poly[i], poly[j]
        L = dist2(a, b)
        best, k = -1.0, -1
        for m in range(i + 1, j):
            p = poly[m]
            d = abs((b[0] - a[0]) * (a[1] - p[1]) - (a[0] - p[0]) * (b[1] - a[1])) / max(L, 1e-9)
            if d > best:
                best, k = d, m
        if k > 0 and (best > tol or L > max_len):
            keep[k] = True
            stack += [(i, k), (k, j)]
    return [p for p, f in zip(poly, keep) if f]


def seg_normal(a, b):
    tx, tz = b[0] - a[0], b[1] - a[1]
    L = math.hypot(tx, tz)
    return (-tz / L, tx / L)


def offset(poly, d):
    """Offsets a half outline (x >= 0, bow to stern) inward by d; returns points and inward normals."""
    out, nor = [], []
    n = len(poly)
    for i in range(n):
        segs = []
        if i > 0:
            segs.append(seg_normal(poly[i - 1], poly[i]))
        if i < n - 1:
            segs.append(seg_normal(poly[i], poly[i + 1]))
        nx, nz = sum(s[0] for s in segs), sum(s[1] for s in segs)
        L = math.hypot(nx, nz)
        nx, nz = nx / L, nz / L
        c = max(0.5, nx * segs[0][0] + nz * segs[0][1])
        out.append((poly[i][0] + d * nx / c, poly[i][1] + d * nz / c))
        nor.append((nx, nz))
    return out, nor


def as_bound(poly):
    """Clip a half outline to x >= 0 and make it strictly monotone in z, for hw()/zcross()."""
    pts = list(poly)
    while len(pts) > 1 and pts[1][0] <= 0.0:
        pts.pop(0)
    if pts[0][0] < 0.0:
        a, b = pts[0], pts[1]
        t = -a[0] / (b[0] - a[0])
        pts[0] = (0.0, lerp(a[1], b[1], t))
    out = [pts[0]]
    for p in pts[1:]:
        if p[1] > out[-1][1] + 1e-6:
            out.append((max(0.0, p[0]), p[1]))
    return out


def hw(bound, z):
    if z <= bound[0][1]:
        return bound[0][0] if abs(z - bound[0][1]) < 1e-9 else -1.0
    if z >= bound[-1][1]:
        return bound[-1][0] if abs(z - bound[-1][1]) < 1e-9 else -1.0
    lo, hi = 0, len(bound) - 1
    while hi - lo > 1:
        mid = (lo + hi) // 2
        if bound[mid][1] <= z:
            lo = mid
        else:
            hi = mid
    a, b = bound[lo], bound[hi]
    return lerp(a[0], b[0], (z - a[1]) / (b[1] - a[1]))


def zcross(bound, x, end):
    rng = range(len(bound) - 1) if end == "fwd" else range(len(bound) - 2, -1, -1)
    for i in rng:
        a, b = bound[i], bound[i + 1]
        if (a[0] - x) * (b[0] - x) <= 0 and a[0] != b[0]:
            return lerp(a[1], b[1], (x - a[0]) / (b[0] - a[0]))
    return None


def build_outline():
    """Starboard half of the deck outline at the sheer (outer face of the bulwark), stem to transom centre."""
    pts = []
    n = int((Z_TR_SIDE - Z_STEM) / 0.03)
    for i in range(n + 1):
        z = Z_STEM + (Z_TR_SIDE - Z_STEM) * i / n
        pts.append((max(0.0, B(z)), z))
    bt = B(Z_TR_SIDE)
    for k in range(1, 15):
        x = bt * (1 - k / 14)
        pts.append((x, z_arc(x)))
    k0 = n - 4                       # fillet the quarter corner
    corner = chaikin(pts[k0:n + 5], 3)
    return pts[:k0] + corner + pts[n + 5:]


def deck_spacing(p):
    z = p[1]
    if -2.45 < z < 2.9:
        return 0.08
    return 0.30


# ----------------------------------------------------------------------------------------------- geometry parts
def newell(pts):
    n = Vector((0.0, 0.0, 0.0))
    for i in range(len(pts)):
        a, b = pts[i], pts[(i + 1) % len(pts)]
        n.x += (a.y - b.y) * (a.z + b.z)
        n.y += (a.z - b.z) * (a.x + b.x)
        n.z += (a.x - b.x) * (a.y + b.y)
    return n


class Part:
    """Geometry in Unity-frame numbers. Faces are wound so that the right-hand-rule normal points out."""

    def __init__(self):
        self.v, self.f = [], []

    def add(self, verts, faces, hint=None):
        base = len(self.v)
        self.v.extend(Vector(p) for p in verts)
        for f in faces:
            f = [i + base for i in f]
            if hint is not None:
                pts = [self.v[i] for i in f]
                c = sum(pts, Vector()) / len(pts)
                h = hint(c) if callable(hint) else Vector(hint)
                if newell(pts).dot(h) < 0:
                    f.reverse()
            self.f.append(tuple(f))


PARTS = {}


def P(mat, kind="smooth", group="Boat", bevel=None):
    """kind: flat | smooth | angle (sharp above 50 deg) | bevel (bevel modifier, hardened normals) | wire."""
    key = (group, mat, kind, bevel)
    if key not in PARTS:
        PARTS[key] = Part()
    return PARTS[key]


def dedupe(face):
    out = []
    for i in face:
        if not out or out[-1] != i:
            out.append(i)
    if len(out) > 1 and out[0] == out[-1]:
        out.pop()
    return out


def lathe(pt, profile, sides, origin=(0, 0, 0), axis=(0, 1, 0), closed=False, phase=0.0):
    """Revolves (r, h) profile points about axis through origin. Profile bottom->top (or CCW if closed)
    gives outward normals; r = 0 makes a pole."""
    R = Vector((0, 1, 0)).rotation_difference(Vector(axis).normalized()).to_matrix()
    o = Vector(origin)
    verts, idx = [], []
    for (r, h) in profile:
        if r < 1e-9:
            verts.append(o + R @ Vector((0, h, 0)))
            idx.append([len(verts) - 1] * sides)
        else:
            row = []
            for c in range(sides):
                t = 2 * math.pi * (c + phase) / sides
                verts.append(o + R @ Vector((r * math.cos(t), h, r * math.sin(t))))
                row.append(len(verts) - 1)
            idx.append(row)
    faces = []
    nr = len(profile)
    for r in range(nr - 1 + (1 if closed else 0)):
        r2 = (r + 1) % nr
        for c in range(sides):
            c2 = (c + 1) % sides
            q = dedupe([idx[r][c], idx[r2][c], idx[r2][c2], idx[r][c2]])
            if len(q) >= 3:
                faces.append(q)
    pt.add(verts, faces)


def frames(path, closed=False, up=(0, 1, 0)):
    n = len(path)
    out, prev = [], None
    upv = Vector(up)
    for i in range(n):
        if closed:
            T = (path[(i + 1) % n] - path[i]).normalized() + (path[i] - path[i - 1]).normalized()
        elif i == 0:
            T = path[1] - path[0]
        elif i == n - 1:
            T = path[-1] - path[-2]
        else:
            T = (path[i + 1] - path[i]).normalized() + (path[i] - path[i - 1]).normalized()
        T.normalize()
        S = upv.cross(T)
        if S.length < 0.25 and prev is not None:
            S = prev - T * prev.dot(T)
        S.normalize()
        out.append((T, S, T.cross(S)))
        prev = S
    return out


def sweep(pt, path, profile, closed=False, caps=True, scale=None, up=(0, 1, 0)):
    """Sweeps a CCW (u, v) profile along path; u = side (up x tangent), v = up. scale(i) -> (su, sv)."""
    path = [Vector(p) for p in path]
    fr = frames(path, closed, up)
    np_ = len(profile)
    verts = []
    for i, (c, (T, S, U)) in enumerate(zip(path, fr)):
        su, sv = scale(i) if scale else (1.0, 1.0)
        for (u, v) in profile:
            verts.append(c + S * (u * su) + U * (v * sv))
    faces = []
    n = len(path)
    for i in range(n - 1 + (1 if closed else 0)):
        i2 = (i + 1) % n
        for j in range(np_):
            j2 = (j + 1) % np_
            faces.append((i * np_ + j, i * np_ + j2, i2 * np_ + j2, i2 * np_ + j))
    pt.add(verts, faces)
    if caps and not closed:
        base = len(pt.v) - len(verts)
        T0, Tn = fr[0][0], fr[-1][0]
        pt.add([], [], None)
        for ring, T in ((0, -T0), (n - 1, Tn)):
            face = [base + ring * np_ + j for j in range(np_)]
            pts = [pt.v[k] for k in face]
            if newell(pts).dot(T) < 0:
                face.reverse()
            pt.f.append(tuple(face))


def circle(r, n, phase=0.0):
    return [(r * math.cos(2 * math.pi * (k + phase) / n), r * math.sin(2 * math.pi * (k + phase) / n)) for k in range(n)]


def rrect(w, h, r, seg=3, cy=0.0):
    """CCW rounded rectangle centred on (0, cy)."""
    pts = []
    for cx_, cy_, a0 in ((w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90), (-w / 2 + r, -h / 2 + r, 180),
                         (w / 2 - r, -h / 2 + r, 270)):
        for k in range(seg + 1):
            a = math.radians(a0 + 90 * k / seg)
            pts.append((cx_ + r * math.cos(a), cy + cy_ + r * math.sin(a)))
    return pts


def tube(pt, path, r, sides=6, caps=True, radii=None):
    sweep(pt, path, circle(r, sides), caps=caps, scale=(lambda i: (radii[i] / r, radii[i] / r)) if radii else None)


BOX_FACES = ((0, 4, 6, 2), (1, 3, 7, 5), (0, 1, 5, 4), (2, 6, 7, 3), (0, 2, 3, 1), (4, 5, 7, 6))


def hexa(pt, corners):
    """8 corners indexed by bits (x, y, z): any convex hexahedron, outward faces."""
    pt.add([Vector(c) for c in corners], BOX_FACES)


def fielded(pt, back_centre, axis, sign, half, depth, inset):
    """Raised (fielded) panel: back face full size on the plane through back_centre normal to axis, front
    face depth further along sign*axis and inset on every side, so its edges are wide chamfers."""
    c = back_centre
    cs = []
    for k in range(8):
        is_front = ((k >> axis) & 1) == (1 if sign > 0 else 0)
        p = [0.0, 0.0, 0.0]
        for a in range(3):
            b = (k >> a) & 1
            if a == axis:
                p[a] = c[a] + ((depth if b else 0.0) if sign > 0 else (0.0 if b else -depth))
            else:
                h = half[a] - (inset if is_front else 0.0)
                p[a] = c[a] + (h if b else -h)
        cs.append(tuple(p))
    hexa(pt, cs)


def box(pt, lo, hi, R=None, pivot=None):
    lo, hi = Vector(lo), Vector(hi)
    cs = []
    for k in range(8):
        p = Vector((hi.x if k & 1 else lo.x, hi.y if k & 2 else lo.y, hi.z if k & 4 else lo.z))
        if R is not None:
            pv = Vector(pivot) if pivot is not None else (lo + hi) / 2
            p = pv + R @ (p - pv)
        cs.append(p)
    hexa(pt, cs)


def grid_box(pt, lo, hi, n):
    """Box with each face subdivided n = (nx, ny, nz): conforming quads for vertex AO."""
    lo, hi = Vector(lo), Vector(hi)
    nx, ny, nz = n
    vid = {}
    verts = []

    def v(i, j, k):
        key = (i, j, k)
        if key not in vid:
            vid[key] = len(verts)
            verts.append(Vector((lerp(lo.x, hi.x, i / nx), lerp(lo.y, hi.y, j / ny), lerp(lo.z, hi.z, k / nz))))
        return vid[key]
    faces, hints = [], []
    for axis, (na, nb, nc) in ((0, (nx, ny, nz)), (1, (ny, nz, nx)), (2, (nz, nx, ny))):
        for side in (0, na):
            for b in range(nb):
                for c in range(nc):
                    def ix(bb, cc):
                        if axis == 0:
                            return v(side, bb, cc)
                        if axis == 1:
                            return v(cc, side, bb)
                        return v(bb, cc, side)
                    faces.append([ix(b, c), ix(b + 1, c), ix(b + 1, c + 1), ix(b, c + 1)])
                    h = [0.0, 0.0, 0.0]
                    h[axis] = 1.0 if side else -1.0
                    hints.append(Vector(h))
    base = len(pt.v)
    pt.v.extend(verts)
    for f, h in zip(faces, hints):
        f = [i + base for i in f]
        if newell([pt.v[i] for i in f]).dot(h) < 0:
            f.reverse()
        pt.f.append(tuple(f))


def rot_y(a):
    c, s = math.cos(a), math.sin(a)
    from mathutils import Matrix
    return Matrix(((c, 0, s), (0, 1, 0), (-s, 0, c)))


def rot_z(a):
    c, s = math.cos(a), math.sin(a)
    from mathutils import Matrix
    return Matrix(((c, -s, 0), (s, c, 0), (0, 0, 1)))


def rot_x(a):
    c, s = math.cos(a), math.sin(a)
    from mathutils import Matrix
    return Matrix(((1, 0, 0), (0, c, -s), (0, s, c)))


# ----------------------------------------------------------------------------------------------- deck plan
OUTLINE = resample(build_outline(), deck_spacing)
OUT_BOUND = as_bound(OUTLINE)
BULW_IN, BULW_IN_N = offset(OUTLINE, BULW_T)
BULW_MID, _ = offset(OUTLINE, BULW_T / 2)
RAIL_LINE = simplify(BULW_MID, 0.0008, 0.5)        # sparser path for the swept rails
STRAKE_LINE = simplify(OUTLINE, 0.0008, 0.5)
MARGIN_IN, _ = offset(OUTLINE, BULW_T + MARGIN_W - SEAM / 2)
PLANK_BOUND = as_bound(offset(OUTLINE, BULW_T + MARGIN_W + SEAM / 2)[0])
MARGIN_BOUND = as_bound(MARGIN_IN)
BULW_MID_BOUND = as_bound(BULW_MID)


def make_zgrid():
    zs, z = [], Z_STEM
    while z < Z_TR_C + 0.01:
        zs.append(z)
        z += 0.10 if -0.95 < z < 1.75 else (0.15 if -2.45 < z < 2.8 else 0.45)
    return zs


ZGRID = make_zgrid()


def trunk_half():
    def tw(z):
        return B(z) - TRUNK_SIDE_DECK
    coarse = [(0.0, TF - 0.04), (0.5 * tw(TF), TF - 0.03), (tw(TF), TF)]
    n = 8
    for i in range(1, n):
        z = lerp(TF + 0.30, TA - 0.30, (i - 1) / (n - 2))
        coarse.append((tw(z), z))
    coarse += [(tw(TA), TA), (0.5 * tw(TA), TA + 0.03), (0.0, TA + 0.04)]
    return resample(chaikin(coarse, 4), lambda p: 0.10)


TRUNK = trunk_half()
TRUNK_BOUND = as_bound(TRUNK)


def roof_y(x, z):
    return y_c(z) + TRUNK_H + ROOF_C * (1.0 - (x / 1.12) ** 2)


# ----------------------------------------------------------------------------------------------- deck
def deck_strip(pt, rows, sign, depth=0.0):
    """rows: (z, xl, xr) in starboard |x|; a quad strip lying on the deck surface."""
    verts, faces, prev = [], [], None
    for (z, xl, xr) in rows:
        if xr - xl < 1e-4:
            x = (xl + xr) / 2
            cur = [len(verts)]
            verts.append((sign * x, y_deck(x, z) - depth, z))
        else:
            cur = [len(verts), len(verts) + 1]
            verts.append((sign * xl, y_deck(xl, z) - depth, z))
            verts.append((sign * xr, y_deck(xr, z) - depth, z))
        if prev is not None:
            face = dedupe(prev + cur[::-1])
            if len(face) >= 3:
                faces.append(face)
        prev = cur
    pt.add(verts, faces, hint=(0, 1, 0))


def trunk_hides(z, b):
    return TF + 0.22 < z < TA - 0.22 and b < hw(TRUNK_BOUND, z) - 0.08


def plank_rows(a, b, bound, nib=True):
    """Rows (z, a, xr) of one plank column [a, b] between its nibbed or tapered ends, and nib info."""
    zt_f, zt_a = zcross(bound, a, "fwd"), zcross(bound, a, "aft")
    if zt_f is None or zt_a is None or zt_a - zt_f < 0.05:
        return [], None, None
    n = a + NIB * (b - a)
    zs, ze = zt_f, zt_a
    nib_f = nib_a = None
    if nib:
        zn_f, zn_a = zcross(bound, n, "fwd"), zcross(bound, n, "aft")
        if zn_f is not None and zn_f - zt_f > (n - a) * 1.0:
            zs, nib_f = zn_f, zn_f
        if zn_a is not None and zt_a - zn_a > (n - a) * 1.0:
            ze, nib_a = zn_a, zn_a
    zb_f, zb_a = zcross(bound, b, "fwd"), zcross(bound, b, "aft")
    zset = {zs, ze}
    zset.update(z for z in ZGRID if zs < z < ze)
    for z0, z1 in ((zs, zb_f if zb_f is not None else zs + 0.4), (zb_a if zb_a is not None else ze - 0.4, ze)):
        z0, z1 = max(zs, min(z0, z1)), min(ze, max(z0, z1))
        k = max(1, int((z1 - z0) / 0.05))
        zset.update(lerp(z0, z1, i / k) for i in range(k + 1))
    rows = []
    for z in sorted(zset):
        xr = min(b, max(a, hw(bound, z)))
        rows.append((z, a, xr))
    return rows, nib_f, nib_a


def split_rows(rows, cuts, b):
    """Splits a plank's rows at butt joints (z list) and where the cabin trunk covers it."""
    pieces, cur = [], []
    cuts = sorted(c for c in cuts if rows[0][0] + 0.3 < c < rows[-1][0] - 0.3)
    ci = 0
    for r in rows:
        z = r[0]
        while ci < len(cuts) and z > cuts[ci]:
            c = cuts[ci]
            if cur:
                zz = c - SEAM / 2
                cur.append((zz, cur[-1][1], cur[-1][2]))
                pieces.append(cur)
            cur = [(c + SEAM / 2, r[1], r[2])]
            ci += 1
        if trunk_hides(z, b):
            if len(cur) > 1:
                pieces.append(cur)
            cur = []
            continue
        cur.append(r)
    if len(cur) > 1:
        pieces.append(cur)
    return [p for p in pieces if p[-1][0] - p[0][0] > 0.01]


def build_deck():
    teak = P("Teak")
    wood = P("Wood", "smooth")
    caulk = P("Caulk", "flat")
    # caulk base under everything inside the bulwark
    base_half = as_bound(offset(resample(OUTLINE, lambda p: 0.25), BULW_T - 0.012)[0])
    rows = []
    for (x, z) in base_half:
        rows.append([(x * (2 * k / 14 - 1), z) for k in range(15)])
    verts, faces = [], []
    for i, row in enumerate(rows):
        for (x, z) in row:
            verts.append((x, y_deck(x, z) - 0.004, z))
        if i:
            for k in range(14):
                a, b = (i - 1) * 15 + k, i * 15 + k
                faces.append((a, a + 1, b + 1, b))
    caulk.add(verts, faces, hint=(0, 1, 0))
    # margin board along the bulwark, both sides
    for sign in (1, -1):
        verts, faces = [], []
        for i, (po, pi) in enumerate(zip(BULW_IN, MARGIN_IN)):
            xo, xi = max(0.0, po[0]), max(0.0, pi[0])
            verts.append((sign * xo, y_deck(xo, po[1]), po[1]))
            verts.append((sign * xi, y_deck(xi, pi[1]), pi[1]))
            if i:
                faces.append((2 * i - 2, 2 * i - 1, 2 * i + 1, 2 * i))
        wood.add(verts, faces, hint=(0, 1, 0))
    # king plank
    rows, _, _ = plank_rows(0.0, KING_W / 2, PLANK_BOUND, nib=False)
    for piece in split_rows(rows, [], KING_W / 2):
        verts, faces, prev = [], [], None
        for (z, _, xr) in piece:
            if xr < 1e-4:
                cur = [len(verts)]
                verts.append((0.0, y_deck(0, z), z))
            else:
                cur = [len(verts), len(verts) + 1]
                verts.append((-xr, y_deck(xr, z), z))
                verts.append((xr, y_deck(xr, z), z))
            if prev is not None:
                f = dedupe(prev + cur[::-1])
                if len(f) >= 3:
                    faces.append(f)
            prev = cur
        teak.add(verts, faces, hint=(0, 1, 0))
    # planks, nibbed into the margin; tongues of margin fill the nibs
    k = 0
    maxx = max(p[0] for p in PLANK_BOUND)
    while True:
        a = KING_W / 2 + SEAM + k * (PLANK_W + SEAM)
        b = a + PLANK_W
        if a > maxx - 0.004:
            break
        rows, nib_f, nib_a = plank_rows(a, b, PLANK_BOUND)
        if rows:
            butts = [-8.1 + ((k * 3) % 7) * 0.61 + j * 4.3 for j in range(4)]
            pieces = split_rows(rows, butts, b)
            for sign in (1, -1):
                for piece in pieces:
                    deck_strip(teak, piece, sign)
            for zn, end in ((nib_f, "fwd"), (nib_a, "aft")):
                if zn is None:
                    continue
                ztip = zcross(MARGIN_BOUND, a, end)
                if ztip is None:
                    continue
                z0, z1 = (ztip, zn - SEAM) if end == "fwd" else (zn + SEAM, ztip)
                if z1 - z0 < 0.005:
                    continue
                m = max(2, int((z1 - z0) / 0.06))
                trows = []
                for i in range(m + 1):
                    z = lerp(z0, z1, i / m)
                    trows.append((z, a, max(a, min(b, hw(MARGIN_BOUND, z)))))
                for sign in (1, -1):
                    deck_strip(wood, trows, sign)
        k += 1


# ----------------------------------------------------------------------------------------------- hull, bulwark, rails
def build_hull():
    paint = P("Paint")
    stations = []
    z = Z_STEM + 0.03
    while z < Z_TR_SIDE - 0.2:
        stations.append(z)
        z += 0.45 if z < -3.0 else 0.26
    stations.append(Z_TR_SIDE - 0.12)
    rings = []
    for z in stations + [None]:
        last = z is None
        zz = Z_TR_SIDE if last else z
        bz = B(zz)
        ys = y_deck(bz, zz)
        ybot = KEEL_Y(zz)
        half = [(bz, ys + BULW_H, 0.0)]
        for (fy, fx) in SECTION:
            half.append((bz * fx, ys + (ybot - ys) * fy, fy))
        ring = []
        for (x, y, fy) in half + [(-x, y, fy) for (x, y, fy) in reversed(half[:-1])]:
            if last:
                ring.append(Vector((x, y, z_arc(min(abs(x), bz)) - TRANSOM_RAKE * fy)))
            else:
                ring.append(Vector((x, y, zz)))
        rings.append(ring)
    nc = len(rings[0])
    verts = [p for ring in rings for p in ring]
    faces = []
    for i in range(len(rings) - 1):
        for j in range(nc - 1):
            faces.append((i * nc + j, (i + 1) * nc + j, (i + 1) * nc + j + 1, i * nc + j + 1))
    paint.add(verts, faces)
    # bow cap and varnished transom
    for ring, mat, hint in ((rings[0], "Paint", (0, 0, -1)), (rings[-1], "Wood", (0, 0, 1))):
        c = sum(ring, Vector()) / len(ring)
        vs = [c] + ring
        fs = [(0, 1 + j, 1 + (j + 1) % len(ring)) for j in range(len(ring))]
        P(mat).add(vs, fs, hint=hint)
    # bulwark inner face (painted)
    for sign in (1, -1):
        verts, faces = [], []
        for i, (xi, zi) in enumerate(simplify(BULW_IN, 0.0008, 0.25)):
            xi = max(0.0, xi)
            top = y_deck(xi, zi) + BULW_H
            bot = y_deck(xi, zi) - 0.004
            for t in (0.0, 0.25, 1.0):
                verts.append((sign * xi, lerp(bot, top, t), zi))
            if i:
                for r in range(2):
                    a, b = (i - 1) * 3 + r, i * 3 + r
                    faces.append((a, b, b + 1, a + 1))
        # faces look inboard: toward the centreline and toward amidships
        paint.add(verts, faces, hint=lambda c: Vector((-c.x, 0.0, (-3.0 - c.z) * 0.15)))


def loop_path(half, height, start_z=None):
    """Closed-loop path (bow -> starboard -> transom -> port -> bow) from a half outline, with heights."""
    pts = [(x, z) for (x, z) in half if x >= 0.0]
    if start_z is not None:
        pts = [p for p in pts if p[1] >= start_z]
    stb = [Vector((x, height(x, z), z)) for (x, z) in pts]
    port = [Vector((-p.x, p.y, p.z)) for p in reversed(stb[:-1])]
    return stb + port


def build_rails():
    wood = P("Wood")
    # cap rail (open loop starting and ending at the stem)
    path = loop_path(RAIL_LINE, lambda x, z: y_deck(x, z) + BULW_H)
    hw_, r_ = CAP_W / 2, 0.012
    prof = [(-hw_, 0.0), (hw_, 0.0)]
    prof += [(hw_ - r_ + r_ * math.cos(a), CAP_T - r_ + r_ * math.sin(a)) for a in (0.0, math.pi / 4, math.pi / 2)]
    prof += [(-hw_ + r_ + r_ * math.cos(a), CAP_T - r_ + r_ * math.sin(a)) for a in
             (math.pi / 2, 3 * math.pi / 4, math.pi)]
    sweep(wood, path, prof)
    # rubbing strake on the topsides just below the sheer
    path = loop_path(STRAKE_LINE, lambda x, z: y_deck(x, z) - 0.075)
    prof = [(-0.004, -0.032), (0.014, -0.029), (0.026, -0.012), (0.026, 0.012), (0.014, 0.029), (-0.004, 0.032)]
    sweep(wood, path, prof)
    # taffrail: oval rail on turned stanchions, ends swept down into the cap rail
    half = [(x, z) for (x, z) in RAIL_LINE if z >= RAIL_FWD_Z]
    x0 = hw(BULW_MID_BOUND, RAIL_FWD_Z)
    full = [(x0, RAIL_FWD_Z)] + half
    cap_top = BULW_H + CAP_T
    centre = RAIL_H - 0.021
    stb = []
    for k in range(9, 0, -1):          # descending end, forward of RAIL_FWD_Z
        phi = math.pi / 2 * k / 9
        z = RAIL_FWD_Z - RAIL_DROP * math.sin(phi)
        x = hw(BULW_MID_BOUND, z)
        stb.append(Vector((x, y_deck(x, z) + cap_top - 0.008 + (centre - cap_top + 0.008) * math.cos(phi), z)))
    for (x, z) in full:
        stb.append(Vector((x, y_deck(x, z) + centre, z)))
    path = stb + [Vector((-p.x, p.y, p.z)) for p in reversed(stb[:-1])]
    sweep(wood, path, [(0.028 * math.cos(a), 0.021 * math.sin(a)) for a in
                       (2 * math.pi * k / 8 for k in range(8))])
    # stanchions: evenly spaced along the full-height part, one on the centreline aft
    full_dense = [(hw(BULW_MID_BOUND, RAIL_FWD_Z), RAIL_FWD_Z)] + [(x, z) for (x, z) in BULW_MID if z > RAIL_FWD_Z]
    pts = [Vector((x, 0, z)) for (x, z) in full_dense]
    pts = pts + [Vector((-p.x, 0, p.z)) for p in reversed(pts[:-1])]
    cum = [0.0]
    for i in range(1, len(pts)):
        cum.append(cum[-1] + (pts[i] - pts[i - 1]).length)
    L = cum[-1]
    n = int(round(L / 0.50 / 2)) * 2
    prof_n = [(0.0, 0.0), (0.024, 0.0), (0.024, 0.010), (0.016, 0.026), (0.0145, 0.054),
              (0.0118, 0.14), (0.0118, 0.255), (0.0150, 0.272), (0.019, 0.300),
              (0.019, 1.0), (0.0, 1.0)]
    stan = P("Wood", "angle")
    STAN = []
    for s in range(n + 1):
        d = L * s / n
        i = max(1, next(k for k in range(len(cum)) if cum[k] >= d - 1e-9))
        t = (d - cum[i - 1]) / max(1e-9, cum[i] - cum[i - 1])
        p = pts[i - 1].lerp(pts[i], t)
        yb = y_deck(p.x, p.z) + cap_top
        yt = y_deck(p.x, p.z) + RAIL_H - 0.036
        h = yt - yb
        prof = [(r, hh if hh < 0.5 else h) for (r, hh) in prof_n]
        lathe(stan, prof, 8, origin=(p.x, yb - 0.004, p.z))
        STAN.append(p)
    return STAN


# ----------------------------------------------------------------------------------------------- deck gear helpers
def cleat(pt, centre, along, up=(0, 1, 0), L=0.18, H=0.045):
    c, a, u = Vector(centre), Vector(along).normalized(), Vector(up).normalized()
    path, radii = [], []
    for k in range(13):
        t = -1 + 2 * k / 12
        path.append(c + a * (t * L / 2) + u * (H * (0.86 - 0.16 * t * t)))
        radii.append(H * (0.20 + 0.11 * (1 - abs(t)) ** 0.6))
    tube(pt, path, H * 0.3, 8, radii=radii)
    for t in (-0.42, 0.42):
        lathe(pt, [(0, 0), (0.30 * H, 0), (0.24 * H, 0.45 * H), (0.17 * H, 0.9 * H), (0, 0.9 * H)], 8,
              origin=c + a * (t * L / 2) - u * 0.004, axis=u)


def coil_hanging(pt, top, outward, loops=5, w=0.10, h=0.20, r=0.006):
    """Rope coil hanging from a cleat at top, loops in the plane of 'side' x vertical."""
    o = Vector(outward).normalized()
    side = Vector((0, 1, 0)).cross(o).normalized()
    for k in range(loops):
        c = Vector(top) + o * (0.012 * k) + side * (0.008 * (k - loops / 2)) - Vector((0, h * (0.98 + 0.03 * k), 0))
        pts = []
        for i in range(11):
            a = 2 * math.pi * i / 11
            pts.append(c + side * (w * (0.9 + 0.03 * k) * math.sin(a)) + Vector((0, h * math.cos(a), 0)))
        sweep(pt, pts, circle(r, 4), closed=True)


def coil_flaked(pt, centre, angle=0.0, loops=3, rx=0.09, rz=0.15, r=0.0065):
    """Loose loops of rope lying on the deck."""
    c = Vector(centre)
    for k in range(loops):
        a0 = angle + 0.25 * k
        cc = c + Vector((0.012 * math.cos(1.7 * k), 0, 0.012 * math.sin(2.3 * k)))
        pts = []
        for i in range(14):
            a = 2 * math.pi * i / 14
            x, z = rx * (1 + 0.04 * k) * math.cos(a), rz * (1 - 0.03 * k) * math.sin(a)
            xx, zz = x * math.cos(a0) - z * math.sin(a0), x * math.sin(a0) + z * math.cos(a0)
            yy = y_deck(cc.x + xx, cc.z + zz) + r + 0.0045 * k * (0.6 + 0.4 * math.sin(a * 2 + k))
            pts.append(Vector((cc.x + xx, yy, cc.z + zz)))
        sweep(pt, pts, circle(r, 5), closed=True)


def flemish(pt, centre, r_in=0.035, r_out=0.145, r=0.0075, phase=0.0):
    c = Vector(centre)
    pitch = 2 * r * 1.04
    turns = (r_out - r_in) / pitch
    total = 2 * math.pi * turns
    pts, a = [], 0.0
    while a <= total:
        rad = r_in + pitch * a / (2 * math.pi)
        x, z = c.x + rad * math.cos(a + phase), c.z + rad * math.sin(a + phase)
        pts.append(Vector((x, y_deck(x, z) + r * 0.92, z)))
        a += 0.05 / max(rad, 0.04)
    tube(pt, pts, r, 5)
    return pts[-1]


def bail(pt, centre, w=0.07, drop=0.028, r=0.0032, face=(0, 0, -1)):
    """Brass drop-handle hanging below a backplate on a vertical face whose outward normal is face."""
    c = Vector(centre)
    f = Vector(face).normalized()
    side = Vector((0, 1, 0)).cross(f).normalized()
    pts = []
    for k in range(13):
        a = math.pi * k / 12
        pts.append(c + side * (-w / 2 * math.cos(a)) - Vector((0, drop * math.sin(a), 0)) + f * 0.006)
    tube(pt, pts, r, 8)


# ----------------------------------------------------------------------------------------------- chart table
def build_table():
    g = "Table"
    wb = P("Wood", "bevel", g, (0.003, 2))
    wf = P("Wood", "bevel", g, (0.0015, 1))
    brass = P("Brass", "angle", g)
    brass_b = P("Brass", "bevel", g, (0.0008, 1))
    # top: subdivided so vertex AO resolves the fiddles; fiddles 12 mm lips with open corners
    grid_box(P("Wood", "bevel", g, (0.004, 3)), (TX0, TOP_Y - 0.032, TZ0), (TX1, TOP_Y, TZ1), (24, 1, 10))
    fid = P("Wood", "bevel", g, (0.0045, 3))
    box(fid, (-0.553, TOP_Y - 0.001, 0.351), (0.553, TOP_Y + 0.012, 0.367))
    box(fid, (-0.553, TOP_Y - 0.001, 0.833), (0.553, TOP_Y + 0.012, 0.849))
    for s in (1, -1):
        x0, x1 = sorted((s * 0.583, s * 0.599))
        box(fid, (x0, TOP_Y - 0.001, 0.392), (x1, TOP_Y + 0.012, 0.808))
    # carcass and plinth
    grid_box(wb, (-0.54, 0.070, 0.40), (0.54, TOP_Y - 0.031, 0.81), (12, 8, 5))
    grid_box(P("Wood", "bevel", g, (0.002, 1)), (-0.52, 0.0, 0.42), (0.52, 0.072, 0.79), (12, 1, 5))
    # chart drawer
    box(wb, (-0.515, 0.772, 0.384), (0.515, 0.866, 0.401))
    # two panelled doors (frame and fielded panel), overlaying the carcass front
    for s in (-1, 1):
        xa, xb = sorted((s * 0.0035, s * 0.515))
        ya, yb = 0.085, 0.762
        zf, zb = 0.382, 0.401
        box(wb, (xa, ya, zf), (xa + 0.055, yb, zb))
        box(wb, (xb - 0.055, ya, zf), (xb, yb, zb))
        box(wb, (xa + 0.055, ya, zf), (xb - 0.055, ya + 0.065, zb))
        box(wb, (xa + 0.055, yb - 0.065, zf), (xb - 0.055, yb, zb))
        fielded(wf, ((xa + xb) / 2, (ya + yb) / 2, 0.400), 2, -1, ((xb - xa) / 2 - 0.052, (yb - ya) / 2 - 0.062, 0),
                0.009, 0.016)
        # knob near the meeting stiles
        kx = s * 0.036
        lathe(brass, [(0, 0), (0.011, 0), (0.011, 0.002), (0.0055, 0.006), (0.005, 0.012), (0.0105, 0.018),
                      (0.0125, 0.024), (0.0105, 0.030), (0.006, 0.0335), (0, 0.034)], 16,
              origin=(kx, 0.45, zf + 0.001), axis=(0, 0, -1))
        # hinges on the outer stiles
        hx = s * 0.5165
        for hy in (0.17, 0.68):
            lathe(brass, [(0, 0), (0.0052, 0), (0.0052, 0.052), (0.003, 0.055), (0, 0.056)], 12,
                  origin=(hx, hy - 0.028, zf - 0.001))
            box(brass_b, (min(hx, hx - s * 0.022), hy - 0.024, zf - 0.0015), (max(hx, hx - s * 0.022), hy + 0.024, zf))
    # drawer pulls
    for px in (-0.27, 0.27):
        box(brass_b, (px - 0.05, 0.808, 0.380), (px + 0.05, 0.832, 0.3835))
        for ex in (-0.036, 0.036):
            lathe(brass, [(0, 0), (0.0055, 0), (0.0045, 0.006), (0, 0.007)], 10, origin=(px + ex, 0.825, 0.381),
                  axis=(0, 0, -1))
        bail(brass, (px, 0.823, 0.380), w=0.072, drop=0.026)
    # side panels (frame and fielded panel) on both ends of the locker
    for s in (-1, 1):
        x0, x1 = (0.54, 0.552) if s > 0 else (-0.552, -0.54)
        box(wb, (x0, 0.070, 0.40), (x1, 0.889, 0.455))
        box(wb, (x0, 0.070, 0.755), (x1, 0.889, 0.81))
        box(wb, (x0, 0.070, 0.455), (x1, 0.140, 0.755))
        box(wb, (x0, 0.815, 0.455), (x1, 0.889, 0.755))
        fielded(wf, (s * 0.540, 0.4775, 0.605), 0, s, (0, 0.341, 0.153), 0.009, 0.016)
    # bronze deck brackets at the plinth corners
    for sx in (-1, 1):
        for zc, zs in ((0.42, -1), (0.79, 1)):
            x = sx * 0.40
            box(brass_b, (x - 0.025, 0.0, zc + zs * 0.003 - (0.035 if zs < 0 else 0)),
                (x + 0.025, 0.003, zc + zs * 0.003 + (0.035 if zs > 0 else 0)))
            z0, z1 = sorted((zc, zc + zs * 0.003))
            box(brass_b, (x - 0.025, 0.0, z0), (x + 0.025, 0.045, z1))
    build_lamp()


LAMP = {}


def build_lamp():
    g = "Table"
    brass = P("Brass", "angle", g)
    brass_b = P("Brass", "bevel", g, (0.0008, 1))
    px, pz = LAMP_POST
    # bracket screwed to the back edge of the table top, arm out to the post
    box(brass_b, (px - 0.018, TOP_Y - 0.030, TZ1), (px + 0.018, TOP_Y - 0.002, TZ1 + 0.004))
    box(brass_b, (px - 0.008, TOP_Y - 0.027, TZ1 + 0.004), (px + 0.008, TOP_Y - 0.017, pz))
    y0 = TOP_Y - 0.032
    lathe(brass, [(0, 0), (0.0105, 0), (0.0105, 0.006), (0.0075, 0.010), (0.0065, 0.014), (0.0065, 0.058),
                  (0.0078, 0.062), (0.0078, 0.068), (0.0050, 0.071), (0, 0.071)], 14, origin=(px, y0, pz))
    top = Vector((px, y0 + 0.068, pz))
    hood = Vector((px + 0.040, 1.012, pz - 0.068))
    aim = (Vector(LAMP_TARGET) - hood).normalized()
    path = bezier(top, top + Vector((0, 0.050, -0.004)), hood - aim * 0.045 + Vector((0, 0.012, 0)), hood, 32)
    radii = [0.0044 + 0.0007 * math.cos(2 * math.pi * i / 2.5) for i in range(len(path))]
    tube(brass, path, 0.0044, 8, radii=radii)
    # shade: a closed brass cup whose mouth holds the lens
    lathe(brass, [(0, -0.004), (0.010, -0.004), (0.016, 0.002), (0.0185, 0.012), (0.0195, 0.034), (0.022, 0.040),
                  (0.022, 0.045), (0.0195, 0.045), (0.0190, 0.041), (0, 0.041)], 20, origin=hood, axis=aim)
    lens = Part()
    lathe(lens, [(0.0192, 0.0405), (0.013, 0.0425), (0.006, 0.0434), (0, 0.0436)], 20, origin=hood, axis=aim)
    LAMP["lens"] = lens
    LAMP["light"] = hood + aim * 0.022
    LAMP["lens_centre"] = hood + aim * 0.0436
    LAMP["aim"] = aim


# ----------------------------------------------------------------------------------------------- cabin trunk
def port_light(origin, normal, r=0.045):
    n = Vector(normal).normalized()
    lathe(P("Brass", "angle"), [(r + 0.001, -0.003), (r + 0.019, -0.003), (r + 0.021, 0.002), (r + 0.017, 0.008),
                                (r + 0.009, 0.0115), (r + 0.002, 0.0105), (r - 0.001, 0.006)], 12,
          origin=origin, axis=n, closed=True)
    lathe(P("Enamel"), [(r + 0.002, 0.001), (0, 0.001)], 12, origin=origin, axis=n)
    lathe(P("Glass"), [(r + 0.002, 0.0045), (0.6 * r, 0.0055), (0, 0.006)], 12, origin=origin, axis=n)
    for k in range(4):           # dogs
        a = 2 * math.pi * (k + 0.5) / 4
        side = n.cross(Vector((0, 1, 0)) if abs(n.y) < 0.9 else Vector((1, 0, 0))).normalized()
        up = side.cross(n)
        p = Vector(origin) + (side * math.cos(a) + up * math.sin(a)) * (r + 0.026)
        lathe(P("BrassDark", "angle"), [(0, 0), (0.007, 0), (0.006, 0.007), (0, 0.011)], 6,
              origin=p, axis=n)


def build_trunk():
    loop = TRUNK + [(-x, z) for (x, z) in reversed(TRUNK[1:-1])]
    half_in, _ = offset(TRUNK, TUMBLE)          # tumblehome: the top ring is inset all round
    loop_in = half_in + [(-x, z) for (x, z) in reversed(half_in[1:-1])]
    cz = (TA + TF) / 2
    wall = P("Wood")
    verts, faces = [], []
    fr = (0.0, 0.10, 0.45, 0.8, 1.0)
    nl = len(loop)
    for i, ((x, z), (xi, zi)) in enumerate(zip(loop, loop_in)):
        bot = y_deck(x, z) - 0.012
        top = roof_y(xi, zi) - 0.030
        for t in fr:
            verts.append((lerp(x, xi, t), lerp(bot, top, t), lerp(z, zi, t)))
    m = len(fr)
    for i in range(nl):
        i2 = (i + 1) % nl
        for j in range(m - 1):
            faces.append((i * m + j, i * m + j + 1, i2 * m + j + 1, i2 * m + j))
    wall.add(verts, faces, hint=lambda c: Vector((c.x, 0, (c.z - cz) * 0.6)))
    # eyebrow trim round the top of the walls (overhangs outward)
    path = [Vector((xi, roof_y(xi, zi) - 0.030, zi)) for (xi, zi) in loop_in]
    fr0 = frames(path, closed=True)
    if fr0[0][1].dot(Vector((path[0].x, 0, path[0].z - cz))) < 0:
        path.reverse()
    sweep(wall, path, [(-0.035, -0.002), (0.014, -0.002), (0.024, 0.016), (0.012, 0.038), (-0.035, 0.040)], closed=True)
    # painted cambered roof
    roof = P("Paint")
    rb, _ = offset(TRUNK, TUMBLE + 0.018)
    rb = as_bound(rb)
    verts, faces = [], []
    nx = 13
    for i, (x, z) in enumerate(rb):
        for k in range(nx):
            xx = x * (2 * k / (nx - 1) - 1)
            verts.append((xx, roof_y(xx, z) - 0.002, z))
        if i:
            for k in range(nx - 1):
                a, b = (i - 1) * nx + k, i * nx + k
                faces.append((a, a + 1, b + 1, b))
    roof.add(verts, faces, hint=(0, 1, 0))
    # companionway: drop boards, side trims, sliding hatch on runners
    wb = P("Wood", "bevel", "Boat", (0.004, 2))
    zf = zcross(TRUNK_BOUND, 0.0, "aft")
    yb0 = y_deck(0, zf) + 0.03
    ytop = roof_y(0, zf) - 0.035
    nb = 3
    for k in range(nb):
        y0 = lerp(yb0, ytop, k / nb) + 0.002
        y1 = lerp(yb0, ytop, (k + 1) / nb) - 0.002
        box(wb, (-0.285, y0, zf - 0.004), (0.285, y1, zf + 0.020))
    for s in (-1, 1):
        x0, x1 = sorted((s * 0.285, s * 0.345))
        box(wb, (x0, y_deck(0, zf) - 0.005, zf - 0.01), (x1, ytop + 0.03, zf + 0.030))
    box(wb, (-0.345, y_deck(0, zf) - 0.005, zf - 0.01), (0.345, yb0, zf + 0.034))
    crown = roof_y(0, zf)
    for s in (-1, 1):
        x0, x1 = sorted((s * 0.33, s * 0.385))
        box(wb, (x0, crown - 0.03, zf - 1.30), (x1, crown + 0.065, zf + 0.03))
    box(P("Wood", "bevel", "Boat", (0.008, 3)), (-0.34, crown + 0.035, zf - 0.72), (0.34, crown + 0.105, zf + 0.05))
    box(wb, (-0.385, crown - 0.01, zf - 1.40), (0.385, crown + 0.12, zf - 1.28))
    brass = P("Brass", "angle")
    bail(brass, (0.0, crown + 0.088, zf + 0.051), w=0.11, drop=0.03, r=0.004, face=(0, 0, 1))
    box(P("Brass", "bevel", "Boat", (0.001, 1)), (-0.07, crown + 0.08, zf + 0.050), (0.07, crown + 0.097, zf + 0.053))
    box(P("BrassDark", "bevel", "Boat", (0.001, 1)), (-0.02, ytop - 0.07, zf + 0.020), (0.02, ytop - 0.01, zf + 0.024))
    # portlights: three per side, two in the aft face beside the companionway
    for s in (-1, 1):
        for z in (-2.55, -3.35, -4.15):
            xb = hw(TRUNK_BOUND, z)
            t = 0.52
            x = lerp(xb, xb - TUMBLE, t)
            y = lerp(y_deck(xb, z) - 0.012, roof_y(xb - TUMBLE, z) - 0.03, t)
            port_light((s * x, y, z), Vector((s, TUMBLE / (TRUNK_H - 0.03), 0.0)))
        x = 0.66
        zf_x = zcross(TRUNK_BOUND, x, "aft")
        y = lerp(y_deck(x, zf_x), roof_y(x, zf_x), 0.55)
        port_light((s * x, y, zf_x - 0.002), (s * 0.05, 0.05, 1.0), r=0.040)
    # grab rails on the roof
    for s in (-1, 1):
        zs = [lerp(-2.25, -4.55, i / 16) for i in range(17)]
        path = []
        for z in zs:
            x = hw(TRUNK_BOUND, z) - 0.17
            path.append(Vector((s * x, roof_y(x, z) + 0.068, z)))
        sweep(P("Wood", "smooth"), path, rrect(0.026, 0.030, 0.009, 1))
        for k in range(9):
            z = lerp(-2.30, -4.50, k / 8)
            x = hw(TRUNK_BOUND, z) - 0.17
            box(P("Wood", "bevel", "Boat", (0.003, 1)), (s * x - 0.012, roof_y(x, z) - 0.01, z - 0.022),
                (s * x + 0.012, roof_y(x, z) + 0.06, z + 0.022))
    # dorade boxes with bronze cowl vents (mouths forward)
    for s in (-1, 1):
        x, z = s * 0.56, -4.45
        y0 = roof_y(abs(x), z)
        box(wb, (x - 0.13, y0 - 0.01, z - 0.18), (x + 0.13, y0 + 0.13, z + 0.18))
        base = Vector((x, y0 + 0.13, z + 0.06))
        lathe(P("Brass", "angle"), [(0, 0), (0.055, 0), (0.055, 0.008), (0.040, 0.014), (0.036, 0.020),
                                     (0.036, 0.16), (0, 0.16)], 12, origin=base)
        arc = [base + Vector((0, 0.16 + 0.07 * math.sin(a), -0.07 * (1 - math.cos(a)))) for a in
               (math.pi / 2 * k / 8 for k in range(9))]
        tube(P("Brass", "smooth"), arc, 0.036, 12, caps=False)
        mouth = arc[-1]
        lathe(P("Brass", "angle"), [(0.0362, 0.0), (0.045, 0.03), (0.062, 0.055), (0.068, 0.062),
                                     (0.064, 0.064), (0.058, 0.058), (0.040, 0.034), (0.030, 0.0)], 18,
              origin=mouth, axis=(0, 0, -1))
        lathe(P("Enamel"), [(0.040, 0.034), (0, 0.030)], 12, origin=mouth, axis=(0, 0, -1))


# ----------------------------------------------------------------------------------------------- mast, boom, gallows, rigging
def build_rig():
    wood_a = P("Wood", "angle")
    wb = P("Wood", "bevel", "Boat", (0.006, 2))
    bd = P("BrassDark", "angle")
    bdb = P("BrassDark", "bevel", "Boat", (0.002, 1))
    rope = P("Rope")
    wire = P("Steel", "wire")
    steel = P("Steel", "angle")
    y_m = y_c(MAST_Z)
    m = Vector((0, 0, MAST_Z))
    # varnished spruce mast
    prof = [(0, -0.05), (0.085, -0.05), (0.085, HOUNDS - y_m), (0.080, HOUNDS + 2.0 - y_m),
            (0.068, HOUNDS + 4.5 - y_m), (0.055, MAST_TOP - y_m - 0.15), (0.058, MAST_TOP - y_m), (0, MAST_TOP - y_m)]
    lathe(wood_a, [(r, h + y_m) for (r, h) in prof], 16, origin=m)
    # mast coat and collar
    lathe(P("Canvas", "smooth"), [(0, y_m + 0.01), (0.135, y_m + 0.01), (0.128, y_m + 0.04), (0.105, y_m + 0.11),
                                  (0.090, y_m + 0.19), (0.086, y_m + 0.21), (0, y_m + 0.21)], 16, origin=m)
    lathe(bd, [(0, y_m - 0.005), (0.165, y_m - 0.005), (0.165, y_m + 0.012), (0.150, y_m + 0.02), (0, y_m + 0.02)],
          24, origin=m)
    # masthead fitting and truck
    box(bdb, (-0.07, MAST_TOP - 0.20, MAST_Z - 0.09), (0.07, MAST_TOP - 0.02, MAST_Z + 0.16))
    lathe(wood_a, [(0, MAST_TOP - 0.01), (0.07, MAST_TOP - 0.01), (0.075, MAST_TOP + 0.02), (0.06, MAST_TOP + 0.04),
                   (0, MAST_TOP + 0.045)], 16, origin=m)
    # spreaders
    for s in (-1, 1):
        a = math.atan2(0.06, 0.85)
        R = rot_z(s * a)
        c = Vector((s * 0.50, HOUNDS + 0.03, MAST_Z))
        box(wb, (c.x - 0.42, c.y - 0.022, c.z - 0.035), (c.x + 0.42, c.y + 0.022, c.z + 0.035), R=R, pivot=c)
        box(bdb, (s * 0.075 - 0.03, HOUNDS - 0.06, MAST_Z - 0.05), (s * 0.075 + 0.03, HOUNDS + 0.08, MAST_Z + 0.05))
    lathe(bd, [(0, HOUNDS - 0.08), (0.092, HOUNDS - 0.08), (0.092, HOUNDS + 0.10), (0, HOUNDS + 0.10)], 16, origin=m)
    # gooseneck band and boom
    lathe(bd, [(0, GOOSE_Y - 0.05), (0.093, GOOSE_Y - 0.05), (0.093, GOOSE_Y + 0.05), (0, GOOSE_Y + 0.05)], 16,
          origin=m)
    boom0 = Vector((0, GOOSE_Y, MAST_Z + 0.13))
    boom_y_g = 1.565 + 0.053           # boom axis at the gallows (resting in the saddle)
    slope = (boom_y_g - GOOSE_Y) / (GALLOWS_Z - boom0.z)
    boom1 = Vector((0, GOOSE_Y + slope * (BOOM_END_Z - boom0.z), BOOM_END_Z))
    axis = (boom1 - boom0).normalized()
    Lb = (boom1 - boom0).length
    lathe(wood_a, [(0, 0), (0.050, 0), (0.060, 0.08), (0.062, 0.6), (0.060, Lb * 0.6), (0.052, Lb - 0.04),
                   (0.048, Lb), (0, Lb)], 16, origin=boom0, axis=axis)
    box(bdb, (-0.035, GOOSE_Y - 0.03, MAST_Z + 0.07), (0.035, GOOSE_Y + 0.03, MAST_Z + 0.15))
    for t, r in ((0.02, 0.064), (Lb - 0.06, 0.054)):
        lathe(bd, [(0, -0.03), (r, -0.03), (r, 0.03), (0, 0.03)], 16, origin=boom0 + axis * t, axis=axis)

    def boom_at(z):
        return boom0 + axis * ((z - boom0.z) / axis.z)
    # gallows: two legs standing on the coamings and a crowned crossbar with a saddle for the boom
    gz = GALLOWS_Z
    for s in (-1, 1):
        cx = coaming_x(gz)
        foot = Vector((s * cx, y_deck(cx, gz) + coaming_h(gz), gz))
        topp = Vector((s * (cx - 0.03), 1.47, gz))
        c = (foot + topp) / 2
        ang = math.atan2(topp.x - foot.x, topp.y - foot.y)
        R = rot_z(-ang)
        h = (topp - foot).length
        box(wb, (c.x - 0.035, c.y - h / 2 - 0.01, c.z - 0.045), (c.x + 0.035, c.y + h / 2, c.z + 0.045), R=R, pivot=c)
        box(bdb, (foot.x - 0.042, foot.y - 0.055, gz - 0.049), (foot.x + 0.042, foot.y + 0.10, gz + 0.049))
    bar = []
    for k in range(25):
        x = -1.10 + 2.2 * k / 24
        bar.append(Vector((x, 1.513 - 0.045 * (x / 1.1) ** 2, gz)))
    sweep(P("Wood", "smooth"), bar, rrect(0.085, 0.10, 0.018, 3))
    for s in (-1, 1):
        box(wb, (s * 0.078 - 0.024, 1.55, gz - 0.042), (s * 0.078 + 0.024, 1.60, gz + 0.042))
    # sail cover over the furled main, with ties
    canvas = P("Canvas", "smooth")
    zs = [lerp(MAST_Z + 0.22, GALLOWS_Z - 0.10, i / 32) for i in range(33)]
    ties = [lerp(MAST_Z + 0.55, GALLOWS_Z - 0.35, k / 4) for k in range(5)]
    base = [(0, -1.0), (0.55, -0.92), (0.88, -0.62), (1.0, -0.12), (0.97, 0.45), (0.82, 1.15), (0.6, 1.85),
            (0.36, 2.45), (0.15, 2.82), (0.0, 2.92)]
    prof = base + [(-u, v) for (u, v) in reversed(base[1:-1])]
    path = [boom_at(z) for z in zs]

    def sc(i):
        z = zs[i]
        t = (z - zs[0]) / (zs[-1] - zs[0])
        pinch = max([0.0] + [1 - abs(z - tz) / 0.07 for tz in ties])
        end = min(1.0, (z - zs[0]) / 0.10, (zs[-1] - z) / 0.10)
        end = 0.55 + 0.45 * math.sqrt(max(0.0, end))
        k = (1 - 0.07 * pinch) * end
        return (lerp(0.125, 0.082, t) * k, lerp(0.115, 0.058, t) * k)
    sweep(canvas, path, prof, scale=sc)
    for tz in ties:
        i = min(range(len(zs)), key=lambda j: abs(zs[j] - tz))
        su, sv = sc(i)
        c = boom_at(tz)
        loop = [c + Vector((u * su * 1.035, v * sv * 1.03 if v > 0 else v * sv * 1.05, 0)) for (u, v) in prof]
        sweep(rope, loop[::-1], circle(0.0055, 4), closed=True)
    # mainsheet: blocks at the boom end and on a bronze horse, three parts and a tail
    hz = BOOM_END_Z - 0.06
    bb = boom_at(hz) - Vector((0, 0.11, 0))
    lathe(bd, [(0, -0.045), (0.018, -0.04), (0.028, -0.015), (0.03, 0.0), (0.028, 0.015), (0.018, 0.04),
               (0, 0.045)], 12, origin=bb, axis=(1, 0, 0))
    tube(steel, [boom_at(hz) - Vector((0, 0.05, 0)), bb + Vector((0, 0.03, 0))], 0.006, 6)
    horse_y = 0.11
    tube(bd, [Vector((-0.58, -0.01, hz)), Vector((-0.55, horse_y * 0.7, hz)), Vector((-0.50, horse_y, hz)),
              Vector((0.50, horse_y, hz)), Vector((0.55, horse_y * 0.7, hz)), Vector((0.58, -0.01, hz))], 0.012, 10)
    for s in (-1, 1):
        box(bdb, (s * 0.575 - 0.045, -0.002, hz - 0.04), (s * 0.575 + 0.045, 0.012, hz + 0.04))
    lb = Vector((0.0, horse_y + 0.075, hz))
    lathe(bd, [(0, -0.045), (0.018, -0.04), (0.028, -0.015), (0.03, 0.0), (0.028, 0.015), (0.018, 0.04),
               (0, 0.045)], 12, origin=lb, axis=(1, 0, 0))
    tube(steel, [lb - Vector((0, 0.04, 0)), Vector((0, horse_y, hz))], 0.0065, 6)
    for dx in (-0.012, 0.0, 0.012):
        tube(rope, [lb + Vector((dx, 0.03, 0.004 * dx / 0.012)), bb - Vector((-dx, 0.03, 0))], 0.0062, 6)
    tail = [lb + Vector((0.02, -0.01, 0.03)), Vector((0.10, 0.04, hz + 0.12)), Vector((0.22, 0.0075, hz + 0.22))]
    tube(rope, tail, 0.0062, 6)
    coil_flaked(rope, (0.34, 0, hz + 0.26), angle=0.4, loops=3)
    # topping lift (masthead to boom end), forestay
    tube(rope, sag_line((0, MAST_TOP - 0.10, MAST_Z + 0.16), boom_at(BOOM_END_Z + 0.03) + Vector((0, 0.05, 0)),
                        0.10, 30), 0.005, 5)
    stem_y = y_c(Z_STEM + 0.25) + BULW_H + CAP_T
    tube(wire, [Vector((0, stem_y + 0.10, Z_STEM + 0.18)), Vector((0, MAST_TOP - 0.15, MAST_Z - 0.08))], 0.005, 6)
    box(bdb, (-0.035, stem_y - 0.03, Z_STEM + 0.12), (0.035, stem_y + 0.12, Z_STEM + 0.40))
    # shrouds: deck chainplates, bronze rigging screws, wire to spreader tips, hounds and masthead
    for s in (-1, 1):
        for zc, up in ((MAST_Z, "upper"), (MAST_Z + 0.45, "lower"), (MAST_Z - 0.45, "lower")):
            x = B(zc) - 0.10
            yd = y_deck(x, zc)
            base = Vector((s * x, yd, zc))
            if up == "upper":
                tip = Vector((s * 0.90, HOUNDS + 0.06, MAST_Z))
                head = Vector((s * 0.05, MAST_TOP - 0.25, MAST_Z))
            else:
                tip = Vector((s * 0.09, HOUNDS - 0.03, MAST_Z + (0.03 if zc > MAST_Z else -0.03)))
                head = None
            d = (tip - base).normalized()
            box(bdb, (base.x - 0.02, yd - 0.002, zc - 0.045), (base.x + 0.02, yd + 0.008, zc + 0.045))
            tang = base + Vector((0, 0.008, 0))
            box(bdb, (tang.x - 0.004, tang.y, zc - 0.018), (tang.x + 0.004, tang.y + 0.07, zc + 0.018))
            sb = tang + d * 0.06
            lathe(steel, [(0, 0), (0.006, 0), (0.006, 0.07), (0, 0.07)], 6, origin=sb, axis=d)
            lathe(bd, [(0, 0.05), (0.008, 0.05), (0.012, 0.07), (0.012, 0.19), (0.008, 0.21), (0, 0.21)], 8,
                  origin=sb, axis=d)
            lathe(steel, [(0, 0.20), (0.006, 0.20), (0.006, 0.27), (0, 0.27)], 6, origin=sb, axis=d)
            w0 = sb + d * 0.26
            tube(wire, [w0, tip], 0.004, 6)
            if head is not None:
                tube(wire, [tip, head], 0.004, 6)
                lathe(bd, [(0, -0.03), (0.012, -0.03), (0.012, 0.03), (0, 0.03)], 8, origin=tip, axis=(s, 0, 0))
        # running backstay, stowed forward against the aft lower shroud
        aft_lower = Vector((s * (B(MAST_Z + 0.45) - 0.10), 0, MAST_Z + 0.45))
        tip = Vector((s * 0.09, HOUNDS - 0.03, MAST_Z + 0.03))
        y = 1.55
        t = (y - aft_lower.y) / (tip.y - aft_lower.y)
        on_shroud = aft_lower.lerp(tip, t) + Vector((0, 0, 0.035))
        tube(wire, [Vector((s * 0.07, HOUNDS + 4.4, MAST_Z + 0.06)), on_shroud], 0.004, 6)
        lathe(bd, [(0, -0.04), (0.016, -0.035), (0.022, 0.0), (0.016, 0.035), (0, 0.04)], 10,
              origin=on_shroud - Vector((0, 0.045, 0)))
        tube(rope, [on_shroud - Vector((0, 0.08, 0)), aft_lower + Vector((0, 0.10, 0.02))], 0.006, 6)
        for k in range(3):
            yk = on_shroud.y - 0.012 * k - 0.01
            c = aft_lower.lerp(tip, (yk - aft_lower.y) / (tip.y - aft_lower.y)) + Vector((0, 0, 0.018))
            loop = [c + Vector((0.016 * math.cos(a), 0.003 * math.sin(a), 0.022 * math.sin(a)))
                    for a in (2 * math.pi * i / 8 for i in range(8))]
            sweep(rope, loop, circle(0.003, 4), closed=True)
    # halyards down the mast to cleats, coils hanging
    for s, face in ((1, 1), (-1, -1)):
        ang = math.radians(35) * s
        radial = Vector((math.sin(ang), 0, face * math.cos(ang)))
        cy = 1.18
        cpos = m + radial * 0.085 + Vector((0, cy, 0))
        cleat(bd, cpos, (0, 1, 0), up=radial, L=0.15, H=0.035)
        top = m + radial * 0.105 + Vector((0, MAST_TOP - 0.25, 0))
        tube(rope, [top, cpos + radial * 0.025 + Vector((0, 0.09, 0))], 0.0055, 5)
        coil_hanging(rope, cpos + radial * 0.04 + Vector((0, 0.02, 0)), radial, loops=3, w=0.09, h=0.21, r=0.0055)


# ----------------------------------------------------------------------------------------------- coamings, lifelines
COAM_T, COAM_H = 0.030, 0.27


def coaming_x(z):
    """Centreline of the cockpit coaming board: tucks into the trunk's aft corners, bows slightly inboard aft."""
    return 1.005 - 0.05 * smoothstep(-0.5, 1.6, z)


def coaming_h(z):
    """Height above the deck: full alongside the cockpit, swept down into the deck aft of the table."""
    return 0.012 + (COAM_H - 0.012) * (1.0 - smoothstep(0.45, 1.55, z))


def build_coamings():
    wood = P("Wood", "angle")
    zs = [lerp(TA - 0.06, 1.58, i / 26) for i in range(27)]
    r = 0.011
    prof = [(-COAM_T / 2, -0.02), (COAM_T / 2, -0.02)]
    prof += [(COAM_T / 2 - r + r * math.cos(a), 1.0 - r + r * math.sin(a)) for a in (0.0, math.pi / 4, math.pi / 2)]
    prof += [(-COAM_T / 2 + r + r * math.cos(a), 1.0 - r + r * math.sin(a)) for a in
             (math.pi / 2, 3 * math.pi / 4, math.pi)]
    for s in (-1, 1):
        path = [Vector((s * coaming_x(z), y_deck(coaming_x(z), z), z)) for z in zs]
        # profile v = 1 is the top; scale v by the local height (the radius squashes only at the low tail)
        hs = [coaming_h(z) for z in zs]
        sweep(wood, path, [(u, v) for (u, v) in prof], scale=lambda i: (1.0, hs[i]))
    # bronze cockpit drains, one each side at the forward end
    for s in (-1, 1):
        lathe(P("BrassDark", "angle"), [(0, 0.0), (0.028, 0.0), (0.028, 0.003), (0.0, 0.003)], 12,
              origin=(s * 0.80, -0.0025, -1.55))


def build_lifelines(STAN):
    """Bronze stanchions on the cap rail forward of the taffrail, two wire lifelines each side and a bow pulpit."""
    steel = P("Steel", "angle")
    wire = P("Steel", "wire")
    cap_top = BULW_H + CAP_T
    aft = min((p for p in STAN if p.x > 0), key=lambda p: p.z)        # taffrail's forward stanchion, starboard
    for s in (-1, 1):
        posts = []
        for z in (-3.30, -4.45, -6.75, -7.75):
            x = hw(BULW_MID_BOUND, z)
            yb = y_deck(x, z) + cap_top
            lathe(steel, [(0, 0), (0.024, 0), (0.024, 0.006), (0.014, 0.012), (0.0125, 0.03), (0.0125, RAIL_H - cap_top),
                          (0.0, RAIL_H - cap_top + 0.008)], 10, origin=(s * x, yb - 0.003, z))
            posts.append((Vector((s * x, y_deck(x, z), z))))
        pulpit_z = -8.05
        xp = hw(BULW_MID_BOUND, pulpit_z)
        posts.append(Vector((s * xp, y_deck(xp, pulpit_z), pulpit_z)))
        a = Vector((s * aft.x, y_deck(aft.x, aft.z), aft.z))
        for hgt in (RAIL_H - 0.035, 0.38):
            pts = [a + Vector((0, hgt, 0))] + [p + Vector((0, hgt, 0)) for p in posts]
            for p0, p1 in zip(pts, pts[1:]):
                tube(wire, sag_line(p0, p1, 0.006, 4), 0.0035, 4)
    # bow pulpit: a hoop round the stem on four legs
    yb = lambda x, z: y_deck(x, z) + cap_top
    hoop = []
    for k in range(17):
        a = math.pi * k / 16
        x = 0.62 * math.cos(a)
        z = -8.05 - 0.62 * math.sin(a) * 1.05
        xs = min(abs(x), hw(BULW_MID_BOUND, z) if z > Z_STEM else 0.0)
        hoop.append(Vector((math.copysign(xs, x), yb(abs(xs), z) + RAIL_H - cap_top + 0.04, z)))
    tube(steel, hoop, 0.0125, 8)
    for p in (hoop[0], hoop[-1], hoop[5], hoop[11]):
        tube(steel, [Vector((p.x, yb(abs(p.x), p.z) - 0.01, p.z)), p], 0.0125, 8)


# ----------------------------------------------------------------------------------------------- deck gear
def build_gear(STAN):
    bd = P("BrassDark", "angle")
    bdb = P("BrassDark", "bevel", "Boat", (0.0015, 1))
    brass = P("Brass", "angle")
    rope = P("Rope")
    wb = P("Wood", "bevel", "Boat", (0.004, 2))
    # sheet winches on teak pads at the trunk's aft corners, sheets coiled on the deck
    for s in (-1, 1):
        x, z = s * 1.28, -1.25
        yd = y_deck(x, z)
        box(wb, (x - 0.10, yd - 0.01, z - 0.10), (x + 0.10, yd + 0.03, z + 0.10))
        o = Vector((x, yd + 0.03, z))
        lathe(brass, [(0, 0), (0.072, 0), (0.072, 0.010), (0.066, 0.014), (0.060, 0.022), (0.050, 0.030),
                      (0.047, 0.034), (0.044, 0.075), (0.043, 0.100), (0.050, 0.104), (0.054, 0.112),
                      (0.052, 0.120), (0.040, 0.126), (0.022, 0.128), (0.020, 0.124), (0.010, 0.118),
                      (0, 0.118)], 20, origin=o)
        helix = []
        for i in range(3 * 14 + 1):
            a = 2 * math.pi * i / 14 * s
            helix.append(o + Vector((0.0515 * math.cos(a), 0.040 + 0.012 * i / 14, 0.0515 * math.sin(a))))
        cpos = Vector((s * 1.33, y_deck(1.33, -0.78), -0.78))
        cleat(bd, cpos, (0, 0, 1), L=0.16, H=0.04)
        helix += [helix[-1] + Vector((0.01 * s, -0.01, 0.06)), cpos + Vector((0.03 * s, 0.035, -0.12)),
                  cpos + Vector((0.02 * s, 0.040, -0.04))]
        tube(rope, helix, 0.0065, 5)
        coil_flaked(rope, (s * 1.16, 0, -0.62), angle=0.3 * s)
    # mooring cleats at the quarters with Flemish coils, tiller lashed to them
    for s in (-1, 1):
        cx, cz = s * 0.92, 2.04
        cpos = Vector((cx, y_deck(cx, cz), cz))
        cleat(bd, cpos, (0.35 * s, 0, 1), L=0.20, H=0.045)
        end = flemish(rope, (s * 0.76, 0, 1.56), phase=0.0 if s > 0 else math.pi)
        tube(rope, [end, end + Vector((0.03 * s, 0.002, 0.10)), cpos + Vector((-0.02 * s, 0.035, -0.08)),
                    cpos + Vector((0.0, 0.046, 0.0))], 0.0075, 6)
    # rudder head and lashed tiller
    rz = 2.22
    ry = y_c(rz)
    lathe(bd, [(0, ry - 0.005), (0.10, ry - 0.005), (0.10, ry + 0.008), (0.065, ry + 0.015), (0.062, ry + 0.11),
               (0.05, ry + 0.12), (0, ry + 0.12)], 20, origin=(0, 0, rz))
    tpath = [Vector(p) for p in ((0, ry + 0.085, rz + 0.07), (0, ry + 0.09, rz - 0.06), (0, 0.16, 1.95),
                                 (0, 0.27, 1.62), (0, 0.36, 1.32), (0, 0.405, 1.14))]
    tpath = bezier(tpath[0], tpath[2], tpath[3], tpath[5], 24)
    n = len(tpath)
    sweep(P("Wood", "smooth"), tpath, rrect(0.05, 0.072, 0.016, 3),
          scale=lambda i: (lerp(1.0, 0.70, i / (n - 1)), lerp(1.0, 0.62, i / (n - 1))))
    knob = tpath[-1]
    lathe(P("Wood", "smooth"), [(0, -0.01), (0.022, -0.004), (0.026, 0.012), (0.022, 0.028), (0, 0.034)], 14,
          origin=knob, axis=(tpath[-1] - tpath[-2]).normalized())
    for s in (-1, 1):
        a = tpath[10] + Vector((s * 0.02, 0.0, 0))
        b = Vector((s * 0.92, y_deck(0.92, 2.04) + 0.045, 2.04 - 0.02))
        tube(rope, sag_line(a, b, 0.03, 10), 0.006, 6)
    for k in range(4):
        c = tpath[10] + Vector((0, 0, 0.012 * (k - 1.5)))
        loop = [c + Vector((0.030 * math.cos(q), 0.040 * math.sin(q), 0)) for q in
                (2 * math.pi * i / 10 for i in range(10))]
        sweep(rope, loop, circle(0.0045, 5), closed=True)
    # stern light on the taffrail and ensign staff socket
    sx, sz = 0.0, max(p.z for p in STAN)
    ys = y_deck(0, Z_TR_C) + RAIL_H
    lathe(brass, [(0, ys - 0.006), (0.034, ys - 0.006), (0.034, ys + 0.008), (0.028, ys + 0.016), (0, ys + 0.016)],
          16, origin=(sx, 0, sz))
    lathe(P("Glass"), [(0, ys + 0.014), (0.027, ys + 0.014), (0.029, ys + 0.045), (0.027, ys + 0.076),
                       (0, ys + 0.076)], 16, origin=(sx, 0, sz))
    lathe(P("Silver"), [(0, ys + 0.016), (0.012, ys + 0.016), (0.013, ys + 0.07), (0, ys + 0.07)], 10,
          origin=(sx, 0, sz))
    lathe(brass, [(0, ys + 0.072), (0.035, ys + 0.072), (0.036, ys + 0.080), (0.024, ys + 0.098),
                  (0.012, ys + 0.108), (0.013, ys + 0.118), (0, ys + 0.122)], 16, origin=(sx, 0, sz))
    for k in range(4):
        a = 2 * math.pi * k / 4 + math.pi / 4
        p = Vector((sx + 0.029 * math.cos(a), 0, sz + 0.029 * math.sin(a)))
        tube(brass, [p + Vector((0, ys + 0.014, 0)), p + Vector((0, ys + 0.076, 0))], 0.0028, 6)
    def between_stanchions(x_near, z_min):
        a = min((p for p in STAN if p.z > z_min), key=lambda p: abs(p.x - x_near))
        b = min((p for p in STAN if p is not a), key=lambda p: (p - a).length)
        m = (a + b) / 2
        return m.x, m.z
    ex, ez = between_stanchions(-0.42, 2.4)
    ey = y_deck(ex, ez) + BULW_H + CAP_T
    lathe(bd, [(0, -0.004), (0.026, -0.004), (0.026, 0.004), (0.016, 0.01), (0.016, 0.10), (0.019, 0.105),
               (0.019, 0.11), (0, 0.11)], 14, origin=(ex, ey, ez), axis=(0, 1, 0.35))
    # fairleads on the cap rail at the quarters
    for s in (-1, 1):
        near = min(STAN, key=lambda p: abs(p.z - 2.25) + (0 if p.x * s > 0 else 9))
        nxt = min((p for p in STAN if p is not near and p.x * s > 0 and p.z > near.z), key=lambda p: p.z)
        mid = (near + nxt) / 2
        x, z = abs(mid.x), mid.z
        y = y_deck(x, z) + BULW_H + CAP_T
        t = (nxt - near).normalized()
        for dz in (-0.045, 0.045):
            cleat_l = Vector((s * x, y, z)) + t * dz
            lathe(bd, [(0, 0), (0.022, 0), (0.020, 0.02), (0.012, 0.038), (0, 0.040)], 10, origin=cleat_l)
    # lifebuoy hung inboard of the taffrail on the player's left quarter
    lz = 1.02
    lx = -(hw(BULW_MID_BOUND, lz) - 0.115)
    n = Vector((1, 0, dB(lz))).normalized()
    ly = y_deck(lx, lz) + 0.335
    ring = [(0.235 + 0.05 * math.cos(a), 0.05 * math.sin(a)) for a in (2 * math.pi * k / 12 for k in range(12))]
    lathe(P("Paint"), ring, 30, origin=(lx, ly, lz), axis=n, closed=True)
    side = Vector((0, 1, 0)).cross(n).normalized()
    grab = []
    for k in range(32):
        a = 2 * math.pi * k / 32
        rr = 0.292 + 0.018 * abs(math.sin(2 * a))
        grab.append(Vector((lx, ly, lz)) + side * (rr * math.cos(a)) + Vector((0, rr * math.sin(a), 0)) + n * 0.0)
    sweep(rope, grab, circle(0.006, 5), closed=True)
    for k in range(4):
        a = 2 * math.pi * k / 4 + math.pi / 4
        c = Vector((lx, ly, lz)) + side * (0.285 * math.cos(a)) + Vector((0, 0.285 * math.sin(a), 0))
        lathe(P("Canvas", "smooth"), [(0.054, -0.016), (0.056, 0.0), (0.054, 0.016)], 12, origin=c,
              axis=(-side * math.sin(a) + Vector((0, math.cos(a), 0))), closed=True)
    for dz in (-0.12, 0.12):
        p = Vector((lx, ly, lz)) + side * dz
        top = Vector((p.x - 0.06, y_deck(lx, lz) + RAIL_H - 0.02, p.z))
        tube(bd, [top + Vector((-0.02, 0.0, 0)), top + Vector((0.03, 0.0, 0)),
                  Vector((p.x + 0.055, ly + 0.27, p.z))], 0.004, 6)
    # forehatch on the foredeck
    fz = -6.9
    fy = y_c(fz)
    box(wb, (-0.36, fy - 0.02, fz - 0.36), (0.36, fy + 0.10, fz + 0.36))
    box(P("Wood", "bevel", "Boat", (0.01, 2)), (-0.39, fy + 0.10, fz - 0.39), (0.39, fy + 0.15, fz + 0.39))


# ----------------------------------------------------------------------------------------------- checks
def horizon_check():
    pts = []
    for (group, mat, kind, bev), pt in PARTS.items():
        if kind != "wire":
            pts.extend(pt.v)
    pts.extend(LAMP["lens"].v)
    report, fail = [], False
    for h in (1.2, 1.6, 1.9):
        best = {}
        for p in pts:
            d = math.hypot(p.x, p.z)
            if d < 0.05:
                continue
            az = math.degrees(math.atan2(p.x, p.z))
            if abs(az) > 137.5:
                continue
            k = int(round(az / 5.0))
            el = math.degrees(math.atan2(p.y - h, d))
            if k not in best or el > best[k][0]:
                best[k] = (el, p)
        k_w = max(best, key=lambda k: best[k][0])
        el, p = best[k_w]
        report.append((h, el, k_w * 5, p))
        if h == 1.6 and el > -1.0:
            fail = True
    maxy = max((p for p in pts if abs(math.degrees(math.atan2(p.x, p.z))) <= 135.0 and math.hypot(p.x, p.z) > 0.05),
               key=lambda p: p.y)
    for h, el, az, p in report:
        print(f"[boat] horizon eye {h:.1f} m: worst elevation {el:+.2f} deg at azimuth {az:+d} "
              f"(point {p.x:+.3f}, {p.y:+.3f}, {p.z:+.3f})")
    print(f"[boat] highest solid point within +-135 deg: y = {maxy.y:.3f} at ({maxy.x:+.3f}, {maxy.z:+.3f})")
    if fail or maxy.y > HORIZON_LIMIT_Y:
        raise SystemExit("[boat] FAIL horizon check")
    # the floor round the player must be exactly y = 0
    for (group, mat, kind, bev), pt in PARTS.items():
        if mat in ("Teak", "Wood") and group == "Boat":
            for p in pt.v:
                if math.hypot(p.x, p.z) < 0.6 and p.y < 0.01 and abs(p.y) > 1e-9:
                    raise SystemExit(f"[boat] FAIL floor not flat at {tuple(p)}")


# ----------------------------------------------------------------------------------------------- assembly
def make_objects(root, table):
    made = {}
    for (group, mat, kind, bev), pt in PARTS.items():
        if not pt.f:
            continue
        me = bpy.data.meshes.new(f"{group}_{mat}_{kind}")
        me.from_pydata([lf.U(*p) for p in pt.v], [], [tuple(reversed(f)) for f in pt.f])
        me.validate()
        ob = bpy.data.objects.new(me.name, me)
        bpy.context.scene.collection.objects.link(ob)
        lf.assign(ob, mat)
        if kind == "flat":
            me.shade_flat()
        else:
            me.shade_smooth()
        if kind == "angle":
            me.set_sharp_from_angle(angle=math.radians(50))
        if kind == "bevel":
            m = ob.modifiers.new("Bevel", "BEVEL")
            m.width, m.segments = bev
            m.limit_method = "ANGLE"
            m.angle_limit = math.radians(30)
            m.harden_normals = True
            m.use_clamp_overlap = True
        t = ob.modifiers.new("Tri", "TRIANGULATE")
        t.min_vertices = 5
        if hasattr(t, "keep_custom_normals"):
            t.keep_custom_normals = True
        made.setdefault((group, mat), []).append(ob)
    lf.apply_modifiers([o for obs in made.values() for o in obs])
    if "--parts" in ARGS:
        for obs in made.values():
            for o in obs:
                o.data.calc_loop_triangles()
                print(f"[boat] part {o.name:32s} {len(o.data.loop_triangles):6d}")
    out = []
    for (group, mat), obs in sorted(made.items()):
        bpy.ops.object.select_all(action="DESELECT")
        for o in obs:
            o.select_set(True)
        bpy.context.view_layer.objects.active = obs[0]
        if len(obs) > 1:
            bpy.ops.object.join()
        o = bpy.context.view_layer.objects.active
        o.name = o.data.name = f"{group}_{mat}"
        o.parent = table if group == "Table" else root
        out.append(o)
    me = bpy.data.meshes.new("LampLens")
    me.from_pydata([lf.U(*p) for p in LAMP["lens"].v], [], [tuple(reversed(f)) for f in LAMP["lens"].f])
    me.validate()
    me.shade_smooth()
    lens = bpy.data.objects.new("LampLens", me)
    bpy.context.scene.collection.objects.link(lens)
    lf.assign(lens, "LampRed")
    lens.parent = table
    out.append(lens)
    return out


def preview_materials():
    """Magenta back faces in the previews: anything magenta would be see-through in Unity."""
    for mat in list(bpy.data.materials):
        nt = mat.node_tree
        if mat.name in ("Glass", "GlassShade") or nt is None:
            continue
        outn = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
        bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is None:
            continue
        geo = nt.nodes.new("ShaderNodeNewGeometry")
        em = nt.nodes.new("ShaderNodeEmission")
        em.inputs["Color"].default_value = (1, 0, 1, 1)
        em.inputs["Strength"].default_value = 3.0
        mix = nt.nodes.new("ShaderNodeMixShader")
        nt.links.new(geo.outputs["Backfacing"], mix.inputs["Fac"])
        nt.links.new(bsdf.outputs["BSDF"], mix.inputs[1])
        nt.links.new(em.outputs["Emission"], mix.inputs[2])
        nt.links.new(mix.outputs["Shader"], outn.inputs["Surface"])


def preview_ao(meshes, shots, res, samples):
    """Renders the baked vertex AO alone (white = open), to judge the bake."""
    mat = bpy.data.materials.new("AOView")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    attr = nt.nodes.new("ShaderNodeVertexColor")
    attr.layer_name = "Col"
    em = nt.nodes.new("ShaderNodeEmission")
    outn = nt.nodes.new("ShaderNodeOutputMaterial")
    nt.links.new(attr.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs["Emission"], outn.inputs["Surface"])
    saved = {o.name: o.data.materials[0] for o in meshes}
    for o in meshes:
        o.data.materials[0] = mat
    lf.preview("boat-ao", shots, resolution=res, samples=samples)
    for o in meshes:
        o.data.materials[0] = saved[o.name]


def main():
    lf.reset_scene()
    root = lf.new_empty("Boat")
    table = lf.new_empty("Table", root)
    build_deck()
    build_coamings()
    build_hull()
    stan = build_rails()
    build_lifelines(stan)
    build_table()
    build_trunk()
    build_rig()
    build_gear(stan)
    horizon_check()
    meshes = make_objects(root, table)
    light = lf.new_empty("LampLight", table, lf.U(*LAMP["light"]))
    for name, p in (("TableTopCentre", (0, TOP_Y, 0.60)), ("SextantCradlePos", (0.40, TOP_Y, 0.46)),
                    ("ChronometerPos", (0.44, TOP_Y, 0.70))):
        lf.new_empty(name, table, lf.U(*p))
    del light
    total = 0
    for o in meshes:
        o.data.calc_loop_triangles()
        n = len(o.data.loop_triangles)
        total += n
        print(f"[boat] {o.name:16s} {n:6d} triangles")
    print(f"[boat] total {total} triangles (budget 60000)")
    a, c, lc = LAMP["aim"], LAMP["light"], LAMP["lens_centre"]
    print(f"[boat] LampLight ({c.x:.3f}, {c.y:.3f}, {c.z:.3f}) aim ({a.x:.3f}, {a.y:.3f}, {a.z:.3f}) "
          f"lens centre ({lc.x:.3f}, {lc.y:.3f}, {lc.z:.3f})")
    if total > 60000:
        raise SystemExit("[boat] FAIL over the triangle budget")
    lf.bake_ao(meshes, samples=64, distance=0.8)
    for o in meshes:
        vals = [c.color[0] for c in o.data.color_attributes["Col"].data]
        vals.sort()
        print(f"[boat] AO {o.name:16s} min {vals[0]:.2f}  p10 {vals[len(vals) // 10]:.2f}  "
              f"median {vals[len(vals) // 2]:.2f}")
    lf.export("Boat", root)
    if "--no-preview" in ARGS:
        return
    quick = "--quick" in ARGS
    res, spp = ((800, 600), 16) if quick else ((1600, 1200), 32)
    eye = (0, 1.6, 0)
    shots = [
        ("eye-stern", eye, (0, 0.75, 2.6), 16),
        ("eye-left", eye, (-3.0, 1.1, 0.4), 16),
        ("eye-right", eye, (3.0, 1.1, 0.4), 16),
        ("eye-back", eye, (0, 1.9, -4.0), 16),
        ("eye-down", eye, (0, 0.0, 0.18), 16),
        ("table", eye, (0, 0.92, 0.6), 30),
        ("lean-rail", (1.15, 1.45, 0.9), (2.2, -1.2, 1.6), 18),
        ("out-astern", (5.5, 6.0, 9.0), (0, 0.2, -1.5), 26),
        ("out-side", (13.0, 3.0, -2.5), (0, 0.5, -2.8), 30),
    ]
    want = [a for a in ARGS if not a.startswith("--")]
    if want:
        shots = [s for s in shots if s[0] in want or s[0].replace("ao-", "") in want]
    preview_ao(meshes, [s for s in shots if s[0] in ("eye-stern", "eye-down")], res, spp)
    preview_materials()
    lf.preview("boat", shots, resolution=res, samples=spp)


main()
