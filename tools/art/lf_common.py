"""Shared helpers for the Landfall instrument model scripts (Blender batch Python only).

Each model script (tools/art/<name>.py) builds its objects from code, then calls export() and preview().
Run through tools/art/build.sh, never by hand-editing a .blend.

Axes. Model scripts think in the Unity frame of the finished prefab (+X right, +Y up, +Z forward,
left-handed, metres). U(x, y, z) converts a Unity-frame point to Blender coordinates; the FBX export
below is set up so the imported prefab has an identity root and those same Unity coordinates.
    Unity (x, y, z)  ==  Blender (-x, -z, y)
A rotation of +a degrees about Unity +Y (clockwise seen from above) is -a about Blender +Z; about Unity +X it
is -a about Blender -X; about Unity +Z it is -a about Blender -Y. Pivots may be rotated and nested freely:
Landfall.Editor.InstrumentModelImporter re-expresses every node's frame in the Unity frame on import, so a
pivot's local axes in Unity are U()'s axes rotated by the pivot's rotation.

Materials. Slot names are the contract with Unity: the importer maps each slot name to the shared
material asset of the same name. Use get_material(name) with a name from PALETTE only. The colours here
are only for Blender preview renders.

Vertex colour. bake_ao() writes ambient occlusion into the colour attribute "Col" (white = open);
the Unity shader multiplies ambient light by it. There are no real-time shadows, so this is what
grounds the models.
"""
import math
import os
import sys

import bpy
from mathutils import Vector

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MODEL_DIR = os.path.join(REPO, "Assets", "Landfall", "Art", "Instruments", "Resources", "Instruments", "Models")
PREVIEW_DIR = os.path.join(REPO, "artifacts", "art")

# name: (base colour sRGB, metallic, roughness, alpha, emission strength)
PALETTE = {
    "Brass":     ((0.80, 0.60, 0.25), 1.0, 0.28, 1.0, 0.0),   # polished lacquered brass
    "BrassDark": ((0.42, 0.30, 0.13), 1.0, 0.45, 1.0, 0.0),   # aged or oxidised brass, knurling
    "Silver":    ((0.86, 0.86, 0.84), 1.0, 0.30, 1.0, 0.0),   # silvered arc inlay, dial chapter ring
    "Steel":     ((0.55, 0.57, 0.60), 1.0, 0.35, 1.0, 0.0),   # screws, springs, blued hands use Enamel
    "Enamel":    ((0.035, 0.04, 0.04), 0.0, 0.42, 1.0, 0.0),  # black crackle enamel on the sextant frame
    "Wood":      ((0.30, 0.13, 0.06), 0.0, 0.35, 1.0, 0.0),   # varnished mahogany: boxes, table, handle
    "Teak":      ((0.52, 0.40, 0.27), 0.0, 0.75, 1.0, 0.0),   # scrubbed deck planking
    "Caulk":     ((0.04, 0.04, 0.04), 0.0, 0.80, 1.0, 0.0),   # deck seams
    "Paint":     ((0.90, 0.89, 0.85), 0.0, 0.45, 1.0, 0.0),   # white topside paint
    "Paper":     ((0.90, 0.86, 0.74), 0.0, 0.90, 1.0, 0.0),
    "DialWhite": ((0.93, 0.92, 0.88), 0.0, 0.30, 1.0, 0.0),   # enamelled dial
    "Felt":      ((0.07, 0.16, 0.10), 0.0, 0.95, 1.0, 0.0),   # box lining
    "Rope":      ((0.72, 0.64, 0.48), 0.0, 0.90, 1.0, 0.0),
    "Canvas":    ((0.80, 0.76, 0.66), 0.0, 0.90, 1.0, 0.0),
    "Rubber":    ((0.03, 0.03, 0.03), 0.0, 0.70, 1.0, 0.0),   # eyecup
    "Glass":     ((0.85, 0.92, 0.95), 0.0, 0.05, 0.15, 0.0),  # clear glass, transparent
    "GlassShade":((0.10, 0.25, 0.12), 0.0, 0.05, 0.55, 0.0),  # tinted shade; Unity tints per renderer
    "Mirror":    ((0.90, 0.92, 0.95), 1.0, 0.03, 1.0, 0.0),
    "LampRed":   ((1.00, 0.10, 0.04), 0.0, 0.50, 1.0, 4.0),   # chart lamp lens, emissive
}


def U(x, y, z):
    """Unity-frame point or direction -> Blender Vector."""
    return Vector((-x, -z, y))


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    return scene


