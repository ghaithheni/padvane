"""The guided first-run tour."""
import tkinter as tk

from . import theme
from ..actions import short_label
from .theme import F


class Tutorial:
    STEPS =["move", "click", "scroll", "keyboard", "radial", "pause"]

    def __init__(self, app, parent):
        self.app, S = app, app.S
        self.f = tk.Frame(parent, bg=theme.PANEL2, padx=int(22 * S), pady=int(18 * S),
                          highlightbackground=theme.ACCENT, highlightthickness=1)
        head = tk.Frame(self.f, bg=theme.PANEL2)
        head.pack(fill="x")
        self.title = tk.Label(head, text="Quick tour", font=("Segoe UI Semibold", F(15)), bg=theme.PANEL2, fg=theme.TEXT)
        self.title.pack(side="left")
        skip = tk.Label(head, text="Skip", font=app.f_h, bg=theme.PANEL2, fg=theme.MUTED, cursor="hand2")
        skip.pack(side="right")
        skip.bind("<Button-1>", lambda e: self.close())
        skip.bind("<Enter>", lambda e: skip.config(fg=theme.TEXT))
        skip.bind("<Leave>", lambda e: skip.config(fg=theme.MUTED))
        self.sub = tk.Label(self.f, font=app.f_body, bg=theme.PANEL2, fg=theme.MUTED)
        self.sub.pack(anchor="w", pady=(2, int(14 * S)))
        self.rows = {}
        for key in self.STEPS:
            r = tk.Frame(self.f, bg=theme.PANEL2)
            r.pack(fill="x", pady=int(4 * S))
            dot = tk.Canvas(r, width=int(26 * S), height=int(26 * S), bg=theme.PANEL2, highlightthickness=0)
            dot.pack(side="left", padx=(0, int(12 * S)))
            txt = tk.Frame(r, bg=theme.PANEL2)
            txt.pack(side="left", fill="x")
            t = tk.Label(txt, font=app.f_h, bg=theme.PANEL2, fg=theme.TEXT, anchor="w")
            t.pack(anchor="w")
            d = tk.Label(txt, font=app.f_small, bg=theme.PANEL2, fg=theme.MUTED, anchor="w")
            d.pack(anchor="w")
            self.rows[key] = (dot, t, d)
        self.finish = app._button(self.f, "Finish", lambda: self.close(), primary=True)
        self.done, self.active, self.saw_pause = set(), False, False

    def labels(self):
        prof = self.app.map_profile or "generic"
        m = self.app.active_mapping()

        def btn(action, fallback):
            ids = [short_label(prof, b) for b, a in m.items() if a == action]
            return ids[0] if ids else fallback
        move, scroll = ("right", "left") if self.app.cfg["swap_sticks"] else ("left", "right")
        return {
            "move": ("Move the cursor", f"Push the {move} stick."),
            "click": ("Click something", f"Press {btn('left_click', 'your click button')}. Hold it to drag."),
            "scroll": ("Scroll a page", f"Push the {scroll} stick up or down."),
            "keyboard": ("Type something",
                         f"Press {btn('keyboard', 'the keyboard button')} for the keyboard, A types, X closes."),
            "radial": ("Open the quick menu",
                       f"Hold {btn('radial_menu', 'the quick-menu button')}, point the stick, let go."),
            "pause": ("Pause for gaming", f"Press {btn('toggle', 'your pause button')}, then again to resume."),
        }

    def start(self):
        self.done, self.active, self.saw_pause = set(), True, False
        self.title.config(text="Quick tour")
        self.sub.config(text="Try each step with your controller - they tick off by themselves.")
        self.finish.pack_forget()
        for key, (title, detail) in self.labels().items():
            dot, t, d = self.rows[key]
            t.config(text=title, fg=theme.TEXT)
            d.config(text=detail)
            self._dot(key, False)
        self.f.place(relx=0.5, rely=0.5, anchor="center", relwidth=0.9)
        self.f.lift()

    def _dot(self, key, ok):
        c = self.rows[key][0]
        c.delete("all")
        s = int(c["width"])
        if ok:
            c.create_oval(2, 2, s - 2, s - 2, fill=theme.ACCENT, outline=theme.ACCENT)
            c.create_text(s / 2, s / 2, text="", font=(theme.ICON_FONT, F(9)), fill=theme.ON_ACCENT)
        else:
            c.create_oval(2, 2, s - 2, s - 2, outline=theme.BORDER, width=2)
            c.create_text(s / 2, s / 2, text=str(self.STEPS.index(key) + 1), font=self.app.f_small, fill=theme.MUTED)

    def mark(self, key):
        if not self.active or key in self.done:
            return
        self.done.add(key)
        self._dot(key, True)
        self.rows[key][1].config(fg=theme.ACCENT)
        if len(self.done) == len(self.STEPS):
            self.title.config(text="You're all set!")
            self.sub.config(text="Everything can be changed here any time. Enjoy your new mouse.")
            self.finish.pack(anchor="e", pady=(int(14 * self.app.S), 0))

    def close(self):
        self.active = False
        self.f.place_forget()
        self.app.cfg["onboarded"] = True
        self.app.schedule_save()
