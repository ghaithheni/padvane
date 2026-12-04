using System.Diagnostics;
using System.Runtime.InteropServices;
using Padvane.Core.Native;

namespace Padvane.Core.Windows;

public sealed class WindowsDesktop : IDesktop
{
    const uint MouseMove = 0x0001, Wheel_ = 0x0800, HWheel = 0x1000, KeyUp = 0x0002, Extended = 0x0001;
    static readonly nint HandCursor = User32.LoadCursorW(0, 32649);   // IDC_HAND
    static readonly int OwnPid = Environment.ProcessId;

    public bool SelfElevated { get; } = Environment.IsPrivilegedProcess;

    static bool IsExtended(ushort vk) => vk is >= 0x25 and <= 0x28 or 0x5B or >= 0xA6 and <= 0xB7;

    static unsafe void Send(ReadOnlySpan<INPUT> inputs)
    {
        fixed (INPUT* p = inputs)
            User32.SendInput((uint)inputs.Length, p, sizeof(INPUT));
    }

    static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) =>
        new() { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = unchecked((uint)data), dwFlags = flags } } };

    static INPUT Key(ushort vk, bool up) => new()
    {
        type = 1,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk, wScan = (ushort)User32.MapVirtualKeyW(vk, 0),
                dwFlags = (up ? KeyUp : 0) | (IsExtended(vk) ? Extended : 0),
            },
        },
    };

    public void MoveMouse(int dx, int dy) => Send([Mouse(MouseMove, dx, dy)]);

    public void MouseButton(MouseButton button, bool down)
    {
        uint flags = button switch
        {
            Core.MouseButton.Left => down ? 0x0002u : 0x0004u,
            Core.MouseButton.Right => down ? 0x0008u : 0x0010u,
            _ => down ? 0x0020u : 0x0040u,
        };
        Send([Mouse(flags)]);
    }

    public void Wheel(int delta, bool horizontal) => Send([Mouse(horizontal ? HWheel : Wheel_, data: delta)]);

    /// <summary>Presses the keys together and lets go in reverse order, in one atomic batch.</summary>
    public void Tap(IReadOnlyList<ushort> keys)
    {
        Span<INPUT> batch = stackalloc INPUT[keys.Count * 2];
        for (int i = 0; i < keys.Count; i++)
        {
            batch[i] = Key(keys[i], false);
            batch[keys.Count * 2 - 1 - i] = Key(keys[i], true);
        }
        Send(batch);
    }

    /// <summary>Types any characters, whatever the keyboard layout (one atomic batch).</summary>
    public void TypeText(string text)
    {
        var batch = new INPUT[text.Length * 2];
        for (int i = 0; i < text.Length; i++)
        {
            batch[i * 2] = Unicode(text[i], false);
            batch[i * 2 + 1] = Unicode(text[i], true);
        }
        Send(batch);
    }

    static INPUT Unicode(char c, bool up) => new()
    {
        type = 1,
        u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = 0x0004u | (up ? 0x0002u : 0) } },   // KEYEVENTF_UNICODE
    };

    public (int X, int Y) CursorPos()
    {
        User32.GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    public (int Left, int Top, int Right, int Bottom) VirtualScreen()
    {
        int l = User32.GetSystemMetrics(76), t = User32.GetSystemMetrics(77);
        return (l, t, l + User32.GetSystemMetrics(78) - 1, t + User32.GetSystemMetrics(79) - 1);
    }

    /// <summary>True when the system shows the hand cursor (links and buttons in browsers and many apps).</summary>
    public bool CursorOverLink()
    {
        var ci = new CURSORINFO { cbSize = (uint)Marshal.SizeOf<CURSORINFO>() };
        return User32.GetCursorInfo(ref ci) != 0 && ci.hCursor != 0 && ci.hCursor == HandCursor;
    }

    public unsafe ForegroundInfo Foreground()
    {
        nint h = User32.GetForegroundWindow();
        if (h == 0)
            return default;
        User32.GetWindowThreadProcessId(h, out uint pid);
        return new ForegroundInfo(h, (int)pid, ProcessExe(pid), IsFullscreen(h, (int)pid));
    }

    static unsafe bool IsFullscreen(nint h, int pid)
    {
        if (pid == OwnPid)
            return false;
        char* cls = stackalloc char[64];
        int len = User32.GetClassNameW(h, cls, 64);
        var name = new string(cls, 0, Math.Max(0, len));
        if (name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;
        User32.GetWindowRect(h, out var r);
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (User32.GetMonitorInfoW(User32.MonitorFromWindow(h, 2), ref mi) == 0)
            return false;
        var m = mi.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    [ThreadStatic] static List<nint>? enumerated;

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static int CollectWindow(nint h, nint _)
    {
        enumerated?.Add(h);
        return 1;
    }

    /// <summary>Programs with a visible window, one entry each: (exe, window title), sorted by exe.</summary>
    public static unsafe IReadOnlyList<(string Exe, string Title)> RunningApps()
    {
        var windows = enumerated = [];
        try { User32.EnumWindows(&CollectWindow, 0); }
        finally { enumerated = null; }
        var apps = new SortedDictionary<string, string>(StringComparer.Ordinal);
        char* buf = stackalloc char[256];
        foreach (var h in windows)
        {
            if (User32.IsWindowVisible(h) == 0 || (User32.GetWindowLongPtrW(h, -20) & 0x80) != 0)   // skip tool windows
                continue;
            int n = User32.GetWindowTextW(h, buf, 256);
            string title = new string(buf, 0, Math.Max(0, n)).Trim();
            if (title.Length == 0)
                continue;
            User32.GetWindowThreadProcessId(h, out uint pid);
            if (pid == OwnPid)
                continue;
            string exe = ProcessExe(pid);
            if (exe is "" or "explorer.exe" or "textinputhost.exe" or "applicationframehost.exe")
                continue;
            apps.TryAdd(exe, title);
        }
        return [.. apps.Select(kv => (kv.Key, kv.Value))];
    }

    static unsafe string ProcessExe(uint pid)
    {
        nint h = Kernel32.OpenProcess(0x1000, 0, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == 0)
            return "";
        try
        {
            char* buf = stackalloc char[1024];
            uint n = 1024;
            return Kernel32.QueryFullProcessImageNameW(h, 0, buf, ref n) != 0
                ? Path.GetFileName(new string(buf, 0, (int)n)).ToLowerInvariant()
                : "";
        }
        finally
        {
            Kernel32.CloseHandle(h);
        }
    }

    /// <summary>True/false, or null when it can't be told. Being refused the token means it runs elevated.</summary>
    public bool? IsProcessElevated(int pid)
    {
        nint h = Kernel32.OpenProcess(0x1000, 0, (uint)pid);
        if (h == 0)
            return Marshal.GetLastPInvokeError() == 5 ? true : null;
        try
        {
            if (Advapi32.OpenProcessToken(h, 0x0008, out nint token) == 0)   // TOKEN_QUERY
                return Marshal.GetLastPInvokeError() == 5 ? true : null;
            try
            {
                return Advapi32.GetTokenInformation(token, 20, out int elevated, 4, out _) != 0 ? elevated != 0 : null;
            }
            finally
            {
                Kernel32.CloseHandle(token);
            }
        }
        finally
        {
            Kernel32.CloseHandle(h);
        }
    }

    public bool ToggleOnScreenKeyboard()
    {
        nint h = User32.FindWindowW("OSKMainClass", null);
        if (h != 0)
        {
            User32.PostMessageW(h, 0x0010, 0, 0);   // WM_CLOSE
            return true;
        }
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "osk.exe")) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>Sleeps with ~0.5 ms precision (a plain Sleep can take up to 15.6 ms on Windows).</summary>
public sealed class PreciseTimer : IDisposable
{
    readonly nint timer = Kernel32.CreateWaitableTimerExW(0, null, 0x2, 0x1F0003);   // HIGH_RESOLUTION, ALL_ACCESS

    public void Sleep(double seconds)
    {
        if (seconds <= 0)
            return;
        if (timer == 0)
        {
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            return;
        }
        long due = -(long)(seconds * 10_000_000);   // relative, in 100 ns units
        if (Kernel32.SetWaitableTimer(timer, ref due, 0, 0, 0, 0) != 0)
            Kernel32.WaitForSingleObject(timer, 0xFFFFFFFF);
        else
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
    }

    public void Dispose()
    {
        if (timer != 0)
            Kernel32.CloseHandle(timer);
    }
}
