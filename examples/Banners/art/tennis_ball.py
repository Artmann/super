"""
Paints the tennis ball's felt and its curved white seam, and writes them to content/textures/tennis-ball-color.png.

Run it with any Python that has numpy and Pillow, from the repository root:

    python examples/Banners/art/tennis_ball.py

The picture wraps a sphere from Shapes.Sphere: u goes round the middle and v from pole to pole. The seam is
the classic tennis ball curve, which runs round the ball in two loops and splits it into two equal halves. Each
pixel is turned into a point on the ball and painted white where that point lies near the curve.
"""

from pathlib import Path

import numpy as np
from PIL import Image

WIDTH, HEIGHT = 512, 256

# The curve x = a cos t + b cos 3t, y = a sin t - b sin 3t, z = 2 sqrt(ab) sin 2t lies on the unit sphere when
# a + b = 1. A bigger b makes the loops bulge further round the ball.
A, B = 0.68, 0.32

# The seam is about 4 mm wide on a ball 66 mm across, so this many radians either side of the curve.
SEAM_HALF_WIDTH = 0.055
SOFT_EDGE = 0.02

# Linear colours, written out as sRGB: optic yellow felt and an off-white seam.
FELT = np.array([0.60, 0.72, 0.05])
SEAM = np.array([0.85, 0.85, 0.80])


def seam_curve(samples: int = 1200) -> np.ndarray:
    t = np.linspace(0.0, 2.0 * np.pi, samples, endpoint=False)
    return np.stack(
        [
            A * np.cos(t) + B * np.cos(3 * t),
            A * np.sin(t) - B * np.sin(3 * t),
            2.0 * np.sqrt(A * B) * np.sin(2 * t),
        ],
        axis=1,
    )


def main() -> None:
    u = (np.arange(WIDTH) + 0.5) / WIDTH
    v = (np.arange(HEIGHT) + 0.5) / HEIGHT
    around, down = np.meshgrid(u * 2.0 * np.pi, v * np.pi)
    points = np.stack(
        [np.sin(down) * np.cos(around), np.cos(down), np.sin(down) * np.sin(around)], axis=-1
    ).reshape(-1, 3)

    # The angle to the nearest point on the curve, in chunks so the table of every pair stays small.
    curve = seam_curve()
    nearest = np.empty(len(points))
    for start in range(0, len(points), 8192):
        dots = points[start : start + 8192] @ curve.T
        nearest[start : start + 8192] = np.arccos(np.clip(dots.max(axis=1), -1.0, 1.0))
    nearest = nearest.reshape(HEIGHT, WIDTH)

    # Felt is fuzzy, so it gets a little fine noise and a few slightly darker patches.
    rng = np.random.default_rng(7)
    fine = rng.normal(0.0, 0.035, (HEIGHT, WIDTH))
    coarse = Image.fromarray(rng.normal(0.0, 0.03, (HEIGHT // 16, WIDTH // 16)).astype(np.float32), mode="F")
    patches = np.asarray(coarse.resize((WIDTH, HEIGHT), Image.Resampling.BICUBIC))
    felt = FELT[None, None, :] * (1.0 + fine + patches)[..., None]

    seam = np.clip((SEAM_HALF_WIDTH + SOFT_EDGE - nearest) / SOFT_EDGE, 0.0, 1.0)[..., None]
    colour = felt * (1.0 - seam) + SEAM[None, None, :] * seam

    srgb = np.clip(colour, 0.0, 1.0) ** (1.0 / 2.2)
    out = Path(__file__).resolve().parents[1] / "content" / "textures" / "tennis-ball-color.png"
    Image.fromarray((srgb * 255.0 + 0.5).astype(np.uint8)).save(out)
    print(f"wrote {out}")


if __name__ == "__main__":
    main()
