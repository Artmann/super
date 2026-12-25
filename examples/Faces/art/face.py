"""Makes ../content/face.glb, a rigged bust whose meshes have morph targets: blink, smile, frown and open.

Run it with: python3 face.py
Metres, y up, facing +z. It needs only Python's own library.
"""
import json
import math
import struct
from pathlib import Path

HEAD = (0.46, 0.52, 0.47)  # the skull's radii
EYE = (0.17, 0.08)
EYE_SIZE = (0.105, 0.12, 0.07)


def skull(x, y):
    """The skull's front at x and y."""
    return HEAD[2] * math.sqrt(max(0.0, 1 - (x / HEAD[0]) ** 2 - (y / HEAD[1]) ** 2))


def bump(x, y, cx, cy, size):
    return math.exp(-((abs(x) - cx) ** 2 + (y - cy) ** 2) / (size * size))


def ball(center, radii, rows, columns):
    """An ellipsoid's points and triangles, one point at each pole."""
    points = [(center[0], center[1] + radii[1], center[2])]
    for r in range(1, rows):
        tilt = math.pi * r / rows
        for c in range(columns):
            turn = 2 * math.pi * c / columns
            points.append((
                center[0] + radii[0] * math.sin(tilt) * math.sin(turn),
                center[1] + radii[1] * math.cos(tilt),
                center[2] + radii[2] * math.sin(tilt) * math.cos(turn)))
    points.append((center[0], center[1] - radii[1], center[2]))
    last = len(points) - 1
    faces = []
    for c in range(columns):
        n = (c + 1) % columns
        faces.append((0, 1 + c, 1 + n))
        for r in range(rows - 2):
            a, b = 1 + r * columns, 1 + (r + 1) * columns
            faces += [(a + c, b + c, b + n), (a + c, b + n, a + n)]
        a = 1 + (rows - 2) * columns
        faces.append((a + c, last, a + n))
    return points, faces


def sheet(rows, columns, first=0):
    """The triangles of a grid of points, row by row, seen from the front with rows running down and columns right."""
    faces = []
    for r in range(rows - 1):
        for c in range(columns - 1):
            a = first + r * columns + c
            faces += [(a, a + columns, a + columns + 1), (a, a + columns + 1, a + 1)]
    return faces


def tube(path, thickness, sides=10):
    """A closed tube along a path that runs right across the face, thinner towards its ends."""
    points = []
    count = len(path)
    for i, (x, y, z) in enumerate(path):
        size = thickness * (0.35 + 0.65 * math.sin(math.pi * i / (count - 1)) ** 0.5)
        before, after = path[max(i - 1, 0)], path[min(i + 1, count - 1)]
        way = (after[0] - before[0], after[1] - before[1])
        length = math.hypot(*way)
        up = (-way[1] / length, way[0] / length)
        for s in range(sides):
            turn = 2 * math.pi * s / sides
            points.append((x + up[0] * size * math.cos(turn), y + up[1] * size * math.cos(turn), z + size * math.sin(turn)))
    faces = []
    for i in range(count - 1):
        for s in range(sides):
            a, b, n = i * sides, (i + 1) * sides, (s + 1) % sides
            faces += [(a + s, b + n, b + s), (a + s, a + n, b + n)]
    for s in range(1, sides - 1):
        faces.append((0, s + 1, s))
        faces.append(((count - 1) * sides, (count - 1) * sides + s, (count - 1) * sides + s + 1))
    return points, faces


def join(*shapes):
    points, faces = [], []
    for more, triangles in shapes:
        faces += [tuple(i + len(points) for i in triangle) for triangle in triangles]
        points += more
    return points, faces


# Each part is a function of the targets' weights, so a target is the part at weight 1 less the part at rest.

