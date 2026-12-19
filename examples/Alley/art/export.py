"""Run with Blender in background mode on Alley.blend to rebuild the Super model."""
from pathlib import Path
import json

import bpy
from mathutils import Vector

scene = bpy.context.scene
if scene.name != "Izakaya | Night":
    raise RuntimeError("Select the night scene before exporting")

# The blockout reuses a few finishes across unrelated props. Split these only
# in the export so the original Blender materials remain independently editable.
def split_finishes(obj):
    part = obj.name.split(".")[0]
    for slot in obj.material_slots:
        source = slot.material
        if source.name == "Plaster" and part in {"High unit", "Service cabinet"}:
            name = "Enamel"
        elif part in {"Kerb", "Raised verge"}:
            name = "Kerbstone" if part == "Kerb" else "Pavement"
        elif source.name == "Plaster" and part in {"Planter", "Plant pot", "Pot lip"}:
            name = "Cast stone"
        elif source.name == "Steel" and part not in {"Conduit", "Downpipe", "Drain cover", "Elbow", "Meter box", "Strap"}:
            name = "Polished alloy"
        else:
            continue
        if name not in bpy.data.materials:
            copy = source.copy()
            copy.name = name
        slot.material = bpy.data.materials[name]


# Project before beveling so the bevel modifier interpolates the adjoining UVs.
# Each board in a joined assembly has its own edges. Using object bounds here
# would put the same grain direction on both the stiles and the cross rails.
def map_faces(obj):
    mesh = obj.data
    world = obj.matrix_world
    points = [world @ v.co for v in mesh.vertices]
    uv = mesh.uv_layers.new(name="Metres").data
    normal_matrix = world.to_3x3().inverted_safe().transposed()
    for face in mesh.polygons:
        material = mesh.materials[face.material_index].name
        normal = (normal_matrix @ face.normal).normalized()
        if material in TIMBER:
            edges = (points[b] - points[a] for a, b in face.edge_keys)
            u = max(edges, key=lambda edge: edge.length_squared).normalized()
            if u[max(range(3), key=lambda i: abs(u[i]))] < 0:
                u.negate()
            v = normal.cross(u).normalized()
        else:
            # Continuous projection across adjacent cloth folds and wall panels.
            axis = max(range(3), key=lambda i: abs(normal[i]))
            u = AXES[1 if axis == 0 else 0]
            v = AXES[1 if axis == 2 else 2]
        for loop in face.loop_indices:
            p = points[mesh.loops[loop].vertex_index]
            if material == "Kerbstone" and abs(normal.y) < .5:
                # Unfold the vertical returns onto the top so each transverse
                # joint continues down both sides of the same kerb block.
                offset = abs(p.x) - abs(obj.location.x)
                drop = obj.location.z + obj.dimensions.z * .5 - p.z
                uv[loop].uv = .16 + offset + (drop if offset > 0 else -drop), p.y
            else:
                uv[loop].uv = p.dot(u), p.dot(v)


TIMBER = {"Smoked cedar", "Rust cedar", "Cedar", "Keyaki", "Heartwood", "Oiled oak", "Bamboo"}
AXES = [Vector(v) for v in ((1, 0, 0), (0, 1, 0), (0, 0, 1))]
target = Path(bpy.data.filepath).parent.parent / "content" / "alley.glb"
rules = json.loads(target.with_suffix(".glb.cook.json").read_text(encoding="utf-8-sig"))["materials"]
matches = [rule["match"].lower() for rule in rules if "graph" in rule]
for obj in list(scene.objects):
    part = obj.name.split(".")[0]
    # Super fills low spots using the height map. Keep the preview water in Blender only.
    if part == "Rain pool":
        bpy.data.objects.remove(obj, do_unlink=True)
        continue
    if part in {"Wet slab", "Kerb", "Raised verge"}:
        bevel = obj.modifiers.new("Worn arris", "BEVEL")
        bevel.width = .004 if part == "Wet slab" else .006
        bevel.segments = 3
        bevel.harden_normals = True
        obj.modifiers.new("Paving normals", "WEIGHTED_NORMAL")
    if obj.type == "MESH" and not obj.data.uv_layers:
        if obj.data.users > 1:
            obj.data = obj.data.copy()
        split_finishes(obj)
        if any(match in mat.name.lower() for mat in obj.data.materials for match in matches):
            map_faces(obj)

result = bpy.ops.export_scene.gltf(
    filepath=str(target), use_active_scene=True, export_apply=True, export_texcoords=True
)
if "FINISHED" not in result:
    raise RuntimeError("Alley export failed")

