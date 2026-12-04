using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Padvane.Core;
using Padvane.Core.Windows;

namespace Padvane.App;

public partial class App : Application
{
    const string MutexName = @"Local\ControllerMouse.SingleInstance";   // shared with the Python version
    const string ShowEventName = @"Local\ControllerMouse.Show";

    public static string Version { get; } =
        (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0")
        .Split('+')[0];
    public static string DisplayVersion => Version.Replace('-', ' ');
    public static new App Current => (App)Application.Current;

    Mutex? mutex;
    EventWaitHandle? showSignal;
    volatile bool exiting;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    Tray? tray;
    Toast? toast;
    MainWindow? window;
    readonly WindowsDesktop desktop = new();
    QuickMenu? quickMenu;
    ControllerKeyboard? keyboard;
    CursorRing? ring;
    Crosshair? crosshair;

    public Settings Cfg { get; private set; } = null!;
    public Engine Engine { get; private set; } = null!;
    public EngineStatus Status { get; private set; } = new(false, "", null, [], true, false, null, false, null, null);
    public event Action<EngineStatus>? StatusChanged;
    public event Action<string>? Captured;
    public event Action<string>? DetailsReady;
    public const string IssuesUrl = "https://github.com/ghaithheni/padvane/issues";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Log.Setup(Paths.LogFile);
        DispatcherUnhandledException += (_, a) =>
        {
            Log.Error("interface error", a.Exception);
            a.Handled = true;
            Notify("Something went wrong - the details were saved to the log", Tone.Off, important: true);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("crash", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            Log.Error("background task error", a.Exception);
            a.SetObserved();
        };

#if DEBUG
        if (Array.IndexOf(e.Args, "--render") is var r and >= 0 && r + 2 < e.Args.Length)
        {
            RenderPages(e.Args[r + 1], e.Args[r + 2], e.Args[(r + 3)..]);
            return;
        }
#endif
        if (!TakeInstanceLock())
        {
            Shutdown();
            return;
        }

        Cfg = SettingsStore.Load(Paths.ConfigFile, Paths.LegacyConfigs());
        Theme.Apply(Cfg);
        if (Cfg.StartWithWindows && !global::Padvane.App.Startup.Enabled)   // the app was moved or renamed: point the entry at this exe
        {
            try { global::Padvane.App.Startup.Set(true); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
        }
        saveTimer.Tick += (_, _) => SaveNow();

        Engine = new Engine(Cfg, desktop, new SdlPads()) { Features = EngineFeatures.All };
        Engine.Posted += ev => Dispatcher.BeginInvoke(() => Handle(ev));

        toast = new Toast();
        quickMenu = new QuickMenu();
        keyboard = new ControllerKeyboard(this, desktop);
        ring = new CursorRing();
        crosshair = new Crosshair();
        tray = new Tray(this);
        window = new MainWindow(this);
        Engine.Start();
        Log.Info($"start {Version}, Windows {Environment.OSVersion.Version}, admin rights: {(Environment.IsPrivilegedProcess ? "yes" : "no")}");

#if DEBUG
        if (e.Args.Contains("--show-overlays"))   // development only: shows the overlays for a look at them
            Dispatcher.BeginInvoke(() =>
            {
                keyboard.ShowKeyboard();
                keyboard.Move(0, 0);
                quickMenu.Open(500, 420, Cfg.RadialItems);
                quickMenu.Select(2);
                int at = Array.IndexOf(e.Args, "--keyboard-lang");
                if (at >= 0 && at + 1 < e.Args.Length)
                    keyboard.PreviewLanguage((nint)Convert.ToInt64(e.Args[at + 1], 16));
            }, DispatcherPriority.ApplicationIdle);
#endif
        bool hidden = e.Args.Contains("--minimized") || Cfg.StartMinimized;
        if (hidden)
            Dispatcher.BeginInvoke(() => Notify("Padvane is running in the tray", Tone.Info), DispatcherPriority.ApplicationIdle);
        else
            ShowWindow();
    }

    /// <summary>One copy at a time. A second start brings the running copy's window to the front instead.</summary>
    bool TakeInstanceLock()
    {
        try
        {
            mutex = new Mutex(true, MutexName, out bool created);
            if (!created)
            {
                AskRunningCopyToShow();
                return false;
            }
        }
        catch (UnauthorizedAccessException)   // the running copy has admin rights
        {
            AskRunningCopyToShow();
            return false;
        }
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() =>
        {
            while (showSignal.WaitOne() && !exiting)
                Dispatcher.BeginInvoke(ShowWindow);
        }) { IsBackground = true, Name = "Show requests" }.Start();
        return true;
    }

    static void AskRunningCopyToShow()
    {
        try
        {
            using var ev = EventWaitHandle.OpenExisting(ShowEventName);
            ev.Set();
        }
        catch (Exception e) when (e is WaitHandleCannotBeOpenedException or UnauthorizedAccessException)
        {
            NativeMethods.ShowPythonVersion();   // the older version is running
        }
    }

    public void ShowWindow() => window?.ShowFront();

#if DEBUG
    bool rendering;

    /// <summary>
    /// Development only: draws pages of the window into PNG files, off-screen and without focus. It uses its own
    /// settings file, no controller and no mouse control, and never takes the single-instance lock, so it can run
    /// next to a working copy without disturbing it. Pages are "Tab" or "Tab:profileIndex".
    /// </summary>
    void RenderPages(string settingsFile, string outDir, string[] pages)
    {
        rendering = true;
        Cfg = SettingsStore.Load(settingsFile);
        Theme.Apply(Cfg);
        Engine = new Engine(Cfg, desktop, new NoPads());
        window = new MainWindow(this)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var page in pages)
            {
                var parts = page.Split(':');
                window.OpenTab(parts[0], parts.Length > 1 ? parts[1] : null);
                window.UpdateLayout();
                Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var root = window;
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(root);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using var f = File.Create(Path.Combine(outDir, page.Replace(':', '_') + ".png"));
                png.Save(f);
            }
            Shutdown();
        }, DispatcherPriority.ApplicationIdle);
    }

    sealed class NoPads : IPadProvider
    {
        public IPad? Find() => null;
        public string? Link() => null;
    }
