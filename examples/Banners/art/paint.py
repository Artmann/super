"""
Paints the banner's and the hammock's cloth and writes them to content/textures.

Run it inside Blender, which has numpy, from the Text Editor with the file opened from disk.
Each picture spans its whole sheet, top row at the top edge, as ClothLook maps it, so
the shapes are drawn in metres on the sheet and come out round once it is stretched.
Both sheets are gathered, so their cloth is wider than the space it hangs in, and they
are painted at that wider size. The hammock's sheet runs from bar to bar, so its width
is its length.

The banner is a worn wine red with gold bands down its sides that meet in a chevron, an
eight-point star in a ring, an emblem of our own, and a bottom torn ragged with a few holes.
The tears and holes are in the colour's alpha, which BannersGame cuts out with a dithered
surface. The hammock is blue with a sun spiral, hemmed sides and zigzag ends.

Each also gets a surface texture, metalness in red and roughness in green, so the gold
thread shines a little and the cloth is rougher where it is worn.

The other textures were baked in Blender and are kept as files: wood-color.png from a
tileable noise grain, towel and sheet from Poly Haven's terry_cloth and rough_linen, and
the rack's from rusty_metal_04, all CC0.
"""

import bpy
import numpy as np
import os

SIZE = 1024
SOFT = 0.0024  # metres of edge blur, about a pixel
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "content", "textures")


def srgb(c):
    return np.array([((x + 0.055) / 1.055) ** 2.4 for x in c])


def noise(rng, cells, octaves=4):
    """Smooth value noise from 0 to 1 over the picture, cells blobs across at its largest."""
    total = np.zeros((SIZE, SIZE))
    weight = 0.0
    amplitude = 1.0
    for _ in range(octaves):
        grid = rng.random((cells + 1, cells + 1))
        t = np.arange(SIZE) * cells / SIZE
        i = t.astype(int)
        f = t - i
        f = f * f * (3 - 2 * f)
        a, b = np.ix_(i, i)
        fy, fx = np.ix_(f, f)
        top = grid[a, b] * (1 - fx) + grid[a, b + 1] * fx
        bottom = grid[a + 1, b] * (1 - fx) + grid[a + 1, b + 1] * fx
        total += amplitude * (top * (1 - fy) + bottom * fy)
        weight += amplitude
        amplitude *= 0.5
        cells *= 2
    return total / weight


class Canvas:
    """A sheet of width by height metres; X and Y are each pixel's place from the middle of its sides.

    A pointed sheet's middle reaches point metres further down than its sides, as Cloth.Pointed
    builds it, and each column of the picture runs from the top edge to the bottom one. Y is
    still in metres, so its bottom edge is a V below -height / 2.

    wobble moves every pixel up to that many metres in a slow wave, so ruled lines come out
    painted by hand.
    """

    def __init__(self, width, height, colour, point=0.0, wobble=0.0, roughness=0.9):
        j = (np.arange(SIZE) + 0.5) / SIZE
        u, v = np.meshgrid(j, j)  # rows from the bottom, as Blender stores pixels
        length = height + point * (1 - np.abs(2 * u - 1))
        self.x = (u - 0.5) * width
        self.y = height / 2 - (1 - v) * length
        self.x, self.y = (self.x + wobble * np.sin(self.y * 17 + 1.3) * np.sin(self.x * 9),
                          self.y + wobble * np.sin(self.x * 21 + 0.4) * np.cos(self.y * 7))
        self.colour = np.empty((SIZE, SIZE, 3))
        self.colour[:] = srgb(colour)
        self.alpha = np.ones((SIZE, SIZE))
        self.metal = np.zeros((SIZE, SIZE))
        self.rough = np.full((SIZE, SIZE), roughness)

    def paint(self, inside, colour, metal=None, rough=None):
        """Paints colour where inside, a distance in metres, is above zero, and its metalness and roughness if given."""
        cover = np.clip(inside / SOFT + 0.5, 0, 1)
        self.colour = self.colour * (1 - cover[..., None]) + srgb(colour) * cover[..., None]
        if metal is not None:
            self.metal = self.metal * (1 - cover) + metal * cover
        if rough is not None:
            self.rough = self.rough * (1 - cover) + rough * cover

    def shade(self, factor):
        """Multiplies the colour by factor, a number or a picture of them."""
        self.colour = self.colour * np.asarray(factor)[..., None] if np.ndim(factor) else self.colour * factor

    def cut(self, inside):
        """Cuts the cloth away where inside, a distance in metres, is above zero."""
        self.alpha = np.minimum(self.alpha, np.clip(0.5 - inside / SOFT, 0, 1))

    def save(self, name, seed):
        rng = np.random.default_rng(seed)
        ii, jj = np.meshgrid(np.arange(SIZE), np.arange(SIZE))
        weave = 1 + 0.035 * np.sin(ii * np.pi / 2) * np.sin(jj * np.pi / 2) + rng.normal(0, 0.025, (SIZE, SIZE))
        linear = np.clip(self.colour * weave[..., None], 0, 1)
        encoded = np.where(linear <= 0.0031308, linear * 12.92, 1.055 * linear ** (1 / 2.4) - 0.055)
        rgba = np.ones((SIZE, SIZE, 4), dtype=np.float32)
        rgba[..., :3] = encoded
        rgba[..., 3] = self.alpha
        write(name + "-color", rgba)
        surface = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
        surface[..., 0] = self.metal
        surface[..., 1] = np.clip(self.rough * weave, 0.05, 1)
        surface[..., 3] = 1
        write(name + "-surface", surface, linear=True)


