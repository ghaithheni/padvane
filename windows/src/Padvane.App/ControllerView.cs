using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Padvane.Core;

namespace Padvane.App;

/// <summary>Picture of the controller: lights up live, hover a button to see what it does, click to change it.</summary>
internal sealed class ControllerView : Canvas
{
    sealed record Element(Shape Shape, TextBlock? Text, string? Id, Point? Center);

    readonly Dictionary<string, Element> elements = [];
    readonly HashSet<string> lit = [];
    public string? Profile { get; private set; }
    public string PadStyle { get; private set; } = "xbox";
    string? highlighted;
    public string? Hovered { get; private set; }
    public event Action? HoverChanged;
    public event Action<string>? ButtonClicked;

    public ControllerView()
    {
        Width = 300;
        Height = 200;
        ClipToBounds = false;
    }

    /// <summary>Draws the controller. <paramref name="ids"/> adds the extra buttons it has (home, share, touchpad).</summary>
    public void Build(string profile, string style = "xbox", IReadOnlyCollection<string>? ids = null)
    {
        Children.Clear();
        elements.Clear();
        lit.Clear();
        highlighted = null;
        Profile = profile;
        PadStyle = style;
        bool xinput = profile == "xinput";
        bool Has(string id) => ids?.Contains(id) == true;
        bool touchpad = xinput && Has("Touchpad");
        var emap = xinput
            ? new Dictionary<string, string> { ["A"] = "A", ["B"] = "B", ["X"] = "X", ["Y"] = "Y", ["L"] = "LB", ["R"] = "RB", ["ZL"] = "LT", ["ZR"] = "RT", ["minus"] = "Back", ["plus"] = "Start", ["LS"] = "LS", ["RS"] = "RS", ["home"] = "Guide", ["capture"] = "Misc", ["touchpad"] = "Touchpad" }
            : new Dictionary<string, string> { ["B"] = "1", ["A"] = "2", ["Y"] = "3", ["X"] = "4", ["L"] = "5", ["R"] = "6", ["ZL"] = "7", ["ZR"] = "8", ["minus"] = "9", ["plus"] = "10", ["LS"] = "11", ["RS"] = "12", ["home"] = "13", ["capture"] = "14" };
        foreach (var d in new[] { "Up", "Down", "Left", "Right" })
            emap[d] = d;
        var names = (xinput ? style : "nintendo") switch
        {
            "playstation" => new Dictionary<string, string> { ["L"] = "L1", ["R"] = "R1", ["ZL"] = "L2", ["ZR"] = "R2", ["minus"] = "Share", ["plus"] = "Opt" },
            "nintendo" => new Dictionary<string, string> { ["L"] = "L", ["R"] = "R", ["ZL"] = "ZL", ["ZR"] = "ZR", ["minus"] = "−", ["plus"] = "+" },
            _ => new Dictionary<string, string> { ["L"] = "LB", ["R"] = "RB", ["ZL"] = "LT", ["ZR"] = "RT", ["minus"] = "Back", ["plus"] = "Start" },
        };

        foreach (var (el, (x1, y1, x2, y2)) in new Dictionary<string, (double, double, double, double)>
                 { ["ZL"] = (44, 6, 100, 22), ["ZR"] = (200, 6, 256, 22), ["L"] = (46, 24, 112, 42), ["R"] = (188, 24, 254, 42) })
        {
            var shape = Box(x1, y1, x2, y2, 7);
            Add(el, emap.GetValueOrDefault(el), shape, Label(names[el], (x1 + x2) / 2, (y1 + y2) / 2 - (el is "L" or "R" ? 2 : 0), 9));
        }

        var body = new System.Windows.Shapes.Path { Data = SmoothClosed([(70, 40), (150, 36), (230, 40), (268, 52), (286, 90), (292, 150), (284, 186), (262, 196),
            (240, 184), (214, 150), (150, 146), (86, 150), (60, 184), (38, 196), (16, 186), (8, 150), (14, 90), (32, 52)]), StrokeThickness = 2 };
        body.SetResourceReference(Shape.FillProperty, "Body");
        body.SetResourceReference(Shape.StrokeProperty, "Border");
        Children.Add(body);

        foreach (var (el, (cx, cy)) in new Dictionary<string, (double, double)> { ["LS"] = (78, 88), ["RS"] = (188, 128) })
        {
            var ring = new Ellipse { Width = 42, Height = 42, StrokeThickness = 2 };
            ring.SetResourceReference(Shape.FillProperty, "Deep");
            ring.SetResourceReference(Shape.StrokeProperty, "Border");
            Place(ring, cx - 21, cy - 21);
            Children.Add(ring);
            var dot = new Ellipse { Width = 22, Height = 22, StrokeThickness = 1 };
            Place(dot, cx - 11, cy - 11);
            Add(el, emap.GetValueOrDefault(el), dot, null, new Point(cx, cy));
        }

        var hub = new Rectangle { Width = 12, Height = 12 };
        hub.SetResourceReference(Shape.FillProperty, "Panel2");
        Place(hub, 106, 122);
        Children.Add(hub);
        foreach (var (el, (x1, y1, x2, y2)) in new Dictionary<string, (double, double, double, double)>
                 { ["Up"] = (106, 108, 118, 122), ["Down"] = (106, 134, 118, 148), ["Left"] = (92, 122, 106, 134), ["Right"] = (118, 122, 132, 134) })
            Add(el, el, Box(x1, y1, x2, y2, 1.5), null);

        (double, double) top = (222, 70), right = (240, 88), bottom = (222, 106), left = (204, 88);
        var face = xinput
            ? new Dictionary<string, (double, double)> { ["Y"] = top, ["B"] = right, ["A"] = bottom, ["X"] = left }
            : new Dictionary<string, (double, double)> { ["X"] = top, ["A"] = right, ["B"] = bottom, ["Y"] = left };
        // what is printed on the face buttons (ours are named by position: A = bottom)
        var faceText = !xinput ? null : style switch
        {
            "playstation" => new Dictionary<string, string> { ["A"] = "✕", ["B"] = "○", ["X"] = "□", ["Y"] = "△" },
            "nintendo" => new Dictionary<string, string> { ["A"] = "B", ["B"] = "A", ["X"] = "Y", ["Y"] = "X" },
            _ => null,
        };
        foreach (var (el, (cx, cy)) in face)
        {
            var shape = new Ellipse { Width = 18, Height = 18 };
            Place(shape, cx - 9, cy - 9);
            Add(el, emap.GetValueOrDefault(el), shape, Label(faceText?.GetValueOrDefault(el) ?? el, cx, cy, 10));
        }

        var small = touchpad
            ? new Dictionary<string, (double, double, double, double)> { ["minus"] = (96, 50, 118, 62), ["plus"] = (182, 50, 204, 62) }
            : new Dictionary<string, (double, double, double, double)> { ["minus"] = (120, 60, 140, 72), ["plus"] = (160, 60, 180, 72) };
        foreach (var (el, (bx1, y1, bx2, y2)) in small)
        {
            double x1 = xinput && !touchpad ? bx1 - 8 : bx1, x2 = xinput && !touchpad ? bx2 + 8 : bx2;
            bool symbol = names[el].Length == 1;
            Add(el, emap.GetValueOrDefault(el), Box(x1, y1, x2, y2, 6), Label(names[el], (x1 + x2) / 2, (y1 + y2) / 2, symbol ? 10 : touchpad ? 6.5 : 7.5));
        }
        if (xinput)
        {
            if (touchpad)
                Add("touchpad", "Touchpad", Box(124, 44, 176, 78, 6), null);
            if (Has("Guide"))
            {
                var home = new Ellipse { Width = 16, Height = 16 };
                Place(home, 142, touchpad ? 86 : 82);
                Add("home", "Guide", home, null);
            }
            if (Has("Misc"))
                Add("capture", "Misc", Box(144, touchpad ? 106 : 102, 156, touchpad ? 112 : 108, 2), null);
        }
        else
        {
            Add("capture", emap["capture"], Box(123, 84, 135, 96, 1.5), null);
            var home = new Ellipse { Width = 14, Height = 14 };
            Place(home, 165, 83);
            Add("home", emap["home"], home, null);
        }
    }

