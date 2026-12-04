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

    // ---- the pointer icon, drawn in code (same shape as the app icon: windows/tools/make_icon.py) ----
    static readonly (double X, double Y)[] Pointer =
        [(0.30, 0.14), (0.30, 0.80), (0.45, 0.665), (0.555, 0.885), (0.655, 0.84), (0.55, 0.62), (0.74, 0.62)];

    static (double U, double V) Unscale(double u, double v, int size)
    {
        double k = size >= 32 ? 1.25 : 1.38;   // the tray has no tile around it, so the pointer fills more of the square
        return ((u - 0.5) / k + 0.52, (v - 0.5) / k + 0.51);
    }

    static bool InPad(double u, double v)
    {
        bool inside = false;   // even-odd rule
        for (int i = 0, j = Pointer.Length - 1; i < Pointer.Length; j = i++)
        {
            var (xi, yi) = Pointer[i];
            var (xj, yj) = Pointer[j];
            if ((yi > v) != (yj > v) && u < (xj - xi) * (v - yi) / (yj - yi) + xi)
                inside = !inside;
        }
        return inside;
    }

    static bool InDetail(double u, double v) =>   // the D-pad cut into the pointer
        (Math.Abs(u - 0.405) < 0.095 && Math.Abs(v - 0.50) < 0.042) || (Math.Abs(u - 0.405) < 0.042 && Math.Abs(v - 0.50) < 0.095);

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
                var (u, v) = Unscale((x + (sx + 0.5) / ss) / size, (y + (sy + 0.5) / ss) / size, size);
                if (!InPad(u, v)) continue;
                if (size >= 24 && InDetail(u, v)) det++; else body++;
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
