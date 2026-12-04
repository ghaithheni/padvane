"""The main window."""
import ctypes
import json
import os
import queue
import subprocess
import threading
import time
import tkinter as tk
from pathlib import Path
from tkinter import ttk

from . import theme
from .. import APP_NAME, BASE_DIR, DATA_DIR, VERSION
from .. import diagnostics, system, updater
from ..actions import (
    ACTIONS,
    ACTION_GLYPH,
    ACTION_LABEL,
    DEFAULT_MAPPINGS,
    DEFAULT_RADIAL,
    LABEL_ACTION,
    ONE_SHOT_ACTIONS,
    PROFILE_TEMPLATES,
    RADIAL_SLOTS,
    button_label,
    short_action,
    short_label,
)
from ..config import (
    default_config,
    file_payload,
    find_app_profile,
    get_mapping,
    load_config,
    parse_file,
    save_config,
    unique_name,
)
from ..diagnostics import log
from ..engine import Engine
from ..icons import ensure_icons
from ..system import get_startup, set_startup
from ..tray import Tray
from .controller_view import ControllerView
from .keyboard import FloatingKeyboard
from .overlays import Crosshair, CursorRing, RadialMenu, Toast
from .pad_overlay import PadOverlay
from .theme import ACCENTS, F, PALETTES, UI_SCALES, apply_theme, round_rect
from .tutorial import Tutorial
from .widgets import ScrollArea, Segmented, Switch
from ..win32 import GetParent, running_apps, work_area_at


