"""The engine thread: reads the controller and drives the mouse and keyboard."""
import ctypes
import os
import queue
import threading
import time

from . import TICK
from .actions import KB_REPEAT, KB_ROLES
from .config import find_app_profile, get_mapping
from .diagnostics import counters, log
from .pads import RUMBLE_PATTERNS, controller_link, find_controller
from .system import is_elevated, process_is_elevated
from .win32 import (
    GetCursorPos,
    GetForegroundWindow,
    GetSystemMetrics,
    KEY_ACTIONS,
    MOUSEEVENTF_HWHEEL,
    MOUSEEVENTF_MOVE,
    MOUSEEVENTF_WHEEL,
    MOUSE_ACTIONS,
    POINT,
    WHEEL_DELTA,
    cursor_over_link,
    fullscreen_foreground,
    mouse,
    tap,
    toggle_osk,
    window_process,
)


def stick(x, y, deadzone, curve):
    """Normalize stick (-1..1 in) with radial deadzone and response curve."""
    mag = (x * x + y * y) ** 0.5
    if mag < deadzone or mag == 0:
        return 0.0, 0.0
    scaled = min((mag - deadzone) / (1 - deadzone), 1.0) ** curve
    return x / mag * scaled, y / mag * scaled


# =====================================================================
#  Engine: reads the controller and drives mouse/keyboard (own thread)
# =====================================================================
class Engine(threading.Thread):
    def __init__(self, cfg, events):
        super().__init__(daemon=True)
        self.cfg = cfg
        self.events = events
        self.cmds = queue.Queue()
        self._stop = threading.Event()
        self.pad = None
        self.enabled = True
        self.auto_paused = False
        self._auto_skip = None
        self.active = {}   # button id -> action currently held
        self.repeat = {}   # button id -> next repeat time
        self.prev = frozenset()
        self.rem = [0.0, 0.0]
        self.scroll = [0.0, 0.0]
        self.full_since = None
        self.live = {"ids": frozenset(), "l": (0.0, 0.0), "r": (0.0, 0.0)}
        self._next_scan = 0.0
        self._next_fs = 0.0
        self.radial = None    # {"btn": id, "sel": index or None} while the quick menu is open
        self.pending = []     # [(time, action)] one-shot actions to run slightly later
        self.app_profile = None   # id of the per-app profile in use (None = default)
        self.vel = [0.0, 0.0]     # smoothed cursor velocity
        self.sv = [0.0, 0.0]      # scroll velocity (for momentum)
        self.kb_open = False  # controller keyboard mode
        self.kb_rep = {}      # button -> (next time, role)
        self.kb_dir = None
        self.kb_nav_next = 0.0
        self.kb_click = None
        self.listening = False   # "press a button to change it": next press is reported, not acted on
        self.rq = []             # vibration steps still to play: [(end time, heavy, light)]
        self.motors = (0.0, 0.0)
        self.edge_hit = False
        self.over_link = False
        self.fail_since = None    # when reads started failing (short dropouts are ridden out)
        self.stable = frozenset() # debounced buttons
        self.cand, self.cand_n = None, 0
        self.guarded = set()
        self._glitch_log_t = 0.0
        self.elevated = is_elevated()
        self._fg_pid = None
        self._admin_cache, self._admin_warned = {}, set()      # stick buttons pressed by accident (ignored until released)
        self.link = None         # "usb" / "bluetooth" / None
        self.battery = None       # "wired" / "empty" / "low" / "medium" / "full" / None
        self._next_batt = 0.0

    # ---- vibration ----
    def buzz(self, name, cat=None, force=False):
        c = self.cfg
        if not self.pad or not getattr(self.pad, "can_rumble", False):
            return
        if not force and (not c.get("rumble") or (cat and not c.get("rumble_" + cat, True))):
            return
        if len(self.rq) > 1 and len(RUMBLE_PATTERNS.get(name, ())) == 1:
            return  # a tiny tick never cuts a status pattern short
        k = max(0, min(100, c.get("rumble_strength", 70))) / 100
        t = time.monotonic()
        q = []
        for low, high, dur in RUMBLE_PATTERNS.get(name, ()):
            t += dur
            q.append((t, low * k, high * k))
        self.rq = q
        self._rumble_frame(time.monotonic())

    def _rumble_frame(self, now):
        while self.rq and now >= self.rq[0][0]:
            self.rq.pop(0)
        want = (self.rq[0][1], self.rq[0][2]) if self.rq else (0.0, 0.0)
        if want != self.motors and self.pad:
            self.motors = want
            try:
                self.pad.set_motors(*want)
            except Exception:
                pass

    def _edge_check(self, vx, vy):
        """Soft bump when the cursor is pushed against the edge of the screen."""
        c = self.cfg
        if not (c.get("rumble") and c.get("rumble_edges")):
            return
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        left, top = GetSystemMetrics(76), GetSystemMetrics(77)
        right, bottom = left + GetSystemMetrics(78) - 1, top + GetSystemMetrics(79) - 1
        hit = ((vx < -0.3 and pt.x <= left) or (vx > 0.3 and pt.x >= right)
               or (vy < -0.3 and pt.y <= top) or (vy > 0.3 and pt.y >= bottom))
        if hit and not self.edge_hit:
            self.buzz("bump", "edges")
        self.edge_hit = hit

    def _debounce(self, raw):
        """A button change only counts once it's seen on two reads in a row (about 8 ms).
        Filters single-read glitches and switch bounce, which showed up as stray clicks."""
        if raw == self.cand:
            self.cand_n += 1
        else:
            if self.cand_n == 1 and self.cand is not None and self.cand != self.stable:
                counters["glitches filtered"] += 1   # seen on one read only, then gone
                now = time.monotonic()
                if now >= self._glitch_log_t:
                    self._glitch_log_t = now + 2.0
                    log.info("ignored a one-read button glitch: %s", ", ".join(sorted(self.cand ^ self.stable)))
            self.cand, self.cand_n = raw, 1
        if raw != self.stable and self.cand_n >= 2:
            self.stable = raw
        return self.stable

    def _stick_guard(self, ids, lx, ly, rx, ry):
        """Ignore a stick's click button when it goes down while that stick is pushed to the edge:
        on many pads a hard push presses the stick button by accident."""
        ls, rs = ("LS", "RS") if self.pad.profile == "xinput" else ("11", "12")
        for b, (x, y) in ((ls, (lx, ly)), (rs, (rx, ry))):
            if b in ids and b not in self.prev and b not in self.guarded and (x * x + y * y) ** 0.5 > 0.9:
                self.guarded.add(b)
                counters["accidental stick presses ignored"] += 1
                log.info("ignored %s press while the stick was pushed to the edge", b)
            elif b not in ids:
                self.guarded.discard(b)
        return ids - self.guarded if self.guarded else ids

    # ---- helpers ----
    @property
    def effective(self):
        return self.enabled and not self.auto_paused

    def stop(self):
        self._stop.set()

    def post_status(self):
        p = self.pad
        self.events.put(("status", {
            "connected": p is not None,
            "kind": p.kind if p else "",
            "profile": p.profile if p else None,
            "buttons": list(p.button_ids) if p else [],
            "enabled": self.enabled,
            "auto_paused": self.auto_paused,
            "app_profile": self.app_profile,
            "rumble": bool(p and getattr(p, "can_rumble", False)),
            "link": self.link if p else None,
            "battery": self.battery if p else None,
        }))

    def _check_battery(self, first=False):
        try:
            level = self.pad.battery()
        except Exception:
            level = None
        if level == "wired" and not self.link:
            self.link = "usb"
        if level != self.battery or first:
            was = self.battery
            self.battery = level
            if not first:
                self.post_status()
            if level in ("low", "empty") and was not in ("low", "empty"):
                self.events.put(("alert", "Controller battery " + ("empty" if level == "empty" else "low")
                                 + " - time to charge", "paused"))

    def toast(self, text, tone):
        self.events.put(("toast", text, tone))

    def toggle(self):
        if self.auto_paused:
            self.auto_paused = False
            self._auto_skip = fullscreen_foreground()[1]
            self.enabled = True
        else:
            self.enabled = not self.enabled
        if not self.effective:
            self.close_radial(False)
            self.close_keyboard()
            self.release_all()
        elif self.cfg.get("locate_on_resume"):
            self.events.put(("locate",))
        self.post_status()
        self.toast("Mouse mode on" if self.effective else "Mouse paused",
                   "on" if self.effective else "paused")
        self.buzz("on" if self.effective else "off", "modes")

    # ---- controller keyboard ----
    def toggle_keyboard(self):
        if self.kb_open:
            self.close_keyboard()
            return
        self.close_radial(False)
        self.release_all()
        self.kb_open = True
        self.kb_rep, self.kb_dir = {}, None
        self.events.put(("kb", "open"))
        self.buzz("menu", "nav")

    def close_keyboard(self):
        if not self.kb_open:
            return
        self.kb_open = False
        self.buzz("menu", "nav")
        if self.kb_click is not None:
            mouse(0x0004)
            self.kb_click = None
        self.kb_rep = {}
        self.events.put(("kb", "close"))

    def _keyboard_frame(self, ids, lx, ly, rx, ry, mapping, now):
        roles = dict(KB_ROLES.get(self.pad.profile, {}))
        # only the stick that moves the mouse clicks: the other one moves between keys, and pushing
        # it hard presses its button by accident - that was a source of stray left clicks
        ls, rs = ("LS", "RS") if self.pad.profile == "xinput" else ("11", "12")
        roles.pop(rs if self.cfg["swap_sticks"] else ls, None)
        for b in ids - self.prev:
            role = "close" if mapping.get(b) == "keyboard" else roles.get(b)
            if role == "close":
                self.close_keyboard()
                return
            if role == "click":
                mouse(0x0002)
                self.kb_click = b
                self.buzz("click", "clicks")
            elif role:
                # the type button reports down/up so a long press can open the accent picker
                self.events.put(("kb", "press_down" if role == "press" else role))
                self.buzz("click" if role == "press" else "tick", "nav")
                if role in KB_REPEAT:
                    self.kb_rep[b] = (now + 0.40, role)
        for b in self.prev - ids:
            self.kb_rep.pop(b, None)
            if b == self.kb_click:
                mouse(0x0004)
                self.kb_click = None
            elif mapping.get(b) != "keyboard" and roles.get(b) == "press":
                self.events.put(("kb", "press_up"))
        for b, (t, role) in list(self.kb_rep.items()):
            if now >= t:
                self.events.put(("kb", "press_repeat" if role == "press" else role))
                self.kb_rep[b] = (now + (0.05 if role == "backspace" else 0.08), role)

        # navigation: d-pad or left stick
        d = None
        for name, vec in (("Up", (0, -1)), ("Down", (0, 1)), ("Left", (-1, 0)), ("Right", (1, 0))):
            if name in ids:
                d = vec
        if d is None and (lx * lx + ly * ly) ** 0.5 > 0.55:
            d = ((1 if lx > 0 else -1), 0) if abs(lx) > abs(ly) else (0, (-1 if ly > 0 else 1))
        if d != self.kb_dir:
            self.kb_dir = d
            if d:
                self.events.put(("kb", "move", d[0], d[1]))
                self.kb_nav_next = now + 0.32
                self.buzz("tick", "nav")
        elif d and now >= self.kb_nav_next:
            self.events.put(("kb", "move", d[0], d[1]))
            self.kb_nav_next = now + 0.085
            self.buzz("tick", "nav")

        # right stick still drives the mouse
        self._move(rx, ry, 0.0, 0.0, now)

    # ---- quick menu ----
    def open_radial(self, b):
        for other in list(self.active):
            if other != b:
                self.release(other)
        self.radial = {"btn": b, "sel": None}
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        self.events.put(("radial", "open", pt.x, pt.y, list(self.cfg["radial_items"])))
        self.buzz("menu", "nav")

    def update_radial(self, x, y):
        import math
        if (x * x + y * y) ** 0.5 < 0.5:
            return
        angle = math.degrees(math.atan2(x, y)) % 360   # 0 = up, clockwise
        idx = int((angle + 22.5) // 45) % 8
        if idx != self.radial["sel"]:
            self.radial["sel"] = idx
            self.events.put(("radial", "sel", idx))
            self.buzz("tick", "nav")

    def close_radial(self, execute):
        r = self.radial
        if not r:
            return
        self.radial = None
        self.events.put(("radial", "close"))
        if execute and r["sel"] is not None:
            act = self.cfg["radial_items"][r["sel"]]
            # small delay so the menu is gone before e.g. a screenshot is taken
            self.pending.append((time.monotonic() + 0.12, act))
            self.buzz("click", "nav")

    def run_once(self, act):
        if act in MOUSE_ACTIONS:
            down, up = MOUSE_ACTIONS[act]
            mouse(down)
            mouse(up)
        elif act == "double_click":
            for _ in range(2):
                mouse(0x0002)
                mouse(0x0004)
        elif act == "toggle":
            self.toggle()
        elif act == "find_cursor":
            self.events.put(("locate",))
        elif act == "keyboard":
            self.toggle_keyboard()
        elif act == "osk":
            if not toggle_osk():
                self.toast("Couldn't open the on-screen keyboard", "off")
        elif act in KEY_ACTIONS:
            tap(*KEY_ACTIONS[act][0])

    # ---- buttons ----
    def press(self, b, act, now):
        self.active[b] = act
        if act == "precision":
            self.events.put(("precision", True))
        if act == "radial_menu":
            self.open_radial(b)
        elif act == "keyboard":
            self.toggle_keyboard()
        elif act == "find_cursor":
            self.events.put(("locate",))
        elif act in MOUSE_ACTIONS:
            mouse(MOUSE_ACTIONS[act][0])
            self.buzz("click", "clicks")
        elif act == "double_click":
            for _ in range(2):
                mouse(0x0002)
                mouse(0x0004)
            self.buzz("click", "clicks")
        elif act == "osk":
            if not toggle_osk():
                self.toast("Couldn't open the on-screen keyboard", "off")
        elif act in KEY_ACTIONS:
            vks, rep = KEY_ACTIONS[act]
            tap(*vks)
            if rep:
                self.repeat[b] = now + 0.40

    def release(self, b):
        act = self.active.pop(b, None)
        self.repeat.pop(b, None)
        if self.radial and self.radial["btn"] == b:
            self.close_radial(True)
        if act == "precision" and "precision" not in self.active.values():
            self.events.put(("precision", False))
        if act in MOUSE_ACTIONS:
            mouse(MOUSE_ACTIONS[act][1])

    def release_all(self):
        for b in list(self.active):
            self.release(b)
        self.vel = [0.0, 0.0]
        self.sv = [0.0, 0.0]

    # ---- main loop ----
    def _commands(self):
        while True:
            try:
                c = self.cmds.get_nowait()
            except queue.Empty:
                return
            if isinstance(c, tuple) and c[0] == "buzz":
                cat = c[2] if len(c) > 2 else None
                self.buzz(c[1], cat, force=cat is None)
            elif c == "listen":
                self.close_radial(False)
                self.close_keyboard()
                self.release_all()
                self.listening = True
            elif c == "listen_off":
                self.listening = False
            elif c == "toggle":
                self.toggle()
            elif c == "kb_close":
                self.close_keyboard()
            elif c == "kb_toggle":
                if self.kb_open:
                    self.close_keyboard()
                elif self.pad and self.effective:
                    self.toggle_keyboard()

    def _check_app_profile(self):
        h = GetForegroundWindow()
        if not h:
            return
        pid, exe = window_process(h)
        if pid == os.getpid():
            return  # keep the current profile while our own window is in front
        self._check_admin_window(pid, exe)
        if not exe:
            return
        match = None
        for p in self.cfg.get("app_profiles", []):
            if exe in [a.lower() for a in p.get("apps", [])]:
                match = p.get("id")
                break
        if match != self.app_profile:
            self.app_profile = match
            self.post_status()
            p = find_app_profile(self.cfg, match)
            self.toast(f"Profile: {p['name']}" if p else "Profile: Default", "info")
            self.buzz("profile", "modes")

    def _check_admin_window(self, pid, exe):
        """Windows blocks clicks and typing into windows that run as administrator unless we do too."""
        if self.elevated or pid == self._fg_pid:
            return
        self._fg_pid = pid
        if pid not in self._admin_cache:
            self._admin_cache[pid] = process_is_elevated(pid)
        if self._admin_cache[pid] and pid not in self._admin_warned:
            self._admin_warned.add(pid)
            log.info("window runs as administrator, controller input is blocked there: %s", exe or "?")
            self.events.put(("admin_hint", exe or ""))

    def _check_fullscreen(self):
        self._check_app_profile()
        if not self.cfg.get("auto_pause_fullscreen"):
            if self.auto_paused:
                self.auto_paused = False
                self.post_status()
            return
        fs, h = fullscreen_foreground()
        if not fs:
            self._auto_skip = None
            if self.auto_paused:
                self.auto_paused = False
                self.post_status()
                self.toast("Mouse mode on", "on")
        elif h != self._auto_skip and not self.auto_paused and self.enabled:
            self.auto_paused = True
            self.close_radial(False)
            self.close_keyboard()
            self.release_all()
            self.post_status()
            self.toast("Paused for fullscreen app", "paused")

    def _move(self, lx, ly, rx, ry, now):
        c = self.cfg
        dz = c["deadzone"] / 100
        x, y = stick(lx, ly, dz, c["curve"])
        mag = (x * x + y * y) ** 0.5
        held = set(self.active.values())
        speed = c["speed"]
        if "precision" in held:
            speed *= c["precision"] / 100
        if "boost" in held:
            speed *= c["boost"] / 100
        if c["accel"] and mag > 0.85:
            if self.full_since is None:
                self.full_since = now
            speed *= 1 + min((now - self.full_since) / 0.8, 1.0) * 0.75
        else:
            self.full_since = None
        # sticky links & buttons: slow down over clickable things (unless the stick is pushed fully)
        if mag and (c.get("magnet") or (c.get("rumble") and c.get("rumble_edges"))):
            over = cursor_over_link()
        else:
            over = self.over_link if not mag else False
        if over and not self.over_link:
            self.buzz("tick", "edges")
        self.over_link = over
        if c.get("magnet") and 0 < mag < 0.9 and "boost" not in held and over:
            speed *= 0.5
        if mag:
            # ease into motion so the cursor never jerks; stop instantly when the stick is let go
            tx, ty = x * speed, -y * speed
            self.vel[0] += (tx - self.vel[0]) * 0.45
            self.vel[1] += (ty - self.vel[1]) * 0.45
            self.rem[0] += self.vel[0]
            self.rem[1] += self.vel[1]
            dx, dy = int(self.rem[0]), int(self.rem[1])
            self.rem[0] -= dx
            self.rem[1] -= dy
            if dx or dy:
                mouse(MOUSEEVENTF_MOVE, dx, dy)
            self._edge_check(x, -y)
        else:
            self.rem = [0.0, 0.0]
            self.vel = [0.0, 0.0]
            self.edge_hit = False

        sx, sy = stick(rx, ry, dz, 1.6)
        k = c["scroll"] * 0.1 * WHEEL_DELTA / 4
        if c["invert_scroll"]:
            k = -k
        if "precision" in held:
            k *= 0.4
        if sx or sy:
            self.sv[0] += (sy * k - self.sv[0]) * 0.35
            self.sv[1] += (sx * k - self.sv[1]) * 0.35
        elif c.get("momentum"):
            # glide to a stop
            self.sv[0] *= 0.93
            self.sv[1] *= 0.93
            if abs(self.sv[0]) < 0.4:
                self.sv[0] = 0.0
            if abs(self.sv[1]) < 0.4:
                self.sv[1] = 0.0
        else:
            self.sv = [0.0, 0.0]
        self.scroll[0] += self.sv[0]
        self.scroll[1] += self.sv[1]
        if abs(self.scroll[0]) >= 1:
            mouse(MOUSEEVENTF_WHEEL, data=int(self.scroll[0]))
            self.scroll[0] -= int(self.scroll[0])
        if abs(self.scroll[1]) >= 1:
            mouse(MOUSEEVENTF_HWHEEL, data=int(self.scroll[1]))
            self.scroll[1] -= int(self.scroll[1])
        if not self.sv[0] and not self.sv[1]:
            self.scroll = [0.0, 0.0]

    def run(self):
        self.post_status()
        while not self._stop.is_set():
            try:
                self._step()
            except Exception:
                # never let one bad frame kill the controller: log it, let go of everything, carry on
                log.exception("engine error")
                try:
                    self.release_all()
                except Exception:
                    pass
                time.sleep(0.25)
        self.release_all()
        if self.pad:
            try:
                self.pad.set_motors(0, 0)
            except Exception:
                pass

    def _step(self):
        now = time.monotonic()
        self._commands()

        if self.pad is None:
            if now >= self._next_scan:
                self._next_scan = now + 1.0
                self.pad = find_controller()
                if self.pad:
                    self.prev = self.stable = frozenset()
                    self.cand, self.cand_n, self.fail_since = None, 0, None
                    self.link, self.battery = controller_link(), None
                    self._check_battery(first=True)
                    self._next_batt = now + 20.0
                    log.info("controller connected: %s [%s], connection %s, battery %s, vibration %s",
                             self.pad.kind, self.pad.profile, self.link or "unknown", self.battery or "-",
                             "yes" if self.pad.can_rumble else "no")
                    self.post_status()
                    self.toast("Controller connected", "on")
                    self.motors = (-1, -1)   # force the first motor update
                    self.buzz("connect", "modes")
                    if self.effective and self.cfg.get("locate_on_resume"):
                        self.events.put(("locate",))
            time.sleep(0.05)
            return

        r = self.pad.read()
        if r is None:
            # wireless/USB hiccups drop a few reads: hold everything as it is for a moment
            # instead of letting go of buttons (which used to end drags and re-click)
            if self.fail_since is None:
                self.fail_since = now
            if now - self.fail_since < 0.6:
                time.sleep(TICK)
                return
            self.fail_since = None
            log.info("controller disconnected")
            self.close_radial(False)
            self.close_keyboard()
            self.release_all()
            self.pad = None
            self.rq, self.listening = [], False
            self.live = {"ids": frozenset(), "l": (0.0, 0.0), "r": (0.0, 0.0)}
            self.post_status()
            self.toast("Controller disconnected", "off")
            return

        if self.fail_since is not None:
            counters["dropouts ridden out"] += 1
            log.info("connection dropped for %d ms - held buttons kept", (now - self.fail_since) * 1000)
            self.fail_since = None
        raw, lx, ly, rx, ry = r
        ids = self._stick_guard(self._debounce(raw), lx, ly, rx, ry)
        if self.cfg["swap_sticks"]:
            lx, ly, rx, ry = rx, ry, lx, ly
        self.live = {"ids": ids, "l": (lx, ly), "r": (rx, ry), "t": self.pad.trig}
        self._rumble_frame(now)

        if self.listening:
            new = ids - self.prev
            if new:
                self.listening = False
                self.events.put(("captured", sorted(new, key=lambda s: (len(s), s))[0]))
                self.buzz("tick", force=True)
            self.prev = ids
            if self.effective:
                self._move(lx, ly, rx, ry, now)
            time.sleep(TICK)
            return

        if now >= self._next_fs:
            self._next_fs = now + 0.5
            self._check_fullscreen()
        if now >= self._next_batt:
            self._next_batt = now + 20.0
            self._check_battery()

        for t, act in [p for p in self.pending if p[0] <= now]:
            self.pending.remove((t, act))
            self.run_once(act)

        mapping = get_mapping(self.cfg, self.pad.profile, self.app_profile)
        if self.kb_open:
            self._keyboard_frame(ids, lx, ly, rx, ry, mapping, now)
            self.prev = ids
            time.sleep(TICK)
            return
        for b in ids - self.prev:
            act = mapping.get(b, "none")
            if self.radial:
                # while the quick menu is open: click-button confirms, anything else cancels
                self.close_radial(act == "left_click")
            elif act == "toggle":
                self.toggle()
            elif self.effective and act != "none":
                self.press(b, act, now)
        for b in self.prev - ids:
            self.release(b)

        if self.radial:
            self.update_radial(lx, ly)
        elif self.effective:
            for b, t in list(self.repeat.items()):
                if now >= t and b in self.active:
                    tap(*KEY_ACTIONS[self.active[b]][0])
                    self.repeat[b] = now + 0.045
            self._move(lx, ly, rx, ry, now)

        self.prev = ids
        time.sleep(TICK)
