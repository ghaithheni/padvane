using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using ControllerMouse.Core;
using Forms = System.Windows.Forms;

namespace ControllerMouse.App;

/// <summary>A borderless, transparent, always-on-top window that never takes the focus.</summary>
internal abstract class OverlayWindow : Window
{
    protected OverlayWindow(bool clickThrough = true)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        SourceInitialized += (_, _) =>
        {
            NativeMethods.MakeOverlay(Handle, clickThrough);
            HwndSource.FromHwnd(Handle).AddHook((nint h, int msg, nint w, nint l, ref bool handled) =>
            {
                if (msg == 0x0021)   // WM_MOUSEACTIVATE: clicking it must not take the focus from the app being typed in
                {
                    handled = true;
                    return 3;   // MA_NOACTIVATE
                }
                return 0;
            });
        };
    }

    protected nint Handle => new WindowInteropHelper(this).Handle;
    protected static double Scale => Math.Clamp(App.Current.Cfg.UiScale, 1.0, 1.5);

    /// <summary>Shows it (still invisible) so it has a size in pixels.</summary>
    protected void Prepare()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        if (!IsVisible)
            Show();
        UpdateLayout();
    }

    /// <summary>Centres it on a point in screen pixels (correct on mixed-DPI setups), optionally kept inside that screen.</summary>
    protected void CenterOn(int x, int y, bool clamp = true)
    {
        NativeMethods.GetWindowRect(Handle, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top, left = x - w / 2, top = y - h / 2;
        if (clamp)
        {
            var a = Forms.Screen.FromPoint(new System.Drawing.Point(x, y)).WorkingArea;
            left = Math.Clamp(left, a.Left, Math.Max(a.Left, a.Right - w));
            top = Math.Clamp(top, a.Top, Math.Max(a.Top, a.Bottom - h));
        }
        NativeMethods.SetWindowPos(Handle, -1, left, top, 0, 0, 0x0001 | 0x0010);   // NOSIZE | NOACTIVATE
    }

    protected void FadeIn(double to = 0.97, int ms = 110) =>
        BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)));

    protected void FadeOut(int ms = 110)
    {
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms));
        fade.Completed += (_, _) =>
        {
            if (Opacity == 0)
                Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    protected static (int X, int Y) CursorPos()
    {
        NativeMethods.GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    protected static TextBlock Text(string text, double size, string brush, bool icon = false, bool bold = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
        if (icon)
            t.FontFamily = (FontFamily)Application.Current.FindResource("IconFont");
        if (bold)
            t.FontWeight = FontWeights.SemiBold;
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }
}

/// <summary>Quick menu: eight actions around the cursor, picked by pointing the stick.</summary>
internal sealed class QuickMenu : OverlayWindow
{
    public static readonly Dictionary<string, string> Glyphs = new()
    {
        ["keyboard"] = "", ["osk"] = "", ["start_menu"] = "", ["task_view"] = "", ["show_desktop"] = "",
        ["screenshot"] = "", ["close_window"] = "", ["play_pause"] = "", ["mute"] = "",
        ["vol_up"] = "", ["vol_down"] = "", ["next_track"] = "", ["prev_track"] = "",
        ["copy"] = "", ["paste"] = "", ["undo"] = "", ["browser_back"] = "",
        ["browser_forward"] = "", ["enter"] = "", ["escape"] = "", ["find_cursor"] = "",
        ["toggle"] = "", ["alt_tab"] = "", ["zoom_in"] = "", ["zoom_out"] = "",
        ["left_click"] = "", ["right_click"] = "", ["middle_click"] = "", ["double_click"] = "",
        ["backspace"] = "", ["space"] = "", ["tab"] = "",
        ["up"] = "", ["down"] = "", ["left"] = "", ["right"] = "",
        ["new_tab"] = "", ["close_tab"] = "", ["reopen_tab"] = "", ["next_tab"] = "",
        ["prev_tab"] = "", ["refresh"] = "", ["fullscreen"] = "", ["f_key"] = "",
        ["precision"] = "", ["boost"] = "", ["radial_menu"] = "",
    };

    const double Size = 340;
    readonly Canvas canvas = new() { Width = Size, Height = Size };
    IReadOnlyList<string> items = [];
    int selected = -1;

    public QuickMenu()
    {
        Content = new Viewbox { Child = canvas, Width = Size * Scale, Height = Size * Scale };
        Title = "Quick menu";
    }

    public void Open(int x, int y, IReadOnlyList<string> actions)
    {
        items = actions;
        selected = -1;
        Draw();
        Prepare();
        CenterOn(x, y);
        FadeIn(1.0, 90);
    }

    public void Select(int i)
    {
        selected = i;
        if (IsVisible)
            Draw();
    }

    public void Dismiss() => FadeOut(90);

    static Point At(double angle, double r) =>
        new(Size / 2 + Math.Sin(angle * Math.PI / 180) * r, Size / 2 - Math.Cos(angle * Math.PI / 180) * r);

    void Draw()
    {
        canvas.Children.Clear();
        double R = Size / 2 - 4, rIn = R * 0.42;
        var ring = new Ellipse { Width = R * 2, Height = R * 2, StrokeThickness = 2 };
        ring.SetResourceReference(Shape.FillProperty, "Deep");
        ring.SetResourceReference(Shape.StrokeProperty, "Border");
        Canvas.SetLeft(ring, 4);
        Canvas.SetTop(ring, 4);
        canvas.Children.Add(ring);
        for (int i = 0; i < items.Count; i++)
        {
            bool on = i == selected;
            double a = i * 45, r = R - 3;
            var fig = new PathFigure { StartPoint = new Point(Size / 2, Size / 2), IsClosed = true };
            fig.Segments.Add(new LineSegment(At(a - 21, r), true));
            fig.Segments.Add(new ArcSegment(At(a + 21, r), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, true));
            var slice = new System.Windows.Shapes.Path { Data = new PathGeometry([fig]), StrokeThickness = on ? 2 : 0 };
            slice.SetResourceReference(Shape.FillProperty, on ? "AccentBg" : "Panel");
            slice.SetResourceReference(Shape.StrokeProperty, "Accent");
            canvas.Children.Add(slice);
            var icon = Text(Glyphs.GetValueOrDefault(items[i], ""), 22, on ? "Accent" : "Text", icon: true);
            Place(icon, At(a, R * 0.71), 40);
        }
        var hub = new Ellipse { Width = rIn * 2, Height = rIn * 2, StrokeThickness = 2 };
        hub.SetResourceReference(Shape.FillProperty, "Panel2");
        hub.SetResourceReference(Shape.StrokeProperty, "Border");
        Canvas.SetLeft(hub, Size / 2 - rIn);
        Canvas.SetTop(hub, Size / 2 - rIn);
        canvas.Children.Add(hub);
        var title = Text(selected < 0 ? "Quick menu" : Actions.ShortAction(items[selected]), 13, "Text", bold: true);
        title.TextWrapping = TextWrapping.Wrap;
        title.Width = rIn * 1.7;
        Place(title, new Point(Size / 2, Size / 2 - 12), rIn * 1.7);
        var hint = Text(selected < 0 ? "Point the stick,\nthen let go" : "Let go to run", 10, "Muted");
        Place(hint, new Point(Size / 2, Size / 2 + 18), rIn * 1.7);
    }

    void Place(FrameworkElement e, Point center, double width)
    {
        e.Width = width;
        e.Measure(new System.Windows.Size(width, double.PositiveInfinity));
        Canvas.SetLeft(e, center.X - width / 2);
        Canvas.SetTop(e, center.Y - e.DesiredSize.Height / 2);
        canvas.Children.Add(e);
    }
}

/// <summary>A ring that closes in on the mouse cursor so it's easy to spot.</summary>
internal sealed class CursorRing : OverlayWindow
{
    const double Size = 240;
    readonly Ellipse outer = new() { StrokeThickness = 5 }, inner = new() { StrokeThickness = 2 };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    int frame;

    public CursorRing()
    {
        var canvas = new Canvas { Width = Size, Height = Size, Children = { outer, inner } };
        outer.SetResourceReference(Shape.StrokeProperty, "Accent");
        inner.SetResourceReference(Shape.StrokeProperty, "Accent");
        Content = new Viewbox { Child = canvas, Width = Size * Scale, Height = Size * Scale };
        timer.Tick += (_, _) => Frame();
    }

    public void Play()
    {
        frame = 0;
        Prepare();
        timer.Start();
        Frame();
    }

    void Frame()
    {
        const int n = 24;
        var (x, y) = CursorPos();
        CenterOn(x, y, clamp: false);
        double t = frame / (double)n, ease = 1 - Math.Pow(1 - t, 3);
        double r = (Size / 2 - 8) * (1 - ease) + 18 * ease, r2 = r * 0.55;
        Ring(outer, r);
        Ring(inner, r2);
        inner.Visibility = r2 > 10 ? Visibility.Visible : Visibility.Hidden;
        Opacity = t < 0.7 ? 0.95 : Math.Max(0, 0.95 * (1 - (t - 0.7) / 0.3));
        if (++frame > n)
        {
            timer.Stop();
            Hide();
        }
    }

    static void Ring(Ellipse e, double r)
    {
        e.Width = e.Height = r * 2;
        Canvas.SetLeft(e, Size / 2 - r);
        Canvas.SetTop(e, Size / 2 - r);
    }
}

/// <summary>Crosshair that follows the cursor while precision mode is held.</summary>
internal sealed class Crosshair : OverlayWindow
{
    const double Size = 96;
    readonly DispatcherTimer follow = new() { Interval = TimeSpan.FromMilliseconds(10) };
    bool on;

    public Crosshair()
    {
        var canvas = new Canvas { Width = Size, Height = Size };
        double m = Size / 2;
        foreach (var (x1, y1, x2, y2) in new[] { (m, 6.0, m, m - 12), (m, m + 12, m, Size - 6), (6.0, m, m - 12, m), (m + 12, m, Size - 6, m) })
        {
            var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            line.SetResourceReference(Shape.StrokeProperty, "Accent");
            canvas.Children.Add(line);
        }
        var circle = new Ellipse { Width = 40, Height = 40, StrokeThickness = 1.5, StrokeDashArray = [2, 2.5] };
        circle.SetResourceReference(Shape.StrokeProperty, "Accent");
        Canvas.SetLeft(circle, m - 20);
        Canvas.SetTop(circle, m - 20);
        canvas.Children.Add(circle);
        Content = new Viewbox { Child = canvas, Width = Size * Scale, Height = Size * Scale };
        follow.Tick += (_, _) => Follow();
    }

    public void Set(bool show)
    {
        if (show == on)
            return;
        on = show;
        if (show)
        {
            Prepare();
            Follow();
            follow.Start();
            FadeIn(0.9, 90);
        }
        else
        {
            follow.Stop();
            FadeOut(90);
        }
    }

    void Follow()
    {
        var (x, y) = CursorPos();
        CenterOn(x, y, clamp: false);
    }
}
