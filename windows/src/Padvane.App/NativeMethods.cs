using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Padvane.App;

internal static partial class NativeMethods
{
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string? cls, string? title);
    [LibraryImport("user32.dll")] private static partial int PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [LibraryImport("user32.dll")] public static partial int SetForegroundWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int DestroyIcon(nint icon);
    [LibraryImport("user32.dll")] public static partial int GetWindowLongW(nint hwnd, int index);
    [LibraryImport("user32.dll")] public static partial int SetWindowLongW(nint hwnd, int index, int value);
    [LibraryImport("user32.dll")]
    public static partial int SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] public static partial int GetWindowRect(nint hwnd, out Rect rect);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint hwnd);

    /// <summary>The window's screen scale (1.0 at 100 %).</summary>
    public static double DpiScale(nint hwnd) => GetDpiForWindow(hwnd) is var d and > 0 ? d / 96.0 : 1.0;
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    /// <summary>Asks the older Python version (if that's what is running) to show its window.</summary>
    public static void ShowPythonVersion()
    {
        nint h = FindWindowW("ControllerMouseTray", null);
        if (h != 0)
            PostMessageW(h, 0x8002, 0, 0);
    }

    public static bool MicaSupported => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>Windows 11's Mica material behind the window (22H2 and later). False where it isn't available.</summary>
    public static bool Mica(nint hwnd)
    {
        if (!MicaSupported)
            return false;
        int v = 2;   // DWMSBT_MAINWINDOW
        return DwmSetWindowAttribute(hwnd, 38, ref v, 4) == 0;   // DWMWA_SYSTEMBACKDROP_TYPE
    }

    public static void DarkTitleBar(nint hwnd, bool dark)
    {
        int v = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref v, 4);   // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    [LibraryImport("user32.dll")] public static partial int GetCursorPos(out Point pt);

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }

    /// <summary>Never takes focus and isn't in Alt+Tab; click-through unless it must be clicked (the keyboard).</summary>
    public static void MakeOverlay(nint hwnd, bool clickThrough = true)
    {
        const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        SetWindowLongW(hwnd, GWL_EXSTYLE, GetWindowLongW(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | (clickThrough ? WS_EX_TRANSPARENT : 0));
    }
}

/// <summary>"Start with Windows" through the current user's Run key.</summary>
internal static class Startup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Padvane";
    const string OldName = "ControllerMouse";   // before the rename (the Python version uses it too)

    static string Command => $"\"{Environment.ProcessPath}\" --minimized";

    public static bool Enabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Name) is string v && Environment.ProcessPath is { } exe &&
                   v.Contains(exe, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        // an entry left by this app under its old name points to an exe that no longer exists
        if (k.GetValue(OldName) is string old && old.Contains("ControllerMouse.exe", StringComparison.OrdinalIgnoreCase))
            k.DeleteValue(OldName, false);
        if (on)
            k.SetValue(Name, Command);
        else if (Enabled)
            k.DeleteValue(Name, false);
    }
}
