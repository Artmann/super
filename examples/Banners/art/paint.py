"""
Paints the banner's and the hammock's cloth and writes them to content/textures.

Run it inside Blender, which has numpy, from the Text Editor with the file opened from disk.
Each picture spans its whole sheet, top row at the top edge, as ClothLook maps it, so
the shapes are drawn in metres on the sheet and come out round once it is stretched.

The banner is crimson with an eight-point star in a ring and a hem round its pointed bottom,
an emblem of our own. The hammock is blue with a sun spiral, hemmed sides and zigzag ends.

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


class Canvas:
    """A sheet of width by height metres; X and Y are each pixel's place from the middle of its sides.

    A pointed sheet's middle reaches point metres further down than its sides, as Cloth.Pointed
    builds it, and each column of the picture runs from the top edge to the bottom one. Y is
    still in metres, so its bottom edge is a V below -height / 2.

    wobble moves every pixel up to that many metres in a slow wave, so ruled lines come out
    painted by hand.
    """

    def __init__(self, width, height, colour, point=0.0, wobble=0.0):
        j = (np.arange(SIZE) + 0.5) / SIZE
        u, v = np.meshgrid(j, j)  # rows from the bottom, as Blender stores pixels
        length = height + point * (1 - np.abs(2 * u - 1))
        self.x = (u - 0.5) * width
        self.y = height / 2 - (1 - v) * length
        self.x, self.y = (self.x + wobble * np.sin(self.y * 17 + 1.3) * np.sin(self.x * 9),
                          self.y + wobble * np.sin(self.x * 21 + 0.4) * np.cos(self.y * 7))
        self.colour = np.empty((SIZE, SIZE, 3))
        self.colour[:] = srgb(colour)

    def paint(self, inside, colour):
        """Paints colour where inside, a distance in metres, is above zero."""
        cover = np.clip(inside / SOFT + 0.5, 0, 1)[..., None]
        self.colour = self.colour * (1 - cover) + srgb(colour) * cover

    def save(self, name, seed):
        rng = np.random.default_rng(seed)
        ii, jj = np.meshgrid(np.arange(SIZE), np.arange(SIZE))
        weave = 1 + 0.035 * np.sin(ii * np.pi / 2) * np.sin(jj * np.pi / 2) + rng.normal(0, 0.025, (SIZE, SIZE))
        linear = np.clip(self.colour * weave[..., None], 0, 1)
        encoded = np.where(linear <= 0.0031308, linear * 12.92, 1.055 * linear ** (1 / 2.4) - 0.055)
        rgba = np.ones((SIZE, SIZE, 4), dtype=np.float32)
        rgba[..., :3] = encoded
        image = bpy.data.images.new(name, SIZE, SIZE)
        image.pixels.foreach_set(rgba.ravel())
        image.filepath_raw = os.path.join(OUT, name + ".png")
        image.file_format = "PNG"
        image.save()
        bpy.data.images.remove(image)


def banner():
    RED, DARK, GOLD, SHADE, INK = (0.62, 0.09, 0.09), (0.36, 0.04, 0.05), (0.95, 0.74, 0.30), (0.74, 0.48, 0.15), (0.18, 0.03, 0.03)
    # The sizes BannersGame gives the sheet: width, the length of its sides, and its point.
    width, height, point = 1.0, 1.5, 0.45
    c = Canvas(width, height, RED, point, wobble=0.003)
    side = width / 2 - np.abs(c.x)
    top = height / 2 - c.y
    # How far each pixel is above the pointed bottom edge, square to that edge.
    slope = 2 * point / width
    bottom = (c.y + height / 2 + point * (1 - np.abs(c.x) / (width / 2))) / np.sqrt(1 + slope * slope)
    c.paint(0.045 - side, DARK)
    c.paint(np.minimum(side - 0.052, 0.064 - side), GOLD)
    c.paint(0.13 - top, DARK)
    c.paint(np.minimum(top - 0.137, 0.152 - top), GOLD)
    # A dark hem round the point, a gold line inside it, and a second chevron above.
    c.paint(0.06 - bottom, DARK)
    c.paint(np.minimum(bottom - 0.068, 0.082 - bottom), GOLD)
    c.paint(np.minimum(bottom - 0.15, 0.172 - bottom), GOLD)
    # A gold boss at the tip.
    c.paint(0.03 - np.hypot(c.x, c.y + height / 2 + point - 0.09), INK)
    c.paint(0.024 - np.hypot(c.x, c.y + height / 2 + point - 0.09), GOLD)
    # The emblem: a ring with eight studs round a faceted eight-point star.
    dx, dy = c.x, c.y - 0.1
    r = np.hypot(dx, dy)
    c.paint(0.345 - r, INK)
    c.paint(0.335 - r, GOLD)
    c.paint(0.298 - r, INK)
    c.paint(0.29 - r, DARK)
    for k in range(8):
        a = k * np.pi / 4 + np.pi / 8
        c.paint(0.014 - np.hypot(dx - 0.375 * np.cos(a), dy - 0.375 * np.sin(a)), GOLD)
    step = 2 * np.pi / 8
    phase = (np.arctan2(dy, dx) + np.pi / 2) / step
    off = phase - np.round(phase)
    alpha = np.abs(off) * step
    tip = np.array([0.27, 0.0])
    notch = np.array([0.112 * np.cos(step / 2), 0.112 * np.sin(step / 2)])
    edge = notch - tip
    reach = (tip[0] * edge[1] - tip[1] * edge[0]) / (np.cos(alpha) * edge[1] - np.sin(alpha) * edge[0])
    star = (reach - r) * 0.7
    c.paint(star + 0.007, INK)
    c.paint(star, GOLD)
    c.paint(np.where(off > 0, star, -1), SHADE)
    c.paint(0.05 - r, INK)
    c.paint(0.043 - r, RED)
    c.paint(0.018 - r, GOLD)
    c.save("banner-color", 3)


def hammock():
    BLUE, DEEP, CREAM, ROPE, SUN = (0.20, 0.42, 0.74), (0.11, 0.24, 0.50), (0.97, 0.90, 0.70), (0.82, 0.66, 0.42), (0.99, 0.78, 0.30)
    c = Canvas(0.95, 2.3, BLUE)
    side = 0.475 - np.abs(c.x)
    end = 1.15 - np.abs(c.y)
    # Deep blue hems down the long sides, under the ropes the game draws there, and a cream line.
    c.paint(0.07 - side, DEEP)
    c.paint(np.minimum(side - 0.052, 0.06 - side), CREAM)
    # Zigzags across both ends.
    c.paint(0.12 - end, DEEP)
    zig = 0.16 + 0.035 * np.abs(np.mod(c.x / 0.07, 1.0) - 0.5) * 2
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
    c.save("hammock-color", 5)


if __name__ == "__main__":
    banner()
    hammock()
