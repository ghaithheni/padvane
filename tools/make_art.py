"""Builds the installer and Microsoft Store artwork from the logo (assets/logo.png).

installer/art/  side image (welcome and finish pages) and the small corner logo, several DPI sizes each
store/Assets/   the tile and taskbar images an MSIX package needs
Run: python tools/make_art.py   (needs Pillow and NumPy)
"""
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
LOGO = ROOT / "assets" / "logo.png"
COBALT_DARK, COBALT_LIGHT = (40, 60, 205), (126, 142, 255)


def trimmed() -> Image.Image:
    px = np.array(Image.open(LOGO).convert("RGBA"))
    px[..., 3] = np.where(px[..., 3] >= 240, 255, px[..., 3])
    ys, xs = np.where(px[..., 3] > 8)
    return Image.fromarray(px[ys.min():ys.max() + 1, xs.min():xs.max() + 1])


def fit(art: Image.Image, w: int, h: int, fill: float) -> Image.Image:
    """The logo scaled to `fill` of the box and centred on a transparent canvas."""
    scale = min(w * fill / art.width, h * fill / art.height)
    img = art.resize((max(1, round(art.width * scale)), max(1, round(art.height * scale))), Image.LANCZOS)
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    canvas.alpha_composite(img, ((w - img.width) // 2, (h - img.height) // 2))
    return canvas


def gradient(w: int, h: int) -> Image.Image:
    """The icon's diagonal cobalt, with a soft glow behind where the logo sits."""
    y, x = np.mgrid[0:h, 0:w].astype(float)
    t = np.clip((x / w * 0.35 + y / h * 0.65), 0, 1)[..., None]
    rgb = np.array(COBALT_LIGHT) * (1 - t) + np.array(COBALT_DARK) * t
    d = np.hypot((x - w * 0.5) / w, (y - h * 0.36) / w)
    rgb += (np.clip(1 - d / 0.55, 0, 1) ** 2 * 38)[..., None]
    return Image.fromarray(np.dstack([np.clip(rgb, 0, 255), np.full((h, w), 255.0)]).astype(np.uint8), "RGBA")


def side(art: Image.Image, w: int, h: int) -> Image.Image:
    img = gradient(w, h)
    logo = fit(art, w, w, 0.74)
    shadow = Image.new("RGBA", logo.size, (8, 14, 70, 0))
    shadow.putalpha(logo.getchannel("A").point(lambda a: a * 0.45).filter(ImageFilter.GaussianBlur(w / 28)))
    top = round(h * 0.36 - w / 2)
    img.alpha_composite(shadow, (0, top + round(w / 30)))
    img.alpha_composite(logo, (0, top))
    return img


def store_square(art: Image.Image, size: int, fill: float) -> Image.Image:
    return fit(art, size, size, fill)


if __name__ == "__main__":
    art = trimmed()
    out = ROOT / "installer" / "art"
    out.mkdir(parents=True, exist_ok=True)
    for pct in (100, 150, 200):
        w, h = round(197 * pct / 100), round(377 * pct / 100)
        side(art, w, h).convert("RGB").save(out / f"side-{pct}.bmp")
        s = round(64 * pct / 100)
        fit(art, s, s, 0.96).save(out / f"corner-{pct}.png")

    # MSIX visual assets: plated tiles get the logo with breathing room; unplated taskbar icons fill more
    store = ROOT / "store" / "Assets"
    store.mkdir(parents=True, exist_ok=True)
    for scale in (100, 125, 150, 200, 400):
        f = scale / 100
        store_square(art, round(44 * f), 0.92).save(store / f"Square44x44Logo.scale-{scale}.png")
        store_square(art, round(150 * f), 0.66).save(store / f"Square150x150Logo.scale-{scale}.png")
        store_square(art, round(50 * f), 0.92).save(store / f"StoreLogo.scale-{scale}.png")
        wide = Image.new("RGBA", (round(310 * f), round(150 * f)), (0, 0, 0, 0))
        wide.alpha_composite(fit(art, round(150 * f), round(150 * f), 0.66), (round(80 * f), 0))
        wide.save(store / f"Wide310x150Logo.scale-{scale}.png")
    for size in (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256):
        for kind in ("targetsize", "altform-unplated"):
            name = f"Square44x44Logo.targetsize-{size}.png" if kind == "targetsize" else f"Square44x44Logo.targetsize-{size}_altform-unplated.png"
            img = store_square(art, size, 1.0)
            if size <= 32:
                img = img.filter(ImageFilter.UnsharpMask(radius=0.6, percent=50, threshold=1))
            img.save(store / name)
    print("wrote installer/art and store/Assets")
