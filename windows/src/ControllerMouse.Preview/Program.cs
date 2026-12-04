using ControllerMouse.Core;
using ControllerMouse.Core.Windows;

// A console preview of the new engine: controller -> mouse, clicks, scrolling, keys and vibration.
// The window, controller keyboard and quick menu come in the next steps.

Mutex? mutex;
try
{
    // same lock as the Python version, so the two never drive the mouse at the same time
    mutex = new Mutex(true, @"Local\ControllerMouse.SingleInstance", out bool created);
    if (!created)
    {
        Console.WriteLine("Controller Mouse is already running. Quit it from the tray icon first, then start this again.");
        return 1;
    }
}
catch (UnauthorizedAccessException)
{
    Console.WriteLine("Controller Mouse is already running with admin rights. Quit it from the tray icon first.");
    return 1;
}

double seconds = args.Length == 2 && args[0] == "--seconds" && double.TryParse(args[1], out var s) ? s : 0;

Log.Setup(Paths.LogFile);
var settings = SettingsStore.Load(Paths.ConfigFile, Paths.LegacyConfigs());
Log.Info("preview started");

var engine = new Engine(settings, new WindowsDesktop(), new WindowsPads()) { Features = EngineFeatures.None };
engine.Posted += ev =>
{
    string? line = ev switch
    {
        StatusEvent { Status: var st } => st.Connected
            ? $"{st.Kind} [{st.Profile}]  connection: {st.Link ?? "?"}  battery: {st.Battery ?? "-"}  " +
              $"mouse mode: {(st.Enabled && !st.AutoPaused ? "on" : "paused")}" + (st.AppProfile is null ? "" : $"  profile: {st.AppProfile}")
            : "No controller - plug one in",
        ToastEvent t => t.Text,
        AdminHintEvent a => $"{a.Exe} runs as administrator: Windows blocks controller input there",
        _ => null,
    };
    if (line is not null)
        Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {line}");
};

Console.WriteLine($"Controller Mouse {typeof(Engine).Assembly.GetName().Version?.ToString(3)} - new engine preview");
Console.WriteLine("Your settings are used. The keyboard (X) and quick menu (right stick press) aren't in this preview yet.");
Console.WriteLine(seconds > 0 ? $"Running for {seconds} seconds..." : "Press Enter to stop.\n");
engine.Start();
if (seconds > 0)
    Thread.Sleep(TimeSpan.FromSeconds(seconds));
else
    Console.ReadLine();
engine.Stop();
Log.Info("preview stopped");
GC.KeepAlive(mutex);
return 0;
