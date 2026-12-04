using System.Runtime.InteropServices;
using ControllerMouse.Core.Native;

namespace ControllerMouse.Core.Windows;

/// <summary>Xbox-compatible controllers through XInput (vibration, battery, analog triggers).</summary>
public sealed class XInputPad(uint index) : IPad
{
    static readonly string[] Ids =
        ["A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "LS", "RS", "Up", "Down", "Left", "Right"];
    // XInput button flag for each id (triggers are analog and handled separately)
    static readonly ushort[] Flags =
        [0x1000, 0x2000, 0x4000, 0x8000, 0x0100, 0x0200, 0, 0, 0x0020, 0x0010, 0x0040, 0x0080, 0x0001, 0x0002, 0x0004, 0x0008];
    const int LT = 6, RT = 7;

    readonly TriggerSwitch lt = new(), rt = new();

    public string Profile => "xinput";
    public string Kind => "Xbox-compatible controller";
    public IReadOnlyList<string> ButtonIds => Ids;
    public bool CanRumble => true;
    public bool HasTriggers => true;
    public (int Left, int Right) StickButtons => (10, 11);

    public bool TryRead(out PadState state)
    {
        if (XInput.XInputGetState(index, out var s) != 0)
        {
            state = default;
            return false;
        }
        var g = s.Gamepad;
        ulong ids = 0;
        for (int i = 0; i < Flags.Length; i++)
            if (Flags[i] != 0 && (g.wButtons & Flags[i]) != 0)
                ids |= 1UL << i;
        if (lt.Update(g.bLeftTrigger)) ids |= 1UL << LT;
        if (rt.Update(g.bRightTrigger)) ids |= 1UL << RT;
        state = new PadState(ids, g.sThumbLX / 32767.0, g.sThumbLY / 32767.0, g.sThumbRX / 32767.0, g.sThumbRY / 32767.0,
                             g.bLeftTrigger / 255.0, g.bRightTrigger / 255.0);
        return true;
    }

    public string? Battery()
    {
        if (XInput.XInputGetBatteryInformation(index, 0, out var info) != 0)
            return null;
        return info.BatteryType switch
        {
            1 => "wired",
            2 or 3 => (new[] { "empty", "low", "medium", "full" })[Math.Min((int)info.BatteryLevel, 3)],
            _ => null,
        };
    }

    public void SetMotors(double heavy, double light)
    {
        var vib = new XINPUT_VIBRATION
        {
            wLeftMotorSpeed = (ushort)(Math.Clamp(heavy, 0, 1) * 65535),
            wRightMotorSpeed = (ushort)(Math.Clamp(light, 0, 1) * 65535),
        };
        XInput.XInputSetState(index, ref vib);
    }

    internal static bool Present(uint index) => XInput.XInputGetState(index, out _) == 0;
}

/// <summary>Plain DirectInput gamepads through WinMM (no vibration: Windows doesn't offer it there).</summary>
public sealed class GenericPad : IPad
{
    readonly uint index;
    readonly int n;
    readonly string[] ids;
    JOYINFOEX info = new() { dwSize = (uint)Marshal.SizeOf<JOYINFOEX>(), dwFlags = 0xFF };   // JOY_RETURNALL

    internal GenericPad(uint index, int buttons)
    {
        this.index = index;
        n = Math.Clamp(buttons == 0 ? 12 : buttons, 1, 32);
        ids = [.. Enumerable.Range(1, n).Select(i => i.ToString()), "Up", "Down", "Left", "Right"];
        Kind = $"Generic gamepad  ·  {n} buttons";
    }

    public string Profile => "generic";
    public string Kind { get; }
    public IReadOnlyList<string> ButtonIds => ids;
    public bool CanRumble => false;
    public bool HasTriggers => false;
    public (int Left, int Right) StickButtons => (n >= 11 ? 10 : -1, n >= 12 ? 11 : -1);

