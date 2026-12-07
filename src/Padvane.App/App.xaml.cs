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
    public static string DisplayVersion => Version.Replace("-beta", " Beta").Replace('-', ' ');
    public static new App Current => (App)Application.Current;

    Mutex? mutex;
    EventWaitHandle? showSignal;
    volatile bool exiting;
    /// <summary>The app is quitting (or Windows is signing out): windows must close for real.</summary>
    public bool Exiting => exiting;

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        Log.Info($"Windows is {(e.ReasonSessionEnding == ReasonSessionEnding.Shutdown ? "shutting down" : "signing out")}");
        Quit();   // saves settings and lets every window close
    }
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    Tray? tray;
    Toast? toast;
    MainWindow? window;
    readonly WindowsDesktop desktop = new();
    QuickMenu? quickMenu;
    ControllerKeyboard? keyboard;
    CursorRing? ring;
    Crosshair? crosshair;
    PadOverlay? padOverlay;

    public Settings Cfg { get; private set; } = null!;
    public Engine Engine { get; private set; } = null!;
    public EngineStatus Status { get; private set; } = new(false, "", null, [], true, false, null, false, null, null);
    public event Action<EngineStatus>? StatusChanged;
    public event Action<string>? Captured;
    public event Action<string>? DetailsReady;
    public const string IssuesUrl = "https://github.com/ghaithheni/padvane/issues";
    public const string KofiUrl = "https://ko-fi.com/nova_thegoat";
    public const string CoffeeUrl = "https://buymeacoffee.com/ghaithheni";
    public const string PayPalUrl = "https://paypal.me/ghaithheni";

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
        Cfg = SettingsStore.Load(Paths.ConfigFile, Paths.LegacyConfigs());
        bool startHidden = e.Args.Contains("--minimized") || Cfg.StartMinimized || global::Padvane.App.Startup.LaunchedAtSignIn();
        if (e.Args.Contains("--from-task"))
        {
            // started by the admin-rights task: a launcher asked for it, or it's the sign-in trigger
            if (AdminRights.TakeShowRequest())
                startHidden = false;
            else if (!Cfg.StartWithWindows)
            {
                Shutdown();
                return;
            }
            else
                startHidden = true;
        }
        else if (Cfg.AdminMode && AdminRights.SafeLocation && !AdminRights.Elevated && !AlreadyRunning() && AdminRights.TaskStartsThisExe()
                 && AdminRights.StartTask(show: !startHidden))
        {
            Log.Info("started the copy with admin rights");   // hand over: no Windows prompt thanks to the task
            Shutdown();
            return;
        }

        if (!TakeInstanceLock())
        {
            Shutdown();
            return;
        }

        Theme.Apply(Cfg);
        bool taskStartsUs = Cfg.AdminMode && AdminRights.TaskStartsThisExe();
        if (Packaged.IsPackaged)   // the startup task can also be switched in Windows Settings: follow it
            _ = global::Padvane.App.Startup.RefreshAsync().ContinueWith(t => Dispatcher.BeginInvoke(() => { Cfg.StartWithWindows = t.Result; window?.RefreshStartup(); }));
        else if (Cfg.StartWithWindows && !taskStartsUs && !global::Padvane.App.Startup.Enabled)   // the app was moved or renamed: point the entry at this exe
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
        padOverlay = new PadOverlay(this);
        Engine.Start();
        if (Cfg.Overlay)
            Dispatcher.BeginInvoke(padOverlay.TurnOn, DispatcherPriority.ApplicationIdle);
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
                    if (long.TryParse(e.Args[at + 1], System.Globalization.NumberStyles.HexNumber, null, out long hkl))
                        keyboard.PreviewLanguage((nint)hkl);
            }, DispatcherPriority.ApplicationIdle);
