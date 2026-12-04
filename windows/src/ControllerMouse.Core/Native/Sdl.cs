using System.Runtime.InteropServices;

namespace ControllerMouse.Core.Native;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SDL_GUID { public fixed byte data[16]; }

/// <summary>The few SDL3 calls used for game controllers (SDL3.dll ships next to the app).</summary>
internal static unsafe partial class Sdl
{
    const string Lib = "SDL3";

    public const uint InitGamepad = 0x2000;
    public const int AxisLeftX = 0, AxisLeftY = 1, AxisRightX = 2, AxisRightY = 3, AxisLeftTrigger = 4, AxisRightTrigger = 5;
    public const int ConnectionWired = 1, ConnectionWireless = 2;
    public const int PowerOnBattery = 1, PowerNoBattery = 2, PowerCharging = 3, PowerCharged = 4;
    public const int LabelA = 1, LabelB = 2, LabelCross = 5;

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool SDL_SetHint(string name, string value);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool SDL_Init(uint flags);

    [LibraryImport(Lib)] public static partial void SDL_QuitSubSystem(uint flags);
    [LibraryImport(Lib)] public static partial nint SDL_GetError();
    [LibraryImport(Lib)] public static partial int SDL_GetVersion();
    [LibraryImport(Lib)] public static partial void SDL_free(void* mem);

    [LibraryImport(Lib)] public static partial void SDL_SetJoystickEventsEnabled([MarshalAs(UnmanagedType.U1)] bool enabled);
    [LibraryImport(Lib)] public static partial void SDL_SetGamepadEventsEnabled([MarshalAs(UnmanagedType.U1)] bool enabled);
    [LibraryImport(Lib)] public static partial void SDL_UpdateJoysticks();

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SDL_AddGamepadMapping(string mapping);

    // ---- by instance id (before opening)
    [LibraryImport(Lib)] public static partial uint* SDL_GetJoysticks(out int count);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static partial bool SDL_IsGamepad(uint id);
    [LibraryImport(Lib)] public static partial nint SDL_GetJoystickNameForID(uint id);
    [LibraryImport(Lib)] public static partial nint SDL_GetJoystickPathForID(uint id);
    [LibraryImport(Lib)] public static partial SDL_GUID SDL_GetJoystickGUIDForID(uint id);
    [LibraryImport(Lib)] public static partial ushort SDL_GetJoystickVendorForID(uint id);
    [LibraryImport(Lib)] public static partial ushort SDL_GetJoystickProductForID(uint id);
    [LibraryImport(Lib)] public static partial int SDL_GetGamepadTypeForID(uint id);
    [LibraryImport(Lib)] public static partial void SDL_GUIDToString(SDL_GUID guid, byte* buf, int size);

    // ---- gamepads
    [LibraryImport(Lib)] public static partial nint SDL_OpenGamepad(uint id);
    [LibraryImport(Lib)] public static partial void SDL_CloseGamepad(nint pad);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static partial bool SDL_GamepadConnected(nint pad);
    [LibraryImport(Lib)] public static partial nint SDL_GetGamepadName(nint pad);
    [LibraryImport(Lib)] public static partial int SDL_GetGamepadType(nint pad);
    [LibraryImport(Lib)] public static partial nint SDL_GetGamepadJoystick(nint pad);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static partial bool SDL_GamepadHasButton(nint pad, int button);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static partial bool SDL_GetGamepadButton(nint pad, int button);
    [LibraryImport(Lib)] public static partial int SDL_GetGamepadButtonLabel(nint pad, int button);
    [LibraryImport(Lib)] public static partial short SDL_GetGamepadAxis(nint pad, int axis);
    [LibraryImport(Lib)] public static partial nint SDL_GetGamepadMapping(nint pad);
    [LibraryImport(Lib)] public static partial uint SDL_GetJoystickProperties(nint joy);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool SDL_GetBooleanProperty(uint props, string name, [MarshalAs(UnmanagedType.U1)] bool fallback);

    // ---- joysticks (raw buttons, axes and hats)
    [LibraryImport(Lib)] public static partial nint SDL_OpenJoystick(uint id);
    [LibraryImport(Lib)] public static partial void SDL_CloseJoystick(nint joy);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static partial bool SDL_JoystickConnected(nint joy);
    [LibraryImport(Lib)] public static partial int SDL_GetNumJoystickAxes(nint joy);
    [LibraryImport(Lib)] public static partial int SDL_GetNumJoystickHats(nint joy);
    [LibraryImport(Lib)] public static partial int SDL_GetNumJoystickButtons(nint joy);
    [LibraryImport(Lib)] public static partial short SDL_GetJoystickAxis(nint joy, int axis);
    [LibraryImport(Lib)] public static partial byte SDL_GetJoystickHat(nint joy, int hat);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static partial bool SDL_GetJoystickButton(nint joy, int button);
    [LibraryImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static partial bool SDL_RumbleJoystick(nint joy, ushort low, ushort high, uint ms);
    [LibraryImport(Lib)] public static partial int SDL_GetJoystickConnectionState(nint joy);
    [LibraryImport(Lib)] public static partial int SDL_GetJoystickPowerInfo(nint joy, out int percent);

    public static string Str(nint p) => p == 0 ? "" : Marshal.PtrToStringUTF8(p) ?? "";

    public static string Guid(uint id)
    {
        byte* buf = stackalloc byte[40];
        SDL_GUIDToString(SDL_GetJoystickGUIDForID(id), buf, 40);
        return Marshal.PtrToStringUTF8((nint)buf) ?? "";
    }

    public static uint[] Joysticks()
    {
        uint* list = SDL_GetJoysticks(out int n);
        if (list == null)
            return [];
        try { return new ReadOnlySpan<uint>(list, n).ToArray(); }
        finally { SDL_free(list); }
    }
}
