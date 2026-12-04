"""Draws Assets/app.ico: a mouse pointer with a D-pad cut into it, white on a cobalt tile.

The tray icon (Tray.cs) draws the same pointer shape in code, so keep the two in step.
Run: python windows/tools/make_icon.py   (needs Pillow)
"""
from pathlib import Path

from PIL import Image, ImageDraw

# the pointer in a unit square; Tray.cs has the same points
POINTER = [(0.30, 0.14), (0.30, 0.80), (0.45, 0.665), (0.555, 0.885), (0.655, 0.84),
           (0.55, 0.62), (0.74, 0.62)]
PLUS = (0.405, 0.50, 0.095, 0.042)   # centre x, centre y, arm length, half thickness

TOP, BOTTOM = (104, 124, 255), (58, 82, 224)   # cobalt, lighter at the top
OUT = Path(__file__).resolve().parents[1] / "src" / "Padvane.App" / "Assets" / "app.ico"


def draw(size: int) -> Image.Image:
    ss = 8
    big = size * ss
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))

    # tile: a rounded square with a soft vertical gradient
    grad = Image.new("RGBA", (big, big))
    gd = ImageDraw.Draw(grad)
    for y in range(big):
        t = y / (big - 1)
        gd.line([(0, y), (big, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)) + (255,))
    mask = Image.new("L", (big, big), 0)
    inset = big * (0.04 if size >= 24 else 0.0)
    ImageDraw.Draw(mask).rounded_rectangle([inset, inset, big - inset, big - inset], radius=big * 0.24, fill=255)
    img.paste(grad, (0, 0), mask)

    # the pointer, slightly enlarged at small sizes so it stays readable
    k = 1.0 if size >= 32 else 1.12
    cx, cy = 0.52, 0.51
    pts = [((x - cx) * k + 0.5, (y - cy) * k + 0.5) for x, y in POINTER]
    d = ImageDraw.Draw(img)
    d.polygon([(x * big, y * big) for x, y in pts], fill=(255, 255, 255, 255))
    if size >= 24:   # the D-pad only where there are enough pixels to show it
        px, py, arm, half = PLUS
        px, py = (px - cx) * k + 0.5, (py - cy) * k + 0.5
        fill = tuple(round((a + b) / 2) for a, b in zip(TOP, BOTTOM)) + (255,)
        d.rectangle([(px - arm) * big, (py - half) * big, (px + arm) * big, (py + half) * big], fill=fill)
        d.rectangle([(px - half) * big, (py - arm) * big, (px + half) * big, (py + arm) * big], fill=fill)
    return img.resize((size, size), Image.LANCZOS)


if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 256]
    images = [draw(s) for s in sizes]
    images[-1].save(OUT, format="ICO", sizes=[(s, s) for s in sizes], append_images=images[:-1])
    print(f"wrote {OUT}")
