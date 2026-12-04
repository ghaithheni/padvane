"""Borderless always-on-top overlays: toast, quick menu, cursor ring, crosshair."""
import ctypes
import tkinter as tk

from . import theme
from ..actions import ACTION_GLYPH, short_action
from .theme import F, round_rect
from ..win32 import GetCursorPos, GetParent, GetWindowLongW, POINT, SetWindowLongW, SetWindowPos, work_area_at


# ---------------- overlays ----------------
class Overlay:
    """Borderless, never-focused topmost window with a transparent background."""
    KEY = "#010203"

    def __init__(self, root, w, h, click_through=True):
        self.w, self.h = w, h
        self.top = top = tk.Toplevel(root)
        top.overrideredirect(True)
        top.attributes("-topmost", True)
        top.configure(bg=self.KEY)
        top.attributes("-transparentcolor", self.KEY)
        top.attributes("-alpha", 0.0)
        self.canvas = tk.Canvas(top, width=w, height=h, bg=self.KEY, highlightthickness=0)
        self.canvas.pack()
        top.geometry(f"{w}x{h}+-4000+-4000")
        top.update_idletasks()
        self.hwnd = GetParent(top.winfo_id()) or top.winfo_id()
        ex = GetWindowLongW(self.hwnd, -20)
        # WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED (+ WS_EX_TRANSPARENT = click-through)
        SetWindowLongW(self.hwnd, -20, ex | 0x08000000 | 0x80 | 0x80000 | (0x20 if click_through else 0))
        self.a = 0.0
        self.job = None

    def center_on(self, x, y, clamp=True):
        left, top = x - self.w // 2, y - self.h // 2
        if clamp:
            wa = work_area_at(x, y)
            left = max(wa.left, min(left, wa.right - self.w))
            top = max(wa.top, min(top, wa.bottom - self.h))
        SetWindowPos(self.hwnd, ctypes.c_void_p(-1), left, top, 0, 0, 0x1 | 0x10 | 0x40)
        return left, top

    def alpha(self, a):
        self.top.attributes("-alpha", a)

    def hide(self):
        self.alpha(0.0)
        SetWindowPos(self.hwnd, None, -4000, -4000, 0, 0, 0x1 | 0x4 | 0x10)

    def fade(self, target, then=None, up=0.25, down=-0.25, top=0.97):
        if self.job:
            self.top.after_cancel(self.job)
            self.job = None
        step = up if target > self.a else down
        self.a = min(max(self.a + step, 0.0), top)
        self.alpha(self.a)
        if (step > 0 and self.a < target) or (step < 0 and self.a > target):
            self.job = self.top.after(14, lambda: self.fade(target, then, up, down, top))
        elif then:
            then()