    /// <summary>Where each drawn part sits, in picture coordinates: (part name, button id, centre).</summary>
    public IEnumerable<(string El, string Id, Point Center)> Anchors()
    {
        foreach (var (el, e) in elements)
        {
            if (e.Id is null)
                continue;
            var c = e.Center ?? new Point(GetLeft(e.Shape) + e.Shape.Width / 2, GetTop(e.Shape) + e.Shape.Height / 2);
            yield return (el, e.Id, c);
        }
    }

    /// <summary>Centre of the D-pad.</summary>
    public static Point DpadCenter => new(112, 128);

    /// <summary>Marks one button (or stick, for "LX".."RY") for the button setup.</summary>
    public void Highlight(string? id)
    {
        id = id switch { "LX" or "LY" => "LS", "RX" or "RY" => "RS", _ => id };
        if (highlighted is not null && elements.TryGetValue(highlighted, out var old))
        {
            old.Shape.StrokeThickness = 1;
            old.Shape.SetResourceReference(Shape.StrokeProperty, old.Center is null ? "Border" : "Muted");
            old.Shape.SetResourceReference(Shape.FillProperty, "Panel2");
        }
        highlighted = elements.FirstOrDefault(e => e.Value.Id == id).Key;
        if (highlighted is not null && elements.TryGetValue(highlighted, out var e))
        {
            e.Shape.StrokeThickness = 2.5;
            e.Shape.SetResourceReference(Shape.StrokeProperty, "Accent");
            e.Shape.SetResourceReference(Shape.FillProperty, "AccentBg");
        }
    }

