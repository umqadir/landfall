"""Boxed marine chronometer: gimballed brass bowl in a brass-bound mahogany three-tier box, lid open.

Run: tools/art/build.sh chronometer   ->  Assets/Landfall/Art/Instruments/Resources/Instruments/Models/Chronometer.fbx

All numbers are in the Unity frame of the prefab, metres. Root origin = centre of the box footprint on the
table top, +Y up, -Z faces the player, +X is the player's right. Every pivot and every mesh node has an
identity rest rotation, so each pivot's local axes are the root's axes. Unity rotation sense used below:
Quaternion.Euler(0, a, 0) with a > 0 is clockwise seen from above (+Z turns toward +X); Euler(a, 0, 0) with
a > 0 turns +Y toward +Z; Euler(0, 0, a) with a > 0 turns +Y toward -X (counter-clockwise as the player
sees the front of the box).

Overall: box 185 (x) x 170 (z) x 160 (y) mm closed body, lid 26 mm, open 92 deg and standing just past
vertical at the back. Whole model incl. lid and controls: x in [-0.0945, 0.0945], z in [-0.129, 0.119],
y in [0, 0.338].

NODES
Chronometer                    root
  Box                          static, one mesh, slots Wood, Brass, Felt, Steel, Enamel. Box body, felt
                               well, corner straps, handles, escutcheon, hinges (box half), gimbal bearings,
                               gimbal lock lever, wheel pillow blocks + axle, error-knob rosette.
  Lid                          static, open. Origin ON THE HINGE AXIS (0, 0.160, 0.087); the mesh is baked
                               in the open pose. Closing it would be localRotation Euler(-92, 0, 0).
                               Slots Wood, Felt, Brass, Paper, Steel. Carries the blank Paper rating
                               certificate (x +-0.045, 60 mm tall, on the lid's inner face, facing the
                               player) and the winding key in two clips.
  LeverPlate                   static quadrant plate, origin = LeverPivot position. Front face plane
                               z = -0.0862. Mark positions for Unity: radius 0.023..0.029 from the pivot
                               at 25 deg left of vertical (RUN) and 25 deg right of vertical (STOP).
  GimbalPivot  (0, 0.139, 0)   gimbal ring axis = local X (pins on the box's left/right walls).
                               Positive Euler x tips the ring's +Z side down. Rest 0. Clearance about
                               +-10 deg (bowl foot 4.6 mm above the felt floor at rest).
    GimbalRing                 mesh, origin at the pivot. Slots Brass, Steel.
      BowlPivot  (0, 0, 0)     bowl axis = local Z (pins front/back on the ring). Positive Euler z lifts
                               the bowl's +X side. Rest 0, about +-10 deg clearance.
        Bowl                   mesh, origin at the pivot: bowl, dial and its markings, bezel, date backing.
                               Slots Brass, DialWhite, Enamel.
          Crystal              Glass mesh (separate), domed, underside 1.4 mm above the dial at the rim,
                               4.0 mm at the centre.
          DialCentre           (0, 0.009, 0) local = dial plane, root y 0.148
          HourPivot -> HourHand          at DialCentre
          MinutePivot -> MinuteHand      at DialCentre
          SecondPivot -> SecondHand      at DialCentre
          Sub24Centre          (0, 0.0085, -0.0215) local: subdial floor, 0.5 mm below the dial plane
          Hour24Pivot -> Hour24Hand      at Sub24Centre
          DateWindow           (0, 0.009, 0.0235) local: centre of the window aperture on the dial plane
  (The dial markings are built as a separate object for the AO bake and joined into the Bowl mesh before export.)
  WheelPivot  (0.060, 0.044, -0.089)   scrub wheel axis = local X. Positive Euler x rolls the top of the
                               wheel away from the player (toward +Z). Free, unlimited. Rest 0.
    ScrubWheel                 80 mm diameter over the knurl peaks, 15.6 mm thick, 5 spokes. Brass,
                               BrassDark knurl. Lower 4 mm clears the table; half sits in a slot in the
                               base tier's front.
  LeverPivot  (0.008, 0.034, -0.0862)  run lever axis = local Z (normal to the front face).
    RunLever                   45.5 mm pivot to tip, ball tip r 5.5 mm. Rest (Euler z = 0) = RUN, lever
                               leaning 25 deg toward -X. STOP = Euler z = -50 (leaning 25 deg toward +X).
                               Throw 50 deg, the lever moves only in [-50, 0].
  ErrorKnobPivot  (0.064, 0.132, -0.0865)  error knob axis = local Z (knob points out toward -Z).
    ErrorKnob                  22 mm knurled knob on a rosette on the middle tier's front. Pointer line
                               (Enamel) at 12 o'clock (+Y) in the rest pose. Positive Euler z turns it
                               counter-clockwise as the player sees it. Unlimited.

HANDS (each pivot local +Y = dial normal, +Z = toward 12 o'clock; all model pointing at 12)
  Time runs with POSITIVE localRotation Euler(0, a, 0): a > 0 is clockwise seen from above.
  hour = 30 deg/h, minute = 6 deg/min, second = 6 deg/s, 24-hour = 15 deg/h (0h at 12, 6h at 3 o'clock).
  Heights above the dial plane (mm): hour blade 0.5..0.8 (collet r 2.4, 0..0.8); minute blade 1.1..1.4
  (collet r 1.7, 0.8..1.4); second blade 1.7..2.0 (collet r 1.0, 1.4..2.5); 24-hour hand 0.1..0.4 above
  the subdial floor, so its top stays 0.1 mm below the main dial plane. Crystal underside 2.6 mm above
  the dial at r 50 mm. The hour and minute hands pass over the date window frame (top 0.16 mm).
  Lengths from the centre (tip / tail), mm: hour 32 / 6, minute 47 / 9, second 49.5 / 13 (round
  counterweight), 24-hour 10.5 / 3.

DIAL (DialWhite enamel with black Enamel markings raised 0.1 mm, part of the Bowl mesh)
  Dial plane: Bowl-local y = 0.009 (root y = 0.148 at rest). Disc radius 54.6 mm, visible inside the
  bezel to radius 53.6 mm (dial 107 mm across).
  Railway minute track r 47.0..51.5 mm, 60 divisions (0.7 mm), bold every five (1.4 mm, from r 45.5).
  Radial Roman hours (IIII for four), 7.5 mm tall, baseline r 37.4 mm, tops toward the rim.
  24-hour subdial: centre 21.5 mm toward 6 o'clock (-Z), sunk 0.5 mm, floor radius 12.3 mm with a
  chamfered edge to 12.8 mm at the dial plane; ring at r 11.3 mm, 24 ticks, bold at 0, 6, 12, 18.
  Date window: centre 23.5 mm toward 12 o'clock (+Z), clear aperture about 33.6 (x) x 8.8 (z) mm inside a
  bevelled brass frame (outer about 37.6 x 12.8 mm). Backing surface (DialWhite) 2.2 mm below the dial plane,
  41.6 x 14.4 mm; Unity puts the date text on it (ChronometerDevice), facing +Y, reading along +X.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bmesh  # noqa: E402
import bpy  # noqa: E402
from mathutils import Matrix, Vector  # noqa: E402

import lf_common as lf  # noqa: E402

V = Vector

# ---------------------------------------------------------------- parameters (Unity frame, metres)
HX, HZ = 0.0925, 0.085          # box half width (x), half depth (z)
WALL = 0.010
FELT_T = 0.0015
Y_SEAM = 0.090                  # base / middle tier joint
Y_RIM = 0.160                   # top of middle tier = hinge plane
Y_FLOOR = 0.088                 # felt floor surface in the well
LID_TOP = 0.186
LID_OPEN = 92.0
HINGE = V((0.0, Y_RIM, HZ + 0.002))
P = V((0.0, 0.139, 0.0))        # gimbal centre: both gimbal axes cross here
DIAL_UP = 0.009
YD = P.y + DIAL_UP              # dial plane
DIAL_R, SIGHT_R = 0.0546, 0.0536
SUB_Z, SUB_R, SUB_DEPTH = -0.0215, 0.0128, 0.0005
WIN_Z, WIN_HX, WIN_HZ = 0.0235, 0.0172, 0.0048      # cut in the dial; brass liner makes 34 x 9 clear
WIN_BACK = 0.0022
WHEEL = V((0.060, 0.044, -0.089))
LEVER = V((0.008, 0.034, -0.0862))
LEVER_RUN = 25.0
KNOB = V((0.064, 0.132, -0.0865))
HANDLE_Y = 0.124
ESC_Y = 0.141
SEG = 64

# ---------------------------------------------------------------- raw geometry helpers
# Parts are bmeshes in Unity-frame coordinates treated as ordinary right-handed maths (rotation matrices
# then equal Unity's). Every part is a closed solid; fix() orients normals outward. make_object() mirrors
# into Blender's frame with lf.U and flips the winding to match.


def bm_from(verts, faces):
    bm = bmesh.new()
    vs = [bm.verts.new(V(v)) for v in verts]
    for f in faces:
        if len(set(f)) < 3:
            continue
        try:
            bm.faces.new([vs[i] for i in f])
        except ValueError:
            pass
    return bm


def fix(bm):
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-7)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges[:], dist=1e-8)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def tri(bm):
    ngons = [f for f in bm.faces if len(f.verts) > 4]
    if ngons:
        bmesh.ops.triangulate(bm, faces=ngons, quad_method="BEAUTY", ngon_method="BEAUTY")
    return bm


def xf(bm, M):
    bmesh.ops.transform(bm, matrix=M, verts=bm.verts[:])
    return bm


def T(v):
    return Matrix.Translation(V(v))


def Rot(deg, axis):
    return Matrix.Rotation(math.radians(deg), 4, axis)


def frame(origin, ydir, zhint):
    """Local Y -> ydir, local Z -> zhint (orthogonalised), local X = Y x Z, at origin."""
    y = V(ydir).normalized()
    z = V(zhint)
    z = (z - y * z.dot(y)).normalized()
    x = y.cross(z)
    M = Matrix.Identity(4)
    for i in range(3):
        M[i][0], M[i][1], M[i][2], M[i][3] = x[i], y[i], z[i], origin[i]
    return M


def copy(bm):
    out = bm.copy()
    return out


def bevel(bm, w, segs=2, min_angle=30.0):
    edges = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle(0.0) > math.radians(min_angle)]
    if edges:
        bmesh.ops.bevel(bm, geom=edges, offset=w, offset_type="OFFSET", segments=segs, profile=0.5,
                        affect="EDGES", clamp_overlap=True)
    return fix(bm)


def lathe(profile, seg=SEG, closed=False, phase=0.0):
    """Turned solid about local Y. profile [(r, y)]; open profiles must start and end on the axis."""
    verts, faces, rings = [], [], []
    for r, y in profile:
        if r < 1e-9:
            rings.append([len(verts)])
            verts.append((0.0, y, 0.0))
        else:
            ring = []
            for k in range(seg):
                a = 2 * math.pi * k / seg + phase
                ring.append(len(verts))
                verts.append((r * math.cos(a), y, r * math.sin(a)))
            rings.append(ring)
    n = len(rings)
    pairs = [(i, i + 1) for i in range(n - 1)] + ([(n - 1, 0)] if closed else [])
    for i, j in pairs:
        A, B = rings[i], rings[j]
        if len(A) == 1 and len(B) == 1:
            continue
        if len(A) == 1:
            faces += [(A[0], B[(k + 1) % seg], B[k]) for k in range(seg)]
        elif len(B) == 1:
            faces += [(A[k], A[(k + 1) % seg], B[0]) for k in range(seg)]
        else:
            faces += [(A[k], A[(k + 1) % seg], B[(k + 1) % seg], B[k]) for k in range(seg)]
    return fix(bm_from(verts, faces))


def knurl(r_v, r_p, y0, y1, n, m, ch):
    """Closed ring about local Y with real diamond knurling on its outer face (n even)."""
    verts, faces = [], []
    rows = [(r_v - ch, y0, False)]
    for j in range(m + 1):
        rows.append((r_v, y0 + ch + (y1 - y0 - 2 * ch) * j / m, 0 < j < m))
    rows.append((r_v - ch, y1, False))
    grid = []
    for j, (r, y, kn) in enumerate(rows):
        row = []
        for i in range(n):
            a = 2 * math.pi * i / n
            rr = r_p if (kn and (i + j) % 2 == 1) else r
            row.append(len(verts))
            verts.append((rr * math.cos(a), y, rr * math.sin(a)))
        grid.append(row)
    for j in range(len(rows) - 1):
        A, B = grid[j], grid[j + 1]
        for i in range(n):
            i1 = (i + 1) % n
            if (i + j) % 2 == 0:
                faces += [(A[i], A[i1], B[i1]), (A[i], B[i1], B[i])]
            else:
                faces += [(A[i], A[i1], B[i]), (A[i1], B[i1], B[i])]
    # close the ring with a plain bore (hidden inside the part it sits on)
    A, B = grid[0], grid[-1]
    faces += [(A[i], A[(i + 1) % n], B[(i + 1) % n], B[i]) for i in range(n)]
    return fix(bm_from(verts, faces))


def path_rect(hx, hz, c):
    return [(hx, -hz + c), (hx, hz - c), (hx - c, hz), (-hx + c, hz),
            (-hx, hz - c), (-hx, -hz + c), (-hx + c, -hz), (hx - c, -hz)]


def path_stadium(hl, r, n=10):
    pts = []
    for k in range(n + 1):
        a = -math.pi / 2 + math.pi * k / n
        pts.append((hl + r * math.cos(a), r * math.sin(a)))
    for k in range(n + 1):
        a = math.pi / 2 + math.pi * k / n
        pts.append((-hl + r * math.cos(a), r * math.sin(a)))
    return pts


def path_circle(r, n, cx=0.0, cy=0.0):
    return [(cx + r * math.cos(2 * math.pi * k / n), cy + r * math.sin(2 * math.pi * k / n)) for k in range(n)]


def hull2d(pts):
    pts = sorted(set((round(p[0], 9), round(p[1], 9)) for p in pts))

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, up = [], []
    for p in pts:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], p) <= 0:
            lo.pop()
        lo.append(p)
    for p in reversed(pts):
        while len(up) >= 2 and cross(up[-2], up[-1], p) <= 0:
            up.pop()
        up.append(p)
    return lo[:-1] + up[:-1]


def sweep(path, profile, M, closed=True):
    """Sweeps a profile [(o, h)] around a closed CCW path [(u, v)]: o = outward offset, h = height.
    Local point = (u, h, v), placed by M. Open profiles are capped at both ends."""
    n = len(path)
    mit = []
    for i in range(n):
        p0, p1, p2 = V(path[i - 1]), V(path[i]), V(path[(i + 1) % n])
        e1, e2 = (p1 - p0).normalized(), (p2 - p1).normalized()
        n1, n2 = V((e1.y, -e1.x)), V((e2.y, -e2.x))
        mit.append((n1 + n2) / (1.0 + n1.dot(n2)))
    verts, faces, rings = [], [], []
    for o, h in profile:
        ring = []
        for p, m in zip(path, mit):
            q = V(p) + m * o
            ring.append(len(verts))
            verts.append((q.x, h, q.y))
        rings.append(ring)
    k = len(rings)
    pairs = [(i, i + 1) for i in range(k - 1)] + ([(k - 1, 0)] if closed else [])
    for i, j in pairs:
        A, B = rings[i], rings[j]
        faces += [(A[t], A[(t + 1) % n], B[(t + 1) % n], B[t]) for t in range(n)]
    if not closed:
        faces += [tuple(rings[0]), tuple(rings[-1])]
    bm = tri(bm_from(verts, faces))
    return fix(xf(bm, M))


def extrude(outline, h0, h1, M, bev=0.0, segs=2):
    """Prism from a 2D outline [(u, v)] between heights h0 and h1 (local Y), placed by M."""
    n = len(outline)
    verts = [(u, h0, v) for u, v in outline] + [(u, h1, v) for u, v in outline]
    faces = [tuple(range(n)), tuple(range(n, 2 * n))]
    faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
    bm = fix(bm_from(verts, faces))
    if bev > 0:
        bm = bevel(bm, bev, segs)
    return fix(xf(tri(bm), M))


def box(lo, hi, bev=0.0, segs=2):
    (x0, y0, z0), (x1, y1, z1) = lo, hi
    verts = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
             (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    faces = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
    bm = fix(bm_from(verts, faces))
    return bevel(bm, bev, segs) if bev > 0 else bm


def hexa(corners, bev=0.0, segs=2):
    """Solid from 8 corners ordered like box(): bottom quad then top quad."""
    faces = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
    bm = fix(bm_from(corners, faces))
    return bevel(bm, bev, segs) if bev > 0 else bm


def tube(pts, r, seg=10):
    pts = [V(p) for p in pts]
    n = len(pts)
    tang = [(pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]).normalized() for i in range(n)]
    up = V((0, 1, 0)) if abs(tang[0].y) < 0.9 else V((1, 0, 0))
    nrm = (up - tang[0] * up.dot(tang[0])).normalized()
    verts, rings = [], []
    for i in range(n):
        t = tang[i]
        nrm = (nrm - t * nrm.dot(t)).normalized()
        b = t.cross(nrm)
        ring = []
        for k in range(seg):
            a = 2 * math.pi * k / seg
            ring.append(len(verts))
            verts.append(pts[i] + (nrm * math.cos(a) + b * math.sin(a)) * r)
        rings.append(ring)
    faces = []
    for i in range(n - 1):
        A, B = rings[i], rings[i + 1]
        faces += [(A[k], A[(k + 1) % seg], B[(k + 1) % seg], B[k]) for k in range(seg)]
    faces += [tuple(rings[0]), tuple(rings[-1])]
    return fix(tri(bm_from(verts, faces)))


def sphere(c, r, seg=16, rings=8):
    prof = [(r * math.sin(math.pi * i / rings), -r * math.cos(math.pi * i / rings)) for i in range(rings + 1)]
    return xf(lathe(prof, seg), T(c))


_tmp = []


def boolean(a, b, op="DIFFERENCE"):
    objs = []
    for nm, bm in (("_ba", a), ("_bb", b)):
        me = bpy.data.meshes.new(nm)
        bm.to_mesh(me)
        ob = bpy.data.objects.new(nm, me)
        bpy.context.scene.collection.objects.link(ob)
        objs.append(ob)
    mod = objs[0].modifiers.new("bool", "BOOLEAN")
    mod.operation = op
    mod.solver = "EXACT"
    mod.object = objs[1]
    deps = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(objs[0].evaluated_get(deps))
    out = bmesh.new()
    out.from_mesh(me)
    for ob in objs:
        m = ob.data
        bpy.data.objects.remove(ob)
        bpy.data.meshes.remove(m)
    bpy.data.meshes.remove(me)
    return fix(out)


def append(dst, src, mat_index):
    vmap = {v: dst.verts.new(v.co) for v in src.verts}
    for f in src.faces:
        try:
            nf = dst.faces.new([vmap[v] for v in f.verts])
            nf.material_index = mat_index
        except ValueError:
            pass


class Group:
    """Parts of one node, grouped by material slot."""

    def __init__(self):
        self.parts = {}

    def add(self, mat, *bms):
        self.parts.setdefault(mat, []).extend(bms)
        return self

    def transform(self, M):
        for lst in self.parts.values():
            for bm in lst:
                xf(bm, M)
        return self


ORIGINS = {}
ALL = []


def make_object(name, group, origin, parent, parent_origin):
    mats = list(group.parts.keys())
    bm = bmesh.new()
    for i, mat in enumerate(mats):
        for p in group.parts[mat]:
            append(bm, p, i)
    o = V(origin)
    for v in bm.verts:
        q = v.co - o
        v.co = lf.U(q.x, q.y, q.z)
    bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for mat in mats:
        me.materials.append(lf.get_material(mat))
    me.shade_smooth()
    me.set_sharp_from_angle(angle=math.radians(40))
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.parent = parent
    q = o - V(parent_origin)
    ob.location = lf.U(q.x, q.y, q.z)
    ORIGINS[name] = o
    ALL.append(ob)
    return ob


def pivot(name, parent, parent_origin, origin):
    q = V(origin) - V(parent_origin)
    e = lf.new_empty(name, parent, lf.U(q.x, q.y, q.z))
    e.empty_display_size = 0.01
    ORIGINS[name] = V(origin)
    return e


# ---------------------------------------------------------------- small reusable pieces
def screw_template(r=0.0016):
    head = lathe([(0, 0), (r, 0), (r, 0.00015), (r * 0.72, 0.00055), (0, 0.00075)], 8)
    slot = box((-r * 1.2, 0.00045, -0.00022), (r * 1.2, 0.001, 0.00022))
    return boolean(head, slot)


SCREW = None


def screw(pos, normal, spin, hint=(0, 1, 0)):
    n = V(normal)
    h = V(hint)
    if abs(n.dot(h.normalized())) > 0.9:
        h = V((1, 0, 0))
    return xf(copy(SCREW), frame(pos, n, h) @ Rot(spin, "Y"))


def spin_of(i):
    return (i * 67.0) % 180.0


# ---------------------------------------------------------------- box
def build_box():
    g = Group()
    # shell: one closed profile swept around the box: plinth ogee, walls, seam bead, rim, inner wall
    prof = [(-WALL, 0.0), (0.0030, 0.0), (0.0035, 0.0005), (0.0035, 0.0055), (0.0034, 0.0066),
            (0.0030, 0.0076), (0.0023, 0.0086), (0.0015, 0.0095), (0.0008, 0.0104), (0.0003, 0.0113),
            (0.0, 0.0125), (0.0, Y_SEAM - 0.0022), (0.0006, Y_SEAM - 0.0016), (0.0011, Y_SEAM - 0.0008),
            (0.0012, Y_SEAM), (0.0011, Y_SEAM + 0.0008), (0.0006, Y_SEAM + 0.0016), (0.0, Y_SEAM + 0.0022),
            (0.0, Y_RIM - 0.0009), (-0.0009, Y_RIM), (-WALL + 0.0009, Y_RIM), (-WALL, Y_RIM - 0.0009)]
    shell = sweep(path_rect(HX, HZ, 0.0008), prof, Matrix.Identity(4))
    # slot for the scrub wheel through the front wall and plinth
    shell = boolean(shell, box((WHEEL.x - 0.009, -0.001, -HZ - 0.01), (WHEEL.x + 0.009, 0.0865, -HZ + WALL + 0.0005)))
    # handle cups on both sides
    for s in (1, -1):
        cut = extrude(path_stadium(0.029, 0.0068, 10), -0.0055, 0.002,
                      frame((s * HX, HANDLE_Y, 0.0), (s, 0, 0), (0, 1, 0)))
        shell = boolean(shell, cut)
    g.add("Wood", shell)
    ix, iz = HX - WALL, HZ - WALL
    g.add("Wood", box((-ix, 0.0, -iz), (ix, 0.005, iz)), box((-ix, 0.0815, -iz), (ix, Y_FLOOR - FELT_T, iz)))
    # felt well: floor and wall lining
    g.add("Felt", box((-ix + FELT_T, Y_FLOOR - FELT_T, -iz + FELT_T), (ix - FELT_T, Y_FLOOR, iz - FELT_T)))
    g.add("Felt", sweep(path_rect(ix, iz, 0.0008),
                        [(0.0, Y_FLOOR - FELT_T), (-FELT_T, Y_FLOOR - FELT_T), (-FELT_T, Y_RIM - 0.0065),
                         (-FELT_T + 0.0006, Y_RIM - 0.006), (0.0, Y_RIM - 0.006)], Matrix.Identity(4)))

    # brass corner straps with screws, base and middle tiers
    L, t = 0.014, 0.0012
    k = 0
    for y0, y1 in ((0.0135, Y_SEAM - 0.0032), (Y_SEAM + 0.0032, Y_RIM - 0.0015)):
        for sx in (1, -1):
            for sz in (1, -1):
                outline = [(HX - L, HZ), (HX - L, HZ + t), (HX + t, HZ + t), (HX + t, HZ - L), (HX, HZ - L), (HX, HZ)]
                outline = [(sx * u, sz * v) for u, v in outline]
                if sx * sz < 0:
                    outline.reverse()
                g.add("Brass", extrude(outline, y0, y1, Matrix.Identity(4), bev=0.0004))
                for f in (0.18, 0.82):
                    y = y0 + (y1 - y0) * f
                    g.add("Brass", screw((sx * (HX + t), y, sz * (HZ - L / 2)), (sx, 0, 0), spin_of(k)))
                    g.add("Brass", screw((sx * (HX - L / 2), y, sz * (HZ + t)), (0, 0, sz), spin_of(k + 1)))
                    k += 2

    # flush drop handles: brass cup liner, cup floor, bail with pivot lugs
    for s in (1, -1):
        M = frame((s * HX, HANDLE_Y, 0.0), (s, 0, 0), (0, 1, 0))
        liner = [(0.0, 0.0008), (0.0, -0.0040), (0.0008, -0.0046), (0.0008, 0.0), (0.0040, 0.0),
                 (0.0040, 0.0008), (0.0032, 0.0013), (0.0004, 0.0013)]
        g.add("Brass", sweep(path_stadium(0.029, 0.0060, 10), liner, M))
        g.add("BrassDark", extrude(path_stadium(0.029, 0.0062, 10), -0.0050, -0.0040, M))
        # U-shaped bail in the cup: arms from the lugs near the top, grip bar along the bottom
        pts = [(-0.0255, 0.0030), (-0.0255, -0.0005), (-0.0248, -0.0025), (-0.0230, -0.0033),
               (0.0230, -0.0033), (0.0248, -0.0025), (0.0255, -0.0005), (0.0255, 0.0030)]
        local = [M @ V((u, -0.0022, v)) for u, v in pts]
        g.add("Brass", tube(local, 0.0017, 10))
        for u in (-0.0255, 0.0255):
            lug = xf(lathe([(0, -0.0025), (0.0016, -0.0025), (0.0016, 0.0025), (0, 0.0025)], 10),
                     M @ T((u, -0.0022, 0.0030)) @ Rot(90, "Z"))
            g.add("Brass", lug)

    # escutcheon with a keyhole
    M = frame((0.0, ESC_Y, -HZ), (0, 0, -1), (0, 1, 0))
    esc_outline = []
    for i in range(32):
        a = 2 * math.pi * i / 32
        w = 0.0068 * (1.0 - 0.18 * math.cos(2 * a))
        esc_outline.append((w * math.sin(a), 0.0105 * math.cos(a)))
    esc_outline = [(u, v) for u, v in reversed(esc_outline)]
    esc = extrude(hull2d(esc_outline), 0.0, 0.0010, M, bev=0.0004)
    hole = path_circle(0.0016, 16, 0.0, 0.0022)
    key_outline = hull2d(hole + [(-0.0007, -0.0048), (0.0007, -0.0048)])
    esc = boolean(esc, extrude(key_outline, -0.001, 0.003, M))
    g.add("Brass", esc)
    g.add("Enamel", extrude(key_outline, -0.0006, 0.0004, M))

    # hinges, box half: leaf on the back face, knuckles and pin on the axis
    for x in (-0.055, 0.055):
        Mb = frame((x, 0.0, HZ), (0, 0, 1), (0, 1, 0))
        g.add("Brass", extrude([(-0.016, Y_RIM - 0.017), (0.016, Y_RIM - 0.017), (0.016, Y_RIM - 0.0005),
                                (-0.016, Y_RIM - 0.0005)], 0.0, 0.0012, Mb, bev=0.0003))
        for i, u in enumerate((-0.0105, 0.0105)):
            g.add("Brass", screw((x + u, Y_RIM - 0.009, HZ + 0.0012), (0, 0, 1), spin_of(i + 5)))
        for a0, a1 in ((-0.016, -0.0058), (0.0058, 0.016)):
            g.add("Brass", xf(lathe([(0, a0), (0.0024, a0), (0.0028, a0 + 0.0004), (0.0028, a1 - 0.0004),
                                     (0.0024, a1), (0, a1)], 16), frame(HINGE + V((x, 0, 0)), (1, 0, 0), (0, 1, 0))))
        g.add("Brass", xf(lathe([(0, -0.0172), (0.0010, -0.0172), (0.0013, -0.0165), (0.0013, 0.0165),
                                 (0.0010, 0.0172), (0, 0.0172)], 10), frame(HINGE + V((x, 0, 0)), (1, 0, 0), (0, 1, 0))))

    # gimbal bearings on the side walls
    for s in (1, -1):
        wall = s * (HX - WALL - FELT_T)
        M = frame((wall, P.y, 0.0), (-s, 0, 0), (0, 1, 0))
        outline = [(-0.008, -0.013), (0.008, -0.013)] + [(0.008 * math.cos(math.pi * i / 10), 0.008 * math.sin(math.pi * i / 10)) for i in range(11)]
        g.add("Brass", extrude(hull2d(outline), 0.0, 0.0045, M, bev=0.0005))
        g.add("Brass", xf(lathe([(0, 0.004), (0.0032, 0.004), (0.0032, 0.0052), (0.0026, 0.0058), (0, 0.0058)], 16), M))
        for u in (-0.0045, 0.0045):
            g.add("Brass", screw(M @ V((u, 0.0045, -0.0095)), V((-s, 0, 0)), spin_of(int(u * 1e4) + s)))
    # gimbal lock lever on the left rim
    lx = -(HX - WALL / 2)
    g.add("Brass", xf(lathe([(0, 0), (0.0032, 0), (0.0032, 0.0008), (0.0026, 0.0012), (0, 0.0012)], 16), T((lx, Y_RIM, 0.028))))
    arm = hexa([(lx - 0.0015, Y_RIM + 0.0008, 0.028), (lx + 0.0015, Y_RIM + 0.0008, 0.028),
                (lx + 0.0011, Y_RIM + 0.0008, 0.006), (lx - 0.0011, Y_RIM + 0.0008, 0.006),
                (lx - 0.0015, Y_RIM + 0.0020, 0.028), (lx + 0.0015, Y_RIM + 0.0020, 0.028),
                (lx + 0.0011, Y_RIM + 0.0020, 0.006), (lx - 0.0011, Y_RIM + 0.0020, 0.006)], bev=0.0003)
    g.add("Brass", arm, sphere((lx, Y_RIM + 0.0022, 0.005), 0.0022, 12, 6))
    g.add("Brass", screw((lx, Y_RIM + 0.0020, 0.028), (0, 1, 0), 30.0, hint=(0, 0, 1)))

    # scrub wheel mount: two pillow blocks on flanges, steel axle, hex nuts with acorn caps
    for x0, x1, fx0, fx1 in ((WHEEL.x - 0.0145, WHEEL.x - 0.0095, WHEEL.x - 0.0160, WHEEL.x - 0.0090),
                             (WHEEL.x + 0.0095, WHEEL.x + 0.0145, WHEEL.x + 0.0090, WHEEL.x + 0.0160)):
        prof = path_circle(0.0062, 20, WHEEL.z, WHEEL.y) + [(-HZ, WHEEL.y - 0.012), (-HZ, WHEEL.y + 0.012)]
        g.add("Brass", extrude(hull2d(prof), x0, x1, frame((0, 0, 0), (1, 0, 0), (0, 1, 0)), bev=0.0005))
        g.add("Brass", box((fx0, WHEEL.y - 0.016, -HZ - 0.0012), (fx1, WHEEL.y + 0.016, -HZ), bev=0.0003))
        fxm = 0.5 * (fx0 + fx1)
        for dy in (-0.0128, 0.0128):
            g.add("Brass", screw((fxm, WHEEL.y + dy, -HZ - 0.0012), (0, 0, -1), spin_of(int(dy * 1e4) + int(fxm * 1e3))))
    Ma = frame(WHEEL, (1, 0, 0), (0, 1, 0))
    g.add("Steel", xf(lathe([(0, -0.0170), (0.0022, -0.0170), (0.0022, 0.0170), (0, 0.0170)], 16), Ma))
    for s in (1, -1):
        nut = lathe([(0, 0.0), (0.0036, 0.0), (0.0042, 0.0004), (0.0042, 0.0021), (0.0036, 0.0025), (0, 0.0025)], 6)
        acorn = lathe([(0, 0.0024), (0.0030, 0.0024)] + [(0.0030 * math.cos(math.pi / 2 * i / 4), 0.0028 + 0.0028 * math.sin(math.pi / 2 * i / 4)) for i in range(5)], 16)
        Mn = frame(WHEEL + V((s * 0.0145, 0, 0)), (s, 0, 0), (0, 1, 0))
        g.add("Brass", xf(nut, Mn), xf(acorn, Mn))

    # error knob rosette (static)
    Mk = frame(KNOB + V((0, 0, 0.0015)), (0, 0, -1), (0, 1, 0))
    g.add("Brass", xf(lathe([(0, 0), (0.0132, 0), (0.0132, 0.0005), (0.0127, 0.0010), (0.0110, 0.0011),
                             (0.0100, 0.0015), (0, 0.0015)], 48), Mk))
    g.add("Enamel", xf(box((-0.0005, 0.0009, 0.0112), (0.0005, 0.00125, 0.0126)), Mk))   # index mark at 12
    return g


# ---------------------------------------------------------------- lid (built closed, rotated open)
def build_lid():
    g = Group()
    prof = [(-0.016, LID_TOP + 0.0010), (-0.0150, LID_TOP + 0.0010), (-0.0136, LID_TOP), (-0.0022, LID_TOP),
            (-0.0010, LID_TOP - 0.0004), (-0.0003, LID_TOP - 0.0012), (0.0, LID_TOP - 0.0024),
            (0.0, Y_RIM + 0.0045), (0.0008, Y_RIM + 0.0038), (0.0013, Y_RIM + 0.0028), (0.0013, Y_RIM + 0.0014),
            (0.0006, Y_RIM + 0.0004), (-0.0004, Y_RIM), (-0.0088, Y_RIM), (-0.0095, Y_RIM + 0.0007),
            (-0.0095, 0.179)]
    g.add("Wood", sweep(path_rect(HX, HZ, 0.0008), prof, Matrix.Identity(4), closed=False))
    tx, tz = HX - 0.0095, HZ - 0.0095
    g.add("Felt", box((-tx, 0.1772, -tz), (tx, 0.1792, tz)))
    # blank rating certificate with brass pins
    g.add("Paper", box((-0.045, 0.1769, -0.068), (0.045, 0.1772, -0.008), bev=0.0001, segs=1))
    for x in (-0.041, 0.041):
        for z in (-0.064, -0.012):
            g.add("Brass", screw((x, 0.1769, z), (0, -1, 0), 0.0, hint=(0, 0, 1)))
    # winding key held in two clips
    ky, kz = 0.1772 - 0.0030, 0.034
    Mk = frame((0.0, ky, kz), (1, 0, 0), (0, 1, 0))
    g.add("Brass", xf(lathe([(0, -0.030), (0.0022, -0.030), (0.0027, -0.0295), (0.0027, -0.008), (0.0035, -0.007),
                             (0.0035, -0.0045), (0.0026, -0.0035), (0.0021, 0.006), (0, 0.006)], 16), Mk))
    g.add("Steel", xf(lathe([(0, -0.0303), (0.0013, -0.0303), (0.0013, -0.0298), (0, -0.0298)], 4), Mk))
    bow = []
    for i in range(28):
        a = 2 * math.pi * i / 28
        bow.append((0.0175 + 0.0125 * math.cos(a), 0.0110 * math.sin(a) * (1.0 - 0.25 * math.cos(a) ** 2)))
    bow_bm = extrude(bow, -0.0012, 0.0012, frame((0.0, ky, kz), (0, 1, 0), (0, 0, 1)), bev=0.0005)
    bow_bm = boolean(bow_bm, extrude(path_circle(0.0042, 16, 0.020, 0.0), -0.003, 0.003, frame((0.0, ky, kz), (0, 1, 0), (0, 0, 1))))
    g.add("Brass", bow_bm)
    for x in (-0.022, -0.012):
        pts = [(x, 0.1772, kz + 0.0055), (x, ky + 0.0004, kz + 0.0038)]
        for i in range(1, 8):
            a = math.pi * i / 8
            pts.append((x, ky - 0.0033 * math.sin(a), kz + 0.0036 * math.cos(a)))
        pts += [(x, ky + 0.0004, kz - 0.0038), (x, 0.1772, kz - 0.0055)]
        g.add("Brass", tube(pts, 0.0007, 8))
    # corner straps and lock plate
    L, t = 0.012, 0.0012
    for sx in (1, -1):
        for sz in (1, -1):
            outline = [(HX - L, HZ), (HX - L, HZ + t), (HX + t, HZ + t), (HX + t, HZ - L), (HX, HZ - L), (HX, HZ)]
            outline = [(sx * u, sz * v) for u, v in outline]
            if sx * sz < 0:
                outline.reverse()
            g.add("Brass", extrude(outline, Y_RIM + 0.0040, LID_TOP - 0.0026, Matrix.Identity(4), bev=0.0004))
            yc = 0.5 * (Y_RIM + LID_TOP) + 0.001
            g.add("Brass", screw((sx * (HX + t), yc, sz * (HZ - L / 2)), (sx, 0, 0), 40.0 + 30 * sx))
            g.add("Brass", screw((sx * (HX - L / 2), yc, sz * (HZ + t)), (0, 0, sz), 100.0 + 20 * sz))
    Ml = frame((0.0, 0.1715, -HZ), (0, 0, -1), (0, 1, 0))
    g.add("Brass", extrude([(-0.008, -0.006), (0.008, -0.006), (0.008, 0.006), (-0.008, 0.006)], 0, 0.0010, Ml, bev=0.0004))
    g.add("Enamel", extrude([(-0.0035, -0.0025), (0.0035, -0.0025), (0.0035, -0.0008), (-0.0035, -0.0008)], 0.0006, 0.00115, Ml))
    # hinge leaves on the lid's back wall
    for x in (-0.055, 0.055):
        Mb = frame((x, 0.0, HZ), (0, 0, 1), (0, 1, 0))
        g.add("Brass", extrude([(-0.0055, Y_RIM + 0.0005), (0.0055, Y_RIM + 0.0005), (0.0055, Y_RIM + 0.016),
                                (-0.0055, Y_RIM + 0.016)], 0.0, 0.0012, Mb, bev=0.0003))
        g.add("Brass", xf(lathe([(0, -0.0056), (0.0024, -0.0056), (0.0028, -0.0052), (0.0028, 0.0052),
                                 (0.0024, 0.0056), (0, 0.0056)], 16), frame(HINGE + V((x, 0, 0)), (1, 0, 0), (0, 1, 0))))
    # open it: right-handed rotation about +X through the hinge axis (= Unity Euler(+92, 0, 0))
    g.transform(T(HINGE) @ Rot(LID_OPEN, "X") @ T(-HINGE))
    return g


# ---------------------------------------------------------------- gimbal ring, bowl, dial, crystal
def build_ring():
    g = Group()
    prof = [(0.0645, -0.0045), (0.0705, -0.0045), (0.0710, -0.0040), (0.0710, 0.0040), (0.0705, 0.0045),
            (0.0645, 0.0045), (0.0640, 0.0040), (0.0640, -0.0040)]
    g.add("Brass", xf(lathe(prof, 72, closed=True), T(P)))
    for s in (1, -1):
        Mx = frame(P, (s, 0, 0), (0, 1, 0))
        g.add("Brass", xf(lathe([(0, 0.0700), (0.0042, 0.0700), (0.0042, 0.0732), (0.0036, 0.0738), (0, 0.0738)], 16), Mx))
        g.add("Steel", xf(lathe([(0, 0.0735), (0.0012, 0.0735), (0.0012, 0.0785), (0, 0.0785)], 10), Mx))
        Mz = frame(P, (0, 0, s), (0, 1, 0))
        g.add("Brass", xf(lathe([(0, 0.0650), (0.0036, 0.0650), (0.0036, 0.0627), (0.0031, 0.0622), (0, 0.0622)], 16), Mz))
        g.add("Steel", xf(lathe([(0, 0.0590), (0.0012, 0.0590), (0.0012, 0.0625), (0, 0.0625)], 10), Mz))
    return g


def build_bowl():
    g = Group()
    curve = [(0.0578 * math.cos(math.radians(a)), -0.0060 - 0.0353 * math.sin(math.radians(a)))
             for a in (0, 8, 17, 27, 38, 50, 62, 75)]
    prof = [(0, 0.0055), (0.0575, 0.0055), (0.0580, 0.0050), (0.0580, -0.0032), (0.0586, -0.0039),
            (0.0586, -0.0051)] + curve + [(0.0160, -0.0420), (0.0160, -0.0445), (0.0145, -0.0460), (0, -0.0462)]
    g.add("Brass", xf(lathe(prof, SEG), T(P)))
    for s in (1, -1):
        g.add("Brass", xf(lathe([(0, 0.0560), (0.0034, 0.0560), (0.0034, 0.0596), (0.0029, 0.0601), (0, 0.0601)], 16),
                          frame(P, (0, 0, s), (0, 1, 0))))
    # bezel with knurled band
    bz = [(0.0536, 0.0115), (0.0536, 0.0124), (0.0545, 0.0136), (0.0560, 0.0142), (0.0580, 0.0140),
          (0.0591, 0.0133), (0.0593, 0.0125), (0.0593, 0.0070), (0.0588, 0.0058), (0.0560, 0.0056),
          (0.0548, 0.0064), (0.0546, 0.0100), (0.0538, 0.0108)]
    g.add("Brass", xf(lathe(bz, 96, closed=True), T(P)))
    g.add("Brass", xf(knurl(0.0598, 0.0604, 0.0071, 0.0126, 180, 3, 0.0005), T(P)))
    # dial disc with sunk subdial and date window
    d = DIAL_UP
    # dense rings so the baked vertex AO does not smear across long triangles after the cuts
    rings = [(0.003 * i, d) for i in range(1, 18)]
    dial = lathe([(0, d)] + rings + [(DIAL_R - 0.0004, d), (DIAL_R, d - 0.0004), (DIAL_R, d - 0.0010), (0, d - 0.0010)], 96)
    sub = lathe([(0, d + 0.0005), (SUB_R, d + 0.0005), (SUB_R - 0.0005, d - SUB_DEPTH), (0, d - SUB_DEPTH)], 64)
    dial = boolean(dial, xf(sub, T((0, 0, SUB_Z))))
    dial = boolean(dial, box((-WIN_HX, d - 0.002, WIN_Z - WIN_HZ), (WIN_HX, d + 0.001, WIN_Z + WIN_HZ)))
    g.add("DialWhite", xf(dial, T(P)))
    g.add("DialWhite", xf(box((-WIN_HX - 0.0036, d - WIN_BACK - 0.0005, WIN_Z - WIN_HZ - 0.0024),
                              (WIN_HX + 0.0036, d - WIN_BACK, WIN_Z + WIN_HZ + 0.0024)), T(P)))
    frame_prof = [(-0.0004, -0.0012), (0.0, -0.0012), (0.0, 0.0), (0.0016, 0.0), (0.0016, 0.00008),
                  (0.0013, 0.00016), (0.0001, 0.00016), (-0.0004, -0.0002)]
    g.add("Brass", sweep(path_rect(WIN_HX, WIN_HZ, 0.0003), frame_prof, T(P + V((0, d, WIN_Z)))))
    return g


# Roman glyphs as stroke polygons [(u, v)], u across, v up, baseline v = 0, centred on u = 0. Thick/thin strokes
# and bracket-less serifs, as engraved on a chronometer dial. Returns (polygons, advance width).
NUM_H, NUM_T1, NUM_T2, NUM_SH = 0.0075, 0.0013, 0.00055, 0.00045


def glyph(ch):
    H, t1, t2, sh = NUM_H, NUM_T1, NUM_T2, NUM_SH

    def rect(u0, v0, u1, v1):
        return [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
    if ch == "I":
        s = 0.0012
        return [rect(-t1 / 2, 0, t1 / 2, H), rect(-s, 0, s, sh), rect(-s, H - sh, s, H)], 2 * s
    W = 0.0054
    if ch == "V":
        polys = [[(-W / 2, H), (-W / 2 + t1, H), (t1 / 2, 0), (-t1 / 2, 0)],
                 [(W / 2 - t2, H), (W / 2, H), (t2 / 2, 0), (-t2 / 2, 0)],
                 rect(-W / 2 - 0.0007, H - sh, -W / 2 + t1 + 0.0007, H),
                 rect(W / 2 - t2 - 0.0007, H - sh, W / 2 + 0.0007, H)]
        return polys, W + 0.0014
    if ch == "X":
        polys = [[(-W / 2, H), (-W / 2 + t1, H), (W / 2, 0), (W / 2 - t1, 0)],
                 [(W / 2 - t2, H), (W / 2, H), (-W / 2 + t2, 0), (-W / 2, 0)]]
        for u0, u1 in ((-W / 2 - 0.0006, -W / 2 + t1 + 0.0004), (W / 2 - t2 - 0.0005, W / 2 + 0.0006)):
            polys.append(rect(u0, H - sh, u1, H))
        for u0, u1 in ((-W / 2 - 0.0006, -W / 2 + t2 + 0.0005), (W / 2 - t1 - 0.0004, W / 2 + 0.0006)):
            polys.append(rect(u0, 0, u1, sh))
        return polys, W + 0.0012
    raise ValueError(ch)


def roman_numeral(text, M, h0, h1, gap=0.0007):
    """Extruded Roman numeral text, centred on the local origin of M (local x across, z up the glyph)."""
    parts, total = [], 0.0
    for ch in text:
        polys, w = glyph(ch)
        parts.append((polys, w))
        total += w
    total += gap * (len(text) - 1)
    out, u = [], -total / 2
    for polys, w in parts:
        c = u + w / 2
        for poly in polys:
            out.append(extrude([(p[0] + c, p[1]) for p in poly], h0, h1, M))
        u += w + gap
    return out


def ring_line(r, w, h0, h1, M, seg=144):
    return xf(lathe([(r - w / 2, h0), (r + w / 2, h0), (r + w / 2, h1), (r - w / 2, h1)], seg, closed=True), M)


def build_dial_marks():
    """Engraved black markings on the enamel dial, raised 0.1 mm: railway minute track with 60 divisions (bold
    every five), radial Roman hours with IIII, and the 24-hour subdial ring. Sized for a Quest 3 at about 1 m."""
    g = Group()
    d = DIAL_UP
    h0, h1 = d - 0.0002, d + 0.0001
    M = T(P)
    g.add("Enamel", ring_line(0.0515, 0.0005, h0, h1, M), ring_line(0.0470, 0.0005, h0, h1, M))
    for i in range(60):
        a = math.radians(6 * i)
        up, right = V((math.sin(a), 0, math.cos(a))), V((math.cos(a), 0, -math.sin(a)))
        five = i % 5 == 0
        w = 0.0014 if five else 0.0007
        r0 = 0.0455 if five else 0.0470
        Mt = T(P) @ frame((0, 0, 0), (0, 1, 0), up)
        g.add("Enamel", extrude([(-w / 2, r0), (w / 2, r0), (w / 2, 0.0515), (-w / 2, 0.0515)], h0, h1, Mt))
    names = ["XII", "I", "II", "III", "IIII", "V", "VI", "VII", "VIII", "IX", "X", "XI"]
    for h, text in enumerate(names):
        a = math.radians(30 * h)
        up = V((math.sin(a), 0, math.cos(a)))
        Mn = T(P) @ frame(up * 0.0374, (0, 1, 0), up)
        g.add("Enamel", *roman_numeral(text, Mn, h0, h1))
    # 24-hour subdial on the sunk floor: ring and 24 ticks, bold at 0, 6, 12, 18
    fs = d - SUB_DEPTH
    Ms = T(P + V((0, 0, SUB_Z)))
    g.add("Enamel", ring_line(0.0113, 0.0004, fs - 0.0002, fs + 0.0001, Ms, 96))
    for i in range(24):
        a = math.radians(15 * i)
        up = V((math.sin(a), 0, math.cos(a)))
        bold = i % 6 == 0
        w, r0 = (0.0009, 0.0078) if bold else (0.0004, 0.0093)
        Mt = Ms @ frame((0, 0, 0), (0, 1, 0), up)
        g.add("Enamel", extrude([(-w / 2, r0), (w / 2, r0), (w / 2, 0.0113), (-w / 2, 0.0113)], fs - 0.0002, fs + 0.0001, Mt))
    return g


def build_crystal():
    prof = [(0, 0.0137), (0.015, 0.01362), (0.030, 0.0133), (0.042, 0.0128), (0.0505, 0.0124), (0.0540, 0.0122),
            (0.0540, 0.0116), (0.0505, 0.0118), (0.042, 0.0122), (0.030, 0.0127), (0.015, 0.01295), (0, 0.0130)]
    return Group().add("Glass", xf(lathe(prof, 64), T(P)))


def catmull(ctrl, steps=4):
    out = []
    pts = [ctrl[0]] + ctrl + [ctrl[-1]]
    for i in range(1, len(pts) - 2):
        p0, p1, p2, p3 = (V(p) for p in pts[i - 1:i + 3])
        for s in range(steps):
            t = s / steps
            out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                              + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
    out.append(V(ctrl[-1]))
    return out


def hand(ctrl, h0, h1, collet_r, c0, c1, centre, cap=0.0):
    """ctrl [(z along the hand, half width)] from tail to tip; heights above the pivot plane."""
    pts = catmull(ctrl)
    right = [(max(p.y, 0.0), p.x) for p in pts]
    outline = [(u, v) for u, v in right if u > 1e-6]
    outline = [(0.0, pts[0].x)] + outline + [(0.0, pts[-1].x)] + [(-u, v) for u, v in reversed(outline)]
    # outline is (u = x, v = z); make it CCW
    area = sum(outline[i][0] * outline[(i + 1) % len(outline)][1] - outline[(i + 1) % len(outline)][0] * outline[i][1]
               for i in range(len(outline)))
    if area < 0:
        outline.reverse()
    g = Group()
    g.add("Enamel", extrude(outline, h0, h1, T(centre)))
    prof = [(0, c0), (collet_r, c0), (collet_r, c1 - 0.00008), (collet_r - 0.00015, c1)]
    if cap > 0:
        prof += [(collet_r * 0.6, c1 + cap * 0.7), (0, c1 + cap)]
    else:
        prof += [(0, c1)]
    g.add("Enamel", xf(lathe(prof, 16), T(centre)))
    return g


# ---------------------------------------------------------------- controls
def build_wheel():
    g = Group()
    M = frame(WHEEL, (1, 0, 0), (0, 1, 0))
    g.add("BrassDark", xf(knurl(0.0392, 0.0400, -0.0078, 0.0078, 144, 7, 0.0010), M))
    g.add("Brass", xf(lathe([(0.0282, -0.0045), (0.0318, -0.0058), (0.0318, 0.0058), (0.0282, 0.0045)], SEG, closed=True), M))
    g.add("Brass", xf(lathe([(0, -0.0085), (0.0058, -0.0085), (0.0066, -0.0079), (0.0068, -0.0066), (0.0092, -0.0058),
                             (0.0092, 0.0058), (0.0068, 0.0066), (0.0066, 0.0079), (0.0058, 0.0085), (0, 0.0085)], 32), M))
    for k in range(5):
        a = 2 * math.pi * k / 5 + math.pi / 2
        d = V((math.cos(a), 0, math.sin(a)))
        tg = V((-math.sin(a), 0, math.cos(a)))
        c = []
        for y in (-0.0024, 0.0024):
            c += [d * 0.0080 - tg * 0.0036 + V((0, y, 0)), d * 0.0292 - tg * 0.0024 + V((0, y, 0)),
                  d * 0.0292 + tg * 0.0024 + V((0, y, 0)), d * 0.0080 + tg * 0.0036 + V((0, y, 0))]
        g.add("Brass", xf(hexa(c, bev=0.0008, segs=2), M))
    return g


def build_lever_plate():
    M = frame(LEVER + V((0, 0, 0.0012)), (0, 0, -1), (0, 1, 0))
    pts = path_circle(0.0085, 24)
    for i in range(17):
        a = math.radians(-40 + 80 * i / 16)
        pts.append((-0.031 * math.sin(a), 0.031 * math.cos(a)))
    g = Group()
    g.add("Brass", extrude(hull2d(pts), 0.0, 0.0012, M, bev=0.0004))
    for a in (-37.0, 37.0):
        r = 0.0255
        p = M @ V((-r * math.sin(math.radians(a)), 0.0012, r * math.cos(math.radians(a))))
        g.add("Brass", screw(p, (0, 0, -1), 20.0 + a))
    return g


def build_lever():
    g = Group()
    M = frame(LEVER, (0, 0, -1), (0, 1, 0))          # local x = +X, y = out of the face, z = +Y
    g.add("Brass", xf(lathe([(0, 0.0), (0.0052, 0.0), (0.0055, 0.0003), (0.0055, 0.0018), (0.0050, 0.0023),
                             (0, 0.0023)], 32), M))
    g.add("Steel", xf(lathe([(0, 0.0022), (0.0021, 0.0022), (0.0019, 0.0030), (0.0012, 0.0035), (0, 0.0036)], 16), M))
    arm = []
    for h in (0.0003, 0.0021):
        arm += [(-0.0021, h, 0.002), (0.0021, h, 0.002), (0.0013, h + 0.0040, 0.0335), (-0.0013, h + 0.0040, 0.0335)]
    g.add("Brass", xf(hexa(arm, bev=0.0005), M))
    tip = V((0, 0.0068, 0.0400))
    neck = V((0, 0.0052, 0.0320))
    g.add("Brass", xf(lathe([(0, 0.0), (0.0016, 0.0), (0.0024, 0.0050), (0, 0.0060)], 16),
                      M @ frame(neck, tip - neck, (1, 0, 0))))
    g.add("Brass", xf(sphere(tip, 0.0055, 20, 10), M))
    # lean to RUN: Unity Euler(0, 0, +25) about the pivot (tip toward -X)
    g.transform(T(LEVER) @ Rot(LEVER_RUN, "Z") @ T(-LEVER))
    return g


def build_knob():
    g = Group()
    M = frame(KNOB, (0, 0, -1), (0, 1, 0))
    g.add("Brass", xf(lathe([(0, 0.0), (0.0040, 0.0), (0.0040, 0.0036), (0.0080, 0.0040), (0.0093, 0.0050),
                             (0.0093, 0.0140), (0.0089, 0.0146), (0.0079, 0.0150), (0.0040, 0.01515), (0, 0.0152)], 32), M))
    g.add("BrassDark", xf(knurl(0.0104, 0.0110, 0.0052, 0.0138, 48, 5, 0.0006), M))
    g.add("Enamel", xf(box((-0.0005, 0.0147, 0.0020), (0.0005, 0.01535, 0.0084)), M))
    return g


# ---------------------------------------------------------------- assemble
def main():
    global SCREW
    lf.reset_scene()
    SCREW = screw_template()
    O = V((0, 0, 0))
    root = lf.new_empty("Chronometer")
    ORIGINS["Chronometer"] = O
    make_object("Box", build_box(), O, root, O)
    make_object("Lid", build_lid(), HINGE, root, O)
    make_object("LeverPlate", build_lever_plate(), LEVER, root, O)

    gp = pivot("GimbalPivot", root, O, P)
    ring = make_object("GimbalRing", build_ring(), P, gp, P)
    bp = pivot("BowlPivot", ring, P, P)
    bowl = make_object("Bowl", build_bowl(), P, bp, P)
    # the dial markings are their own object until the AO bake is done, then joined into the bowl
    marks = make_object("DialMarks", build_dial_marks(), P, bp, P)
    make_object("Crystal", build_crystal(), P, bowl, P)
    dc = P + V((0, DIAL_UP, 0))
    sc = P + V((0, DIAL_UP - SUB_DEPTH, SUB_Z))
    pivot("DialCentre", bowl, P, dc)
    pivot("Sub24Centre", bowl, P, sc)
    pivot("DateWindow", bowl, P, P + V((0, DIAL_UP, WIN_Z)))
    hands = {
        "Hour": ([(-0.0060, 0.0), (-0.0057, 0.0009), (-0.0045, 0.0011), (0.0, 0.0009), (0.0180, 0.0007),
                  (0.0205, 0.0019), (0.0235, 0.0027), (0.0262, 0.0024), (0.0288, 0.0012), (0.0308, 0.0004),
                  (0.0320, 0.0)], 0.0005, 0.0008, 0.0024, 0.00002, 0.0008, dc, 0.0),
        "Minute": ([(-0.0090, 0.0), (-0.0087, 0.0008), (-0.0070, 0.0009), (0.0, 0.0007), (0.0360, 0.00045),
                    (0.0390, 0.0013), (0.0410, 0.0015), (0.0430, 0.0008), (0.0455, 0.00025), (0.0470, 0.0)],
                   0.0011, 0.0014, 0.0017, 0.00082, 0.0014, dc, 0.0),
        "Second": ([(-0.0130, 0.0), (-0.0127, 0.0012), (-0.0117, 0.0018), (-0.0102, 0.0019), (-0.0087, 0.0015),
                    (-0.0076, 0.0004), (0.0, 0.0004), (0.0480, 0.00014), (0.0495, 0.0)],
                   0.0017, 0.0020, 0.0010, 0.00142, 0.0022, dc, 0.0003),
        "Hour24": ([(-0.0030, 0.0), (-0.0028, 0.0006), (0.0, 0.0005), (0.0062, 0.0004), (0.0077, 0.0012),
                    (0.0091, 0.0008), (0.0105, 0.0)], 0.0001, 0.0004, 0.0012, 0.00002, 0.0004, sc, 0.0),
    }
    for name, (ctrl, h0, h1, cr, c0, c1, centre, cap) in hands.items():
        pv = pivot(name + "Pivot", bowl, P, centre)
        make_object(name + "Hand", hand([(z, w) for z, w in ctrl], h0, h1, cr, c0, c1, centre, cap), centre, pv, centre)

    wp = pivot("WheelPivot", root, O, WHEEL)
    make_object("ScrubWheel", build_wheel(), WHEEL, wp, WHEEL)
    lp = pivot("LeverPivot", root, O, LEVER)
    make_object("RunLever", build_lever(), LEVER, lp, LEVER)
    kp = pivot("ErrorKnobPivot", root, O, KNOB)
    make_object("ErrorKnob", build_knob(), KNOB, kp, KNOB)

    bpy.context.view_layer.update()
    for ob in ALL:
        print(f"[chrono]   {ob.name:12s} {lf.triangle_count([ob]):6d} tris")
    # extents in the Unity frame
    lo, hi = V((1e9,) * 3), V((-1e9,) * 3)
    for ob in ALL:
        for c in ob.bound_box:
            w = ob.matrix_world @ V(c)
            u = V((-w.x, w.z, -w.y))
            lo = V((min(lo[i], u[i]) for i in range(3)))
            hi = V((max(hi[i], u[i]) for i in range(3)))
    print(f"[chrono] extents x [{lo.x:.4f}, {hi.x:.4f}]  y [{lo.y:.4f}, {hi.y:.4f}]  z [{lo.z:.4f}, {hi.z:.4f}]")
    if lo.x < -0.12 or hi.x > 0.15 or lo.z < -0.13 or hi.z > 0.12:
        raise SystemExit("[chrono] footprint outside x [-0.12, 0.15], z [-0.13, 0.12]")
    print(f"[chrono] triangles {lf.triangle_count(ALL)}")

    # AO: moving parts that sweep across other parts (hands, lever) and the glass do not occlude the bake, nor do the
    # dial markings (raised 0.1 mm, they would leave grey smudges on the dial's vertex AO beside every numeral)
    movers = [o for o in ALL if o.name.endswith("Hand") or o.name in ("RunLever", "Crystal", "DialMarks")]
    for o in movers:
        o.hide_render = True
    lf.bake_ao([o for o in ALL if o not in movers], samples=48, distance=0.05)
    for o in movers:
        o.hide_render = False
    lf.bake_ao(movers, samples=48, distance=0.05)
    bpy.ops.object.select_all(action="DESELECT")
    marks.select_set(True)
    bowl.select_set(True)
    bpy.context.view_layer.objects.active = bowl
    bpy.ops.object.join()
    ALL.remove(marks)
    lf.export("Chronometer", root)

    if "--no-preview" in lf.script_args():
        return
    # preview pose 10:08:37, 24h hand at 22h (Unity +a clockwise from above = Blender -a about Z)
    pose = {"HourPivot": 30 * (10 + 8 / 60 + 37 / 3600), "MinutePivot": 6 * (8 + 37 / 60), "SecondPivot": 6 * 37,
            "Hour24Pivot": 15 * (22 + 8 / 60)}
    for name, a in pose.items():
        bpy.data.objects[name].rotation_euler = (0, 0, -math.radians(a))
    d = (0.0, YD, 0.0)
    lf.preview("chronometer", [
        ("eye", (-0.44, 0.68, -0.70), d, 85),
        ("eye-tele", (-0.44, 0.68, -0.70), d, 300),
        ("beauty", (-0.30, 0.30, -0.42), (0.0, 0.10, 0.0), 50),
        ("top", (0.0, 0.50, -0.03), d, 85),
        ("controls", (-0.10, 0.13, -0.30), (0.045, 0.07, -0.09), 50),
    ])
    for name in ("Box", "Lid", "LeverPlate", "RunLever", "ErrorKnob", "ScrubWheel"):
        bpy.data.objects[name].hide_render = True
    lf.preview("chronometer", [("gimbal", (-0.30, 0.20, -0.24), (0.0, 0.12, 0.0), 70)])


main()
