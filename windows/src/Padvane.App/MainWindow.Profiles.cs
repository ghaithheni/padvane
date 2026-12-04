using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Padvane.Core;

namespace Padvane.App;

/// <summary>Per-app profiles, the quick menu, and sharing or backing up a setup.</summary>
public partial class MainWindow
{
    // ---------------- which layout the Buttons tab edits ----------------
    string? editProfile;          // null = Default
    ComboBox? editBox;
    TextBlock? mapHint;
    StackPanel? radialPanel;
    bool fillingEditBox;

    void FillEditBox()
    {
        if (editBox is null)
            return;
        if (cfg.FindAppProfile(editProfile) is null)
            editProfile = null;
        fillingEditBox = true;
        editBox.Items.Clear();
        editBox.Items.Add(new ComboBoxItem { Content = "Default", Tag = null });
        foreach (var p in cfg.AppProfiles)
            editBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Id });
        editBox.SelectedIndex = editProfile is null ? 0 : cfg.AppProfiles.FindIndex(p => p.Id == editProfile) + 1;
        fillingEditBox = false;
    }

    UIElement EditProfileBar()
    {
        var bar = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
        var label = new TextBlock { Text = "Layout for", Style = (Style)FindResource("H"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        bar.Children.Add(label);
        editBox = new ComboBox { Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProps(editBox, "Layout for");
        editBox.SelectionChanged += (_, _) =>
        {
            if (fillingEditBox || editBox.SelectedItem is not ComboBoxItem item)
                return;
            editProfile = item.Tag as string;
            RebuildRows();
        };
        bar.Children.Add(editBox);
        FillEditBox();
        return bar;
    }

    void EditButtonsOf(string? id)
    {
        editProfile = id;
        FillEditBox();
        RebuildRows();
        ShowTab("Buttons");
    }

    void RebuildRows() => BuildRows(rowsProfile, rowIds);

    static AppProfile Clone(AppProfile p) => new()
    {
        Id = p.Id, Name = p.Name, Apps = [.. p.Apps],
        Buttons = p.Buttons.ToDictionary(kv => kv.Key, kv => new Dictionary<string, string>(kv.Value)),
    };

    /// <summary>Lists the engine reads are replaced, never changed in place.</summary>
    void ChangeProfile(string id, Action<AppProfile> change)
    {
        cfg.AppProfiles = cfg.AppProfiles.Select(p =>
        {
            if (p.Id != id)
                return p;
            var c = Clone(p);
            change(c);
            return c;
        }).ToList();
        cfg.Touch();
        app.SaveSoon();
    }

#if DEBUG
    internal void OpenTab(string name, string? profileIndex)
    {
        if (int.TryParse(profileIndex, out int i) && i < cfg.AppProfiles.Count)
            (selProfile, editProfile) = (cfg.AppProfiles[i].Id, cfg.AppProfiles[i].Id);
        FillEditBox();
        RebuildRows();
        var at = name.Split('@');
        ShowTab(at[0]);
        if (at.Length > 1 && Page.Content is ScrollViewer sv)
        {
            sv.UpdateLayout();
            sv.ScrollToVerticalOffset(double.Parse(at[1], System.Globalization.CultureInfo.InvariantCulture));
            sv.UpdateLayout();
        }
    }
#endif

    // ---------------- quick menu ----------------
    void BuildRadial()
    {
        var p = radialPanel!;
        p.Children.Clear();
        Section(p, "Quick menu");
        Note(p, "Shared by all profiles. Hold the quick-menu button, point the stick at a slot, let go.");
        for (int i = 0; i < 8; i++)
        {
            int slot = i;
            var glyph = new TextBlock { FontSize = 16, Width = 30, VerticalAlignment = VerticalAlignment.Center };
            glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            var combo = Combo(Actions.RadialSlots[slot]);
            foreach (var (act, text) in Actions.OneShot)
                combo.Items.Add(new ComboBoxItem { Content = text, Tag = act });
            string now = cfg.RadialItems[slot];
            combo.SelectedIndex = Array.FindIndex(Actions.OneShot, a => a.Id == now);
            glyph.Text = QuickMenu.Glyphs.GetValueOrDefault(now, "");
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is not ComboBoxItem { Tag: string act })
                    return;
                var items = cfg.RadialItems.ToList();
                items[slot] = act;
                cfg.RadialItems = items;
                cfg.Touch();
                app.SaveSoon();
                glyph.Text = QuickMenu.Glyphs.GetValueOrDefault(act, "");
            };
            var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(glyph);
            label.Children.Add(new TextBlock { Text = Actions.RadialSlots[slot], FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(MapRow(label, combo));
        }
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        bar.Children.Add(Btn("Reset the quick menu", () =>
        {
            cfg.RadialItems = [.. Actions.DefaultRadial];
            cfg.Touch();
            app.SaveSoon();
            BuildRadial();
        }));
        p.Children.Add(bar);
    }

    /// <summary>A combo box whose list never changes when the mouse wheel scrolls the page over it.</summary>
    ComboBox Combo(string name)
    {
        var combo = new ComboBox { MaxDropDownHeight = 340 };
        AutomationProps(combo, name);
        combo.PreviewMouseWheel += (_, e) =>
        {
            if (combo.IsDropDownOpen)
                return;
            e.Handled = true;
            (combo.Parent as UIElement ?? combo).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        };
        return combo;
    }

    static Border MapRow(UIElement label, ComboBox combo)
    {
        var row = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 6, 5), Margin = new Thickness(0, 1, 0, 1) };
        row.SetResourceReference(Border.BackgroundProperty, "Panel");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        Grid.SetColumn(combo, 1);
        grid.Children.Add(label);
        grid.Children.Add(combo);
        row.Child = grid;
        return row;
    }

    // ---------------- Profiles tab ----------------
    StackPanel? profList, profDetail;
    string? selProfile, shownActive;

    FrameworkElement BuildProfiles()
    {
        var outer = new DockPanel();
        var intro = new TextBlock
        {
            Text = "Give apps their own button layout. It switches automatically when the app is in front.",
            Style = (Style)FindResource("Small"), Margin = new Thickness(0, 6, 0, 12),
        };
        DockPanel.SetDock(intro, Dock.Top);
        outer.Children.Add(intro);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        profList = new StackPanel { Margin = new Thickness(0, 0, 12, 8) };
        var left = new ScrollViewer { Content = profList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var line = new Border();
        line.SetResourceReference(Border.BackgroundProperty, "Border");
        Grid.SetColumn(line, 1);
        var right = Scroll(out var detail);
        detail.Margin = new Thickness(18, 0, 12, 8);
        profDetail = detail;
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(line);
        grid.Children.Add(right);
        outer.Children.Add(grid);
        return outer;
    }

    void RefreshProfiles()
    {
        RefreshProfileList();
        ProfileDetails();
    }

    void RefreshProfileList()
    {
        if (profList is null)
            return;
        if (cfg.FindAppProfile(selProfile) is null)
            selProfile = null;
        var st = app.Status;
        shownActive = st.Connected ? st.AppProfile : null;
        profList.Children.Clear();
        var entries = new List<(string? Id, string Name, string Sub)> { (null, "Default", "Everywhere else") };
        entries.AddRange(cfg.AppProfiles.Select(p => ((string?)p.Id, p.Name, p.Apps.Count == 1 ? "1 app" : $"{p.Apps.Count} apps")));
        foreach (var (id, name, sub) in entries)
        {
            bool on = id == selProfile;
            var row = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand, BorderThickness = new Thickness(3, 0, 0, 0) };
            row.SetResourceReference(Border.BackgroundProperty, on ? "Panel2" : "Panel");
            row.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Panel");
            var text = new StackPanel { Margin = new Thickness(10, 6, 8, 6) };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("H"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 130 });
            if (id is not null && id == shownActive)
            {
                var use = new TextBlock { Text = "  ●  in use", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                use.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                head.Children.Add(use);
            }
            text.Children.Add(head);
            text.Children.Add(new TextBlock { Text = sub, Style = (Style)FindResource("Small") });
            row.Child = text;
            row.MouseLeftButtonUp += (_, _) =>
            {
                selProfile = id;
                RefreshProfiles();
            };
            profList.Children.Add(row);
        }
        var section = Section(profList, "New profile");
        section.Margin = new Thickness(0, 18, 0, 6);
        foreach (var t in Actions.ProfileTemplates)
        {
            var b = Btn("+  " + t.Name, () => NewProfile(t.Name));
            b.Margin = new Thickness(0, 2, 0, 2);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            profList.Children.Add(b);
        }
        var import = Btn("Import from file…", ImportFile);
        import.Margin = new Thickness(0, 10, 0, 2);
        profList.Children.Add(import);
    }

    void NewProfile(string template)
    {
        var t = Actions.ProfileTemplates.First(x => x.Name == template);
        var p = new AppProfile
        {
            Id = SettingsStore.NewId(),
            Name = ProfileFiles.UniqueName(template == "Blank" ? "New profile" : template, cfg.AppProfiles.Select(x => x.Name)),
            Apps = [.. t.Apps],
            Buttons = t.Buttons.ToDictionary(kv => kv.Key, kv => new Dictionary<string, string>(kv.Value)),
        };
        cfg.AppProfiles = [.. cfg.AppProfiles, p];
        cfg.Touch();
        app.SaveSoon();
        selProfile = p.Id;
        RefreshProfiles();
        app.Notify($"Created \"{p.Name}\"", Tone.Info, important: true);
    }

    void ProfileDetails()
    {
        var d = profDetail!;
        d.Children.Clear();
        if (cfg.FindAppProfile(selProfile) is not { } p)
        {
            d.Children.Add(new TextBlock { Text = "Default", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            Note(d, "Your normal layout. It's used in every app that doesn't have its own profile.", new Thickness(0, 0, 0, 14));
            d.Children.Add(Row(Btn("Edit Default buttons", () => EditButtonsOf(null), primary: true),
                               Btn("Export to a file…", () => Export(ProfileFiles.Default(cfg, App.DisplayVersion), "Default layout"))));
            Note(d, "Tip: start from the Browser or Video player template on the left - they come with handy buttons for tabs and playback.",
                 new Thickness(0, 18, 0, 0));
            return;
        }

        Section(d, "Name").Margin = new Thickness(0, 0, 0, 6);
        var name = new TextBox { Text = p.Name, MaxLength = 60 };
        AutomationProps(name, "Profile name");
        name.TextChanged += (_, _) =>
        {
            string n = name.Text.Trim();
            if (n.Length > 0 && n != cfg.FindAppProfile(p.Id)?.Name)
            {
                ChangeProfile(p.Id, x => x.Name = n);
                RefreshProfileList();
            }
        };
        d.Children.Add(name);

        Section(d, "Apps that use this profile");
        var chips = new WrapPanel();
        if (p.Apps.Count == 0)
            Note(chips, "No apps yet - add one below.");
        foreach (var exe in p.Apps)
        {
            var chip = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 6, 4), Margin = new Thickness(0, 0, 6, 6) };
            chip.SetResourceReference(Border.BackgroundProperty, "Panel2");
            var inner = new StackPanel { Orientation = Orientation.Horizontal };
            inner.Children.Add(new TextBlock { Text = exe, VerticalAlignment = VerticalAlignment.Center });
            var x = new Button { Content = "", Style = (Style)FindResource("LinkBtn"), Margin = new Thickness(8, 0, 0, 0), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Remove" };
            x.SetResourceReference(Control.FontFamilyProperty, "IconFont");
            x.SetResourceReference(Control.ForegroundProperty, "Muted");
            AutomationProps(x, "Remove " + exe);
            x.Click += (_, _) =>
            {
                ChangeProfile(p.Id, pr => pr.Apps.Remove(exe));
                RefreshProfiles();
            };
            inner.Children.Add(x);
            chip.Child = inner;
            chips.Children.Add(chip);
        }
        d.Children.Add(chips);

        var pick = Btn("Add a running app…", () => { });
        pick.HorizontalAlignment = HorizontalAlignment.Left;
        pick.Margin = new Thickness(0, 4, 0, 8);
        pick.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = pick, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var apps = Padvane.Core.Windows.WindowsDesktop.RunningApps();
            foreach (var (exe, title) in apps)
            {
                var item = new MenuItem { Header = $"{exe}   -   {(title.Length > 40 ? title[..40] + "…" : title)}" };
                item.Click += (_, _) => AddApp(p.Id, exe);
                menu.Items.Add(item);
            }
            if (apps.Count == 0)
                menu.Items.Add(new MenuItem { Header = "No other apps are open", IsEnabled = false });
            menu.IsOpen = true;
        };
        d.Children.Add(pick);
        Note(d, "Or type the program's name, like spotify.exe:");
        var typed = new TextBox();
        AutomationProps(typed, "Program name");
        void AddTyped()
        {
            string exe = typed.Text.Trim().ToLowerInvariant();
            if (exe.Length == 0 || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return;
            AddApp(p.Id, exe.EndsWith(".exe", StringComparison.Ordinal) ? exe : exe + ".exe");
        }
        typed.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddTyped(); };
        var add = Btn("Add", AddTyped);
        add.Margin = new Thickness(8, 0, 0, 0);
        var typedRow = new DockPanel { MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Stretch };
        DockPanel.SetDock(add, Dock.Right);
        typedRow.Children.Add(add);
        typedRow.Children.Add(typed);
        d.Children.Add(typedRow);

        Section(d, "Button changes");
        var changes = p.Buttons.GetValueOrDefault(rowsProfile) ?? [];
        if (changes.Count == 0)
            Note(d, "Same as Default for now.");
        foreach (var (bid, act) in changes.Take(6))
            Note(d, $"{Actions.ShortLabel(rowsProfile, bid, style)}  →  {Actions.ShortAction(act)}", new Thickness(0, 0, 0, 2));
        if (changes.Count > 6)
            Note(d, $"…and {changes.Count - 6} more");

        var del = Btn("Delete profile", () => { });
        del.SetResourceReference(Control.ForegroundProperty, "Danger");
        bool armed = false;
        var disarm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        disarm.Tick += (_, _) => { disarm.Stop(); armed = false; del.Content = "Delete profile"; };
        del.Click += (_, _) =>
        {
            if (!armed)
            {
                armed = true;
                del.Content = "Click again to delete";
                disarm.Start();
                return;
            }
            disarm.Stop();
            cfg.AppProfiles = cfg.AppProfiles.Where(x => x.Id != p.Id).ToList();
            cfg.Touch();
            app.SaveSoon();
            selProfile = null;
            if (editProfile == p.Id)
            {
                editProfile = null;
                FillEditBox();
                RebuildRows();
            }
            RefreshProfiles();
            app.Notify($"Deleted \"{p.Name}\"", Tone.Info, important: true);
        };
        var bar = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        foreach (var b in new[] { Btn("Edit buttons", () => EditButtonsOf(p.Id), primary: true), del,
                                  Btn("Export to a file…", () => Export(ProfileFiles.Profile(cfg.FindAppProfile(p.Id) ?? p, App.DisplayVersion), cfg.FindAppProfile(p.Id)?.Name ?? p.Name)) })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            bar.Children.Add(b);
        }
        d.Children.Add(bar);
    }

    void AddApp(string id, string exe)
    {
        exe = exe.ToLowerInvariant();
        if (cfg.FindAppProfile(id) is { } p && !p.Apps.Contains(exe))
            ChangeProfile(id, x => x.Apps.Add(exe));
        RefreshProfiles();
    }

    // ---------------- files ----------------
    const string FileFilter = "Padvane file (*.cmprofile)|*.cmprofile|All files|*.*";

    static readonly JsonSerializerOptions FileJson = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    bool Export(JsonObject payload, string name, string title = "Export")
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = title, Filter = FileFilter, FileName = ProfileFiles.FileName(name), DefaultExt = ProfileFiles.Extension, AddExtension = true,
        };
        if (dlg.ShowDialog(this) != true)
            return false;
        try
        {
            File.WriteAllText(dlg.FileName, payload.ToJsonString(FileJson));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            app.Notify($"Couldn't save the file: {e.Message}", Tone.Off, important: true);
            return false;
        }
        app.Notify(title == "Export" ? $"Exported \"{name}\"" : "Settings backed up", Tone.Info, important: true);
        return true;
    }

    void BackupSettings() => Export(ProfileFiles.Backup(cfg, App.DisplayVersion), "Padvane backup", "Back up all settings");

    void ImportFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Import a profile or backup", Filter = FileFilter };
        if (dlg.ShowDialog(this) != true)
            return;
        ImportedFile file;
        try
        {
            if (new FileInfo(dlg.FileName).Length > 2 * 1024 * 1024)
                throw new FormatException("the file is far too big to be a profile");
            file = ProfileFiles.Parse(JsonNode.Parse(File.ReadAllText(dlg.FileName)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            string why = e is JsonException ? "the file is damaged" : e.Message;
            app.Notify($"Can't use that file: {why}", Tone.Off, important: true);
            return;
        }
        switch (file)
        {
            case ImportedProfile { Profile: var p }:
                p.Name = ProfileFiles.UniqueName(p.Name, cfg.AppProfiles.Select(x => x.Name));
                cfg.AppProfiles = [.. cfg.AppProfiles, p];
                cfg.Touch();
                app.SaveSoon();
                selProfile = p.Id;
                ShowTab("Profiles");
                app.Notify($"Imported \"{p.Name}\"", Tone.Info, important: true);
                break;
            case ImportedDefault def:
                if (MessageBox.Show(this, "Replace your Default buttons and quick menu with the ones in this file?", "Import Default layout",
                                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    return;
                cfg.Profiles = def.Buttons;
                if (def.RadialItems is not null)
                    cfg.RadialItems = def.RadialItems;
                cfg.Touch();
                app.SaveSoon();
                editProfile = null;
                rowsKey = null;
                OnStatus(app.Status);
                FillEditBox();
                app.Notify("Default layout imported", Tone.Info, important: true);
                break;
            case ImportedBackup { Settings: var s }:
                if (MessageBox.Show(this, "Replace all your settings and profiles with the ones in this backup?", "Restore backup",
                                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    return;
                ApplySettings(s, ProfileFiles.RestoreKeep);
                app.Engine.Send(new ReloadPadsCommand());   // the backup may hold button setups of its own
                app.Notify("Backup restored", Tone.Info, important: true);
                break;
        }
    }

    /// <summary>Copies every setting from another set, except the ones named (by their file names), and redraws.</summary>
    void ApplySettings(Settings from, IReadOnlyCollection<string> keep)
    {
        foreach (var prop in typeof(Settings).GetProperties())
        {
            if (!prop.CanWrite || prop.GetSetMethod() is null || prop.IsDefined(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false))
                continue;
            if (keep.Contains(SettingsStore.JsonName(prop)))
                continue;
            prop.SetValue(cfg, prop.GetValue(from));
        }
        cfg.Touch();
        Theme.Apply(cfg);
        app.OnAccentChanged();
        ApplyScale();
        app.SaveSoon();
        rowsKey = null;
        editProfile = null;
        BuildPages();
        ShowTab(current);
        OnStatus(app.Status);
    }
}
