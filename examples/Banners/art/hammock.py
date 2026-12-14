"""
Builds the hammock stand in Blender and exports it as content/models/hammock.glb.

Run it inside Blender from the Text Editor with the file opened from disk. It builds one
object, "hammock", with the middle between its posts at the origin on the ground. The
cloth itself is not here: the game hangs a cloth sheet between the two spreader bars.

Blender is Z up, and the glTF exporter turns that into the game's Y up: Blender (x, y, z)
is the game's (x, z, -y). The posts stand on the X axis, so the hammock runs along the
game's X, and the spreader bars run along its Z.

The look is stylized: chunky eight-sided posts with flat tops, carved like the banner post's
timber, iron bands and feet, rope coiled round the posts, and a fan of ropes from a ring to
each spreader bar. The wood's UVs are in metres along the grain, so art/textures/wood-color.png
tiles along every piece.
"""

import bmesh
import bpy
import math
import os
import sys
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "content", "models", "hammock.glb")
sys.path.insert(0, HERE)
from banner_post import log, materials, place  # noqa: E402  the same carved wood, and plain iron and rope

POST_X = 1.65
BAR_X = 1.12
BAR_Z = 1.2
BAR_LENGTH = 1.1
WOOD, IRON, ROPE = 0, 1, 2
TILE = 0.8


def tube(bm, a, b, radius, material, sides=8, end_radius=None, cap=True):
    """A tube from a to b, eight-sided by default, with UVs in metres along it."""
    a, b = Vector(a), Vector(b)
    axis = b - a
    length = axis.length
    frame = axis.to_track_quat("Z", "Y").to_matrix().to_4x4()
    uv = bm.loops.layers.uv.active
    end_radius = radius if end_radius is None else end_radius
    rings = []
    for z, r in ((0.0, radius), (length, end_radius)):
        ring = []
        for i in range(sides):
            t = 2 * math.pi * (i + 0.5) / sides
            ring.append(bm.verts.new(a + frame @ Vector((r * math.cos(t), r * math.sin(t), z))))
        rings.append(ring)
    for i in range(sides):
        k = (i + 1) % sides
        face = bm.faces.new((rings[0][i], rings[0][k], rings[1][k], rings[1][i]))
        face.material_index = material
        face.smooth = sides > 8
        v0, v1 = i / sides * 2 * math.pi * radius / TILE, (i + 1) / sides * 2 * math.pi * radius / TILE
        for loop, (u, v) in zip(face.loops, ((0, v0), (0, v1), (length / TILE, v1), (length / TILE, v0))):
            loop[uv].uv = (u, v)
    if cap:
        for ring, flip in ((rings[0], True), (rings[1], False)):
            face = bm.faces.new(list(reversed(ring)) if flip else ring)
            face.material_index = material
            for loop in face.loops:
                local = frame.inverted() @ (loop.vert.co - a)
                loop[uv].uv = (local.x / TILE, local.y / TILE)


def pole(bm, a, b, radius, end_radius=None, rough=0.0, depth=0.006, sides=8):
    """A carved wooden pole from a to b, eight-sided by default, thinning to end_radius."""
    a, b = Vector(a), Vector(b)
    axis = b - a
    frame = Matrix.Translation(a) @ axis.to_track_quat("Z", "Y").to_matrix().to_4x4()
    outline = [Vector((radius * math.cos(t), radius * math.sin(t)))
               for t in [2 * math.pi * (i + 0.5) / sides for i in range(sides)]]
    taper = (radius if end_radius is None else end_radius) / radius
    place(bm, log(outline, axis.length, taper, rough, depth=depth), frame, WOOD)


def torus(bm, centre, normal, major, minor, material, segments=16, sides=6):
    frame = Vector(normal).to_track_quat("Z", "Y").to_matrix().to_4x4()
    grid = []
    for i in range(segments):
        a = 2 * math.pi * i / segments
        row = []
        for j in range(sides):
            b = 2 * math.pi * j / sides
            r = major + minor * math.cos(b)
            row.append(bm.verts.new(Vector(centre) + frame @ Vector((r * math.cos(a), r * math.sin(a), minor * math.sin(b)))))
        grid.append(row)
    for i in range(segments):
        for j in range(sides):
            face = bm.faces.new((grid[i][j], grid[(i + 1) % segments][j],
                                 grid[(i + 1) % segments][(j + 1) % sides], grid[i][(j + 1) % sides]))
            face.material_index = material
            face.smooth = True


def ball(bm, centre, radius, material):
    piece = bmesh.ops.create_uvsphere(bm, u_segments=6, v_segments=4, radius=radius,
                                      matrix=Matrix.Translation(centre))
    for face in {f for v in piece["verts"] for f in v.link_faces}:
        face.material_index = material
        face.smooth = True


def stand(bm, side):
    """One post, its rope and its spreader bar; side is -1 for the left and 1 for the right."""
    x = POST_X * side
    pole(bm, (x, 0, 0), (x, 0, 2.05), 0.115, end_radius=0.1, rough=0.006)
    tube(bm, (x, 0, 1.9), (x, 0, 1.98), 0.114, IRON)
    tube(bm, (x, 0, 0.0), (x, 0, 0.14), 0.135, IRON)
    plate = bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((x, 0, 0.02)) @ Matrix.Diagonal((0.44, 0.44, 0.04, 1)))
    for face in {f for v in plate["verts"] for f in v.link_faces}:
        face.material_index = IRON
    for dx in (-0.17, 0.17):
        for dy in (-0.17, 0.17):
            ball(bm, (x + dx, dy, 0.04), 0.024, IRON)
    # Rope coiled round the post, then out to the ring.
    for k in range(5):
        torus(bm, (x, 0, 1.6 + k * 0.042), (0, 0, 1), 0.128, 0.022, ROPE)
    ring = Vector((x - side * 0.36, 0, 1.46))
    tube(bm, (x - side * 0.12, 0, 1.69), ring + Vector((side * 0.05, 0, 0.03)), 0.024, ROPE, sides=6)
    torus(bm, ring, (0, 1, 0), 0.06, 0.014, IRON, segments=12)
    # The fan of ropes and the bar the cloth hangs from.
    bar_x = BAR_X * side
    for k in range(5):
        y = (k - 2) / 2 * (BAR_LENGTH / 2 - 0.08)
        tube(bm, ring + Vector((-side * 0.035, 0, -0.05)), (bar_x, y, BAR_Z + 0.02), 0.012, ROPE, sides=5)
    pole(bm, (bar_x, -BAR_LENGTH / 2, BAR_Z), (bar_x, BAR_LENGTH / 2, BAR_Z), 0.038, depth=0.003)
    for y in (-BAR_LENGTH / 2, BAR_LENGTH / 2):
        ball(bm, (bar_x, y, BAR_Z), 0.05, WOOD)


def build():
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    for side in (-1, 1):
        stand(bm, side)
    bm.normal_update()
    mesh = bpy.data.meshes.new("hammock")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("hammock", mesh)
    bpy.context.scene.collection.objects.link(obj)
    materials(mesh, "hammock", (("iron", (0.2, 0.21, 0.24), 0.5, 0.85), ("rope", (0.8, 0.64, 0.4), 0.9, 0.0)))
    return obj


def export(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=OUT, export_format="GLB", use_selection=True, export_apply=True)


if __name__ == "__main__":
    export(build())
