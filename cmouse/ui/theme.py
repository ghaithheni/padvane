"""Colours, fonts and drawing helpers shared by the interface."""



# ---------------- themes ----------------
PALETTES = {
    "dark": dict(BG="#0e1014", PANEL="#161920", PANEL2="#1f232c", BORDER="#2a2f3a", TEXT="#e8eaf0",
                 MUTED="#8a92a6", BODY="#1a1e26", DEEP="#12151b", HUB="#0e1014", KB_BG="#13161c",
                 KEY_SPECIAL="#262b35", TOAST_BG="#1b1f27", WARN="#fbbf24", WARN_BG="#352a0c",
                 INFO="#60a5fa", DANGER="#f87171"),
    "light": dict(BG="#eceff4", PANEL="#ffffff", PANEL2="#eef1f6", BORDER="#d3d9e3", TEXT="#161a22",
                  MUTED="#5f6779", BODY="#e4e8ef", DEEP="#f7f8fb", HUB="#ffffff", KB_BG="#f6f7fa",
                  KEY_SPECIAL="#dfe4ec", TOAST_BG="#ffffff", WARN="#b45309", WARN_BG="#fdf0d5",
                  INFO="#2563eb", DANGER="#dc2626"),
}
# accent name -> (colour on dark theme, colour on light theme)
ACCENTS = {
    "green": ("#4ade80", "#16a34a"), "blue": ("#60a5fa", "#2563eb"), "purple": ("#a78bfa", "#7c3aed"),
    "orange": ("#fb923c", "#ea580c"), "pink": ("#f472b6", "#db2777"), "teal": ("#2dd4bf", "#0d9488"),
}
UI_SCALES = [("Normal", 1.0), ("Large", 1.12), ("Extra large", 1.25)]

BG = PANEL = PANEL2 = BORDER = TEXT = MUTED = BODY = DEEP = HUB = KB_BG = KEY_SPECIAL = TOAST_BG = ""
WARN = WARN_BG = INFO = DANGER = ACCENT = ACCENT_BG = ACCENT_HI = ON_ACCENT = ""
TONES = {}
FONT_SCALE = 1.0
ICON_FONT = "Segoe Fluent Icons"


def blend(c1, c2, t):
    a = [int(c1[i:i + 2], 16) for i in (1, 3, 5)]
    b = [int(c2[i:i + 2], 16) for i in (1, 3, 5)]
    return "#" + "".join(f"{round(a[i] + (b[i] - a[i]) * t):02x}" for i in range(3))


def apply_theme(cfg):
    g = globals()
    theme = cfg.get("theme") if cfg.get("theme") in PALETTES else "dark"
    g.update(PALETTES[theme])
    dark = theme == "dark"
    acc = ACCENTS.get(cfg.get("accent"), ACCENTS["green"])[0 if dark else 1]
    g["ACCENT"] = acc
    g["ACCENT_BG"] = blend(g["PANEL"], acc, 0.17 if dark else 0.13)
    g["ACCENT_HI"] = blend(acc, "#ffffff", 0.35) if dark else blend(acc, "#000000", 0.18)
    g["ON_ACCENT"] = "#0e1014" if dark else "#ffffff"
    g["TONES"] = {"on": acc, "paused": g["WARN"], "off": g["MUTED"], "info": g["INFO"]}
    g["FONT_SCALE"] = float(cfg.get("ui_scale") or 1.0)


def F(size):
    return max(6, round(size * FONT_SCALE))


def round_rect(canvas, x1, y1, x2, y2, r, **kw):
    r = min(r, (x2 - x1) / 2, (y2 - y1) / 2)
    pts = [x1 + r, y1, x2 - r, y1, x2, y1, x2, y1 + r, x2, y2 - r, x2, y2,
           x2 - r, y2, x1 + r, y2, x1, y2, x1, y2 - r, x1, y1 + r, x1, y1]
    return canvas.create_polygon(pts, smooth=True, **kw)
