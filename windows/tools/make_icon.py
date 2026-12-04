"""Draws Assets/app.ico: a controller with a mouse pointer resting on its corner, white on a cobalt tile.

The tray icon (Tray.cs, "the icon shape") uses the same shapes and numbers, so keep the two in step.
Run: python windows/tools/make_icon.py   (needs Pillow and NumPy)
"""
from pathlib import Path

import numpy as np
from PIL import Image

# ---- the shape, in a unit square (same numbers as Tray.cs) ----
SHIFT = (0.035, -0.075)   # centres the drawing
BODY = (0.44, 0.40, 0.36, 0.17, 0.15)          # rounded rectangle: centre x, y, half width, half height, corner radius
GRIPS = [(0.25, 0.55, 0.155), (0.63, 0.55, 0.155)]
TIP, SCALE = (0.585, 0.50), 0.62               # where the pointer's tip sits, and its size
POINTER = [(0.30, 0.14), (0.30, 0.80), (0.45, 0.665), (0.555, 0.885), (0.655, 0.84), (0.55, 0.62), (0.74, 0.62)]
DPAD = (0.25, 0.40, 0.075, 0.03)               # centre x, y, arm length, half thickness
BUTTONS = [(0.585, 0.355, 0.034), (0.655, 0.41, 0.034)]

TOP, BOTTOM = np.array([104, 124, 255]), np.array([58, 82, 224])   # cobalt tile, lighter at the top
OUT = Path(__file__).resolve().parents[1] / "src" / "Padvane.App" / "Assets" / "app.ico"

PTR = [(TIP[0] + (x - POINTER[0][0]) * SCALE, TIP[1] + (y - POINTER[0][1]) * SCALE) for x, y in POINTER]


def in_body(u, v):
    cx, cy, hw, hh, r = BODY
    qx = np.maximum(np.abs(u - cx) - (hw - r), 0)
    qy = np.maximum(np.abs(v - cy) - (hh - r), 0)
    hit = qx * qx + qy * qy <= r * r
    for gx, gy, gr in GRIPS:
        hit |= (u - gx) ** 2 + (v - gy) ** 2 <= gr * gr
    return hit


def in_pointer(u, v):
    inside = np.zeros_like(u, dtype=bool)
    j = len(PTR) - 1
    for i in range(len(PTR)):
        (xi, yi), (xj, yj) = PTR[i], PTR[j]
        cross = ((yi > v) != (yj > v)) & (u < (xj - xi) * (v - yi) / (yj - yi + 1e-12) + xi)
        inside ^= cross
        j = i
    return inside


def near_pointer(u, v, gap):
    """Within `gap` of the pointer's outline (the space that keeps it apart from the controller)."""
    best = np.full_like(u, 9.0)
    j = len(PTR) - 1
    for i in range(len(PTR)):
        (ax, ay), (bx, by) = PTR[j], PTR[i]
        dx, dy = bx - ax, by - ay
        t = np.clip(((u - ax) * dx + (v - ay) * dy) / (dx * dx + dy * dy), 0, 1)
        best = np.minimum(best, np.hypot(u - (ax + t * dx), v - (ay + t * dy)))
        j = i
    return best <= gap


def in_details(u, v):
    x, y, arm, half = DPAD
    hit = ((np.abs(u - x) < arm) & (np.abs(v - y) < half)) | ((np.abs(u - x) < half) & (np.abs(v - y) < arm))
    for bx, by, br in BUTTONS:
        hit |= (u - bx) ** 2 + (v - by) ** 2 <= br * br
    return hit


def draw(size: int) -> Image.Image:
    ss = 8
    n = size * ss
    g = (np.arange(n) + 0.5) / n
    U, V = np.meshgrid(g, g)
    fill = 0.92 if size >= 32 else 1.0                     # tile margin
    k = 0.86 if size >= 32 else 0.95                       # drawing size inside the tile
    u = (U - 0.5) / k + 0.5 - SHIFT[0]
    v = (V - 0.5) / k + 0.5 - SHIFT[1]
    gap = 0.045 if size >= 32 else 0.06

    # tile: rounded square
    m = (1 - fill) / 2
    r = 0.22
    qx = np.maximum(np.abs(U - 0.5) - (0.5 - m - r), 0)
    qy = np.maximum(np.abs(V - 0.5) - (0.5 - m - r), 0)
    tile = qx * qx + qy * qy <= r * r

    ptr = in_pointer(u, v)
    body = in_body(u, v) & ~ptr & ~near_pointer(u, v, gap)
    if size >= 32:
        body &= ~in_details(u, v)

    rgb = TOP[None, None, :] + (BOTTOM - TOP)[None, None, :] * V[:, :, None]
    white = np.array([255, 255, 255])
    rgb = np.where(body[:, :, None], rgb + (white - rgb) * 0.88, rgb)   # the controller a touch softer
    rgb = np.where(ptr[:, :, None], white, rgb)                          # the pointer pure white, on top
    alpha = tile.astype(float)

    img = np.dstack([rgb * alpha[:, :, None], alpha * 255])               # premultiplied for clean downsampling
    small = img.reshape(size, ss, size, ss, 4).mean(axis=(1, 3))
    a = small[:, :, 3:4]
    color = np.where(a > 0, small[:, :, :3] / np.maximum(a / 255, 1e-6), 0)
    return Image.fromarray(np.dstack([color, a]).clip(0, 255).astype(np.uint8), "RGBA")


if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 256]
    images = [draw(s) for s in sizes]
    images[-1].save(OUT, format="ICO", sizes=[(s, s) for s in sizes], append_images=images[:-1])
    print(f"wrote {OUT}")