def head(smile=0.0):
    points, faces = ball((0, 0, 0), HEAD, 40, 64)
    moved = []
    for x, y, z in points:
        # Sockets for the eyes, then the cheeks, which a smile lifts and fills.
        dent = 0.05 * bump(x, y, EYE[0], EYE[1], 0.11) if z > 0 else 0
        cheek = bump(x, y, 0.23, -0.1, 0.1) if z > 0 else 0
        out = 1 + (0.02 + 0.05 * smile) * cheek
        moved.append((x * out, y * out + 0.03 * smile * cheek, z * out - dent))
    ears = [ball((side * 0.46, 0.0, 0.0), (0.05, 0.1, 0.07), 12, 16) for side in (-1, 1)]
    return join((moved, faces), ball((0, -0.05, 0.49), (0.05, 0.055, 0.06), 14, 20), *ears)


def eyes():
    whites = [ball((side * EYE[0], EYE[1], 0.4), EYE_SIZE, 20, 28) for side in (-1, 1)]
    return join(*whites)


def pupils():
    return join(*[ball((side * (EYE[0] - 0.008), EYE[1] - 0.005, 0.452), (0.045, 0.05, 0.026), 14, 20) for side in (-1, 1)])


def lids(blink=0.0):
    """Two sheets that hang before the eyes, and slide down over them."""
    rows, columns = 9, 21
    points, faces = [], []
    for side in (-1, 1):
        faces += sheet(rows, columns, len(points))
        for r in range(rows):
            for c in range(columns):
                u = -1 + 2 * c / (columns - 1)
                height = 1.08 * EYE_SIZE[1] * math.sqrt(1.02 - u * u)
                top = height + 0.012
                reach = 0.45 * height + (2 * height - 0.45 * height) * blink
                x = side * EYE[0] + u * EYE_SIZE[0] * 1.08
                y = EYE[1] + top - reach * r / (rows - 1)
                z = 0.4 + (EYE_SIZE[2] + 0.014) * math.sqrt(1.05 - u * u)
                # The first row goes back into the brow, so no gap shows from above.
                points.append((x, y, z if r > 0 else 0.38))
    return points, faces


def lip_line(t, lower, smile, frown, opened):
    x = t * (0.15 + 0.05 * smile - 0.02 * frown - 0.03 * opened)
    y = -0.24 + 0.085 * smile * t * t - 0.02 * smile - 0.06 * frown * (t * t - 0.5)
    y += -(0.014 + 0.11 * opened) * (1 - t * t) if lower else (0.01 + 0.02 * opened) * (1 - t * t)
    return x, y, skull(x, y) + 0.008 + (0.02 * smile * t * t)


def lips(smile=0.0, frown=0.0, opened=0.0):
    steps = [-1 + 2 * i / 28 for i in range(29)]
    return join(*[tube([lip_line(t, lower, smile, frown, opened) for t in steps], 0.017) for lower in (False, True)])


def mouth(smile=0.0, frown=0.0, opened=0.0):
    """The dark between the lips."""
    rows, columns = 7, 29
    points = []
    for r in range(rows):
        for i in range(columns):
            t = -1 + 2 * i / (columns - 1)
            x, top, _ = lip_line(t, False, smile, frown, opened)
            _, bottom, _ = lip_line(t, True, smile, frown, opened)
            y = top + (bottom - top) * r / (rows - 1)
            points.append((x, y, skull(x, y) + 0.006 + 0.02 * smile * t * t))
    return points, sheet(rows, columns)


def brows(smile=0.0, frown=0.0):
    sides = []
    for side in (-1, 1):
        path = []
        for i in range(13):
            t = -1 + 2 * i / 12
            inner = 0.5 - 0.5 * side * t
            x = side * EYE[0] + 0.1 * t
            y = 0.25 - 0.02 * t * t + 0.025 * smile - 0.06 * frown * inner + 0.01 * frown
            path.append((x, y, skull(x, y) + 0.012))
        sides.append(tube(path, 0.018))
    return join(*sides)


def bust():
    points, faces = ball((0, -0.98, -0.03), (0.52, 0.3, 0.27), 24, 40)
    neck = ball((0, -0.6, -0.02), (0.15, 0.3, 0.15), 20, 28)
    return join((points, faces), neck)


