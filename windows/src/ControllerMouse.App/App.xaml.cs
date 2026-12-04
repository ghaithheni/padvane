using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using ControllerMouse.Core;
using ControllerMouse.Core.Windows;

namespace ControllerMouse.App;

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

    public Settings Cfg { get; private set; } = null!;
    public Engine Engine { get; private set; } = null!;
    public EngineStatus Status { get; private set; } = new(false, "", null, [], true, false, null, false, null, null);
    public event Action<EngineStatus>? StatusChanged;
    public event Action<string>? Captured;
    public event Action<string>? DetailsReady;
    public const string IssuesUrl = "https://github.com/ghaithheni/controller-mouse/issues";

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

        if (!TakeInstanceLock())
        {
            Shutdown();
            return;
        }

        Cfg = SettingsStore.Load(Paths.ConfigFile, Paths.LegacyConfigs());
        Theme.Apply(Cfg);
        saveTimer.Tick += (_, _) => SaveNow();

        Engine = new Engine(Cfg, new WindowsDesktop(), new SdlPads()) { Features = EngineFeatures.None };
        Engine.Posted += ev => Dispatcher.BeginInvoke(() => Handle(ev));

        toast = new Toast();
        tray = new Tray(this);
        window = new MainWindow(this);
        Engine.Start();
        Log.Info($"start {Version}, Windows {Environment.OSVersion.Version}, admin rights: {(Environment.IsPrivilegedProcess ? "yes" : "no")}");

        bool hidden = e.Args.Contains("--minimized") || Cfg.StartMinimized;
        if (hidden)
            Dispatcher.BeginInvoke(() => Notify("Controller Mouse is running in the tray", Tone.Info), DispatcherPriority.ApplicationIdle);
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
            case DetailsEvent d:
                DetailsReady?.Invoke(d.Text);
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
