"""Entry point: single instance, admin relaunch, crash reporting."""
import ctypes
import subprocess
import sys
import traceback

from . import APP_NAME, DATA_DIR, SCRIPT, VERSION
from . import diagnostics, system
from .config import load_config
from .diagnostics import log
from .win32 import CloseHandle, CreateMutexW, FindWindowW, MessageBoxW, PostMessageW, WM_SHOW_REQUEST, user32

MUTEX_NAME = "Local\\ControllerMouse.SingleInstance"


def _dpi_aware():
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except Exception:
        try:
            user32.SetProcessDPIAware()
        except Exception:
            pass


def relaunch(cfg):
    """Start a fresh copy of the app (after an update or when switching admin rights)."""
    if cfg.get("admin_mode") and system.task_exists() and system.start_admin_task(show=True):
        return
    subprocess.Popen([str(system.pythonw()), str(SCRIPT)], close_fds=True)


def main():
    diagnostics.setup()
    _dpi_aware()
    cfg = load_config()
    elevated = system.is_elevated()
    from_task = "--from-task" in sys.argv
    start_hidden = "--minimized" in sys.argv

    if from_task:
        # started by the admin-rights task: either a launcher asked for it, or it's the logon trigger
        if system.take_show_request():
            start_hidden = False
        elif not cfg.get("start_with_windows"):
            return
        else:
            start_hidden = True
    elif cfg.get("admin_mode") and not elevated and system.task_exists():
        # hand over to the elevated copy (no UAC prompt thanks to the task)
        if system.start_admin_task(show=not start_hidden):
            log.info("started the admin-rights copy")
            return

    mutex = CreateMutexW(None, False, MUTEX_NAME)
    err = ctypes.get_last_error()
    if err in (183, 5) or not mutex:   # already running (5 = running with admin rights)
        h = FindWindowW("ControllerMouseTray", None)
        if h:
            PostMessageW(h, WM_SHOW_REQUEST, 0, 0)
        return

    log.info("start %s, %s, admin rights: %s%s", VERSION, diagnostics.windows_version(),
             "yes" if elevated else "no", " (from task)" if from_task else "")
    from .ui.app import App
    app = App(start_hidden=start_hidden)
    app.run()
    log.info("quit")
    after = getattr(app, "after_exit", None)
    CloseHandle(mutex)   # let the next copy start
    if after:
        after()


def run():
    try:
        main()
    except Exception:
        err = traceback.format_exc()
        try:
            log.error("crash:\n%s", err)
            DATA_DIR.mkdir(parents=True, exist_ok=True)
            (DATA_DIR / "error.log").write_text(err, encoding="utf-8")
        except OSError:
            pass
        MessageBoxW(None, f"{APP_NAME} hit an error:\n\n{err[-1500:]}\n\nThe details were saved to "
                          f"{DATA_DIR / 'error.log'}", APP_NAME, 0x10)
