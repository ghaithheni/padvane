using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Padvane.App;

/// <summary>A key of the real keyboard: what it types, alone and with Shift.</summary>
internal readonly record struct LayoutKey(string Plain, string Shifted);

/// <summary>One keyboard language installed in Windows, read straight from its layout.</summary>
internal sealed record KeyboardLanguage(nint Hkl, string Code, string Name, bool RightToLeft, LayoutKey[][] Rows);

/// <summary>The keyboard languages installed in Windows and the one the app being typed in uses.</summary>
internal static partial class KeyboardLayouts
{
    [LibraryImport("user32.dll")] private static partial int GetKeyboardLayoutList(int count, nint[]? list);
    [LibraryImport("user32.dll")] private static partial nint GetKeyboardLayout(uint thread);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [LibraryImport("user32.dll")] private static partial uint MapVirtualKeyExW(uint code, uint type, nint hkl);
    [LibraryImport("user32.dll")]
    private static unsafe partial int ToUnicodeEx(uint vk, uint scan, byte* state, char* buf, int size, uint flags, nint hkl);
    [LibraryImport("user32.dll")] private static partial int PostMessageW(nint hwnd, uint msg, nint w, nint l);

    // the letter rows of a keyboard, by scan code (the same physical keys whatever the language)
    static readonly uint[][] RowScans =
    [
        [0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B],
        [0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28],
        [0x2C, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35],
    ];

    static readonly Dictionary<nint, KeyboardLanguage> Cache = [];

    public static IReadOnlyList<KeyboardLanguage> Installed()
    {
        int n = GetKeyboardLayoutList(0, null);
        var list = new nint[Math.Max(n, 0)];
        n = GetKeyboardLayoutList(list.Length, list);
        var langs = list.Take(n).Select(Get).ToList();
        // two layouts of one language (e.g. US and US-International): number them
        foreach (var g in langs.GroupBy(l => l.Code).Where(g => g.Count() > 1))
        {
            int i = 1;
            foreach (var l in g)
            {
                int at = langs.IndexOf(l);
                langs[at] = l with { Code = $"{l.Code}{i}", Name = $"{l.Name} ({i})" };
                i++;
            }
        }
        return langs;
    }

    /// <summary>The layout of the window being typed in (our keyboard never has the focus).</summary>
    public static nint Current()
    {
        uint thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        return GetKeyboardLayout(thread);
    }

    /// <summary>Asks the window being typed in to switch to this language too, like Win+Space would.</summary>
    public static void SwitchForegroundTo(nint hkl)
    {
        nint fg = GetForegroundWindow();
        if (fg != 0)
            PostMessageW(fg, 0x0050, 0, hkl);   // WM_INPUTLANGCHANGEREQUEST
    }

    public static KeyboardLanguage Get(nint hkl)
    {
        if (Cache.TryGetValue(hkl, out var known))
            return known;
        int lang = (int)(hkl & 0xFFFF);
        string code = "??", name = "Keyboard";
        bool rtl = false;
        try
        {
            var c = CultureInfo.GetCultureInfo(lang);
            code = c.TwoLetterISOLanguageName.ToUpperInvariant();
            name = c.NativeName.Length > 0 ? char.ToUpper(c.NativeName[0], c) + c.NativeName[1..] : c.EnglishName;
            rtl = c.TextInfo.IsRightToLeft;
        }
        catch (CultureNotFoundException) { }
        // the language and the key layout are separate in Windows (e.g. English with a French AZERTY keyboard)
        int device = (int)((long)hkl >> 16) & 0xFFFF;
        if (device != lang && LayoutName(device) is { } layoutName)
            name += " · " + layoutName;
        var rows = RowScans.Select(r => r.Select(s => Read(s, hkl)).Where(k => k.Plain.Length > 0).ToArray()).ToArray();
        return Cache[hkl] = new KeyboardLanguage(hkl, code, name, rtl, rows);
    }

    static string? LayoutName(int device)
    {
        const string Root = @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts";
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(Root);
            if (root is null)
                return null;
            if ((device & 0xF000) != 0xF000)   // a plain layout id, e.g. 040C -> 0000040C
            {
                using var k = root.OpenSubKey(device.ToString("X8"));
                return k?.GetValue("Layout Text") as string;
            }
            string id = (device & 0x0FFF).ToString("X4");   // a variant, found by its "Layout Id"
            foreach (var sub in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(sub);
                if (string.Equals(k?.GetValue("Layout Id") as string, id, StringComparison.OrdinalIgnoreCase))
                    return k!.GetValue("Layout Text") as string;
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return null;
    }

    static unsafe LayoutKey Read(uint scan, nint hkl)
    {
        uint vk = MapVirtualKeyExW(scan, 3, hkl);   // MAPVK_VSC_TO_VK_EX
        if (vk == 0)
            return new("", "");
        return new(Char(vk, scan, hkl, shift: false), Char(vk, scan, hkl, shift: true));
    }

    static unsafe string Char(uint vk, uint scan, nint hkl, bool shift)
    {
        byte* state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        if (shift)
            state[0x10] = state[0xA0] = 0x80;
        char* buf = stackalloc char[8];
        // flag 4: leave the system's keyboard state alone (no stuck dead keys)
        int n = ToUnicodeEx(vk, scan, state, buf, 8, 4, hkl);
        if (n < 0)
            n = 1;   // a dead key (like ^ on French keyboards): show and type its own character
        var s = new string(buf, 0, Math.Clamp(n, 0, 8));
        return s.Any(char.IsControl) ? "" : s;
    }
}
