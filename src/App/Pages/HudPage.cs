using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// HUD colours like EDHM-UI: edit EDHM themes (colours, brightness, modes) and apply them to the game's EDHM-ini
    /// files, import / export EDHM-UI themes, back up and restore the current HUD, and the game's own HUD colour matrix
    /// (works without the mod).
    /// </summary>
    public class HudPage : Page
    {
        private readonly StackPanel setup = new StackPanel { Spacing = 10 };
        private readonly StackPanel themeList = new StackPanel { Spacing = 6 };
        private readonly StackPanel editor = new StackPanel { Spacing = 10 };
        private readonly StackPanel backups = new StackPanel { Spacing = 6 };
        private readonly StackPanel matrix = new StackPanel { Spacing = 10 };
        private readonly TextBlock status = T("", 12.5, Look.Dim, FontWeight.Medium);
        private readonly TextBox search = Input("Filter settings, e.g. shield, radar, text…", null, 260);
        private List<HudTheme> themes = new List<HudTheme>();
        private HudTheme editing;
        private string group;
        private bool dirty;
        private double[][] mat;
        private HudTheme original;
        private Dictionary<string, double> originalValues = new Dictionary<string, double>();
        private Dictionary<string, double> lastValues = new Dictionary<string, double>();
        private readonly List<(HudElement e, double before, double after, DateTime time)> history = new List<(HudElement, double, double, DateTime)>();
        private readonly Dictionary<string, (Border box, Control revert)> rows = new Dictionary<string, (Border, Control)>();
        private readonly HudPreview preview = new HudPreview();
        private readonly Segmented compare = new Segmented(new[] { ("after", "With changes"), ("before", "Before") }, "after", 12);
        private readonly StackPanel changes = new StackPanel { Spacing = 6 };
        private readonly Avalonia.Threading.DispatcherTimer refreshTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        private HudPreviewWindow previewWindow;

        public override string Title => "HUD colours";
        public override string Subtitle => Edhm.Installed ? $"EDHM found in {Edhm.GameFolder}" : "EDHM not found: themes can still be edited, imported and exported";

        public HudPage()
        {
            search.TextChanged += (s, e) => BuildEditor();
            var left = V(16, Card(setup, 20), Card(V(10, CardHeader("Themes", "Yours and EDHM-UI's", Btn("Import…", Import, BtnKind.Soft, "An EDHM-UI theme zip, a ThemeSettings.json or an ini from a theme folder")), themeList), 20));
            refreshTimer.Tick += (s, e) =>
            {
                refreshTimer.Stop();
                UpdatePreview();
                BuildChanges();
            };
            compare.Changed += k => UpdatePreview();
            preview.AreaClicked += g =>
            {
                group = g;
                search.Text = "";
                BuildEditor();
            };
            var previewCard = Card(V(10, CardHeader("Preview", "Approximate: each HUD area in its main colour. Hover an area, click to edit it.", Hz(8, compare, Btn("Window ⧉", OpenPreviewWindow, BtnKind.Soft, "Open a bigger preview that follows your changes"))),
                new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = preview }), 20);
            var right = V(16, previewCard, Card(changes, 20), Card(editor, 20), Card(V(10, CardHeader("Backups", "EDHM-ini files and the game's HUD colour matrix", Btn("Back up now", BackupNow, BtnKind.Soft)), backups), 20), Card(matrix, 20));
            var bar = new WrapPanel();
            foreach (var c in new Control[] { search, status })
            {
                c.Margin = new Thickness(0, 0, 10, 8);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            Content = Toolbar(bar, Scroll(Cols("380,*", 18, left, right)));
            Live(Refresh);
        }

        private void SetStatus(string text, bool bad = false)
        {
            status.Text = text;
            status.Foreground = bad ? Look.Bad : Look.Good;
        }

        private new void Refresh()
        {
            BuildSetup();
            LoadThemes();
            if (editing == null) Edit(themes.FirstOrDefault() ?? Edhm.NewTheme());
            BuildBackups();
            BuildMatrix();
            NotifyHeader();
        }

        // ------------------------------------------------------------------ setup

        private void BuildSetup()
        {
            setup.Children.Clear();
            setup.Children.Add(CardHeader("EDHM setup", "Elite Dangerous HUD Mod (by psychicEgg), themes as in EDHM-UI (by Blue Mystic)"));
            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            var found = Edhm.DetectGameFolders();
            foreach (var (name, path) in found) combo.Items.Add(new ComboBoxItem { Content = $"{name}: {path}", Tag = path });
            if (Edhm.GameFolder != null && !found.Any(f => string.Equals(f.Path, Edhm.GameFolder, StringComparison.OrdinalIgnoreCase)))
                combo.Items.Add(new ComboBoxItem { Content = Edhm.GameFolder, Tag = Edhm.GameFolder });
            combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, Edhm.GameFolder, StringComparison.OrdinalIgnoreCase));
            combo.SelectionChanged += (s, e) =>
            {
                if (combo.SelectedItem is ComboBoxItem i && (string)i.Tag != Edhm.GameFolder)
                {
                    Edhm.GameFolder = (string)i.Tag;
                    editing = null;
                    Refresh();
                }
            };
            setup.Children.Add(Kit.Dim("Game folder (elite-dangerous-odyssey-64)", 11.5));
            setup.Children.Add(Dock(Btn("Browse…", Browse, BtnKind.Ghost), combo));
            var chips = new WrapPanel();
            void Add(Border b)
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(b);
            }

            Add(Edhm.Installed ? Good("EDHM installed") : Warn("EDHM not installed here"));
            Add(Edhm.EdhmUiThemeFolders().Any() ? Info("EDHM-UI themes found") : Chip("no EDHM-UI themes folder", Look.Surface2, Look.Dim, 11));
            Add(Chip("template v" + Edhm.TemplateVersion, Look.Surface2, Look.Dim, 11));
            setup.Children.Add(chips);
            if (!Edhm.Installed)
                setup.Children.Add(Kit.Dim("To apply themes in game, install EDHM (easiest with EDHM-UI from bluemystical.github.io/edhm-api) and pick the game folder. Without it, the colour matrix below still recolours the HUD.", 11.5));
            else
                setup.Children.Add(Kit.Dim("After applying, switch to the game and press F11 to reload the HUD.", 11.5));
        }

        private async void Browse()
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Game folder (elite-dangerous-odyssey-64)", AllowMultiple = false });
            var path = picked.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            if (Path.GetFileName(path.TrimEnd('\\', '/')).Equals("EDHM-ini", StringComparison.OrdinalIgnoreCase)) path = Path.GetDirectoryName(path.TrimEnd('\\', '/'));
            Edhm.GameFolder = path;
            editing = null;
            Refresh();
        }

        // ------------------------------------------------------------------ themes

        private void LoadThemes()
        {
            themes = new List<HudTheme>();
            try
            {
                var cur = Edhm.Current();
                if (cur != null) themes.Add(cur);
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't read the current EDHM settings: " + ex.Message, true);
            }

            try { themes.AddRange(Edhm.Themes()); }
            catch (Exception ex) { SetStatus("Couldn't read themes: " + ex.Message, true); }
            BuildThemeList();
        }

        private static Control Swatches(HudTheme t, double size = 14)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            foreach (var e in t.Swatches())
            {
                var (a, r, g, b) = Edhm.Argb(e.Value);
                row.Children.Add(new Border { Width = size, Height = size, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromRgb(r, g, b)), BorderBrush = Look.Line, BorderThickness = new Thickness(1) });
            }

            return row;
        }

        private void BuildThemeList()
        {
            themeList.Children.Clear();
            if (themes.Count == 0) themeList.Children.Add(Kit.Dim("No themes yet. Import one from EDHM-UI or save the editor as a theme.", 12));
            foreach (var t in themes)
            {
                var chip = t.Source == "Current" ? AccentChip("in game now") : t.Source == "EDHM-UI" ? Info("EDHM-UI") : Chip(t.Source ?? "", Look.Surface2, Look.Dim, 10.5);
                var line = V(4, Dock(chip, T(t.Name, 13, Look.Text, FontWeight.SemiBold, false)), Dock(Kit.Dim(t.Author ?? "", 11), Swatches(t)));
                var tap = new Tap { Child = line, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = editing != null && editing.Folder == t.Folder && editing.Name == t.Name ? Look.Surface2 : Brushes.Transparent };
                tap.Paint();
                ToolTip.SetTip(tap, (t.Description ?? t.Name) + "\n" + t.Folder);
                var theme = t;
                tap.Click += () => Edit(theme);
                themeList.Children.Add(tap);
            }
        }

        private void Edit(HudTheme t)
        {
            editing = t.Clone();
            original = t.Clone();
            originalValues = Values(original);
            lastValues = Values(editing);
            history.Clear();
            dirty = false;
            UpdatePreview();
            BuildChanges();
            group = group ?? Edhm.Groups().FirstOrDefault().Name;
            BuildThemeList();
            BuildEditor();
        }

        // ------------------------------------------------------------------ editor

        private void BuildEditor()
        {
            building = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => building = false, Avalonia.Threading.DispatcherPriority.Background);
            editor.Children.Clear();
            rows.Clear();
            if (editing == null) return;
            var name = Input("Theme name", editing.Name, 220);
            name.TextChanged += (s, e) => editing.Name = name.Text;
            var author = Input("Author", editing.Author, 160);
            author.TextChanged += (s, e) => editing.Author = author.Text;
            var actions = new WrapPanel();
            foreach (var b in new[]
            {
                Btn("Apply to game", ApplyNow, BtnKind.Primary, "Backs up the current HUD, writes this theme into EDHM-ini; then press F11 in game"),
                Btn("Save as theme", SaveTheme, BtnKind.Soft, "Saves it in ED Toolbox's themes (EDHM-UI format)"),
                Btn("Save to EDHM-UI too", () => SaveTheme(true), BtnKind.Ghost, "Also writes it into EDHM-UI's Themes folder"),
                Btn("Export zip…", Export, BtnKind.Ghost, "A zip EDHM-UI can import"),
                editing.Folder != null && editing.Folder.StartsWith(Edhm.OwnThemes, StringComparison.OrdinalIgnoreCase) ? Btn("Delete", DeleteTheme, BtnKind.Ghost) : null
            }.Where(b => b != null))
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                actions.Children.Add(b);
            }

            editor.Children.Add(CardHeader("Editor" + (dirty ? " · unsaved changes" : ""), editing.Source == "Current" ? "What the game uses now" : (editing.Source ?? "") + (editing.Folder != null ? " · " + editing.Folder : "")));
            editor.Children.Add(Hz(8, name, author, Swatches(editing, 18)));
            editor.Children.Add(actions);

            var pills = new WrapPanel();
            var q = (search.Text ?? "").Trim();
            foreach (var (key, title) in Edhm.Groups())
            {
                var count = editing.Elements.Count(e => e.Group == key && Match(e, q));
                if (q.Length > 0 && count == 0) continue;
                var label = T(title + (q.Length > 0 ? $" ({count})" : ""), 12, key == group ? Look.OnActivePill : Look.Text, FontWeight.Medium, false);
                var tap = new Tap { Child = label, CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 5), Normal = Look.Surface2, ActiveBrush = Look.ActivePill, Active = key == group, Margin = new Thickness(0, 0, 5, 5) };
                var k = key;
                tap.Click += () =>
                {
                    group = k;
                    BuildEditor();
                };
                pills.Children.Add(tap);
            }

            editor.Children.Add(pills);
            var shownGroup = q.Length > 0 && !editing.Elements.Any(e => e.Group == group && Match(e, q)) ? editing.Elements.FirstOrDefault(e => Match(e, q))?.Group : group;
            foreach (var cat in editing.Elements.Where(e => e.Group == shownGroup && Match(e, q)).GroupBy(e => e.Category))
            {
                editor.Children.Add(H(cat.Key ?? "Other", 13.5));
                foreach (var e in cat) editor.Children.Add(Row(e));
            }
        }

        private static bool Match(HudElement e, string q) =>
            q.Length == 0 || (e.Title ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (e.Category ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (e.Description ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

        private bool building;

        private static Dictionary<string, double> Values(HudTheme t) => t.Elements.GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

        private bool IsChanged(HudElement e) => originalValues.TryGetValue(e.Key, out var o) && Math.Abs(o - e.Value) > 1e-9;

        /// <summary>Records a change (merging quick repeats of the same setting, e.g. a slider drag) and refreshes preview and list.</summary>
        private void Changed(HudElement e)
        {
            if (building || editing == null) return;
            var before = lastValues.TryGetValue(e.Key, out var b) ? b : e.Value;
            if (Math.Abs(before - e.Value) < 1e-9) return;
            var now = DateTime.Now;
            if (history.Count > 0 && history[history.Count - 1].e.Key == e.Key && (now - history[history.Count - 1].time).TotalSeconds < 2)
                history[history.Count - 1] = (e, history[history.Count - 1].before, e.Value, now);
            else history.Add((e, before, e.Value, now));
            lastValues[e.Key] = e.Value;
            if (!dirty)
            {
                dirty = true;
                if (editor.Children.Count > 0) editor.Children[0] = CardHeader("Editor · unsaved changes", editing.Source ?? "");
            }

            Mark(e);
            refreshTimer.Stop();
            refreshTimer.Start();
        }

        private void Mark(HudElement e)
        {
            if (!rows.TryGetValue(e.Key, out var r)) return;
            var ch = IsChanged(e);
            r.box.BorderBrush = ch ? Look.Accent : null;
            r.box.BorderThickness = new Thickness(ch ? 1.5 : 0);
            r.revert.IsVisible = ch;
        }

        private void SetValue(HudElement e, double v)
        {
            e.Value = v;
            Changed(e);
            BuildEditor();
        }

        private void UpdatePreview()
        {
            var t = compare.Selected == "before" ? original : editing;
            preview.Render(t);
            if (previewWindow != null) previewWindow.Show(t, compare.Selected == "before" ? "before your changes" : history.Count > 0 ? $"{ChangedCount()} changed settings" : null);
        }

        private void OpenPreviewWindow()
        {
            if (previewWindow == null)
            {
                previewWindow = new HudPreviewWindow();
                previewWindow.Preview.AreaClicked += g =>
                {
                    group = g;
                    search.Text = "";
                    BuildEditor();
                };
                previewWindow.Closed += (s, e) => previewWindow = null;
                previewWindow.Show();
            }
            else previewWindow.Activate();

            UpdatePreview();
        }

        private int ChangedCount() => editing?.Elements.Count(IsChanged) ?? 0;

        private string ValueText(HudElement e, double v)
        {
            if (e.IsColor)
            {
                var (a, r, g, b) = Edhm.Argb(v);
                return e.Keys.Length > 3 ? $"#{a:X2}{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}";
            }

            if (e.ValueType == "ONOFF") return v >= 1 ? "On" : "Off";
            var preset = Edhm.Presets.FirstOrDefault(p => p.Type == e.Type && Math.Abs(p.Index - v) < 1e-6);
            return preset.Name ?? v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private Control ValueView(HudElement e, double v)
        {
            var text = T(ValueText(e, v), 12, Look.Text, FontWeight.Medium, false);
            if (!e.IsColor) return text;
            var (_, r, g, b) = Edhm.Argb(v);
            return Hz(5, new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromRgb(r, g, b)), BorderBrush = Look.Line, BorderThickness = new Thickness(1) }, text);
        }

        /// <summary>Every setting that differs from the loaded theme, newest first, with undo.</summary>
        private void BuildChanges()
        {
            changes.Children.Clear();
            if (editing == null) return;
            var changed = editing.Elements.Where(IsChanged).ToList();
            var last = history.Count > 0 ? history[history.Count - 1] : default;
            var buttons = Hz(6,
                history.Count > 0 ? Btn("↶ Undo last", () =>
                {
                    var h = history[history.Count - 1];
                    history.RemoveAt(history.Count - 1);
                    h.e.Value = h.before;
                    lastValues[h.e.Key] = h.before;
                    BuildEditor();
                    UpdatePreview();
                    BuildChanges();
                }, BtnKind.Soft, last.e != null ? $"Undo: {last.e.Title} back to {ValueText(last.e, last.before)}" : null) : null,
                changed.Count > 0 ? Btn("Revert all", () =>
                {
                    foreach (var e in editing.Elements) if (originalValues.TryGetValue(e.Key, out var o)) e.Value = o;
                    lastValues = Values(editing);
                    history.Clear();
                    dirty = false;
                    BuildEditor();
                    UpdatePreview();
                    BuildChanges();
                }, BtnKind.Ghost) : null);
            changes.Children.Add(CardHeader($"Changes ({changed.Count})", changed.Count == 0 ? "Nothing changed yet: changes show up here as you make them" : $"Compared with \"{original?.Name}\" as loaded · {history.Count} edits", buttons));
            var order = history.Select((h, i) => (h.e.Key, i)).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Max(x => x.i));
            var times = history.GroupBy(h => h.e.Key).ToDictionary(g => g.Key, g => g.Max(x => x.time));
            foreach (var e in changed.OrderByDescending(e => order.TryGetValue(e.Key, out var i) ? i : -1).Take(30))
            {
                var el = e;
                var title = new Tap { Child = V(0, T(e.Title, 12.5, Look.Text, FontWeight.SemiBold), Kit.Dim(e.GroupTitle + " · " + e.Category + (times.TryGetValue(e.Key, out var t) ? " · " + t.ToString("HH:mm:ss") : ""), 10.5)), Padding = new Thickness(0), CornerRadius = new CornerRadius(6) };
                ToolTip.SetTip(title, "Show this setting");
                title.Click += () =>
                {
                    group = el.Group;
                    search.Text = el.Title;
                    BuildEditor();
                };
                var line = Dock(Hz(8, ValueView(e, originalValues[e.Key]), T("→", 12, Look.Dim, FontWeight.Normal, false), ValueView(e, e.Value),
                    Btn("↺", () =>
                    {
                        history.Add((el, el.Value, originalValues[el.Key], DateTime.Now));
                        el.Value = originalValues[el.Key];
                        lastValues[el.Key] = el.Value;
                        BuildEditor();
                        UpdatePreview();
                        BuildChanges();
                    }, BtnKind.Ghost, "Back to " + ValueText(e, originalValues[e.Key]))), title);
                changes.Children.Add(new Border { Child = line, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10), Background = Look.Surface2 });
            }

            if (changed.Count > 30) changes.Children.Add(Kit.Dim($"… and {changed.Count - 30} more", 11.5));
        }

        private Control Row(HudElement e)
        {
            Control control;
            if (e.IsColor) control = ColorControl(e);
            else if (e.ValueType == "ONOFF")
            {
                var cb = new CheckBox { IsChecked = e.Value >= 1, Content = e.Value >= 1 ? "On" : "Off" };
                cb.IsCheckedChanged += (s, a) =>
                {
                    e.Value = cb.IsChecked == true ? 1 : 0;
                    cb.Content = e.Value >= 1 ? "On" : "Off";
                    Changed(e);
                };
                control = cb;
            }
            else if (e.ValueType == "Brightness")
            {
                var label = T(e.Value.ToString("0.00", CultureInfo.InvariantCulture), 12, Look.Text, FontWeight.Medium, false);
                label.Width = 40;
                var sl = new Slider { Minimum = 0, Maximum = Math.Max(e.Max, e.Value), Value = e.Value, Width = 200, SmallChange = 0.05, LargeChange = 0.25 };
                sl.PropertyChanged += (s, a) =>
                {
                    if (a.Property != RangeBase.ValueProperty) return;
                    e.Value = Math.Round(sl.Value, 2);
                    label.Text = e.Value.ToString("0.00", CultureInfo.InvariantCulture);
                    Changed(e);
                };
                control = Hz(8, sl, label);
            }
            else
            {
                var options = Edhm.Presets.Where(p => p.Type == e.Type).ToList();
                if (options.Count > 0)
                {
                    var combo = new ComboBox { Width = 260 };
                    foreach (var o in options) combo.Items.Add(new ComboBoxItem { Content = o.Name, Tag = o.Index });
                    if (!options.Any(o => Math.Abs(o.Index - e.Value) < 1e-6)) combo.Items.Add(new ComboBoxItem { Content = "Custom value " + e.Value.ToString(CultureInfo.InvariantCulture), Tag = e.Value });
                    combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Math.Abs((double)i.Tag - e.Value) < 1e-6);
                    combo.SelectionChanged += (s, a) =>
                    {
                        if (combo.SelectedItem is ComboBoxItem i)
                        {
                            e.Value = (double)i.Tag;
                            Changed(e);
                        }
                    };
                    control = combo;
                }
                else
                {
                    var box = Input("value", e.Value.ToString(CultureInfo.InvariantCulture), 90);
                    box.TextChanged += (s, a) =>
                    {
                        if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                        {
                            e.Value = v;
                            Changed(e);
                        }
                    };
                    control = box;
                }
            }

            var title = T(e.Title, 12.5, Look.Text, FontWeight.Medium);
            title.TextWrapping = TextWrapping.Wrap;
            var revert = Btn("↺", () => SetValue(e, originalValues.TryGetValue(e.Key, out var o) ? o : e.Value), BtnKind.Ghost, "Undo this change");
            var row = Dock(Hz(6, revert, control), title);
            var box2 = new Border { Child = row, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10), Background = Look.Surface2 };
            rows[e.Key] = (box2, revert);
            Mark(e);
            if (!string.IsNullOrEmpty(e.Description)) ToolTip.SetTip(box2, e.Description + $"\n\n{e.File}.ini · {e.Key}");
            return box2;
        }

        private Control ColorControl(HudElement e)
        {
            var (a0, r0, g0, b0) = Edhm.Argb(e.Value);
            var swatch = new Border { Width = 34, Height = 24, CornerRadius = new CornerRadius(6), BorderBrush = Look.Line, BorderThickness = new Thickness(1), Background = new SolidColorBrush(Color.FromRgb(r0, g0, b0)) };
            var alphaKey = e.Keys.Length > 3;
            string Hex(byte a, byte r, byte g, byte b) => alphaKey ? $"#{a:X2}{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}";
            var hex = Input("#RRGGBB", Hex(a0, r0, g0, b0), 118);
            var sliders = new List<Slider>();
            var updating = false;

            void Set(byte a, byte r, byte g, byte b, bool fromHex)
            {
                e.Value = Edhm.FromArgb(alphaKey ? a : (byte)255, r, g, b);
                swatch.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
                updating = true;
                if (!fromHex) hex.Text = Hex(a, r, g, b);
                var vals = new[] { r, g, b, a };
                for (var i = 0; i < sliders.Count; i++) sliders[i].Value = vals[i];
                updating = false;
                Changed(e);
            }

            hex.TextChanged += (s, a) =>
            {
                if (updating) return;
                var t = (hex.Text ?? "").Trim().TrimStart('#');
                if ((t.Length != 6 && t.Length != 8) || !uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return;
                var (ca, _, _, _) = Edhm.Argb(e.Value);
                if (t.Length == 6) Set(ca, (byte)(v >> 16), (byte)(v >> 8), (byte)v, true);
                else Set((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v, true);
            };

            var pop = new StackPanel { Spacing = 6, Width = 260 };
            foreach (var (label, idx) in new[] { ("Red", 0), ("Green", 1), ("Blue", 2), ("Alpha", 3) })
            {
                if (idx == 3 && !alphaKey) continue;
                var cur = new[] { r0, g0, b0, a0 }[idx];
                var sl = new Slider { Minimum = 0, Maximum = 255, Value = cur, SmallChange = 1, LargeChange = 16 };
                var i = idx;
                sl.PropertyChanged += (s, a) =>
                {
                    if (updating || a.Property != RangeBase.ValueProperty) return;
                    var (ca, cr, cg, cb) = Edhm.Argb(e.Value);
                    var v = (byte)Math.Round(sl.Value);
                    if (i == 0) cr = v;
                    else if (i == 1) cg = v;
                    else if (i == 2) cb = v;
                    else ca = v;
                    Set(ca, cr, cg, cb, false);
                };
                sliders.Add(sl);
                pop.Children.Add(V(0, Kit.Dim(label, 11), sl));
            }

            pop.Children.Add(Btn("Reset to template default", () =>
            {
                var (da, dr, dg, db) = Edhm.Argb(e.Default);
                Set(da, dr, dg, db, false);
            }, BtnKind.Ghost));
            var tap = new Tap { Child = swatch, CornerRadius = new CornerRadius(6), Padding = new Thickness(0) };
            FlyoutBase.SetAttachedFlyout(tap, new Flyout { Content = new Border { Child = pop, Padding = new Thickness(12) } });
            tap.Click += () => FlyoutBase.ShowAttachedFlyout(tap);
            ToolTip.SetTip(tap, "Pick the colour");
            return Hz(8, tap, hex);
        }

        // ------------------------------------------------------------------ actions

        private void ApplyNow()
        {
            try
            {
                var (written, missing, backup) = Edhm.Apply(editing);
                dirty = false;
                SetStatus($"Applied \"{editing.Name}\": {written} values written" + (missing > 0 ? $", {missing} not in your EDHM version" : "") + ". Backup saved. Press F11 in game.");
                editing = null;
                Refresh();
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't apply: " + ex.GetBaseException().Message, true);
            }
        }

        private void SaveTheme() => SaveTheme(false);

        private void SaveTheme(bool toEdhmUi)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(editing.Name) || editing.Name == "Current settings") editing.Name = "My theme " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture);
                var dir = Edhm.SaveTheme(editing, toEdhmUi);
                SetStatus($"Saved \"{editing.Name}\"" + (toEdhmUi ? " (also in EDHM-UI's themes)" : "") + ".");
                var name = editing.Name;
                LoadThemes();
                var saved = themes.FirstOrDefault(t => string.Equals(t.Folder, dir, StringComparison.OrdinalIgnoreCase)) ?? themes.FirstOrDefault(t => t.Name == name);
                if (saved != null) Edit(saved);
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't save: " + ex.GetBaseException().Message, true);
            }
        }

        private void DeleteTheme()
        {
            try
            {
                Edhm.DeleteOwn(editing);
                SetStatus($"Deleted \"{editing.Name}\".");
                editing = null;
                Refresh();
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't delete: " + ex.GetBaseException().Message, true);
            }
        }

        private async void Export()
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = (editing.Name ?? "Theme") + ".zip",
                FileTypeChoices = new[] { new FilePickerFileType("EDHM theme (zip)") { Patterns = new[] { "*.zip" } } }
            });
            var path = file?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                Edhm.Export(editing, path);
                SetStatus("Exported to " + path + " (import it in EDHM-UI or here).");
            }
            catch (Exception ex)
            {
                SetStatus("Export failed: " + ex.GetBaseException().Message, true);
            }
        }

        private async void Import()
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = true,
                FileTypeFilter = new[] { new FilePickerFileType("EDHM theme") { Patterns = new[] { "*.zip", "ThemeSettings.json", "*.ini" } } }
            });
            var count = 0;
            HudTheme last = null;
            foreach (var f in files)
            {
                var path = f.TryGetLocalPath();
                if (path == null) continue;
                try
                {
                    last = Edhm.Import(path);
                    count++;
                }
                catch (Exception ex)
                {
                    SetStatus("Import failed: " + ex.GetBaseException().Message, true);
                }
            }

            if (count == 0) return;
            SetStatus($"Imported {count} theme{(count == 1 ? "" : "s")}.");
            LoadThemes();
            if (last != null) Edit(themes.FirstOrDefault(t => string.Equals(t.Folder, last.Folder, StringComparison.OrdinalIgnoreCase)) ?? last);
        }

        // ------------------------------------------------------------------ backups

        private void BackupNow()
        {
            try
            {
                var b = Edhm.Backup("manual backup");
                SetStatus(b.Files.Count > 0 ? $"Backed up {b.Files.Count} files." : "Nothing to back up yet (no EDHM-ini and no colour matrix).", b.Files.Count == 0);
            }
            catch (Exception ex)
            {
                SetStatus("Backup failed: " + ex.GetBaseException().Message, true);
            }

            BuildBackups();
        }

        private void BuildBackups()
        {
            backups.Children.Clear();
            var list = Edhm.Backups();
            if (list.Count == 0) backups.Children.Add(Kit.Dim("No backups yet. One is made automatically before every apply or restore.", 12));
            foreach (var b in list.Take(20))
            {
                var bb = b;
                var buttons = Hz(6,
                    b.Files.Any(f => f.EndsWith(".ini")) ? Btn("Open in editor", () =>
                    {
                        try { Edit(Edhm.BackupTheme(bb)); }
                        catch (Exception ex) { SetStatus("Couldn't read it: " + ex.Message, true); }
                    }, BtnKind.Ghost) : null,
                    Btn("Restore", () =>
                    {
                        try
                        {
                            Edhm.Restore(bb);
                            SetStatus("Restored the backup from " + bb.Time.ToString("d MMM HH:mm") + ". Press F11 in game (restart the game for the colour matrix).");
                            editing = null;
                            Refresh();
                        }
                        catch (Exception ex)
                        {
                            SetStatus("Restore failed: " + ex.GetBaseException().Message, true);
                        }
                    }, BtnKind.Soft),
                    Btn("Zip…", () => ExportBackup(bb), BtnKind.Ghost));
                var line = Dock(buttons, V(0, T(b.Time.ToString("d MMM yyyy, HH:mm"), 13, Look.Text, FontWeight.SemiBold, false), Kit.Dim((b.Note ?? "") + " · " + string.Join(", ", b.Files.Select(f => f.Replace(".ini", "").Replace("GraphicsConfigurationOverride.xml", "colour matrix").Replace("ThemeSettings.json", "theme json"))), 11)));
                backups.Children.Add(Inset(line, 10));
            }
        }

        private async void ExportBackup(HudBackup b)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = "HUD backup " + b.Time.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ".zip",
                FileTypeChoices = new[] { new FilePickerFileType("Zip archive") { Patterns = new[] { "*.zip" } } }
            });
            var path = file?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                Edhm.ExportBackup(b, path);
                SetStatus("Saved " + path);
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't save: " + ex.GetBaseException().Message, true);
            }
        }

        // ------------------------------------------------------------------ colour matrix

        private static readonly (string name, byte r, byte g, byte b)[] SampleColours =
        {
            ("HUD orange", 255, 111, 0), ("Light orange", 255, 170, 60), ("Panel blue", 60, 150, 255), ("Shield", 130, 255, 255), ("White text", 255, 255, 255), ("Hostile red", 255, 40, 40)
        };

        private void BuildMatrix()
        {
            mat = mat ?? Edhm.ReadMatrix();
            matrix.Children.Clear();
            matrix.Children.Add(CardHeader("Game HUD colour matrix", "No mod needed: GraphicsConfigurationOverride.xml. Restart the game to see changes."));
            var preview = new WrapPanel();
            void Preview()
            {
                preview.Children.Clear();
                foreach (var (name, r, g, b) in SampleColours)
                {
                    var (nr, ng, nb) = Edhm.ApplyMatrix(mat, r, g, b);
                    var tile = V(3, Hz(3, new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromRgb(r, g, b)) }, T("→", 13, Look.Dim, FontWeight.Normal, false),
                        new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromRgb(nr, ng, nb)) }), Kit.Dim(name, 10.5));
                    tile.Margin = new Thickness(0, 0, 14, 8);
                    preview.Children.Add(tile);
                }
            }

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,80,80,80"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto") };
            void Cell(Control c, int row, int col)
            {
                Grid.SetRow(c, row);
                Grid.SetColumn(c, col);
                c.Margin = new Thickness(0, 0, 6, 6);
                grid.Children.Add(c);
            }

            var heads = new[] { "→ red", "→ green", "→ blue" };
            for (var i = 0; i < 3; i++) Cell(Kit.Dim(heads[i], 11), 0, i + 1);
            var names = new[] { "MatrixRed", "MatrixGreen", "MatrixBlue" };
            for (var row = 0; row < 3; row++)
            {
                Cell(T(names[row], 12, Look.Text, FontWeight.Medium, false), row + 1, 0);
                for (var col = 0; col < 3; col++)
                {
                    var box = Input("0", mat[row][col].ToString("0.###", CultureInfo.InvariantCulture), 70);
                    int rr = row, cc = col;
                    box.TextChanged += (s, e) =>
                    {
                        if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return;
                        mat[rr][cc] = v;
                        Preview();
                    };
                    Cell(box, row + 1, col + 1);
                }
            }

            Preview();
            matrix.Children.Add(Kit.Dim("Each row says how much of the original red / green / blue goes into the new red, green and blue. EDHM uses this too (its XML profile).", 11.5));
            matrix.Children.Add(grid);
            matrix.Children.Add(preview);
            var presets = new WrapPanel();
            foreach (var (name, m) in new (string, double[][])[]
            {
                ("Default orange", new[] { new double[] { 1, 0, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 0, 1 } }),
                ("Blue", new[] { new double[] { 0, 0.3, 1 }, new double[] { 0, 1, 0.4 }, new double[] { 1, 0, 0 } }),
                ("Green", new[] { new double[] { 0, 1, 0.2 }, new double[] { 0.3, 0.5, 0 }, new double[] { 0, 0, 1 } }),
                ("Purple", new[] { new double[] { 0.6, 0, 1 }, new double[] { 0.2, 0.5, 0.8 }, new double[] { 0, 0.3, 0.5 } }),
                ("White", new[] { new double[] { 1, 1, 1 }, new double[] { 0, 0.4, 0.4 }, new double[] { 0, 0, 0.5 } })
            })
            {
                var mm = m;
                var b = Btn(name, () =>
                {
                    mat = mm.Select(r => r.ToArray()).ToArray();
                    BuildMatrix();
                }, BtnKind.Ghost);
                b.Margin = new Thickness(0, 0, 6, 6);
                presets.Children.Add(b);
            }

            matrix.Children.Add(presets);
            matrix.Children.Add(Hz(8, Btn("Save to game", () =>
            {
                try
                {
                    Edhm.WriteMatrix(mat);
                    SetStatus("Colour matrix saved (backup made). Restart the game to see it.");
                    BuildBackups();
                }
                catch (Exception ex)
                {
                    SetStatus("Couldn't save the matrix: " + ex.GetBaseException().Message, true);
                }
            }, BtnKind.Primary), Btn("Reload from game", () =>
            {
                mat = Edhm.ReadMatrix();
                BuildMatrix();
            }, BtnKind.Ghost)));
        }
    }
}
