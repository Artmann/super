"""Compare aligned screenshots or recordings without holding a video in memory."""
import argparse
import json
import subprocess
from contextlib import contextmanager, ExitStack
from fractions import Fraction
from itertools import zip_longest

import numpy as np


@contextmanager
def frames(path):
    info = subprocess.check_output([
        "ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
        "stream=width,height,r_frame_rate", "-of", "json", path])
    stream = json.loads(info)["streams"][0]
    width, height = stream["width"], stream["height"]
    with subprocess.Popen([
        "ffmpeg", "-v", "error", "-xerror", "-i", path, "-map", "0:v:0",
        "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"
    ], stdout=subprocess.PIPE) as decoder:
        try:
            size = width * height * 3
            yield (width, height, Fraction(stream["r_frame_rate"])), iter(
                lambda: decoder.stdout.read(size), b"")
            if decoder.wait():
                raise ValueError(f"Could not decode {path}")
        finally:
            if decoder.poll() is None:
                decoder.kill()


def compare(before, after):
    with ExitStack() as stack:
        shape, left = stack.enter_context(frames(before))
        other, right = stack.enter_context(frames(after))
        if shape != other:
            raise ValueError("Use the same size and frame rate")
        previous = None
        total = peak = change = count = worst = 0
        for count, (a, b) in enumerate(zip_longest(left, right), 1):
            if a is None or b is None or len(a) != shape[0] * shape[1] * 3 or len(a) != len(b):
                raise ValueError("Mismatched or incomplete frames")
            delta = np.frombuffer(b, np.uint8).astype(np.int16) - np.frombuffer(a, np.uint8)
            error = float(np.abs(delta).mean())
            total += error
            if count == 1 or error > peak:
                peak, worst = error, count
            if previous is not None:
                change += float(np.abs(delta - previous).mean())
            previous = delta
        if not count:
            raise ValueError("No frames")
        print(f"{count} frames, mean absolute RGB difference {total/count:.4f}, "
              f"largest {peak:.4f} at frame {worst}")
        if count > 1:
            print(f"Mean absolute difference in frame-to-frame changes {change/(count-1):.4f}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before")
    parser.add_argument("after")
    args = parser.parse_args()
    compare(args.before, args.after)
