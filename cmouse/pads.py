"""Controller back-ends (XInput and generic WinMM gamepads) and vibration patterns."""
import ctypes

from .win32 import (
    DWORD,
    GUID,
    HANDLE,
    HWND,
    JOYCAPSW,
    JOYINFOEX,
    LPCWSTR,
    XINPUT_STATE,
    XINPUT_VIBRATION,
    winmm,
    xinput,
)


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
