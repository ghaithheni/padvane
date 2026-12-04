"""
Controller Mouse - use a game controller as a mouse on Windows.

Works with Xbox-compatible (XInput) controllers and generic USB gamepads
(DirectInput). Pure Python standard library, no packages to install.

Run with pythonw (no console):  pythonw controller_mouse.py
Start hidden in the tray:        pythonw controller_mouse.py --minimized
"""
import ctypes
import json
import os
import queue
import sys
import threading
import time
import traceback
import winreg
from ctypes import wintypes
from pathlib import Path

APP_NAME = "Controller Mouse"
APP_ID = "ControllerMouse"
VERSION = "0.9.0-beta"
SCRIPT = Path(__file__).resolve()
BASE_DIR = SCRIPT.parent
CONFIG_PATH = BASE_DIR / "config.json"
DATA_DIR = Path(os.environ.get("LOCALAPPDATA", str(BASE_DIR))) / APP_ID
TICK = 1 / 120

# =====================================================================
#  Actions and default button layouts
# =====================================================================
ACTIONS = [
    ("none", "-  Nothing"),
    ("left_click", "Left click / drag"),
    ("right_click", "Right click"),
    ("middle_click", "Middle click"),
    ("double_click", "Double click"),
    ("precision", "Precision - slow cursor (hold)"),
    ("boost", "Boost - fast cursor (hold)"),
    ("toggle", "Pause / resume mouse mode"),
    ("keyboard", "Controller keyboard (toggle)"),
    ("osk", "Windows on-screen keyboard"),
    ("radial_menu", "Quick menu (hold, point stick)"),
    ("find_cursor", "Find cursor (highlight it)"),
    ("enter", "Enter"),
    ("escape", "Escape"),
    ("backspace", "Backspace"),
    ("space", "Space"),
    ("tab", "Tab"),
    ("up", "Arrow up"),
    ("down", "Arrow down"),
    ("left", "Arrow left"),
    ("right", "Arrow right"),
    ("alt_tab", "Switch window (Alt+Tab)"),
    ("task_view", "Task view (Win+Tab)"),
    ("start_menu", "Start menu"),
    ("show_desktop", "Show desktop (Win+D)"),
    ("close_window", "Close window (Alt+F4)"),
    ("browser_back", "Back (browser)"),
    ("browser_forward", "Forward (browser)"),
    ("new_tab", "New tab (Ctrl+T)"),
    ("close_tab", "Close tab (Ctrl+W)"),
    ("reopen_tab", "Reopen closed tab (Ctrl+Shift+T)"),
    ("next_tab", "Next tab (Ctrl+Tab)"),
    ("prev_tab", "Previous tab (Ctrl+Shift+Tab)"),
    ("refresh", "Refresh (F5)"),
    ("fullscreen", "Fullscreen (F11)"),
    ("f_key", "F key (fullscreen in video players)"),
    ("zoom_in", "Zoom in (Ctrl +)"),
    ("zoom_out", "Zoom out (Ctrl -)"),
    ("copy", "Copy (Ctrl+C)"),
    ("paste", "Paste (Ctrl+V)"),
    ("undo", "Undo (Ctrl+Z)"),
    ("screenshot", "Screenshot (Win+Shift+S)"),
    ("play_pause", "Media play / pause"),
    ("next_track", "Media next track"),
    ("prev_track", "Media previous track"),
    ("vol_up", "Volume up"),
    ("vol_down", "Volume down"),
    ("mute", "Mute"),
]
ACTION_LABEL = dict(ACTIONS)
LABEL_ACTION = {v: k for k, v in ACTIONS}
HOLD_ACTIONS = {"precision", "boost", "radial_menu"}
ONE_SHOT_ACTIONS = [(k, v) for k, v in ACTIONS if k not in HOLD_ACTIONS]

# Segoe Fluent Icons / MDL2 glyphs for the quick menu
ACTION_GLYPH = {
    "keyboard": "", "osk": "", "start_menu": "", "task_view": "", "show_desktop": "",
    "screenshot": "", "close_window": "", "play_pause": "", "mute": "",
    "vol_up": "", "vol_down": "", "next_track": "", "prev_track": "",
    "copy": "", "paste": "", "undo": "", "browser_back": "",
    "browser_forward": "", "enter": "", "escape": "", "find_cursor": "",
    "toggle": "", "alt_tab": "", "zoom_in": "", "zoom_out": "",
    "left_click": "", "right_click": "", "middle_click": "", "double_click": "",
    "backspace": "", "space": "", "tab": "",
    "up": "", "down": "", "left": "", "right": "", "none": "",
    "new_tab": "", "close_tab": "", "reopen_tab": "", "next_tab": "",
    "prev_tab": "", "refresh": "", "fullscreen": "", "f_key": "",
}

# Starting points for per-app profiles (button overrides on top of your normal layout)
PROFILE_TEMPLATES = {
    "Browser": {
        "apps": ["chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "vivaldi.exe"],
        "buttons": {
            "generic": {"7": "prev_tab", "8": "next_tab", "3": "new_tab", "9": "close_tab"},
            "xinput": {"LT": "prev_tab", "RT": "next_tab", "Y": "new_tab", "Back": "close_tab"},
        },
    },
    "Video player": {
        "apps": ["vlc.exe", "mpc-hc64.exe", "mpc-hc.exe", "mpc-be64.exe", "potplayermini64.exe",
                 "wmplayer.exe", "video.ui.exe", "microsoft.media.player.exe"],
        "buttons": {
            "generic": {"3": "play_pause", "Up": "vol_up", "Down": "vol_down", "7": "prev_track",
                        "8": "next_track", "9": "f_key"},
            "xinput": {"Y": "play_pause", "Up": "vol_up", "Down": "vol_down", "LT": "prev_track",
                       "RT": "next_track", "Back": "f_key"},
        },
    },
    "Blank": {"apps": [], "buttons": {"generic": {}, "xinput": {}}},
}
SAME_AS_DEFAULT = "inherit"
RADIAL_SLOTS = ["Top", "Top-right", "Right", "Bottom-right", "Bottom", "Bottom-left", "Left", "Top-left"]
DEFAULT_RADIAL = ["keyboard", "start_menu", "task_view", "show_desktop",
                  "screenshot", "close_window", "play_pause", "mute"]

DEFAULT_MAPPINGS = {
    "xinput": {
        "A": "left_click", "B": "right_click", "X": "keyboard", "Y": "enter",
        "LB": "precision", "RB": "boost", "LT": "browser_back", "RT": "browser_forward",
        "Back": "alt_tab", "Start": "toggle", "LS": "middle_click", "RS": "radial_menu",
        "Up": "up", "Down": "down", "Left": "left", "Right": "right",
    },
    "generic": {
        "2": "left_click", "1": "right_click", "4": "keyboard", "3": "enter",
        "5": "precision", "6": "boost", "7": "browser_back", "8": "browser_forward",
        "9": "alt_tab", "10": "toggle", "11": "middle_click", "12": "find_cursor",
        "13": "radial_menu", "14": "screenshot",
        "Up": "up", "Down": "down", "Left": "left", "Right": "right",
    },
}

XINPUT_LABELS = {
    "A": "A", "B": "B", "X": "X", "Y": "Y", "LB": "LB  (left bumper)", "RB": "RB  (right bumper)",
    "LT": "LT  (left trigger)", "RT": "RT  (right trigger)", "Back": "Back / View",
    "Start": "Start / Menu", "LS": "Left stick press", "RS": "Right stick press",
}
# Typical layout of Switch-style generic pads (the live highlight shows the truth)
GENERIC_HINTS = {
    "1": "B", "2": "A", "3": "Y", "4": "X", "5": "L", "6": "R", "7": "ZL", "8": "ZR",
    "9": "-", "10": "+", "11": "left stick press", "12": "right stick press",
    "13": "Home", "14": "Capture",
}
# What each physical button does while the controller keyboard is open
KB_ROLES = {
    "generic": {"2": "press", "1": "backspace", "3": "space", "5": "shift", "6": "symbols",
                "7": "caret_left", "8": "caret_right", "10": "enter", "4": "close", "9": "close",
                "11": "click", "12": "click"},
    "xinput": {"A": "press", "B": "backspace", "Y": "space", "LB": "shift", "RB": "symbols",
               "LT": "caret_left", "RT": "caret_right", "Start": "enter", "X": "close", "Back": "close",
               "LS": "click", "RS": "click"},
}
KB_REPEAT = {"press", "backspace", "space", "caret_left", "caret_right"}
KB_LEGEND = {
    "generic": [("A", "Type"), ("B", "Delete"), ("Y", "Space"), ("L", "Shift"), ("R", "123"),
                ("ZL ZR", "Move caret"), ("+", "Enter"), ("X", "Close"), ("R-stick", "Mouse")],
    "xinput": [("A", "Type"), ("B", "Delete"), ("Y", "Space"), ("LB", "Shift"), ("RB", "123"),
               ("LT RT", "Move caret"), ("Start", "Enter"), ("X", "Close"), ("R-stick", "Mouse")],
}
DPAD_LABELS = {"Up": "D-pad up", "Down": "D-pad down", "Left": "D-pad left", "Right": "D-pad right"}


def button_label(profile, bid):
    if bid in DPAD_LABELS:
        return DPAD_LABELS[bid]
    if profile == "xinput":
        return XINPUT_LABELS.get(bid, bid)
    hint = GENERIC_HINTS.get(bid)
    return f"Button {bid}  ({hint})" if hint else f"Button {bid}"


def short_label(profile, bid):
    if bid in DPAD_LABELS:
        return "D-" + bid.lower()
    if profile == "xinput":
        return bid
    hint = GENERIC_HINTS.get(bid)
    if not hint:
        return f"Btn {bid}"
    return {"left stick press": "L-stick", "right stick press": "R-stick"}.get(hint, hint)


# =====================================================================
#  Settings
# =====================================================================
DEFAULTS = {
    "speed": 18, "precision": 30, "boost": 220, "curve": 2.0, "deadzone": 18, "scroll": 6,
    "accel": True, "invert_scroll": False, "swap_sticks": False,
    "notifications": True, "rumble": True, "auto_pause_fullscreen": False,
    "start_minimized": False, "tray_hint_shown": False,
    "locate_on_resume": True, "onboarded": False, "geometry": None, "kb_v1": False,
    "radial_items": list(DEFAULT_RADIAL),
    "theme": "dark", "accent": "green", "ui_scale": 1.0,
    "momentum": True, "magnet": True, "crosshair": True,
    "rumble_strength": 70, "rumble_clicks": True, "rumble_nav": True, "rumble_edges": True,
    "rumble_modes": True,
    "overlay": False, "overlay_corner": "br", "overlay_size": "m", "overlay_opacity": 90,
    "overlay_names": True, "overlay_autohide": False,
    "app_profiles": [],
    "profiles": {"xinput": {}, "generic": {}},
}


def default_config():
    return json.loads(json.dumps(DEFAULTS))


def clean_buttons(d):
    """Keep only known controller types and known actions from an imported button layout."""
    out = {"generic": {}, "xinput": {}}
    if isinstance(d, dict):
        for pad, m in d.items():
            if pad in out and isinstance(m, dict):
                out[pad] = {str(b): a for b, a in m.items() if a in ACTION_LABEL}
    return out


def clean_app_profiles(lst):
    import uuid
    out, ids = [], set()
    for p in lst if isinstance(lst, list) else []:
        if not isinstance(p, dict) or not str(p.get("name", "")).strip():
            continue
        pid = str(p.get("id") or uuid.uuid4().hex[:8])
        if pid in ids:
            pid = uuid.uuid4().hex[:8]
        ids.add(pid)
        apps = [str(a).lower() for a in p.get("apps", []) if isinstance(a, str) and a.strip()]
        out.append({"id": pid, "name": str(p["name"]).strip()[:60], "apps": apps,
                    "buttons": clean_buttons(p.get("buttons"))})
    return out


def merge_config(data):
    """Defaults + saved values (unknown keys ignored, broken values repaired)."""
    cfg = default_config()
    if isinstance(data, dict):
        for k, v in data.items():
            if k == "profiles":
                cfg["profiles"] = clean_buttons(v)
            elif k == "app_profiles":
                cfg["app_profiles"] = clean_app_profiles(v)
            elif k in cfg and (cfg[k] is None or v is None or isinstance(v, type(cfg[k]))
                               or (isinstance(cfg[k], float) and isinstance(v, int))):
                cfg[k] = v
    items = cfg.get("radial_items")
    if not isinstance(items, list) or len(items) != 8 or any(i not in ACTION_LABEL for i in items):
        cfg["radial_items"] = list(DEFAULT_RADIAL)
    if not cfg.get("kb_v1"):  # one-time upgrade: the new controller keyboard replaces Windows' OSK
        cfg["radial_items"] = ["keyboard" if i == "osk" else i for i in cfg["radial_items"]]
        cfg["kb_v1"] = True
    return cfg


def load_config():
    try:
        data = json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        data = {}
    return merge_config(data)


def save_config(cfg):
    try:
        CONFIG_PATH.write_text(json.dumps(cfg, indent=2), encoding="utf-8")
    except OSError:
        pass


def find_app_profile(cfg, pid):
    for p in cfg.get("app_profiles", []):
        if p.get("id") == pid:
            return p
    return None


def get_mapping(cfg, profile, app_profile=None):
    """Button layout for a controller type, plus the overrides of an app profile (by id)."""
    m = dict(DEFAULT_MAPPINGS.get(profile, {}))
    m.update(cfg["profiles"].get(profile, {}))
    p = find_app_profile(cfg, app_profile) if app_profile else None
    if p:
        m.update(p.get("buttons", {}).get(profile, {}))
    return m


RUN_KEY = r"Software\Microsoft\Windows\CurrentVersion\Run"


def startup_command():
    pyw = Path(sys.executable).with_name("pythonw.exe")
    exe = pyw if pyw.exists() else Path(sys.executable)
    return f'"{exe}" "{SCRIPT}" --minimized'


def get_startup():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY) as k:
            winreg.QueryValueEx(k, APP_ID)
            return True
    except OSError:
        return False


def set_startup(on):
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY, 0, winreg.KEY_SET_VALUE) as k:
        if on:
            winreg.SetValueEx(k, APP_ID, 0, winreg.REG_SZ, startup_command())
        else:
            try:
                winreg.DeleteValue(k, APP_ID)
            except FileNotFoundError:
                pass


