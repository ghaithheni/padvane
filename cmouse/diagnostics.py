"""Logging and the "Copy diagnostics" report."""
import collections
import logging
import logging.handlers
import platform
import sys

from . import APP_NAME, DATA_DIR, VERSION

LOG_PATH = DATA_DIR / "controller_mouse.log"
log = logging.getLogger("cmouse")
_recent = collections.deque(maxlen=300)   # last log lines, for the report
counters = collections.Counter()          # glitches filtered, dropouts ridden out, ...


class _Memory(logging.Handler):
    def emit(self, record):
        _recent.append(self.format(record))


def setup(to_file=True):
    """Configure logging once: a small rotating file plus an in-memory copy for the report."""
    if log.handlers:
        return log
    log.setLevel(logging.INFO)
    fmt = logging.Formatter("%(asctime)s %(levelname)-7s %(message)s", "%Y-%m-%d %H:%M:%S")
    mem = _Memory()
    mem.setFormatter(fmt)
    log.addHandler(mem)
    if to_file:
        try:
            DATA_DIR.mkdir(parents=True, exist_ok=True)
            fh = logging.handlers.RotatingFileHandler(LOG_PATH, maxBytes=512 * 1024, backupCount=1,
                                                      encoding="utf-8")
            fh.setFormatter(fmt)
            log.addHandler(fh)
        except OSError:
            pass
    log.propagate = False
    return log


def windows_version():
    try:
        v = sys.getwindowsversion()
        name = "Windows 11" if v.build >= 22000 else f"Windows {platform.release()}"
        return f"{name} (build {v.build})"
    except Exception:
        return platform.platform()


def recent_lines(n=80):
    return list(_recent)[-n:]


def report(status, cfg, extra=None):
    """Plain-text summary to paste into a bug report. No personal data beyond what's listed."""
    st = status or {}
    rows = [
        f"{APP_NAME} {VERSION}",
        f"System: {windows_version()}, Python {platform.python_version()} ({platform.architecture()[0]})",
    ]
    for k, v in (extra or {}).items():
        rows.append(f"{k}: {v}")
    if st.get("connected"):
        rows.append(f"Controller: {st.get('kind')} [{st.get('profile')}], connection: {st.get('link') or 'unknown'}, "
                    f"battery: {st.get('battery') or 'not reported'}, vibration: {'yes' if st.get('rumble') else 'no'}")
        rows.append(f"Mouse mode: {'on' if st.get('enabled') and not st.get('auto_paused') else 'paused'}")
    else:
        rows.append("Controller: not connected")
    if counters:
        rows.append("Input filter: " + ", ".join(f"{k} {v}" for k, v in sorted(counters.items())))
    keys = ("speed", "precision", "boost", "curve", "deadzone", "scroll", "accel", "invert_scroll", "swap_sticks",
            "magnet", "momentum", "rumble", "rumble_strength", "auto_pause_fullscreen", "overlay", "theme",
            "ui_scale", "admin_mode")
    rows.append("Settings: " + ", ".join(f"{k}={cfg.get(k)}" for k in keys if k in cfg))
    rows.append(f"Per-app profiles: {len(cfg.get('app_profiles', []))}")
    rows.append("")
    rows.append("Recent log:")
    rows += recent_lines() or ["(empty)"]
    return "\n".join(rows)
