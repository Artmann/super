"""Run with Blender in background mode on Alley.blend to rebuild the Super model."""
from collections import defaultdict
from pathlib import Path
import json

import bmesh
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
        if source.name=="Tyre rubber" and any(c.name.startswith("Cycle |") for c in obj.users_collection):
            name="Cycle rubber"
        elif source.name == "Shoji" and part in {"Washi", "Window paper"}:
            name = "Bar paper" if obj.name=="Washi.001" else "Kitchen paper"
        elif source.name == "Plaster" and part in {"High unit", "Service cabinet"}:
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
        if material in {"Bar paper","Kitchen paper","Shoji"}:
            axis = 1 if abs(normal.x)>.5 else 0
            coords = [points[i] for i in face.vertices]
            lo,hi = [(min(p[k] for p in coords),max(p[k] for p in coords)) for k in (axis,2)]
            for loop in face.loop_indices:
                p = points[mesh.loops[loop].vertex_index]
                uv[loop].uv = ((p[axis]-lo[0])/max(.001,lo[1]-lo[0]),(p.z-hi[0])/max(.001,hi[1]-hi[0]))
            continue
        if obj.name.split(".")[0] in {"Recessed kick board", "Apron board"} and abs(normal.z)<.5:
            # Carving splits the vertical boards into short faces. Keep the grain
            # continuous through the cuts, even where an edge is wider than tall.
            u = AXES[2]
            v = AXES[1] if abs(normal.x)>.5 else AXES[0]
        elif material in TIMBER:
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
    # Keep the sewn tabs. Super draws the hanging cotton and its dye as simulated sheets.
    if part in {"Rain pool", "Cotton drop", "Woven stripe", "Plum blossom", "Dyed circle"}:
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
        if any(match in mat.name.lower() for mat in obj.data.materials for match in matches+["paper","shoji"]):
            map_faces(obj)

# One rotor mesh serves both units. Scale the smaller copy in its radial axes.
rotors=sorted((o for o in scene.objects if o.name.startswith("Fan impeller")),key=lambda o:o.location.z)
assert len(rotors)==2
bpy.ops.object.select_all(action="DESELECT")
rotors[0].select_set(True)
rotors[0].location=(0,0,0)
fan=target.with_name("impeller.glb")
if "FINISHED" not in bpy.ops.export_scene.gltf(filepath=str(fan),use_selection=True,export_apply=True):
    raise RuntimeError("Fan export failed")
fan_rules=[r for r in rules if r["match"] in {m.name for m in rotors[0].data.materials}]
fan.with_suffix(".glb.cook.json").write_text(json.dumps(dict(keepOrigin=True,materials=fan_rules),indent=2)+"\n")
for rotor in rotors:
    bpy.data.objects.remove(rotor,do_unlink=True)

# Export each lantern around its suspension point, leaving the rigid brackets on the shop.
lamps = scene.collection.children["Night | Paper lanterns"]
for index, (distance, height) in enumerate([(3.528,2.77), (6.25,2.65), (9.3,2.65), (12.2,2.79)]):
    moving = [o for o in lamps.objects if abs(o.location.y-distance)<.001
              and o.name.split(".")[0] not in {"Ceiling anchor", "Wall arm", "Brace"}]
    assert len(moving) == 13, [o.name for o in moving]
    bpy.ops.object.select_all(action="DESELECT")
    for obj in moving:
        obj.select_set(True)
        obj.location = (0,0,obj.location.z-height)
        # Distant shades need fewer slices around the hoop, but retain every
        # horizontal pleat and the original wrap seam from lanterns.py.
        if index >= 2 and obj.name.startswith("Pleated washi"):
            mesh = bmesh.new()
            mesh.from_mesh(obj.data)
            edges = [e for e in mesh.edges if abs(e.verts[0].index-e.verts[1].index)==72
                     and e.verts[0].index % 2 == 1]
            bmesh.ops.dissolve_edges(mesh, edges=edges, use_verts=True)
            mesh.to_mesh(obj.data)
            mesh.free()
    path = target.with_name(f"lantern-{index}.glb")
    # The cook rule already supplies the shared paper image.
    if "FINISHED" not in bpy.ops.export_scene.gltf(
            filepath=str(path), use_selection=True, export_apply=True, export_image_format="NONE"):
        raise RuntimeError("Lantern export failed")
    finishes = {m.name for o in moving for m in o.data.materials}
    settings = dict(keepOrigin=True, materials=[r for r in rules if r["match"] in finishes])
    path.with_suffix(".glb.cook.json").write_text(json.dumps(settings, indent=2)+"\n", encoding="utf-8")
    for obj in moving:
        bpy.data.objects.remove(obj, do_unlink=True)

# Bake only the game copy. The editable file keeps its full bevel stacks.
# At this camera distance the far buildings' millimetre bevels are subpixel.
batches = defaultdict(list)
bpy.context.view_layer.update()
for obj in list(bpy.context.visible_objects):
    if obj.type != "MESH" or obj.hide_render:
        continue
    corners = [obj.matrix_world @ Vector(v) for v in obj.bound_box]
    center = sum(corners, Vector()) / 8
    near = min(p.y for p in corners)
    for modifier in list(obj.modifiers):
        if modifier.type == "BEVEL":
            if near > 11 and modifier.width < .025:
                obj.modifiers.remove(modifier)
            elif near > 7 or obj.name.startswith("Wet slab") or modifier.width < .004:
                modifier.segments = 1
            else:
                modifier.segments = min(2, modifier.segments)
    # Share a draw for nearby pieces with the same finish. Keep the two
    # sides and roofline separate so point lights cull the opposite frontage.
    cell = (int(center.y // 1.5) if center.y < 12 else 8 + int((center.y-12)//8),
            -1 if center.x < -.98 else 1 if center.x > .98 else 0, int(center.z // 1.65) if near < 12 else 0)
    batches[cell].append(obj)

bpy.ops.object.select_all(action="DESELECT")
for objects in batches.values():
    for obj in objects:
        obj.select_set(True)
bpy.context.view_layer.objects.active = next(iter(batches.values()))[0]
bpy.ops.object.convert(target="MESH")
bpy.ops.object.select_all(action="DESELECT")
for cell, objects in batches.items():
    for obj in objects:
        if obj.data.uv_layers:
            obj.data.uv_layers.active.name = "UVMap"
        obj.select_set(True)
    active = objects[0]
    bpy.context.view_layer.objects.active = active
    if len(objects) > 1:
        bpy.ops.object.join()
    active.name = "Frontage %d %d %d" % cell
    active.select_set(False)

result = bpy.ops.export_scene.gltf(
    filepath=str(target), use_active_scene=True, export_apply=True, export_texcoords=True
)
if "FINISHED" not in result:
    raise RuntimeError("Alley export failed")