# =====================================================================
#  Win32 bindings
# =====================================================================
user32 = ctypes.WinDLL("user32", use_last_error=True)
kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
shell32 = ctypes.WinDLL("shell32", use_last_error=True)
winmm = ctypes.WinDLL("winmm")

LRESULT = ctypes.c_ssize_t
WPARAM = ctypes.c_size_t
LPARAM = ctypes.c_ssize_t
HWND, UINT, DWORD, HANDLE, BOOL = wintypes.HWND, wintypes.UINT, wintypes.DWORD, wintypes.HANDLE, wintypes.BOOL
LPCWSTR = wintypes.LPCWSTR
c_int = ctypes.c_int


def fn(dll, name, restype, argtypes):
    f = getattr(dll, name)
    f.restype = restype
    f.argtypes = argtypes
    return f


class RECT(ctypes.Structure):
    _fields_ = [("left", wintypes.LONG), ("top", wintypes.LONG),
                ("right", wintypes.LONG), ("bottom", wintypes.LONG)]


class MONITORINFO(ctypes.Structure):
    _fields_ = [("cbSize", DWORD), ("rcMonitor", RECT), ("rcWork", RECT), ("dwFlags", DWORD)]


ULONG_PTR = ctypes.c_size_t


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", wintypes.LONG), ("dy", wintypes.LONG), ("mouseData", DWORD),
                ("dwFlags", DWORD), ("time", DWORD), ("dwExtraInfo", ULONG_PTR)]


class KEYBDINPUT(ctypes.Structure):
    _fields_ = [("wVk", wintypes.WORD), ("wScan", wintypes.WORD), ("dwFlags", DWORD),
                ("time", DWORD), ("dwExtraInfo", ULONG_PTR)]


class HARDWAREINPUT(ctypes.Structure):
    _fields_ = [("uMsg", DWORD), ("wParamL", wintypes.WORD), ("wParamH", wintypes.WORD)]


class _INPUTUNION(ctypes.Union):
    _fields_ = [("mi", MOUSEINPUT), ("ki", KEYBDINPUT), ("hi", HARDWAREINPUT)]


class INPUT(ctypes.Structure):
    _anonymous_ = ("u",)
    _fields_ = [("type", DWORD), ("u", _INPUTUNION)]


SendInput = fn(user32, "SendInput", UINT, [UINT, ctypes.POINTER(INPUT), c_int])
MapVirtualKeyW = fn(user32, "MapVirtualKeyW", UINT, [UINT, UINT])
PostMessageW = fn(user32, "PostMessageW", BOOL, [HWND, UINT, WPARAM, LPARAM])
DefWindowProcW = fn(user32, "DefWindowProcW", LRESULT, [HWND, UINT, WPARAM, LPARAM])
FindWindowW = fn(user32, "FindWindowW", HWND, [LPCWSTR, LPCWSTR])
GetForegroundWindow = fn(user32, "GetForegroundWindow", HWND, [])
GetClassNameW = fn(user32, "GetClassNameW", c_int, [HWND, wintypes.LPWSTR, c_int])
GetWindowThreadProcessId = fn(user32, "GetWindowThreadProcessId", DWORD, [HWND, ctypes.POINTER(DWORD)])
GetWindowRect = fn(user32, "GetWindowRect", BOOL, [HWND, ctypes.POINTER(RECT)])
MonitorFromWindow = fn(user32, "MonitorFromWindow", HANDLE, [HWND, DWORD])
GetMonitorInfoW = fn(user32, "GetMonitorInfoW", BOOL, [HANDLE, ctypes.POINTER(MONITORINFO)])
GetParent = fn(user32, "GetParent", HWND, [HWND])
GetWindowLongW = fn(user32, "GetWindowLongW", ctypes.c_long, [HWND, c_int])
SetWindowLongW = fn(user32, "SetWindowLongW", ctypes.c_long, [HWND, c_int, ctypes.c_long])
SetWindowPos = fn(user32, "SetWindowPos", BOOL, [HWND, HWND, c_int, c_int, c_int, c_int, UINT])
SystemParametersInfoW = fn(user32, "SystemParametersInfoW", BOOL, [UINT, UINT, ctypes.c_void_p, UINT])
MessageBoxW = fn(user32, "MessageBoxW", c_int, [HWND, LPCWSTR, LPCWSTR, UINT])
CreateMutexW = fn(kernel32, "CreateMutexW", HANDLE, [ctypes.c_void_p, BOOL, LPCWSTR])

# ---------------- XInput ----------------
class XINPUT_GAMEPAD(ctypes.Structure):
    _fields_ = [("wButtons", wintypes.WORD), ("bLeftTrigger", ctypes.c_ubyte),
                ("bRightTrigger", ctypes.c_ubyte), ("sThumbLX", ctypes.c_short),
                ("sThumbLY", ctypes.c_short), ("sThumbRX", ctypes.c_short),
                ("sThumbRY", ctypes.c_short)]


class XINPUT_STATE(ctypes.Structure):
    _fields_ = [("dwPacketNumber", DWORD), ("Gamepad", XINPUT_GAMEPAD)]


class XINPUT_VIBRATION(ctypes.Structure):
    _fields_ = [("wLeftMotorSpeed", wintypes.WORD), ("wRightMotorSpeed", wintypes.WORD)]


xinput = None
for _dll in ("xinput1_4", "xinput1_3", "xinput9_1_0"):
    try:
        xinput = ctypes.WinDLL(_dll)
        break
    except OSError:
        pass

# ---------------- WinMM joystick ----------------
class JOYINFOEX(ctypes.Structure):
    _fields_ = [(n, DWORD) for n in (
        "dwSize dwFlags dwXpos dwYpos dwZpos dwRpos dwUpos dwVpos "
        "dwButtons dwButtonNumber dwPOV dwReserved1 dwReserved2").split()]


class JOYCAPSW(ctypes.Structure):
    _fields_ = ([("wMid", wintypes.WORD), ("wPid", wintypes.WORD), ("szPname", wintypes.WCHAR * 32)]
                + [(n, UINT) for n in (
                    "wXmin wXmax wYmin wYmax wZmin wZmax wNumButtons wPeriodMin wPeriodMax "
                    "wRmin wRmax wUmin wUmax wVmin wVmax wCaps wMaxAxes wNumAxes wMaxButtons").split()]
                + [("szRegKey", wintypes.WCHAR * 32), ("szOEMVxD", wintypes.WCHAR * 260)])


# =====================================================================
#  Input output (mouse / keyboard)
# =====================================================================
MOUSEEVENTF_MOVE = 0x0001
MOUSEEVENTF_WHEEL, MOUSEEVENTF_HWHEEL = 0x0800, 0x1000
MOUSE_ACTIONS = {
    "left_click": (0x0002, 0x0004),
    "right_click": (0x0008, 0x0010),
    "middle_click": (0x0020, 0x0040),
}
WHEEL_DELTA = 120
KEYEVENTF_EXTENDEDKEY, KEYEVENTF_KEYUP = 0x0001, 0x0002

VK_BACK, VK_TAB, VK_RETURN, VK_SHIFT, VK_CONTROL, VK_MENU = 0x08, 0x09, 0x0D, 0x10, 0x11, 0x12
VK_ESCAPE, VK_SPACE, VK_LEFT, VK_UP, VK_RIGHT, VK_DOWN = 0x1B, 0x20, 0x25, 0x26, 0x27, 0x28
VK_LWIN, VK_F4, VK_PLUS, VK_MINUS = 0x5B, 0x73, 0xBB, 0xBD
EXTENDED_KEYS = {VK_LEFT, VK_UP, VK_RIGHT, VK_DOWN, VK_LWIN} | set(range(0xA6, 0xB8))

# action -> (keys to press together, repeat while held)
KEY_ACTIONS = {
    "enter": ([VK_RETURN], False),
    "escape": ([VK_ESCAPE], False),
    "backspace": ([VK_BACK], True),
    "space": ([VK_SPACE], False),
    "tab": ([VK_TAB], True),
    "up": ([VK_UP], True),
    "down": ([VK_DOWN], True),
    "left": ([VK_LEFT], True),
    "right": ([VK_RIGHT], True),
    "alt_tab": ([VK_MENU, VK_TAB], False),
    "task_view": ([VK_LWIN, VK_TAB], False),
    "start_menu": ([VK_LWIN], False),
    "show_desktop": ([VK_LWIN, 0x44], False),
    "close_window": ([VK_MENU, VK_F4], False),
    "browser_back": ([0xA6], False),
    "browser_forward": ([0xA7], False),
    "zoom_in": ([VK_CONTROL, VK_PLUS], True),
    "zoom_out": ([VK_CONTROL, VK_MINUS], True),
    "copy": ([VK_CONTROL, 0x43], False),
    "paste": ([VK_CONTROL, 0x56], False),
    "undo": ([VK_CONTROL, 0x5A], True),
    "screenshot": ([VK_LWIN, VK_SHIFT, 0x53], False),
    "new_tab": ([VK_CONTROL, 0x54], False),
    "close_tab": ([VK_CONTROL, 0x57], False),
    "reopen_tab": ([VK_CONTROL, VK_SHIFT, 0x54], False),
    "next_tab": ([VK_CONTROL, VK_TAB], True),
    "prev_tab": ([VK_CONTROL, VK_SHIFT, VK_TAB], True),
    "refresh": ([0x74], False),
    "fullscreen": ([0x7A], False),
    "f_key": ([0x46], False),
    "play_pause": ([0xB3], False),
    "next_track": ([0xB0], False),
    "prev_track": ([0xB1], False),
    "vol_up": ([0xAF], True),
    "vol_down": ([0xAE], True),
    "mute": ([0xAD], False),
}


def mouse(flags, dx=0, dy=0, data=0):
    inp = INPUT(type=0)
    inp.mi = MOUSEINPUT(dx, dy, ctypes.c_uint32(data).value, flags, 0, 0)
    SendInput(1, ctypes.byref(inp), ctypes.sizeof(INPUT))


def key(vk, up=False):
    flags = (KEYEVENTF_KEYUP if up else 0) | (KEYEVENTF_EXTENDEDKEY if vk in EXTENDED_KEYS else 0)
    inp = INPUT(type=1)
    inp.ki = KEYBDINPUT(vk, MapVirtualKeyW(vk, 0), flags, 0, 0)
    SendInput(1, ctypes.byref(inp), ctypes.sizeof(INPUT))


def tap(*vks):
    for vk in vks:
        key(vk)
    for vk in reversed(vks):
        key(vk, up=True)


def type_text(text):
    """Type any characters directly (independent of the Windows keyboard layout)."""
    data = text.encode("utf-16-le")
    for i in range(0, len(data), 2):
        code = int.from_bytes(data[i:i + 2], "little")
        for flags in (0x0004, 0x0004 | KEYEVENTF_KEYUP):  # KEYEVENTF_UNICODE
            inp = INPUT(type=1)
            inp.ki = KEYBDINPUT(0, code, flags, 0, 0)
            SendInput(1, ctypes.byref(inp), ctypes.sizeof(INPUT))


def toggle_osk():
    h = FindWindowW("OSKMainClass", None)
    if h:
        PostMessageW(h, 0x0010, 0, 0)  # WM_CLOSE
        return True
    try:
        os.startfile(os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "osk.exe"))
        return True
    except OSError:
        return False


def fullscreen_foreground():
    """Return (is_fullscreen, hwnd) for the focused window."""
    h = GetForegroundWindow()
    if not h:
        return False, None
    buf = ctypes.create_unicode_buffer(64)
    GetClassNameW(h, buf, 64)
    if buf.value in ("Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"):
        return False, h
    pid = DWORD()
    GetWindowThreadProcessId(h, ctypes.byref(pid))
    if pid.value == os.getpid():
        return False, h
    r = RECT()
    GetWindowRect(h, ctypes.byref(r))
    mi = MONITORINFO(cbSize=ctypes.sizeof(MONITORINFO))
    if not GetMonitorInfoW(MonitorFromWindow(h, 2), ctypes.byref(mi)):
        return False, h
    m = mi.rcMonitor
    return (r.left <= m.left and r.top <= m.top and r.right >= m.right and r.bottom >= m.bottom), h


OpenProcess = fn(kernel32, "OpenProcess", HANDLE, [DWORD, BOOL, DWORD])
CloseHandle = fn(kernel32, "CloseHandle", BOOL, [HANDLE])
QueryFullProcessImageNameW = fn(kernel32, "QueryFullProcessImageNameW", BOOL,
                                [HANDLE, DWORD, wintypes.LPWSTR, ctypes.POINTER(DWORD)])
IsWindowVisible = fn(user32, "IsWindowVisible", BOOL, [HWND])
GetWindowTextW = fn(user32, "GetWindowTextW", c_int, [HWND, wintypes.LPWSTR, c_int])
LoadCursorW = fn(user32, "LoadCursorW", HANDLE, [HANDLE, ctypes.c_void_p])


class CURSORINFO(ctypes.Structure):
    _fields_ = [("cbSize", DWORD), ("flags", DWORD), ("hCursor", HANDLE),
                ("x", wintypes.LONG), ("y", wintypes.LONG)]


GetCursorInfo = fn(user32, "GetCursorInfo", BOOL, [ctypes.POINTER(CURSORINFO)])
_HAND_CURSOR = LoadCursorW(None, ctypes.c_void_p(32649))  # IDC_HAND


def cursor_over_link():
    """True when the system shows the 'hand' cursor (links and buttons in browsers and many apps)."""
    ci = CURSORINFO(cbSize=ctypes.sizeof(CURSORINFO))
    return bool(GetCursorInfo(ctypes.byref(ci)) and ci.hCursor and ci.hCursor == _HAND_CURSOR)


def window_process(hwnd):
    """(pid, exe name in lower case) of a window, or (pid, '')."""
    pid = DWORD()
    GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    h = OpenProcess(0x1000, False, pid.value)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return pid.value, ""
    try:
        buf = ctypes.create_unicode_buffer(1024)
        n = DWORD(1024)
        if QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(n)):
            return pid.value, os.path.basename(buf.value).lower()
        return pid.value, ""
    finally:
        CloseHandle(h)