def write(name, rgba, linear=False):
    image = bpy.data.images.new(name, SIZE, SIZE, alpha=True, is_data=linear)
    if linear:
        image.colorspace_settings.name = "Non-Color"
    image.pixels.foreach_set(rgba.ravel())
    image.filepath_raw = os.path.join(OUT, name + ".png")
    image.file_format = "PNG"
    image.save()
    bpy.data.images.remove(image)


def banner():
    WINE, DEEP, GOLD, SHADE, INK = (0.50, 0.06, 0.09), (0.26, 0.025, 0.05), (0.92, 0.68, 0.28), (0.66, 0.42, 0.13), (0.14, 0.025, 0.035)
    rng = np.random.default_rng(11)
    # The sizes BannersGame gives the sheet: width with its gather, the length of its sides, and its point.
    width, height, point = 1.0 * 1.3, 1.5, 0.45
    c = Canvas(width, height, WINE, point, wobble=0.004, roughness=0.88)

    # Mottled dye, darker in blotches and towards the bottom, where it has hung in the weather longest.
    blotch = noise(rng, 6)
    grain = noise(rng, 24, 3)
    fall = np.clip((0.75 - c.y) / 1.9, 0, 1)
    c.colour = srgb(DEEP) + (srgb(WINE) - srgb(DEEP)) * np.clip(0.35 + 0.9 * blotch - 0.35 * fall, 0, 1)[..., None]
    c.rough = 0.8 + 0.18 * grain

    side = width / 2 - np.abs(c.x)
    top = height / 2 - c.y
    slope = 2 * point / width
    bottom = (c.y + height / 2 + point * (1 - np.abs(c.x) / (width / 2))) / np.sqrt(1 + slope * slope)

    # A deep hem round the sides and top, where the cloth is folded over and sewn, with the loops for the rings on top.
    c.paint(0.04 - np.minimum(side, top), DEEP, rough=0.95)
    # Wide gold bands inset down both sides, meeting in a chevron above the torn bottom.
    band = np.minimum(side, bottom - 0.16)
    c.paint(np.minimum(band - 0.066, 0.184 - band), INK)
    c.paint(np.minimum(band - 0.074, 0.176 - band), GOLD, metal=0.55, rough=0.42)
    c.paint(np.minimum(band - 0.096, 0.104 - band), SHADE)
    c.paint(np.minimum(band - 0.146, 0.154 - band), SHADE)
    # A thin gold line inside the bands.
    c.paint(np.minimum(band - 0.212, 0.222 - band), GOLD, metal=0.55, rough=0.42)

    # The emblem, larger than before: a ring with eight studs round a faceted eight-point star.
    dx, dy = c.x, c.y - 0.12
    r = np.hypot(dx, dy)
    c.paint(0.4 - r, INK)
    c.paint(0.39 - r, GOLD, metal=0.55, rough=0.42)
    c.paint(0.35 - r, INK)
    c.paint(0.341 - r, DEEP, metal=0.0, rough=0.9)
    for k in range(8):
        a = k * np.pi / 4 + np.pi / 8
        stud = np.hypot(dx - 0.37 * np.cos(a), dy - 0.37 * np.sin(a))
        c.paint(0.017 - stud, INK)
        c.paint(0.012 - stud, SHADE)
    step = 2 * np.pi / 8
    phase = (np.arctan2(dy, dx) + np.pi / 2) / step
    off = phase - np.round(phase)
    alpha = np.abs(off) * step
    tip = np.array([0.32, 0.0])
    notch = np.array([0.13 * np.cos(step / 2), 0.13 * np.sin(step / 2)])
    edge = notch - tip
    reach = (tip[0] * edge[1] - tip[1] * edge[0]) / (np.cos(alpha) * edge[1] - np.sin(alpha) * edge[0])
    star = (reach - r) * 0.7
    c.paint(star + 0.008, INK)
    c.paint(star, GOLD, metal=0.55, rough=0.42)
    c.paint(np.where(off > 0, star, -1), SHADE)
    c.paint(0.06 - r, INK)
    c.paint(0.052 - r, WINE, metal=0.0, rough=0.85)
    c.paint(0.022 - r, GOLD, metal=0.55, rough=0.42)

    # Wear: the gold is rubbed thin in patches, and dirt gathers low down.
    rub = noise(rng, 10)
    worn = np.clip((rub - 0.62) * 4, 0, 1) * (c.metal > 0.1)
    c.colour = c.colour * (1 - 0.45 * worn[..., None]) + srgb(DEEP) * 0.45 * worn[..., None]
    c.metal = c.metal * (1 - 0.6 * worn)
    c.rough = c.rough + (0.85 - c.rough) * 0.6 * worn
    c.shade(1 - 0.35 * fall * noise(rng, 8))

    # The torn bottom: ragged tongues along the whole edge, a few rips that run further up, and frayed holes.
    ragged = noise(rng, 40, 3)
    tongues = 0.5 + 0.5 * np.sin(c.x * 47 + 3 * np.sin(c.x * 13))
    torn = 0.035 + 0.07 * tongues ** 2 + 0.06 * ragged
    for x0, depth, half in ((-0.38, 0.27, 0.05), (0.07, 0.19, 0.04), (0.33, 0.24, 0.06)):
        torn = np.maximum(torn, depth * (1 - np.abs(c.x - x0) / half) + 0.04 * ragged)
    tear = torn - bottom
    holes = np.full((SIZE, SIZE), -1.0)
    for hx, hy, size in ((-0.24, -0.62, 0.045), (0.21, -0.86, 0.035), (-0.05, -0.32, 0.022), (0.42, -0.5, 0.028)):
        holes = np.maximum(holes, size * (0.7 + 0.6 * ragged) - np.hypot(c.x - hx, (c.y - hy) * 0.8))
    gone = np.maximum(tear, holes)
    # Scorched, frayed cloth round every tear and hole.
    c.shade(1 - 0.6 * np.clip(1 + gone / 0.03, 0, 1))
    c.rough = np.where(gone > -0.03, 0.97, c.rough)
    c.cut(gone)
    c.save("banner", 3)


