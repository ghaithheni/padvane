using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Padvane.Core;

namespace Padvane.App;

/// <summary>The guided first-run tour: six things to try with the controller, ticked off as they happen.</summary>
public partial class MainWindow
{
    static readonly string[] TourSteps = ["move", "click", "scroll", "keyboard", "radial", "pause"];

    Grid? tourLayer;
    StackPanel? tourRows;
    TextBlock? tourTitle, tourSub;
    Button? tourFinish;
    readonly HashSet<string> tourDone = [];
    bool tourActive, tourSawPause;

    public bool TourActive => tourActive;

    (string Title, string Detail) TourText(string step)
    {
        string profile = rowsProfile;
        var map = cfg.Mapping(profile, app.Status.AppProfile);
        string Btn(string action, string fallback) =>
            map.FirstOrDefault(kv => kv.Value == action).Key is { } id ? Actions.ShortLabel(profile, id, style) : fallback;
        var (move, scroll) = cfg.SwapSticks ? ("right", "left") : ("left", "right");
        return step switch
        {
            "move" => ("Move the cursor", $"Push the {move} stick."),
            "click" => ("Click something", $"Press {Btn("left_click", "your click button")}. Hold it to drag."),
            "scroll" => ("Scroll a page", $"Push the {scroll} stick up or down."),
            "keyboard" => ("Type something", $"Press {Btn("keyboard", "the keyboard button")} for the controller keyboard; press it again to close it."),
            "radial" => ("Open the quick menu", $"Hold {Btn("radial_menu", "the quick-menu button")}, point the stick at an action, let go."),
            _ => ("Pause for gaming", $"Press {Btn("toggle", "your pause button")}, then press it again to resume."),
        };
    }

    public void StartTour()
    {
        tourDone.Clear();
        tourSawPause = false;
        tourActive = true;
        if (tourLayer is null)
            BuildTour();
        tourTitle!.Text = "Quick tour";
        tourFinish!.Visibility = Visibility.Collapsed;
        RefreshTour();
        tourLayer!.Visibility = Visibility.Visible;
    }

    void BuildTour()
    {
        tourLayer = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), Margin = new Thickness(-18) };   // cover the window margin too
        Grid.SetRowSpan(tourLayer, 3);
        var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(26, 20, 26, 20), Width = 540, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        card.SetResourceReference(Border.BorderBrushProperty, "Accent");
        var stack = new StackPanel();
        var head = new DockPanel();
        var skip = new Button { Content = "Skip", Style = (Style)FindResource("LinkBtn"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        skip.SetResourceReference(Control.ForegroundProperty, "Muted");
        skip.Click += (_, _) => CloseTour();
        DockPanel.SetDock(skip, Dock.Right);
        head.Children.Add(skip);
        tourTitle = new TextBlock { FontSize = 19, FontWeight = FontWeights.SemiBold };
        head.Children.Add(tourTitle);
        stack.Children.Add(head);
        tourSub = new TextBlock { Style = (Style)FindResource("Small"), FontSize = 13, Margin = new Thickness(0, 4, 0, 16) };
        stack.Children.Add(tourSub);
        tourRows = new StackPanel();
        stack.Children.Add(tourRows);
        tourFinish = Btn("Finish", CloseTour, primary: true);
        tourFinish.HorizontalAlignment = HorizontalAlignment.Right;
        tourFinish.Margin = new Thickness(0, 16, 0, 0);
        stack.Children.Add(tourFinish);
        card.Child = stack;
        tourLayer.Children.Add(card);
        Root.Children.Add(tourLayer);
    }

    void RefreshTour()
    {
        if (tourRows is null)
            return;
        bool all = tourDone.Count == TourSteps.Length;
        tourTitle!.Text = all ? "You're all set!" : "Quick tour";
        tourSub!.Text = all ? "Everything can be changed here any time. Enjoy your new mouse."
            : app.Status.Connected ? "Try each step with your controller - they tick off by themselves."
            : "Plug in your controller, then try each step - they tick off by themselves.";
        tourFinish!.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
        tourRows.Children.Clear();
        for (int i = 0; i < TourSteps.Length; i++)
        {
            string step = TourSteps[i];
            bool done = tourDone.Contains(step);
            var (title, detail) = TourText(step);
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var dot = new Grid { Width = 26, Height = 26, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            var ring = new Ellipse { StrokeThickness = 2 };
            ring.SetResourceReference(Shape.StrokeProperty, done ? "Accent" : "Border");
            if (done)
                ring.SetResourceReference(Shape.FillProperty, "Accent");
            dot.Children.Add(ring);
            var mark = new TextBlock { Text = done ? "" : (i + 1).ToString(), FontSize = done ? 11 : 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (done)
                mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            mark.SetResourceReference(TextBlock.ForegroundProperty, done ? "OnAccent" : "Muted");
            dot.Children.Add(mark);
            row.Children.Add(dot);
            var text = new StackPanel();
            var t = new TextBlock { Text = title, Style = (Style)FindResource("H") };
            if (done)
                t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            text.Children.Add(t);
            text.Children.Add(new TextBlock { Text = detail, Style = (Style)FindResource("Small") });
            row.Children.Add(text);
            tourRows.Children.Add(row);
        }
    }

    public void TourMark(string step)
    {
        if (!tourActive || !tourDone.Add(step))
            return;
        RefreshTour();
    }

    /// <summary>Called with every live reading while the window is open.</summary>
    void TourWatch(LiveState live, EngineStatus st)
    {
        if (!tourActive || !st.Connected)
            return;
        bool effective = st.Enabled && !st.AutoPaused;
        if (!effective)
        {
            tourSawPause = true;
            return;
        }
        if (tourSawPause)
            TourMark("pause");
        double dz = cfg.Deadzone / 100.0;
        var (moveX, moveY, scrollY) = cfg.SwapSticks ? (live.RX, live.RY, live.LY) : (live.LX, live.LY, live.RY);
        if (Math.Sqrt(moveX * moveX + moveY * moveY) > dz + 0.1)
            TourMark("move");
        if (Math.Abs(scrollY) > dz + 0.1)
            TourMark("scroll");
        var map = cfg.Mapping(rowsProfile, st.AppProfile);
        if (map.Any(kv => kv.Value == "left_click" && live.Pressed(kv.Key)))
            TourMark("click");
    }

    void CloseTour()
    {
        tourActive = false;
        if (tourLayer is not null)
            tourLayer.Visibility = Visibility.Collapsed;
        if (!cfg.Onboarded)
        {
            cfg.Onboarded = true;
            app.SaveSoon();
        }
    }
}