def running_apps():
    """Visible top-level windows as [(exe, title)], one per program."""
    found = {}
    proto = ctypes.WINFUNCTYPE(BOOL, HWND, LPARAM)

    def cb(h, _):
        if IsWindowVisible(h) and not (GetWindowLongW(h, -20) & 0x80):  # skip tool windows
            t = ctypes.create_unicode_buffer(256)
            GetWindowTextW(h, t, 256)
            if t.value.strip():
                pid, exe = window_process(h)
                if exe and pid != os.getpid() and exe not in found and exe not in (
                        "explorer.exe", "textinputhost.exe", "applicationframehost.exe"):
                    found[exe] = t.value.strip()
        return True
    user32.EnumWindows(proto(cb), 0)
    return sorted(found.items())


def stick(x, y, deadzone, curve):
    """Normalize stick (-1..1 in) with radial deadzone and response curve."""
    mag = (x * x + y * y) ** 0.5
    if mag < deadzone or mag == 0:
        return 0.0, 0.0
    scaled = min((mag - deadzone) / (1 - deadzone), 1.0) ** curve
    return x / mag * scaled, y / mag * scaled


# =====================================================================
#  Controllers
# =====================================================================
class XInputPad:
    profile = "xinput"
    kind = "Xbox-compatible controller"
    FLAGS = [("A", 0x1000), ("B", 0x2000), ("X", 0x4000), ("Y", 0x8000), ("LB", 0x0100),
             ("RB", 0x0200), ("Back", 0x0020), ("Start", 0x0010), ("LS", 0x0040), ("RS", 0x0080),
             ("Up", 0x0001), ("Down", 0x0002), ("Left", 0x0004), ("Right", 0x0008)]
    button_ids = ["A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "LS", "RS",
                  "Up", "Down", "Left", "Right"]

    can_rumble = True

    def __init__(self, idx):
        self.idx = idx
        self.state = XINPUT_STATE()
        self.trig = (0.0, 0.0)
        self._trig_on = set()

    def read(self):
        if xinput.XInputGetState(self.idx, ctypes.byref(self.state)) != 0:
            return None
        g = self.state.Gamepad
        self.trig = (g.bLeftTrigger / 255, g.bRightTrigger / 255)
        ids = {name for name, mask in self.FLAGS if g.wButtons & mask}
        # triggers: press above 60, let go below 30 - a resting trigger near the line can't flicker
        for name, val in (("LT", g.bLeftTrigger), ("RT", g.bRightTrigger)):
            if val > (30 if name in self._trig_on else 60):
                ids.add(name)
                self._trig_on.add(name)
            else:
                self._trig_on.discard(name)
        return (frozenset(ids), g.sThumbLX / 32767, g.sThumbLY / 32767,
                g.sThumbRX / 32767, g.sThumbRY / 32767)

    def battery(self):
        """'wired', 'empty', 'low', 'medium', 'full' or None when the controller doesn't say."""
        f = getattr(xinput, "XInputGetBatteryInformation", None)
        if f is None:
            return None
        info = (ctypes.c_ubyte * 2)()   # BatteryType, BatteryLevel
        if f(self.idx, 0, ctypes.byref(info)) != 0:
            return None
        if info[0] == 1:
            return "wired"
        if info[0] in (2, 3):
            return ("empty", "low", "medium", "full")[min(info[1], 3)]
        return None

    def set_motors(self, low, high):
        """low = heavy (left) motor, high = light (right) motor, both 0..1."""
        vib = XINPUT_VIBRATION(int(max(0.0, min(1.0, low)) * 65535), int(max(0.0, min(1.0, high)) * 65535))
        xinput.XInputSetState(self.idx, ctypes.byref(vib))


class GenericPad:
    profile = "generic"
    can_rumble = False   # Windows offers no vibration for plain DirectInput pads through WinMM
    trig = None

    def __init__(self, idx, caps):
        self.idx = idx
        self.n = max(1, min(caps.wNumButtons or 12, 32))
        self.kind = f"Generic gamepad  ·  {self.n} buttons"
        self.button_ids = [str(i) for i in range(1, self.n + 1)] + ["Up", "Down", "Left", "Right"]
        self.info = JOYINFOEX()
        self.info.dwSize = ctypes.sizeof(JOYINFOEX)
        self.info.dwFlags = 0xFF  # JOY_RETURNALL

    def read(self):
        j = self.info
        if winmm.joyGetPosEx(self.idx, ctypes.byref(j)) != 0:
            return None
        ids = {str(i + 1) for i in range(self.n) if j.dwButtons & (1 << i)}
        pov = j.dwPOV
        if pov != 0xFFFF:  # hundredths of a degree, 0 = up, clockwise
            if pov >= 31500 or pov <= 4500:
                ids.add("Up")
            if 4500 <= pov <= 13500:
                ids.add("Right")
            if 13500 <= pov <= 22500:
                ids.add("Down")
            if 22500 <= pov <= 31500:
                ids.add("Left")
        c = 32767.5
        return (frozenset(ids), (j.dwXpos - c) / c, (c - j.dwYpos) / c,
                (j.dwZpos - c) / c, (c - j.dwRpos) / c)

    def set_motors(self, low, high):
        pass

    def battery(self):
        return None


# vibration patterns: (heavy motor, light motor, seconds) steps, strengths 0..1
RUMBLE_PATTERNS = {
    "tick": [(0.0, 0.45, 0.035)],
    "click": [(0.25, 0.70, 0.045)],
    "menu": [(0.35, 0.55, 0.055)],
    "bump": [(0.75, 0.25, 0.070)],
    "on": [(0.45, 0.45, 0.070), (0, 0, 0.070), (0.90, 0.90, 0.100)],
    "off": [(0.85, 0.60, 0.100), (0.45, 0.30, 0.100), (0.18, 0.10, 0.090)],
    "connect": [(0.40, 0.40, 0.060), (0, 0, 0.060), (0.60, 0.60, 0.060), (0, 0, 0.060), (0.95, 0.95, 0.140)],
    "profile": [(0.20, 0.60, 0.050), (0, 0, 0.070), (0.20, 0.60, 0.050)],
}
RUMBLE_PATTERNS["test"] = (RUMBLE_PATTERNS["click"] + [(0, 0, 0.35)] + RUMBLE_PATTERNS["on"]
                           + [(0, 0, 0.35)] + RUMBLE_PATTERNS["bump"])


def find_controller():
    if xinput:
        s = XINPUT_STATE()
        for i in range(4):
            if xinput.XInputGetState(i, ctypes.byref(s)) == 0:
                return XInputPad(i)
    info = JOYINFOEX()
    info.dwSize = ctypes.sizeof(JOYINFOEX)
    info.dwFlags = 0xFF
    for i in range(16):
        if winmm.joyGetPosEx(i, ctypes.byref(info)) == 0:
            caps = JOYCAPSW()
            winmm.joyGetDevCapsW(i, ctypes.byref(caps), ctypes.sizeof(caps))
            name = caps.szPname.upper()
            if xinput and ("XBOX" in name or "XINPUT" in name or (caps.wMid, caps.wPid) == (0x045E, 0x028E)):
                # an Xbox-mode pad that missed one XInput read: wait for XInput instead of
                # picking it up here with the wrong button numbers
                continue
            return GenericPad(i, caps)
    return None


def controller_link():
    """'bluetooth' or 'usb' for the connected gamepad (looked up through its HID device path), or None."""
    try:
        setupapi = ctypes.WinDLL("setupapi", use_last_error=True)
        hid = ctypes.WinDLL("hid")
        k32 = ctypes.WinDLL("kernel32", use_last_error=True)

        class SP_DEVICE_INTERFACE_DATA(ctypes.Structure):
            _fields_ = [("cbSize", DWORD), ("InterfaceClassGuid", GUID), ("Flags", DWORD),
                        ("Reserved", ctypes.c_void_p)]
        setupapi.SetupDiGetClassDevsW.restype = HANDLE
        setupapi.SetupDiGetClassDevsW.argtypes = [ctypes.c_void_p, LPCWSTR, HWND, DWORD]
        setupapi.SetupDiEnumDeviceInterfaces.argtypes = [HANDLE, ctypes.c_void_p, ctypes.c_void_p, DWORD,
                                                         ctypes.c_void_p]
        setupapi.SetupDiGetDeviceInterfaceDetailW.argtypes = [HANDLE, ctypes.c_void_p, ctypes.c_void_p, DWORD,
                                                              ctypes.POINTER(DWORD), ctypes.c_void_p]
        setupapi.SetupDiDestroyDeviceInfoList.argtypes = [HANDLE]
        k32.CreateFileW.restype = HANDLE
        k32.CreateFileW.argtypes = [LPCWSTR, DWORD, DWORD, ctypes.c_void_p, DWORD, DWORD, HANDLE]
        k32.CloseHandle.argtypes = [HANDLE]
        hid.HidD_GetPreparsedData.argtypes = [HANDLE, ctypes.POINTER(ctypes.c_void_p)]
        hid.HidD_FreePreparsedData.argtypes = [ctypes.c_void_p]
        hid.HidP_GetCaps.argtypes = [ctypes.c_void_p, ctypes.c_void_p]

        guid = GUID()
        hid.HidD_GetHidGuid(ctypes.byref(guid))
        devs = setupapi.SetupDiGetClassDevsW(ctypes.byref(guid), None, None, 0x12)  # PRESENT | INTERFACE
        if not devs or devs == HANDLE(-1).value:
            return None
        found = None
        try:
            i = 0
            data = SP_DEVICE_INTERFACE_DATA(cbSize=ctypes.sizeof(SP_DEVICE_INTERFACE_DATA))
            while setupapi.SetupDiEnumDeviceInterfaces(devs, None, ctypes.byref(guid), i, ctypes.byref(data)):
                i += 1
                size = DWORD()
                setupapi.SetupDiGetDeviceInterfaceDetailW(devs, ctypes.byref(data), None, 0, ctypes.byref(size), None)
                if not size.value:
                    continue
                buf = ctypes.create_string_buffer(size.value + 4)
                ctypes.c_uint32.from_buffer(buf).value = 8 if ctypes.sizeof(ctypes.c_void_p) == 8 else 6
                if not setupapi.SetupDiGetDeviceInterfaceDetailW(devs, ctypes.byref(data), buf, size.value,
                                                                 None, None):
                    continue
                path = ctypes.wstring_at(ctypes.addressof(buf) + 4)
                h = k32.CreateFileW(path, 0, 3, None, 3, 0, None)
                if not h or h == HANDLE(-1).value:
                    continue
                try:
                    pp = ctypes.c_void_p()
                    if not hid.HidD_GetPreparsedData(h, ctypes.byref(pp)):
                        continue
                    caps = (ctypes.c_ushort * 32)()
                    hid.HidP_GetCaps(pp, caps)
                    hid.HidD_FreePreparsedData(pp)
                finally:
                    k32.CloseHandle(h)
                usage, page = caps[0], caps[1]
                if page != 1 or usage not in (4, 5):   # joystick / gamepad only
                    continue
                low = path.lower()
                if "{00001124-" in low or "{00001812-" in low or "bth" in low:
                    return "bluetooth"
                found = "usb"
        finally:
            setupapi.SetupDiDestroyDeviceInfoList(devs)
        return found
    except Exception:
        return None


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
        self.guarded = set()      # stick buttons pressed by accident (ignored until released)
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
        if pid == os.getpid() or not exe:
            return  # keep the current profile while our own window is in front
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
                        self.post_status()
                        self.toast("Controller connected", "on")
                        self.motors = (-1, -1)   # force the first motor update
                        self.buzz("connect", "modes")
                        if self.effective and self.cfg.get("locate_on_resume"):
                            self.events.put(("locate",))
                time.sleep(0.05)
                continue

            r = self.pad.read()
            if r is None:
                # wireless/USB hiccups drop a few reads: hold everything as it is for a moment
                # instead of letting go of buttons (which used to end drags and re-click)
                if self.fail_since is None:
                    self.fail_since = now
                if now - self.fail_since < 0.6:
                    time.sleep(TICK)
                    continue
                self.fail_since = None
                self.close_radial(False)
                self.close_keyboard()
                self.release_all()
                self.pad = None
                self.rq, self.listening = [], False
                self.live = {"ids": frozenset(), "l": (0.0, 0.0), "r": (0.0, 0.0)}
                self.post_status()
                self.toast("Controller disconnected", "off")
                continue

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
                continue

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
                continue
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
        self.release_all()
        if self.pad:
            try:
                self.pad.set_motors(0, 0)
            except Exception:
                pass


# =====================================================================
#  Icons (drawn in code, no image files needed)
# =====================================================================
def _in_pad(u, v):
    def rrect(cx, cy, hw, hh, r):
        qx = max(abs(u - cx) - (hw - r), 0)
        qy = max(abs(v - cy) - (hh - r), 0)
        return qx * qx + qy * qy <= r * r

    def circ(cx, cy, r):
        return (u - cx) ** 2 + (v - cy) ** 2 <= r * r
    return rrect(0.5, 0.47, 0.44, 0.20, 0.18) or circ(0.25, 0.64, 0.19) or circ(0.75, 0.64, 0.19)


def _in_detail(u, v):
    if (abs(u - 0.28) < 0.035 and abs(v - 0.47) < 0.11) or (abs(u - 0.28) < 0.11 and abs(v - 0.47) < 0.035):
        return True
    for cx, cy in ((0.72, 0.38), (0.72, 0.56), (0.63, 0.47), (0.81, 0.47)):
        if (u - cx) ** 2 + (v - cy) ** 2 <= 0.045 ** 2:
            return True
    return False


def _render(size, rgb, ss=4):
    dark = (14, 16, 20)
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            body = det = 0
            for sy in range(ss):
                for sx in range(ss):
                    u = (x + (sx + 0.5) / ss) / size
                    v = (y + (sy + 0.5) / ss) / size
                    if _in_pad(u, v):
                        if _in_detail(u, v):
                            det += 1
                        else:
                            body += 1
            tot = body + det
            if tot:
                a = round(255 * tot / (ss * ss))
                col = [round((rgb[i] * body + dark[i] * det) / tot) for i in range(3)]
                row += bytes((col[2], col[1], col[0], a))
            else:
                row += b"\0\0\0\0"
        rows.append(bytes(row))
    return rows


