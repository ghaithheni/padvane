using System.Runtime.InteropServices;

namespace Padvane.Core.Native;

// ---------------------------------------------------------------------
//  Structures
// ---------------------------------------------------------------------
[StructLayout(LayoutKind.Sequential)]
internal struct POINT { public int X, Y; }

[StructLayout(LayoutKind.Sequential)]
internal struct RECT { public int Left, Top, Right, Bottom; }

[StructLayout(LayoutKind.Sequential)]
internal struct MSG { public nint hwnd; public uint message; public nuint wParam; public nint lParam; public uint time; public POINT pt; public uint lPrivate; }

[StructLayout(LayoutKind.Sequential)]
internal struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

[StructLayout(LayoutKind.Sequential)]
internal struct CURSORINFO { public uint cbSize, flags; public nint hCursor; public POINT pt; }

[StructLayout(LayoutKind.Sequential)]
internal struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nint dwExtraInfo; }

[StructLayout(LayoutKind.Sequential)]
internal struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }

[StructLayout(LayoutKind.Explicit)]
internal struct InputUnion
{
    [FieldOffset(0)] public MOUSEINPUT mi;
    [FieldOffset(0)] public KEYBDINPUT ki;
}

[StructLayout(LayoutKind.Sequential)]
internal struct INPUT
{
    public uint type;   // 0 = mouse, 1 = keyboard
    public InputUnion u;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XINPUT_GAMEPAD
{
    public ushort wButtons;
    public byte bLeftTrigger, bRightTrigger;
    public short sThumbLX, sThumbLY, sThumbRX, sThumbRY;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }

[StructLayout(LayoutKind.Sequential)]
internal struct XINPUT_VIBRATION { public ushort wLeftMotorSpeed, wRightMotorSpeed; }

[StructLayout(LayoutKind.Sequential)]
internal struct XINPUT_BATTERY_INFORMATION { public byte BatteryType, BatteryLevel; }

[StructLayout(LayoutKind.Sequential)]
internal struct JOYINFOEX
{
    public uint dwSize, dwFlags, dwXpos, dwYpos, dwZpos, dwRpos, dwUpos, dwVpos,
                dwButtons, dwButtonNumber, dwPOV, dwReserved1, dwReserved2;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal unsafe struct JOYCAPSW
{
    public ushort wMid, wPid;
    public fixed char szPname[32];
    public uint wXmin, wXmax, wYmin, wYmax, wZmin, wZmax, wNumButtons, wPeriodMin, wPeriodMax,
                wRmin, wRmax, wUmin, wUmax, wVmin, wVmax, wCaps, wMaxAxes, wNumAxes, wMaxButtons;
    public fixed char szRegKey[32];
    public fixed char szOEMVxD[260];
}

[StructLayout(LayoutKind.Sequential)]
internal struct SP_DEVICE_INTERFACE_DATA { public uint cbSize; public Guid InterfaceClassGuid; public uint Flags; public nint Reserved; }

// ---------------------------------------------------------------------
//  Functions (BOOL results are plain ints: non-zero = success)
// ---------------------------------------------------------------------
internal static unsafe partial class User32
{
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial uint SendInput(uint count, INPUT* inputs, int size);
    [LibraryImport("user32.dll")] public static partial uint MapVirtualKeyW(uint code, uint mapType);
    [LibraryImport("user32.dll")] public static partial int GetCursorPos(out POINT pt);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial int GetCursorInfo(ref CURSORINFO info);
    [LibraryImport("user32.dll")] public static partial nint LoadCursorW(nint instance, nint name);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [LibraryImport("user32.dll")] public static partial int GetClassNameW(nint hwnd, char* buf, int max);
    [LibraryImport("user32.dll")] public static partial int GetWindowRect(nint hwnd, out RECT rect);
    [LibraryImport("user32.dll")] public static partial nint MonitorFromWindow(nint hwnd, uint flags);
    [LibraryImport("user32.dll")] public static partial int GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindowW(string? cls, string? title);
    [LibraryImport("user32.dll")] public static partial int PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [LibraryImport("user32.dll")] public static partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint param);
    [LibraryImport("user32.dll")] public static partial int IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int GetWindowTextW(nint hwnd, char* buf, int max);
    [LibraryImport("user32.dll")] public static partial nint GetWindowLongPtrW(nint hwnd, int index);
    [LibraryImport("user32.dll")] public static partial int PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] public static partial int TranslateMessage(in MSG msg);
    [LibraryImport("user32.dll")] public static partial nint DispatchMessageW(in MSG msg);
}

internal static unsafe partial class Kernel32
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint access, int inherit, uint pid);
    [LibraryImport("kernel32.dll")] public static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32.dll")]
    public static partial int QueryFullProcessImageNameW(nint process, uint flags, char* buf, ref uint size);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);
    [LibraryImport("kernel32.dll")]
    public static partial int SetWaitableTimer(nint timer, ref long dueTime, int period, nint completion, nint arg, int resume);
    [LibraryImport("kernel32.dll")] public static partial uint WaitForSingleObject(nint handle, uint ms);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
}

internal static partial class Advapi32
{
    [LibraryImport("advapi32.dll", SetLastError = true)]
    public static partial int OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll", SetLastError = true)]
    public static partial int GetTokenInformation(nint token, int infoClass, out int info, int length, out int returned);
}

internal static partial class XInput
{
    [LibraryImport("xinput1_4.dll")] public static partial uint XInputGetState(uint index, out XINPUT_STATE state);
    [LibraryImport("xinput1_4.dll")] public static partial uint XInputSetState(uint index, ref XINPUT_VIBRATION vib);
    [LibraryImport("xinput1_4.dll")]
    public static partial uint XInputGetBatteryInformation(uint index, byte devType, out XINPUT_BATTERY_INFORMATION info);
}

internal static partial class WinMM
{
    [LibraryImport("winmm.dll")] public static partial uint joyGetPosEx(uint id, ref JOYINFOEX info);
    [LibraryImport("winmm.dll")] public static partial uint joyGetDevCapsW(nuint id, out JOYCAPSW caps, uint size);
}

internal static unsafe partial class SetupApi
{
    [LibraryImport("setupapi.dll", SetLastError = true)]
    public static partial nint SetupDiGetClassDevsW(ref Guid cls, nint enumerator, nint parent, uint flags);
    [LibraryImport("setupapi.dll", SetLastError = true)]
    public static partial int SetupDiEnumDeviceInterfaces(nint set, nint info, ref Guid cls, uint index, ref SP_DEVICE_INTERFACE_DATA data);
    [LibraryImport("setupapi.dll", SetLastError = true)]
    public static partial int SetupDiGetDeviceInterfaceDetailW(nint set, ref SP_DEVICE_INTERFACE_DATA data, byte* detail, uint size, out uint required, nint info);
    [LibraryImport("setupapi.dll")] public static partial int SetupDiDestroyDeviceInfoList(nint set);
}

internal static unsafe partial class Hid
{
    [LibraryImport("hid.dll")] public static partial void HidD_GetHidGuid(out Guid guid);
    [LibraryImport("hid.dll")] public static partial int HidD_GetPreparsedData(nint device, out nint data);
    [LibraryImport("hid.dll")] public static partial int HidD_FreePreparsedData(nint data);
    [LibraryImport("hid.dll")] public static partial int HidP_GetCaps(nint data, ushort* caps);
}