    static void Place(UIElement e, double x, double y)
    {
        SetLeft(e, x);
        SetTop(e, y);
    }

    static Rectangle Box(double x1, double y1, double x2, double y2, double r)
    {
        var rect = new Rectangle { Width = x2 - x1, Height = y2 - y1, RadiusX = r, RadiusY = r };
        Place(rect, x1, y1);
        return rect;
    }

    static TextBlock Label(string text, double cx, double cy, double size)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, IsHitTestVisible = false };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Place(t, cx - t.DesiredSize.Width / 2, cy - t.DesiredSize.Height / 2);
        return t;
    }

    void Add(string el, string? id, Shape shape, TextBlock? text, Point? center = null)
    {
        shape.SetResourceReference(Shape.FillProperty, "Panel2");
        shape.SetResourceReference(Shape.StrokeProperty, center is null ? "Border" : "Muted");
        if (shape.StrokeThickness == 0 || double.IsNaN(shape.StrokeThickness))
            shape.StrokeThickness = 1;
        Children.Add(shape);
        if (text is not null)
            Children.Add(text);
        elements[el] = new Element(shape, text, id, center);
        if (id is null)
            return;
        shape.Cursor = Cursors.Hand;
        shape.MouseEnter += (_, _) => { Hovered = id; HoverChanged?.Invoke(); shape.SetResourceReference(Shape.StrokeProperty, "Accent"); };
        shape.MouseLeave += (_, _) => { Hovered = null; HoverChanged?.Invoke(); shape.SetResourceReference(Shape.StrokeProperty, center is null ? "Border" : "Muted"); };
        shape.MouseLeftButtonUp += (_, _) => ButtonClicked?.Invoke(id);
    }

    public void Refresh(LiveState live, bool effective, double deadzone, bool swapSticks)
    {
        foreach (var (el, e) in elements)
        {
            bool on = e.Id is not null && live.Pressed(e.Id);
            if (on != lit.Contains(el))
            {
                if (on) lit.Add(el); else lit.Remove(el);
                e.Shape.SetResourceReference(Shape.FillProperty, on ? "Accent" : "Panel2");
                e.Text?.SetResourceReference(TextBlock.ForegroundProperty, on ? "OnAccent" : "Muted");
            }
        }
        if (live.HasTriggers)   // analog triggers fill up gradually as they are squeezed
        {
            foreach (var (el, v) in new[] { ("ZL", live.LT), ("ZR", live.RT) })
            {
                if (!elements.TryGetValue(el, out var e) || lit.Contains(el))
                    continue;
                if (v > 0.04)
                    e.Shape.Fill = new SolidColorBrush(Theme.Blend(Theme.C("Panel2"), Theme.AccentColor, Math.Min(1, v) * 0.8));
                else
                    e.Shape.SetResourceReference(Shape.FillProperty, "Panel2");
            }
        }
        var (l, r) = ((live.LX, live.LY), (live.RX, live.RY));
        if (swapSticks)
            (l, r) = (r, l);   // the picture shows the physical sticks
        foreach (var (el, (sx, sy)) in new[] { ("LS", l), ("RS", r) })
        {
            if (!elements.TryGetValue(el, out var e) || e.Center is not { } c)
                continue;
            double x = Math.Clamp(sx, -1, 1), y = Math.Clamp(sy, -1, 1);
            Place(e.Shape, c.X + x * 10 - 11, c.Y - y * 10 - 11);
            if (lit.Contains(el))
                continue;
            bool tilted = Math.Sqrt(x * x + y * y) > deadzone;
            e.Shape.SetResourceReference(Shape.FillProperty, tilted ? (effective ? "AccentBg" : "WarnBg") : "Panel2");
            if (Hovered != e.Id)
                e.Shape.SetResourceReference(Shape.StrokeProperty, tilted ? (effective ? "Accent" : "Warn") : "Muted");
        }
    }

    /// <summary>A smooth closed curve through the points (Catmull-Rom turned into Bézier segments).</summary>
    static Geometry SmoothClosed((double X, double Y)[] pts)
    {
        var fig = new PathFigure { StartPoint = new Point(pts[0].X, pts[0].Y), IsClosed = true };
        int n = pts.Length;
        for (int i = 0; i < n; i++)
        {
            var p0 = pts[(i - 1 + n) % n]; var p1 = pts[i]; var p2 = pts[(i + 1) % n]; var p3 = pts[(i + 2) % n];
            fig.Segments.Add(new BezierSegment(
                new Point(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6),
                new Point(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6),
                new Point(p2.X, p2.Y), true));
        }
        var g = new PathGeometry([fig]);
        g.Freeze();
        return g;
    }
}
