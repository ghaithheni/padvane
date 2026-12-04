"""The floating on-screen keyboard driven by the controller."""
import ctypes

from . import theme
from ..actions import KB_LEGEND
from .overlays import Overlay
from .theme import F, round_rect
from ..win32 import (
    GetCursorPos,
    GetWindowRect,
    POINT,
    RECT,
    SetWindowPos,
    VK_BACK,
    VK_CONTROL,
    VK_LEFT,
    VK_RETURN,
    VK_RIGHT,
    VK_TAB,
    tap,
    type_text,
    work_area_at,
)


def _chars(s):
    return [(c, "char", 1) for c in s]


# one-tap editing shortcuts (top row of the keyboard)
KB_COMBOS = {
    "Undo": (VK_CONTROL, 0x5A), "Redo": (VK_CONTROL, 0x59), "Cut": (VK_CONTROL, 0x58),
    "Copy": (VK_CONTROL, 0x43), "Paste": (VK_CONTROL, 0x56), "Select all": (VK_CONTROL, 0x41),
    "Tab": (VK_TAB,),
}
KB_SHORTCUT_ROW = [("Undo", "combo", 1.5), ("Redo", "combo", 1.5), ("Cut", "combo", 1.5),
                   ("Copy", "combo", 1.5), ("Paste", "combo", 1.5), ("Select all", "combo", 2),
                   ("Tab", "combo", 1.5)]
# hold the type button on these keys to pick a variant (the plain character is always first)
KB_ACCENTS = {
    "a": "àáâäãåæ", "e": "èéêëē",
    "i": "ìíîï", "o": "òóôöõøœ",
    "u": "ùúûü", "c": "ç", "n": "ñ", "y": "ýÿ", "s": "ß",
    "?": "¿", "!": "¡", ".": "…", "-": "–—", "$": "€£¥¢",
    "'": "’‘", "\"": "«»“”",
}

def accent_choices(value, shifted):
    """Characters offered by a long press on a key (the plain one first), or None if it has none."""
    acc = KB_ACCENTS.get(value.lower())
    if not acc:
        return None
    up = shifted and value.isalpha()
    return [value.upper() if up else value] + [a.upper() if (up and a != "ß") else a for a in acc]


KB_LAYOUTS = {
    "abc": [
        KB_SHORTCUT_ROW,
        _chars("1234567890") + [("", "back", 1.5)],
        _chars("qwertyuiop"),
        _chars("asdfghjkl'"),
        [("Shift", "shift", 1.5)] + _chars("zxcvbnm,.?"),
        [("&123", "symbols", 1.5), ("@", "char", 1), ("space", "space", 5),
         ("", "left", 1), ("", "right", 1), ("", "enter", 2)],
    ],
    "sym": [
        KB_SHORTCUT_ROW,
        _chars("1234567890") + [("", "back", 1.5)],
        _chars("!@#$%^&*()"),
        _chars("-_=+[]{};:"),
        [("Shift", "shift", 1.5)] + _chars("\"~`\\|/<>€£"),
        [("ABC", "symbols", 1.5), ("@", "char", 1), ("space", "space", 5),
         ("", "left", 1), ("", "right", 1), ("", "enter", 2)],
    ],
}


