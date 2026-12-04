using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ControllerMouse.Core;

namespace ControllerMouse.App;

/// <summary>"Press each button" setup: teaches the app a controller's layout and saves it for that model.</summary>
internal sealed class SetupWindow : Window
{
    static readonly Dictionary<string, string> Prompts = new()
    {
        ["A"] = "Press the BOTTOM button of the four on the right",
        ["B"] = "Press the RIGHT button of the four on the right",
        ["X"] = "Press the LEFT button of the four on the right",
        ["Y"] = "Press the TOP button of the four on the right",
        ["Up"] = "Press UP on the D-pad (the cross on the left)",
        ["Down"] = "Press DOWN on the D-pad",
        ["Left"] = "Press LEFT on the D-pad",
        ["Right"] = "Press RIGHT on the D-pad",
        ["LB"] = "Press the LEFT shoulder button (top edge, front)",
        ["RB"] = "Press the RIGHT shoulder button (top edge, front)",
        ["LT"] = "Squeeze the LEFT trigger (top edge, behind the shoulder button)",
        ["RT"] = "Squeeze the RIGHT trigger",
        ["Back"] = "Press the small button LEFT of the middle (Back, Select, Share or −)",
        ["Start"] = "Press the small button RIGHT of the middle (Start, Menu, Options or +)",
        ["Guide"] = "Press the button in the very middle (logo or Home button)",
        ["LS"] = "Press the LEFT stick down until it clicks",
        ["RS"] = "Press the RIGHT stick down until it clicks",
        ["LX"] = "Push the LEFT stick all the way to the RIGHT, then let go",
        ["LY"] = "Push the LEFT stick all the way DOWN, then let go",
        ["RX"] = "Push the RIGHT stick all the way to the RIGHT, then let go",
        ["RY"] = "Push the RIGHT stick all the way DOWN, then let go",
    };

    readonly App app;
    readonly string guid, name;
    readonly ButtonSetup setup = new();
    readonly ControllerView view = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly TextBlock prompt = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    readonly TextBlock progress = new() { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock feedback = new() { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0), MinHeight = 20 };
    readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
    readonly Border bar = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    bool saved;