#endif

    public void Quit()
    {
        if (exiting)
            return;
        exiting = true;
        Log.Info("quit");
        window?.Remember();
        Engine.Stop();
        SaveNow();
        tray?.Dispose();
        showSignal?.Set();
        mutex?.ReleaseMutex();
        Shutdown();
    }

    // ---------------- settings ----------------
    public void SaveSoon()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    void SaveNow()
    {
#if DEBUG
        if (rendering)
            return;
#endif
        saveTimer.Stop();
        SettingsStore.Save(Cfg, Paths.ConfigFile);
    }

    // ---------------- engine events ----------------
    void Handle(EngineEvent ev)
    {
        switch (ev)
        {
            case StatusEvent s:
                Status = s.Status;
                tray?.Update(Status, Cfg);
                StatusChanged?.Invoke(Status);
                break;
            case ToastEvent t:
                Notify(t.Text, t.Tone, t.Important);
                break;
            case AdminHintEvent a:
                Notify($"{(a.Exe.Length > 0 ? a.Exe : "That window")} runs as administrator - Windows blocks controller input there",
                       Tone.Paused, important: true);
                break;
            case CapturedEvent c:
                Captured?.Invoke(c.Button);
                break;
            case RadialEvent r:
                if (r.Action == "open") quickMenu?.Open(r.X, r.Y, r.Items ?? []);
                else if (r.Action == "sel") quickMenu?.Select(r.Selected);
                else quickMenu?.Dismiss();
                break;
            case KeyboardEvent k:
                OnKeyboard(k);
                break;
            case LocateEvent:
                ring?.Play();
                break;
            case PrecisionEvent p:
                crosshair?.Set(p.On && Cfg.Crosshair);
                break;
            case DetailsEvent d:
                DetailsReady?.Invoke(d.Text);
                break;
        }
    }

    void OnKeyboard(KeyboardEvent k)
    {
        if (keyboard is null)
            return;
        if (k.Action == "open")
        {
            keyboard.ShowKeyboard();
            return;
        }
        if (k.Action == "close")
        {
            keyboard.Dismiss();
            return;
        }
        if (!keyboard.IsOpen)
            return;
        switch (k.Action)
        {
            case "move": keyboard.Move(k.Dx, k.Dy); break;
            case "press_down": keyboard.PressDown(); break;
            case "press_up": keyboard.PressUp(); break;
            case "press_repeat": keyboard.PressRepeat(); break;
            default:
                keyboard.Do(k.Action switch { "backspace" => "back", "caret_left" => "left", "caret_right" => "right", var a => a });
                break;
        }
    }

    public void Notify(string text, Tone tone, bool important = false)
    {
        if (Cfg is null || Cfg.Notifications || important)
            toast?.Show(text, tone);
    }

    public void OnAccentChanged() => tray?.Update(Status, Cfg, reloadIcons: true);

    public static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
    }
}
