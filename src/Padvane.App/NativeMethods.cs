using Padvane.Core;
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

/// <summary>
/// "Start with Windows": the current user's Run key for the installed version; for a Store copy, the package's
/// startup task (Store apps can't use the Run key), which the user can also switch in Windows Settings.
/// </summary>
internal static class Startup
{
    const string TaskId = "PadvaneStartup";   // matches the startupTask in store/AppxManifest.xml
#pragma warning disable CS0649   // only set in the Store build
    static bool packagedEnabled;
#pragma warning restore CS0649

    /// <summary>For a Store copy: reads the startup task's state (call at start, before showing the switch).</summary>
    public static async Task<bool> RefreshAsync()
    {
#if STORE
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            packagedEnabled = task.State is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        catch (Exception e) { Log.Info($"startup task unavailable: {e.Message}"); }
#else
        await Task.CompletedTask;
#endif
        return packagedEnabled;
    }

    /// <summary>Whether this launch is the Store startup task signing in (show only the tray, like --minimized).</summary>
    public static bool LaunchedAtSignIn()
    {
#if STORE
        try
        {
            return Packaged.IsPackaged && Windows.ApplicationModel.AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
        }
        catch (Exception) { return false; }
#else
        return false;
#endif
    }

#if STORE
    static async void SetPackaged(bool on)
    {
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            if (!on)
                task.Disable();
            else if (task.State == Windows.ApplicationModel.StartupTaskState.DisabledByUser)
                // turned off in Windows Settings: only the user can turn it back on there
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
            else if (task.State == Windows.ApplicationModel.StartupTaskState.Disabled)
                await task.RequestEnableAsync();
            packagedEnabled = task.State is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
            Log.Info($"startup task: {task.State}");
        }
        catch (Exception e) { Log.Info($"couldn't change the startup task: {e.Message}"); }
    }
#endif

    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Padvane";
    const string OldName = "ControllerMouse";   // before the rename (the Python version uses it too)

    static string Command => $"\"{Environment.ProcessPath}\" --minimized";

    public static bool Enabled
    {
        get
        {
            if (Packaged.IsPackaged)
                return packagedEnabled;
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Name) is string v && Environment.ProcessPath is { } exe &&
                   v.Contains(exe, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        if (Packaged.IsPackaged)
        {
#if STORE
            SetPackaged(on);
#endif
            return;
        }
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