class FloatingKeyboard(Overlay):
    """Controller-driven keyboard. Never takes focus, so text goes to the app you were typing in."""

    def __init__(self, app):
        self.app, S = app, app.S
        self.S = S
        self.U, self.G, self.KH = 54 * S, 6 * S, 46 * S
        self.PAD, self.HEAD, self.FOOT = 18 * S, 44 * S, 40 * S
        self.SKH = 0.78 * self.KH   # the shortcut row is a little shorter
        row_w = 11.5 * self.U + 10.5 * self.G
        w = int(row_w + 2 * self.PAD)
        h = int(self.HEAD + self.SKH + 5 * self.KH + 5 * self.G + self.FOOT + self.PAD)
        super().__init__(app.root, w, h, click_through=False)
        self.layout, self.shift, self.sel = "abc", "off", [3, 4]
        self.keys, self.flash = [], None
        self.visible = False
        self.user_pos = app.kb_pos
        self.drag = None
        self.close_box = None
        self.hold = None        # (row, col, choices) while the type button is held on an accent key
        self.hold_job = None
        self.popup = None       # accent picker: {"pos", "choices", "sel", "cells"}
        self.mouse_hold = False
        c = self.canvas
        c.bind("<Button-1>", self._click)
        c.bind("<B1-Motion>", self._drag_move)
        c.bind("<ButtonRelease-1>", self._release)
        c.bind("<Motion>", self._hover)

    def _reset_hold(self):
        if self.hold_job:
            self.top.after_cancel(self.hold_job)
        self.hold = self.hold_job = self.popup = None
        self.mouse_hold = False

    def open(self):
        self._reset_hold()
        self.layout, self.shift, self.sel = "abc", "off", [3, 4]
        self.visible = True
        self.draw()
        if self.user_pos:
            x, y = self.user_pos
        else:
            pt = POINT()
            GetCursorPos(ctypes.byref(pt))
            wa = work_area_at(pt.x, pt.y)
            x, y = (wa.left + wa.right) // 2, wa.bottom - self.h // 2 - int(20 * self.S)
        self.center_on(x, y)
        self.fade(0.97)

    def close(self):
        self._reset_hold()
        self.visible = False
        self.fade(0.0, self.hide)

    def rows(self):
        return KB_LAYOUTS[self.layout]

    def draw(self):
        c, S = self.canvas, self.S
        c.delete("all")
        w, h = self.w, self.h
        round_rect(c, 1, 1, w - 1, h - 1, 18 * S, fill=theme.BORDER, outline="")
        round_rect(c, 2, 2, w - 2, h - 2, 18 * S, fill=theme.KB_BG, outline="")
        mid = self.HEAD / 2 + 2
        c.create_text(self.PAD, mid, text="", font=(theme.ICON_FONT, F(13)), fill=theme.ACCENT, anchor="w")
        c.create_text(self.PAD + 28 * S, mid, text="Keyboard", font=("Segoe UI Semibold", F(11)),
                      fill=theme.TEXT, anchor="w")
        state = {"once": "Shift", "caps": "Caps lock"}.get(self.shift, "")
        if self.layout == "sym":
            state = "Symbols" + (f" · {state}" if state else "")
        if state:
            c.create_text(self.PAD + 112 * S, mid, text=state, font=("Segoe UI Semibold", F(9)),
                          fill=theme.ACCENT, anchor="w")
        cx = w - self.PAD - 10 * S
        c.create_text(cx - 30 * S, mid, text="hold A on a key with a dot for accents   ·   drag here to move",
                      font=("Segoe UI", F(8)), fill=theme.MUTED, anchor="e")
        self.close_box = (cx - 16 * S, self.HEAD / 2 - 14 * S, cx + 16 * S, self.HEAD / 2 + 18 * S)
        c.create_text(cx, mid, text="", font=(theme.ICON_FONT, F(10)), fill=theme.MUTED, tags="close")

        self.keys = []
        y = self.HEAD
        max_w = 11.5 * self.U + 10.5 * self.G
        for r, row in enumerate(self.rows()):
            widths = [k[2] * self.U + (k[2] - 1) * self.G for k in row]
            row_w = sum(widths) + (len(row) - 1) * self.G
            x = self.PAD + (max_w - row_w) / 2
            keys = []
            kh = self.SKH if r == 0 else self.KH
            for col, (lab, kind, units) in enumerate(row):
                kw = widths[col]
                box = (x, y, x + kw, y + kh)
                active_mod = (kind == "shift" and self.shift != "off") or (kind == "symbols" and self.layout == "sym")
                if self.flash == (r, col):
                    fill, fg = theme.ACCENT_HI, theme.ON_ACCENT
                elif [r, col] == self.sel:
                    fill, fg = theme.ACCENT, theme.ON_ACCENT
                elif active_mod:
                    fill, fg = theme.ACCENT_BG, theme.ACCENT
                else:
                    fill, fg = (theme.KEY_SPECIAL if kind != "char" else theme.PANEL2), theme.TEXT
                round_rect(c, *box, 8 * S, fill=fill, outline="")
                text = lab.upper() if (kind == "char" and self.shift != "off" and lab.isalpha()) else lab
                if kind == "shift" and self.shift == "caps":
                    text = "CAPS"
                icon = len(text) == 1 and ord(text) >= 0xE000
                font = (theme.ICON_FONT, F(12)) if icon else ("Segoe UI Semibold", F(13 if kind == "char" else
                                                                               9 if kind == "combo" else 10))
                if kind == "space":
                    c.create_line(box[0] + kw * 0.3, box[3] - 14 * S, box[2] - kw * 0.3, box[3] - 14 * S,
                                  fill=fg, width=max(1, int(2 * S)))
                else:
                    c.create_text((box[0] + box[2]) / 2, (box[1] + box[3]) / 2, text=text, font=font, fill=fg)
                if kind == "char" and lab.lower() in KB_ACCENTS:   # dot = has accents
                    d = 2.2 * S
                    c.create_oval(box[2] - 9 * S - d, box[1] + 8 * S - d, box[2] - 9 * S + d, box[1] + 8 * S + d,
                                  fill=fg if fg == theme.ON_ACCENT else theme.MUTED, outline="")
                keys.append({"box": box, "kind": kind, "value": lab})
                x += kw + self.G
            self.keys.append(keys)
            y += kh + self.G
        if self.popup:
            self._draw_popup()

        prof = self.app.map_profile or "generic"
        x = self.PAD
        ly = h - self.FOOT / 2 - 4 * S
        bfont, tfont = ("Segoe UI Semibold", F(8)), ("Segoe UI", F(8))
        for btn, what in KB_LEGEND.get(prof, KB_LEGEND["generic"]):
            tid = c.create_text(0, 0, text=btn, font=bfont)
            bw = c.bbox(tid)[2] - c.bbox(tid)[0]
            c.delete(tid)
            round_rect(c, x, ly - 9 * S, x + bw + 12 * S, ly + 9 * S, 6 * S, fill=theme.PANEL2, outline="")
            c.create_text(x + 6 * S + bw / 2, ly, text=btn, font=bfont, fill=theme.ACCENT)
            x += bw + 16 * S
            tid = c.create_text(x, ly, text=what, font=tfont, fill=theme.MUTED, anchor="w")
            x = c.bbox(tid)[2] + 12 * S

    # ---- accent picker ----
    def _accents_for(self, k):
        return accent_choices(k["value"], self.shift != "off") if k["kind"] == "char" else None

    def _draw_popup(self):
        c, S, p = self.canvas, self.S, self.popup
        r, col = p["pos"]
        kb = self.keys[r][col]["box"]
        n = len(p["choices"])
        cw, ch, gap, pad = self.U * 0.92, self.KH, 4 * S, 6 * S
        pw, ph = n * cw + (n - 1) * gap + 2 * pad, ch + 2 * pad
        px = max(self.PAD / 2, min((kb[0] + kb[2]) / 2 - pw / 2, self.w - self.PAD / 2 - pw))
        py = max(4 * S, kb[1] - ph - 4 * S)
        round_rect(c, px - 2, py - 2, px + pw + 2, py + ph + 2, 14 * S, fill=theme.ACCENT, outline="")
        round_rect(c, px, py, px + pw, py + ph, 12 * S, fill=theme.KB_BG, outline="")
        p["cells"] = []
        for i, text in enumerate(p["choices"]):
            x1 = px + pad + i * (cw + gap)
            box = (x1, py + pad, x1 + cw, py + pad + ch)
            on = i == p["sel"]
            round_rect(c, *box, 8 * S, fill=theme.ACCENT if on else theme.PANEL2, outline="")
            c.create_text((box[0] + box[2]) / 2, (box[1] + box[3]) / 2, text=text,
                          font=("Segoe UI Semibold", F(14)), fill=theme.ON_ACCENT if on else theme.TEXT)
            p["cells"].append(box)

    def _popup_hit(self, x, y):
        if not self.popup:
            return None
        for i, (x1, y1, x2, y2) in enumerate(self.popup["cells"]):
            if x1 <= x <= x2 and y1 <= y <= y2:
                return i
        return None

    def _open_popup(self):
        self.hold_job = None
        if not self.hold or not self.visible:
            return
        r, col, choices = self.hold
        self.popup = {"pos": (r, col), "choices": choices, "sel": 0, "cells": []}
        self.flash = None
        self.draw()
        self.app.engine.cmds.put(("buzz", "menu", "nav"))

    def _type_choice(self, text, pos):
        type_text(text)
        if self.shift == "once":
            self.shift = "off"
        self._flash(pos)

    def _choose(self, i):
        p = self.popup
        self.popup = self.hold = None
        self._type_choice(p["choices"][i], p["pos"])

    def cancel_popup(self):
        if self.popup or self.hold:
            self._reset_hold()
            self.draw()
            return True
        return False

    def press_down(self):
        """Type button pressed: type now, or - on a key with accents - wait to see if it's a long press."""
        if self.popup:
            self._choose(self.popup["sel"])
            return
        r, col = self.sel
        choices = self._accents_for(self.keys[r][col])
        if not choices:
            self.press_selected()
            return
        if self.hold_job:
            self.top.after_cancel(self.hold_job)
        self.hold = (r, col, choices)
        self.hold_job = self.top.after(430, self._open_popup)
        self.flash = (r, col)
        self.draw()

    def press_up(self):
        if self.hold_job:      # short press: the plain character
            self.top.after_cancel(self.hold_job)
            self.hold_job = None
            r, col, choices = self.hold
            self.hold, self.flash = None, None
            self._type_choice(choices[0], (r, col))
        elif self.popup and self.hold:   # released after the picker opened: type what's selected
            self._choose(self.popup["sel"])

    def press_repeat(self):
        if self.hold or self.popup:
            return
        r, col = self.sel
        if self.keys[r][col]["kind"] not in ("shift", "symbols"):
            self.press_selected()

    def move(self, dx, dy):
        if self.popup:
            if dx:
                self.popup["sel"] = max(0, min(len(self.popup["choices"]) - 1, self.popup["sel"] + dx))
                self.draw()
            return
        if self.hold:
            return
        rows = self.rows()
        r, col = self.sel
        if dy:
            cur = self.keys[r][col]["box"]
            cx = (cur[0] + cur[2]) / 2
            r = max(0, min(len(rows) - 1, r + dy))
            col = min(range(len(self.keys[r])),
                      key=lambda i: abs((self.keys[r][i]["box"][0] + self.keys[r][i]["box"][2]) / 2 - cx))
        else:
            col = max(0, min(len(rows[r]) - 1, col + dx))
        self.sel = [r, col]
        self.draw()

    def _find(self, kind):
        for r, row in enumerate(self.keys):
            for col, k in enumerate(row):
                if k["kind"] == kind:
                    return r, col
        return None

    def _flash(self, pos):
        if pos is None:
            self.draw()
            return
        self.flash = tuple(pos)
        self.draw()

        def clear():
            self.flash = None
            if self.visible:
                self.draw()
        self.top.after(90, clear)

    def press_selected(self):
        r, col = self.sel
        k = self.keys[r][col]
        self.activate(k["kind"], k["value"], (r, col))

    def do(self, kind):
        if self.cancel_popup() and kind == "back":
            return   # B closes the accent picker without deleting anything
        self.activate(kind, None, self._find(kind))

    def activate(self, kind, value, pos):
        if kind == "char":
            type_text(value.upper() if (self.shift != "off" and value.isalpha()) else value)
            if self.shift == "once":
                self.shift = "off"
        elif kind == "combo":
            tap(*KB_COMBOS[value])
        elif kind == "space":
            type_text(" ")
        elif kind == "back":
            tap(VK_BACK)
        elif kind == "enter":
            tap(VK_RETURN)
        elif kind == "left":
            tap(VK_LEFT)
        elif kind == "right":
            tap(VK_RIGHT)
        elif kind == "shift":
            self.shift = {"off": "once", "once": "caps", "caps": "off"}[self.shift]
        elif kind == "symbols":
            self.layout = "sym" if self.layout == "abc" else "abc"
            r, col = self.sel
            self.sel = [r, min(col, len(self.rows()[r]) - 1)]
        self._flash(pos)

    def _hit(self, x, y):
        for r, row in enumerate(self.keys):
            for col, k in enumerate(row):
                x1, y1, x2, y2 = k["box"]
                if x1 <= x <= x2 and y1 <= y <= y2:
                    return r, col
        return None

    def _in_close(self, e):
        b = self.close_box
        return b and b[0] <= e.x <= b[2] and b[1] <= e.y <= b[3]

    def _click(self, e):
        if self._in_close(e):
            self.app.engine.cmds.put("kb_toggle")
            return
        if self.popup:
            i = self._popup_hit(e.x, e.y)
            if i is not None:
                self._choose(i)
                return
            self.cancel_popup()   # clicking anywhere else closes the picker
        hit = self._hit(e.x, e.y)
        if hit:
            self.sel = list(hit)
            self.mouse_hold = True
            self.press_down()
        elif e.y < self.HEAD:
            r = RECT()
            GetWindowRect(self.hwnd, ctypes.byref(r))
            self.drag = (e.x_root - r.left, e.y_root - r.top)

    def _release(self, e):
        self.drag = None
        if not self.mouse_hold:
            return
        self.mouse_hold = False
        if self.hold_job:
            self.press_up()
        elif self.popup and self.hold:
            self.hold = None
            i = self._popup_hit(e.x, e.y)
            if i is not None:
                self._choose(i)
            # otherwise the picker stays open until a choice (or anything else) is clicked

    def _drag_move(self, e):
        if self.popup and self.mouse_hold:
            i = self._popup_hit(e.x, e.y)
            if i is not None and i != self.popup["sel"]:
                self.popup["sel"] = i
                self.draw()
            return
        if not self.drag:
            return
        left, top = e.x_root - self.drag[0], e.y_root - self.drag[1]
        SetWindowPos(self.hwnd, ctypes.c_void_p(-1), left, top, 0, 0, 0x1 | 0x10)
        self.user_pos = self.app.kb_pos = (left + self.w // 2, top + self.h // 2)

    def _hover(self, e):
        over_close = self._in_close(e)
        self.canvas.itemconfig("close", fill=theme.TEXT if over_close else theme.MUTED)
        i = self._popup_hit(e.x, e.y)
        if i is not None and i != self.popup["sel"]:
            self.popup["sel"] = i
            self.draw()
        if over_close or i is not None or self._hit(e.x, e.y):
            self.canvas.config(cursor="hand2")
        elif e.y < self.HEAD:
            self.canvas.config(cursor="fleur")
        else:
            self.canvas.config(cursor="")
