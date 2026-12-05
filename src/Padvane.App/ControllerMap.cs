using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Padvane.Core;

namespace Padvane.App;

/// <summary>
/// The Home page's centrepiece: the live controller picture with every button labelled by what it does,
/// so the whole layout reads at a glance. A label lights up with its button; clicking one opens it for editing.
/// </summary>
internal sealed class ControllerMap : Viewbox
{
    const double W = 860, H = 400, S = 1.65;            // canvas size and picture scale
    const double PicX = (W - 300 * S) / 2, PicY = (H - 200 * S) / 2 + 6;
    const double Zone = 178;                           // width of the label columns either side

    sealed record Callout(string Key, string[] Ids, FrameworkElement Label, TextBlock Name, Polyline Line);

    readonly Canvas canvas = new() { Width = W, Height = H };
    readonly ControllerView view;
    readonly List<Callout> callouts = [];
    readonly HashSet<string> lit = [];
    public event Action<string>? ButtonClicked;

    public ControllerMap(ControllerView view)
    {
        this.view = view;
        Stretch = Stretch.Uniform;
        StretchDirection = StretchDirection.Both;
        MaxWidth = W * 1.6;   // grows with a big window, but not without limit
        Child = canvas;
    }

    /// <summary>Redraws the labels for the current picture and button layout.</summary>
    public void Update(Settings cfg, string profile, string style, string? appProfile)
    {
        canvas.Children.Clear();
        callouts.Clear();
        lit.Clear();
        if (view.Parent is Panel old)
            old.Children.Remove(view);
        view.LayoutTransform = new ScaleTransform(S, S);
        Canvas.SetLeft(view, PicX);
        Canvas.SetTop(view, PicY);

        var map = cfg.Mapping(profile, appProfile);
        string Act(string id) => map.GetValueOrDefault(id, "none");
        var anchors = view.Anchors().ToDictionary(a => a.El);
        var left = new List<(string Key, string[] Ids, Point At, string Name, string Action, string? Extra)>();
        var right = new List<(string Key, string[] Ids, Point At, string Name, string Action, string? Extra)>();

        void Simple(List<(string, string[], Point, string, string, string?)> side, string el)
        {
            if (anchors.TryGetValue(el, out var a))
                side.Add((el, [a.Id], a.Center, Actions.ShortLabel(profile, a.Id, style), Actions.ShortAction(Act(a.Id)), null));
        }
        void Stick(List<(string, string[], Point, string, string, string?)> side, string el, bool moves)
        {
            if (!anchors.TryGetValue(el, out var a))
                return;
            string press = Act(a.Id);
            side.Add((el, [a.Id], a.Center, el == "LS" ? "Left stick" : "Right stick", moves ? "Move cursor" : "Scroll",
                      press == "none" ? null : $"Press: {Actions.ShortAction(press)}"));
        }

        Simple(left, "ZL");
        Simple(left, "L");
        Stick(left, "LS", !cfg.SwapSticks);
        string[] pad = ["Up", "Down", "Left", "Right"];
        var padActs = pad.Select(Act).ToArray();
        string padText = padActs.SequenceEqual(["up", "down", "left", "right"]) ? "Arrow keys"
            : string.Join(" / ", padActs.Select(Actions.ShortAction).Distinct());
        left.Add(("dpad", pad, ControllerView.DpadCenter, "D-pad", padText, null));
        Simple(left, "minus");
        foreach (var extra in new[] { "capture", "home", "touchpad" })
            Simple(left, extra);

        Simple(right, "ZR");
        Simple(right, "R");
        // face buttons top to bottom, by where they are drawn
        foreach (var el in new[] { "A", "B", "X", "Y" }.Where(anchors.ContainsKey).OrderBy(e => anchors[e].Center.Y).ThenBy(e => anchors[e].Center.X))
            Simple(right, el);
        Simple(right, "plus");
        Stick(right, "RS", cfg.SwapSticks);

        Place(left, onLeft: true);
        Place(right, onLeft: false);
        canvas.Children.Add(view);   // after the lines, so each line runs in under the picture to its button
    }

