"""
Paints the dirt on the camera's lens, content/textures/lens-dirt.png: black where the glass is clean, with
dust, dried drops, smudges and a few fibres that light up when the sun is behind them. The picture is made here from a
fixed seed, so it's our own work and always the same.

Run it with any Python 3. It needs nothing installed: python3 examples/Forest/art/lens_dirt.py
"""

import math
import os
import random
import struct
import zlib

WIDTH, HEIGHT = 1024, 576
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "content", "textures", "lens-dirt.png")

rng = random.Random(465)
light = [[0.0, 0.0, 0.0] for _ in range(WIDTH * HEIGHT)]


def smooth(low, high, x):
    t = min(max((x - low) / (high - low), 0.0), 1.0)
    return t * t * (3.0 - 2.0 * t)


def noise_grid(cells):
    across, down = cells, max(2, cells * HEIGHT // WIDTH)
    grid = [[rng.random() for _ in range(across + 2)] for _ in range(down + 2)]

    def at(x, y):
        u, v = x / WIDTH * across, y / HEIGHT * down
        i, j = int(u), int(v)
        a, b = smooth(0, 1, u - i), smooth(0, 1, v - j)
        top = grid[j][i] * (1 - a) + grid[j][i + 1] * a
        bottom = grid[j + 1][i] * (1 - a) + grid[j + 1][i + 1] * a
        return top * (1 - b) + bottom * b

    return at


GRAIN = noise_grid(140)
CLOUD = noise_grid(9)


def add(x, y, amount, tint):
    if 0 <= x < WIDTH and 0 <= y < HEIGHT and amount > 0.0:
        texel = light[y * WIDTH + x]
        for c in range(3):
            texel[c] += amount * tint[c]


def tint():
    warm = rng.uniform(-0.12, 0.12)
    return (1.0 + warm, 1.0, 1.0 - warm)


def disc(cx, cy, radius, amount, rim, colour, grain):
    """A round spot, evenly lit in the middle with a brighter rim, as an out-of-focus speck of dust is."""
    reach = int(radius * 1.2) + 2
    for y in range(int(cy) - reach, int(cy) + reach + 1):
        for x in range(int(cx) - reach, int(cx) + reach + 1):
            d = math.hypot(x - cx, y - cy) / radius
            shape = 1.0 - smooth(0.86, 1.06, d)
            edge = math.exp(-((d - 0.88) / 0.07) ** 2)
            if shape > 0.0 or edge > 0.01:
                rough = 1.0 - grain + grain * 2.0 * GRAIN(x % WIDTH, y % HEIGHT)
                add(x, y, amount * (shape * (0.5 + 0.2 * d) + rim * edge) * rough, colour)


def smudge(cx, cy, length, width, angle, amount, colour):
    """A finger's smear: a soft streak broken into fine lines along it."""
    c, s = math.cos(angle), math.sin(angle)
    reach = int(length + width)
    ridges = [rng.random() for _ in range(26)]
    for y in range(max(0, int(cy) - reach), min(HEIGHT, int(cy) + reach)):
        for x in range(max(0, int(cx) - reach), min(WIDTH, int(cx) + reach)):
            along = ((x - cx) * c + (y - cy) * s) / length
            across = ((y - cy) * c - (x - cx) * s) / width
            if abs(along) < 1.0 and abs(across) < 1.0:
                fall = (1.0 - along * along) ** 2 * (1.0 - across * across) ** 2
                at = (across + 1.0) * 11.0 + 2.0 * CLOUD(x, y)
                f = smooth(0, 1, at - int(at))
                lines = 0.35 + 0.65 * (ridges[int(at)] * (1 - f) + ridges[int(at) + 1] * f)
                add(x, y, amount * fall * lines * (0.5 + CLOUD(x, y)), colour)


def fibre(x, y, angle, length, amount):
    bend = rng.uniform(-0.02, 0.02)
    for _ in range(length * 2):
        x += math.cos(angle) * 0.5
        y += math.sin(angle) * 0.5
        angle += bend + rng.uniform(-0.03, 0.03)
        for dy in range(-1, 2):
            for dx in range(-1, 2):
                near = math.hypot(int(x) + dx - x, int(y) + dy - y)
                add(int(x) + dx, int(y) + dy, amount * max(0.0, 1.0 - near / 1.4) * 0.5, (1.0, 1.0, 1.0))


# A thin film over the whole glass, thicker in places and towards the edges.
for y in range(HEIGHT):
    for x in range(WIDTH):
        out = math.hypot((x / WIDTH - 0.5) * 1.6, y / HEIGHT - 0.5)
        add(x, y, 0.05 * CLOUD(x, y) ** 2 * (0.5 + out) * (0.6 + 0.8 * GRAIN(x, y)), (1.0, 1.0, 1.0))

for _ in range(7):
    smudge(rng.uniform(0, WIDTH), rng.uniform(0, HEIGHT), rng.uniform(90, 200), rng.uniform(28, 60),
           rng.uniform(0, math.pi), rng.uniform(0.1, 0.22), tint())
for _ in range(70):
    disc(rng.uniform(0, WIDTH), rng.uniform(0, HEIGHT), rng.uniform(9, 30), rng.uniform(0.08, 0.3), 0.5, tint(), 0.5)
for _ in range(420):
    disc(rng.uniform(0, WIDTH), rng.uniform(0, HEIGHT), rng.uniform(1.2, 5), rng.uniform(0.2, 0.8), 0.2, tint(), 0.2)
for _ in range(9):
    fibre(rng.uniform(0, WIDTH), rng.uniform(0, HEIGHT), rng.uniform(0, math.tau), rng.randint(30, 90), 0.5)


def encoded(c):
    c = min(max(c, 0.0), 1.0)
    return round(255 * (c * 12.92 if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055))


def chunk(name, data):
    return struct.pack(">I", len(data)) + name + data + struct.pack(">I", zlib.crc32(name + data))


rows = b"".join(
    b"\0" + bytes(encoded(c) for texel in light[y * WIDTH:(y + 1) * WIDTH] for c in texel) for y in range(HEIGHT))
with open(OUT, "wb") as file:
    file.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", WIDTH, HEIGHT, 8, 2, 0, 0, 0))
               + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))
