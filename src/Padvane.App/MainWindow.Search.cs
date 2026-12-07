using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Padvane.Core;

namespace Padvane.App;

/// <summary>Finding a setting by name (Ctrl+F), and the keyboard shortcuts for the pages.</summary>
public partial class MainWindow
{
    sealed record SearchItem(string Title, string Detail, string Page, FrameworkElement? Target, string Words);

    readonly List<SearchItem> searchIndex = [];
    string buildingPage = "";
    TextBox? searchBox;
    Popup? searchPopup;
    ListBox? searchList;

    // everyday words people type for a setting that is named differently
    static readonly Dictionary<string, string> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Cursor speed"] = "sensitivity dpi fast slow mouse pointer",
        ["Support Padvane"] = "donate donation tip coffee ko-fi kofi paypal money thanks",
        ["Stick deadzone"] = "drift drifting dead zone moves on its own",
        ["Scroll speed"] = "wheel scrolling",
        ["Theme"] = "dark mode light mode night colours colors",
        ["Accent colour"] = "color colour highlight",
        ["Text size"] = "font bigger larger zoom scale accessibility",
        ["Vibration"] = "rumble haptics shake",
        ["Start with Windows"] = "startup boot login autostart",
        ["Run with admin rights"] = "administrator elevated task manager uac",
        ["Show controller overlay"] = "stream obs on screen display",
        ["On-screen notifications"] = "toast popups messages",
        ["Invert scroll direction"] = "reverse natural scrolling",
        ["Swap sticks"] = "left right switch sticks",
    };

    /// <summary>Adds one setting to the search, while the page it is on is being built.</summary>
    void Index(string title, string? detail, FrameworkElement? target)
    {
        if (buildingPage.Length == 0)
            return;
        searchIndex.Add(new SearchItem(title, detail ?? "", buildingPage, target,
                                       $"{title} {detail} {Synonyms.GetValueOrDefault(title)}".ToLowerInvariant()));
    }

    void BuildSearch()
    {
        var host = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        searchBox = new TextBox { Padding = new Thickness(32, 0, 30, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProps(searchBox, "Search settings");
        var glyph = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var hint = new TextBlock { Text = "Search settings", Margin = new Thickness(33, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var keys = new TextBlock { Text = "Ctrl+F", FontSize = 11.5, Margin = new Thickness(0, 0, 10, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        keys.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        host.Children.Add(searchBox);
        host.Children.Add(glyph);
        host.Children.Add(hint);
        host.Children.Add(keys);
        void Hints() => hint.Visibility = keys.Visibility = searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        searchList = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxHeight = 380, Focusable = true };
        ScrollViewer.SetHorizontalScrollBarVisibility(searchList, ScrollBarVisibility.Disabled);
        searchList.ItemContainerStyle = ResultStyle();
        var card = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(6), BorderThickness = new Thickness(1), Child = searchList, Width = 380 };
        card.SetResourceReference(Border.BackgroundProperty, "Tile");
        card.SetResourceReference(Border.BorderBrushProperty, "Border");
        searchPopup = new Popup { PlacementTarget = searchBox, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true, Child = card };

        searchBox.TextChanged += (_, _) => { Hints(); RunSearch(); };
        searchBox.GotKeyboardFocus += (_, _) => { if (searchBox.Text.Length > 0) RunSearch(); };
        searchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { searchBox.Clear(); searchPopup.IsOpen = false; Page.Focus(); e.Handled = true; }
            else if (e.Key == Key.Down && searchList.Items.Count > 0) { searchList.SelectedIndex = 0; ((ListBoxItem)searchList.ItemContainerGenerator.ContainerFromIndex(0))?.Focus(); e.Handled = true; }
            else if (e.Key == Key.Enter && searchList.Items.Count > 0) { Go((SearchItem)((FrameworkElement)searchList.Items[0]).Tag); e.Handled = true; }
        };
        searchList.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && searchList.SelectedItem is FrameworkElement { Tag: SearchItem it }) { Go(it); e.Handled = true; }
            else if (e.Key == Key.Escape) { searchPopup.IsOpen = false; searchBox.Focus(); e.Handled = true; }
            else if (e.Key == Key.Up && searchList.SelectedIndex == 0) { searchBox.Focus(); e.Handled = true; }
        };
        searchList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(searchList, d) is ListBoxItem { Content: FrameworkElement { Tag: SearchItem it } })
                Go(it);
        };

        TabBar.Children.Insert(0, host);
    }

    Style ResultStyle()
    {
        var st = new Style(typeof(ListBoxItem));
        st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
        st.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
        st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Text")));
        var tpl = new ControlTemplate(typeof(ListBoxItem));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        tpl.VisualTree = bd;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("TileHover"), "bd"));
        var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBg"), "bd"));
        tpl.Triggers.Add(hover);
        tpl.Triggers.Add(sel);
        st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
        return st;
    }

    IEnumerable<SearchItem> AllSearchItems()
    {
        foreach (var t in Tabs.Where(t => t.Name != "Home"))
            yield return new SearchItem(t.Title, t.Sub, t.Name, null, $"{t.Title} {t.Sub}".ToLowerInvariant());
        foreach (var item in searchIndex)
            yield return item;
        // the buttons, by name and by what they do now
        string profile = view.Profile ?? "xinput";
        var map = cfg.Mapping(profile, null);
        foreach (var (id, (row, _)) in rows)
        {
            string name = Actions.ButtonLabel(profile, id, style), act = Actions.Label.GetValueOrDefault(map.GetValueOrDefault(id, "none"), "");
            yield return new SearchItem($"{name} button", act, "Buttons", row, $"{name} button {act} {id}".ToLowerInvariant());
        }
    }

    void RunSearch()
    {
        if (searchBox is null || searchList is null || searchPopup is null)
            return;
        var words = searchBox.Text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        searchList.Items.Clear();
        if (words.Length == 0)
        {
            searchPopup.IsOpen = false;
            return;
        }
        var hits = AllSearchItems()
            .Where(i => words.All(i.Words.Contains))
            .OrderBy(i => i.Title.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : i.Title.Contains(words[0], StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(i => i.Target is null ? 1 : 0)
            .DistinctBy(i => (i.Title, i.Page))
            .Take(8)
            .ToList();
        if (hits.Count == 0)
        {
            var none = new TextBlock { Text = $"No setting matches \"{searchBox.Text.Trim()}\". Try another word, like speed, vibration or startup.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 8, 10, 8), Style = (Style)FindResource("Small") };
            searchList.Items.Add(new ListBoxItem { Content = none, IsEnabled = false });
        }
        foreach (var h in hits)
        {
            var line = new StackPanel { Tag = h };
            var title = new TextBlock { Text = h.Title, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            line.Children.Add(title);
            string where = h.Page == h.Title ? "Go to this page" : h.Page;
            var sub = new TextBlock { Text = h.Detail.Length > 0 && h.Page != h.Title ? $"{where}  ·  {h.Detail}" : where, Style = (Style)FindResource("Small"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
            line.Children.Add(sub);
            searchList.Items.Add(line);
        }
        searchPopup.IsOpen = true;
    }

    /// <summary>Opens the setting's page, scrolls to it and marks it for a moment.</summary>
    void Go(SearchItem item)
    {
        if (searchPopup is not null)
            searchPopup.IsOpen = false;
        searchBox?.Clear();
        ShowTab(item.Page);
        if (item.Target is not { } target)
            return;
        Dispatcher.BeginInvoke(() =>
        {
            target.BringIntoView();
            if (target is Border b)
            {
                b.SetResourceReference(Border.BackgroundProperty, "AccentBg");
                var back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
                back.Tick += (_, _) => { back.Stop(); b.SetResourceReference(Border.BackgroundProperty, "Tile"); };
                back.Start();
            }
            if (FirstFocusable(target) is { } f)
                f.Focus();
        }, DispatcherPriority.Loaded);
    }

    static UIElement? FirstFocusable(DependencyObject d)
    {
        if (d is Control { Focusable: true, IsEnabled: true } c && c is not ScrollViewer)
            return c;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FirstFocusable(VisualTreeHelper.GetChild(d, i)) is { } f)
                return f;
        return null;
    }

#if DEBUG
    /// <summary>Development only: the results card for a query, laid out off-screen without opening the pop-up.</summary>
    internal FrameworkElement SearchPreview(string query)
    {
        searchBox!.Text = query;
        searchPopup!.IsOpen = false;
        var card = (FrameworkElement)searchPopup.Child;
        searchPopup.Child = null;
        previewCard = card;
        card.Measure(new Size(card.Width, double.PositiveInfinity));
        card.Arrange(new Rect(card.DesiredSize));
        card.UpdateLayout();
        return card;
    }

    FrameworkElement? previewCard;

    /// <summary>Development only: presses a button for a preview ("resetall", "undo").</summary>
    internal void PreviewAction(string what)
    {
        if (what == "connected")
        {
            app.PreviewConnected();
            return;
        }
        if (what.StartsWith("drift=", StringComparison.Ordinal))   // a finished check with these resting positions
        {
            var v = what[6..].Split(',').Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var d = new DriftCheck();
            for (int i = 0; i < 90; i++)
                d.Add(v[0], v[1], v[2], v[3]);
            driftResult = d.Finish();
            ShowDrift();
            return;
        }
        if (what.StartsWith("type=", StringComparison.Ordinal))
        {
            searchBox!.Text = what[5..];
            searchBox.Focus();
            searchBox.CaretIndex = searchBox.Text.Length;
            searchPopup!.IsOpen = false;
            return;
        }
        if (what == "resetall")
            ResetAll();
        else if (what == "undo")
            SnackUndo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Log.Info($"preview action {what}: speed {cfg.Speed}");
    }

    internal void EndSearchPreview()
    {
        if (previewCard is null)
            return;
        searchPopup!.Child = previewCard;
        previewCard = null;
        searchBox!.Clear();
    }
#endif

    /// <summary>Ctrl+F searches, Ctrl+1..7 opens a page.</summary>
    void OnShortcut(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
            return;
        if (e.Key == Key.F && searchBox is not null)
        {
            searchBox.Focus();
            searchBox.SelectAll();
            e.Handled = true;
            return;
        }
        int n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (n >= 0 && n < Tabs.Length)
        {
            ShowTab(Tabs[n].Name);
            e.Handled = true;
        }
    }
}