    void Place(List<(string Key, string[] Ids, Point At, string Name, string Action, string? Extra)> items, bool onLeft)
    {
        if (items.Count == 0)
            return;
        // each label sits near the height of its button, nudged apart so none overlap
        var built = items.OrderBy(i => i.At.Y).Select(i => (Item: i, Label: MakeLabel(i.Name, i.Action, i.Extra, onLeft, out var name), Name: name)).ToList();
        foreach (var b in built)
            b.Label.Measure(new Size(Zone, double.PositiveInfinity));
        double total = built.Sum(b => b.Label.DesiredSize.Height) + 10 * (built.Count - 1);
        var ys = new double[built.Count];
        double y = 8;
        for (int i = 0; i < built.Count; i++)
        {
            double want = PicY + built[i].Item.At.Y * S - built[i].Label.DesiredSize.Height / 2;
            ys[i] = Math.Max(y, want);
            y = ys[i] + built[i].Label.DesiredSize.Height + 10;
        }
        double over = y - 10 - (H - 8);
        for (int i = built.Count - 1; i >= 0 && over > 0; i--)   // pushed off the bottom: move up again
        {
            double limit = i == built.Count - 1 ? H - 8 - built[i].Label.DesiredSize.Height : ys[i + 1] - 10 - built[i].Label.DesiredSize.Height;
            ys[i] = Math.Min(ys[i], limit);
        }
        for (int i = 0; i < built.Count; i++)
        {
            var (item, label, name) = built[i];
            double lh = label.DesiredSize.Height, lw = label.DesiredSize.Width;
            Canvas.SetLeft(label, onLeft ? Zone - lw : W - Zone);
            Canvas.SetTop(label, ys[i]);
            double ly = ys[i] + 11;   // the first line's middle
            var at = new Point(PicX + item.At.X * S, PicY + item.At.Y * S);
            double start = onLeft ? Zone + 8 : W - Zone - 8, elbow = onLeft ? Zone + 26 : W - Zone - 26;
            var line = new Polyline { StrokeThickness = 1.2, IsHitTestVisible = false, Points = [new(start, ly), new(elbow, ly), at] };
            line.SetResourceReference(Shape.StrokeProperty, "Border");
            canvas.Children.Add(line);
            canvas.Children.Add(label);
            callouts.Add(new Callout(item.Key, item.Ids, label, name, line));
            string first = item.Ids[0];
            label.MouseLeftButtonUp += (_, _) => ButtonClicked?.Invoke(first);
        }
    }

    static FrameworkElement MakeLabel(string button, string action, string? extra, bool onLeft, out TextBlock name)
    {
        bool nothing = action.Length == 0 || action.StartsWith('-');
        var stack = new StackPanel { MaxWidth = Zone, Cursor = Cursors.Hand, Background = Brushes.Transparent };
        name = new TextBlock { Text = button, FontSize = 12.5, FontWeight = FontWeights.Medium, TextAlignment = onLeft ? TextAlignment.Right : TextAlignment.Left };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var act = new TextBlock
        {
            Text = nothing ? "Nothing" : action, FontSize = 15, FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = onLeft ? TextAlignment.Right : TextAlignment.Left,
        };
        act.SetResourceReference(TextBlock.ForegroundProperty, nothing ? "Muted" : "Text");
        stack.Children.Add(name);
        stack.Children.Add(act);
        if (extra is not null)
        {
            var x = new TextBlock { Text = extra, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = onLeft ? TextAlignment.Right : TextAlignment.Left };
            x.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            stack.Children.Add(x);
        }
        stack.ToolTip = "Click to change it";
        return stack;
    }

    /// <summary>Lights the labels of the buttons being pressed (and sticks being pushed).</summary>
    public void Refresh(LiveState live, double deadzone, bool swapSticks)
    {
        foreach (var c in callouts)
        {
            bool on = c.Ids.Any(live.Pressed);
            if (!on && c.Key is "LS" or "RS")
            {
                var (x, y) = (c.Key == "LS") != swapSticks ? (live.LX, live.LY) : (live.RX, live.RY);
                on = Math.Sqrt(x * x + y * y) > deadzone;
            }
            if (on == lit.Contains(c.Key))
                continue;
            if (on) lit.Add(c.Key); else lit.Remove(c.Key);
            c.Name.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "Muted");
            c.Line.SetResourceReference(Shape.StrokeProperty, on ? "Accent" : "Border");
        }
    }
}
