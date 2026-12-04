"""ctypes bindings and small Win32 helpers (input, windows, processes)."""
import ctypes
import os
from ctypes import wintypes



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


MonitorFromPoint = fn(user32, "MonitorFromPoint", HANDLE, [POINT, DWORD])


def work_area_at(x, y):
    mi = MONITORINFO(cbSize=ctypes.sizeof(MONITORINFO))
    if GetMonitorInfoW(MonitorFromPoint(POINT(x, y), 2), ctypes.byref(mi)):
        return mi.rcWork
    wa = RECT()
    SystemParametersInfoW(0x30, 0, ctypes.byref(wa), 0)
    return wa
