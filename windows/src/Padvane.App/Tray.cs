using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Padvane.Core;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Padvane.App;

/// <summary>The tray icon (coloured by state) with a menu in the app's own style.</summary>
internal sealed class Tray : IDisposable
{
    readonly App app;
    readonly Forms.NotifyIcon icon;
    readonly Dictionary<string, Drawing.Icon> icons = [];
    readonly Window menuHost;   // a tiny invisible window: the menu needs a focused window to close on outside clicks
    string state = "off";

    public Tray(App app)
    {
        this.app = app;
        LoadIcons();
        icon = new Forms.NotifyIcon { Icon = icons["off"], Text = "Padvane - no controller", Visible = true };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) app.ShowWindow();
            else if (e.Button == Forms.MouseButtons.Right) ShowMenu();
        };
        menuHost = new Window
        {
            Width = 1, Height = 1, WindowStyle = WindowStyle.None, ShowInTaskbar = false, AllowsTransparency = true,
            Opacity = 0, Topmost = true, ResizeMode = ResizeMode.NoResize, Left = -100, Top = -100,
        };
    }

    void LoadIcons()
    {
        foreach (var old in icons.Values)
            old.Dispose();
        icons.Clear();
        icons["on"] = Render(TraySize, Look.Full);
        icons["paused"] = Render(TraySize, Look.Paused);
        icons["off"] = Render(TraySize, Look.Off);
    }

    public void Update(EngineStatus st, Settings cfg, bool reloadIcons = false)
    {
        if (reloadIcons)
            LoadIcons();
        var prof = cfg.FindAppProfile(st.AppProfile);
        string tip;
        if (!st.Connected) (state, tip) = ("off", "Padvane - no controller");
        else if (st.AutoPaused) (state, tip) = ("paused", "Padvane - paused (fullscreen app)");
        else if (st.Enabled) (state, tip) = ("on", "Padvane - active" + (prof is null ? "" : $" ({prof.Name})"));
        else (state, tip) = ("paused", "Padvane - paused");
        if (st.Battery is "low" or "empty")
            tip += $" - battery {st.Battery}";
        icon.Icon = icons[state];
        icon.Text = tip.Length > 120 ? tip[..120] : tip;
    }

    void ShowMenu()
    {
        var st = app.Status;
        bool active = st.Enabled && !st.AutoPaused;
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        MenuItem Item(string text, Action act, bool bold = false)
        {
            var mi = new MenuItem { Header = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
            return mi;
        }
        Item("Open Padvane", app.ShowWindow, bold: true);
        Item(active ? "Pause mouse mode" : "Resume mouse mode", () => app.Engine.Send(new ToggleCommand())).IsEnabled = st.Connected;
        var overlay = Item("Show controller overlay", () => app.SetOverlay(!app.Cfg.Overlay));
        overlay.IsCheckable = true;
        overlay.IsChecked = app.Cfg.Overlay;
        menu.Items.Add(new Separator());
        Item("Quit", app.Quit);

        menuHost.Show();
        NativeMethods.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(menuHost).Handle);
        menu.PlacementTarget = menuHost;
        menu.Closed += (_, _) => menuHost.Hide();
        menu.IsOpen = true;
    }

    // ---- the tray icon: the app's logo, its colour showing the state ----
    /// <summary>The size Windows shows tray icons at on this screen (16 at 100 %), so nothing is blurred by rescaling.</summary>
    static int TraySize => Math.Clamp(System.Windows.Forms.SystemInformation.SmallIconSize.Width, 16, 64);

    enum Look { Full, Paused, Off }

    /// <summary>
    /// Full colour when active; a grey controller that keeps its amber pointer when paused; all grey and faded
    /// with no controller - told apart by colour and brightness, not only by hue.
    /// </summary>
    static Drawing.Icon Render(int size, Look look)
    {
        var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
        using var stream = res.Stream;
        using var source = new Drawing.Icon(stream, size, size);
        using var bmp = new Drawing.Bitmap(source.ToBitmap(), size, size);
        if (look != Look.Full)
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (c.A == 0)
                    continue;
                bool amber = c.R > 180 && c.R - c.B > 90 && c.G > 90;   // the pointer
                if (look == Look.Paused && amber)
                    continue;
                int g = (int)(c.R * 0.3 + c.G * 0.59 + c.B * 0.11);
                int alpha = look == Look.Off ? c.A * 55 / 100 : c.A;
                bmp.SetPixel(x, y, Drawing.Color.FromArgb(alpha, g, g, g));
            }
        nint h = bmp.GetHicon();
        var result = (Drawing.Icon)Drawing.Icon.FromHandle(h).Clone();
        NativeMethods.DestroyIcon(h);
        return result;
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        foreach (var i in icons.Values)
            i.Dispose();
        menuHost.Close();
    }
}
