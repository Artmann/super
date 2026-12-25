"""
Builds the wooden stairs in Blender and exports them as content/models/stairs.glb.

Run it with: Blender -b --python-exit-code 1 -P examples/Banners/art/stairs.py

It builds one object, "stairs": eight steps up to a landing, with a rail on posts down the open side. The game takes its
collision from the same mesh, so you walk up the steps, and a ball or a look goes between the posts.

Blender is Z up, and the glTF exporter turns that into the game's Y up: Blender (x, y, z) is the game's (x, z, -y).
The foot of the stairs is at the origin and they climb along the game's -Z, with the open side on -X. The wood's UVs are
in metres along the grain, as the hammock's are, so art/textures/wood-color.png tiles along every plank.
"""

import bmesh
import bpy
import os
import sys
from mathutils import Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "content", "models", "stairs.glb")
sys.path.insert(0, HERE)
from banner_post import materials  # noqa: E402  the same wood, and plain iron
from hammock import tube  # noqa: E402

STEPS = 8
RISE = 0.2
RUN = 0.3
WIDTH = 1.1
LANDING = 1.5
PLANK = 0.05
RAIL = 0.95
WOOD, IRON = 0, 1
TILE = 0.8


def plank(bm, low, high):
    """A box of wood between two corners, its UVs in metres with the grain along its longest side."""
    size = [h - l for l, h in zip(low, high)]
    middle = [(h + l) / 2 for l, h in zip(low, high)]
    piece = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation(middle) @ Matrix.Diagonal((*size, 1)))
    uv = bm.loops.layers.uv.active
    grain = max(range(3), key=lambda axis: size[axis])
    for face in {f for v in piece["verts"] for f in v.link_faces}:
        face.material_index = WOOD
        face.normal_update()
        flat = max(range(3), key=lambda axis: abs(face.normal[axis]))
        rest = [axis for axis in range(3) if axis not in (flat, grain)]
        across = rest[0]
        along = grain if grain != flat else rest[1]
        for loop in face.loops:
            loop[uv].uv = (loop.vert.co[along] / TILE, loop.vert.co[across] / TILE)


def build():
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    side = WIDTH / 2
    top = STEPS * RISE
    end = (STEPS - 1) * RUN + LANDING

    # Each step is a tread with a little nose over the riser under it. The last tread is the landing.
    for step in range(STEPS):
        y, z = step * RUN, (step + 1) * RISE
        back = end if step == STEPS - 1 else y + RUN
        plank(bm, (-side, y - 0.02, z - PLANK), (side, back, z))
        plank(bm, (-side + 0.03, y, z - RISE), (side - 0.03, y + 0.03, z - PLANK))

    # Legs under the landing.
    for x in (-side + 0.06, side - 0.06):
        for y in ((STEPS - 1) * RUN + 0.1, end - 0.06):
            plank(bm, (x - 0.05, y - 0.05, 0), (x + 0.05, y + 0.05, top - PLANK))

    # The open side: a post on every other step and along the landing, with a hand rail over them.
    x = -side + 0.05
    for step in range(0, STEPS - 1, 2):
        y, z = (step + 0.5) * RUN, (step + 1) * RISE
        tube(bm, (x, y, z), (x, y, z + RAIL), 0.022, IRON)
    for y in ((STEPS - 0.5) * RUN, (STEPS - 0.5) * RUN + 0.6, end - 0.05):
        tube(bm, (x, y, top), (x, y, top + RAIL), 0.022, IRON)
    first, corner = (0.5 * RUN, RISE + RAIL), ((STEPS - 0.5) * RUN, top + RAIL)
    tube(bm, (x, *first), (x, *corner), 0.035, WOOD)
    tube(bm, (x, *corner), (x, end, top + RAIL), 0.035, WOOD)

    bm.normal_update()
    mesh = bpy.data.meshes.new("stairs")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("stairs", mesh)
    bpy.context.scene.collection.objects.link(obj)
    materials(mesh, "stairs", (("iron", (0.2, 0.21, 0.24), 0.5, 0.85),))
    return obj


def export(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=OUT, export_format="GLB", use_selection=True, export_apply=True)


if __name__ == "__main__":
    export(build())
