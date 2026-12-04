"""System tray icon with its own Win32 message loop thread."""
import ctypes
import threading
from ctypes import wintypes

from . import APP_NAME
from .win32 import (
    AppendMenuW,
    CreatePopupMenu,
    CreateWindowExW,
    DefWindowProcW,
    DestroyMenu,
    DestroyWindow,
    DispatchMessageW,
    GetCursorPos,
    GetMessageW,
    GetModuleHandleW,
    GetSystemMetrics,
    LoadImageW,
    NOTIFYICONDATAW,
    POINT,
    PostMessageW,
    PostQuitMessage,
    RegisterClassExW,
    RegisterWindowMessageW,
    SetForegroundWindow,
    SetMenuDefaultItem,
    Shell_NotifyIconW,
    TrackPopupMenu,
    TranslateMessage,
    WM_SHOW_REQUEST,
    WM_TRAY,
    WM_TRAY_RELOAD,
    WM_TRAY_UPDATE,
    WNDCLASSEXW,
    WNDPROC,
)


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
        try:   # with admin rights, still accept "show yourself" from a copy started without them
            ctypes.windll.user32.ChangeWindowMessageFilterEx(self.hwnd, WM_SHOW_REQUEST, 1, None)
        except Exception:
            pass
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
