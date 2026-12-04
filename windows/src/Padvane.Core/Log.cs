using System.Collections.Concurrent;

namespace Padvane.Core;

public static class Paths
{
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Padvane");
    public static readonly string ConfigFile = Path.Combine(DataDir, "settings.json");
    public static readonly string LogFile = Path.Combine(DataDir, "Padvane.log");

    /// <summary>
    /// Settings to import on the first start (the first one found wins): this app's own from before it was renamed
    /// to Padvane, then config.json of the Python version when this build sits inside its folder.
    /// </summary>
    public static IEnumerable<string> LegacyConfigs()
    {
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
