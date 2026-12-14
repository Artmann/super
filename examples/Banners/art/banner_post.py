"""
Builds the banner post in Blender and exports it as content/models/banner-post.glb.

Run it inside Blender from the Text Editor with the file opened from disk. It builds one
object, "banner_post", with its foot at the origin, and writes the model next to the game.

Blender is Z up, and the glTF exporter turns that into the game's Y up: Blender (x, y, z)
is the game's (x, z, -y). The arm points along +X, so the banner hangs in the game's X-Y
plane, as a cloth sheet does.

The look is hand-made and chunky: thick bevelled timber, tapered and a little uneven, with the
grain along each piece, and dark iron bands with rivets. The wood's UVs are in metres along the
grain, so art/textures/wood-color.png tiles along every piece.
"""

import bmesh
import bpy
import math
import os
import random
from mathutils import Matrix, Vector

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "content", "models", "banner-post.glb")

# The arm the rings hang from, and the rings along it. The game reads these too.
ARM_Z = 3.1
ARM_LENGTH = 1.6
RING_XS = (0.5, 0.98, 1.46)
WOOD, IRON = 0, 1
RANDOM = random.Random(7)  # seeded, so every build cuts the same corners
TILE = 0.8


def place(bm, piece, matrix, material):
    """Moves a piece's own bmesh into bm through matrix, with one material."""
    piece.transform(matrix)
    uv_from = piece.loops.layers.uv.active
    uv_to = bm.loops.layers.uv.active
    verts = [bm.verts.new(v.co) for v in piece.verts]
    for face in piece.faces:
        new = bm.faces.new([verts[v.index] for v in face.verts])
        new.material_index = material
        new.smooth = face.smooth
        for a, b in zip(face.loops, new.loops):
            b[uv_to].uv = a[uv_from].uv
    piece.free()


def timber(bm, sx, sy, length, matrix, material=WOOD, bevel=0.02, taper=1.0, rough=0.0):
    """A bevelled box along local Z from 0 to length, UVs in metres with the grain on u.

    taper scales the far end across, and rough moves each corner up to that many metres
    across the grain, so a piece looks cut by hand rather than milled.
    """
    piece = bmesh.new()
    bmesh.ops.create_cube(piece, size=1.0)
    bmesh.ops.scale(piece, vec=(sx, sy, length), verts=piece.verts)
    bmesh.ops.translate(piece, vec=(0, 0, length / 2), verts=piece.verts)
    bmesh.ops.bevel(piece, geom=list(piece.edges), offset=bevel, segments=1, affect="EDGES")
    for v in piece.verts:
        across = 1.0 + (taper - 1.0) * v.co.z / length
        v.co.x = v.co.x * across + RANDOM.uniform(-rough, rough)
        v.co.y = v.co.y * across + RANDOM.uniform(-rough, rough)
    piece.verts.index_update()
    uv = piece.loops.layers.uv.new("UVMap")
    for face in piece.faces:
        n = face.normal
        for loop in face.loops:
            co = loop.vert.co
            if abs(n.z) > max(abs(n.x), abs(n.y)):
                loop[uv].uv = (co.x / TILE, co.y / TILE)
            elif abs(n.x) > abs(n.y):
                loop[uv].uv = (co.z / TILE, co.y / TILE + 0.37)
            else:
                loop[uv].uv = (co.z / TILE, co.x / TILE + 0.61)
    place(bm, piece, matrix, material)


def ball(bm, radius, at, material, segments=8, rings=5):
    piece = bmesh.new()
    bmesh.ops.create_uvsphere(piece, u_segments=segments, v_segments=rings, radius=radius, calc_uvs=False)
    piece.loops.layers.uv.new("UVMap")
    for face in piece.faces:
        face.smooth = True
    piece.verts.index_update()
    place(bm, piece, Matrix.Translation(at), material)


def ring(bm, centre, major, minor, material=IRON, segments=14, sides=6):
    """A torus in the Y-Z plane, round the arm."""
    piece = bmesh.new()
    piece.loops.layers.uv.new("UVMap")
    grid = []
    for i in range(segments):
        a = 2 * math.pi * i / segments
        row = []
        for j in range(sides):
            b = 2 * math.pi * j / sides
            r = major + minor * math.cos(b)
            row.append(piece.verts.new((minor * math.sin(b), r * math.cos(a), r * math.sin(a))))
        grid.append(row)
    for i in range(segments):
        for j in range(sides):
            f = piece.faces.new((grid[i][j], grid[(i + 1) % segments][j],
                                 grid[(i + 1) % segments][(j + 1) % sides], grid[i][(j + 1) % sides]))
            f.smooth = True
    piece.normal_update()
    piece.verts.index_update()
    place(bm, piece, Matrix.Translation(centre), material)


