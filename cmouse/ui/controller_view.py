"""Interactive picture of the controller."""
import tkinter as tk

from . import theme
from .theme import blend, round_rect


class ControllerView(tk.Canvas):
    """Interactive picture of the controller: lights up live, hover to inspect, click to edit."""
    BW, BH = 300, 200

    def __init__(self, master, app, bg=None, interactive=True, font_k=None):
        self.app, self.S = app, app.S
        self.interactive, self.fk = interactive, font_k
        super().__init__(master, width=int(self.BW * self.S), height=int(self.BH * self.S),
                         bg=bg or theme.PANEL, highlightthickness=0)
        self.profile = None
        self.elements = {}
        self.hover = None
        self.lit = set()
        self._tcol = {}

    def p(self, *xy):
        return [v * self.S for v in xy]

    def _f(self, size):
        return max(6, round(size * (self.fk or theme.FONT_SCALE)))

    def build(self, profile):
        self.delete("all")
        self.profile = profile
        self.elements, self.lit, self._tcol = {}, set(), {}
        F = self._f  # noqa: N806
        S = self.S
        body = [(70, 40), (150, 36), (230, 40), (268, 52), (286, 90), (292, 150), (284, 186), (262, 196),
                (240, 184), (214, 150), (150, 146), (86, 150), (60, 184), (38, 196), (16, 186), (8, 150),
                (14, 90), (32, 52)]
        xinput = profile == "xinput"
        emap = ({"A": "A", "B": "B", "X": "X", "Y": "Y", "L": "LB", "R": "RB", "ZL": "LT", "ZR": "RT",
                 "minus": "Back", "plus": "Start", "LS": "LS", "RS": "RS"} if xinput else
                {"B": "1", "A": "2", "Y": "3", "X": "4", "L": "5", "R": "6", "ZL": "7", "ZR": "8",
                 "minus": "9", "plus": "10", "LS": "11", "RS": "12", "home": "13", "capture": "14"})
        for d in ("Up", "Down", "Left", "Right"):
            emap[d] = d
        names = ({"L": "LB", "R": "RB", "ZL": "LT", "ZR": "RT", "minus": "Back", "plus": "Start"} if xinput else
                 {"L": "L", "R": "R", "ZL": "ZL", "ZR": "ZR", "minus": "−", "plus": "+"})
        for el, (x1, y1, x2, y2) in {"ZL": (44, 6, 100, 22), "ZR": (200, 6, 256, 22),
                                     "L": (46, 24, 112, 42), "R": (188, 24, 254, 42)}.items():
            shape = round_rect(self, *self.p(x1, y1, x2, y2), 7 * S, fill=theme.PANEL2, outline=theme.BORDER)
            txt = self.create_text(*self.p((x1 + x2) / 2, (y1 + y2) / 2 - (2 if el in ("L", "R") else 0)),
                                   text=names[el], font=("Segoe UI Semibold", F(7)), fill=theme.MUTED)
            self._add_el(el, emap.get(el), shape, txt)
        self.create_polygon([v * S for pt in body for v in pt], smooth=True, fill=theme.BODY, outline=theme.BORDER,
                            width=max(1, int(2 * S)))
        for el, (cx, cy) in {"LS": (78, 88), "RS": (188, 128)}.items():
            ring = self.create_oval(*self.p(cx - 21, cy - 21, cx + 21, cy + 21), fill=theme.DEEP, outline=theme.BORDER,
                                    width=max(1, int(2 * S)))
            dot = self.create_oval(*self.p(cx - 11, cy - 11, cx + 11, cy + 11), fill=theme.PANEL2, outline=theme.MUTED)
            self._add_el(el, emap.get(el), dot, None, ring=ring, center=(cx, cy))
        dp = {"Up": (106, 108, 118, 122), "Down": (106, 134, 118, 148),
              "Left": (92, 122, 106, 134), "Right": (118, 122, 132, 134)}
        self.create_rectangle(*self.p(106, 122, 118, 134), fill=theme.PANEL2, outline="")
        for el, box in dp.items():
            self._add_el(el, el, self.create_rectangle(*self.p(*box), fill=theme.PANEL2, outline=theme.BORDER), None)
        top_, right_, bottom_, left_ = (222, 70), (240, 88), (222, 106), (204, 88)
        layout = ({"Y": top_, "B": right_, "A": bottom_, "X": left_} if xinput else
                  {"X": top_, "A": right_, "B": bottom_, "Y": left_})
        for el, (cx, cy) in layout.items():
            shape = self.create_oval(*self.p(cx - 9, cy - 9, cx + 9, cy + 9), fill=theme.PANEL2, outline=theme.BORDER)
            txt = self.create_text(*self.p(cx, cy), text=el, font=("Segoe UI Semibold", F(8)), fill=theme.MUTED)
            self._add_el(el, emap.get(el), shape, txt)
        for el, (x1, y1, x2, y2) in {"minus": (120, 60, 140, 72), "plus": (160, 60, 180, 72)}.items():
            if xinput:
                x1, x2 = x1 - 8, x2 + 8
            shape = round_rect(self, *self.p(x1, y1, x2, y2), 6 * S, fill=theme.PANEL2, outline=theme.BORDER)
            txt = self.create_text(*self.p((x1 + x2) / 2, (y1 + y2) / 2), text=names[el],
                                   font=("Segoe UI Semibold", F(6 if xinput else 8)), fill=theme.MUTED)
            self._add_el(el, emap.get(el), shape, txt)
        if not xinput:
            self._add_el("capture", emap.get("capture"),
                         self.create_rectangle(*self.p(123, 84, 135, 96), fill=theme.PANEL2, outline=theme.BORDER), None)
            shape = self.create_oval(*self.p(165, 83, 179, 97), fill=theme.PANEL2, outline=theme.BORDER)
            txt = self.create_text(*self.p(172, 90), text="", font=(theme.ICON_FONT, F(6)), fill=theme.MUTED)
            self._add_el("home", emap.get("home"), shape, txt)

    def _add_el(self, el, bid, shape, text, ring=None, center=None):
        self.elements[el] = {"shape": shape, "text": text, "bid": bid, "ring": ring, "center": center}
        if bid is None or not self.interactive:
            return
        for item in (shape, text, ring):
            if item:
                self.tag_bind(item, "<Enter>", lambda e, x=el: self._hover(x))
                self.tag_bind(item, "<Leave>", lambda e, x=el: self._hover(None))
                self.tag_bind(item, "<Button-1>", lambda e, b=bid: self.app.focus_button(b))
        self.itemconfig(shape, activeoutline=theme.ACCENT)

    def _hover(self, el):
        self.hover = el
        self.config(cursor="hand2" if el else "")
        self.app.update_info()

    def hover_bid(self):
        return self.elements[self.hover]["bid"] if self.hover in self.elements else None

    def refresh(self, live, effective, deadzone):
        ids = live["ids"]
        lpos, rpos = live["l"], live["r"]
        if self.app.cfg["swap_sticks"]:
            lpos, rpos = rpos, lpos
        now_lit = {el for el, e in self.elements.items() if e["bid"] in ids}
        for el in now_lit ^ self.lit:
            e = self.elements[el]
            on = el in now_lit
            self._tcol.pop(el, None)
            self.itemconfig(e["shape"], fill=theme.ACCENT if on else theme.PANEL2)
            if e["text"]:
                self.itemconfig(e["text"], fill=theme.ON_ACCENT if on else theme.MUTED)
        self.lit = now_lit
        trig = live.get("t")
        if trig:  # analog triggers fill up gradually as they are squeezed
            for el, v in (("ZL", trig[0]), ("ZR", trig[1])):
                if el in self.elements and el not in now_lit:
                    col = blend(theme.PANEL2, theme.ACCENT, min(1.0, v) * 0.8) if v > 0.04 else theme.PANEL2
                    if self._tcol.get(el, theme.PANEL2) != col:
                        self._tcol[el] = col
                        self.itemconfig(self.elements[el]["shape"], fill=col)
        for el, pos in (("LS", lpos), ("RS", rpos)):
            e = self.elements.get(el)
            if not e:
                continue
            x, y = max(-1, min(1, pos[0])), max(-1, min(1, pos[1]))
            tilted = (x * x + y * y) ** 0.5 > deadzone
            cx, cy = e["center"]
            px, py = cx + x * 10, cy - y * 10
            self.coords(e["shape"], *self.p(px - 11, py - 11, px + 11, py + 11))
            if el not in now_lit:
                self.itemconfig(e["shape"], fill=(theme.ACCENT_BG if effective else theme.WARN_BG) if tilted else theme.PANEL2,
                                outline=(theme.ACCENT if effective else theme.WARN) if tilted else theme.MUTED)