NECK = (0, -0.75, 0)
SKULL = (0, -0.35, 0)

# name, part, targets, material, joint: 1 is the neck, which holds the shoulders still, and 2 the head.
PARTS = [
    ("head", head, {"smile": {"smile": 1}}, "skin", 2),
    ("eyes", eyes, {}, "white", 2),
    ("pupils", pupils, {}, "dark", 2),
    ("lids", lids, {"blink": {"blink": 1}}, "lid", 2),
    ("lips", lips, {"smile": {"smile": 1}, "frown": {"frown": 1}, "open": {"opened": 1}}, "lip", 2),
    ("mouth", mouth, {"smile": {"smile": 1}, "frown": {"frown": 1}, "open": {"opened": 1}}, "dark", 2),
    ("brows", brows, {"smile": {"smile": 1}, "frown": {"frown": 1}}, "dark", 2),
    ("bust", bust, {}, "shirt", 0),
]

MATERIALS = {
    "skin": (0.80, 0.50, 0.36, 0.55),
    "lid": (0.68, 0.38, 0.27, 0.6),
    "white": (0.9, 0.9, 0.88, 0.2),
    "dark": (0.035, 0.02, 0.02, 0.35),
    "lip": (0.62, 0.2, 0.18, 0.4),
    "shirt": (0.12, 0.3, 0.42, 0.85),
}


def normals(points, faces):
    sums = [[0.0, 0.0, 0.0] for _ in points]
    for a, b, c in faces:
        u = [points[b][i] - points[a][i] for i in range(3)]
        v = [points[c][i] - points[a][i] for i in range(3)]
        n = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
        for p in (a, b, c):
            for i in range(3):
                sums[p][i] += n[i]
    lengths = [math.sqrt(sum(k * k for k in s)) or 1.0 for s in sums]
    return [tuple(k / l for k in s) for s, l in zip(sums, lengths)]


class Glb:
    def __init__(self):
        self.data = bytearray()
        self.views, self.accessors = [], []

    def add(self, rows, kind, component=5126, bounds=False):
        flat = [value for row in rows for value in row]
        self.data += b"\0" * (-len(self.data) % 4)
        start = len(self.data)
        self.data += struct.pack("<%d%s" % (len(flat), {5126: "f", 5123: "H", 5121: "B"}[component]), *flat)
        self.views.append({"buffer": 0, "byteOffset": start, "byteLength": len(self.data) - start})
        accessor = {"bufferView": len(self.views) - 1, "componentType": component, "count": len(rows), "type": kind}
        if bounds:
            # From the stored floats, which a validator compares with.
            columns = list(zip(*[struct.unpack("<%df" % len(row), struct.pack("<%df" % len(row), *row)) for row in rows]))
            accessor["min"], accessor["max"] = [min(c) for c in columns], [max(c) for c in columns]
        self.accessors.append(accessor)
        return len(self.accessors) - 1


def less(a, b):
    return [tuple(round(i - j, 6) for i, j in zip(p, q)) for p, q in zip(a, b)]


