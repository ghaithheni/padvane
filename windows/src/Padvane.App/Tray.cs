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
        icons["on"] = Render(TraySize, Drawing.Color.FromArgb(acc.R, acc.G, acc.B));
        icons["paused"] = Render(TraySize, Drawing.Color.FromArgb(251, 191, 36));
        icons["off"] = Render(TraySize, Drawing.Color.FromArgb(138, 146, 166));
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

    // ---- the icon shape: a controller with a mouse pointer on its corner (same numbers as windows/tools/make_icon.py) ----
    static readonly (double X, double Y)[] Ptr = MakePointer();

    static (double X, double Y)[] MakePointer()
    {
        (double X, double Y)[] p = [(0.30, 0.14), (0.30, 0.80), (0.45, 0.665), (0.555, 0.885), (0.655, 0.84), (0.55, 0.62), (0.74, 0.62)];
        return p.Select(q => (0.585 + (q.X - 0.30) * 0.62, 0.50 + (q.Y - 0.14) * 0.62)).ToArray();
    }

    static bool InBody(double u, double v)
    {
        double qx = Math.Max(Math.Abs(u - 0.44) - (0.36 - 0.15), 0), qy = Math.Max(Math.Abs(v - 0.40) - (0.17 - 0.15), 0);
        static bool Circ(double u, double v, double cx, double cy, double r) => (u - cx) * (u - cx) + (v - cy) * (v - cy) <= r * r;
        return qx * qx + qy * qy <= 0.15 * 0.15 || Circ(u, v, 0.25, 0.55, 0.155) || Circ(u, v, 0.63, 0.55, 0.155);
    }

    static bool InPointer(double u, double v)
    {
        bool inside = false;   // even-odd rule
        for (int i = 0, j = Ptr.Length - 1; i < Ptr.Length; j = i++)
            if ((Ptr[i].Y > v) != (Ptr[j].Y > v) && u < (Ptr[j].X - Ptr[i].X) * (v - Ptr[i].Y) / (Ptr[j].Y - Ptr[i].Y) + Ptr[i].X)
                inside = !inside;
        return inside;
    }

    static bool NearPointer(double u, double v, double gap)
    {
        for (int i = 0, j = Ptr.Length - 1; i < Ptr.Length; j = i++)
        {
            var (ax, ay) = Ptr[j];
            double dx = Ptr[i].X - ax, dy = Ptr[i].Y - ay;
            double t = Math.Clamp(((u - ax) * dx + (v - ay) * dy) / (dx * dx + dy * dy), 0, 1);
            double ex = u - (ax + t * dx), ey = v - (ay + t * dy);
            if (ex * ex + ey * ey <= gap * gap)
                return true;
        }
        return false;
    }

    static bool InDetail(double u, double v)
    {
        if ((Math.Abs(u - 0.25) < 0.075 && Math.Abs(v - 0.40) < 0.03) || (Math.Abs(u - 0.25) < 0.03 && Math.Abs(v - 0.40) < 0.075))
            return true;
        return (u - 0.585) * (u - 0.585) + (v - 0.355) * (v - 0.355) <= 0.034 * 0.034
               || (u - 0.655) * (u - 0.655) + (v - 0.41) * (v - 0.41) <= 0.034 * 0.034;
    }

    /// <summary>What a point of the icon is: 0 nothing, 1 the shape, 2 a cut-out detail.</summary>
    static int Sample(double x, double y, int size)
    {
        const double k = 1.2;   // no tile in the tray, so the drawing fills the square
        double u = (x - 0.5) / k + 0.5 - 0.035, v = (y - 0.5) / k + 0.5 + 0.075;
        if (InPointer(u, v))
            return 1;
        if (NearPointer(u, v, size >= 32 ? 0.045 : 0.06) || !InBody(u, v))
            return 0;
        return size >= 24 && InDetail(u, v) ? 2 : 1;
    }

    /// <summary>The size Windows shows tray icons at on this screen (16 at 100 %), so nothing is blurred by rescaling.</summary>
    static int TraySize => Math.Clamp(System.Windows.Forms.SystemInformation.SmallIconSize.Width, 16, 64);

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
                int what = Sample((x + (sx + 0.5) / ss) / size, (y + (sy + 0.5) / ss) / size, size);
                if (what == 1) body++;
                else if (what == 2) det++;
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