    public bool TryRead(out PadState state)
    {
        if (WinMM.joyGetPosEx(index, ref info) != 0)
        {
            state = default;
            return false;
        }
        ulong b = info.dwButtons & (n == 32 ? uint.MaxValue : (1u << n) - 1);
        uint pov = info.dwPOV;
        if (pov != 0xFFFF)   // hundredths of a degree, 0 = up, clockwise
        {
            if (pov >= 31500 || pov <= 4500) b |= 1UL << n;
            if (pov >= 13500 && pov <= 22500) b |= 1UL << (n + 1);
            if (pov >= 22500 && pov <= 31500) b |= 1UL << (n + 2);
            if (pov >= 4500 && pov <= 13500) b |= 1UL << (n + 3);
        }
        const double c = 32767.5;
        state = new PadState(b, (info.dwXpos - c) / c, (c - info.dwYpos) / c, (info.dwZpos - c) / c, (c - info.dwRpos) / c);
        return true;
    }

    public string? Battery() => null;
    public void SetMotors(double heavy, double light) { }
}

public sealed class WindowsPads : IPadProvider
{
    public unsafe IPad? Find()
    {
        for (uint i = 0; i < 4; i++)
            if (XInputPad.Present(i))
                return new XInputPad(i);
        var info = new JOYINFOEX { dwSize = (uint)Marshal.SizeOf<JOYINFOEX>(), dwFlags = 0xFF };
        for (uint i = 0; i < 16; i++)
        {
            if (WinMM.joyGetPosEx(i, ref info) != 0)
                continue;
            WinMM.joyGetDevCapsW(i, out var caps, (uint)sizeof(JOYCAPSW));
            var name = new string(caps.szPname).TrimEnd('\0').ToUpperInvariant();
            // an Xbox-mode pad that missed one XInput read: wait for XInput instead of picking it up
            // here with the wrong button numbers
            if (name.Contains("XBOX") || name.Contains("XINPUT") || (caps.wMid, caps.wPid) == (0x045E, 0x028E))
                continue;
            return new GenericPad(i, (int)caps.wNumButtons);
        }
        return null;
    }

    /// <summary>"bluetooth" or "usb" for the connected gamepad, looked up through its HID device path.</summary>
    public unsafe string? Link()
    {
        try
        {
            Hid.HidD_GetHidGuid(out var guid);
            nint devs = SetupApi.SetupDiGetClassDevsW(ref guid, 0, 0, 0x12);   // PRESENT | DEVICEINTERFACE
            if (devs == 0 || devs == -1)
                return null;
            string? found = null;
            try
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)sizeof(SP_DEVICE_INTERFACE_DATA) };
                for (uint i = 0; SetupApi.SetupDiEnumDeviceInterfaces(devs, 0, ref guid, i, ref data) != 0; i++)
                {
                    SetupApi.SetupDiGetDeviceInterfaceDetailW(devs, ref data, null, 0, out uint size, 0);
                    if (size == 0)
                        continue;
                    var buf = new byte[size + 4];
                    string path;
                    fixed (byte* p = buf)
                    {
                        *(uint*)p = IntPtr.Size == 8 ? 8u : 6u;   // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W
                        if (SetupApi.SetupDiGetDeviceInterfaceDetailW(devs, ref data, p, size, out _, 0) == 0)
                            continue;
                        path = new string((char*)(p + 4));
                    }
                    if (!IsGamepad(path))
                        continue;
                    var low = path.ToLowerInvariant();
                    if (low.Contains("{00001124-") || low.Contains("{00001812-") || low.Contains("bth"))
                        return "bluetooth";
                    found = "usb";
                }
            }
            finally
            {
                SetupApi.SetupDiDestroyDeviceInfoList(devs);
            }
            return found;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    static unsafe bool IsGamepad(string path)
    {
        nint h = Kernel32.CreateFileW(path, 0, 3, 0, 3, 0, 0);   // no access needed, share read/write, open existing
        if (h == 0 || h == -1)
            return false;
        try
        {
            if (Hid.HidD_GetPreparsedData(h, out nint pp) == 0)
                return false;
            ushort* caps = stackalloc ushort[32];
            Hid.HidP_GetCaps(pp, caps);
            Hid.HidD_FreePreparsedData(pp);
            return caps[1] == 1 && caps[0] is 4 or 5;   // generic desktop page: joystick / gamepad
        }
        finally
        {
            Kernel32.CloseHandle(h);
        }
    }
}
