"""
Builds the rolling drying rack in Blender and exports it as content/models/rack.glb.

Run it inside Blender from the Text Editor with the file opened from disk. It builds one
object, "rack", with its feet on the ground at the origin, and writes the model next to
the game.

Blender is Z up, and the glTF exporter turns that into the game's Y up: Blender (x, y, z)
is the game's (x, z, -y). Two rails 14 cm apart run along X at 1.72 m, so the game hangs cloth over
them along its X axis. Pipes have 32 sides and a ring every 5 cm, so they stay round and shade smoothly.

The rack is galvanised pipe gone rusty in spots. Its textures in art/textures were baked
from Poly Haven's rusty_metal_04 (CC0): rack-color.png is zinc grey with rust where the
rust mask is, rack-rm.png holds roughness in green and metalness in blue as glTF wants,
and rack-normal.png is the rust's normal map, flattened where the zinc is clean. UVs are
in metres over TILE.
"""

import bmesh
import bpy
import math
import os
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "content", "models", "rack.glb")
TEXTURES = os.path.join(HERE, "textures")

TILE = 0.5  # metres the rack textures cover
GALV, RUBBER, STEEL = 0, 1, 2
R = 0.017  # pipe radius, a 34 mm galvanised pipe
TOP = 1.72
HALF = 0.92
FOOT_Z = 0.115
FOOT_Y = 0.34
LOW = 0.22
GAP = 0.14  # between the two top rails, so a towel lies across both


def frame(a, b):
    d = b - a
    z = d.normalized()
    x = z.cross(Vector((0, 0, 1)))
    if x.length < 1e-4:
        x = z.cross(Vector((0, 1, 0)))
    x.normalize()
    y = z.cross(x)
    return x, y, z, d.length


def tube(bm, uvl, a, b, r, mat, seg=32, caps=True, r2=None, step=0.05):
    """A pipe from a to b with seg sides and a ring every step metres along it, so it bends light smoothly."""
    a = Vector(a)
    b = Vector(b)
    r2 = r if r2 is None else r2
    x, y, z, length = frame(a, b)
    count = max(1, math.ceil(length / step))

    def ring(c, rr):
        return [bm.verts.new(c + (x * math.cos(t) + y * math.sin(t)) * rr)
                for t in [2 * math.pi * i / seg for i in range(seg)]]

    rings = [ring(a.lerp(b, k / count), r + (r2 - r) * k / count) for k in range(count + 1)]
    around = 2 * math.pi * r / TILE
    for k in range(count):
        A = rings[k]
        B = rings[k + 1]
        v0 = length * k / count / TILE
        v1 = length * (k + 1) / count / TILE
        for i in range(seg):
            j = (i + 1) % seg
            f = bm.faces.new((A[i], A[j], B[j], B[i]))
            f.material_index = mat
            f.smooth = True
            u0 = around * i / seg
            u1 = around * (i + 1) / seg
            for loop, uv in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                loop[uvl].uv = uv
    if caps:
        for ringv, flip in ((rings[0], True), (rings[-1], False)):
            f = bm.faces.new(list(reversed(ringv)) if flip else ringv)
            f.material_index = mat
            for loop in f.loops:
                p = loop.vert.co
                loop[uvl].uv = (p.x / TILE, p.y / TILE)


def box(bm, uvl, c, size, mat):
    c = Vector(c)
    sx, sy, sz = size
    corners = [c + Vector((sx * (0.5 if i & 1 else -0.5), sy * (0.5 if i & 2 else -0.5), sz * (0.5 if i & 4 else -0.5)))
               for i in range(8)]
    vs = [bm.verts.new(p) for p in corners]
    for q in ((0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5)):
        f = bm.faces.new([vs[i] for i in q])
        f.material_index = mat
        n = f.normal
        for loop in f.loops:
            p = loop.vert.co
            if abs(n.z) > 0.7:
                loop[uvl].uv = (p.x / TILE, p.y / TILE)
            elif abs(n.x) > 0.7:
                loop[uvl].uv = (p.y / TILE, p.z / TILE)
            else:
                loop[uvl].uv = (p.x / TILE, p.z / TILE)