    public SetupWindow(App app, EngineStatus st)
    {
        this.app = app;
        guid = st.Guid!;
        int cut = st.Kind.IndexOf("  ·", StringComparison.Ordinal);
        name = cut > 0 ? st.Kind[..cut] : st.Kind;
        Title = "Set up your controller";
        Width = 600;
        Height = 560;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = (FontFamily)app.FindResource("UiFont");
        double scale = Math.Clamp(app.Cfg.UiScale, 1.0, 1.5);

        var root = new StackPanel { Margin = new Thickness(28, 22, 28, 22) };
        if (scale != 1.0)
        {
            root.LayoutTransform = new ScaleTransform(scale, scale);
            Width *= scale;
            Height *= scale;
        }
        root.Children.Add(new TextBlock { Text = $"Set up {name}", FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(new TextBlock
        {
            Text = "Press each button when it's asked for. No such button on your controller? Choose Skip.",
            Style = (Style)app.FindResource("Small"), Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap,
        });
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Child = bar, Margin = new Thickness(0, 0, 0, 12) };
        track.SetResourceReference(Border.BackgroundProperty, "Panel2");
        bar.SetResourceReference(Border.BackgroundProperty, "Accent");
        root.Children.Add(track);

        view.Build("xinput", "xbox", ["Guide"]);
        view.HorizontalAlignment = HorizontalAlignment.Center;
        view.IsHitTestVisible = false;
        root.Children.Add(new Viewbox { Child = view, Height = 200, Margin = new Thickness(0, 4, 0, 14) });
        root.Children.Add(prompt);
        progress.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(progress);
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        root.Children.Add(feedback);
        root.Children.Add(buttons);
        Content = root;

        timer.Tick += (_, _) => Tick();
        app.StatusChanged += OnStatus;
        SourceInitialized += (_, _) => NativeMethods.DarkTitleBar(new WindowInteropHelper(this).Handle, Theme.Dark);
        Loaded += (_, _) =>
        {
            app.Engine.Send(new SetupCommand(true));
            timer.Start();
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            app.StatusChanged -= OnStatus;
            app.Engine.Send(new SetupCommand(false));
        };
        ShowStep();
    }

    Button Btn(string text, Action click, bool primary = false)
    {
        var b = new Button { Content = text, Style = (Style)app.FindResource(primary ? "PrimaryBtn" : "Btn"), Margin = new Thickness(4, 0, 4, 0), MinWidth = 90 };
        b.Click += (_, _) => click();
        return b;
    }

    void ShowStep()
    {
        buttons.Children.Clear();
        bar.Width = Math.Max(4, 544 * setup.Index / (double)ButtonSetup.Steps.Length);
        if (setup.Done)
        {
            ShowSummary();
            return;
        }
        var step = setup.Current;
        view.Highlight(step.Id);
        prompt.Text = Prompts[step.Id];
        progress.Text = $"Step {setup.Index + 1} of {ButtonSetup.Steps.Length}";
        if (setup.Index > 0)
            buttons.Children.Add(Btn("Back", () => { setup.Back(); feedback.Text = ""; ShowStep(); }));
        buttons.Children.Add(Btn("Skip", () => { setup.Skip(); feedback.Text = ""; ShowStep(); }));
        buttons.Children.Add(Btn("Cancel", Close));
    }

    void ShowSummary()
    {
        view.Highlight(null);
        var missing = new List<string>();
        if (setup.BindingOf("LX") is null || setup.BindingOf("LY") is null) missing.Add("the left stick (it moves the cursor)");
        if (setup.BindingOf("A") is null) missing.Add("the bottom button (it clicks)");
        prompt.Text = setup.Bound == 0 ? "Nothing was set" : "All done!";
        progress.Text = setup.Bound == 0
            ? "Every step was skipped, so there's nothing to save."
            : $"{setup.Bound} of {ButtonSetup.Steps.Length} set." + (missing.Count > 0 ? $"  Not set: {string.Join(" and ", missing)}." : "  Save it and try it out.");
        feedback.Text = "";
        buttons.Children.Add(Btn("Start over", () =>
        {
            while (setup.Index > 0)
                setup.Back();
            ShowStep();
        }));
        if (setup.Bound > 0)
            buttons.Children.Add(Btn("Save", Save, primary: true));
        buttons.Children.Add(Btn("Cancel", Close));
    }

    void Tick()
    {
        if (setup.Done)
            return;
        if (app.Engine.Raw is not { } raw)
        {
            feedback.Text = "Waiting for the controller…";
            return;
        }
        if (feedback.Text == "Waiting for the controller…")
            feedback.Text = "";
        var got = setup.Feed(raw);
        if (got is not null)
        {
            feedback.Text = $"✓  Got it ({Describe(got)})";
            app.Engine.Send(new BuzzCommand("tick"));
            ShowStep();
        }
    }

    static string Describe(string binding)
    {
        string b = binding.TrimStart('+', '-').TrimEnd('~');
        return b[0] switch
        {
            'b' => $"button {int.Parse(b[1..]) + 1}",
            'h' => "D-pad",
            _ => $"axis {int.Parse(b[1..]) + 1}",
        };
    }

    void OnStatus(EngineStatus st)
    {
        if (saved || (st.Connected && st.Guid == guid))
            return;
        timer.Stop();
        buttons.Children.Clear();
        view.Highlight(null);
        prompt.Text = "The controller was disconnected";
        progress.Text = "Plug it back in and start the setup again.";
        feedback.Text = "";
        buttons.Children.Add(Btn("Close", Close));
    }

    void Save()
    {
        saved = true;
        var all = new Dictionary<string, string>(app.Cfg.CustomMappings) { [guid] = setup.Mapping(guid, name) };
        app.Cfg.CustomMappings = all;
        app.Cfg.Touch();
        app.SaveSoon();
        app.Engine.Send(new SetupCommand(false));
        app.Engine.Send(new ReloadPadsCommand());
        Log.Info($"button setup saved for {name} ({setup.Bound} inputs)");
        app.Notify("Controller set up - try it out!", Tone.On, important: true);
        Close();
    }
}