def get_material(name):
    if name not in PALETTE:
        raise KeyError(f"material '{name}' is not in lf_common.PALETTE; ask the lead before adding one")
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    colour, metallic, roughness, alpha, emission = PALETTE[name]
    colour = tuple(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in colour)  # sRGB -> linear
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (*colour, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Alpha"].default_value = alpha
    if emission > 0.0:
        bsdf.inputs["Emission Color"].default_value = (*colour, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission
    if alpha < 1.0 and hasattr(mat, "surface_render_method"):
        mat.surface_render_method = "BLENDED"
    return mat


def assign(obj, name):
    """Give obj a single material slot."""
    obj.data.materials.clear()
    obj.data.materials.append(get_material(name))


def new_empty(name, parent=None, location=(0.0, 0.0, 0.0)):
    """A pivot node. location is a Blender-space position relative to parent (use U(...))."""
    e = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(e)
    e.parent = parent
    e.location = location
    return e


def descendants(root):
    out, stack = [], [root]
    while stack:
        o = stack.pop()
        out.append(o)
        stack.extend(o.children)
    return out


def apply_modifiers(objs):
    """Applies every modifier (bevels, arrays, booleans) so the export is plain meshes."""
    deps = bpy.context.evaluated_depsgraph_get()
    for o in objs:
        if o.type != "MESH" or not o.modifiers:
            continue
        mesh = bpy.data.meshes.new_from_object(o.evaluated_get(deps))
        o.modifiers.clear()
        o.data = mesh
        deps = bpy.context.evaluated_depsgraph_get()


def triangle_count(objs):
    deps = bpy.context.evaluated_depsgraph_get()
    total = 0
    for o in objs:
        if o.type != "MESH":
            continue
        m = o.evaluated_get(deps).to_mesh()
        m.calc_loop_triangles()
        total += len(m.loop_triangles)
    return total


def bake_ao(objs, samples=48, distance=0.25, floor_colour=1.0):
    """Bakes Cycles ambient occlusion into the vertex colour attribute "Col" of each mesh in objs.
    All visible meshes occlude each other, so call it with the model assembled in its rest pose."""
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    if scene.world is None:
        scene.world = bpy.data.worlds.new("World")
    scene.world.light_settings.distance = distance
    scene.render.bake.target = "VERTEX_COLORS"
    for o in objs:
        if o.type != "MESH" or len(o.data.polygons) == 0:
            continue
        mesh = o.data
        attr = mesh.color_attributes.get("Col") or mesh.color_attributes.new("Col", "BYTE_COLOR", "CORNER")
        mesh.color_attributes.active_color = attr
        mesh.color_attributes.render_color_index = mesh.color_attributes.find("Col")
        bpy.ops.object.select_all(action="DESELECT")
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.bake(type="AO", target="VERTEX_COLORS")


def export(name, root):
    """Writes MODEL_DIR/<name>.fbx with root and everything under it. Empties become transforms (pivots)."""
    os.makedirs(MODEL_DIR, exist_ok=True)
    objs = descendants(root)
    apply_modifiers(objs)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.hide_set(False)
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    path = os.path.join(MODEL_DIR, name + ".fbx")
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=False,  # True misplaces children of rotated pivots; Unity's importer fixes node frames
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        colors_type="SRGB",
        add_leaf_bones=False,
        bake_anim=False,
        use_custom_props=False,
    )
    print(f"[art] wrote {path}: {triangle_count(objs)} triangles, {sum(1 for o in objs if o.type == 'MESH')} meshes")
    return path


def preview(name, shots, resolution=(1600, 1200), samples=32, show_ao=False):
    """Renders artifacts/art/<name>-<shot>.png for each (shot, eye, target, lens_mm) with eye and target as
    Unity-frame points. A plain sky-lit Cycles render: enough to judge shape, proportion and materials."""
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = resolution
    scene.render.film_transparent = False
    world = scene.world or bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    nt = world.node_tree
    nt.nodes.clear()
    sky = nt.nodes.new("ShaderNodeTexSky")
    bg = nt.nodes.new("ShaderNodeBackground")
    out = nt.nodes.new("ShaderNodeOutputWorld")
    bg.inputs["Strength"].default_value = 0.35
    nt.links.new(sky.outputs[0], bg.inputs["Color"])
    nt.links.new(bg.outputs[0], out.inputs["Surface"])

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam = bpy.data.objects.new("PreviewCam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.clip_start = 0.01
    paths = []
    for shot, eye, target, lens in shots:
        cam_data.lens = lens
        cam.location = U(*eye)
        direction = U(*target) - U(*eye)
        cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(PREVIEW_DIR, f"{name}-{shot}.png")
        bpy.ops.render.render(write_still=True)
        paths.append(scene.render.filepath)
        print(f"[art] preview {scene.render.filepath}")
    bpy.data.objects.remove(cam)
    return paths


def script_args():
    """Arguments after '--' on the Blender command line."""
    return sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
