"""Entry point."""
import ctypes
import sys

from .tray import Tray
from .ui.app import App
from .win32 import CreateMutexW, FindWindowW, PostMessageW, WM_SHOW_REQUEST, user32


# =====================================================================
#  Entry point
# =====================================================================
_mutex = None


def main():
    global _mutex
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except Exception:
        try:
            user32.SetProcessDPIAware()
        except Exception:
            pass
    _mutex = CreateMutexW(None, False, "Local\\ControllerMouse.SingleInstance")
    if ctypes.get_last_error() == 183:  # already running: bring it to front
        h = FindWindowW(Tray.CLASS, None)
        if h:
            PostMessageW(h, WM_SHOW_REQUEST, 0, 0)
        return
    App(start_hidden="--minimized" in sys.argv).run()


def run():
    import traceback
    from . import APP_NAME, DATA_DIR
    from .win32 import MessageBoxW
    try:
        main()
    except Exception:
        err = traceback.format_exc()
        try:
            DATA_DIR.mkdir(parents=True, exist_ok=True)
            (DATA_DIR / "error.log").write_text(err, encoding="utf-8")
        except OSError:
            pass
        MessageBoxW(None, f"{APP_NAME} hit an error:\n\n{err[-1500:]}", APP_NAME, 0x10)
