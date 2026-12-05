using System.Collections.Concurrent;

namespace Padvane.Core;

/// <summary>Whether this copy came from the Microsoft Store (an MSIX package) rather than the installer.</summary>
public static partial class Packaged
{
    [System.Runtime.InteropServices.LibraryImport("kernel32.dll")]
    private static unsafe partial int GetCurrentPackageFamilyName(ref uint length, char* name);

    /// <summary>The package family name, or null when not running from a package.</summary>
    public static readonly string? FamilyName = Read();

    public static bool IsPackaged => FamilyName is not null;

    static unsafe string? Read()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(8))
            return null;
        uint length = 0;
        if (GetCurrentPackageFamilyName(ref length, null) != 122)   // ERROR_INSUFFICIENT_BUFFER; 15700 = not packaged
            return null;
        var buffer = new char[length];
        fixed (char* b = buffer)
            return GetCurrentPackageFamilyName(ref length, b) == 0 ? new string(b, 0, (int)length - 1) : null;
    }
}

public static class Paths
{
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>
    /// The installed version keeps its data in %LOCALAPPDATA%\Padvane. A Store copy uses its package's own
    /// folder, which Windows removes on uninstall (writes to the usual folder would be redirected there anyway,
    /// but under a path Explorer can't show).
    /// </summary>
    public static readonly string DataDir = Packaged.FamilyName is { } family
        ? Path.Combine(Local, "Packages", family, "LocalState")
        : Path.Combine(Local, "Padvane");
    public static readonly string ConfigFile = Path.Combine(DataDir, "settings.json");
    public static readonly string LogFile = Path.Combine(DataDir, "Padvane.log");

    /// <summary>
    /// Settings to import on the first start (the first one found wins): this app's own from before it was renamed
    /// to Padvane, then config.json of the Python version when this build sits inside its folder.
    /// </summary>
    public static IEnumerable<string> LegacyConfigs()
    {
        if (Packaged.IsPackaged)   // a Store copy picks up the settings of the installed version, if any
            yield return Path.Combine(Local, "Padvane", "settings.json");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControllerMouse", "settings.json");
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "controller_mouse.py")))
                yield return Path.Combine(dir.FullName, "config.json");
    }
}

/// <summary>Small log: a file (rotated at 512 KB), the last lines in memory, and counters for the diagnostics report.</summary>
public static class Log
{
    static readonly object Gate = new();
    static StreamWriter? file;
    static readonly Queue<string> RecentLines = new();
    public static readonly ConcurrentDictionary<string, int> Counters = new();

    public static void Setup(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                File.Move(path, path + ".1", overwrite: true);
            var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            lock (Gate)
                file = new StreamWriter(fs) { AutoFlush = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? e = null) =>
        Write("ERROR", e is null ? message : $"{message}\n{e}");

    public static void Count(string name) => Counters.AddOrUpdate(name, 1, (_, n) => n + 1);

    public static IReadOnlyList<string> Recent(int n = 80)
    {
        lock (Gate)
            return RecentLines.Skip(Math.Max(0, RecentLines.Count - n)).ToList();
    }

    static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level,-7} {message}";
        lock (Gate)
        {
            RecentLines.Enqueue(line);
            while (RecentLines.Count > 300)
                RecentLines.Dequeue();
            try { file?.WriteLine(line); }
            catch (IOException) { }
        }
    }
}
