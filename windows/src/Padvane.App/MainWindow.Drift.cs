using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Padvane.Core;

namespace Padvane.App;

/// <summary>
/// The stick drift check on the Controller page: shows where each stick rests, measures it for a few seconds
/// while nobody touches it, and suggests a deadzone that stops the cursor creeping without making the stick feel dead.
/// </summary>
public partial class MainWindow
{
    const double DriftSeconds = 3, Pad = 132;   // measuring time; size of each stick picture

    sealed class StickPic
    {
        public readonly Canvas Canvas = new() { Width = Pad, Height = Pad };
        public readonly Ellipse Zone = new() { StrokeThickness = 1.5, StrokeDashArray = [3, 2.5] };
        public readonly Ellipse Suggest = new() { StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
        public readonly Ellipse Rest = new() { Width = 12, Height = 12, StrokeThickness = 2, Visibility = Visibility.Collapsed };
        public readonly Ellipse Dot = new() { Width = 10, Height = 10 };
    }

    StickPic driftLeft = new(), driftRight = new();
    DriftCheck? driftRun;
    DateTime driftEnds;
    DriftResult? driftResult;
    TextBlock? driftText;
    Button? driftStart;
    WrapPanel? driftActions;

    void BuildDrift(Panel p)
    {
        Section(p, "Stick drift check");
        driftLeft = new StickPic();   // fresh pictures for every rebuild of the page
        driftRight = new StickPic();
        var row = new DockPanel();
        var pics = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 24, 0) };
        pics.Children.Add(StickColumn(driftLeft, "Left stick"));
        pics.Children.Add(StickColumn(driftRight, "Right stick"));
        DockPanel.SetDock(pics, Dock.Left);
        row.Children.Add(pics);

        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        side.Children.Add(new TextBlock { Text = "Cursor moving on its own?", Style = (Style)FindResource("H") });
        driftText = new TextBlock { Style = (Style)FindResource("Small"), Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap };
        side.Children.Add(driftText);
        driftActions = new WrapPanel();
        driftStart = Btn("Check my sticks", StartDrift, primary: true);
        side.Children.Add(driftActions);
        row.Children.Add(side);

