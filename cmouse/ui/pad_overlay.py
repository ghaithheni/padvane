"""See-through live controller overlay."""
import ctypes
import time
import tkinter as tk

from . import theme
from ..actions import short_action, short_label
from .controller_view import ControllerView
from .overlays import Overlay
from .theme import round_rect
from ..win32 import SetWindowPos, work_area_at


class PadOverlay(Overlay):
    """See-through live picture of the controller that floats over everything. Click-through;
    switched on and off only from the app window or the tray menu."""
    SIZES = [("Small", "s", 0.75), ("Medium", "m", 1.0), ("Large", "l", 1.35)]
    CORNERS = [("Top left", "tl"), ("Top right", "tr"), ("Bottom left", "bl"), ("Bottom right", "br")]

    def __init__(self, app):
        import types
        self.app = app
        mult = {v: m for _, v, m in self.SIZES}.get(app.cfg.get("overlay_size"), 1.0)
        self.k = k = mult * app.dpi
        w, h = int(ControllerView.BW * k), int(ControllerView.BH * k)
        self.cap_h = int(34 * k)
        super().__init__(app.root, w, h + self.cap_h)
        self.canvas.destroy()
        shim = types.SimpleNamespace(S=k, cfg=app.cfg, focus_button=lambda b: None, update_info=lambda: None)
        self.view = ControllerView(self.top, shim, bg=self.KEY, interactive=False, font_k=mult)
        self.view.pack()
        self.cap = tk.Canvas(self.top, width=w, height=self.cap_h, bg=self.KEY, highlightthickness=0)
        self.cap.pack()
        self.font = ("Segoe UI Semibold", max(7, round(9.5 * mult)))
        self.visible = False
        self.target = 0.0
        self.prev_ids = frozenset()
        self.caption, self.cap_until, self.drawn = None, 0.0, None
        self.last_input = time.monotonic()
        self.next_top = 0.0

    def build(self, profile):
        self.view.build(profile)

    def opacity(self):
        return max(0.3, min(1.0, self.app.cfg.get("overlay_opacity", 90) / 100))

    def place(self):
        wa = work_area_at(0, 0)   # primary screen
        m = int(18 * self.app.dpi)
        corner = self.app.cfg.get("overlay_corner", "br")
        x = wa.left + m if corner in ("tl", "bl") else wa.right - self.w - m
        y = wa.top + m if corner in ("tl", "tr") else wa.bottom - self.h - m
        SetWindowPos(self.hwnd, ctypes.c_void_p(-1), x, y, 0, 0, 0x1 | 0x10 | 0x40)

    def show(self):
        if self.job:
            self.top.after_cancel(self.job)
            self.job = None
        self.visible = True
        self.last_input = time.monotonic()
        self.place()

    def close(self):
        self.visible = False
        self.target = 0.0
        self.fade(0.0, self.hide, up=0.12, down=-0.08, top=1.0)

    def _animate(self, target):
        """Called every GUI tick: ease the opacity towards the target (quick in, slow out)."""
        self.target = target
        if abs(self.a - target) < 0.005:
            return
        step = 0.15 if target > self.a else -0.05
        self.a = min(self.a + step, target) if step > 0 else max(self.a + step, target)
        self.alpha(self.a)

    def apply_opacity(self):
        pass  # picked up by the next refresh

    def _draw_caption(self, cap):
        c = self.cap
        c.delete("all")
        self.drawn = cap
        if not cap:
            return
        text, color = cap
        k = self.k
        tid = c.create_text(0, 0, text=text, font=self.font, anchor="w")
        x1, _, x2, _ = c.bbox(tid)
        c.delete(tid)
        w = self.w
        tw = min((x2 - x1) + int(40 * k), w - 2)
        left, h = (w - tw) / 2, self.cap_h
        round_rect(c, left, 3, left + tw, h - 3, (h - 6) / 2, fill=theme.BORDER, outline="")
        round_rect(c, left + 1, 4, left + tw - 1, h - 4, (h - 8) / 2, fill=theme.TOAST_BG, outline="")
        c.create_oval(left + 13 * k, h / 2 - 4 * k, left + 21 * k, h / 2 + 4 * k, fill=color, outline="")
        c.create_text(left + 28 * k, h / 2, text=text, font=self.font, fill=theme.TEXT, anchor="w")

    def refresh(self, live, status, mapping, profile, dz):
        now = time.monotonic()
        connected = status["connected"]
        effective = status["enabled"] and not status["auto_paused"]
        self.view.refresh(live, effective, dz)
        ids = live["ids"]
        mag = lambda v: (v[0] ** 2 + v[1] ** 2) ** 0.5  # noqa: E731
        trig = live.get("t") or (0.0, 0.0)
        if ids or mag(live["l"]) > dz or mag(live["r"]) > dz or max(trig) > 0.05:
            self.last_input = now

        new = ids - self.prev_ids
        self.prev_ids = ids
        if new and self.app.cfg.get("overlay_names"):
            b = sorted(new, key=lambda s: (len(s), s))[0]
            act = mapping.get(b, "none")
            self.caption = (f"{short_label(profile, b)}   ·   {short_action(act)}",
                            theme.ACCENT if act != "none" else theme.MUTED)
        if ids and self.caption:
            self.cap_until = now + 1.0
        if self.caption and now < self.cap_until:
            cap = self.caption
        elif not connected:
            cap = ("No controller", theme.MUTED)
        elif not effective:
            cap = ("Mouse paused", theme.WARN)
        else:
            cap = None
        if cap != self.drawn:
            self._draw_caption(cap)

        idle = (self.app.cfg.get("overlay_autohide") and connected and now - self.last_input > 4.0)
        self._animate(0.0 if idle else self.opacity())
        if now >= self.next_top:  # stay above windows that grabbed "topmost" after us
            self.next_top = now + 2.0
            SetWindowPos(self.hwnd, ctypes.c_void_p(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10)
