"""Sextant: the marine sextant held by the player (deterministic Blender batch script).

Run: tools/art/build.sh sextant                      (writes Models/Sextant.fbx and previews)
     blender --background --factory-startup --python tools/art/sextant.py -- --reading 60
                                                      (previews with the arm posed; no export)

Interface with Landfall.Play.SextantDevice (node names and the constants it mirrors):
  Sextant            root. Telescope axis = +Z through the origin (EyePoint); frame "up" (toward the index mirror)
                     = +Y; the scale side faces -X; handle and legs on +X.
  ArmPivot           at the arc centre (X_LIMB, P_Y, P_Z); turn about local +X by -reading/2 degrees.
  Arm/DrumPivot      local +Z = drum axis (tangent to the arc), +Y toward the pivot; Drum turns about +Z,
                     -360 degrees per degree of reading. The vernier rim spans +-VERN_SPAN about local -X.
  Arm/MagnifierPivot/Magnifier/LensCentre   centre of the magnifier glass (radius LENS_GLASS), axis local X.
  IndexShadePivot0..3   working pose = +90 degrees about local X (built at rest, IDX_SHADE_REST).
  HorizonShadePivot0..2 working pose = -120 degrees about local X (HOR_SHADE_REST).
  IndexMirrorCentre, HorizonMirrorCentre, Grip, EyePoint, ArcCentre, Cradle (rest contact frame, +Y up).
  Graduations and numerals are not modelled: SextantDevice engraves them at run time (TextMeshPro numerals)
  on the limb (R_LIMB, at x = X_LIMB), the drum band (DRUM_R, S_BAND) and the vernier rim (VERN_R, S_VERN).
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import lf_common as lf  # noqa: E402

D2R = math.radians
TAU = 2.0 * math.pi

# ------------------------------------------------------------------------------------------------ parameters
# Everything is in metres in the Unity frame of the prefab (see lf_common.U). The optical plane is x = 0;
# the frame casting lies in x in [X_L, X_R]; the handle side is +X.
P_Y, P_Z = 0.058, 0.093          # pivot axis (index mirror face centre) in the YZ plane
MIRROR_RUN = 0.100               # z from the pivot to the horizon mirror centre
H_Z = P_Z + MIRROR_RUN           # horizon mirror centre (0, 0, H_Z), on the telescope axis
ALPHA = math.degrees(math.atan2(P_Y, MIRROR_RUN))   # index->horizon ray, degrees below +Z
HALF = ALPHA / 2.0               # both mirror normals are tilted HALF from the Z axis at reading 0
PHI0 = -27.0                     # arm direction at reading 0: degrees from straight down, + toward +Z
READ_MIN, READ_MAX = -5.0, 125.0

X_L, X_R = 0.033, 0.041          # frame casting faces (limb side, handle side)
X_F = 0.5 * (X_L + X_R)
X_WEB = (0.0355, 0.0385)         # recessed web between the flanged ribs
X_LIMB = 0.0327                  # limb strip surface (faces -X)
X_ARM = (0.0280, 0.0322)         # index arm plate

R_BAND0 = 0.128                  # inner edge of the arc band
R_ROOT, R_PITCH, R_TIP = 0.1645, 0.1660, 0.1675   # rack teeth cut in the arc's outer edge
R_LIMB = (0.142, 0.161)          # silvered limb strip
ARC_PHI = (-35.79, 40.0)         # frame arc ends (rear end is where the rear leg edge meets R_ROOT)
RACK_PHI = (-35.0, 39.0)
LIMB_PHI = (-32.0, 38.0)

R_W = 0.1695                     # worm axis (radius from the pivot), x = X_F
R_D = 0.183                      # micrometer drum axis, x = X_F, hangs below the arc
DRUM_R = 0.0130                  # graduated band radius
DRUM_KNURL = (0.0133, 0.0141)    # knurl root / tip radius
S_BAND = (0.0110, 0.0185)        # band along the drum axis (s = tangential offset from the arm centre line)
S_KNURL = (0.0186, 0.0244)
S_VERN = (0.0068, 0.0107)        # vernier rim
VERN_R = 0.0134
VERN_SPAN = 38.0                 # half angle of the vernier face about the read line
S_BAND_C = 0.5 * (S_BAND[0] + S_BAND[1])

Q_I = None                       # index shade hinge (set below)
Q_H = Vector((0.0, -0.046, 0.212))   # horizon shade hinge (x set to X_L)
IDX_SHADE_REST = -90.0           # rest angle of the index shades about +X from their working pose
HOR_SHADE_REST = 120.0

TRI_BUDGET = 45000


# ------------------------------------------------------------------------------------------------ frame math
def rhat(phi):
    """Unit vector (y, z) from the pivot toward arc angle phi (degrees)."""
    return Vector((0.0, -math.cos(D2R(phi)), math.sin(D2R(phi))))


def that(phi):
    """Unit tangent (y, z) toward increasing phi."""
    return Vector((0.0, math.sin(D2R(phi)), math.cos(D2R(phi))))


PIV = Vector((0.0, P_Y, P_Z))
D_IH = Vector((0.0, -math.sin(D2R(ALPHA)), math.cos(D2R(ALPHA))))     # index -> horizon ray
N_PERP = Vector((0.0, math.cos(D2R(ALPHA)), math.sin(D2R(ALPHA))))    # perpendicular, up-forward
N_INDEX = Vector((0.0, -math.sin(D2R(HALF)), math.cos(D2R(HALF))))    # index mirror normal at reading 0
N_HORIZ = -N_INDEX
B_I = PIV + D_IH * 0.045         # index shades sit across the ray here
Q_I = B_I + N_PERP * 0.042
H_C = Vector((0.0, 0.0, H_Z))


def pol(R, phi, x=0.0):
    return Vector((x, P_Y, P_Z)) + rhat(phi) * R


def uv(p):
    """Unity point -> frame plane 2D (u = z, v = y)."""
    return Vector((p.z, p.y))


def uvpol(R, phi):
    return uv(pol(R, phi))


ES = that(PHI0)                  # arm tangential axis at reading 0 (toward increasing reading)
ER = rhat(PHI0)                  # arm radial axis
EX = Vector((1.0, 0.0, 0.0))
EY = Vector((0.0, 1.0, 0.0))
EZ = Vector((0.0, 0.0, 1.0))


def arm_pt(s, R, x):
    return Vector((x, P_Y, P_Z)) + ER * R + ES * s


# ------------------------------------------------------------------------------------------------ 2D helpers
def v2(a, b):
    return Vector((a, b))


def dedupe(pts, eps=2e-6):
    out = []
    for p in pts:
        if not out or (p - out[-1]).length > eps:
            out.append(p)
    while len(out) > 2 and (out[0] - out[-1]).length <= eps:
        out.pop()
    return out


def area(pts):
    return 0.5 * sum(pts[i - 1].x * pts[i].y - pts[i].x * pts[i - 1].y for i in range(len(pts)))


def ccw(pts):
    return pts if area(pts) > 0 else list(reversed(pts))


def fillet(pts, radii, seg=5, clip=0.48):
    """Rounds polygon corners: radii[i] for pts[i] (0 = keep sharp)."""
    n, out = len(pts), []
    for i in range(n):
        p0, p1, p2 = pts[i - 1], pts[i], pts[(i + 1) % n]
        r = radii[i]
        a, b = p0 - p1, p2 - p1
        la, lb = a.length, b.length
        if r <= 0 or la < 1e-9 or lb < 1e-9:
            out.append(p1.copy())
            continue
        a, b = a / la, b / lb
        ang = math.acos(max(-1.0, min(1.0, a.dot(b))))
        if ang > math.pi - 2e-3 or ang < 1e-3:
            out.append(p1.copy())
            continue
        t = min(r / math.tan(ang / 2), clip * la, clip * lb)
        r = t * math.tan(ang / 2)
        ta, tb = p1 + a * t, p1 + b * t
        c = p1 + (a + b).normalized() * (r / math.sin(ang / 2))
        a0 = math.atan2(ta.y - c.y, ta.x - c.x)
        a1 = math.atan2(tb.y - c.y, tb.x - c.x)
        da = (a1 - a0 + math.pi) % TAU - math.pi
        for k in range(seg + 1):
            an = a0 + da * k / seg
            out.append(v2(c.x + r * math.cos(an), c.y + r * math.sin(an)))
    return dedupe(out)


def offset(pts, w):
    """Offsets a CCW polygon outward by w (negative = inward), mitred."""
    n, out = len(pts), []
    for i in range(n):
        p0, p1, p2 = pts[i - 1], pts[i], pts[(i + 1) % n]
        d1, d2 = (p1 - p0).normalized(), (p2 - p1).normalized()
        n1, n2 = v2(d1.y, -d1.x), v2(d2.y, -d2.x)
        m = n1 + n2
        m = n1 if m.length < 1e-9 else m.normalized()
        out.append(p1 + m * (w / max(m.dot(n1), 0.35)))
    return out


PC = v2(P_Z, P_Y)


def LINE(p, d):
    return ("L", Vector(p), Vector(d).normalized())


def CIRC(R):
    return ("C", R)


def intersect(e1, e2, hint):
    if e1[0] == "L" and e2[0] == "L":
        p, d, q, e = e1[1], e1[2], e2[1], e2[2]
        den = d.x * e.y - d.y * e.x
        t = ((q.x - p.x) * e.y - (q.y - p.y) * e.x) / den
        return p + d * t
    line, circ = (e1, e2) if e1[0] == "L" else (e2, e1)
    p, d, R = line[1] - PC, line[2], circ[1]
    b = p.dot(d)
    disc = b * b - (p.dot(p) - R * R)
    disc = math.sqrt(max(disc, 0.0))
    cands = [PC + p + d * (-b + disc), PC + p + d * (-b - disc)]
    return min(cands, key=lambda c: (c - hint).length)


def hole(edges, hints, r_fillet=0.0045, step=0.006):
    n = len(edges)
    verts = [intersect(edges[i - 1], edges[i], hints[i]) for i in range(n)]
    pts, rad = [], []
    for i in range(n):
        pts.append(verts[i])
        rad.append(r_fillet)
        e = edges[i]
        if e[0] == "C":
            a0 = math.atan2(*(verts[i] - PC).yx)
            a1 = math.atan2(*(verts[(i + 1) % n] - PC).yx)
            da = (a1 - a0 + math.pi) % TAU - math.pi
            m = max(2, round(abs(da) * e[1] / step))
            for k in range(1, m):
                an = a0 + da * k / m
                pts.append(PC + v2(math.cos(an), math.sin(an)) * e[1])
                rad.append(0.0)
    return ccw(fillet(pts, rad, seg=5))


# ------------------------------------------------------------------------------------------------ mesh helpers
PARTS = {}


def add(node, me, mat, mirror_normal=None):
    PARTS.setdefault(node, []).append((me, mat, mirror_normal))


def to_mesh(bm, name="part"):
    for v in bm.verts:
        v.co = lf.U(*v.co)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    return me


def bevelled(me, width, seg=2, angle=40.0):
    if width <= 0:
        return me
    ob = bpy.data.objects.new("tmp", me)
    bpy.context.scene.collection.objects.link(ob)
    m = ob.modifiers.new("Bevel", "BEVEL")
    m.width = width
    m.segments = seg
    m.limit_method = "ANGLE"
    m.angle_limit = D2R(angle)
    m.use_clamp_overlap = True
    dg = bpy.context.evaluated_depsgraph_get()
    out = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    bpy.data.objects.remove(ob)
    bpy.data.meshes.remove(me)
    return out


def put(node, bm, mat, bevel=0.0, seg=2, mirror_normal=None):
    add(node, bevelled(to_mesh(bm), bevel, seg), mat, mirror_normal)


def basis(axis, ref=None):
    axis = Vector(axis).normalized()
    if ref is None:
        ref = EX if abs(axis.x) < 0.9 else EY
    e1 = (Vector(ref) - axis * Vector(ref).dot(axis)).normalized()
    return axis, e1, axis.cross(e1)


def bm_lathe(prof, origin, axis, seg=32, ref=None, a0=0.0, a1=TAU, closed=False):
    """Revolves (r, h) points about axis through origin. Open profiles should start and end on the axis
    (r = 0) or get flat caps; closed=True revolves a closed cross-section loop (a ring)."""
    axis, e1, e2 = basis(axis, ref)
    origin = Vector(origin)
    full = abs((a1 - a0) - TAU) < 1e-9
    na = seg if full else seg + 1
    angs = [a0 + (a1 - a0) * k / seg for k in range(na)]
    bm = bmesh.new()
    rings = []
    for r, h in prof:
        c = origin + axis * h
        if r < 1e-9:
            rings.append([bm.verts.new(c)])
        else:
            rings.append([bm.verts.new(c + (e1 * math.cos(a) + e2 * math.sin(a)) * r) for a in angs])

    def rv(ring, j):
        return ring[0] if len(ring) == 1 else ring[j % na]

    m = na if full else na - 1
    pairs = range(len(rings)) if closed else range(len(rings) - 1)
    for i in pairs:
        A, B = rings[i], rings[(i + 1) % len(rings)]
        for j in range(m):
            vs = []
            for v in (rv(A, j), rv(B, j), rv(B, j + 1), rv(A, j + 1)):
                if v not in vs:
                    vs.append(v)
            if len(vs) >= 3:
                bm.faces.new(vs)
    if not closed:
        if full:
            for ring in (rings[0], rings[-1]):
                if len(ring) > 2:
                    bm.faces.new(ring)
        else:
            for j in (0, na - 1):
                vs = []
                for ring in rings:
                    v = rv(ring, j)
                    if v not in vs:
                        vs.append(v)
                if len(vs) >= 3:
                    bm.faces.new(vs)
    return bm


def bm_prism(poly, origin, ea, eb, en, n0, n1):
    bm = bmesh.new()
    origin = Vector(origin)
    bot = [bm.verts.new(origin + ea * p.x + eb * p.y + en * n0) for p in poly]
    top = [bm.verts.new(origin + ea * p.x + eb * p.y + en * n1) for p in poly]
    bm.faces.new(bot)
    bm.faces.new(top)
    n = len(poly)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new([bot[i], bot[j], top[j], top[i]])
    return bm


def bm_box(center, ea, eb, en, a, b, c):
    """Box centred at center with half sizes a, b, c along the (orthonormal) axes ea, eb, en."""
    poly = [v2(-a, -b), v2(a, -b), v2(a, b), v2(-a, b)]
    return bm_prism(poly, center, ea, eb, en, -c, c)


def bm_box_rng(origin, ea, eb, en, ra, rb, rc):
    """Box spanning ranges ra, rb, rc along the axes from origin."""
    poly = [v2(ra[0], rb[0]), v2(ra[1], rb[0]), v2(ra[1], rb[1]), v2(ra[0], rb[1])]
    return bm_prism(poly, origin, ea, eb, en, rc[0], rc[1])


def bm_rect_ring(origin, ea, eb, en, ra, rb, border, rc):
    """A rectangular picture frame: outer rectangle ra x rb, wall width border, thickness rc along en."""
    bm = bmesh.new()
    origin = Vector(origin)
    o = [(ra[0], rb[0]), (ra[1], rb[0]), (ra[1], rb[1]), (ra[0], rb[1])]
    i = [(ra[0] + border, rb[0] + border), (ra[1] - border, rb[0] + border),
         (ra[1] - border, rb[1] - border), (ra[0] + border, rb[1] - border)]

    def mk(pts, n):
        return [bm.verts.new(origin + ea * a + eb * b + en * n) for a, b in pts]

    ob, ot, ib, it = mk(o, rc[0]), mk(o, rc[1]), mk(i, rc[0]), mk(i, rc[1])
    for k in range(4):
        j = (k + 1) % 4
        bm.faces.new([ob[k], ob[j], ot[j], ot[k]])
        bm.faces.new([ib[k], it[k], it[j], ib[j]])
        bm.faces.new([ob[k], ib[k], ib[j], ob[j]])
        bm.faces.new([ot[k], ot[j], it[j], it[k]])
    return bm


def bm_knurl(origin, axis, r_root, r_tip, n, h0, h1, ch, ref=None):
    """Straight-knurled cylinder (n ridges) from h0 to h1 along axis, chamfered ends."""
    axis, e1, e2 = basis(axis, ref)
    origin = Vector(origin)
    bm = bmesh.new()

    def ring(h, star, r_end):
        out = []
        for k in range(2 * n):
            a = math.pi * k / n
            r = (r_tip if k % 2 == 0 else r_root) if star else r_end
            out.append(bm.verts.new(origin + axis * h + (e1 * math.cos(a) + e2 * math.sin(a)) * r))
        return out

    rings = [ring(h0, False, r_root - ch * 0.4), ring(h0 + ch, True, 0), ring(h1 - ch, True, 0),
             ring(h1, False, r_root - ch * 0.4)]
    for A, B in zip(rings, rings[1:]):
        for k in range(2 * n):
            j = (k + 1) % (2 * n)
            bm.faces.new([A[k], B[k], B[j], A[j]])
    bm.faces.new(rings[0])
    bm.faces.new(rings[-1])
    return bm


def bm_screw(center, axis, r, h, slot_dir=None, seg=12):
    """Slotted cheese-head screw: two half domes either side of the slot."""
    axis, e1, e2 = basis(axis, slot_dir)
    prof = [(0.0, 0.0), (r, 0.0), (r, h * 0.45), (r * 0.82, h * 0.85), (r * 0.45, h), (0.0, h)]
    bm = bmesh.new()
    gap = max(r * 0.16, 0.00018)
    for side, (a0, a1) in ((1, (0.0, math.pi)), (-1, (math.pi, TAU))):
        part = bm_lathe(prof, Vector(center) + e2 * (gap * 0.5 * side), axis, seg=seg // 2, ref=e1,
                        a0=a0, a1=a1)
        me = bpy.data.meshes.new("tmp")
        part.to_mesh(me)
        part.free()
        bm.from_mesh(me)
        bpy.data.meshes.remove(me)
    return bm


def screw(node, center, axis, r, h=None, slot_dir=None, mat="Steel"):
    put(node, bm_screw(center, axis, r, h if h is not None else r * 0.7, slot_dir), mat)


def curve_slab(loops, x0, x1, bevel, res=1):
    """Solid from 2D loops in the frame plane (u = z, v = y), nested loops become holes, x in [x0, x1],
    edges rounded with radius bevel. Returns a Blender-space mesh."""
    cu = bpy.data.curves.new("slab", "CURVE")
    cu.dimensions = "2D"
    cu.fill_mode = "BOTH"
    cu.resolution_u = 1
    for loop in loops:
        sp = cu.splines.new("POLY")
        sp.points.add(len(loop) - 1)
        for i, p in enumerate(loop):
            sp.points[i].co = (p.x, p.y, 0.0, 1.0)
        sp.use_cyclic_u = True
    cu.extrude = max(0.5 * (x1 - x0) - bevel, 1e-5)
    cu.bevel_depth = bevel
    cu.bevel_resolution = res
    ob = bpy.data.objects.new("slab", cu)
    bpy.context.scene.collection.objects.link(ob)
    xc = 0.5 * (x0 + x1)
    ob.matrix_world = Matrix(((0, 0, -1, -xc), (-1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 0, 1)))
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    me.transform(ob.matrix_world)
    bpy.data.objects.remove(ob)
    bpy.data.curves.remove(cu)
    return me


def frame_prism(poly_uv, x0, x1):
    """Prism of a frame-plane polygon (u = z, v = y) between x0 and x1."""
    return bm_prism(poly_uv, Vector((0, 0, 0)), EZ, EY, EX, x0, x1)


def sector_uv(R0, R1, pa, pb, step_deg=1.0):
    n = max(2, int(abs(pb - pa) / step_deg))
    outer = [uvpol(R1, pa + (pb - pa) * k / n) for k in range(n + 1)]
    inner = [uvpol(R0, pb - (pb - pa) * k / n) for k in range(n + 1)]
    return outer + inner


# ------------------------------------------------------------------------------------------------ frame
def build_frame():
    # outline of the casting in the frame plane
    o_rear = uvpol(R_ROOT, ARC_PHI[0])
    o_front = uvpol(R_ROOT, ARC_PHI[1])
    C1, C2 = v2(0.0600, 0.0620), v2(0.0900, 0.0905)
    C4, C5 = v2(0.1535, 0.0830), v2(0.2095, 0.0470)
    fl_dir = (o_front - C5).normalized()

    def on_fl(v):
        t = (v - C5.y) / fl_dir.y
        return C5 + fl_dir * t

    lug = [on_fl(-0.0255), v2(0.2180, -0.0350), v2(0.2180, -0.0570), on_fl(-0.0625)]
    ctrl = [C1, C2, C4, C5] + lug
    rad = [0.016, 0.020, 0.010, 0.008, 0.003, 0.006, 0.006, 0.003]
    ctrl.append(o_front)
    rad.append(0.004)
    n_arc = 40
    for k in range(1, n_arc):
        ctrl.append(uvpol(R_ROOT, ARC_PHI[1] + (ARC_PHI[0] - ARC_PHI[1]) * k / n_arc))
        rad.append(0.0)
    ctrl.append(o_rear)
    rad.append(0.003)
    outline = ccw(fillet(ctrl, rad, seg=6))

    # bar edges for the lattice openings
    d_rl = (C1 - o_rear).normalized()
    n_rl = v2(d_rl.y, -d_rl.x)
    if (PC - o_rear).dot(n_rl) < 0:
        n_rl = -n_rl
    RLin = LINE(o_rear + n_rl * 0.0145, d_rl)
    phc = -3.0
    rc, nc = uv(rhat(phc)), uv(that(phc))
    Cm, Cp = LINE(PC - nc * 0.0065, rc), LINE(PC + nc * 0.0065, rc)
    A24 = uvpol(0.146, 24.0)
    Qn = uv(Q_I)
    d_s = (A24 - Qn).normalized()
    n_s = v2(-d_s.y, d_s.x)
    if n_s.x < 0:
        n_s = -n_s
    S_rear, S_front = LINE(Qn - n_s * 0.006, d_s), LINE(Qn + n_s * 0.006, d_s)
    Ftc = v2(0.2000, 0.0380)
    d_g = (Ftc - A24).normalized()
    n_g = v2(-d_g.y, d_g.x)
    if n_g.y < 0:
        n_g = -n_g
    G_up, G_lo = LINE(A24 + n_g * 0.005, d_g), LINE(A24 - n_g * 0.005, d_g)

    def down_edge(a, b, w):
        d = (b - a).normalized()
        n = v2(d.y, -d.x)
        if n.y > 0:
            n = -n
        return LINE(a + n * w, d)

    TOP1, TOP2 = down_edge(C2, C4, 0.0155), down_edge(C4, C5, 0.013)
    n_fl = v2(fl_dir.y, -fl_dir.x)
    if n_fl.x > 0:
        n_fl = -n_fl
    FL = LINE(C5 + n_fl * 0.015, fl_dir)
    APEX, RIN, ROUT, BAND = CIRC(0.037), CIRC(0.079), CIRC(0.089), CIRC(R_BAND0)

    holes = [
        hole([APEX, RLin, RIN, Cm], [v2(0.088, 0.021), v2(0.064, 0.035), v2(0.045, -0.005), v2(0.082, -0.021)]),
        hole([ROUT, RLin, BAND, Cm], [v2(0.082, -0.031), v2(0.041, -0.014), v2(0.025, -0.050), v2(0.080, -0.070)]),
        hole([Cp, RIN, S_rear, TOP1, APEX],
             [v2(0.0995, 0.021), v2(0.095, -0.021), v2(0.147, 0.0), v2(0.147, 0.06), v2(0.128, 0.070)]),
        hole([Cp, BAND, S_rear, ROUT], [v2(0.095, -0.031), v2(0.093, -0.070), v2(0.146, -0.058), v2(0.147, -0.013)]),
        hole([S_front, G_up, TOP2], [v2(0.159, 0.06), v2(0.159, -0.046), v2(0.19, 0.03)]),
        hole([G_lo, BAND, FL], [v2(0.193, 0.022), v2(0.171, -0.043), v2(0.188, -0.028)]),
    ]

    # web (thin) and flanged rims (full thickness) around every opening and the outline
    put_me("Frame", curve_slab([outline] + holes, X_WEB[0], X_WEB[1], 0.0006, 1), "Enamel")
    rim_loops = [outline, offset(outline, -0.0028)]
    for h in holes:
        rim_loops += [offset(h, 0.0026), h]
    put_me("Frame", curve_slab(rim_loops, X_L, X_R, 0.0011, 1), "Enamel")

    # arc band (flat for the limb and the arm), limb strip and rack
    band = sector_uv(R_BAND0, R_ROOT, ARC_PHI[0] + 0.3, ARC_PHI[1] - 0.3, 1.0)
    put("Frame", frame_prism(band, X_L, X_R), "Enamel", 0.0009, 2)
    put("Frame", frame_prism(sector_uv(R_LIMB[0], R_LIMB[1], LIMB_PHI[0], LIMB_PHI[1], 0.5), X_LIMB, X_L + 0.001),
        "Silver", 0.00025, 1)
    pitch = 0.5
    nt = int((RACK_PHI[1] - RACK_PHI[0]) / pitch)
    rack = []
    for i in range(nt + 1):
        ph = RACK_PHI[0] + i * pitch
        rack.append(uvpol(R_ROOT, ph))
        if i < nt:
            rack.append(uvpol(R_TIP, ph + pitch * 0.5))
    rack += [uvpol(R_ROOT - 0.0015, RACK_PHI[1] - (RACK_PHI[1] - RACK_PHI[0]) * k / 30) for k in range(31)]
    put("Frame", frame_prism(rack, X_L + 0.0006, X_R - 0.0006), "BrassDark")

    # pivot bearing on the back, bosses for the handle, legs and hinges
    put("Frame", bm_lathe([(0, X_R - 0.001), (0.0185, X_R - 0.001), (0.0185, X_R + 0.0028), (0.0170, X_R + 0.0038),
                           (0, X_R + 0.0038)], Vector((0, P_Y, P_Z)), EX, seg=40), "Enamel")
    put("Frame", bm_lathe([(0, X_R + 0.0035), (0.0095, X_R + 0.0035), (0.0095, X_R + 0.0050), (0.0075, X_R + 0.0062),
                           (0, X_R + 0.0066)], Vector((0, P_Y, P_Z)), EX, seg=32), "Brass")
    for k in range(3):
        a = D2R(90 + 120 * k)
        c = Vector((X_R + 0.0038, P_Y + 0.0135 * math.cos(a), P_Z + 0.0135 * math.sin(a)))
        screw("Frame", c, EX, 0.0017, slot_dir=EY)

    handle_axis = rhat(phc)
    h_top = pol(0.020, phc, 0.080)
    stand_R = (0.030, 0.120)
    legs = [Vector((0, 0.0785, 0.125)), pol(0.146, -30.5), pol(0.146, 36.0)]
    bosses = [(pol(R, phc), 0.0068) for R in stand_R] + [(Vector((0, lg.y, lg.z)), 0.0062) for lg in legs]
    for c, r in bosses:
        put("Frame", bm_lathe([(0, X_L + 0.0004), (r, X_L + 0.0004), (r, X_R + 0.0012), (r - 0.0008, X_R + 0.002),
                               (0, X_R + 0.002)], Vector((0, c.y, c.z)), EX, seg=24), "Enamel")

    # legs (three feet on the handle side)
    leg_prof = [(0, 0.0), (0.0068, 0.0), (0.0068, 0.0016), (0.0046, 0.0036), (0.0037, 0.0090), (0.0031, 0.0480),
                (0.0040, 0.0520), (0.0047, 0.0575), (0.0043, 0.0605), (0.0028, 0.0632), (0.0, 0.0638)]
    for lg in legs:
        put("Frame", bm_lathe(leg_prof, Vector((X_R + 0.0012, lg.y, lg.z)), EX, seg=20), "Brass")

    # handle on two standoffs
    hp = Vector((0.080, h_top.y, h_top.z))
    put("Frame", bm_lathe([(0, 0.0), (0.0090, 0.0), (0.0112, 0.0008), (0.0121, 0.0030), (0.0121, 0.0072), (0, 0.0072)],
                          hp, handle_axis, seg=32), "Brass")
    put("Frame", bm_lathe([(0, 0.0070), (0.0119, 0.0070), (0.0130, 0.0120), (0.0141, 0.0250), (0.0148, 0.0450),
                           (0.0149, 0.0600), (0.0144, 0.0780), (0.0134, 0.0930), (0.0122, 0.1052), (0, 0.1052)],
                          hp, handle_axis, seg=36), "Wood")
    put("Frame", bm_lathe([(0, 0.1050), (0.0123, 0.1050), (0.0123, 0.1100), (0.0112, 0.1118), (0.0088, 0.1125),
                           (0, 0.1125)], hp, handle_axis, seg=32), "Brass")
    for R in stand_R:
        c = pol(R, phc)
        put("Frame", bm_lathe([(0, 0.0), (0.0074, 0.0), (0.0074, 0.0018), (0.0052, 0.0034), (0.0042, 0.0060),
                               (0.0042, 0.0215), (0.0056, 0.0230), (0.0056, 0.0255), (0, 0.0255)],
                              Vector((X_R + 0.0012, c.y, c.z)), EX, seg=20), "Brass")

    # telescope rising piece: collar, stem, base plate on the rear leg
    zc = 0.0465
    put("Frame", bm_lathe([(0.0193, 0.0405), (0.0226, 0.0405), (0.0233, 0.0412), (0.0233, 0.0518), (0.0226, 0.0525),
                           (0.0193, 0.0525)], Vector((0, 0, 0)), EZ, seg=40, closed=True), "Brass")
    put("Frame", bm_box_rng(Vector((0, 0, 0)), EX, EY, EZ, (0.0210, 0.0310), (-0.0050, 0.0050), (0.0425, 0.0505)),
        "Brass", 0.0006)
    put("Frame", bm_box_rng(Vector((0, 0, 0)), EX, EY, EZ, (0.0302, X_L + 0.0002), (-0.0085, 0.0085), (0.0330, 0.0475)),
        "Brass", 0.0006)
    for y in (-0.0055, 0.0055):
        screw("Frame", Vector((0.0302, y, 0.0365)), -EX, 0.0016, slot_dir=EY)
    put("Frame", bm_lathe([(0, 0.0228), (0.0022, 0.0228), (0.0022, 0.0262), (0, 0.0262)], Vector((0, 0, zc)), EY,
                          seg=12), "Brass")
    put("Frame", bm_knurl(Vector((0, 0, zc)), EY, 0.0036, 0.0040, 14, 0.0260, 0.0300, 0.0005, ref=EZ), "Brass")

    # horizon mirror: ring, bracket to the front leg, adjusting screws
    m_ax, m_e1, m_e2 = basis(N_HORIZ, EX)
    put("Frame", bm_lathe([(0.0244, 0.0009), (0.0266, 0.0011), (0.0280, 0.0002), (0.0280, -0.0042), (0.0270, -0.0050),
                           (0.0250, -0.0050), (0.0250, -0.0003), (0.0244, -0.0003)], H_C, N_HORIZ, seg=48, ref=EX,
                          closed=True), "Brass")
    put("Frame", bm_box_rng(Vector((0, 0, 0)), EX, EY, EZ, (0.0262, X_L + 0.0002), (-0.0070, 0.0070),
                            (H_Z - 0.0060, H_Z + 0.0085)), "Brass", 0.0006)
    for y in (-0.0040, 0.0040):
        screw("Frame", Vector((0.0300, y, H_Z + 0.0085)), EZ, 0.0017, slot_dir=EY)

    # shade hinge bosses, pins and nuts
    for q, n in ((Q_I, 4), (Q_H, 3)):
        x_end = 0.0315 - 0.0018 * n
        put("Frame", bm_lathe([(0, 0.0316), (0.0070, 0.0316), (0.0074, 0.0320), (0.0074, X_L + 0.0006), (0, X_L + 0.0006)],
                              Vector((0, q.y, q.z)), EX, seg=24), "Enamel")
        put("Frame", bm_lathe([(0, x_end - 0.0004), (0.0016, x_end - 0.0004), (0.0016, 0.0318), (0, 0.0318)],
                              Vector((0, q.y, q.z)), EX, seg=10), "Steel")
        put("Frame", bm_knurl(Vector((0, q.y, q.z)), EX, 0.0040, 0.0045, 12, x_end - 0.0034, x_end - 0.0002, 0.0004),
            "Brass")

    # limb retaining screws
    for ph in (LIMB_PHI[0] + 1.2, LIMB_PHI[1] - 1.2):
        screw("Frame", pol(0.5 * (R_LIMB[0] + R_LIMB[1]), ph, X_LIMB + 0.0002), -EX, 0.0014, 0.0007,
              slot_dir=Vector((0, rhat(ph).y, rhat(ph).z)))
    return legs, h_top, handle_axis


def put_me(node, me, mat):
    add(node, me, mat)


# ------------------------------------------------------------------------------------------------ telescope
def build_telescope():
    T = "Telescope"
    o = Vector((0, 0, 0))
    put(T, bm_lathe([(0.0098, 0.0128), (0.0100, 0.0030), (0.0172, 0.0030), (0.0186, 0.0040), (0.0188, 0.0062),
                     (0.0170, 0.0110), (0.0160, 0.0200), (0.0150, 0.0200), (0.0150, 0.0128)], o, EZ, seg=40,
                    closed=True), "Rubber")
    put(T, bm_lathe([(0, 0.0118), (0.0098, 0.0122), (0.0098, 0.0130), (0, 0.0130)], o, EZ, seg=32), "Glass")
    put(T, bm_lathe([(0, 0.0128), (0.0145, 0.0128), (0.0145, 0.0362), (0.0195, 0.0425), (0.0195, 0.0920),
                     (0.0235, 0.0975), (0.0235, 0.0990), (0, 0.0990)], o, EZ, seg=40), "Enamel")
    put(T, bm_knurl(o, EZ, 0.0153, 0.0161, 36, 0.0205, 0.0305, 0.0006), "Brass")
    put(T, bm_lathe([(0.0190, 0.0610), (0.0203, 0.0612), (0.0205, 0.0620), (0.0205, 0.0642), (0.0203, 0.0650),
                     (0.0190, 0.0652)], o, EZ, seg=40, closed=True), "Brass")
    put(T, bm_lathe([(0.0207, 0.0985), (0.0238, 0.0985), (0.0240, 0.0995), (0.0240, 0.1068), (0.0233, 0.1080),
                     (0.0214, 0.1080), (0.0207, 0.1072), (0.0207, 0.1040)], o, EZ, seg=48, closed=True), "Brass")
    put(T, bm_lathe([(0, 0.1030), (0.0208, 0.1030), (0.0208, 0.1040), (0, 0.1046)], o, EZ, seg=40), "Glass")


# ------------------------------------------------------------------------------------------------ arm
def arm_uv(s, R):
    p = arm_pt(s, R, 0.0)
    return v2(p.z, p.y)


def build_arm():
    A = "Arm"
    # plate outline in arm coordinates (s, R): round head, tapered bar, foot over the limb, cheek past the arc
    rc = 0.026 / math.cos(math.pi / 8)
    head = [v2(rc * math.sin(D2R(a)), rc * math.cos(D2R(a))) for a in (67.5, 112.5, 157.5, 202.5, 247.5, 292.5)]
    apo = 0.026

    def w(R):
        return 0.0095 + (R - 0.03) * (0.0025 / 0.085)

    pts = [v2(-w(0.03), 0.030)] + [head[5], head[4], head[3], head[2], head[1], head[0]]
    rad = [0.006] + [apo] * 6
    pts += [v2(w(0.03), 0.030), v2(w(0.112), 0.112), v2(0.0165, 0.121), v2(0.0165, 0.1665), v2(0.0065, 0.1690),
            v2(0.0065, 0.1900), v2(-0.0130, 0.1900), v2(-0.0130, 0.1690), v2(-0.0165, 0.1665), v2(-0.0165, 0.121),
            v2(-w(0.112), 0.112)]
    rad += [0.006, 0.006, 0.004, 0.002, 0.002, 0.0025, 0.0025, 0.002, 0.002, 0.004, 0.006]
    outline = fillet(pts, rad, seg=6, clip=0.5)
    slot = fillet([v2(-0.0034, 0.042), v2(0.0034, 0.042), v2(0.0040, 0.100), v2(-0.0040, 0.100)],
                  [0.0033, 0.0033, 0.0039, 0.0039], seg=6, clip=0.5)
    window = fillet([v2(-0.0085, 0.1430), v2(-0.0016, 0.1430), v2(0.0, 0.1505), v2(0.0016, 0.1430), v2(0.0085, 0.1430),
                     v2(0.0085, 0.1600), v2(-0.0085, 0.1600)], [0.0015, 0.0004, 0, 0.0004, 0.0015, 0.0015, 0.0015],
                    seg=4)
    loops = [ccw([arm_uv(p.x, p.y) for p in loop]) for loop in (outline, slot, window)]
    put_me(A, curve_slab(loops, X_ARM[0], X_ARM[1], 0.0006, 2), "Brass")

    # housing under the arc: back cheek, bridge, worm, bearing
    o = Vector((0, P_Y, P_Z))
    put(A, bm_box_rng(o, ES, ER, EX, (-0.0130, 0.0065), (0.1575, 0.1900), (X_R + 0.0005, X_R + 0.0045)), "Brass", 0.0006)
    put(A, bm_box_rng(o, ES, ER, EX, (-0.0130, 0.0065), (0.1765, 0.1900), (X_ARM[1] - 0.0004, X_R + 0.0007)), "Brass",
        0.0004)
    worm = []
    for k in range(19):
        worm.append((0.0045 if k % 2 == 0 else 0.0029, -0.0100 + k * 0.000725))
    worm = [(0, -0.0108), (0.0024, -0.0108), (0.0029, -0.0102)] + worm + [(0.0029, 0.0040), (0.0024, 0.0046),
                                                                            (0, 0.0046)]
    put(A, bm_lathe(worm, arm_pt(0, R_W, X_F), ES, seg=16, ref=EX), "Steel")
    for s in (-0.0090, 0.0025):
        screw(A, arm_pt(s, 0.1830, X_R + 0.0045), EX, 0.0015, slot_dir=ER)
        screw(A, arm_pt(s, 0.1830 if s > 0 else 0.1840, X_ARM[0]), -EX, 0.0015, slot_dir=ER)
    screw(A, arm_pt(-0.0040, 0.1620, X_R + 0.0045), EX, 0.0013, slot_dir=ER)

    # vernier: brass web on the housing face with a silvered cylindrical rim beside the drum band
    dc = arm_pt(0.0, R_D, X_F)
    nseg = 16
    sec_o = [v2(-math.cos(D2R(a)), math.sin(D2R(a))) for a in
             [-VERN_SPAN + 2 * VERN_SPAN * k / nseg for k in range(nseg + 1)]]
    web = [p * VERN_R for p in sec_o] + [p * 0.0042 for p in reversed(sec_o)]
    put(A, bm_prism(web, dc, EX, ER, ES, 0.0063, 0.0071), "Brass", 0.0003, 1)
    rim = [p * VERN_R for p in sec_o] + [p * 0.0114 for p in reversed(sec_o)]
    put(A, bm_prism(rim, dc, EX, ER, ES, 0.0063, S_VERN[1]), "Silver", 0.00025, 1)

    # release clamp: fixed lever and sprung lever with a hinge knuckle and spring
    lever = fillet([v2(0.0282, 0.1700), v2(0.0458, 0.1700), v2(0.0458, 0.2040), v2(0.0282, 0.2040)],
                   [0, 0, 0.007, 0.007], seg=6, clip=0.5)
    put(A, bm_prism(lever, o, EX, ER, ES, -0.0150, -0.0130), "Brass", 0.0005)
    lever_b = fillet([v2(0.0282, 0.1712), v2(0.0458, 0.1712), v2(0.0458, 0.2075), v2(0.0282, 0.2075)],
                     [0, 0, 0.007, 0.007], seg=6, clip=0.5)
    put(A, bm_prism(lever_b, o, EX, ER, ES, -0.0245, -0.0225), "Brass", 0.0005)
    put(A, bm_box_rng(o, ES, ER, EX, (-0.0245, -0.0130), (0.1700, 0.1765), (0.0300, 0.0440)), "Brass", 0.0005)
    put(A, bm_lathe([(0, 0.0272), (0.0016, 0.0272), (0.0016, 0.0468), (0, 0.0468)], arm_pt(-0.0235, 0.1735, 0.0),
                    EX, seg=10), "Steel")
    spring = [(0, -0.0226)] + [((0.0021 if k % 2 == 0 else 0.0016), -0.0225 + k * 0.0005) for k in range(19)] + \
             [(0, -0.0135)]
    put(A, bm_lathe(spring, arm_pt(0, 0.1925, X_F), ES, seg=10, ref=EX), "Steel")
    for k in range(7):
        R = 0.1925 + k * 0.0016
        put(A, bm_box(arm_pt(-0.0128, R, X_F), EX, ER, ES, 0.0082, 0.00035, 0.0004), "BrassDark")
        put(A, bm_box(arm_pt(-0.0247, R + 0.0022, X_F), EX, ER, ES, 0.0082, 0.00035, 0.0004), "BrassDark")

    # index mirror frame on the arm head (glass is the IndexMirror node)
    m_in = Vector((0.0, math.cos(D2R(HALF)), math.sin(D2R(HALF))))   # in the mirror plane, up the face
    face = PIV
    back0, back1 = -0.0030, -0.0055
    put(A, bm_box_rng(face, EX, m_in, N_INDEX, (-0.0275, 0.0268), (-0.0235, 0.0235), (back1, back0)), "Brass", 0.0005)
    for sgn in (-1, 1):
        put(A, bm_box_rng(face, EX, m_in, N_INDEX, (-0.0275, 0.0268), (sgn * 0.0215 - 0.002, sgn * 0.0215 + 0.002),
                          (back0, 0.0009)), "Brass", 0.0003)
    put(A, bm_box_rng(face, EX, m_in, N_INDEX, (0.0255, X_ARM[0] + 0.0004), (-0.0190, 0.0190), (-0.0120, 0.0005)),
        "Brass", 0.0006)
    put(A, bm_box_rng(face, EX, m_in, N_INDEX, (-0.0080, 0.0268), (-0.0060, 0.0060), (-0.0090, back1 + 0.0002)),
        "Brass", 0.0005)
    for xs, ms in ((0.0180, -0.0140), (0.0180, 0.0140), (-0.0180, 0.0)):
        c = face + EX * xs + m_in * ms + N_INDEX * (back1 if xs < 0 else -0.0090)
        screw(A, c, -N_INDEX, 0.0022, 0.0018, slot_dir=EX, mat="Brass")

    # magnifier swing arm hub (the swinging part is the Magnifier node)
    put(A, bm_lathe([(0, X_ARM[0] + 0.0004), (0.0052, X_ARM[0] + 0.0004), (0.0052, X_ARM[0] - 0.0012),
                     (0.0046, X_ARM[0] - 0.0016), (0, X_ARM[0] - 0.0016)], arm_pt(MAG_S, MAG_R, 0.0), EX, seg=20), "Brass")


MAG_S, MAG_R = 0.0115, 0.118     # magnifier hub on the arm, on the drum side so the bar clears the arc window
LENS_S, LENS_R, LENS_X = 0.0140, 0.1830, -0.0030   # lens over the drum and vernier
LENS_GLASS = 0.0125               # lens radius


def build_magnifier():
    M = "Magnifier"
    hub = arm_pt(MAG_S, MAG_R, 0.0)
    put(M, bm_knurl(hub, EX, 0.0040, 0.0045, 12, X_ARM[0] - 0.0046, X_ARM[0] - 0.0016, 0.0004), "Brass")
    put(M, bm_lathe([(0, LENS_X + 0.0005), (0.0021, LENS_X + 0.0005), (0.0021, X_ARM[0] - 0.0044),
                     (0, X_ARM[0] - 0.0044)], hub, EX, seg=12), "Brass")
    lens = arm_pt(LENS_S, LENS_R, 0.0)
    a, b = uv(hub), uv(lens)
    d = (b - a).normalized()
    n = v2(-d.y, d.x)
    L = (b - a).length
    poly = fillet([a - d * 0.0040 - n * 0.0032, b - n * 0.0045, b + n * 0.0045, a - d * 0.0040 + n * 0.0032],
                  [0.003, 0, 0, 0.003], seg=4)
    put(M, frame_prism(ccw(poly), LENS_X - 0.0009, LENS_X + 0.0009), "Brass", 0.0004, 1)
    g = LENS_GLASS
    put(M, bm_lathe([(g - 0.0002, -0.0025), (g + 0.0025, -0.0025), (g + 0.0031, -0.0018), (g + 0.0031, 0.0018),
                     (g + 0.0025, 0.0025), (g - 0.0002, 0.0025)], Vector((LENS_X, lens.y, lens.z)), EX, seg=48,
                    closed=True), "Brass")
    put(M, bm_lathe([(0, -0.0016), (0.64 * g, -0.0012), (g, -0.0004), (g, 0.0004), (0.64 * g, 0.0012),
                     (0, 0.0016)], Vector((LENS_X, lens.y, lens.z)), EX, seg=40), "Glass")
    del L


def build_drum():
    G = "Drum"
    dc = arm_pt(0.0, R_D, X_F)
    put(G, bm_lathe([(0, 0.0063), (0.0040, 0.0063), (0.0040, S_BAND[0] - 0.0002), (0.0120, S_BAND[0] - 0.0002),
                     (0.0120, S_BAND[1]), (0.0128, S_KNURL[0]), (0.0128, S_KNURL[1] - 0.0002),
                     (0.0124, S_KNURL[1] + 0.0004), (0.0110, S_KNURL[1] + 0.0010), (0.0060, S_KNURL[1] + 0.0016),
                     (0, S_KNURL[1] + 0.0017)], dc, ES, seg=48, ref=EX), "Brass")
    put(G, bm_lathe([(0.0118, S_BAND[0]), (DRUM_R - 0.0002, S_BAND[0]), (DRUM_R, S_BAND[0] + 0.0002),
                     (DRUM_R, S_BAND[1] - 0.0001), (0.0118, S_BAND[1] - 0.0001)], dc, ES, seg=72, ref=EX, closed=True),
        "Silver")
    put(G, bm_knurl(dc, ES, DRUM_KNURL[0], DRUM_KNURL[1], 60, S_KNURL[0], S_KNURL[1], 0.0006, ref=EX), "Brass")
    screw(G, dc + ES * (S_KNURL[1] + 0.0016), ES, 0.0022, 0.0010, slot_dir=EX, mat="Steel")


# ------------------------------------------------------------------------------------------------ mirrors, shades
def build_mirrors():
    m_in = Vector((0.0, math.cos(D2R(HALF)), math.sin(D2R(HALF))))
    put("IndexMirror", bm_box_rng(PIV, EX, m_in, N_INDEX, (-0.0262, 0.0262), (-0.0212, 0.0212), (-0.0030, 0.0)),
        "Mirror", 0.0003, 1)
    put("HorizonMirror", bm_lathe([(0, -0.0030), (0.0249, -0.0030), (0.0249, 0.0), (0, 0.0)], H_C, N_HORIZ, seg=48,
                                  ref=EX), "Glass", mirror_normal=N_HORIZ)


def shade(node, q, centre, eb, en, b_half, x_top, x_far, arm_target, rest_deg):
    """One swing shade built in its working pose, then rotated about the hinge axis (X through q) to rest."""
    parts = []
    parts.append((bm_rect_ring(centre, EX, eb, en, (x_far, x_top), (-b_half, b_half), 0.0025, (-0.0011, 0.0011)),
                  "Brass", 0.0004))
    parts.append((bm_box_rng(centre, EX, eb, en, (x_far + 0.0015, x_top - 0.0015), (-b_half + 0.0015, b_half - 0.0015),
                             (-0.0006, 0.0006)), "GlassShade", 0.0))
    a, b = uv(q), uv(arm_target)
    d = (b - a).normalized()
    n = v2(-d.y, d.x)
    poly = fillet([a - d * 0.0062 - n * 0.0062, b - n * 0.0026, b + n * 0.0026, a - d * 0.0062 + n * 0.0062],
                  [0.006, 0, 0, 0.006], seg=6)
    parts.append((frame_prism(ccw(poly), x_top - 0.0015, x_top), "Brass", 0.0003))
    rot = Matrix.Rotation(D2R(rest_deg), 4, "X")
    pivot = Vector((0.0, q.y, q.z))
    for bm, mat, bev in parts:
        bmesh.ops.rotate(bm, verts=bm.verts, cent=pivot, matrix=rot)
        put(node, bm, mat, bev, 1)


def build_shades():
    for k in range(4):
        x_top = 0.0315 - 0.0018 * k
        g = B_I + D_IH * ((k - 1.5) * 0.004)
        centre = Vector((0.0, g.y, g.z))
        shade(f"IndexShade{k}", Q_I, centre, N_PERP, D_IH, 0.0175, x_top, -0.0220, g + N_PERP * 0.0170,
              IDX_SHADE_REST)
    for k in range(3):
        x_top = 0.0315 - 0.0018 * k
        centre = Vector((0.0, 0.0, 0.208 + 0.004 * k))
        shade(f"HorizonShade{k}", Q_H, centre, EY, EZ, 0.0180, x_top, -0.0210, centre + EY * (-0.0175),
              HOR_SHADE_REST)


# ------------------------------------------------------------------------------------------------ assembly
def unity_rot(Ru):
    """Unity-frame rotation matrix -> the Blender rotation that exports to it."""
    M = Matrix(((-1, 0, 0), (0, 0, 1), (0, -1, 0)))     # Blender -> Unity
    return M.inverted() @ Ru @ M


def make_node(name, parent):
    parts = PARTS.pop(name)
    mats = []
    for _, mat, _ in parts:
        if mat not in mats:
            mats.append(mat)
    if any(mn is not None for _, _, mn in parts) and "Mirror" not in mats:
        mats.append("Mirror")
    bm = bmesh.new()
    for me, mat, mn in parts:
        n0 = len(bm.faces)
        bm.from_mesh(me)
        bm.faces.ensure_lookup_table()
        nb = lf.U(*mn).normalized() if mn is not None else None
        for f in list(bm.faces)[n0:]:
            f.material_index = mats.index(mat)
            if nb is not None:
                f.normal_update()
                if f.normal.dot(nb) > 0.98:
                    f.material_index = mats.index("Mirror")
        bpy.data.meshes.remove(me)
    bmesh.ops.triangulate(bm, faces=list(bm.faces), quad_method="BEAUTY", ngon_method="BEAUTY")
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for mat in mats:
        me.materials.append(lf.get_material(mat))
    for p in me.polygons:
        p.use_smooth = True
    me.set_sharp_from_angle(angle=D2R(42))
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    bpy.context.view_layer.update()
    me.transform(parent.matrix_world.inverted())
    ob.parent = parent
    return ob


def empty(name, parent, pos_unity, rot_unity=None):
    bpy.context.view_layer.update()
    e = lf.new_empty(name, parent)
    world = Matrix.Translation(lf.U(*pos_unity))
    if rot_unity is not None:
        world = world @ unity_rot(rot_unity).to_4x4()
    e.matrix_world = world
    bpy.context.view_layer.update()
    return e


def main():
    args = lf.script_args()
    reading = None
    for i, a in enumerate(args):
        if a.startswith("--reading"):
            reading = float(a.split("=", 1)[1]) if "=" in a else float(args[i + 1])
    lf.reset_scene()

    legs, h_top, handle_axis = build_frame()
    build_telescope()
    build_arm()
    build_drum()
    build_magnifier()
    build_mirrors()
    build_shades()

    root = lf.new_empty("Sextant")
    make_node("Frame", root)
    make_node("Telescope", root)
    make_node("HorizonMirror", root)
    arm_pivot = empty("ArmPivot", root, Vector((X_LIMB, P_Y, P_Z)))
    arm = make_node("Arm", arm_pivot)
    make_node("IndexMirror", arm)
    empty("IndexMirrorCentre", arm, PIV, Matrix.Rotation(D2R(HALF), 3, "X"))
    drum_pivot = empty("DrumPivot", arm, arm_pt(S_BAND_C, R_D, X_F), Matrix.Rotation(D2R(-PHI0), 3, "X"))
    drum = make_node("Drum", drum_pivot)
    mag_pivot = empty("MagnifierPivot", arm, arm_pt(MAG_S, MAG_R, X_ARM[0]))
    mag = make_node("Magnifier", mag_pivot)
    empty("LensCentre", mag, arm_pt(LENS_S, LENS_R, LENS_X))
    for k in range(4):
        make_node(f"IndexShade{k}", empty(f"IndexShadePivot{k}", root, Vector((X_L, Q_I.y, Q_I.z))))
    for k in range(3):
        make_node(f"HorizonShade{k}", empty(f"HorizonShadePivot{k}", root, Vector((X_L, Q_H.y, Q_H.z))))
    grip = h_top + handle_axis * 0.056
    empty("Grip", root, Vector((0.080, grip.y, grip.z)))
    empty("EyePoint", root, Vector((0, 0, 0)))
    empty("HorizonMirrorCentre", root, H_C, Matrix.Rotation(D2R(180.0 + HALF), 3, "X"))
    empty("ArcCentre", root, Vector((X_LIMB, P_Y, P_Z)))
    foot_x = X_R + 0.0012 + 0.0638
    cz = sum(lg.z for lg in legs) / 3
    cy = sum(lg.y for lg in legs) / 3
    empty("Cradle", root, Vector((foot_x, cy, cz)), Matrix.Rotation(D2R(90.0), 3, "Z"))
    assert not PARTS, PARTS.keys()

    meshes = [o for o in lf.descendants(root) if o.type == "MESH"]
    tris = lf.triangle_count(meshes)
    print(f"[sextant] {tris} triangles in {len(meshes)} meshes (budget {TRI_BUDGET})")
    for o in sorted(meshes, key=lambda o: o.name):
        print(f"[sextant]   {o.name}: {lf.triangle_count([o])}")
    lf.bake_ao(meshes)

    shots = [
        ("left34", (-0.50, 0.22, -0.12), (0.03, -0.02, 0.10), 70),
        ("right", (0.62, 0.12, 0.02), (0.05, -0.02, 0.10), 70),
        ("foot", (-0.13, -0.17, -0.06), (0.030, -0.095, 0.020), 60),
        ("mirrors", (-0.20, 0.17, 0.02), (0.0, 0.035, 0.15), 55),
        ("eyepiece", (-0.02, 0.05, -0.28), (0.02, -0.01, 0.12), 55),
        ("side", (-1.40, -0.02, 0.10), (0.03, -0.02, 0.10), 200),
    ]
    preview = "--no-preview" not in args
    if reading is None:
        lf.export("Sextant", root)
        if preview:
            lf.preview("sextant", shots)
    else:
        arm_pivot.rotation_euler.x = D2R(-reading / 2.0)
        drum.rotation_euler.y = D2R((360.0 * reading) % 360.0)
        bpy.context.view_layer.update()
        if preview:
            lf.preview(f"sextant-r{reading:g}", [s for s in shots if s[0] in ("left34", "foot", "side", "mirrors")])


main()