# =====================================================================
#  Main window
# =====================================================================
class App:
    TABS = ("Movement", "Buttons", "Profiles", "Controller", "Appearance", "Options")

    def __init__(self, start_hidden):
        self.cfg = load_config()
        self.events = queue.Queue()
        self.status = {"connected": False, "enabled": True, "auto_paused": False,
                       "profile": None, "buttons": [], "kind": "", "app_profile": None}
        self._save_job = None
        self.map_profile = None
        self.rows = {}
        self._lit = set()
        self.edit_profile = None     # app profile whose buttons the Buttons tab edits (None = Default)
        self.sel_profile = None      # profile selected in the Profiles tab
        self.kb_pos = None
        self.current_tab = "Movement"
        self.listening = False
        self._listen_job = None
        self._hint_text = ""
        self.after_exit = None        # run by main() once the window has closed (restart, update)
        self.notice_state = None      # (kind, data) shown in the notice bar
        self.notices_closed = set()
        self.steam_shown = False
        self._checking = False
        if get_startup() and not self.cfg.get("start_with_windows"):
            self.cfg["start_with_windows"] = True   # set up by an older version

        root = self.root = tk.Tk()
        root.withdraw()
        root.title(f"{APP_NAME} (Beta)")
        root.report_callback_exception = self._tk_error
        import tkinter.font as tkfont
        if theme.ICON_FONT not in tkfont.families(root):
            theme.ICON_FONT = "Segoe MDL2 Assets"
        self.dpi = root.winfo_fpixels("1i") / 96
        apply_theme(self.cfg)
        self.icons = ensure_icons(ACCENTS.get(self.cfg["accent"], ACCENTS["green"])[0])
        root.protocol("WM_DELETE_WINDOW", self.hide)
        root.unbind_class("TCombobox", "<MouseWheel>")  # the wheel must never change a mapping

        self._build_ui()
        self._restore_geometry()

        self.tray = Tray(self.icons, lambda c: self.events.put(("cmd", c)))
        self.tray.start()
        self.engine = Engine(self.cfg, self.events)
        self.engine.start()
        if self.cfg.get("overlay"):
            self.pad_overlay.show()
            self.tray.overlay = True

        if start_hidden or self.cfg.get("start_minimized"):
            if self.cfg.get("notifications"):
                root.after(400, lambda: self.toast.show(f"{APP_NAME} is running in the tray", theme.TONES["info"]))
        else:
            self.show()
            if not self.cfg.get("onboarded"):
                root.after(600, self.tutorial.start)
        root.after(30, self.tick)
        root.after(4000, self._steam_tick)
        root.after(8000, self._auto_update_check)

    # ---------------- building ----------------
    def _metrics(self):
        S = self.S = self.dpi * float(self.cfg.get("ui_scale") or 1.0)
        self.P = int(16 * S)
        self.f_body = ("Segoe UI", F(10))
        self.f_small = ("Segoe UI", F(9))
        self.f_h = ("Segoe UI Semibold", F(10))
        self.f_section = ("Segoe UI Semibold", F(8))
        self.f_title = ("Segoe UI Semibold", F(17))

    def _build_ui(self):
        self._metrics()
        self.root.configure(bg=theme.BG)
        try:
            self.root.iconbitmap(default=str(self.icons["on"]))
        except tk.TclError:
            pass
        self._style()
        self.pad_overlay = PadOverlay(self)
        self._build_header()
        self._build_body()
        self.toast = Toast(self.root, self.S)
        self.radial = RadialMenu(self.root, self.S)
        self.keyboard = FloatingKeyboard(self)
        self.ring = CursorRing(self.root, self.S)
        self.crosshair = Crosshair(self.root, self.S)
        self.root.minsize(int(860 * self.S), int(700 * self.S))
        self._dark_titlebar()

    def rebuild(self):
        """Re-create the whole interface (after a theme, colour or size change)."""
        tab = self.current_tab
        self._end_listen()
        self.engine.cmds.put("kb_close")
        self.root.unbind_all("<MouseWheel>")
        for w in self.root.winfo_children():
            w.destroy()
        apply_theme(self.cfg)
        self.icons = ensure_icons(ACCENTS.get(self.cfg["accent"], ACCENTS["green"])[0])
        self.tray.reload_icons(self.icons)
        self.map_profile = None
        self._build_ui()
        self.show_tab(tab)
        self.on_status(self.status)
        if self.notice_state:
            self.show_notice(*self.notice_state)
        if self.cfg.get("overlay"):
            self.pad_overlay.show()
        # make sure the window is big enough for the new size
        self.root.update_idletasks()
        w, h = self.root.winfo_width(), self.root.winfo_height()
        need_w, need_h = int(920 * self.S), int(770 * self.S)
        if w < need_w or h < need_h:
            wa = work_area_at(self.root.winfo_x() + 10, self.root.winfo_y() + 10)
            nw, nh = min(max(w, need_w), wa.right - wa.left), min(max(h, need_h), wa.bottom - wa.top)
            x = max(wa.left, min(self.root.winfo_x(), wa.right - nw))
            y = max(wa.top, min(self.root.winfo_y(), wa.bottom - nh))
            self.root.geometry(f"{nw}x{nh}+{x}+{y}")

    def _style(self):
        st = ttk.Style(self.root)
        st.theme_use("clam")
        st.configure("TCombobox", fieldbackground=theme.PANEL2, background=theme.PANEL2, foreground=theme.TEXT,
                     arrowcolor=theme.TEXT, bordercolor=theme.BORDER, lightcolor=theme.PANEL2, darkcolor=theme.PANEL2,
                     selectbackground=theme.PANEL2, selectforeground=theme.TEXT, padding=(8, 4))
        st.map("TCombobox", fieldbackground=[("readonly", theme.PANEL2)], foreground=[("readonly", theme.TEXT)],
               selectbackground=[("readonly", theme.PANEL2)], selectforeground=[("readonly", theme.TEXT)],
               bordercolor=[("focus", theme.ACCENT), ("hover", theme.MUTED)], arrowcolor=[("hover", theme.ACCENT)])
        st.configure("Vertical.TScrollbar", troughcolor=theme.PANEL, background=theme.BORDER, bordercolor=theme.PANEL,
                     arrowcolor=theme.MUTED, lightcolor=theme.BORDER, darkcolor=theme.BORDER, gripcount=0)
        st.map("Vertical.TScrollbar", background=[("active", theme.MUTED)])
        for k, v in (("background", theme.PANEL2), ("foreground", theme.TEXT), ("selectBackground", theme.ACCENT_BG),
                     ("selectForeground", theme.ACCENT), ("borderWidth", 0)):
            self.root.option_add(f"*TCombobox*Listbox.{k}", v)
        self.root.option_add("*TCombobox*Listbox.font", self.f_body)

    def _dark_titlebar(self):
        try:
            self.root.update_idletasks()
            hwnd = GetParent(self.root.winfo_id())
            val = ctypes.c_int(1 if self.cfg.get("theme", "dark") == "dark" else 0)
            ctypes.windll.dwmapi.DwmSetWindowAttribute(hwnd, 20, ctypes.byref(val), 4)
        except Exception:
            pass

    def _button(self, parent, text, command, primary=False, danger=False):
        if primary:
            bg, hover, fg = theme.ACCENT, theme.ACCENT_HI, theme.ON_ACCENT
        else:
            bg, hover, fg = theme.PANEL2, theme.BORDER, (theme.DANGER if danger else theme.TEXT)
        b = tk.Button(parent, text=text, command=command, font=self.f_h, relief="flat", bd=0,
                      cursor="hand2", padx=int(16 * self.S), pady=int(6 * self.S),
                      bg=bg, fg=fg, activebackground=hover, activeforeground=fg)
        b.bind("<Enter>", lambda e: b.config(bg=hover))
        b.bind("<Leave>", lambda e: b.config(bg=bg))
        return b

    def _section(self, parent, text, top=0):
        tk.Label(parent, text=text.upper(), font=self.f_section, bg=theme.PANEL, fg=theme.MUTED).pack(
            anchor="w", pady=(int(top * self.S), int(8 * self.S)))

    def _entry(self, parent, text=""):
        e = tk.Entry(parent, font=self.f_body, bg=theme.PANEL2, fg=theme.TEXT, insertbackground=theme.TEXT, relief="flat",
                     highlightthickness=1, highlightbackground=theme.BORDER, highlightcolor=theme.ACCENT)
        e.insert(0, text)
        return e

    def _restore_geometry(self):
        S, root = self.S, self.root
        geo = self.cfg.get("geometry")
        try:
            size, x, y = geo.split("+")[0], int(geo.split("+")[1]), int(geo.split("+")[2])
            w, h = (int(v) for v in size.split("x"))
            if -50 < x < root.winfo_screenwidth() - 100 and -10 < y < root.winfo_screenheight() - 100:
                root.geometry(f"{w}x{h}+{x}+{y}")
                return
        except (AttributeError, ValueError, IndexError):
            pass
        root.geometry(f"{int(920 * S)}x{int(770 * S)}")

    def _remember_geometry(self):
        if self.root.state() == "normal":
            self.cfg["geometry"] = self.root.geometry()

    def _build_header(self):
        P = self.P
        hdr = tk.Frame(self.root, bg=theme.BG)
        hdr.pack(fill="x", padx=P, pady=(P, 0))
        S = self.S
        left = tk.Frame(hdr, bg=theme.BG)
        left.pack(side="left")
        title = tk.Frame(left, bg=theme.BG)
        title.pack(anchor="w")
        tk.Label(title, text=APP_NAME, font=self.f_title, bg=theme.BG, fg=theme.TEXT).pack(side="left")
        tk.Label(title, text="BETA", font=("Segoe UI Semibold", F(7)), bg=theme.ACCENT_BG, fg=theme.ACCENT,
                 padx=int(6 * S), pady=int(1 * S)).pack(side="left", padx=(int(10 * S), 0), pady=(int(6 * S), 0))
        self.sub = tk.Label(left, text="Looking for a controller…", font=self.f_body, bg=theme.BG, fg=theme.MUTED)
        self.sub.pack(anchor="w")
        self.toggle_btn = self._button(hdr, "Pause", lambda: self.engine.cmds.put("toggle"))
        self.toggle_btn.pack(side="right")
        self.pill = tk.Label(hdr, text="●  No controller", font=self.f_h, bg=theme.PANEL2, fg=theme.MUTED,
                             padx=int(14 * S), pady=int(6 * S))
        self.pill.pack(side="right", padx=(0, int(10 * S)))
        # connection + battery chip (only shown when the controller tells us)
        self.chip = tk.Frame(hdr, bg=theme.PANEL2, padx=int(10 * S), pady=int(6 * S))
        self.chip_link_i = tk.Label(self.chip, font=(theme.ICON_FONT, F(10)), bg=theme.PANEL2, fg=theme.MUTED)
        self.chip_link = tk.Label(self.chip, font=self.f_h, bg=theme.PANEL2, fg=theme.TEXT)
        self.chip_batt_i = tk.Label(self.chip, font=(theme.ICON_FONT, F(11)), bg=theme.PANEL2, fg=theme.MUTED)
        self.chip_batt = tk.Label(self.chip, font=self.f_h, bg=theme.PANEL2, fg=theme.TEXT)
        self.chip_shown = False
        self.notice_bar = tk.Frame(self.root, bg=theme.PANEL2)   # packed by show_notice()

    def update_chip(self, st):
        link = st.get("link") if st["connected"] else None
        batt = st.get("battery") if st["connected"] else None
        if batt == "wired":
            link, batt = link or "usb", None
        for w in self.chip.winfo_children():
            w.pack_forget()
        S = self.S
        if link:
            self.chip_link_i.config(text="" if link == "bluetooth" else "")
            self.chip_link.config(text="Bluetooth" if link == "bluetooth" else "USB")
            self.chip_link_i.pack(side="left")
            self.chip_link.pack(side="left", padx=(int(6 * S), 0))
        if batt:
            glyph = {"full": "", "medium": "", "low": "", "empty": ""}[batt]
            col = theme.DANGER if batt == "empty" else theme.WARN if batt == "low" else theme.TEXT
            self.chip_batt_i.config(text=glyph, fg=col if batt in ("low", "empty") else theme.MUTED)
            self.chip_batt.config(text=batt.capitalize(), fg=col)
            self.chip_batt_i.pack(side="left", padx=(int(14 * S) if link else 0, 0))
            self.chip_batt.pack(side="left", padx=(int(6 * S), 0))
        show = bool(link or batt)
        if show and not self.chip_shown:
            self.chip.pack(side="right", padx=(0, int(10 * S)))
        elif not show and self.chip_shown:
            self.chip.pack_forget()
        self.chip_shown = show

    def _build_body(self):
        P, S = self.P, self.S
        body = self.body_frame = tk.Frame(self.root, bg=theme.BG)
        body.pack(fill="both", expand=True, padx=P, pady=P)

        left = tk.Frame(body, bg=theme.PANEL, padx=P, pady=P)
        left.pack(side="left", fill="y")
        self._section(left, "Your controller")
        self.pad_view = ControllerView(left, self)
        self.pad_view.pack()
        self.info_lbl = tk.Label(left, text="", font=self.f_small, bg=theme.PANEL, fg=theme.MUTED,
                                 wraplength=int(290 * S), justify="left", height=2, anchor="nw")
        self.info_lbl.pack(anchor="w", fill="x", pady=(int(6 * S), int(12 * S)))
        self._section(left, "Quick reference")
        self.tips = tk.Frame(left, bg=theme.PANEL)
        self.tips.pack(fill="x", anchor="w")
        tk.Label(left, text="Closing this window keeps the mouse running in the\n"
                            "system tray. Right-click the tray icon to quit.",
                 font=self.f_small, bg=theme.PANEL, fg=theme.MUTED, justify="left").pack(side="bottom", anchor="w")

        right = tk.Frame(body, bg=theme.PANEL)
        right.pack(side="left", fill="both", expand=True, padx=(P, 0))
        bar = tk.Frame(right, bg=theme.PANEL)
        bar.pack(fill="x", padx=P, pady=(int(10 * S), 0))
        self.tab_frames, self.tab_btns = {}, {}
        container = tk.Frame(right, bg=theme.PANEL)
        container.pack(fill="both", expand=True, padx=P, pady=P)
        for name in self.TABS:
            b = tk.Label(bar, text=name, font=self.f_h, bg=theme.PANEL, fg=theme.MUTED, cursor="hand2",
                         padx=int(11 * S), pady=int(6 * S))
            b.pack(side="left")
            b.bind("<Button-1>", lambda e, n=name: self.show_tab(n))
            b.bind("<Enter>", lambda e, n=name: n != self.current_tab and self.tab_btns[n].config(fg=theme.TEXT))
            b.bind("<Leave>", lambda e, n=name: n != self.current_tab and self.tab_btns[n].config(fg=theme.MUTED))
            self.tab_btns[name] = b
            self.tab_frames[name] = tk.Frame(container, bg=theme.PANEL)
        tk.Frame(right, bg=theme.BORDER, height=1).place(in_=bar, relx=0, rely=1.0, relwidth=1.0)

        self.switches, self.sliders, self.segs = {}, {}, {}
        self._build_movement(self.tab_frames["Movement"])
        self._build_buttons(self.tab_frames["Buttons"])
        self._build_profiles(self.tab_frames["Profiles"])
        self._build_controller(self.tab_frames["Controller"])
        self._build_appearance(self.tab_frames["Appearance"])
        self._build_options(self.tab_frames["Options"])
        self.show_tab(self.current_tab)
        st = self.status
        if st["connected"]:
            self.build_mapping(st["profile"], st["buttons"])
        else:
            self.build_mapping("generic", DEFAULT_MAPPINGS["generic"].keys())
        self.tutorial = Tutorial(self, right)

    def show_tab(self, name):
        self.current_tab = name
        for n, f in self.tab_frames.items():
            f.pack_forget()
            self.tab_btns[n].config(fg=theme.MUTED, bg=theme.PANEL)
        self.tab_frames[name].pack(fill="both", expand=True)
        self.tab_btns[name].config(fg=theme.ACCENT, bg=theme.PANEL2)
        if name == "Profiles":
            self.refresh_profiles()
        if name != "Buttons":
            self._end_listen()

    # ---- Movement tab
    def _build_movement(self, f):
        area = ScrollArea(f, self)
        area.pack(fill="both", expand=True)
        f = area.inner
        pct = lambda v: f"{v:.0f}%"  # noqa: E731
        self._slider(f, "speed", "Cursor speed", 4, 50, 1, lambda v: f"{v:.0f}",
                     "How fast the cursor moves with the stick pushed all the way.")
        self._slider(f, "precision", "Precision speed  (hold)", 10, 80, 5, pct,
                     "Cursor speed while the precision button is held, for small targets.")
        self._slider(f, "boost", "Boost speed  (hold)", 120, 400, 10, pct,
                     "Cursor speed while the boost button is held, to cross big screens.")
        self._slider(f, "curve", "Fine control near center", 1.0, 3.5, 0.1, lambda v: f"{v:.1f}",
                     "Higher = gentle tilts move the cursor more slowly and precisely.")
        self._slider(f, "deadzone", "Stick deadzone", 5, 40, 1, pct,
                     "Raise this if the cursor drifts on its own.")
        self._slider(f, "scroll", "Scroll speed", 1, 30, 1, lambda v: f"{v:.0f}",
                     "How fast the right stick scrolls pages.")
        self._section(f, "Feel", top=8)
        self._switch_row(f, "magnet", "Sticky links & buttons",
                         "The cursor slows down over things you can click. Push the stick fully to fly past.")
        self._switch_row(f, "momentum", "Momentum scrolling",
                         "Pages glide to a stop after you let go of the stick, like on a phone.")
        self._switch_row(f, "crosshair", "Precision crosshair",
                         "Shows a crosshair around the cursor while precision mode is held.")
        self._switch_row(f, "accel", "Speed up on long pushes",
                         "Holding the stick fully over gradually speeds the cursor up.")
        self._switch_row(f, "invert_scroll", "Invert scroll direction", None)
        self._switch_row(f, "swap_sticks", "Swap sticks", "Right stick moves the cursor, left stick scrolls.")

    def _slider(self, parent, key, label, lo, hi, res, fmt, hint, on_change=None):
        S = self.S
        row = tk.Frame(parent, bg=theme.PANEL)
        row.pack(fill="x", pady=(0, int(10 * S)), padx=(0, int(10 * S)))
        top = tk.Frame(row, bg=theme.PANEL)
        top.pack(fill="x")
        tk.Label(top, text=label, font=self.f_h, bg=theme.PANEL, fg=theme.TEXT).pack(side="left")
        val = tk.Label(top, font=self.f_h, bg=theme.PANEL, fg=theme.ACCENT)
        val.pack(side="right")
        var = tk.DoubleVar(value=self.cfg[key])

        def changed(v):
            x = float(v)
            x = int(round(x)) if res >= 1 else round(x, 2)
            self.cfg[key] = x
            val.config(text=fmt(x))
            self.schedule_save()
            if on_change:
                on_change(x)
        sc = tk.Scale(row, from_=lo, to=hi, resolution=res, orient="horizontal", variable=var,
                      command=changed, showvalue=0, bg=theme.ACCENT, troughcolor=theme.PANEL2, activebackground=theme.ACCENT_HI,
                      highlightthickness=0, bd=0, sliderrelief="flat", sliderlength=int(18 * S),
                      width=int(8 * S), cursor="hand2")
        sc.pack(fill="x", pady=(int(4 * S), int(2 * S)))
        if hint:
            tk.Label(row, text=hint, font=self.f_small, bg=theme.PANEL, fg=theme.MUTED).pack(anchor="w")
        val.config(text=fmt(self.cfg[key]))
        self.sliders[key] = (var, val, fmt)

    def _switch_row(self, parent, key, title, desc, on_change=None, value=None):
        S = self.S
        row = tk.Frame(parent, bg=theme.PANEL)
        row.pack(fill="x", pady=int(5 * S), padx=(0, int(10 * S)))

        def changed(v):
            if on_change:
                try:
                    on_change(v)
                except OSError as e:
                    self.toast.show(f"Couldn't change that setting: {e}", theme.WARN)
                    sw.set(not v)
                    return
            if key in self.cfg:
                self.cfg[key] = v
                self.schedule_save()
            if key == "swap_sticks":
                self.refresh_tips()
        sw = Switch(row, self.cfg.get(key) if value is None else value, changed, theme.PANEL, S)
        sw.pack(side="right", padx=(int(12 * S), 0))
        txt = tk.Frame(row, bg=theme.PANEL)
        txt.pack(side="left", fill="x", expand=True)
        widgets = [row, txt, tk.Label(txt, text=title, font=self.f_h, bg=theme.PANEL, fg=theme.TEXT, cursor="hand2")]
        widgets[-1].pack(anchor="w")
        if desc:
            widgets.append(tk.Label(txt, text=desc, font=self.f_small, bg=theme.PANEL, fg=theme.MUTED, justify="left",
                                    cursor="hand2", wraplength=int(410 * S)))
            widgets[-1].pack(anchor="w")
        for w in widgets:
            w.bind("<Button-1>", lambda e: sw.toggle())
        self.switches[key] = sw

    # ---- Buttons tab
    def _profile_names(self):
        return ["Default"] + [p["name"] for p in self.cfg["app_profiles"]]

    def _profile_id_by_name(self, name):
        for p in self.cfg["app_profiles"]:
            if p["name"] == name:
                return p["id"]
        return None

    def _build_buttons(self, f):
        S = self.S
        top = tk.Frame(f, bg=theme.PANEL)
        top.pack(fill="x", pady=(0, int(6 * S)))
        tk.Label(top, text="Profile", font=self.f_h, bg=theme.PANEL, fg=theme.MUTED).pack(side="left", padx=(0, int(8 * S)))
        self.edit_var = tk.StringVar()
        self.edit_box = ttk.Combobox(top, textvariable=self.edit_var, state="readonly", width=17,
                                     font=self.f_body, postcommand=lambda: self.edit_box.config(
                                         values=self._profile_names()))
        self.edit_box.pack(side="left")
        self.edit_box.bind("<<ComboboxSelected>>", self._edit_profile_chosen)
        self._button(top, "Reset", self.reset_mapping).pack(side="right")
        self.listen_btn = self._button(top, "Press to change", self.toggle_listen, primary=True)
        self.listen_btn.pack(side="right", padx=(0, int(8 * S)))
        self.map_hint = tk.Label(f, font=self.f_small, bg=theme.PANEL, fg=theme.MUTED, anchor="w", justify="left",
                                 padx=int(8 * S), pady=int(5 * S))
        self.map_hint.pack(fill="x", pady=(0, int(4 * S)))
        self.map_hint.bind("<Configure>", lambda e: self.map_hint.config(wraplength=max(100, e.width - 20)))
        self.map_area = ScrollArea(f, self)
        self.map_area.pack(fill="both", expand=True)
        self.map_canvas, self.map_inner = self.map_area.canvas, self.map_area.inner

    def _edit_profile_chosen(self, e=None):
        self.edit_profile = self._profile_id_by_name(self.edit_var.get())
        self.edit_box.selection_clear()
        self.root.focus_set()
        self._rebuild_mapping()

    def _rebuild_mapping(self):
        st = self.status
        if st["connected"]:
            self.build_mapping(st["profile"], st["buttons"])
        else:
            self.build_mapping(self.map_profile or "generic",
                               DEFAULT_MAPPINGS[self.map_profile or "generic"].keys())

    def _map_row(self, label, current, values, on_pick, glyph=None, value_text=None):
        S = self.S
        row = tk.Frame(self.map_inner, bg=theme.PANEL, padx=int(8 * S), pady=int(4 * S))
        row.pack(fill="x", padx=(0, int(8 * S)))
        g = None
        if glyph is not None:
            g = tk.Label(row, text=glyph, font=(theme.ICON_FONT, F(11)), bg=theme.PANEL, fg=theme.ACCENT, width=2)
            g.pack(side="left", padx=(0, int(6 * S)))
        name = tk.Label(row, text=label, font=self.f_h, bg=theme.PANEL, fg=theme.TEXT,
                        width=22 if glyph is not None else 24, anchor="w")
        name.pack(side="left")
        var = tk.StringVar(value=value_text or ACTION_LABEL.get(current, ACTION_LABEL["none"]))
        cb = ttk.Combobox(row, values=values, state="readonly", textvariable=var, height=18, font=self.f_body)
        cb.pack(side="left", fill="x", expand=True)

        def chosen(e):
            on_pick(var.get())
            cb.selection_clear()
            self.root.focus_set()
            self.schedule_save()
        cb.bind("<<ComboboxSelected>>", chosen)
        return row, name, cb, g

    def build_mapping(self, pad_profile, button_ids):
        S = self.S
        for w in self.map_inner.winfo_children():
            w.destroy()
        self.rows, self._lit = {}, set()
        self.map_profile = pad_profile
        if self.edit_profile and not find_app_profile(self.cfg, self.edit_profile):
            self.edit_profile = None
        prof = find_app_profile(self.cfg, self.edit_profile)
        self.edit_var.set(prof["name"] if prof else "Default")
        if prof:
            n = len(prof["apps"])
            self._hint_text = (f"Only applies while one of this profile's {n} app{'s' if n != 1 else ''} "
                               f"is in front. \"Same as Default\" keeps your normal action.")
        else:
            self._hint_text = ("Your normal layout. Click \"Press to change\", then press the button you "
                               "want to change - or click it in the picture.")
        if not self.listening:
            self.map_hint.config(text=self._hint_text, fg=theme.MUTED, bg=theme.PANEL)
        base = get_mapping(self.cfg, pad_profile)
        overrides = prof.get("buttons", {}).get(pad_profile, {}) if prof else {}
        all_labels = [label for _, label in ACTIONS]
        for bid in button_ids:
            if prof:
                inherit = f"↺  Same as Default ({short_action(base.get(bid, 'none'))})"
                values = [inherit] + all_labels
                current = overrides.get(bid)
                value_text = ACTION_LABEL[current] if current else inherit

                def pick(label, b=bid, inh=inherit, p=prof):
                    btns = p.setdefault("buttons", {}).setdefault(pad_profile, {})
                    if label == inh:
                        btns.pop(b, None)
                    else:
                        btns[b] = LABEL_ACTION[label]
                    self.refresh_tips()
                row, name, cb, _ = self._map_row(button_label(pad_profile, bid), None, values, pick,
                                                 value_text=value_text)
                if current:
                    name.config(fg=theme.ACCENT)
            else:
                def pick(label, b=bid):
                    self.cfg["profiles"].setdefault(pad_profile, {})[b] = LABEL_ACTION[label]
                    self.refresh_tips()
                row, name, cb, _ = self._map_row(button_label(pad_profile, bid), base.get(bid, "none"),
                                                 all_labels, pick)
            self.rows[bid] = (row, name, cb)

        hdr = tk.Frame(self.map_inner, bg=theme.PANEL, padx=int(8 * S))
        hdr.pack(fill="x", pady=(int(20 * S), int(4 * S)))
        tk.Label(hdr, text="QUICK MENU", font=self.f_section, bg=theme.PANEL, fg=theme.MUTED).pack(anchor="w")
        tk.Label(hdr, text="Shared by all profiles. Hold the quick-menu button, point the stick at a slot, let go.",
                 font=self.f_small, bg=theme.PANEL, fg=theme.MUTED).pack(anchor="w")
        one_shot = [label for _, label in ONE_SHOT_ACTIONS]
        for i, slot in enumerate(RADIAL_SLOTS):
            holder = {}

            def pick(label, i=i, h=holder):
                act = LABEL_ACTION[label]
                self.cfg["radial_items"][i] = act
                h["g"].config(text=ACTION_GLYPH.get(act, "") or "")
            act = self.cfg["radial_items"][i]
            *_, g = self._map_row(slot, act, one_shot, pick, glyph=ACTION_GLYPH.get(act, "") or "")
            holder["g"] = g
        self.map_canvas.yview_moveto(0)
        self.pad_view.build(pad_profile)
        self.pad_overlay.build(pad_profile)
        self.refresh_tips()

    # ---- remap by pressing
    def toggle_listen(self):
        if self.listening:
            self._end_listen()
            return
        if not self.status["connected"]:
            self.toast.show("Connect your controller first", theme.TONES["off"])
            return
        self.listening = True
        self.engine.cmds.put("listen")
        self.listen_btn.config(text="Cancel")
        self.map_hint.config(text="●  Listening…  press the button you want to change on your controller.",
                             fg=theme.ACCENT, bg=theme.ACCENT_BG)
        self.root.bind("<Escape>", lambda e: self._end_listen())
        self._listen_job = self.root.after(12000, self._end_listen)

    def _end_listen(self):
        if not self.listening:
            return
        self.listening = False
        self.engine.cmds.put("listen_off")
        if self._listen_job:
            self.root.after_cancel(self._listen_job)
            self._listen_job = None
        self.root.unbind("<Escape>")
        try:
            self.listen_btn.config(text="Press to change")
            self.map_hint.config(text=self._hint_text, fg=theme.MUTED, bg=theme.PANEL)
        except tk.TclError:
            pass

    def on_captured(self, bid):
        if not self.listening:
            return
        self._end_listen()
        self.focus_button(bid, follow_profile=False)

    def focus_button(self, bid, follow_profile=True):
        want = self.status.get("app_profile")
        if follow_profile and want != self.edit_profile:
            self.edit_profile = want
            self._rebuild_mapping()
        if bid not in self.rows:
            return
        self.show_tab("Buttons")
        row, name, cb = self.rows[bid]
        self.root.update_idletasks()
        total = max(self.map_inner.winfo_height(), 1)
        self.map_canvas.yview_moveto(max(0.0, row.winfo_y() / total - 0.15))
        old_fg = name.cget("fg")
        for w in (row, name):
            w.config(bg=theme.ACCENT_BG)
        name.config(fg=theme.ACCENT)

        def unflash():
            if bid not in self._lit:
                for w in (row, name):
                    w.config(bg=theme.PANEL)
                name.config(fg=old_fg)
        self.root.after(900, unflash)
        cb.focus_set()
        self.root.after(60, lambda: self.root.tk.call("ttk::combobox::Post", cb))

    def reset_mapping(self):
        prof = find_app_profile(self.cfg, self.edit_profile)
        if prof:
            prof["buttons"] = {"generic": {}, "xinput": {}}
            msg = f"{prof['name']} now matches Default"
        else:
            self.cfg["profiles"][self.map_profile or "generic"] = {}
            self.cfg["radial_items"] = list(DEFAULT_RADIAL)
            msg = "Buttons reset to defaults"
        self.schedule_save()
        self._rebuild_mapping()
        self.toast.show(msg, theme.TONES["info"])

    def active_mapping(self):
        return get_mapping(self.cfg, self.map_profile or "generic", self.status.get("app_profile"))

    def refresh_tips(self):
        for w in self.tips.winfo_children():
            w.destroy()
        profile = self.map_profile or "generic"
        by_action = {}
        for bid, act in self.active_mapping().items():
            by_action.setdefault(act, []).append(short_label(profile, bid))
        move, scroll = ("Right stick", "Left stick") if self.cfg["swap_sticks"] else ("Left stick", "Right stick")
        lines = [(move, "Move cursor"), (scroll, "Scroll")]
        for act in ("left_click", "right_click", "keyboard", "radial_menu", "toggle", "precision", "boost"):
            if act in by_action:
                lines.append((" / ".join(by_action[act]), short_action(act)))
        for k, v in lines:
            r = tk.Frame(self.tips, bg=theme.PANEL)
            r.pack(fill="x", pady=1)
            tk.Label(r, text=k, font=self.f_h, bg=theme.PANEL, fg=theme.ACCENT, width=12, anchor="w").pack(side="left")
            tk.Label(r, text=v, font=self.f_small, bg=theme.PANEL, fg=theme.TEXT, anchor="w").pack(side="left")

    # ---- Profiles tab
    def _build_profiles(self, f):
        S = self.S
        tk.Label(f, text="Give apps their own button layout. It switches automatically when the app is in front.",
                 font=self.f_body, bg=theme.PANEL, fg=theme.TEXT, wraplength=int(520 * S), justify="left").pack(
            anchor="w", pady=(0, int(12 * S)))
        cols = tk.Frame(f, bg=theme.PANEL)
        cols.pack(fill="both", expand=True)
        self.prof_list = tk.Frame(cols, bg=theme.PANEL, width=int(190 * S))
        self.prof_list.pack(side="left", fill="y")
        self.prof_list.pack_propagate(False)
        tk.Frame(cols, bg=theme.BORDER, width=1).pack(side="left", fill="y", padx=int(14 * S))
        self.prof_detail = tk.Frame(cols, bg=theme.PANEL)
        self.prof_detail.pack(side="left", fill="both", expand=True)

    def refresh_profiles(self):
        S = self.S
        for w in self.prof_list.winfo_children():
            w.destroy()
        active = self.status.get("app_profile")
        entries = [(None, "Default", "Everywhere else")] + [
            (p["id"], p["name"], f"{len(p['apps'])} app{'s' if len(p['apps']) != 1 else ''}")
            for p in self.cfg["app_profiles"]]
        if self.sel_profile and not find_app_profile(self.cfg, self.sel_profile):
            self.sel_profile = None
        for pid, name, sub in entries:
            on = pid == self.sel_profile
            bg = theme.PANEL2 if on else theme.PANEL
            row = tk.Frame(self.prof_list, bg=bg, cursor="hand2")
            row.pack(fill="x", pady=1)
            tk.Frame(row, bg=theme.ACCENT if on else bg, width=3).pack(side="left", fill="y")
            txt = tk.Frame(row, bg=bg, padx=int(10 * S), pady=int(6 * S))
            txt.pack(side="left", fill="x", expand=True)
            line = tk.Frame(txt, bg=bg)
            line.pack(anchor="w")
            tk.Label(line, text=name, font=self.f_h, bg=bg, fg=theme.TEXT).pack(side="left")
            if pid == active and self.status["connected"]:
                tk.Label(line, text="  ● in use", font=self.f_small, bg=bg, fg=theme.ACCENT).pack(side="left")
            tk.Label(txt, text=sub, font=self.f_small, bg=bg, fg=theme.MUTED).pack(anchor="w")
            for w in (row, txt, line, *line.winfo_children(), *txt.winfo_children()):
                w.bind("<Button-1>", lambda e, p=pid: self._select_profile(p))
        tk.Label(self.prof_list, text="NEW PROFILE", font=self.f_section, bg=theme.PANEL, fg=theme.MUTED).pack(
            anchor="w", pady=(int(18 * S), int(6 * S)))
        for tpl in PROFILE_TEMPLATES:
            self._button(self.prof_list, f"+  {tpl}", lambda t=tpl: self._new_profile(t)).pack(
                fill="x", pady=2)
        self._button(self.prof_list, "Import from file…", self.import_file).pack(fill="x", pady=(int(10 * S), 2))
        self._profile_details()

    def _select_profile(self, pid):
        self.sel_profile = pid
        self.refresh_profiles()

    def _new_profile(self, template):
        import uuid
        tpl = PROFILE_TEMPLATES[template]
        names = {p["name"] for p in self.cfg["app_profiles"]}
        base = "New profile" if template == "Blank" else template
        name, n = base, 2
        while name in names:
            name, n = f"{base} {n}", n + 1
        p = {"id": uuid.uuid4().hex[:8], "name": name, "apps": list(tpl["apps"]),
             "buttons": json.loads(json.dumps(tpl["buttons"]))}
        self.cfg["app_profiles"].append(p)
        self.sel_profile = p["id"]
        self.schedule_save()
        self.refresh_profiles()
        self.toast.show(f"Created \"{name}\"", theme.TONES["info"])

    def _profile_details(self):
        S = self.S
        d = self.prof_detail
        for w in d.winfo_children():
            w.destroy()
        p = find_app_profile(self.cfg, self.sel_profile)
        if not p:
            tk.Label(d, text="Default", font=("Segoe UI Semibold", F(14)), bg=theme.PANEL, fg=theme.TEXT).pack(anchor="w")
            tk.Label(d, text="Your normal layout. It's used in every app that doesn't have its own profile.",
                     font=self.f_body, bg=theme.PANEL, fg=theme.MUTED, wraplength=int(400 * S), justify="left").pack(
                anchor="w", pady=(4, int(14 * S)))
            self._button(d, "Edit Default buttons", lambda: self._edit_buttons_of(None), primary=True).pack(
                anchor="w")
            self._link(d, "Export the Default layout to a file…", lambda: self.export_profile(None)).pack(
                anchor="w", pady=(int(10 * S), 0))
            tk.Label(d, text="Tip: start from the Browser or Video player template on the left - they come with\n"
                             "sensible buttons for tabs and playback.", font=self.f_small, bg=theme.PANEL, fg=theme.MUTED,
                     justify="left").pack(anchor="w", pady=(int(18 * S), 0))
            return

        head = tk.Frame(d, bg=theme.PANEL)
        head.pack(fill="x")
        self._section(head, "Name")
        head.winfo_children()[-1].pack_configure(side="left")
        self._link(head, "Export to file…", lambda: self.export_profile(p["id"])).pack(
            side="right", anchor="n")
        name = self._entry(d, p["name"])
        name.pack(fill="x", ipady=int(4 * S))

        def renamed(e=None):
            new = name.get().strip()
            if new and new != p["name"]:
                p["name"] = new
                self.schedule_save()
                self._refresh_profile_list_only()
        name.bind("<KeyRelease>", renamed)

        self._section(d, "Apps that use this profile", top=14)
        chips = tk.Frame(d, bg=theme.PANEL)
        chips.pack(fill="x")
        if not p["apps"]:
            tk.Label(chips, text="No apps yet - add one below.", font=self.f_small, bg=theme.PANEL, fg=theme.MUTED).pack(
                anchor="w")
        for exe in p["apps"]:
            chip = tk.Frame(chips, bg=theme.PANEL2, padx=int(10 * S), pady=int(3 * S))
            chip.pack(anchor="w", pady=2)
            tk.Label(chip, text=exe, font=self.f_body, bg=theme.PANEL2, fg=theme.TEXT).pack(side="left")
            x = tk.Label(chip, text="", font=(theme.ICON_FONT, F(8)), bg=theme.PANEL2, fg=theme.MUTED, cursor="hand2")
            x.pack(side="left", padx=(int(10 * S), 0))
            x.bind("<Button-1>", lambda e, a=exe: self._remove_app(p, a))
            x.bind("<Enter>", lambda e, w=x: w.config(fg=theme.DANGER))
            x.bind("<Leave>", lambda e, w=x: w.config(fg=theme.MUTED))

        add = tk.Frame(d, bg=theme.PANEL)
        add.pack(fill="x", pady=(int(8 * S), 0))
        pick_var = tk.StringVar(value="Add a running app…")
        apps_cache = {}

        def fill():
            apps_cache.clear()
            vals = []
            for exe, title in running_apps():
                label = f"{exe}  -  {title[:40]}"
                apps_cache[label] = exe
                vals.append(label)
            box.config(values=vals or ["(no other apps open)"])
        box = ttk.Combobox(add, textvariable=pick_var, state="readonly", font=self.f_body, postcommand=fill)
        box.pack(fill="x")

        def picked(e):
            exe = apps_cache.get(pick_var.get())
            if exe:
                self._add_app(p, exe)
        box.bind("<<ComboboxSelected>>", picked)
        manual = tk.Frame(d, bg=theme.PANEL)
        manual.pack(fill="x", pady=(int(6 * S), 0))
        entry = self._entry(manual, "")
        entry.pack(side="left", fill="x", expand=True, ipady=int(3 * S))
        hint = "or type a program, e.g. spotify.exe"
        entry.insert(0, hint)
        entry.config(fg=theme.MUTED)
        entry.bind("<FocusIn>", lambda e: entry.get() == hint and (entry.delete(0, "end"), entry.config(fg=theme.TEXT)))

        def add_typed(e=None):
            exe = entry.get().strip().lower()
            if exe and exe != hint:
                self._add_app(p, exe if exe.endswith(".exe") else exe + ".exe")
        entry.bind("<Return>", add_typed)
        self._button(manual, "Add", add_typed).pack(side="left", padx=(int(6 * S), 0))

        self._section(d, "Button changes", top=14)
        pad = self.map_profile or "generic"
        changes = p.get("buttons", {}).get(pad, {})
        if changes:
            for bid, act in list(changes.items())[:6]:
                tk.Label(d, text=f"{short_label(pad, bid)}  →  {short_action(act)}", font=self.f_small,
                         bg=theme.PANEL, fg=theme.TEXT).pack(anchor="w")
            if len(changes) > 6:
                tk.Label(d, text=f"…and {len(changes) - 6} more", font=self.f_small, bg=theme.PANEL, fg=theme.MUTED).pack(
                    anchor="w")
        else:
            tk.Label(d, text="Same as Default for now.", font=self.f_small, bg=theme.PANEL, fg=theme.MUTED).pack(anchor="w")

        btns = tk.Frame(d, bg=theme.PANEL)
        btns.pack(fill="x", pady=(int(14 * S), 0))
        self._button(btns, "Edit buttons", lambda: self._edit_buttons_of(p["id"]), primary=True).pack(side="left")
        dele = self._button(btns, "Delete profile", None, danger=True)
        dele.pack(side="left", padx=int(8 * S))
        state = {"armed": False}

        def delete():
            if not state["armed"]:
                state["armed"] = True
                dele.config(text="Click again to delete")
                self.root.after(3000, lambda: dele.winfo_exists() and (dele.config(text="Delete profile"),
                                                                       state.update(armed=False)))
                return
            self.cfg["app_profiles"] = [x for x in self.cfg["app_profiles"] if x["id"] != p["id"]]
            self.sel_profile = None
            if self.edit_profile == p["id"]:
                self.edit_profile = None
                self._rebuild_mapping()
            self.schedule_save()
            self.refresh_profiles()
            self.toast.show(f"Deleted \"{p['name']}\"", theme.TONES["info"])
        dele.config(command=delete)

    # ---- sharing profiles / backups
    def _link(self, parent, text, command):
        lab = tk.Label(parent, text=text, font=self.f_small, bg=theme.PANEL, fg=theme.ACCENT, cursor="hand2")
        lab.bind("<Button-1>", lambda e: command())
        lab.bind("<Enter>", lambda e: lab.config(font=self.f_small + ("underline",)))
        lab.bind("<Leave>", lambda e: lab.config(font=self.f_small))
        return lab

    FILE_TYPES = [("Controller Mouse file", "*.cmprofile"), ("All files", "*.*")]

    def _write_file(self, title, initial, payload):
        from tkinter import filedialog
        safe = "".join(ch for ch in initial if ch.isalnum() or ch in " -_").strip() or "profile"
        path = filedialog.asksaveasfilename(parent=self.root, title=title, initialfile=safe + ".cmprofile",
                                            defaultextension=".cmprofile", filetypes=self.FILE_TYPES)
        if not path:
            return False
        try:
            Path(path).write_text(json.dumps(payload, indent=2, ensure_ascii=False), encoding="utf-8")
        except OSError as e:
            self.toast.show(f"Couldn't save the file: {e.strerror or e}", theme.TONES["off"])
            return False
        return True

    def export_profile(self, pid):
        p = find_app_profile(self.cfg, pid)
        payload = file_payload("profile" if p else "default", self.cfg, p)
        name = p["name"] if p else "Default layout"
        if self._write_file("Export profile", name, payload):
            self.toast.show(f"Exported \"{name}\"", theme.TONES["info"])

    def backup_settings(self):
        if self._write_file("Back up all settings", "Controller Mouse backup", file_payload("backup", self.cfg)):
            self.toast.show("Settings backed up", theme.TONES["info"])

    def import_file(self):
        from tkinter import filedialog, messagebox
        path = filedialog.askopenfilename(parent=self.root, title="Import a profile or backup",
                                          filetypes=self.FILE_TYPES)
        if not path:
            return
        try:
            kind, body = parse_file(json.loads(Path(path).read_text(encoding="utf-8")))
        except (OSError, ValueError) as e:
            self.toast.show(f"Can't use that file: {e}", theme.TONES["off"])
            return
        if kind == "profile":
            body["name"] = unique_name(body["name"], {x["name"] for x in self.cfg["app_profiles"]})
            self.cfg["app_profiles"].append(body)
            self.sel_profile = body["id"]
            self.schedule_save()
            self.show_tab("Profiles")
            self.toast.show(f"Imported \"{body['name']}\"", theme.TONES["info"])
        elif kind == "default":
            if not messagebox.askyesno("Import Default layout", "Replace your Default buttons and quick menu "
                                       "with the ones in this file?", parent=self.root):
                return
            self.cfg["profiles"] = body["profiles"]
            if body["radial_items"]:
                self.cfg["radial_items"] = body["radial_items"]
            self.schedule_save()
            self._rebuild_mapping()
            self.toast.show("Default layout imported", theme.TONES["info"])
        else:   # backup
            if not messagebox.askyesno("Restore backup", "Replace all your settings and profiles with the ones "
                                       "in this backup?", parent=self.root):
                return
            for keep in ("geometry", "tray_hint_shown", "onboarded", "admin_mode", "start_with_windows"):
                body[keep] = self.cfg.get(keep)
            self.cfg.clear()
            self.cfg.update(body)
            save_config(self.cfg)
            self.tray.overlay = bool(self.cfg.get("overlay"))
            self.rebuild()
            self.toast.show("Backup restored", theme.TONES["info"])
    def _refresh_profile_list_only(self):
        details = self.prof_detail.winfo_children()
        focus = self.root.focus_get()
        for w in self.prof_list.winfo_children():
            w.destroy()
        keep = self._profile_details
        self._profile_details = lambda: None
        try:
            self.refresh_profiles()
        finally:
            self._profile_details = keep
        if focus and focus.winfo_exists():
            focus.focus_set()
        del details

    def _add_app(self, p, exe):
        exe = exe.lower()
        if exe not in p["apps"]:
            p["apps"].append(exe)
            self.schedule_save()
        self.refresh_profiles()

    def _remove_app(self, p, exe):
        p["apps"] = [a for a in p["apps"] if a != exe]
        self.schedule_save()
        self.refresh_profiles()

    def _edit_buttons_of(self, pid):
        self.edit_profile = pid
        self._rebuild_mapping()
        self.show_tab("Buttons")

    # ---- Appearance tab
    def _build_appearance(self, f):
        S = self.S
        self._section(f, "Theme")
        cards = tk.Frame(f, bg=theme.PANEL)
        cards.pack(anchor="w")
        for name in ("dark", "light"):
            self._theme_card(cards, name).pack(side="left", padx=(0, int(12 * S)))

        self._section(f, "Accent colour", top=18)
        sw = tk.Frame(f, bg=theme.PANEL)
        sw.pack(anchor="w")
        dark = self.cfg.get("theme", "dark") == "dark"
        for name, (cd, cl) in ACCENTS.items():
            col = cd if dark else cl
            on = name == self.cfg.get("accent")
            size = int(44 * S)
            box = tk.Frame(sw, bg=theme.PANEL)
            box.pack(side="left", padx=(0, int(10 * S)))
            c = tk.Canvas(box, width=size, height=size, bg=theme.PANEL, highlightthickness=0, cursor="hand2")
            c.pack()
            if on:
                c.create_oval(2, 2, size - 2, size - 2, outline=theme.TEXT, width=max(2, int(2 * S)))
            m = int(7 * S)
            c.create_oval(m, m, size - m, size - m, fill=col, outline="")
            if on:
                c.create_text(size / 2, size / 2, text="", font=(theme.ICON_FONT, F(10)), fill=theme.ON_ACCENT)
            tk.Label(box, text=name.capitalize(), font=self.f_small, bg=theme.PANEL, fg=theme.TEXT if on else theme.MUTED).pack()
            c.bind("<Button-1>", lambda e, n=name: self._set_look("accent", n))

        self._section(f, "Text & size", top=18)
        Segmented(f, self, UI_SCALES, float(self.cfg.get("ui_scale") or 1.0),
                  lambda v: self._set_look("ui_scale", v)).pack(anchor="w")
        tk.Label(f, text="Makes text, the keyboard, the quick menu and pop-ups bigger - handy from the couch.",
                 font=self.f_small, bg=theme.PANEL, fg=theme.MUTED).pack(anchor="w", pady=(int(6 * S), 0))

    def _theme_card(self, parent, name):
        S = self.S
        pal = PALETTES[name]
        acc = ACCENTS.get(self.cfg.get("accent"), ACCENTS["green"])[0 if name == "dark" else 1]
        on = name == self.cfg.get("theme", "dark")
        w, h = int(170 * S), int(112 * S)
        frame = tk.Frame(parent, bg=theme.PANEL)
        c = tk.Canvas(frame, width=w, height=h, bg=theme.PANEL, highlightthickness=0, cursor="hand2")
        c.pack()
        round_rect(c, 2, 2, w - 2, h - 2, 12 * S, fill=pal["BG"], outline=theme.ACCENT if on else theme.BORDER,
                   width=max(2, int(2 * S)) if on else 1)
        round_rect(c, 12 * S, 14 * S, 60 * S, h - 12 * S, 6 * S, fill=pal["PANEL"], outline="")
        round_rect(c, 68 * S, 14 * S, w - 12 * S, h - 12 * S, 6 * S, fill=pal["PANEL"], outline="")
        for i in range(3):
            y = (26 + i * 18) * S
            c.create_rectangle(78 * S, y, (78 + 50 - i * 8) * S, y + 4 * S, fill=pal["MUTED"], outline="")
            c.create_rectangle((w - 40 * S), y - 2 * S, (w - 22 * S), y + 6 * S, fill=acc if i != 1 else pal["BORDER"],
                               outline="")
        c.create_oval(24 * S, 30 * S, 48 * S, 54 * S, fill=pal["PANEL2"], outline=acc, width=2)
        tk.Label(frame, text=name.capitalize(), font=self.f_h, bg=theme.PANEL, fg=theme.ACCENT if on else theme.TEXT).pack(
            pady=(int(4 * S), 0))
        c.bind("<Button-1>", lambda e: self._set_look("theme", name))
        return frame

    def _set_look(self, key, value):
        if self.cfg.get(key) == value:
            return
        self.cfg[key] = value
        self.schedule_save()
        self.root.after(10, self.rebuild)

    # ---- Controller tab (live overlay + vibration)
    def _build_controller(self, f):
        S = self.S
        area = ScrollArea(f, self)
        area.pack(fill="both", expand=True)
        f = area.inner
        pct = lambda v: f"{v:.0f}%"  # noqa: E731
        self._section(f, "Live overlay")
        self._switch_row(f, "overlay", "Show controller overlay",
                         "A see-through picture of your controller floats on top of everything and lights up "
                         "as you press buttons, squeeze triggers and move the sticks. Clicks pass straight "
                         "through it. Only this window or the tray menu turns it on or off.",
                         on_change=self.set_overlay)
        for label, key, opts in (("Position", "overlay_corner", PadOverlay.CORNERS),
                                 ("Size", "overlay_size", [(n, v) for n, v, _ in PadOverlay.SIZES])):
            row = tk.Frame(f, bg=theme.PANEL)
            row.pack(fill="x", pady=int(5 * S))
            tk.Label(row, text=label, font=self.f_h, bg=theme.PANEL, fg=theme.TEXT, width=8, anchor="w").pack(side="left")
            seg = Segmented(row, self, opts, self.cfg.get(key), lambda v, k=key: self._overlay_setting(k, v))
            seg.pack(side="left")
            self.segs[key] = seg
        tk.Frame(f, bg=theme.PANEL, height=int(6 * S)).pack()
        self._slider(f, "overlay_opacity", "Opacity", 30, 100, 1, pct, None)
        self._switch_row(f, "overlay_names", "Show what each press does",
                         "A label under the picture names the button and its action, like \"A · Left click\".")
        self._switch_row(f, "overlay_autohide", "Fade out when idle",
                         "The overlay disappears after a few seconds without input and comes back the moment "
                         "you touch the controller.")

        self._section(f, "Vibration", top=14)
        self.rumble_holder = tk.Frame(f, bg=theme.PANEL)
        self.rumble_holder.pack(fill="x")
        self.rumble_note = tk.Label(self.rumble_holder, font=self.f_small, bg=theme.WARN_BG, fg=theme.WARN, justify="left",
                                    anchor="w", padx=int(10 * S), pady=int(7 * S), wraplength=int(450 * S),
                                    text="Your controller is connected in generic (DirectInput) mode, and "
                                         "Windows can't send vibration to controllers in that mode. Vibration "
                                         "works when it connects as an Xbox-compatible controller - many pads "
                                         "switch with a button combo held while plugging in (see its manual).")
        self._switch_row(f, "rumble", "Vibration", "Feel what's happening without looking at the screen.")
        self._slider(f, "rumble_strength", "Strength", 10, 100, 1, pct, None)
        self._switch_row(f, "rumble_clicks", "Clicks", "A crisp tap every time you click.")
        self._switch_row(f, "rumble_nav", "Menus & keyboard",
                         "A light tick for each quick-menu slot and keyboard key you move over.")
        self._switch_row(f, "rumble_edges", "Edges & links",
                         "A soft bump when the cursor hits the edge of the screen, and a tick when it lands "
                         "on something clickable.")
        self._switch_row(f, "rumble_modes", "Status changes",
                         "Its own pattern for each: resume (two rising pulses), pause (fades out), "
                         "controller connected and profile switched.")
        row = tk.Frame(f, bg=theme.PANEL)
        row.pack(fill="x", pady=(int(12 * S), int(4 * S)))
        self._button(row, "Test vibration", self.test_rumble, primary=True).pack(side="left")
        tk.Label(row, text="Plays a click, a resume and an edge bump.", font=self.f_small, bg=theme.PANEL,
                 fg=theme.MUTED).pack(side="left", padx=int(10 * S))
        self.update_rumble_note()

    def update_rumble_note(self):
        if not hasattr(self, "rumble_note"):
            return
        st = self.status
        need = st["connected"] and not st.get("rumble")
        if need and not self.rumble_note.winfo_manager():
            self.rumble_note.pack(fill="x", pady=(0, int(8 * self.S)), padx=(0, int(10 * self.S)))
        elif not need and self.rumble_note.winfo_manager():
            self.rumble_note.pack_forget()

    def test_rumble(self):
        st = self.status
        if not st["connected"]:
            self.toast.show("Connect your controller first", theme.TONES["off"])
        elif not st.get("rumble"):
            self.toast.show("This controller mode can't vibrate", theme.TONES["paused"])
        else:
            self.engine.cmds.put(("buzz", "test"))

    def set_overlay(self, on):
        on = bool(on)
        self.cfg["overlay"] = on
        self.schedule_save()
        sw = self.switches.get("overlay")
        if sw and sw.value != on:
            sw.set(on, animate=True)
        self.tray.overlay = on
        if on:
            self.pad_overlay.show()
        else:
            self.pad_overlay.close()

    def _recreate_overlay(self):
        old = self.pad_overlay
        self.pad_overlay = PadOverlay(self)
        self.pad_overlay.build(self.map_profile or "generic")
        old.top.destroy()
        if self.cfg.get("overlay"):
            self.pad_overlay.show()

    def _overlay_setting(self, key, value):
        if self.cfg.get(key) == value:
            return
        self.cfg[key] = value
        self.schedule_save()
        self.segs[key].set(value)
        if key == "overlay_size":
            self._recreate_overlay()
        elif self.pad_overlay.visible:
            self.pad_overlay.place()
        if not self.cfg.get("overlay"):
            self.toast.show("Turn on \"Show controller overlay\" to see it", theme.TONES["info"])

    # ---- Options tab
    def _build_options(self, f):
        S = self.S
        area = ScrollArea(f, self)
        area.pack(fill="both", expand=True)
        f = area.inner
        self._section(f, "Feedback")
        self._switch_row(f, "notifications", "On-screen notifications",
                         "A small pop-up when you pause, resume, switch profile or plug the controller in.")
        self._switch_row(f, "locate_on_resume", "Highlight the cursor on resume",
                         "A ring briefly closes in on the cursor so you can find it right away.")
        self._section(f, "Gaming", top=10)
        self._switch_row(f, "auto_pause_fullscreen", "Auto-pause in fullscreen games",
                         "Mouse mode turns off while a fullscreen app is focused and comes back when you leave it. "
                         "Press your pause button to override it for that window.")
        self._section(f, "Startup", top=10)
        self._switch_row(f, "start_with_windows", "Start with Windows",
                         "Launch automatically (in the tray) when you sign in.",
                         on_change=self.set_start_with_windows)
        self._switch_row(f, "start_minimized", "Start hidden in the tray",
                         "Don't open this window when the app starts.")

        self._section(f, "Admin rights", top=10)
        self.admin_status = tk.Label(f, font=self.f_small, bg=theme.PANEL, justify="left", anchor="w",
                                     wraplength=int(450 * S))
        self.admin_status.pack(anchor="w", fill="x", pady=(0, int(4 * S)))
        self._switch_row(f, "admin_switch", "Run with admin rights",
                         "Windows blocks normal apps from clicking or typing in windows that run as administrator "
                         "(Task Manager, installers, some settings). With this on, the controller works everywhere. "
                         "Asks for permission once.",
                         on_change=self.set_admin_mode, value=bool(self.cfg.get("admin_mode")))
        self._refresh_admin_status()

        self._section(f, "Updates", top=10)
        self._switch_row(f, "auto_update_check", "Check for updates automatically",
                         "Looks for a new version on GitHub about once a day. Nothing is installed without asking.")
        up = tk.Frame(f, bg=theme.PANEL)
        up.pack(fill="x", pady=(int(6 * S), 0))
        self._button(up, "Check now", lambda: self.check_updates(manual=True)).pack(side="left")
        self.update_status = tk.Label(up, text=f"You have {VERSION.replace('-', ' ')}", font=self.f_small,
                                      bg=theme.PANEL, fg=theme.MUTED)
        self.update_status.pack(side="left", padx=int(10 * S))

        self._section(f, "Diagnostics", top=14)
        tk.Label(f, text="Something not working? Copy this report and paste it into your bug report - it lists "
                         "your setup and the app's recent log (no personal files).",
                 font=self.f_small, bg=theme.PANEL, fg=theme.MUTED, wraplength=int(450 * S), justify="left").pack(
            anchor="w")
        dg = tk.Frame(f, bg=theme.PANEL)
        dg.pack(fill="x", pady=(int(8 * S), 0))
        self._button(dg, "Copy diagnostics", self.copy_diagnostics).pack(side="left")
        self._button(dg, "Open log folder", lambda: os.startfile(str(DATA_DIR))).pack(side="left", padx=int(8 * S))
        self._section(f, "Backup", top=10)
        tk.Label(f, text="Save every setting and profile to one file - to keep it safe or move it to another PC.",
                 font=self.f_small, bg=theme.PANEL, fg=theme.MUTED, wraplength=int(450 * S), justify="left").pack(anchor="w")
        bk = tk.Frame(f, bg=theme.PANEL)
        bk.pack(fill="x", pady=(int(8 * S), 0))
        self._button(bk, "Back up settings…", self.backup_settings).pack(side="left")
        self._button(bk, "Restore from file…", self.import_file).pack(side="left", padx=int(8 * S))
        bottom = tk.Frame(f, bg=theme.PANEL)
        bottom.pack(fill="x", pady=(int(20 * S), int(4 * S)))
        self._button(bottom, "Take the tour", lambda: self.tutorial.start(), primary=True).pack(side="left")
        self._button(bottom, "Reset all settings", self.reset_all).pack(side="left", padx=int(8 * S))
        self._button(bottom, "Open settings folder", lambda: os.startfile(str(BASE_DIR))).pack(side="left")
        tk.Label(f, text=f"{APP_NAME} {VERSION.replace('-', ' ')}", font=self.f_small, bg=theme.PANEL, fg=theme.MUTED).pack(
            anchor="w", pady=(int(14 * S), 0))

    def reset_all(self):
        fresh = default_config()
        for keep in ("tray_hint_shown", "onboarded", "geometry", "app_profiles", "kb_v1", "admin_mode",
                     "start_with_windows", "last_update_check", "skip_version"):
            fresh[keep] = self.cfg.get(keep, fresh[keep])
        look_changed = any(self.cfg.get(k) != fresh[k] for k in ("theme", "accent", "ui_scale"))
        self.cfg.clear()
        self.cfg.update(fresh)
        self.schedule_save()
        if look_changed:
            self.rebuild()
        else:
            for key, (var, val, fmt) in self.sliders.items():
                var.set(self.cfg[key])
                val.config(text=fmt(self.cfg[key]))
            for key, sw in self.switches.items():
                if key in self.cfg:
                    sw.set(self.cfg[key])
            for key, seg in self.segs.items():
                seg.set(self.cfg[key])
            self.tray.overlay = bool(self.cfg.get("overlay"))
            self._recreate_overlay()
            if not self.cfg.get("overlay"):
                self.pad_overlay.hide()
            self._rebuild_mapping()
        self.toast.show("All settings reset (profiles kept)", theme.TONES["info"])

    # ---------------- behaviour ----------------
    def schedule_save(self):
        if self._save_job:
            self.root.after_cancel(self._save_job)
        self._save_job = self.root.after(400, lambda: save_config(self.cfg))

    def show(self):
        self.root.deiconify()
        self.root.update_idletasks()
        self._dark_titlebar()
        self.root.lift()
        self.root.attributes("-topmost", True)
        self.root.after(50, lambda: self.root.attributes("-topmost", False))
        self.root.focus_force()

    def hide(self):
        self._remember_geometry()
        self.schedule_save()
        self.root.withdraw()
        if not self.cfg.get("tray_hint_shown"):
            self.cfg["tray_hint_shown"] = True
            self.toast.show("Still running - find it in the system tray", theme.TONES["info"])

    def quit(self):
        self._remember_geometry()
        self.engine.stop()
        self.engine.join(1.0)
        self.tray.stop()
        if self._save_job:
            self.root.after_cancel(self._save_job)
        save_config(self.cfg)
        self.root.destroy()

    # ---- notice bar (Steam, admin windows, updates)
    def show_notice(self, kind, data=None):
        self.notice_state = (kind, data)
        bar, S = self.notice_bar, self.S
        for w in bar.winfo_children():
            w.destroy()
        if kind == "update":
            bg, fg, glyph = theme.ACCENT_BG, theme.ACCENT, "\ue896"
            text = (f"Version {data['version'].replace('-', ' ')} is available "
                    f"(you have {VERSION.replace('-', ' ')}).")
            actions = [("Update now", lambda: self.install_update(data), True)]
            if data.get("url"):
                actions.append(("What's new", lambda: os.startfile(data["url"]), False))
            actions.append(("Skip", lambda: self._skip_version(data["version"]), False))
        elif kind == "steam":
            bg, fg, glyph = theme.WARN_BG, theme.WARN, "\ue7ba"
            text = ("Steam is running. If the cursor moves too fast or clicks twice, Steam is controlling the "
                    "mouse too: in Steam, open Settings > Controller and turn off Steam Input for your controller.")
            actions = [("Don't show again", self._steam_never, False)]
        else:   # admin
            bg, fg, glyph = theme.WARN_BG, theme.WARN, "\ue7ba"
            text = (f"{data or 'A window'} runs as administrator, so Windows blocks controller clicks and typing "
                    f"in it. Turn on admin rights to control every window.")
            actions = [("Turn on admin rights", lambda: self.set_admin_mode(True), True)]
        bar.config(bg=bg, padx=int(12 * S), pady=int(8 * S))
        tk.Label(bar, text=glyph, font=(theme.ICON_FONT, F(12)), bg=bg, fg=fg).pack(
            side="left", anchor="n", padx=(0, int(10 * S)), pady=(int(2 * S), 0))
        x = tk.Label(bar, text="\ue711", font=(theme.ICON_FONT, F(9)), bg=bg, fg=theme.MUTED, cursor="hand2")
        x.pack(side="right", anchor="n", padx=(int(10 * S), 0), pady=(int(4 * S), 0))
        x.bind("<Button-1>", lambda e: self.hide_notice(remember=True))
        for label, cmd, primary in reversed(actions):
            b = self._button(bar, label, cmd, primary=primary)
            b.config(padx=int(10 * S), pady=int(3 * S))
            b.pack(side="right", anchor="n", padx=(int(6 * S), 0))
        wrap = int((560 if len(actions) == 1 else 420) * S)
        tk.Label(bar, text=text, font=self.f_small, bg=bg, fg=theme.TEXT, justify="left", anchor="w",
                 wraplength=wrap).pack(side="left", fill="x", expand=True)
        if not bar.winfo_manager():
            bar.pack(fill="x", padx=self.P, pady=(int(10 * S), 0), before=self.body_frame)

    def hide_notice(self, remember=False):
        if remember and self.notice_state:
            self.notices_closed.add(self.notice_state[0])
        self.notice_state = None
        self.notice_bar.pack_forget()

    def _steam_tick(self):
        try:
            if self.cfg.get("steam_warning") and self.status["connected"] and not self.steam_shown:
                if system.steam_running():
                    self.steam_shown = True
                    log.info("Steam is running (it can map the controller to the mouse as well)")
                    if not self.notice_state and "steam" not in self.notices_closed:
                        self.show_notice("steam")
        finally:
            self.root.after(10000, self._steam_tick)

    def _steam_never(self):
        self.cfg["steam_warning"] = False
        self.schedule_save()
        self.hide_notice()

    # ---- admin rights
    def _refresh_admin_status(self):
        if not hasattr(self, "admin_status") or not self.admin_status.winfo_exists():
            return
        if system.is_elevated():
            txt, col = "●  Running with admin rights - every window can be controlled.", theme.ACCENT
        elif self.cfg.get("admin_mode"):
            txt, col = ("●  Admin rights are on, but this copy started without them. Close it from the tray "
                        "and start it again."), theme.WARN
        else:
            txt, col = ("●  Running with normal rights - windows that run as administrator (like Task Manager) "
                        "can't be controlled."), theme.MUTED
        self.admin_status.config(text=txt, fg=col)

    def set_admin_mode(self, on):
        sw = self.switches.get("admin_switch")
        if on:
            self.toast.show("Confirm the Windows prompt to allow admin rights", theme.TONES["info"])
            self.root.update()
            ok = system.create_admin_task()
            if not ok:
                if sw:
                    sw.set(False)
                why = " - the prompt was cancelled" if ok is None else ""
                self.toast.show("Admin rights not turned on" + why, theme.TONES["off"])
                return
            self.cfg["admin_mode"] = True
            try:
                set_startup(False)   # from now on the admin task starts the app at sign-in
            except OSError:
                pass
            save_config(self.cfg)
            log.info("admin rights turned on")
            if sw and not sw.value:
                sw.set(True)
            if self.notice_state and self.notice_state[0] == "admin":
                self.hide_notice()
            if not system.is_elevated():
                self.toast.show("Restarting with admin rights…", theme.TONES["info"])
                self.after_exit = lambda: system.start_admin_task(show=True)
                self.root.after(800, self.quit)
        else:
            ok = system.delete_admin_task()
            if not ok:
                if sw:
                    sw.set(True)
                why = " - the prompt was cancelled" if ok is None else ""
                self.toast.show("Admin rights not turned off" + why, theme.TONES["off"])
                return
            self.cfg["admin_mode"] = False
            if self.cfg.get("start_with_windows"):
                try:
                    set_startup(True)
                except OSError:
                    pass
            save_config(self.cfg)
            log.info("admin rights turned off")
            if system.is_elevated():
                self.toast.show("Restarting without admin rights…", theme.TONES["info"])
                bat = BASE_DIR / "Start Controller Mouse.bat"
                # started through Explorer so the new copy doesn't inherit our admin rights
                self.after_exit = lambda: subprocess.Popen(["explorer.exe", str(bat)])
                self.root.after(800, self.quit)
        self._refresh_admin_status()

    def set_start_with_windows(self, on):
        if self.cfg.get("admin_mode") and system.task_exists():
            set_startup(False)   # the admin task starts the app at sign-in and checks this setting
        else:
            set_startup(on)

    # ---- updates
    def _set_update_status(self, text):
        if hasattr(self, "update_status") and self.update_status.winfo_exists():
            self.update_status.config(text=text)

    def _auto_update_check(self):
        if self.cfg.get("auto_update_check") and time.time() - float(self.cfg.get("last_update_check") or 0) > 20 * 3600:
            self.check_updates(manual=False)
        self.root.after(6 * 3600 * 1000, self._auto_update_check)

    def check_updates(self, manual=True):
        if self._checking:
            return
        self._checking = True
        if manual:
            self._set_update_status("Checking…")

        def work():
            try:
                info, err = updater.check(), None
            except updater.UpdateError as e:
                info, err = None, str(e)
            except Exception:
                log.exception("update check")
                info, err = None, "unexpected error (see the log)"
            self.events.put(("update_result", info, manual, err))
        threading.Thread(target=work, daemon=True).start()

    def on_update_result(self, info, manual, err):
        self._checking = False
        self.cfg["last_update_check"] = time.time()
        self.schedule_save()
        if err:
            log.info("update check failed: %s", err)
            self._set_update_status(f"Couldn't check: {err}")
            if manual:
                self.toast.show(f"Couldn't check for updates: {err}", theme.TONES["off"])
            return
        if info and updater.is_newer(info["version"]):
            log.info("update available: %s", info["version"])
            self._set_update_status(f"Version {info['version'].replace('-', ' ')} is available")
            if manual or info["version"] != self.cfg.get("skip_version"):
                self.show_notice("update", info)
        else:
            self._set_update_status(f"You're up to date ({VERSION.replace('-', ' ')})")
            if manual:
                self.toast.show("You have the latest version", theme.TONES["on"])

    def _skip_version(self, version):
        self.cfg["skip_version"] = version
        self.schedule_save()
        self.hide_notice()

    def install_update(self, info):
        from tkinter import messagebox
        if not messagebox.askyesno("Update", f"Download and install version {info['version'].replace('-', ' ')}? "
                                   "The app restarts afterwards. Your settings and profiles are kept.",
                                   parent=self.root):
            return
        self.hide_notice()
        self.toast.show("Downloading the update…", theme.TONES["info"])

        def work():
            try:
                backup = updater.install(info)
                self.events.put(("update_done", info["version"], str(backup), None))
            except updater.UpdateError as e:
                self.events.put(("update_done", info["version"], None, str(e)))
            except Exception:
                log.exception("update install")
                self.events.put(("update_done", info["version"], None, "unexpected error (see the log)"))
        threading.Thread(target=work, daemon=True).start()

    def on_update_done(self, version, backup, err):
        if err:
            log.info("update failed: %s", err)
            self.toast.show(f"Update failed: {err}", theme.TONES["off"])
            return
        log.info("updated to %s (previous version saved in %s)", version, backup)
        self.toast.show(f"Updated to {version.replace('-', ' ')} - restarting…", theme.TONES["on"])
        from ..main import relaunch
        self.after_exit = lambda: relaunch(self.cfg)
        self.root.after(900, self.quit)

    # ---- diagnostics
    def copy_diagnostics(self):
        extra = {
            "Admin rights": ("yes" if system.is_elevated() else "no")
                            + (" (admin mode on)" if self.cfg.get("admin_mode") else ""),
            "Steam running": "yes" if system.steam_running() else "no",
        }
        text = diagnostics.report(self.status, self.cfg, extra)
        self.root.clipboard_clear()
        self.root.clipboard_append(text)
        self.root.update()
        log.info("diagnostics copied")
        self.toast.show("Diagnostics copied - paste them into your bug report", theme.TONES["info"])

    def _tk_error(self, exc, val, tb):
        log.error("interface error", exc_info=(exc, val, tb))
        try:
            self.toast.show("Something went wrong - it was saved to the log (Options > Diagnostics)",
                            theme.TONES["off"])
        except Exception:
            pass

    def notify(self, text, tone):
        if self.cfg.get("notifications"):
            self.toast.show(text, theme.TONES.get(tone, theme.TEXT))

    def on_status(self, st):
        prev_app = self.status.get("app_profile")
        self.status = st
        effective = st["enabled"] and not st["auto_paused"]
        prof = find_app_profile(self.cfg, st.get("app_profile"))
        kind = st["kind"] + (f"   ·   Profile: {prof['name']}" if prof else "")
        if not st["connected"]:
            self.pill.config(text="●  No controller", bg=theme.PANEL2, fg=theme.MUTED)
            self.sub.config(text="Plug in a controller - it's picked up automatically")
            tray_state, tip = "off", f"{APP_NAME} - no controller"
        elif st["auto_paused"]:
            self.pill.config(text="●  Paused  ·  fullscreen app", bg=theme.WARN_BG, fg=theme.WARN)
            self.sub.config(text=kind)
            tray_state, tip = "paused", f"{APP_NAME} - paused (fullscreen app)"
        elif st["enabled"]:
            self.pill.config(text="●  Active", bg=theme.ACCENT_BG, fg=theme.ACCENT)
            self.sub.config(text=kind)
            tray_state, tip = "on", f"{APP_NAME} - active" + (f" ({prof['name']})" if prof else "")
        else:
            self.pill.config(text="●  Paused", bg=theme.WARN_BG, fg=theme.WARN)
            self.sub.config(text=kind)
            tray_state, tip = "paused", f"{APP_NAME} - paused"
        self.toggle_btn.config(text="Pause" if effective else "Resume")
        self.tray.set_state(tray_state, tip, effective) if hasattr(self, "tray") else None
        if st["connected"] and (st["profile"] != self.map_profile or len(self.rows) != len(st["buttons"])):
            self.build_mapping(st["profile"], st["buttons"])
        elif st.get("app_profile") != prev_app:
            self.refresh_tips()
        if self.current_tab == "Profiles" and st.get("app_profile") != prev_app:
            self.refresh_profiles()
        self.update_rumble_note()
        self.update_chip(st)
        if st.get("battery") in ("low", "empty") and hasattr(self, "tray"):
            self.tray.set_state(tray_state, tip + f" - battery {st['battery']}", effective)
        if not st["connected"]:
            self._end_listen()
        if self.tutorial.active and st["connected"]:
            if not effective:
                self.tutorial.saw_pause = True
            elif self.tutorial.saw_pause:
                self.tutorial.mark("pause")

    def on_keyboard(self, ev):
        kb, what = self.keyboard, ev[0]
        if what == "open":
            kb.open()
            self.tutorial.mark("keyboard")
        elif what == "close":
            kb.close()
        elif not kb.visible:
            return
        elif what == "move":
            kb.move(ev[1], ev[2])
        elif what == "press_down":
            kb.press_down()
        elif what == "press_up":
            kb.press_up()
        elif what == "press_repeat":
            kb.press_repeat()
        else:
            kb.do({"backspace": "back", "space": "space", "enter": "enter", "shift": "shift",
                   "symbols": "symbols", "caret_left": "left", "caret_right": "right"}.get(what, what))

    def handle(self, ev):
        kind = ev[0]
        if kind == "status":
            self.on_status(ev[1])
        elif kind == "toast":
            self.notify(ev[1], ev[2])
        elif kind == "alert":   # important enough to show even with notifications off
            self.toast.show(ev[1], theme.TONES.get(ev[2], theme.TEXT))
        elif kind == "locate":
            self.ring.play()
        elif kind == "precision":
            if ev[1] and self.cfg.get("crosshair"):
                self.crosshair.show()
            else:
                self.crosshair.hide_now()
        elif kind == "kb":
            self.on_keyboard(ev[1:])
        elif kind == "captured":
            self.on_captured(ev[1])
        elif kind == "admin_hint":
            if not self.cfg.get("admin_mode") and "admin" not in self.notices_closed:
                self.show_notice("admin", ev[1])
                self.toast.show("That window runs as administrator - see the note in Controller Mouse",
                                theme.TONES["paused"])
        elif kind == "update":
            self.show_notice("update", ev[1])
        elif kind == "update_result":
            self.on_update_result(*ev[1:])
        elif kind == "update_done":
            self.on_update_done(*ev[1:])
        elif kind == "radial":
            if ev[1] == "open":
                self.radial.open(ev[2], ev[3], ev[4])
                self.tutorial.mark("radial")
            elif ev[1] == "sel":
                self.radial.select(ev[2])
            else:
                self.radial.close()
        elif kind == "cmd":
            if ev[1] == "show":
                self.show()
            elif ev[1] == "toggle":
                self.engine.cmds.put("toggle")
            elif ev[1] == "overlay":
                self.set_overlay(not self.cfg.get("overlay"))
            elif ev[1] == "quit":
                self.quit()
                return False
        return True

    def tick(self):
        while True:
            try:
                ev = self.events.get_nowait()
            except queue.Empty:
                break
            if not self.handle(ev):
                return
        if self.root.state() != "withdrawn":
            live = self.engine.live
            effective = self.status["enabled"] and not self.status["auto_paused"]
            dz = self.cfg["deadzone"] / 100
            self.pad_view.refresh(live, effective, dz)
            self.update_info()
            self.highlight_rows()
            if self.tutorial.active and effective:
                mag = lambda v: (v[0] ** 2 + v[1] ** 2) ** 0.5  # noqa: E731
                if mag(live["l"]) > dz:
                    self.tutorial.mark("move")
                if mag(live["r"]) > dz:
                    self.tutorial.mark("scroll")
                m = self.active_mapping()
                if any(m.get(b) == "left_click" for b in live["ids"]):
                    self.tutorial.mark("click")
        if self.pad_overlay.visible:
            self.pad_overlay.refresh(self.engine.live, self.status, self.active_mapping(),
                                     self.map_profile or "generic", self.cfg["deadzone"] / 100)
        self.root.after(33, self.tick)

    def update_info(self):
        prof = self.map_profile or "generic"
        mapping = self.active_mapping()

        def describe(b):
            return f"{button_label(prof, b)}  →  {ACTION_LABEL.get(mapping.get(b, 'none'), '?')}"
        hb = self.pad_view.hover_bid()
        ids = self.engine.live["ids"] if hasattr(self, "engine") else frozenset()
        if hb:
            txt = describe(hb) + "\nClick to change it."
        elif not self.status["connected"]:
            txt = "Waiting for a controller…\nPlug one in and it's picked up automatically."
        elif ids:
            txt = "\n".join(describe(b) for b in sorted(ids, key=lambda s: (len(s), s))[:2])
        else:
            txt = "Press a button - or hover over one - to see what it does."
        if self.info_lbl.cget("text") != txt:
            self.info_lbl.config(text=txt, fg=theme.TEXT if (hb or ids) else theme.MUTED)

    def highlight_rows(self):
        ids = set(self.engine.live["ids"]) & set(self.rows)
        if ids == self._lit:
            return
        new = ids - self._lit
        for bid in self._lit - ids:
            row, name, _ = self.rows[bid]
            row.config(bg=theme.PANEL)
            name.config(bg=theme.PANEL)
        for bid in new:
            row, name, _ = self.rows[bid]
            row.config(bg=theme.ACCENT_BG)
            name.config(bg=theme.ACCENT_BG)
        self._lit = ids
        if new and self.current_tab == "Buttons":
            row = self.rows[next(iter(new))][0]
            self.map_inner.update_idletasks()
            total = max(self.map_inner.winfo_height(), 1)
            top, bottom = self.map_canvas.yview()
            y0, y1 = row.winfo_y() / total, (row.winfo_y() + row.winfo_height()) / total
            if y0 < top or y1 > bottom:
                self.map_canvas.yview_moveto(max(0.0, y0 - 0.1))

    def run(self):
        self.root.mainloop()
