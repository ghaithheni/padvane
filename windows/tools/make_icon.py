"""Builds Assets/app.ico, and the tray icons, from the logo artwork (windows/assets/logo.png).

The artwork is trimmed to its shape and centred on a square with a little room around it. Small sizes get a
touch of sharpening so the D-pad and pointer stay readable at 16 pixels.
Run: python windows/tools/make_icon.py   (needs Pillow and NumPy)
"""
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "assets" / "logo.png"
ASSETS = ROOT / "src" / "Padvane.App" / "Assets"
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def square(art: Image.Image) -> Image.Image:
    px = np.array(art.convert("RGBA"))
    a = px[..., 3]
    px[..., 3] = np.where(a >= 240, 255, a)          # the artwork is opaque; only its edge is soft
    ys, xs = np.where(px[..., 3] > 8)
    px = px[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    h, w = px.shape[:2]
    side = int(max(w, h) / 0.94)                    # a little room so the shape never touches the edge
    canvas = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    canvas.paste(Image.fromarray(px), ((side - w) // 2, (side - h) // 2))
    return canvas


def at(art: Image.Image, size: int) -> Image.Image:
    img = art.resize((size, size), Image.LANCZOS)
    if size <= 32:
        img = img.filter(ImageFilter.UnsharpMask(radius=0.6, percent=60 if size <= 20 else 40, threshold=1))
    return img


if __name__ == "__main__":
    art = square(Image.open(SOURCE))
    images = [at(art, s) for s in SIZES]
    images[-1].save(ASSETS / "app.ico", format="ICO", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    print(f"wrote {ASSETS / 'app.ico'}")
