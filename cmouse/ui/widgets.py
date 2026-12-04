"""Small custom widgets: switch, segmented control, scroll area."""
import tkinter as tk
from tkinter import ttk

from . import theme
from .theme import blend


# ---------------- small widgets ----------------
class Switch(tk.Canvas):
    def __init__(self, master, value, command, bg, scale):
        self.w, self.h = int(42 * scale), int(24 * scale)
        super().__init__(master, width=self.w, height=self.h, bg=bg, highlightthickness=0, cursor="hand2")
        self.value = bool(value)
        self.command = command
        self.pos = 1.0 if self.value else 0.0
        self.bind("<Button-1>", lambda e: self.toggle())
        self.draw()

    def set(self, value, animate=False):
        self.value = bool(value)
        if animate:
            self._animate()
        else:
            self.pos = 1.0 if self.value else 0.0
            self.draw()

    def toggle(self):
        self.set(not self.value, animate=True)
        self.command(self.value)

    def _animate(self):
        target = 1.0 if self.value else 0.0
        self.pos += (target - self.pos) * 0.45
        if abs(target - self.pos) < 0.02:
            self.pos = target
        self.draw()
        if self.pos != target:
            self.after(12, self._animate)

    def draw(self):
        self.delete("all")
        w, h, t = self.w, self.h, self.pos
        col = blend(theme.BORDER, theme.ACCENT, t)
        self.create_oval(0, 0, h, h, fill=col, outline=col)
        self.create_oval(w - h, 0, w, h, fill=col, outline=col)
        self.create_rectangle(h / 2, 0, w - h / 2, h, fill=col, outline=col)
        k = h * 0.16
        x = k + (w - h) * t
        self.create_oval(x, k, x + h - 2 * k, h - k, fill=blend(theme.MUTED, theme.ON_ACCENT, t), outline="")


class Segmented(tk.Frame):
    """A row of mutually exclusive choices."""

    def __init__(self, master, app, options, value, command):
        super().__init__(master, bg=theme.PANEL2, padx=3, pady=3)
        self.btns, self.value = {}, value
        for label, val in options:
            b = tk.Label(self, text=label, font=app.f_h, cursor="hand2",
                         padx=int(16 * app.S), pady=int(6 * app.S))
            b.pack(side="left", padx=1)
            b.bind("<Button-1>", lambda e, v=val: command(v))
            b.bind("<Enter>", lambda e, v=val: v != self.value and self.btns[v].config(bg=theme.BORDER))
            b.bind("<Leave>", lambda e, v=val: v != self.value and self.btns[v].config(bg=theme.PANEL2))
            self.btns[val] = b
        self.set(value)

    def set(self, value):
        self.value = value
        for v, b in self.btns.items():
            on = v == value
            b.config(bg=theme.ACCENT if on else theme.PANEL2, fg=theme.ON_ACCENT if on else theme.TEXT)


class ScrollArea(tk.Frame):
    """Vertically scrollable container; put content into .inner."""

    def __init__(self, master, app):
        super().__init__(master, bg=theme.PANEL)
        self.canvas = c = tk.Canvas(self, bg=theme.PANEL, highlightthickness=0)
        sb = ttk.Scrollbar(self, orient="vertical", command=c.yview, style="Vertical.TScrollbar")
        self.inner = tk.Frame(c, bg=theme.PANEL)
        win = c.create_window((0, 0), window=self.inner, anchor="nw")
        self.inner.bind("<Configure>", lambda e: c.configure(scrollregion=c.bbox("all")))
        c.bind("<Configure>", lambda e: c.itemconfigure(win, width=e.width))
        c.configure(yscrollcommand=sb.set)
        sb.pack(side="right", fill="y")
        c.pack(side="left", fill="both", expand=True)

        def wheel(e):
            if c.yview() != (0.0, 1.0):
                c.yview_scroll(int(-e.delta / 120), "units")
        self.bind("<Enter>", lambda e: app.root.bind_all("<MouseWheel>", wheel))
        self.bind("<Leave>", lambda e: app.root.unbind_all("<MouseWheel>"))