class Toast(Overlay):
    def __init__(self, root, scale):
        self.S = scale
        super().__init__(root, int(520 * scale), int(56 * scale))
        self.hold = None

    def show(self, text, color):
        c, S = self.canvas, self.S
        font = ("Segoe UI Semibold", F(10))
        c.delete("all")
        tid = c.create_text(0, 0, text=text, font=font, anchor="w")
        x1, _, x2, _ = c.bbox(tid)
        c.delete(tid)
        tw = min((x2 - x1) + int(64 * S), self.w - 4)
        left = (self.w - tw) / 2
        round_rect(c, left, 2, left + tw, self.h - 2, self.h / 2, fill=theme.BORDER, outline="")
        round_rect(c, left + 1, 3, left + tw - 1, self.h - 3, self.h / 2, fill=theme.TOAST_BG, outline="")
        c.create_oval(left + 20 * S, self.h / 2 - 5 * S, left + 30 * S, self.h / 2 + 5 * S, fill=color, outline="")
        c.create_text(left + 42 * S, self.h / 2, text=text, font=font, fill=theme.TEXT, anchor="w")
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        wa = work_area_at(pt.x, pt.y)
        self.center_on((wa.left + wa.right) // 2, wa.bottom - self.h // 2 - int(30 * S), clamp=False)
        if self.hold:
            self.top.after_cancel(self.hold)
        self.fade(0.97, lambda: self._later(), up=0.18, down=-0.08)

    def _later(self):
        self.hold = self.top.after(1500, lambda: self.fade(0.0, self.hide, up=0.18, down=-0.08))


class RadialMenu(Overlay):
    def __init__(self, root, scale):
        self.S = scale
        size = int(340 * scale)
        super().__init__(root, size, size)
        self.items, self.sel = [], None

    def open(self, x, y, items):
        self.items, self.sel = items, None
        self.draw()
        self.center_on(x, y)
        self.fade(0.97, up=0.33)

    def select(self, idx):
        self.sel = idx
        self.draw()

    def close(self):
        self.fade(0.0, self.hide, up=0.33)

    def draw(self):
        import math
        c, S = self.canvas, self.S
        c.delete("all")
        cx = cy = self.w / 2
        R = self.w / 2 - 4 * S
        r_in = R * 0.42
        lw = max(1, int(2 * S))
        c.create_oval(cx - R, cy - R, cx + R, cy + R, fill=theme.DEEP, outline=theme.BORDER, width=lw)
        for i, act in enumerate(self.items):
            on = i == self.sel
            start = 90 - i * 45 - 22.5 + 1.5
            box = (cx - R + 3 * S, cy - R + 3 * S, cx + R - 3 * S, cy + R - 3 * S)
            c.create_arc(*box, start=start, extent=42, style="pieslice",
                         fill=theme.ACCENT_BG if on else theme.PANEL, outline=theme.ACCENT if on else "", width=lw if on else 1)
            ang = math.radians(i * 45)
            gx, gy = cx + math.sin(ang) * R * 0.71, cy - math.cos(ang) * R * 0.71
            c.create_text(gx, gy, text=ACTION_GLYPH.get(act, "") or "",
                          font=(theme.ICON_FONT, F(18)), fill=theme.ACCENT if on else theme.TEXT)
        c.create_oval(cx - r_in, cy - r_in, cx + r_in, cy + r_in, fill=theme.HUB, outline=theme.BORDER, width=lw)
        if self.sel is None:
            title, hint = "Quick menu", "Point the stick,\nthen let go"
        else:
            title, hint = short_action(self.items[self.sel]), "Let go to run"
        c.create_text(cx, cy - 9 * S, text=title, font=("Segoe UI Semibold", F(11)), fill=theme.TEXT,
                      width=r_in * 1.8, justify="center")
        c.create_text(cx, cy + 16 * S, text=hint, font=("Segoe UI", F(8)), fill=theme.MUTED, justify="center")


class CursorRing(Overlay):
    """A ring that closes in on the mouse cursor so it's easy to spot."""

    def __init__(self, root, scale):
        self.S = scale
        size = int(240 * scale)
        super().__init__(root, size, size)
        self.anim = None

    def play(self):
        if self.anim:
            self.top.after_cancel(self.anim)
        self._frame(0)

    def _frame(self, i, n=24):
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        self.center_on(pt.x, pt.y, clamp=False)
        t = i / n
        ease = 1 - (1 - t) ** 3
        S, c = self.S, self.canvas
        c.delete("all")
        cx = cy = self.w / 2
        r = (self.w / 2 - 8 * S) * (1 - ease) + 18 * S * ease
        c.create_oval(cx - r, cy - r, cx + r, cy + r, outline=theme.ACCENT, width=max(2, int(5 * S)))
        r2 = r * 0.55
        if r2 > 10 * S:
            c.create_oval(cx - r2, cy - r2, cx + r2, cy + r2, outline=theme.ACCENT, width=max(1, int(2 * S)))
        self.alpha(0.95 if t < 0.7 else max(0.0, 0.95 * (1 - (t - 0.7) / 0.3)))
        if i < n:
            self.anim = self.top.after(16, lambda: self._frame(i + 1, n))
        else:
            self.anim = None
            self.hide()


class Crosshair(Overlay):
    """Precision-mode crosshair that follows the cursor."""

    def __init__(self, root, scale):
        self.S = scale
        size = int(96 * scale)
        super().__init__(root, size, size)
        self.on = False
        self.loop = None
        c, S = self.canvas, scale
        m = size / 2
        lw = max(2, int(2 * S))
        for x1, y1, x2, y2 in ((m, 6 * S, m, m - 12 * S), (m, m + 12 * S, m, size - 6 * S),
                               (6 * S, m, m - 12 * S, m), (m + 12 * S, m, size - 6 * S, m)):
            c.create_line(x1, y1, x2, y2, fill=theme.ACCENT, width=lw, capstyle="round")
        r = 20 * S
        c.create_oval(m - r, m - r, m + r, m + r, outline=theme.ACCENT, width=max(1, int(1.5 * S)), dash=(3, 4))

    def show(self):
        if self.on:
            return
        self.on = True
        self._follow()
        self.fade(0.9, up=0.3)

    def hide_now(self):
        self.on = False
        if self.loop:
            self.top.after_cancel(self.loop)
            self.loop = None
        self.fade(0.0, self.hide, down=-0.3)

    def _follow(self):
        if not self.on:
            return
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        self.center_on(pt.x, pt.y, clamp=False)
        self.loop = self.top.after(12, self._follow)
