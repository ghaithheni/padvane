using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Padvane.Core;

namespace Padvane.App;

/// <summary>The notice bar under the header, and the admin-rights and start-up switches behind it.</summary>
public partial class MainWindow
{
    readonly HashSet<string> closedNotices = [];   // closed with the X: not shown again until the app restarts
    string? noticeKind;
    bool steamSeen;
    readonly DispatcherTimer steamTimer = new() { Interval = TimeSpan.FromSeconds(10) };

    void InitNotices()
    {
        NoticeClose.Click += (_, _) => HideNotice(remember: true);
        steamTimer.Tick += (_, _) => CheckSteam();
        steamTimer.Start();
        Dispatcher.BeginInvoke(CheckSteam, DispatcherPriority.ApplicationIdle);
    }

    public void ShowNotice(string kind, string text, bool warn, params (string Label, Action Click, bool Primary)[] actions)
    {
        if (closedNotices.Contains(kind))
            return;
        noticeKind = kind;
        NoticeBar.SetResourceReference(Border.BackgroundProperty, warn ? "WarnBg" : "AccentBg");
        NoticeIcon.Text = warn ? "" : "";
        NoticeIcon.SetResourceReference(TextBlock.ForegroundProperty, warn ? "Warn" : "Accent");
        NoticeText.Text = text;
        NoticeActions.Children.Clear();
        foreach (var (label, click, primary) in actions)
        {
            var b = Btn(label, click, primary);
            b.Padding = new Thickness(12, 4, 12, 4);
            b.Margin = new Thickness(6, 0, 0, 0);
            NoticeActions.Children.Add(b);
        }
        NoticeBar.Visibility = Visibility.Visible;
    }

    public void HideNotice(bool remember = false, string? only = null)
    {
        if (only is not null && noticeKind != only)
            return;
        if (remember && noticeKind is not null)
            closedNotices.Add(noticeKind);
        noticeKind = null;
        NoticeBar.Visibility = Visibility.Collapsed;
    }

    // ---- Steam: its own controller support can turn the controller into a mouse too, doubling every move and click
    void CheckSteam()
    {
        if (steamSeen || !cfg.SteamWarning || !app.Status.Connected || noticeKind is not null)
            return;
        if (Process.GetProcessesByName("steam").Length == 0)
            return;
        steamSeen = true;
        Log.Info("Steam is running (it can turn the controller into a mouse as well)");
        ShowNotice("steam",
            "Steam is running. If the cursor moves too fast or clicks twice, Steam is controlling the mouse too: in Steam, open Settings > Controller and turn off Steam Input for your controller.",
            warn: true, ("Don't show again", () => { cfg.SteamWarning = false; app.SaveSoon(); HideNotice(); }, false));
    }

    // ---- admin rights
    TextBlock? adminStatus;
    ToggleButton? adminSwitch, startupSwitch;

    public void AdminHint(string exe)
    {
        if (cfg.AdminMode || AdminRights.Elevated || noticeKind == "update")
            return;
        ShowNotice("admin",
            $"{(exe.Length > 0 ? exe : "A window")} runs as administrator, so Windows blocks controller clicks and typing in it. Turn on admin rights to control every window.",
            warn: true, ("Turn on admin rights", () => SetAdminMode(true), true));
    }

    void AdminSection(Panel p)
    {
        Section(p, "Admin rights");
        adminStatus = Note(p, "");
        adminSwitch = SwitchRow(p, "Run with admin rights",
            "Windows blocks normal apps from clicking or typing in windows that run as administrator (Task Manager, installers, some settings). With this on, the controller works everywhere. Windows asks for permission once.",
            () => cfg.AdminMode, SetAdminMode);
        RefreshAdminStatus();
    }

    void RefreshAdminStatus()
    {
        if (adminStatus is null)
            return;
        (string text, string color) = AdminRights.Elevated
            ? ("●  Running with admin rights - every window can be controlled.", "Accent")
            : cfg.AdminMode
            ? ("●  Admin rights are on, but this copy started without them. Quit it from the tray and start it again.", "Warn")
            : ("●  Running with normal rights - windows that run as administrator (like Task Manager) can't be controlled.", "Muted");
        adminStatus.Text = text;
        adminStatus.SetResourceReference(TextBlock.ForegroundProperty, color);
    }

    bool adminBusy;

    async void SetAdminMode(bool on)
    {
        if (adminBusy)
        {
            if (adminSwitch is not null) adminSwitch.IsChecked = cfg.AdminMode;
            return;
        }
        adminBusy = true;
        try { await ChangeAdminMode(on); }
        finally { adminBusy = false; }
    }

    async Task ChangeAdminMode(bool on)
    {
        if (on == cfg.AdminMode && (on ? AdminRights.Elevated : !AdminRights.Elevated))
        {
            if (adminSwitch is not null) adminSwitch.IsChecked = on;
            return;
        }
        if (on)
        {
            app.Notify("Confirm the Windows prompt to allow admin rights", Tone.Info, important: true);
            bool? ok = await Task.Run(AdminRights.CreateTask);
            if (ok != true)
            {
                if (adminSwitch is not null) adminSwitch.IsChecked = false;
                app.Notify("Admin rights not turned on" + (ok is null ? " - the prompt was cancelled" : ""), Tone.Off, important: true);
                return;
            }
            cfg.AdminMode = true;
            TryStartup(false);   // from now on the task starts the app at sign-in
            app.SaveSoon();
            Log.Info("admin rights turned on");
            if (adminSwitch is not null) adminSwitch.IsChecked = true;
            HideNotice(only: "admin");
            if (!AdminRights.Elevated)
            {
                app.Notify("Restarting with admin rights…", Tone.Info, important: true);
                RestartSoon(() => AdminRights.StartTask(show: true));
            }
        }
        else
        {
            bool? ok = await Task.Run(AdminRights.DeleteTask);
            if (ok != true)
            {
                if (adminSwitch is not null) adminSwitch.IsChecked = true;
                app.Notify("Admin rights not turned off" + (ok is null ? " - the prompt was cancelled" : ""), Tone.Off, important: true);
                return;
            }
            cfg.AdminMode = false;
            if (cfg.StartWithWindows)
                TryStartup(true);
            app.SaveSoon();
            Log.Info("admin rights turned off");
            if (AdminRights.Elevated)
            {
                app.Notify("Restarting without admin rights…", Tone.Info, important: true);
                RestartSoon(AdminRights.StartNormal);
            }
        }
        RefreshAdminStatus();
    }

    void RestartSoon(Action next)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        t.Tick += (_, _) => { t.Stop(); app.Restart(next); };
        t.Start();
    }

    void SetStartWithWindows(bool on)
    {
        cfg.StartWithWindows = on;
        // with admin rights on, the task starts the app at sign-in and checks this setting
        TryStartup(on && !(cfg.AdminMode && AdminRights.TaskExists()));
    }

    void TryStartup(bool on)
    {
        try { Startup.Set(on); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Info($"couldn't change the start-up entry: {e.Message}");
        }
    }
}
