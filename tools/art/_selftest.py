import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
import lf_common as lf
lf.reset_scene()
root = lf.new_empty("AxisTest")
def box(name, centre, size, mat):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=lf.U(*centre))
    o = bpy.context.active_object; o.name = name
    s = lf.U(*size); o.scale = (abs(s.x), abs(s.y), abs(s.z)); o.parent = root
    bpy.ops.object.transform_apply(scale=True)
    m = o.modifiers.new("Bevel", "BEVEL"); m.width = 0.004; m.segments = 2
    lf.assign(o, mat); return o
box("Base", (0, 0.01, 0), (0.3, 0.02, 0.3), "Wood")
box("PlusX", (0.1, 0.04, 0), (0.1, 0.04, 0.02), "Brass")
box("PlusY", (0, 0.10, 0), (0.02, 0.16, 0.02), "Enamel")
box("PlusZ", (0, 0.04, 0.12), (0.02, 0.04, 0.06), "Paint")
pivot = lf.new_empty("Pivot", root, lf.U(0.1, 0.06, 0.1))
lf.apply_modifiers(lf.descendants(root))
lf.bake_ao([o for o in lf.descendants(root) if o.type == "MESH"], samples=16)
if "--no-preview" not in lf.script_args():
    lf.preview("axistest", [("a", (0.5, 0.4, -0.5), (0, 0.05, 0), 50)], resolution=(800, 600), samples=16)
lf.export("AxisTest", root)