def hammock():
    BLUE, DEEP, CREAM, ROPE, SUN = (0.20, 0.42, 0.74), (0.11, 0.24, 0.50), (0.97, 0.90, 0.70), (0.82, 0.66, 0.42), (0.99, 0.78, 0.30)
    rng = np.random.default_rng(5)
    # The canvas from bar to bar, with its gather, and across.
    length, width = 2.24 * 1.05, 0.95
    c = Canvas(length, width, BLUE, roughness=0.85)
    # Sun-faded in patches, and darker and smoother down the middle, where it is lain on.
    fade = noise(rng, 5)
    middle = np.clip(1 - np.abs(c.y) / (width / 2), 0, 1) * np.clip(1 - np.abs(c.x) / (length / 2), 0, 1)
    c.shade(0.85 + 0.25 * fade - 0.15 * middle)
    c.rough = 0.88 - 0.12 * middle + 0.08 * noise(rng, 20, 3)
    side = width / 2 - np.abs(c.y)
    end = length / 2 - np.abs(c.x)
    # Deep blue hems down the long sides, under the ropes the game draws there, and a cream line.
    c.paint(0.07 - side, DEEP)
    c.paint(np.minimum(side - 0.052, 0.06 - side), CREAM)
    # Zigzags across both ends.
    c.paint(0.12 - end, DEEP)
    zig = 0.16 + 0.035 * np.abs(np.mod(c.y / 0.07, 1.0) - 0.5) * 2
    c.paint(np.minimum(end - 0.12, zig - end), CREAM)
    c.paint(np.minimum(end - 0.03, 0.05 - end), ROPE)
    # The sun: twelve rays, a ring and a spiral.
    r = np.hypot(c.x, c.y)
    turn = np.arctan2(c.y, c.x)
    sector = 2 * np.pi / 12
    a = np.abs(np.mod(turn, sector) - sector / 2)
    half = np.clip((0.33 - r) / 0.1, 0, 1) * sector * 0.32
    c.paint(np.minimum(np.minimum(r - 0.215, 0.33 - r), (half - a) * r), SUN)
    c.paint(0.2 - r, SUN)
    c.paint(0.175 - r, DEEP)
    pitch = 0.03 / (2 * np.pi)
    t = (r / pitch - turn) / (2 * np.pi)
    c.paint(np.minimum(0.0075 - np.abs(t - np.round(t)) * 2 * np.pi * pitch, 0.165 - r), SUN)
    c.paint(0.02 - r, SUN)
    c.shade(0.92 + 0.08 * fade)
    c.save("hammock", 5)


if __name__ == "__main__":
    banner()
    hammock()