#endif
        if (Cfg.AdminMode && Packaged.IsPackaged)
            Cfg.AdminMode = false;   // settings brought over from the installed version; Options explains
        else if (Cfg.AdminMode && !AdminRights.Elevated && !AdminRights.TaskStartsThisExe())
        {
            // installing or moving Padvane removes the old admin task: say so instead of silently running without
            Cfg.AdminMode = false;
            SaveSoon();
            Dispatcher.BeginInvoke(() => Notify("Admin rights were turned off because Padvane was installed or moved. Turn them on again in Options if you need them.", Tone.Info, important: true), DispatcherPriority.ApplicationIdle);
        }
        else if (SettingsStore.Damaged)
            Dispatcher.BeginInvoke(() => Notify("Your settings file was damaged, so Padvane started with the defaults. A copy of the old file is in the settings folder.", Tone.Off, important: true), DispatcherPriority.ApplicationIdle);
        else if (startHidden)
            Dispatcher.BeginInvoke(() => Notify("Padvane is running in the tray", Tone.Info), DispatcherPriority.ApplicationIdle);
        else
            ShowWindow();
        if (!Cfg.Onboarded)   // first run: a short tour of the controller
            Dispatcher.BeginInvoke(() =>
            {
                ShowWindow();
                window?.StartTour();
            }, DispatcherPriority.ApplicationIdle);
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
        // a copy without admin rights must be able to wake a copy that has them
        var security = new System.Security.AccessControl.EventWaitHandleSecurity();
        security.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            System.Security.AccessControl.EventWaitHandleRights.Synchronize | System.Security.AccessControl.EventWaitHandleRights.Modify,
            System.Security.AccessControl.AccessControlType.Allow));
        showSignal = System.Threading.EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, ShowEventName, out _, security);
        new Thread(() =>
        {
            while (showSignal.WaitOne() && !exiting)
                Dispatcher.BeginInvoke(ShowWindow);
        }) { IsBackground = true, Name = "Show requests" }.Start();
        return true;
    }

    static bool AlreadyRunning()
    {
        try
        {
            if (Mutex.TryOpenExisting(MutexName, out var m))
            {
                m.Dispose();
                return true;
            }
            return false;
        }
        catch (UnauthorizedAccessException)   // it exists, held by a copy with admin rights
        {
            return true;
        }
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

    /// <summary>The see-through controller picture, from the window or the tray menu.</summary>
    public void SetOverlay(bool on)
    {
        Cfg.Overlay = on;
        SaveSoon();
        if (on)
            padOverlay?.TurnOn();
        else
            padOverlay?.TurnOff();
        OverlayChanged?.Invoke();
    }

    public event Action? OverlayChanged;

    public void RefreshOverlay() => padOverlay?.Refresh();

#if DEBUG
    bool rendering;

    /// <summary>Development only: shows a connected Xbox controller, for screenshots.</summary>
    public void PreviewConnected() => Handle(new StatusEvent(new EngineStatus(
        true, "Xbox Wireless Controller", "xinput", Actions.DefaultMappings["xinput"].Keys.Where(k => k != "Touchpad").ToArray(), true, false, null, true, "usb", "wired")));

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
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Bg");   // stands in for Mica off-screen
        Dispatcher.BeginInvoke(async () =>
        {
            foreach (var request in pages)
            {
                string page = request;
                // "Page#1920x1040" renders at that window size (still off-screen)
                string[] sized = page.Split('#');
                if (sized.Length == 2 && sized[1].Split('x') is [var sw, var sh] && double.TryParse(sw, out double ww) && double.TryParse(sh, out double wh))
                    (window.Width, window.Height) = (ww, wh);
                else
                    (window.Width, window.Height) = (1040, 780);
                page = sized[0];
                var parts = page.Split(':');
                FrameworkElement root = window;
                if (parts[0] == "Do" && parts.Length > 1)
                    window.PreviewAction(parts[1]);
                else if (parts[0] == "Search" && parts.Length > 1)
                    root = window.SearchPreview(parts[1]);   // the results card, drawn off-screen
                else if (page == "Overlay")
                {
                    var o = new PadOverlay(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0 };
                    o.Show();
                    o.Rebuild(Status, force: true);
                    o.Opacity = 1;
                    root = o;
                }
                else if (page == "Tour")
                {
                    window.StartTour();
                    window.TourMark("move");
                }
                else
                    window.OpenTab(parts[0], parts.Length > 1 ? parts[1] : null);
                root.UpdateLayout();
                await Task.Delay(400);   // let animations settle
                root.UpdateLayout();
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(root);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                Directory.CreateDirectory(outDir);
                using var f = File.Create(Path.Combine(outDir, request.Replace(':', '_').Replace('@', '_').Replace('#', '_') + ".png"));
                png.Save(f);
                window.EndSearchPreview();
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

    /// <summary>Quits, then runs <paramref name="next"/> once this copy has let go of the single-instance lock.</summary>
    public void Restart(Action next)
    {
        Quit();
        next();
    }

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
        mutex?.Dispose();   // fully gone, so a restarted copy can take it
        mutex = null;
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
                padOverlay?.Rebuild(Status);
                break;
            case ToastEvent t:
                Notify(t.Text, t.Tone, t.Important);
                break;
            case AdminHintEvent a:
                Notify($"{(a.Exe.Length > 0 ? a.Exe : "That window")} runs as administrator - Windows blocks controller input there",
                       Tone.Paused, important: true);
                window?.AdminHint(a.Exe);
                break;
            case CapturedEvent c:
                Captured?.Invoke(c.Button);
                break;
            case RadialEvent r:
                if (r.Action == "open")
                {
                    quickMenu?.Open(r.X, r.Y, r.Items ?? []);
                    window?.TourMark("radial");
                }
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
            window?.TourMark("keyboard");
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
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Info($"couldn't open {path}: {e.Message}");
        }
    }
}
