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
        var acc = Theme.Parse(Theme.Accents.FirstOrDefault(a => a.Name == app.Cfg.Accent).Dark ?? Theme.Accents[0].Dark);
        icons["on"] = Render(32, Drawing.Color.FromArgb(acc.R, acc.G, acc.B));
        icons["paused"] = Render(32, Drawing.Color.FromArgb(251, 191, 36));
        icons["off"] = Render(32, Drawing.Color.FromArgb(138, 146, 166));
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

    // ---- the controller icon, drawn in code (same shape as the app icon) ----
    static bool InPad(double u, double v)
    {
        static bool RRect(double u, double v, double cx, double cy, double hw, double hh, double r)
        {
            double qx = Math.Max(Math.Abs(u - cx) - (hw - r), 0), qy = Math.Max(Math.Abs(v - cy) - (hh - r), 0);
            return qx * qx + qy * qy <= r * r;
        }
        static bool Circ(double u, double v, double cx, double cy, double r) => (u - cx) * (u - cx) + (v - cy) * (v - cy) <= r * r;
        return RRect(u, v, 0.5, 0.47, 0.44, 0.20, 0.18) || Circ(u, v, 0.25, 0.64, 0.19) || Circ(u, v, 0.75, 0.64, 0.19);
    }

    static bool InDetail(double u, double v)
    {
        if ((Math.Abs(u - 0.28) < 0.035 && Math.Abs(v - 0.47) < 0.11) || (Math.Abs(u - 0.28) < 0.11 && Math.Abs(v - 0.47) < 0.035))
            return true;
        foreach (var (cx, cy) in new[] { (0.72, 0.38), (0.72, 0.56), (0.63, 0.47), (0.81, 0.47) })
            if ((u - cx) * (u - cx) + (v - cy) * (v - cy) <= 0.045 * 0.045)
                return true;
        return false;
    }

    static Drawing.Icon Render(int size, Drawing.Color color)
    {
        const int ss = 4;
        using var bmp = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int body = 0, det = 0;
            for (int sy = 0; sy < ss; sy++)
            for (int sx = 0; sx < ss; sx++)
            {
                double u = (x + (sx + 0.5) / ss) / size, v = (y + (sy + 0.5) / ss) / size;
                if (!InPad(u, v)) continue;
                if (InDetail(u, v)) det++; else body++;
            }
            int tot = body + det;
            if (tot == 0) continue;
            int Mix(int c, int dark) => (int)Math.Round((c * body + dark * det) / (double)tot);
            bmp.SetPixel(x, y, Drawing.Color.FromArgb(255 * tot / (ss * ss), Mix(color.R, 14), Mix(color.G, 16), Mix(color.B, 20)));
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