        var tile = Tile(row, new Thickness(18, 16, 18, 16));
        Index("Stick drift check", "Cursor moving on its own? Measure your sticks and get the right deadzone", tile);
        p.Children.Add(tile);
        Note(p, "The dashed ring is your deadzone: stick movement inside it is ignored. The amber ring shows where a stick rests on its own.");
        ShowDrift();
    }

    FrameworkElement StickColumn(StickPic pic, string label)
    {
        var col = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        var outer = new Ellipse { Width = Pad, Height = Pad, StrokeThickness = 1.5 };
        outer.SetResourceReference(Shape.StrokeProperty, "Border");
        outer.SetResourceReference(Shape.FillProperty, "Panel");
        var cross = new System.Windows.Shapes.Path { Data = Geometry.Parse($"M {Pad / 2},6 V {Pad - 6} M 6,{Pad / 2} H {Pad - 6}"), StrokeThickness = 1, Opacity = 0.5 };
        cross.SetResourceReference(Shape.StrokeProperty, "Border");
        pic.Zone.SetResourceReference(Shape.StrokeProperty, "Muted");
        pic.Suggest.SetResourceReference(Shape.StrokeProperty, "Accent");
        pic.Rest.SetResourceReference(Shape.StrokeProperty, "Warn");
        pic.Dot.SetResourceReference(Shape.FillProperty, "Accent");
        foreach (var e in new UIElement[] { outer, cross, pic.Zone, pic.Suggest, pic.Rest, pic.Dot })
            pic.Canvas.Children.Add(e);
        col.Children.Add(pic.Canvas);
        var t = new TextBlock { Text = label, Style = (Style)FindResource("Small"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        col.Children.Add(t);
        return col;
    }

    static void Ring(Ellipse e, double fraction)
    {
        double d = Math.Max(4, 2 * (Pad / 2 - 6) * fraction);   // the same scale as the dot
        e.Width = e.Height = d;
        Canvas.SetLeft(e, (Pad - d) / 2);
        Canvas.SetTop(e, (Pad - d) / 2);
    }

    static void Place(Ellipse e, double x, double y)
    {
        double r = Pad / 2 - 6;   // keep the dot inside the circle
        Canvas.SetLeft(e, Pad / 2 + Math.Clamp(x, -1, 1) * r - e.Width / 2);
        Canvas.SetTop(e, Pad / 2 + Math.Clamp(y, -1, 1) * r - e.Height / 2);
    }

    void StartDrift()
    {
        if (!app.Status.Connected)
        {
            app.Notify("Connect a controller first", Tone.Off, important: true);
            return;
        }
        driftRun = new DriftCheck();
        driftResult = null;
        driftEnds = DateTime.UtcNow.AddSeconds(DriftSeconds);
        ShowDrift();
    }

    /// <summary>Called by the live timer while the Controller page is open.</summary>
    void DriftTick(LiveState live)
    {
        if (driftText is null)
            return;
        Place(driftLeft.Dot, live.LX, live.LY);
        Place(driftRight.Dot, live.RX, live.RY);
        if (driftRun is null)
            return;
        driftRun.Add(live.LX, live.LY, live.RX, live.RY);
        if (DateTime.UtcNow < driftEnds)
        {
            driftText.Text = $"Let go of both sticks and keep still…  {Math.Ceiling((driftEnds - DateTime.UtcNow).TotalSeconds):0}";
            return;
        }
        driftResult = driftRun.Finish();
        driftRun = null;
        Log.Info($"drift check: left {driftResult.Left.Drift:0.000}, right {driftResult.Right.Drift:0.000}, suggests {driftResult.Suggested}%{(driftResult.Touched ? ", touched" : "")}");
        ShowDrift();
    }

    void ShowDrift()
    {
        if (driftText is null || driftActions is null || driftStart is null)
            return;
        Ring(driftLeft.Zone, cfg.Deadzone / 100.0);
        Ring(driftRight.Zone, cfg.Deadzone / 100.0);
        driftActions.Children.Clear();
        bool connected = app.Status.Connected;
        driftStart.IsEnabled = connected && driftRun is null;
        driftStart.Content = driftResult is null ? "Check my sticks" : "Check again";

        foreach (var (pic, rest) in new[] { (driftLeft, driftResult?.Left), (driftRight, driftResult?.Right) })
        {
            pic.Rest.Visibility = pic.Suggest.Visibility = rest is null || driftResult!.Touched ? Visibility.Collapsed : Visibility.Visible;
            if (rest is null || driftResult!.Touched)
                continue;
            Place(pic.Rest, rest.X, rest.Y);
            Ring(pic.Suggest, driftResult.Suggested / 100.0);
        }

        if (driftRun is not null)
            return;   // the countdown text is set by the tick
        if (driftResult is not { } r)
        {
            driftText.Text = connected
                ? "Leave your controller on the desk and run a quick check. It measures where each stick rests and suggests the right deadzone."
                : "Connect your controller to check its sticks.";
            driftStart.Style = (Style)FindResource("PrimaryBtn");
            driftActions.Children.Add(driftStart);
            return;
        }

        int cur = cfg.Deadzone, s = r.Suggested;
        string which = r.Left.Drift >= r.Right.Drift ? "left" : "right";
        int worst = (int)Math.Round(r.Worst * 100);
        Button? use = null;
        if (r.Touched)
            driftText.Text = "A stick moved during the check. Put the controller down, keep your thumbs off the sticks and try again.";
        else if (r.Worn)
        {
            driftText.Text = $"Your {which} stick rests {worst}% from the centre. That's more than a deadzone can hide well - the stick is likely worn or dirty. "
                             + $"A {s}% deadzone stops the cursor creeping in the meantime.";
            use = Btn($"Use {s}%", () => SetDeadzone(s), primary: true);
        }
        else if (s > cur)
        {
            driftText.Text = $"Your {which} stick rests {worst}% from the centre, beyond your {cur}% deadzone, so the cursor creeps on its own. {s}% stops it.";
            use = Btn($"Use {s}%", () => SetDeadzone(s), primary: true);
        }
        else if (cur - s >= 6)
        {
            driftText.Text = $"Both sticks rest close to the centre ({worst}% at most). You could lower the deadzone from {cur}% to {s}% so small movements respond sooner.";
            use = Btn($"Use {s}%", () => SetDeadzone(s));
        }
        else
            driftText.Text = $"Both sticks rest close to the centre ({worst}% at most). Your {cur}% deadzone already covers that.";
        if (use is not null)
            driftActions.Children.Add(use);
        driftStart.Margin = new Thickness(0, 0, 8, 0);
        if (use is not null)
            use.Margin = new Thickness(0, 0, 8, 0);
        driftActions.Children.Add(driftStart);
        driftStart.Style = (Style)FindResource(use is not null && use.Style == FindResource("PrimaryBtn") ? "Btn" : "PrimaryBtn");   // one primary action at a time
    }

    void SetDeadzone(int value) => Undoable($"Deadzone set to {value}%", () =>
    {
        cfg.Deadzone = value;
        cfg.Touch();
        app.SaveSoon();
        BuildPages();   // the Movement slider shows the new value
        ShowTab(current);
    });
}