def write_ico(path, rgb, sizes=(16, 24, 32, 48)):
    images = []
    for s in sizes:
        rows = _render(s, rgb)
        pixels = b"".join(reversed(rows))
        mask_row = ((s + 31) // 32) * 4
        header = (40).to_bytes(4, "little") + s.to_bytes(4, "little") + (s * 2).to_bytes(4, "little")
        header += (1).to_bytes(2, "little") + (32).to_bytes(2, "little") + bytes(4)
        header += (len(pixels) + mask_row * s).to_bytes(4, "little") + bytes(16)
        images.append((s, header + pixels + bytes(mask_row * s)))
    out = bytearray((0).to_bytes(2, "little") + (1).to_bytes(2, "little") + len(images).to_bytes(2, "little"))
    offset = 6 + 16 * len(images)
    for s, data in images:
        out += bytes((s % 256, s % 256, 0, 0)) + (1).to_bytes(2, "little") + (32).to_bytes(2, "little")
        out += len(data).to_bytes(4, "little") + offset.to_bytes(4, "little")
        offset += len(data)
    for _, data in images:
        out += data
    Path(path).write_bytes(bytes(out))


def ensure_icons(accent="#4ade80"):
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    acc = tuple(int(accent[i:i + 2], 16) for i in (1, 3, 5))
    colors = {"on": acc, "paused": (251, 191, 36), "off": (138, 146, 166)}
    paths = {}
    for name, rgb in colors.items():
        tag = "%02x%02x%02x" % rgb
        p = DATA_DIR / f"icon_{name}_{tag}_v1.ico"
        if not p.exists():
            write_ico(p, rgb)
        paths[name] = p
    return paths


# =====================================================================
#  Tray icon (own thread with a Win32 message loop)
# =====================================================================
WNDPROC = ctypes.WINFUNCTYPE(LRESULT, HWND, UINT, WPARAM, LPARAM)


class WNDCLASSEXW(ctypes.Structure):
    _fields_ = [("cbSize", UINT), ("style", UINT), ("lpfnWndProc", WNDPROC),
                ("cbClsExtra", c_int), ("cbWndExtra", c_int), ("hInstance", HANDLE),
                ("hIcon", HANDLE), ("hCursor", HANDLE), ("hbrBackground", HANDLE),
                ("lpszMenuName", LPCWSTR), ("lpszClassName", LPCWSTR), ("hIconSm", HANDLE)]


class GUID(ctypes.Structure):
    _fields_ = [("Data1", DWORD), ("Data2", wintypes.WORD), ("Data3", wintypes.WORD),
                ("Data4", ctypes.c_ubyte * 8)]


class NOTIFYICONDATAW(ctypes.Structure):
    _fields_ = [("cbSize", DWORD), ("hWnd", HWND), ("uID", UINT), ("uFlags", UINT),
                ("uCallbackMessage", UINT), ("hIcon", HANDLE), ("szTip", wintypes.WCHAR * 128),
                ("dwState", DWORD), ("dwStateMask", DWORD), ("szInfo", wintypes.WCHAR * 256),
                ("uVersion", UINT), ("szInfoTitle", wintypes.WCHAR * 64), ("dwInfoFlags", DWORD),
                ("guidItem", GUID), ("hBalloonIcon", HANDLE)]


class POINT(ctypes.Structure):
    _fields_ = [("x", wintypes.LONG), ("y", wintypes.LONG)]


RegisterClassExW = fn(user32, "RegisterClassExW", wintypes.ATOM, [ctypes.POINTER(WNDCLASSEXW)])
CreateWindowExW = fn(user32, "CreateWindowExW", HWND, [DWORD, LPCWSTR, LPCWSTR, DWORD, c_int, c_int,
                                                        c_int, c_int, HWND, HANDLE, HANDLE, ctypes.c_void_p])
DestroyWindow = fn(user32, "DestroyWindow", BOOL, [HWND])
GetMessageW = fn(user32, "GetMessageW", BOOL, [ctypes.POINTER(wintypes.MSG), HWND, UINT, UINT])
TranslateMessage = fn(user32, "TranslateMessage", BOOL, [ctypes.POINTER(wintypes.MSG)])
DispatchMessageW = fn(user32, "DispatchMessageW", LRESULT, [ctypes.POINTER(wintypes.MSG)])
PostQuitMessage = fn(user32, "PostQuitMessage", None, [c_int])
RegisterWindowMessageW = fn(user32, "RegisterWindowMessageW", UINT, [LPCWSTR])
LoadImageW = fn(user32, "LoadImageW", HANDLE, [HANDLE, LPCWSTR, UINT, c_int, c_int, UINT])
GetSystemMetrics = fn(user32, "GetSystemMetrics", c_int, [c_int])
CreatePopupMenu = fn(user32, "CreatePopupMenu", HANDLE, [])
AppendMenuW = fn(user32, "AppendMenuW", BOOL, [HANDLE, UINT, ctypes.c_size_t, LPCWSTR])
SetMenuDefaultItem = fn(user32, "SetMenuDefaultItem", BOOL, [HANDLE, UINT, UINT])
TrackPopupMenu = fn(user32, "TrackPopupMenu", c_int, [HANDLE, UINT, c_int, c_int, c_int, HWND, ctypes.c_void_p])
DestroyMenu = fn(user32, "DestroyMenu", BOOL, [HANDLE])
GetCursorPos = fn(user32, "GetCursorPos", BOOL, [ctypes.POINTER(POINT)])
SetForegroundWindow = fn(user32, "SetForegroundWindow", BOOL, [HWND])
GetModuleHandleW = fn(kernel32, "GetModuleHandleW", HANDLE, [LPCWSTR])
Shell_NotifyIconW = fn(shell32, "Shell_NotifyIconW", BOOL, [DWORD, ctypes.POINTER(NOTIFYICONDATAW)])

WM_TRAY = 0x8001
WM_SHOW_REQUEST = 0x8002
WM_TRAY_UPDATE = 0x8003
WM_TRAY_RELOAD = 0x8004


class Tray(threading.Thread):
    CLASS = "ControllerMouseTray"

    def __init__(self, icon_paths, on_command):
        super().__init__(daemon=True)
        self.icon_paths = icon_paths
        self.on_command = on_command
        self.hwnd = None
        self.state = "off"
        self.tip = APP_NAME
        self.enabled = True
        self.overlay = False
        self.hicons = {}
        self.taskbar_created = RegisterWindowMessageW("TaskbarCreated")
        self._proc = WNDPROC(self._wndproc)

    def run(self):
        hinst = GetModuleHandleW(None)
        wc = WNDCLASSEXW()
        wc.cbSize = ctypes.sizeof(WNDCLASSEXW)
        wc.lpfnWndProc = self._proc
        wc.hInstance = hinst
        wc.lpszClassName = self.CLASS
        RegisterClassExW(ctypes.byref(wc))
        self.hwnd = CreateWindowExW(0, self.CLASS, APP_NAME, 0, 0, 0, 0, 0, None, None, hinst, None)
        self._load_icons()
        self._notify(0)  # NIM_ADD
        msg = wintypes.MSG()
        while GetMessageW(ctypes.byref(msg), None, 0, 0) > 0:
            TranslateMessage(ctypes.byref(msg))
            DispatchMessageW(ctypes.byref(msg))

    def _notify(self, op):
        nid = NOTIFYICONDATAW()
        nid.cbSize = ctypes.sizeof(NOTIFYICONDATAW)
        nid.hWnd = self.hwnd
        nid.uID = 1
        nid.uFlags = 0x1 | 0x2 | 0x4  # NIF_MESSAGE | NIF_ICON | NIF_TIP
        nid.uCallbackMessage = WM_TRAY
        nid.hIcon = self.hicons.get(self.state)
        nid.szTip = self.tip[:127]
        Shell_NotifyIconW(op, ctypes.byref(nid))

    def _load_icons(self):
        size = GetSystemMetrics(49)  # SM_CXSMICON
        for k, p in self.icon_paths.items():
            self.hicons[k] = LoadImageW(None, str(p), 1, size, size, 0x10)

    def reload_icons(self, icon_paths):
        self.icon_paths = icon_paths
        if self.hwnd:
            PostMessageW(self.hwnd, WM_TRAY_RELOAD, 0, 0)

    def set_state(self, state, tip, enabled):
        self.state, self.tip, self.enabled = state, tip, enabled
        if self.hwnd:
            PostMessageW(self.hwnd, WM_TRAY_UPDATE, 0, 0)

    def stop(self):
        if self.hwnd:
            PostMessageW(self.hwnd, 0x0010, 0, 0)  # WM_CLOSE

    def _menu(self):
        m = CreatePopupMenu()
        AppendMenuW(m, 0, 1, f"Open {APP_NAME}")
        AppendMenuW(m, 0x8 if self.enabled else 0, 2, "Mouse mode active")
        AppendMenuW(m, 0x8 if self.overlay else 0, 4, "Controller overlay")
        AppendMenuW(m, 0x800, 0, None)
        AppendMenuW(m, 0, 3, "Quit")
        SetMenuDefaultItem(m, 1, 0)
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        SetForegroundWindow(self.hwnd)
        cmd = TrackPopupMenu(m, 0x100 | 0x80 | 0x2, pt.x, pt.y, 0, self.hwnd, None)
        PostMessageW(self.hwnd, 0, 0, 0)
        DestroyMenu(m)
        action = {1: "show", 2: "toggle", 3: "quit", 4: "overlay"}.get(cmd)
        if action:
            self.on_command(action)

    def _wndproc(self, hwnd, msg, wp, lp):
        if msg == WM_TRAY:
            ev = lp & 0xFFFF
            if ev == 0x0202:  # WM_LBUTTONUP
                self.on_command("show")
            elif ev in (0x0205, 0x007B):  # WM_RBUTTONUP / WM_CONTEXTMENU
                self._menu()
            return 0
        if msg == WM_SHOW_REQUEST:
            self.on_command("show")
            return 0
        if msg == WM_TRAY_UPDATE:
            self._notify(1)  # NIM_MODIFY
            return 0
        if msg == WM_TRAY_RELOAD:
            self._load_icons()
            self._notify(1)
            return 0
        if msg == self.taskbar_created and msg:
            self._notify(0)
            return 0
        if msg == 0x0010:  # WM_CLOSE
            self._notify(2)  # NIM_DELETE
            DestroyWindow(hwnd)
            return 0
        if msg == 0x0002:  # WM_DESTROY
            PostQuitMessage(0)
            return 0
        return DefWindowProcW(hwnd, msg, wp, lp)


# =====================================================================
#  User interface (tkinter)
# =====================================================================
import tkinter as tk  # noqa: E402
from tkinter import ttk  # noqa: E402

# ---------------- themes ----------------
PALETTES = {
    "dark": dict(BG="#0e1014", PANEL="#161920", PANEL2="#1f232c", BORDER="#2a2f3a", TEXT="#e8eaf0",
                 MUTED="#8a92a6", BODY="#1a1e26", DEEP="#12151b", HUB="#0e1014", KB_BG="#13161c",
                 KEY_SPECIAL="#262b35", TOAST_BG="#1b1f27", WARN="#fbbf24", WARN_BG="#352a0c",
                 INFO="#60a5fa", DANGER="#f87171"),
    "light": dict(BG="#eceff4", PANEL="#ffffff", PANEL2="#eef1f6", BORDER="#d3d9e3", TEXT="#161a22",
                  MUTED="#5f6779", BODY="#e4e8ef", DEEP="#f7f8fb", HUB="#ffffff", KB_BG="#f6f7fa",
                  KEY_SPECIAL="#dfe4ec", TOAST_BG="#ffffff", WARN="#b45309", WARN_BG="#fdf0d5",
                  INFO="#2563eb", DANGER="#dc2626"),
}
# accent name -> (colour on dark theme, colour on light theme)
ACCENTS = {
    "green": ("#4ade80", "#16a34a"), "blue": ("#60a5fa", "#2563eb"), "purple": ("#a78bfa", "#7c3aed"),
    "orange": ("#fb923c", "#ea580c"), "pink": ("#f472b6", "#db2777"), "teal": ("#2dd4bf", "#0d9488"),
}
UI_SCALES = [("Normal", 1.0), ("Large", 1.12), ("Extra large", 1.25)]

BG = PANEL = PANEL2 = BORDER = TEXT = MUTED = BODY = DEEP = HUB = KB_BG = KEY_SPECIAL = TOAST_BG = ""
WARN = WARN_BG = INFO = DANGER = ACCENT = ACCENT_BG = ACCENT_HI = ON_ACCENT = ""
TONES = {}
FONT_SCALE = 1.0
ICON_FONT = "Segoe Fluent Icons"


def blend(c1, c2, t):
    a = [int(c1[i:i + 2], 16) for i in (1, 3, 5)]
    b = [int(c2[i:i + 2], 16) for i in (1, 3, 5)]
    return "#" + "".join(f"{round(a[i] + (b[i] - a[i]) * t):02x}" for i in range(3))


def apply_theme(cfg):
    g = globals()
    theme = cfg.get("theme") if cfg.get("theme") in PALETTES else "dark"
    g.update(PALETTES[theme])
    dark = theme == "dark"
    acc = ACCENTS.get(cfg.get("accent"), ACCENTS["green"])[0 if dark else 1]
    g["ACCENT"] = acc
    g["ACCENT_BG"] = blend(g["PANEL"], acc, 0.17 if dark else 0.13)
    g["ACCENT_HI"] = blend(acc, "#ffffff", 0.35) if dark else blend(acc, "#000000", 0.18)
    g["ON_ACCENT"] = "#0e1014" if dark else "#ffffff"
    g["TONES"] = {"on": acc, "paused": g["WARN"], "off": g["MUTED"], "info": g["INFO"]}
    g["FONT_SCALE"] = float(cfg.get("ui_scale") or 1.0)


def F(size):
    return max(6, round(size * FONT_SCALE))


MonitorFromPoint = fn(user32, "MonitorFromPoint", HANDLE, [POINT, DWORD])


def work_area_at(x, y):
    mi = MONITORINFO(cbSize=ctypes.sizeof(MONITORINFO))
    if GetMonitorInfoW(MonitorFromPoint(POINT(x, y), 2), ctypes.byref(mi)):
        return mi.rcWork
    wa = RECT()
    SystemParametersInfoW(0x30, 0, ctypes.byref(wa), 0)
    return wa


def round_rect(canvas, x1, y1, x2, y2, r, **kw):
    r = min(r, (x2 - x1) / 2, (y2 - y1) / 2)
    pts = [x1 + r, y1, x2 - r, y1, x2, y1, x2, y1 + r, x2, y2 - r, x2, y2,
           x2 - r, y2, x1 + r, y2, x1, y2, x1, y2 - r, x1, y1 + r, x1, y1]
    return canvas.create_polygon(pts, smooth=True, **kw)


def short_action(act):
    return ACTION_LABEL.get(act, "?").split(" (")[0].split(" - ")[0]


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
        col = blend(BORDER, ACCENT, t)
        self.create_oval(0, 0, h, h, fill=col, outline=col)
        self.create_oval(w - h, 0, w, h, fill=col, outline=col)
        self.create_rectangle(h / 2, 0, w - h / 2, h, fill=col, outline=col)
        k = h * 0.16
        x = k + (w - h) * t
        self.create_oval(x, k, x + h - 2 * k, h - k, fill=blend(MUTED, ON_ACCENT, t), outline="")


class Segmented(tk.Frame):
    """A row of mutually exclusive choices."""

    def __init__(self, master, app, options, value, command):
        super().__init__(master, bg=PANEL2, padx=3, pady=3)
        self.btns, self.value = {}, value
        for label, val in options:
            b = tk.Label(self, text=label, font=app.f_h, cursor="hand2",
                         padx=int(16 * app.S), pady=int(6 * app.S))
            b.pack(side="left", padx=1)
            b.bind("<Button-1>", lambda e, v=val: command(v))
            b.bind("<Enter>", lambda e, v=val: v != self.value and self.btns[v].config(bg=BORDER))
            b.bind("<Leave>", lambda e, v=val: v != self.value and self.btns[v].config(bg=PANEL2))
            self.btns[val] = b
        self.set(value)

    def set(self, value):
        self.value = value
        for v, b in self.btns.items():
            on = v == value
            b.config(bg=ACCENT if on else PANEL2, fg=ON_ACCENT if on else TEXT)


class ScrollArea(tk.Frame):
    """Vertically scrollable container; put content into .inner."""

    def __init__(self, master, app):
        super().__init__(master, bg=PANEL)
        self.canvas = c = tk.Canvas(self, bg=PANEL, highlightthickness=0)
        sb = ttk.Scrollbar(self, orient="vertical", command=c.yview, style="Vertical.TScrollbar")
        self.inner = tk.Frame(c, bg=PANEL)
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


# ---------------- overlays ----------------
class Overlay:
    """Borderless, never-focused topmost window with a transparent background."""
    KEY = "#010203"

    def __init__(self, root, w, h, click_through=True):
        self.w, self.h = w, h
        self.top = top = tk.Toplevel(root)
        top.overrideredirect(True)
        top.attributes("-topmost", True)
        top.configure(bg=self.KEY)
        top.attributes("-transparentcolor", self.KEY)
        top.attributes("-alpha", 0.0)
        self.canvas = tk.Canvas(top, width=w, height=h, bg=self.KEY, highlightthickness=0)
        self.canvas.pack()
        top.geometry(f"{w}x{h}+-4000+-4000")
        top.update_idletasks()
        self.hwnd = GetParent(top.winfo_id()) or top.winfo_id()
        ex = GetWindowLongW(self.hwnd, -20)
        # WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED (+ WS_EX_TRANSPARENT = click-through)
        SetWindowLongW(self.hwnd, -20, ex | 0x08000000 | 0x80 | 0x80000 | (0x20 if click_through else 0))
        self.a = 0.0
        self.job = None

    def center_on(self, x, y, clamp=True):
        left, top = x - self.w // 2, y - self.h // 2
        if clamp:
            wa = work_area_at(x, y)
            left = max(wa.left, min(left, wa.right - self.w))
            top = max(wa.top, min(top, wa.bottom - self.h))
        SetWindowPos(self.hwnd, ctypes.c_void_p(-1), left, top, 0, 0, 0x1 | 0x10 | 0x40)
        return left, top

    def alpha(self, a):
        self.top.attributes("-alpha", a)

    def hide(self):
        self.alpha(0.0)
        SetWindowPos(self.hwnd, None, -4000, -4000, 0, 0, 0x1 | 0x4 | 0x10)

    def fade(self, target, then=None, up=0.25, down=-0.25, top=0.97):
        if self.job:
            self.top.after_cancel(self.job)
            self.job = None
        step = up if target > self.a else down
        self.a = min(max(self.a + step, 0.0), top)
        self.alpha(self.a)
        if (step > 0 and self.a < target) or (step < 0 and self.a > target):
            self.job = self.top.after(14, lambda: self.fade(target, then, up, down, top))
        elif then:
            then()


class Toast(Overlay):
    def __init__(self, root, scale):
        self.S = scale
        super().__init__(root, int(520 * scale), int(56 * scale))
        self.hold = None

    def show(self, text, color):
        c, S = self.canvas, self.S
        font = ("Segoe UI Semibold", F(10))
        c.delete("all")
        tid = c.create_text(0, 0, text=text, font=font, anchor="w")
        x1, _, x2, _ = c.bbox(tid)
        c.delete(tid)
        tw = min((x2 - x1) + int(64 * S), self.w - 4)
        left = (self.w - tw) / 2
        round_rect(c, left, 2, left + tw, self.h - 2, self.h / 2, fill=BORDER, outline="")
        round_rect(c, left + 1, 3, left + tw - 1, self.h - 3, self.h / 2, fill=TOAST_BG, outline="")
        c.create_oval(left + 20 * S, self.h / 2 - 5 * S, left + 30 * S, self.h / 2 + 5 * S, fill=color, outline="")
        c.create_text(left + 42 * S, self.h / 2, text=text, font=font, fill=TEXT, anchor="w")
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        wa = work_area_at(pt.x, pt.y)
        self.center_on((wa.left + wa.right) // 2, wa.bottom - self.h // 2 - int(30 * S), clamp=False)
        if self.hold:
            self.top.after_cancel(self.hold)
        self.fade(0.97, lambda: self._later(), up=0.18, down=-0.08)

    def _later(self):
        self.hold = self.top.after(1500, lambda: self.fade(0.0, self.hide, up=0.18, down=-0.08))


class RadialMenu(Overlay):
    def __init__(self, root, scale):
        self.S = scale
        size = int(340 * scale)
        super().__init__(root, size, size)
        self.items, self.sel = [], None

    def open(self, x, y, items):
        self.items, self.sel = items, None
        self.draw()
        self.center_on(x, y)
        self.fade(0.97, up=0.33)

    def select(self, idx):
        self.sel = idx
        self.draw()

    def close(self):
        self.fade(0.0, self.hide, up=0.33)

    def draw(self):
        import math
        c, S = self.canvas, self.S
        c.delete("all")
        cx = cy = self.w / 2
        R = self.w / 2 - 4 * S
        r_in = R * 0.42
        lw = max(1, int(2 * S))
        c.create_oval(cx - R, cy - R, cx + R, cy + R, fill=DEEP, outline=BORDER, width=lw)
        for i, act in enumerate(self.items):
            on = i == self.sel
            start = 90 - i * 45 - 22.5 + 1.5
            box = (cx - R + 3 * S, cy - R + 3 * S, cx + R - 3 * S, cy + R - 3 * S)
            c.create_arc(*box, start=start, extent=42, style="pieslice",
                         fill=ACCENT_BG if on else PANEL, outline=ACCENT if on else "", width=lw if on else 1)
            ang = math.radians(i * 45)
            gx, gy = cx + math.sin(ang) * R * 0.71, cy - math.cos(ang) * R * 0.71
            c.create_text(gx, gy, text=ACTION_GLYPH.get(act, "") or "",
                          font=(ICON_FONT, F(18)), fill=ACCENT if on else TEXT)
        c.create_oval(cx - r_in, cy - r_in, cx + r_in, cy + r_in, fill=HUB, outline=BORDER, width=lw)
        if self.sel is None:
            title, hint = "Quick menu", "Point the stick,\nthen let go"
        else:
            title, hint = short_action(self.items[self.sel]), "Let go to run"
        c.create_text(cx, cy - 9 * S, text=title, font=("Segoe UI Semibold", F(11)), fill=TEXT,
                      width=r_in * 1.8, justify="center")
        c.create_text(cx, cy + 16 * S, text=hint, font=("Segoe UI", F(8)), fill=MUTED, justify="center")


class CursorRing(Overlay):
    """A ring that closes in on the mouse cursor so it's easy to spot."""

    def __init__(self, root, scale):
        self.S = scale
        size = int(240 * scale)
        super().__init__(root, size, size)
        self.anim = None

    def play(self):
        if self.anim:
            self.top.after_cancel(self.anim)
        self._frame(0)

    def _frame(self, i, n=24):
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        self.center_on(pt.x, pt.y, clamp=False)
        t = i / n
        ease = 1 - (1 - t) ** 3
        S, c = self.S, self.canvas
        c.delete("all")
        cx = cy = self.w / 2
        r = (self.w / 2 - 8 * S) * (1 - ease) + 18 * S * ease
        c.create_oval(cx - r, cy - r, cx + r, cy + r, outline=ACCENT, width=max(2, int(5 * S)))
        r2 = r * 0.55
        if r2 > 10 * S:
            c.create_oval(cx - r2, cy - r2, cx + r2, cy + r2, outline=ACCENT, width=max(1, int(2 * S)))
        self.alpha(0.95 if t < 0.7 else max(0.0, 0.95 * (1 - (t - 0.7) / 0.3)))
        if i < n:
            self.anim = self.top.after(16, lambda: self._frame(i + 1, n))
        else:
            self.anim = None
            self.hide()


class Crosshair(Overlay):
    """Precision-mode crosshair that follows the cursor."""

    def __init__(self, root, scale):
        self.S = scale
        size = int(96 * scale)
        super().__init__(root, size, size)
        self.on = False
        self.loop = None
        c, S = self.canvas, scale
        m = size / 2
        lw = max(2, int(2 * S))
        for x1, y1, x2, y2 in ((m, 6 * S, m, m - 12 * S), (m, m + 12 * S, m, size - 6 * S),
                               (6 * S, m, m - 12 * S, m), (m + 12 * S, m, size - 6 * S, m)):
            c.create_line(x1, y1, x2, y2, fill=ACCENT, width=lw, capstyle="round")
        r = 20 * S
        c.create_oval(m - r, m - r, m + r, m + r, outline=ACCENT, width=max(1, int(1.5 * S)), dash=(3, 4))

    def show(self):
        if self.on:
            return
        self.on = True
        self._follow()
        self.fade(0.9, up=0.3)

    def hide_now(self):
        self.on = False
        if self.loop:
            self.top.after_cancel(self.loop)
            self.loop = None
        self.fade(0.0, self.hide, down=-0.3)

    def _follow(self):
        if not self.on:
            return
        pt = POINT()
        GetCursorPos(ctypes.byref(pt))
        self.center_on(pt.x, pt.y, clamp=False)
        self.loop = self.top.after(12, self._follow)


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
        round_rect(c, 1, 1, w - 1, h - 1, 18 * S, fill=BORDER, outline="")
        round_rect(c, 2, 2, w - 2, h - 2, 18 * S, fill=KB_BG, outline="")
        mid = self.HEAD / 2 + 2
        c.create_text(self.PAD, mid, text="", font=(ICON_FONT, F(13)), fill=ACCENT, anchor="w")
        c.create_text(self.PAD + 28 * S, mid, text="Keyboard", font=("Segoe UI Semibold", F(11)),
                      fill=TEXT, anchor="w")
        state = {"once": "Shift", "caps": "Caps lock"}.get(self.shift, "")
        if self.layout == "sym":
            state = "Symbols" + (f" · {state}" if state else "")
        if state:
            c.create_text(self.PAD + 112 * S, mid, text=state, font=("Segoe UI Semibold", F(9)),
                          fill=ACCENT, anchor="w")
        cx = w - self.PAD - 10 * S
        c.create_text(cx - 30 * S, mid, text="hold A on a key with a dot for accents   ·   drag here to move",
                      font=("Segoe UI", F(8)), fill=MUTED, anchor="e")
        self.close_box = (cx - 16 * S, self.HEAD / 2 - 14 * S, cx + 16 * S, self.HEAD / 2 + 18 * S)
        c.create_text(cx, mid, text="", font=(ICON_FONT, F(10)), fill=MUTED, tags="close")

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
                    fill, fg = ACCENT_HI, ON_ACCENT
                elif [r, col] == self.sel:
                    fill, fg = ACCENT, ON_ACCENT
                elif active_mod:
                    fill, fg = ACCENT_BG, ACCENT
                else:
                    fill, fg = (KEY_SPECIAL if kind != "char" else PANEL2), TEXT
                round_rect(c, *box, 8 * S, fill=fill, outline="")
                text = lab.upper() if (kind == "char" and self.shift != "off" and lab.isalpha()) else lab
                if kind == "shift" and self.shift == "caps":
                    text = "CAPS"
                icon = len(text) == 1 and ord(text) >= 0xE000
                font = (ICON_FONT, F(12)) if icon else ("Segoe UI Semibold", F(13 if kind == "char" else
                                                                               9 if kind == "combo" else 10))
                if kind == "space":
                    c.create_line(box[0] + kw * 0.3, box[3] - 14 * S, box[2] - kw * 0.3, box[3] - 14 * S,
                                  fill=fg, width=max(1, int(2 * S)))
                else:
                    c.create_text((box[0] + box[2]) / 2, (box[1] + box[3]) / 2, text=text, font=font, fill=fg)
                if kind == "char" and lab.lower() in KB_ACCENTS:   # dot = has accents
                    d = 2.2 * S
                    c.create_oval(box[2] - 9 * S - d, box[1] + 8 * S - d, box[2] - 9 * S + d, box[1] + 8 * S + d,
                                  fill=fg if fg == ON_ACCENT else MUTED, outline="")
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
            round_rect(c, x, ly - 9 * S, x + bw + 12 * S, ly + 9 * S, 6 * S, fill=PANEL2, outline="")
            c.create_text(x + 6 * S + bw / 2, ly, text=btn, font=bfont, fill=ACCENT)
            x += bw + 16 * S
            tid = c.create_text(x, ly, text=what, font=tfont, fill=MUTED, anchor="w")
            x = c.bbox(tid)[2] + 12 * S

    # ---- accent picker ----
    def _accents_for(self, k):
        if k["kind"] != "char":
            return None
        v = k["value"]
        acc = KB_ACCENTS.get(v.lower())
        if not acc:
            return None
        up = self.shift != "off" and v.isalpha()
        return [v.upper() if up else v] + [a.upper() if (up and a != "ß") else a for a in acc]

    def _draw_popup(self):
        c, S, p = self.canvas, self.S, self.popup
        r, col = p["pos"]
        kb = self.keys[r][col]["box"]
        n = len(p["choices"])
        cw, ch, gap, pad = self.U * 0.92, self.KH, 4 * S, 6 * S
        pw, ph = n * cw + (n - 1) * gap + 2 * pad, ch + 2 * pad
        px = max(self.PAD / 2, min((kb[0] + kb[2]) / 2 - pw / 2, self.w - self.PAD / 2 - pw))
        py = max(4 * S, kb[1] - ph - 4 * S)
        round_rect(c, px - 2, py - 2, px + pw + 2, py + ph + 2, 14 * S, fill=ACCENT, outline="")
        round_rect(c, px, py, px + pw, py + ph, 12 * S, fill=KB_BG, outline="")
        p["cells"] = []
        for i, text in enumerate(p["choices"]):
            x1 = px + pad + i * (cw + gap)
            box = (x1, py + pad, x1 + cw, py + pad + ch)
            on = i == p["sel"]
            round_rect(c, *box, 8 * S, fill=ACCENT if on else PANEL2, outline="")
            c.create_text((box[0] + box[2]) / 2, (box[1] + box[3]) / 2, text=text,
                          font=("Segoe UI Semibold", F(14)), fill=ON_ACCENT if on else TEXT)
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
        self.canvas.itemconfig("close", fill=TEXT if over_close else MUTED)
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


class ControllerView(tk.Canvas):
    """Interactive picture of the controller: lights up live, hover to inspect, click to edit."""
    BW, BH = 300, 200

    def __init__(self, master, app, bg=None, interactive=True, font_k=None):
        self.app, self.S = app, app.S
        self.interactive, self.fk = interactive, font_k
        super().__init__(master, width=int(self.BW * self.S), height=int(self.BH * self.S),
                         bg=bg or PANEL, highlightthickness=0)
        self.profile = None
        self.elements = {}
        self.hover = None
        self.lit = set()
        self._tcol = {}

    def p(self, *xy):
        return [v * self.S for v in xy]

    def _f(self, size):
        return max(6, round(size * (self.fk or FONT_SCALE)))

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
            shape = round_rect(self, *self.p(x1, y1, x2, y2), 7 * S, fill=PANEL2, outline=BORDER)
            txt = self.create_text(*self.p((x1 + x2) / 2, (y1 + y2) / 2 - (2 if el in ("L", "R") else 0)),
                                   text=names[el], font=("Segoe UI Semibold", F(7)), fill=MUTED)
            self._add_el(el, emap.get(el), shape, txt)
        self.create_polygon([v * S for pt in body for v in pt], smooth=True, fill=BODY, outline=BORDER,
                            width=max(1, int(2 * S)))
        for el, (cx, cy) in {"LS": (78, 88), "RS": (188, 128)}.items():
            ring = self.create_oval(*self.p(cx - 21, cy - 21, cx + 21, cy + 21), fill=DEEP, outline=BORDER,
                                    width=max(1, int(2 * S)))
            dot = self.create_oval(*self.p(cx - 11, cy - 11, cx + 11, cy + 11), fill=PANEL2, outline=MUTED)
            self._add_el(el, emap.get(el), dot, None, ring=ring, center=(cx, cy))
        dp = {"Up": (106, 108, 118, 122), "Down": (106, 134, 118, 148),
              "Left": (92, 122, 106, 134), "Right": (118, 122, 132, 134)}
        self.create_rectangle(*self.p(106, 122, 118, 134), fill=PANEL2, outline="")
        for el, box in dp.items():
            self._add_el(el, el, self.create_rectangle(*self.p(*box), fill=PANEL2, outline=BORDER), None)
        top_, right_, bottom_, left_ = (222, 70), (240, 88), (222, 106), (204, 88)
        layout = ({"Y": top_, "B": right_, "A": bottom_, "X": left_} if xinput else
                  {"X": top_, "A": right_, "B": bottom_, "Y": left_})
        for el, (cx, cy) in layout.items():
            shape = self.create_oval(*self.p(cx - 9, cy - 9, cx + 9, cy + 9), fill=PANEL2, outline=BORDER)
            txt = self.create_text(*self.p(cx, cy), text=el, font=("Segoe UI Semibold", F(8)), fill=MUTED)
            self._add_el(el, emap.get(el), shape, txt)
        for el, (x1, y1, x2, y2) in {"minus": (120, 60, 140, 72), "plus": (160, 60, 180, 72)}.items():
            if xinput:
                x1, x2 = x1 - 8, x2 + 8
            shape = round_rect(self, *self.p(x1, y1, x2, y2), 6 * S, fill=PANEL2, outline=BORDER)
            txt = self.create_text(*self.p((x1 + x2) / 2, (y1 + y2) / 2), text=names[el],
                                   font=("Segoe UI Semibold", F(6 if xinput else 8)), fill=MUTED)
            self._add_el(el, emap.get(el), shape, txt)
        if not xinput:
            self._add_el("capture", emap.get("capture"),
                         self.create_rectangle(*self.p(123, 84, 135, 96), fill=PANEL2, outline=BORDER), None)
            shape = self.create_oval(*self.p(165, 83, 179, 97), fill=PANEL2, outline=BORDER)
            txt = self.create_text(*self.p(172, 90), text="", font=(ICON_FONT, F(6)), fill=MUTED)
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
        self.itemconfig(shape, activeoutline=ACCENT)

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
            self.itemconfig(e["shape"], fill=ACCENT if on else PANEL2)
            if e["text"]:
                self.itemconfig(e["text"], fill=ON_ACCENT if on else MUTED)
        self.lit = now_lit
        trig = live.get("t")
        if trig:  # analog triggers fill up gradually as they are squeezed
            for el, v in (("ZL", trig[0]), ("ZR", trig[1])):
                if el in self.elements and el not in now_lit:
                    col = blend(PANEL2, ACCENT, min(1.0, v) * 0.8) if v > 0.04 else PANEL2
                    if self._tcol.get(el, PANEL2) != col:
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
                self.itemconfig(e["shape"], fill=(ACCENT_BG if effective else WARN_BG) if tilted else PANEL2,
                                outline=(ACCENT if effective else WARN) if tilted else MUTED)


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
        round_rect(c, left, 3, left + tw, h - 3, (h - 6) / 2, fill=BORDER, outline="")
        round_rect(c, left + 1, 4, left + tw - 1, h - 4, (h - 8) / 2, fill=TOAST_BG, outline="")
        c.create_oval(left + 13 * k, h / 2 - 4 * k, left + 21 * k, h / 2 + 4 * k, fill=color, outline="")
        c.create_text(left + 28 * k, h / 2, text=text, font=self.font, fill=TEXT, anchor="w")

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
                            ACCENT if act != "none" else MUTED)
        if ids and self.caption:
            self.cap_until = now + 1.0
        if self.caption and now < self.cap_until:
            cap = self.caption
        elif not connected:
            cap = ("No controller", MUTED)
        elif not effective:
            cap = ("Mouse paused", WARN)
        else:
            cap = None
        if cap != self.drawn:
            self._draw_caption(cap)

        idle = (self.app.cfg.get("overlay_autohide") and connected and now - self.last_input > 4.0)
        self._animate(0.0 if idle else self.opacity())
        if now >= self.next_top:  # stay above windows that grabbed "topmost" after us
            self.next_top = now + 2.0
            SetWindowPos(self.hwnd, ctypes.c_void_p(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10)


class Tutorial:
    STEPS =["move", "click", "scroll", "keyboard", "radial", "pause"]

    def __init__(self, app, parent):
        self.app, S = app, app.S
        self.f = tk.Frame(parent, bg=PANEL2, padx=int(22 * S), pady=int(18 * S),
                          highlightbackground=ACCENT, highlightthickness=1)
        head = tk.Frame(self.f, bg=PANEL2)
        head.pack(fill="x")
        self.title = tk.Label(head, text="Quick tour", font=("Segoe UI Semibold", F(15)), bg=PANEL2, fg=TEXT)
        self.title.pack(side="left")
        skip = tk.Label(head, text="Skip", font=app.f_h, bg=PANEL2, fg=MUTED, cursor="hand2")
        skip.pack(side="right")
        skip.bind("<Button-1>", lambda e: self.close())
        skip.bind("<Enter>", lambda e: skip.config(fg=TEXT))
        skip.bind("<Leave>", lambda e: skip.config(fg=MUTED))
        self.sub = tk.Label(self.f, font=app.f_body, bg=PANEL2, fg=MUTED)
        self.sub.pack(anchor="w", pady=(2, int(14 * S)))
        self.rows = {}
        for key in self.STEPS:
            r = tk.Frame(self.f, bg=PANEL2)
            r.pack(fill="x", pady=int(4 * S))
            dot = tk.Canvas(r, width=int(26 * S), height=int(26 * S), bg=PANEL2, highlightthickness=0)
            dot.pack(side="left", padx=(0, int(12 * S)))
            txt = tk.Frame(r, bg=PANEL2)
            txt.pack(side="left", fill="x")
            t = tk.Label(txt, font=app.f_h, bg=PANEL2, fg=TEXT, anchor="w")
            t.pack(anchor="w")
            d = tk.Label(txt, font=app.f_small, bg=PANEL2, fg=MUTED, anchor="w")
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
            t.config(text=title, fg=TEXT)
            d.config(text=detail)
            self._dot(key, False)
        self.f.place(relx=0.5, rely=0.5, anchor="center", relwidth=0.9)
        self.f.lift()

    def _dot(self, key, ok):
        c = self.rows[key][0]
        c.delete("all")
        s = int(c["width"])
        if ok:
            c.create_oval(2, 2, s - 2, s - 2, fill=ACCENT, outline=ACCENT)
            c.create_text(s / 2, s / 2, text="", font=(ICON_FONT, F(9)), fill=ON_ACCENT)
        else:
            c.create_oval(2, 2, s - 2, s - 2, outline=BORDER, width=2)
            c.create_text(s / 2, s / 2, text=str(self.STEPS.index(key) + 1), font=self.app.f_small, fill=MUTED)

    def mark(self, key):
        if not self.active or key in self.done:
            return
        self.done.add(key)
        self._dot(key, True)
        self.rows[key][1].config(fg=ACCENT)
        if len(self.done) == len(self.STEPS):
            self.title.config(text="You're all set!")
            self.sub.config(text="Everything can be changed here any time. Enjoy your new mouse.")
            self.finish.pack(anchor="e", pady=(int(14 * self.app.S), 0))

    def close(self):
        self.active = False
        self.f.place_forget()
        self.app.cfg["onboarded"] = True
        self.app.schedule_save()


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

        root = self.root = tk.Tk()
        root.withdraw()
        root.title(f"{APP_NAME} (Beta)")
        global ICON_FONT
        import tkinter.font as tkfont
        if ICON_FONT not in tkfont.families(root):
            ICON_FONT = "Segoe MDL2 Assets"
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
                root.after(400, lambda: self.toast.show(f"{APP_NAME} is running in the tray", TONES["info"]))
        else:
            self.show()
            if not self.cfg.get("onboarded"):
                root.after(600, self.tutorial.start)
        root.after(30, self.tick)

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
        self.root.configure(bg=BG)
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
        st.configure("TCombobox", fieldbackground=PANEL2, background=PANEL2, foreground=TEXT,
                     arrowcolor=TEXT, bordercolor=BORDER, lightcolor=PANEL2, darkcolor=PANEL2,
                     selectbackground=PANEL2, selectforeground=TEXT, padding=(8, 4))
        st.map("TCombobox", fieldbackground=[("readonly", PANEL2)], foreground=[("readonly", TEXT)],
               selectbackground=[("readonly", PANEL2)], selectforeground=[("readonly", TEXT)],
               bordercolor=[("focus", ACCENT), ("hover", MUTED)], arrowcolor=[("hover", ACCENT)])
        st.configure("Vertical.TScrollbar", troughcolor=PANEL, background=BORDER, bordercolor=PANEL,
                     arrowcolor=MUTED, lightcolor=BORDER, darkcolor=BORDER, gripcount=0)
        st.map("Vertical.TScrollbar", background=[("active", MUTED)])
        for k, v in (("background", PANEL2), ("foreground", TEXT), ("selectBackground", ACCENT_BG),
                     ("selectForeground", ACCENT), ("borderWidth", 0)):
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
            bg, hover, fg = ACCENT, ACCENT_HI, ON_ACCENT
        else:
            bg, hover, fg = PANEL2, BORDER, (DANGER if danger else TEXT)
        b = tk.Button(parent, text=text, command=command, font=self.f_h, relief="flat", bd=0,
                      cursor="hand2", padx=int(16 * self.S), pady=int(6 * self.S),
                      bg=bg, fg=fg, activebackground=hover, activeforeground=fg)
        b.bind("<Enter>", lambda e: b.config(bg=hover))
        b.bind("<Leave>", lambda e: b.config(bg=bg))
        return b

    def _section(self, parent, text, top=0):
        tk.Label(parent, text=text.upper(), font=self.f_section, bg=PANEL, fg=MUTED).pack(
            anchor="w", pady=(int(top * self.S), int(8 * self.S)))

    def _entry(self, parent, text=""):
        e = tk.Entry(parent, font=self.f_body, bg=PANEL2, fg=TEXT, insertbackground=TEXT, relief="flat",
                     highlightthickness=1, highlightbackground=BORDER, highlightcolor=ACCENT)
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
        hdr = tk.Frame(self.root, bg=BG)
        hdr.pack(fill="x", padx=P, pady=(P, 0))
        S = self.S
        left = tk.Frame(hdr, bg=BG)
        left.pack(side="left")
        title = tk.Frame(left, bg=BG)
        title.pack(anchor="w")
        tk.Label(title, text=APP_NAME, font=self.f_title, bg=BG, fg=TEXT).pack(side="left")
        tk.Label(title, text="BETA", font=("Segoe UI Semibold", F(7)), bg=ACCENT_BG, fg=ACCENT,
                 padx=int(6 * S), pady=int(1 * S)).pack(side="left", padx=(int(10 * S), 0), pady=(int(6 * S), 0))
        self.sub = tk.Label(left, text="Looking for a controller…", font=self.f_body, bg=BG, fg=MUTED)
        self.sub.pack(anchor="w")
        self.toggle_btn = self._button(hdr, "Pause", lambda: self.engine.cmds.put("toggle"))
        self.toggle_btn.pack(side="right")
        self.pill = tk.Label(hdr, text="●  No controller", font=self.f_h, bg=PANEL2, fg=MUTED,
                             padx=int(14 * S), pady=int(6 * S))
        self.pill.pack(side="right", padx=(0, int(10 * S)))
        # connection + battery chip (only shown when the controller tells us)
        self.chip = tk.Frame(hdr, bg=PANEL2, padx=int(10 * S), pady=int(6 * S))
        self.chip_link_i = tk.Label(self.chip, font=(ICON_FONT, F(10)), bg=PANEL2, fg=MUTED)
        self.chip_link = tk.Label(self.chip, font=self.f_h, bg=PANEL2, fg=TEXT)
        self.chip_batt_i = tk.Label(self.chip, font=(ICON_FONT, F(11)), bg=PANEL2, fg=MUTED)
        self.chip_batt = tk.Label(self.chip, font=self.f_h, bg=PANEL2, fg=TEXT)
        self.chip_shown = False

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
            col = DANGER if batt == "empty" else WARN if batt == "low" else TEXT
            self.chip_batt_i.config(text=glyph, fg=col if batt in ("low", "empty") else MUTED)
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
        body = tk.Frame(self.root, bg=BG)
        body.pack(fill="both", expand=True, padx=P, pady=P)

        left = tk.Frame(body, bg=PANEL, padx=P, pady=P)
        left.pack(side="left", fill="y")
        self._section(left, "Your controller")
        self.pad_view = ControllerView(left, self)
        self.pad_view.pack()
        self.info_lbl = tk.Label(left, text="", font=self.f_small, bg=PANEL, fg=MUTED,
                                 wraplength=int(290 * S), justify="left", height=2, anchor="nw")
        self.info_lbl.pack(anchor="w", fill="x", pady=(int(6 * S), int(12 * S)))
        self._section(left, "Quick reference")
        self.tips = tk.Frame(left, bg=PANEL)
        self.tips.pack(fill="x", anchor="w")
        tk.Label(left, text="Closing this window keeps the mouse running in the\n"
                            "system tray. Right-click the tray icon to quit.",
                 font=self.f_small, bg=PANEL, fg=MUTED, justify="left").pack(side="bottom", anchor="w")

        right = tk.Frame(body, bg=PANEL)
        right.pack(side="left", fill="both", expand=True, padx=(P, 0))
        bar = tk.Frame(right, bg=PANEL)
        bar.pack(fill="x", padx=P, pady=(int(10 * S), 0))
        self.tab_frames, self.tab_btns = {}, {}
        container = tk.Frame(right, bg=PANEL)
        container.pack(fill="both", expand=True, padx=P, pady=P)
        for name in self.TABS:
            b = tk.Label(bar, text=name, font=self.f_h, bg=PANEL, fg=MUTED, cursor="hand2",
                         padx=int(11 * S), pady=int(6 * S))
            b.pack(side="left")
            b.bind("<Button-1>", lambda e, n=name: self.show_tab(n))
            b.bind("<Enter>", lambda e, n=name: n != self.current_tab and self.tab_btns[n].config(fg=TEXT))
            b.bind("<Leave>", lambda e, n=name: n != self.current_tab and self.tab_btns[n].config(fg=MUTED))
            self.tab_btns[name] = b
            self.tab_frames[name] = tk.Frame(container, bg=PANEL)
        tk.Frame(right, bg=BORDER, height=1).place(in_=bar, relx=0, rely=1.0, relwidth=1.0)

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
            self.tab_btns[n].config(fg=MUTED, bg=PANEL)
        self.tab_frames[name].pack(fill="both", expand=True)
        self.tab_btns[name].config(fg=ACCENT, bg=PANEL2)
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
        row = tk.Frame(parent, bg=PANEL)
        row.pack(fill="x", pady=(0, int(10 * S)), padx=(0, int(10 * S)))
        top = tk.Frame(row, bg=PANEL)
        top.pack(fill="x")
        tk.Label(top, text=label, font=self.f_h, bg=PANEL, fg=TEXT).pack(side="left")
        val = tk.Label(top, font=self.f_h, bg=PANEL, fg=ACCENT)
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
                      command=changed, showvalue=0, bg=ACCENT, troughcolor=PANEL2, activebackground=ACCENT_HI,
                      highlightthickness=0, bd=0, sliderrelief="flat", sliderlength=int(18 * S),
                      width=int(8 * S), cursor="hand2")
        sc.pack(fill="x", pady=(int(4 * S), int(2 * S)))
        if hint:
            tk.Label(row, text=hint, font=self.f_small, bg=PANEL, fg=MUTED).pack(anchor="w")
        val.config(text=fmt(self.cfg[key]))
        self.sliders[key] = (var, val, fmt)

    def _switch_row(self, parent, key, title, desc, on_change=None, value=None):
        S = self.S
        row = tk.Frame(parent, bg=PANEL)
        row.pack(fill="x", pady=int(5 * S), padx=(0, int(10 * S)))

        def changed(v):
            if on_change:
                try:
                    on_change(v)
                except OSError as e:
                    self.toast.show(f"Couldn't change that setting: {e}", WARN)
                    sw.set(not v)
                    return
            if key in self.cfg:
                self.cfg[key] = v
                self.schedule_save()
            if key == "swap_sticks":
                self.refresh_tips()
        sw = Switch(row, self.cfg.get(key) if value is None else value, changed, PANEL, S)
        sw.pack(side="right", padx=(int(12 * S), 0))
        txt = tk.Frame(row, bg=PANEL)
        txt.pack(side="left", fill="x", expand=True)
        widgets = [row, txt, tk.Label(txt, text=title, font=self.f_h, bg=PANEL, fg=TEXT, cursor="hand2")]
        widgets[-1].pack(anchor="w")
        if desc:
            widgets.append(tk.Label(txt, text=desc, font=self.f_small, bg=PANEL, fg=MUTED, justify="left",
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
        top = tk.Frame(f, bg=PANEL)
        top.pack(fill="x", pady=(0, int(6 * S)))
        tk.Label(top, text="Profile", font=self.f_h, bg=PANEL, fg=MUTED).pack(side="left", padx=(0, int(8 * S)))
        self.edit_var = tk.StringVar()
        self.edit_box = ttk.Combobox(top, textvariable=self.edit_var, state="readonly", width=17,
                                     font=self.f_body, postcommand=lambda: self.edit_box.config(
                                         values=self._profile_names()))
        self.edit_box.pack(side="left")
        self.edit_box.bind("<<ComboboxSelected>>", self._edit_profile_chosen)
        self._button(top, "Reset", self.reset_mapping).pack(side="right")
        self.listen_btn = self._button(top, "Press to change", self.toggle_listen, primary=True)
        self.listen_btn.pack(side="right", padx=(0, int(8 * S)))
        self.map_hint = tk.Label(f, font=self.f_small, bg=PANEL, fg=MUTED, anchor="w", justify="left",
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
        row = tk.Frame(self.map_inner, bg=PANEL, padx=int(8 * S), pady=int(4 * S))
        row.pack(fill="x", padx=(0, int(8 * S)))
        g = None
        if glyph is not None:
            g = tk.Label(row, text=glyph, font=(ICON_FONT, F(11)), bg=PANEL, fg=ACCENT, width=2)
            g.pack(side="left", padx=(0, int(6 * S)))
        name = tk.Label(row, text=label, font=self.f_h, bg=PANEL, fg=TEXT,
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
            self.map_hint.config(text=self._hint_text, fg=MUTED, bg=PANEL)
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
                    name.config(fg=ACCENT)
            else:
                def pick(label, b=bid):
                    self.cfg["profiles"].setdefault(pad_profile, {})[b] = LABEL_ACTION[label]
                    self.refresh_tips()
                row, name, cb, _ = self._map_row(button_label(pad_profile, bid), base.get(bid, "none"),
                                                 all_labels, pick)
            self.rows[bid] = (row, name, cb)

        hdr = tk.Frame(self.map_inner, bg=PANEL, padx=int(8 * S))
        hdr.pack(fill="x", pady=(int(20 * S), int(4 * S)))
        tk.Label(hdr, text="QUICK MENU", font=self.f_section, bg=PANEL, fg=MUTED).pack(anchor="w")
        tk.Label(hdr, text="Shared by all profiles. Hold the quick-menu button, point the stick at a slot, let go.",
                 font=self.f_small, bg=PANEL, fg=MUTED).pack(anchor="w")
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
            self.toast.show("Connect your controller first", TONES["off"])
            return
        self.listening = True
        self.engine.cmds.put("listen")
        self.listen_btn.config(text="Cancel")
        self.map_hint.config(text="●  Listening…  press the button you want to change on your controller.",
                             fg=ACCENT, bg=ACCENT_BG)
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
            self.map_hint.config(text=self._hint_text, fg=MUTED, bg=PANEL)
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
            w.config(bg=ACCENT_BG)
        name.config(fg=ACCENT)

        def unflash():
            if bid not in self._lit:
                for w in (row, name):
                    w.config(bg=PANEL)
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
        self.toast.show(msg, TONES["info"])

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
            r = tk.Frame(self.tips, bg=PANEL)
            r.pack(fill="x", pady=1)
            tk.Label(r, text=k, font=self.f_h, bg=PANEL, fg=ACCENT, width=12, anchor="w").pack(side="left")
            tk.Label(r, text=v, font=self.f_small, bg=PANEL, fg=TEXT, anchor="w").pack(side="left")

    # ---- Profiles tab
    def _build_profiles(self, f):
        S = self.S
        tk.Label(f, text="Give apps their own button layout. It switches automatically when the app is in front.",
                 font=self.f_body, bg=PANEL, fg=TEXT, wraplength=int(520 * S), justify="left").pack(
            anchor="w", pady=(0, int(12 * S)))
        cols = tk.Frame(f, bg=PANEL)
        cols.pack(fill="both", expand=True)
        self.prof_list = tk.Frame(cols, bg=PANEL, width=int(190 * S))
        self.prof_list.pack(side="left", fill="y")
        self.prof_list.pack_propagate(False)
        tk.Frame(cols, bg=BORDER, width=1).pack(side="left", fill="y", padx=int(14 * S))
        self.prof_detail = tk.Frame(cols, bg=PANEL)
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
            bg = PANEL2 if on else PANEL
            row = tk.Frame(self.prof_list, bg=bg, cursor="hand2")
            row.pack(fill="x", pady=1)
            tk.Frame(row, bg=ACCENT if on else bg, width=3).pack(side="left", fill="y")
            txt = tk.Frame(row, bg=bg, padx=int(10 * S), pady=int(6 * S))
            txt.pack(side="left", fill="x", expand=True)
            line = tk.Frame(txt, bg=bg)
            line.pack(anchor="w")
            tk.Label(line, text=name, font=self.f_h, bg=bg, fg=TEXT).pack(side="left")
            if pid == active and self.status["connected"]:
                tk.Label(line, text="  ● in use", font=self.f_small, bg=bg, fg=ACCENT).pack(side="left")
            tk.Label(txt, text=sub, font=self.f_small, bg=bg, fg=MUTED).pack(anchor="w")
            for w in (row, txt, line, *line.winfo_children(), *txt.winfo_children()):
                w.bind("<Button-1>", lambda e, p=pid: self._select_profile(p))
        tk.Label(self.prof_list, text="NEW PROFILE", font=self.f_section, bg=PANEL, fg=MUTED).pack(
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
        self.toast.show(f"Created \"{name}\"", TONES["info"])

    def _profile_details(self):
        S = self.S
        d = self.prof_detail
        for w in d.winfo_children():
            w.destroy()
        p = find_app_profile(self.cfg, self.sel_profile)
        if not p:
            tk.Label(d, text="Default", font=("Segoe UI Semibold", F(14)), bg=PANEL, fg=TEXT).pack(anchor="w")
            tk.Label(d, text="Your normal layout. It's used in every app that doesn't have its own profile.",
                     font=self.f_body, bg=PANEL, fg=MUTED, wraplength=int(400 * S), justify="left").pack(
                anchor="w", pady=(4, int(14 * S)))
            self._button(d, "Edit Default buttons", lambda: self._edit_buttons_of(None), primary=True).pack(
                anchor="w")
            self._link(d, "Export the Default layout to a file…", lambda: self.export_profile(None)).pack(
                anchor="w", pady=(int(10 * S), 0))
            tk.Label(d, text="Tip: start from the Browser or Video player template on the left - they come with\n"
                             "sensible buttons for tabs and playback.", font=self.f_small, bg=PANEL, fg=MUTED,
                     justify="left").pack(anchor="w", pady=(int(18 * S), 0))
            return

        head = tk.Frame(d, bg=PANEL)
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
        chips = tk.Frame(d, bg=PANEL)
        chips.pack(fill="x")
        if not p["apps"]:
            tk.Label(chips, text="No apps yet - add one below.", font=self.f_small, bg=PANEL, fg=MUTED).pack(
                anchor="w")
        for exe in p["apps"]:
            chip = tk.Frame(chips, bg=PANEL2, padx=int(10 * S), pady=int(3 * S))
            chip.pack(anchor="w", pady=2)
            tk.Label(chip, text=exe, font=self.f_body, bg=PANEL2, fg=TEXT).pack(side="left")
            x = tk.Label(chip, text="", font=(ICON_FONT, F(8)), bg=PANEL2, fg=MUTED, cursor="hand2")
            x.pack(side="left", padx=(int(10 * S), 0))
            x.bind("<Button-1>", lambda e, a=exe: self._remove_app(p, a))
            x.bind("<Enter>", lambda e, w=x: w.config(fg=DANGER))
            x.bind("<Leave>", lambda e, w=x: w.config(fg=MUTED))

        add = tk.Frame(d, bg=PANEL)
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
        manual = tk.Frame(d, bg=PANEL)
        manual.pack(fill="x", pady=(int(6 * S), 0))
        entry = self._entry(manual, "")
        entry.pack(side="left", fill="x", expand=True, ipady=int(3 * S))
        hint = "or type a program, e.g. spotify.exe"
        entry.insert(0, hint)
        entry.config(fg=MUTED)
        entry.bind("<FocusIn>", lambda e: entry.get() == hint and (entry.delete(0, "end"), entry.config(fg=TEXT)))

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
                         bg=PANEL, fg=TEXT).pack(anchor="w")
            if len(changes) > 6:
                tk.Label(d, text=f"…and {len(changes) - 6} more", font=self.f_small, bg=PANEL, fg=MUTED).pack(
                    anchor="w")
        else:
            tk.Label(d, text="Same as Default for now.", font=self.f_small, bg=PANEL, fg=MUTED).pack(anchor="w")

        btns = tk.Frame(d, bg=PANEL)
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
            self.toast.show(f"Deleted \"{p['name']}\"", TONES["info"])
        dele.config(command=delete)

    # ---- sharing profiles / backups
    def _link(self, parent, text, command):
        lab = tk.Label(parent, text=text, font=self.f_small, bg=PANEL, fg=ACCENT, cursor="hand2")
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
        data = {"app": APP_NAME, "format": 1, "version": VERSION, **payload}
        try:
            Path(path).write_text(json.dumps(data, indent=2, ensure_ascii=False), encoding="utf-8")
        except OSError as e:
            self.toast.show(f"Couldn't save the file: {e.strerror or e}", TONES["off"])
            return False
        return True

    def export_profile(self, pid):
        p = find_app_profile(self.cfg, pid)
        if p:
            payload = {"type": "profile", "data": {"name": p["name"], "apps": p["apps"], "buttons": p["buttons"]}}
            name = p["name"]
        else:
            payload = {"type": "default", "data": {"buttons": self.cfg["profiles"],
                                                   "radial_items": self.cfg["radial_items"]}}
            name = "Default layout"
        if self._write_file("Export profile", name, payload):
            self.toast.show(f"Exported \"{name}\"", TONES["info"])

    def backup_settings(self):
        data = {k: v for k, v in self.cfg.items() if k not in ("geometry", "tray_hint_shown", "onboarded")}
        if self._write_file("Back up all settings", "Controller Mouse backup", {"type": "backup", "data": data}):
            self.toast.show("Settings backed up", TONES["info"])

    def import_file(self):
        from tkinter import filedialog, messagebox
        path = filedialog.askopenfilename(parent=self.root, title="Import a profile or backup",
                                          filetypes=self.FILE_TYPES)
        if not path:
            return
        try:
            data = json.loads(Path(path).read_text(encoding="utf-8"))
            ok = isinstance(data, dict) and data.get("app") == APP_NAME and isinstance(data.get("data"), dict)
        except (OSError, ValueError):
            ok = False
        if not ok:
            self.toast.show("That isn't a Controller Mouse profile or backup", TONES["off"])
            return
        kind, body = data.get("type"), data["data"]
        if kind == "profile":
            cleaned = clean_app_profiles([{**body, "id": None}])
            if not cleaned:
                self.toast.show("That profile file is empty or damaged", TONES["off"])
                return
            p = cleaned[0]
            names = {x["name"] for x in self.cfg["app_profiles"]}
            base, n = p["name"], 2
            while p["name"] in names:
                p["name"], n = f"{base} {n}", n + 1
            self.cfg["app_profiles"].append(p)
            self.sel_profile = p["id"]
            self.schedule_save()
            self.show_tab("Profiles")
            self.toast.show(f"Imported \"{p['name']}\"", TONES["info"])
        elif kind == "default":
            if not messagebox.askyesno("Import Default layout", "Replace your Default buttons and quick menu "
                                       "with the ones in this file?", parent=self.root):
                return
            self.cfg["profiles"] = clean_buttons(body.get("buttons"))
            items = body.get("radial_items")
            if isinstance(items, list) and len(items) == 8 and all(i in ACTION_LABEL for i in items):
                self.cfg["radial_items"] = list(items)
            self.schedule_save()
            self._rebuild_mapping()
            self.toast.show("Default layout imported", TONES["info"])
        elif kind == "backup":
            if not messagebox.askyesno("Restore backup", "Replace all your settings and profiles with the ones "
                                       "in this backup?", parent=self.root):
                return
            fresh = merge_config(body)
            for keep in ("geometry", "tray_hint_shown", "onboarded"):
                fresh[keep] = self.cfg.get(keep)
            self.cfg.clear()
            self.cfg.update(fresh)
            save_config(self.cfg)
            self.tray.overlay = bool(self.cfg.get("overlay"))
            self.rebuild()
            self.toast.show("Backup restored", TONES["info"])
        else:
            self.toast.show("That file type isn't supported by this version", TONES["off"])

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
        cards = tk.Frame(f, bg=PANEL)
        cards.pack(anchor="w")
        for theme in ("dark", "light"):
            self._theme_card(cards, theme).pack(side="left", padx=(0, int(12 * S)))

        self._section(f, "Accent colour", top=18)
        sw = tk.Frame(f, bg=PANEL)
        sw.pack(anchor="w")
        dark = self.cfg.get("theme", "dark") == "dark"
        for name, (cd, cl) in ACCENTS.items():
            col = cd if dark else cl
            on = name == self.cfg.get("accent")
            size = int(44 * S)
            box = tk.Frame(sw, bg=PANEL)
            box.pack(side="left", padx=(0, int(10 * S)))
            c = tk.Canvas(box, width=size, height=size, bg=PANEL, highlightthickness=0, cursor="hand2")
            c.pack()
            if on:
                c.create_oval(2, 2, size - 2, size - 2, outline=TEXT, width=max(2, int(2 * S)))
            m = int(7 * S)
            c.create_oval(m, m, size - m, size - m, fill=col, outline="")
            if on:
                c.create_text(size / 2, size / 2, text="", font=(ICON_FONT, F(10)), fill=ON_ACCENT)
            tk.Label(box, text=name.capitalize(), font=self.f_small, bg=PANEL, fg=TEXT if on else MUTED).pack()
            c.bind("<Button-1>", lambda e, n=name: self._set_look("accent", n))

        self._section(f, "Text & size", top=18)
        Segmented(f, self, UI_SCALES, float(self.cfg.get("ui_scale") or 1.0),
                  lambda v: self._set_look("ui_scale", v)).pack(anchor="w")
        tk.Label(f, text="Makes text, the keyboard, the quick menu and pop-ups bigger - handy from the couch.",
                 font=self.f_small, bg=PANEL, fg=MUTED).pack(anchor="w", pady=(int(6 * S), 0))

    def _theme_card(self, parent, theme):
        S = self.S
        pal = PALETTES[theme]
        acc = ACCENTS.get(self.cfg.get("accent"), ACCENTS["green"])[0 if theme == "dark" else 1]
        on = theme == self.cfg.get("theme", "dark")
        w, h = int(170 * S), int(112 * S)
        frame = tk.Frame(parent, bg=PANEL)
        c = tk.Canvas(frame, width=w, height=h, bg=PANEL, highlightthickness=0, cursor="hand2")
        c.pack()
        round_rect(c, 2, 2, w - 2, h - 2, 12 * S, fill=pal["BG"], outline=ACCENT if on else BORDER,
                   width=max(2, int(2 * S)) if on else 1)
        round_rect(c, 12 * S, 14 * S, 60 * S, h - 12 * S, 6 * S, fill=pal["PANEL"], outline="")
        round_rect(c, 68 * S, 14 * S, w - 12 * S, h - 12 * S, 6 * S, fill=pal["PANEL"], outline="")
        for i in range(3):
            y = (26 + i * 18) * S
            c.create_rectangle(78 * S, y, (78 + 50 - i * 8) * S, y + 4 * S, fill=pal["MUTED"], outline="")
            c.create_rectangle((w - 40 * S), y - 2 * S, (w - 22 * S), y + 6 * S, fill=acc if i != 1 else pal["BORDER"],
                               outline="")
        c.create_oval(24 * S, 30 * S, 48 * S, 54 * S, fill=pal["PANEL2"], outline=acc, width=2)
        tk.Label(frame, text=theme.capitalize(), font=self.f_h, bg=PANEL, fg=ACCENT if on else TEXT).pack(
            pady=(int(4 * S), 0))
        c.bind("<Button-1>", lambda e: self._set_look("theme", theme))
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
            row = tk.Frame(f, bg=PANEL)
            row.pack(fill="x", pady=int(5 * S))
            tk.Label(row, text=label, font=self.f_h, bg=PANEL, fg=TEXT, width=8, anchor="w").pack(side="left")
            seg = Segmented(row, self, opts, self.cfg.get(key), lambda v, k=key: self._overlay_setting(k, v))
            seg.pack(side="left")
            self.segs[key] = seg
        tk.Frame(f, bg=PANEL, height=int(6 * S)).pack()
        self._slider(f, "overlay_opacity", "Opacity", 30, 100, 1, pct, None)
        self._switch_row(f, "overlay_names", "Show what each press does",
                         "A label under the picture names the button and its action, like \"A · Left click\".")
        self._switch_row(f, "overlay_autohide", "Fade out when idle",
                         "The overlay disappears after a few seconds without input and comes back the moment "
                         "you touch the controller.")

        self._section(f, "Vibration", top=14)
        self.rumble_holder = tk.Frame(f, bg=PANEL)
        self.rumble_holder.pack(fill="x")
        self.rumble_note = tk.Label(self.rumble_holder, font=self.f_small, bg=WARN_BG, fg=WARN, justify="left",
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
        row = tk.Frame(f, bg=PANEL)
        row.pack(fill="x", pady=(int(12 * S), int(4 * S)))
        self._button(row, "Test vibration", self.test_rumble, primary=True).pack(side="left")
        tk.Label(row, text="Plays a click, a resume and an edge bump.", font=self.f_small, bg=PANEL,
                 fg=MUTED).pack(side="left", padx=int(10 * S))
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
            self.toast.show("Connect your controller first", TONES["off"])
        elif not st.get("rumble"):
            self.toast.show("This controller mode can't vibrate", TONES["paused"])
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
            self.toast.show("Turn on \"Show controller overlay\" to see it", TONES["info"])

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
                         on_change=set_startup, value=get_startup())
        self._switch_row(f, "start_minimized", "Start hidden in the tray",
                         "Don't open this window when the app starts.")
        self._section(f, "Backup", top=10)
        tk.Label(f, text="Save every setting and profile to one file - to keep it safe or move it to another PC.",
                 font=self.f_small, bg=PANEL, fg=MUTED, wraplength=int(450 * S), justify="left").pack(anchor="w")
        bk = tk.Frame(f, bg=PANEL)
        bk.pack(fill="x", pady=(int(8 * S), 0))
        self._button(bk, "Back up settings…", self.backup_settings).pack(side="left")
        self._button(bk, "Restore from file…", self.import_file).pack(side="left", padx=int(8 * S))
        bottom = tk.Frame(f, bg=PANEL)
        bottom.pack(fill="x", pady=(int(20 * S), int(4 * S)))
        self._button(bottom, "Take the tour", lambda: self.tutorial.start(), primary=True).pack(side="left")
        self._button(bottom, "Reset all settings", self.reset_all).pack(side="left", padx=int(8 * S))
        self._button(bottom, "Open settings folder", lambda: os.startfile(str(BASE_DIR))).pack(side="left")
        tk.Label(f, text=f"{APP_NAME} {VERSION.replace('-', ' ')}", font=self.f_small, bg=PANEL, fg=MUTED).pack(
            anchor="w", pady=(int(14 * S), 0))

    def reset_all(self):
        fresh = default_config()
        for keep in ("tray_hint_shown", "onboarded", "geometry", "app_profiles", "kb_v1"):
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
        self.toast.show("All settings reset (profiles kept)", TONES["info"])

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
            self.toast.show("Still running - find it in the system tray", TONES["info"])

    def quit(self):
        self._remember_geometry()
        self.engine.stop()
        self.engine.join(1.0)
        self.tray.stop()
        if self._save_job:
            self.root.after_cancel(self._save_job)
        save_config(self.cfg)
        self.root.destroy()

    def notify(self, text, tone):
        if self.cfg.get("notifications"):
            self.toast.show(text, TONES.get(tone, TEXT))

    def on_status(self, st):
        prev_app = self.status.get("app_profile")
        self.status = st
        effective = st["enabled"] and not st["auto_paused"]
        prof = find_app_profile(self.cfg, st.get("app_profile"))
        kind = st["kind"] + (f"   ·   Profile: {prof['name']}" if prof else "")
        if not st["connected"]:
            self.pill.config(text="●  No controller", bg=PANEL2, fg=MUTED)
            self.sub.config(text="Plug in a controller - it's picked up automatically")
            tray_state, tip = "off", f"{APP_NAME} - no controller"
        elif st["auto_paused"]:
            self.pill.config(text="●  Paused  ·  fullscreen app", bg=WARN_BG, fg=WARN)
            self.sub.config(text=kind)
            tray_state, tip = "paused", f"{APP_NAME} - paused (fullscreen app)"
        elif st["enabled"]:
            self.pill.config(text="●  Active", bg=ACCENT_BG, fg=ACCENT)
            self.sub.config(text=kind)
            tray_state, tip = "on", f"{APP_NAME} - active" + (f" ({prof['name']})" if prof else "")
        else:
            self.pill.config(text="●  Paused", bg=WARN_BG, fg=WARN)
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
            self.toast.show(ev[1], TONES.get(ev[2], TEXT))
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
            self.info_lbl.config(text=txt, fg=TEXT if (hb or ids) else MUTED)

    def highlight_rows(self):
        ids = set(self.engine.live["ids"]) & set(self.rows)
        if ids == self._lit:
            return
        new = ids - self._lit
        for bid in self._lit - ids:
            row, name, _ = self.rows[bid]
            row.config(bg=PANEL)
            name.config(bg=PANEL)
        for bid in new:
            row, name, _ = self.rows[bid]
            row.config(bg=ACCENT_BG)
            name.config(bg=ACCENT_BG)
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


if __name__ == "__main__":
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