def end(bm, uvl, sx):
    """One end of the rack: the upright, its foot with two casters, and the brace."""
    X = sx * HALF
    tube(bm, uvl, (X, 0, FOOT_Z), (X, 0, TOP), R, GALV, caps=False)
    tube(bm, uvl, (X, -FOOT_Y, FOOT_Z), (X, FOOT_Y, FOOT_Z), R, GALV)
    tube(bm, uvl, (X, -0.06, FOOT_Z), (X, 0.06, FOOT_Z), R * 1.35, GALV)  # tee at the foot
    tube(bm, uvl, (X, -GAP / 2, TOP), (X, GAP / 2, TOP), R, GALV, caps=False)  # cross bar joining the rails
    tube(bm, uvl, (X, -0.045, TOP), (X, 0.045, TOP), R * 1.35, GALV)  # tee where the upright meets it
    tube(bm, uvl, (X, 0, TOP - 0.07), (X, 0, TOP - 0.01), R * 1.35, GALV)  # its socket
    tube(bm, uvl, (X, 0, LOW - 0.04), (X, 0, LOW + 0.04), R * 1.35, GALV)  # tee for the low bar
    tube(bm, uvl, (X, FOOT_Y - 0.05, FOOT_Z + 0.01), (X, 0.0, 0.62), R * 0.6, GALV)  # brace
    tube(bm, uvl, (X, 0, 0.58), (X, 0, 0.66), R * 1.3, GALV)  # clamp
    for sy in (-1, 1):
        Y = sy * (FOOT_Y - 0.02)
        box(bm, uvl, (X, Y, FOOT_Z - R - 0.005), (0.06, 0.06, 0.008), STEEL)
        box(bm, uvl, (X, Y, FOOT_Z - R - 0.016), (0.03, 0.03, 0.016), STEEL)
        for fx in (-1, 1):
            box(bm, uvl, (X + fx * 0.018, Y + 0.008, 0.052), (0.004, 0.05, 0.06), STEEL)
        tube(bm, uvl, (X - 0.014, Y + 0.016, 0.040), (X + 0.014, Y + 0.016, 0.040), 0.040, RUBBER, seg=40)
        tube(bm, uvl, (X - 0.022, Y + 0.016, 0.040), (X + 0.022, Y + 0.016, 0.040), 0.008, STEEL, seg=16)


def image(name, colour_space):
    im = bpy.data.images.load(os.path.join(TEXTURES, name), check_existing=True)
    im.colorspace_settings.name = colour_space
    return im


def materials(me):
    galv = bpy.data.materials.new("rack_galvanised")
    galv.use_nodes = True
    nodes = galv.node_tree.nodes
    links = galv.node_tree.links
    p = nodes["Principled BSDF"]
    colour = nodes.new("ShaderNodeTexImage")
    colour.image = image("rack-color.png", "sRGB")
    rm = nodes.new("ShaderNodeTexImage")
    rm.image = image("rack-rm.png", "Non-Color")
    normal = nodes.new("ShaderNodeTexImage")
    normal.image = image("rack-normal.png", "Non-Color")
    split = nodes.new("ShaderNodeSeparateColor")
    bump = nodes.new("ShaderNodeNormalMap")
    links.new(colour.outputs[0], p.inputs["Base Color"])
    links.new(rm.outputs[0], split.inputs[0])
    links.new(split.outputs[1], p.inputs["Roughness"])
    links.new(split.outputs[2], p.inputs["Metallic"])
    links.new(normal.outputs[0], bump.inputs["Color"])
    links.new(bump.outputs[0], p.inputs["Normal"])
    me.materials.append(galv)
    for name, colour, rough, metal in (("rack_rubber", (0.025, 0.025, 0.028), 0.8, 0.0),
                                       ("rack_steel", (0.35, 0.34, 0.33), 0.5, 1.0)):
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        p = m.node_tree.nodes["Principled BSDF"]
        p.inputs["Base Color"].default_value = (*colour, 1)
        p.inputs["Roughness"].default_value = rough
        p.inputs["Metallic"].default_value = metal
        me.materials.append(m)


def build():
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    for sx in (-1, 1):
        end(bm, uvl, sx)
    for sy in (-1, 1):
        Y = sy * GAP / 2
        tube(bm, uvl, (-HALF, Y, TOP), (HALF, Y, TOP), R, GALV, caps=False)  # hanging rail
        for sx in (-1, 1):
            tube(bm, uvl, (sx * (HALF - 0.04), Y, TOP), (sx * (HALF + 0.022), Y, TOP), R * 1.35, GALV)  # elbow
    tube(bm, uvl, (-HALF, 0, LOW), (HALF, 0, LOW), R * 0.9, GALV, caps=False)  # low bar
    me = bpy.data.meshes.new("rack")
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new("rack", me)
    bpy.context.scene.collection.objects.link(ob)
    materials(me)
    return ob


def export(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.export_scene.gltf(filepath=OUT, export_format="GLB", use_selection=True, export_apply=True)


if __name__ == "__main__":
    export(build())
