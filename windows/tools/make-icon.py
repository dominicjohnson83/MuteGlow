#!/usr/bin/env python3
"""Generates windows/src/MuteGlow/app.ico (red disc, muted-microphone glyph).

Standard library only. Re-run after changing the artwork:
    python3 windows/tools/make-icon.py
"""
import math
import os
import struct
import zlib

SIZES = [16, 24, 32, 48, 64, 128, 256]
SUPERSAMPLE = 4

RED = (255, 31, 36)
DARK_RED = (140, 0, 8)
WHITE = (255, 255, 255)


def seg_dist(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    t = ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)
    t = max(0.0, min(1.0, t))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))


def layers(x, y):
    """Returns the colour at a normalised point, or None when transparent."""
    r = math.hypot(x - 0.5, y - 0.5)
    if r > 0.47:
        return None
    colour = DARK_RED if r > 0.42 else RED

    glyph = (
        seg_dist(x, y, 0.5, 0.30, 0.5, 0.46) < 0.095
        or (abs(math.hypot(x - 0.5, y - 0.46) - 0.19) < 0.03 and y > 0.46)
        or seg_dist(x, y, 0.5, 0.65, 0.5, 0.76) < 0.03
        or seg_dist(x, y, 0.39, 0.77, 0.61, 0.77) < 0.03
    )
    slash_outline = seg_dist(x, y, 0.25, 0.2, 0.75, 0.8) < 0.075
    slash = seg_dist(x, y, 0.25, 0.2, 0.75, 0.8) < 0.04

    if slash:
        return WHITE
    if slash_outline:
        return DARK_RED
    if glyph:
        return WHITE
    return colour


def render(size):
    pixels = bytearray()
    n = SUPERSAMPLE
    for j in range(size):
        for i in range(size):
            acc = [0, 0, 0, 0]
            for sj in range(n):
                for si in range(n):
                    c = layers((i + (si + 0.5) / n) / size, (j + (sj + 0.5) / n) / size)
                    if c is not None:
                        acc[0] += c[0]
                        acc[1] += c[1]
                        acc[2] += c[2]
                        acc[3] += 1
            total = n * n
            if acc[3] == 0:
                pixels += bytes((0, 0, 0, 0))
            else:
                pixels += bytes((acc[0] // acc[3], acc[1] // acc[3], acc[2] // acc[3], 255 * acc[3] // total))
    return bytes(pixels)


def png(size, rgba):
    raw = b"".join(b"\x00" + rgba[y * size * 4:(y + 1) * size * 4] for y in range(size))

    def chunk(tag, data):
        body = tag + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(raw, 9))
        + chunk(b"IEND", b"")
    )


def main():
    frames = [(s, png(s, render(s))) for s in SIZES]
    header = struct.pack("<HHH", 0, 1, len(frames))
    offset = 6 + 16 * len(frames)
    entries = b""
    body = b""
    for size, data in frames:
        entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset + len(body))
        body += data
    target = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "MuteGlow", "app.ico")
    with open(target, "wb") as f:
        f.write(header + entries + body)
    print("wrote", os.path.normpath(target), len(header + entries + body), "bytes")


if __name__ == "__main__":
    main()
