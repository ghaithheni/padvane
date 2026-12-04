using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Padvane.Core;
using Forms = System.Windows.Forms;

namespace Padvane.App;

/// <summary>
/// A see-through live picture of the controller that floats over everything, for streaming or for learning
/// the buttons. Clicks pass through it; only the app window or the tray menu turns it on and off.
/// </summary>
internal sealed class PadOverlay : OverlayWindow
{
    public static readonly (string Label, string Value)[] Corners = [("Top left", "tl"), ("Top right", "tr"), ("Bottom left", "bl"), ("Bottom right", "br")];
    public static readonly (string Label, string Value, double Scale)[] Sizes = [("Small", "s", 0.75), ("Medium", "m", 1.0), ("Large", "l", 1.35)];

    readonly App app;
    readonly ControllerView view = new() { IsHitTestVisible = false };
    readonly Viewbox box = new() { Stretch = Stretch.Uniform };
    readonly Border card, pill;
    readonly TextBlock caption;
    readonly System.Windows.Shapes.Ellipse dot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };

    string? builtKey;
    ulong prevButtons;
    (string Text, string Color)? pressCaption;
    DateTime captionUntil, lastInput = DateTime.UtcNow, nextTop;
    double shown;   // current opacity, eased towards the target every tick
    bool wanted;

    public PadOverlay(App app)
    {
        this.app = app;
        Title = "Controller overlay";
        box.Child = view;
        caption = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(dot);
        line.Children.Add(caption);
        pill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), Child = line, BorderThickness = new Thickness(1), Visibility = Visibility.Hidden };
        pill.SetResourceReference(Border.BackgroundProperty, "ToastBg");
        pill.SetResourceReference(Border.BorderBrushProperty, "Border");
        var stack = new StackPanel();
        stack.Children.Add(box);
        stack.Children.Add(pill);
        card = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 10), Child = stack, BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        card.SetResourceReference(Border.BorderBrushProperty, "Border");
        Content = card;
        timer.Tick += (_, _) => Tick();
        ApplySize();
    }

    double SizeScale => Sizes.FirstOrDefault(s => s.Value == app.Cfg.OverlaySize).Scale is var k and > 0 ? k : 1.0;

    void ApplySize()
    {
        double k = SizeScale;
        box.Width = 300 * k;
        box.Height = 200 * k;
        caption.FontSize = Math.Max(10, 12 * k);
    }

    public bool IsOn => wanted;

    public void TurnOn()
    {
        wanted = true;
        lastInput = DateTime.UtcNow;
        Rebuild(app.Status, force: true);
        Prepare();
        Place();
        timer.Start();
    }

    public void TurnOff()
    {
        wanted = false;   // the next ticks fade it out, then stop
    }

    /// <summary>Size, corner or theme changed.</summary>
    public void Refresh()
    {
        if (!wanted)
            return;
        ApplySize();
        UpdateLayout();
        Place();
    }

    /// <summary>The controller changed: draw the right picture.</summary>
    public void Rebuild(EngineStatus st, bool force = false)
    {
        string profile = st.Connected ? st.Profile ?? "xinput" : view.Profile ?? "xinput";
        string key = $"{profile}|{st.Style}|{string.Join(",", st.Buttons)}";
        if (!force && key == builtKey)
            return;
        builtKey = key;
        view.Build(profile, st.Connected ? st.Style : view.PadStyle, st.Connected ? st.Buttons : null);
    }

    void Place()
    {
        NativeMethods.GetWindowRect(Handle, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var a = Forms.Screen.PrimaryScreen!.WorkingArea;
        int m = (int)(18 * NativeMethods.DpiScale(Handle));
        string c = app.Cfg.OverlayCorner;
        int x = c is "tl" or "bl" ? a.Left + m : a.Right - w - m;
        int y = c is "tl" or "tr" ? a.Top + m : a.Bottom - h - m;
        NativeMethods.SetWindowPos(Handle, -1, x, y, 0, 0, 0x0001 | 0x0010);   // NOSIZE | NOACTIVATE
    }

    void Tick()
    {
        var cfg = app.Cfg;
        var st = app.Status;
        var live = app.Engine.Live;
        var now = DateTime.UtcNow;
        bool effective = st.Enabled && !st.AutoPaused;
        double dz = cfg.Deadzone / 100.0;
        view.Refresh(live, effective, dz, cfg.SwapSticks);

        bool moved = Math.Sqrt(live.LX * live.LX + live.LY * live.LY) > dz || Math.Sqrt(live.RX * live.RX + live.RY * live.RY) > dz
                     || Math.Max(live.LT, live.RT) > 0.05;
        if (live.Buttons != 0 || moved)
            lastInput = now;

        ulong fresh = live.Buttons & ~prevButtons;
        prevButtons = live.Buttons;
        if (fresh != 0 && cfg.OverlayNames)
        {
            int i = System.Numerics.BitOperations.TrailingZeroCount(fresh);
            if (i < live.Ids.Count)
            {
                string profile = view.Profile ?? "xinput", id = live.Ids[i];
                string act = cfg.Mapping(profile, st.AppProfile).GetValueOrDefault(id, "none");
                pressCaption = ($"{Actions.ShortLabel(profile, id, view.PadStyle)}   ·   {Actions.ShortAction(act)}", act == "none" ? "Muted" : "Accent");
            }
        }
        if (live.Buttons != 0 && pressCaption is not null)
            captionUntil = now.AddSeconds(1);
        (string Text, string Color)? cap = pressCaption is not null && now < captionUntil ? pressCaption
            : !st.Connected ? ("No controller", "Muted")
            : !effective ? ("Mouse paused", "Warn")
            : null;
        pill.Visibility = cap is null ? Visibility.Hidden : Visibility.Visible;
        if (cap is { } c)
        {
            caption.Text = c.Text;
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, c.Color);
        }

        bool idle = cfg.OverlayAutohide && st.Connected && (now - lastInput).TotalSeconds > 4;
        double target = !wanted || idle ? 0 : Math.Clamp(cfg.OverlayOpacity / 100.0, 0.3, 1.0);
        shown = target > shown ? Math.Min(target, shown + 0.15) : Math.Max(target, shown - 0.05);   // quick in, slow out
        Opacity = shown;
        if (!wanted && shown <= 0)
        {
            timer.Stop();
            Hide();
            return;
        }
        if (now >= nextTop)   // stay above windows that made themselves "topmost" after us
        {
            nextTop = now.AddSeconds(2);
            NativeMethods.SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
    }
}