def build():
    glb = Glb()
    meshes = []
    nodes = [
        {"name": "body", "children": [1]},
        {"name": "neck", "translation": NECK, "children": [2]},
        {"name": "skull", "translation": tuple(s - n for s, n in zip(SKULL, NECK))},
    ]
    names = list(MATERIALS)
    for name, part, targets, material, joint in PARTS:
        points, faces = part()
        turned = normals(points, faces)
        primitive = {
            "attributes": {
                "POSITION": glb.add(points, "VEC3", bounds=True),
                "NORMAL": glb.add(turned, "VEC3"),
                "JOINTS_0": glb.add([(joint, 0, 0, 0)] * len(points), "VEC4", 5121),
                "WEIGHTS_0": glb.add([(1.0, 0.0, 0.0, 0.0)] * len(points), "VEC4"),
            },
            "indices": glb.add([(i,) for face in faces for i in face], "SCALAR", 5123),
            "material": names.index(material),
        }
        mesh = {"name": name, "primitives": [primitive]}
        if targets:
            primitive["targets"] = []
            for weights in targets.values():
                shape, _ = part(**weights)
                primitive["targets"].append({
                    "POSITION": glb.add(less(shape, points), "VEC3", bounds=True),
                    "NORMAL": glb.add(less(normals(shape, faces), turned), "VEC3"),
                })
            mesh["extras"] = {"targetNames": list(targets)}
        meshes.append(mesh)
        nodes.append({"name": name, "mesh": len(meshes) - 1, "skin": 0})

    def undo(at):
        return (1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -at[0], -at[1], -at[2], 1)

    skin = {"joints": [0, 1, 2], "skeleton": 0, "inverseBindMatrices": glb.add([undo((0, 0, 0)), undo(NECK), undo(SKULL)], "MAT4")}
    node = {node["name"]: i for i, node in enumerate(nodes)}

    def clip(name, turns, weights):
        """turns: (seconds, nod, shake) of the skull in degrees. weights: per mesh, (seconds, a weight per target)."""
        samplers, channels = [], []

        def channel(target, path, times, values, kind):
            samplers.append({"input": glb.add([(t,) for t in times], "SCALAR", bounds=True), "output": glb.add(values, kind)})
            channels.append({"sampler": len(samplers) - 1, "target": {"node": node[target], "path": path}})

        def turn(nod, shake):
            a, b = math.radians(nod) / 2, math.radians(shake) / 2
            return (math.sin(a) * math.cos(b), math.cos(a) * math.sin(b), -math.sin(a) * math.sin(b), math.cos(a) * math.cos(b))

        channel("skull", "rotation", [t[0] for t in turns], [turn(*t[1:]) for t in turns], "VEC4")
        for mesh, keys in weights.items():
            channel(mesh, "weights", [k[0] for k in keys], [(w,) for k in keys for w in k[1]], "SCALAR")
        return {"name": name, "samplers": samplers, "channels": channels}

    blink = [(0, [0]), (0.9, [0]), (1.0, [1]), (1.1, [1]), (1.25, [0]), (2.9, [0]), (3.0, [1]), (3.05, [1]), (3.2, [0]), (4, [0])]
    talk = [(i * 0.125, [0, 0, (0, 0.8, 0.25, 0.6, 0.05, 0.9, 0.3, 0.7)[i % 8]]) for i in range(17)]
    animations = [
        clip("idle", [(0, 0, 0), (1, 3, 5), (2, 0, 0), (3, 3, -5), (4, 0, 0)], {"lids": blink}),
        clip("talk", [(0, 0, 0), (0.5, 5, 0), (1, -2, 3), (1.5, 4, -3), (2, 0, 0)], {"lips": talk, "mouth": talk}),
    ]
    gltf = {
        "asset": {"version": "2.0", "generator": "examples/Faces/art/face.py"},
        "scene": 0,
        "scenes": [{"nodes": [0] + list(range(3, len(nodes)))}],
        "nodes": nodes, "meshes": meshes, "skins": [skin], "animations": animations,
        "materials": [
            {"name": name, "doubleSided": name in ("lid", "dark"),
             "pbrMetallicRoughness": {"baseColorFactor": [r, g, b, 1], "metallicFactor": 0, "roughnessFactor": rough}}
            for name, (r, g, b, rough) in MATERIALS.items()],
        "buffers": [{"byteLength": len(glb.data)}], "bufferViews": glb.views, "accessors": glb.accessors,
    }
    text = json.dumps(gltf, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    data = bytes(glb.data) + b"\0" * (-len(glb.data) % 4)
    chunks = struct.pack("<II", len(text), 0x4E4F534A) + text + struct.pack("<II", len(data), 0x004E4942) + data
    return struct.pack("<III", 0x46546C67, 2, 12 + len(chunks)) + chunks


out = Path(__file__).parent.parent / "content" / "face.glb"
out.write_bytes(build())
print(out.name, out.stat().st_size, "bytes")