def band(bm, width, z, height, along=Matrix()):
    """An iron band round a timber, with a rivet on each face."""
    timber(bm, width, width, height, along @ Matrix.Translation((0, 0, z)), IRON, bevel=0.008)
    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        at = along @ Vector((dx * width / 2, dy * width / 2, z + height / 2))
        ball(bm, 0.014, at, IRON, segments=6, rings=4)


def build():
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    post = 0.21
    top = 3.4
    narrow = 0.88

    # The post, thinner at the top, on a cross of feet with four braces, all cut by hand.
    timber(bm, post, post, top, Matrix(), bevel=0.028, taper=narrow, rough=0.008)
    for angle in (0, 90):
        turn = Matrix.Rotation(math.radians(angle + 3), 4, "Z")
        foot = turn @ Matrix.Translation((-0.575, 0, 0.09)) @ Matrix.Rotation(math.radians(90), 4, "Y")
        timber(bm, 0.16, 0.18, 1.15, foot, bevel=0.025, taper=0.92, rough=0.008)
    for angle in (0, 90, 180, 270):
        turn = Matrix.Rotation(math.radians(angle), 4, "Z")
        brace = Matrix.Translation((0.44, 0, 0.17)) @ Matrix.Rotation(math.radians(-45), 4, "Y")
        timber(bm, 0.08, 0.09, 0.52, turn @ brace, rough=0.006)

    # Iron bands up the post, each a little wider than the post where it sits, and a flat top.
    for z in (0.32, 1.25, 2.35, top - 0.2):
        across = post * (1.0 + (narrow - 1.0) * z / top)
        band(bm, across + 0.03, z, 0.08)

    # The arm, pointing +X, with a band near its end and one where it leaves the post.
    arm = Matrix.Translation((-0.14, 0, ARM_Z)) @ Matrix.Rotation(math.radians(90), 4, "Y")
    timber(bm, 0.13, 0.12, ARM_LENGTH + 0.14, arm, bevel=0.022, taper=0.9, rough=0.006)
    band(bm, 0.15, ARM_LENGTH - 0.1, 0.07, arm @ Matrix.Translation((0, 0, 0.14)))
    band(bm, 0.15, post / 2 + 0.05, 0.07, arm @ Matrix.Translation((0, 0, 0.14)))
    # A short knee brace, so it stays clear of the banner, which hangs in the same plane.
    brace = Matrix.Translation((post / 2, 0, ARM_Z - 0.36)) @ Matrix.Rotation(math.radians(45), 4, "Y")
    timber(bm, 0.08, 0.09, 0.44, brace, rough=0.006)

    for x in RING_XS:
        ring(bm, (x, 0, ARM_Z - 0.004), 0.095, 0.014)

    mesh = bpy.data.meshes.new("banner_post")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("banner_post", mesh)
    bpy.context.scene.collection.objects.link(obj)
    materials(mesh, "banner", (("iron", (0.22, 0.23, 0.26), 0.5, 0.85),))
    return obj


def srgb(c):
    """The linear colour Blender wants for a colour picked in sRGB."""
    return tuple(((x + 0.055) / 1.055) ** 2.4 for x in c) + (1,)


def materials(mesh, prefix, plain):
    """The wood with its painted grain, then plain materials as (name, sRGB colour, roughness, metalness)."""
    wood = bpy.data.materials.new(prefix + "_wood")
    wood.use_nodes = True
    p = wood.node_tree.nodes["Principled BSDF"]
    grain = wood.node_tree.nodes.new("ShaderNodeTexImage")
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "textures", "wood-color.png")
    grain.image = bpy.data.images.load(path, check_existing=True)
    wood.node_tree.links.new(grain.outputs[0], p.inputs["Base Color"])
    p.inputs["Roughness"].default_value = 0.8
    mesh.materials.append(wood)
    for name, colour, rough, metal in plain:
        m = bpy.data.materials.new(prefix + "_" + name)
        m.use_nodes = True
        p = m.node_tree.nodes["Principled BSDF"]
        p.inputs["Base Color"].default_value = srgb(colour)
        p.inputs["Roughness"].default_value = rough
        p.inputs["Metallic"].default_value = metal
        mesh.materials.append(m)


def export(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=OUT, export_format="GLB", use_selection=True, export_apply=True)


if __name__ == "__main__":
    export(build())
