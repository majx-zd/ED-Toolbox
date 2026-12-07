using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// A system's 3D map in its own window: the orrery, filters by location type and body properties, a list of every
    /// body / station / settlement with its distance from the arrival star, and details of the selected one.
    /// </summary>
    public class SystemMapWindow : Window
    {
        private static readonly string[] KindFilters = { "Ships", "Stars", "Planets", "Moons", "Stations", "Settlements", "Carriers" };
        private static readonly string[] BodyFilters = { "Landable", "Bio", "Geo", "Rings", "Valuable", "Terraformable", "Bookmarked" };

        private readonly Orrery orrery = new Orrery();
        private readonly HashSet<string> on = new HashSet<string>(KindFilters);
        private readonly StackPanel details = new StackPanel { Spacing = 6 };
        private readonly StackPanel list = new StackPanel { Spacing = 4 };
        private readonly TextBlock listHeader = Kit.Dim("", 11.5);
        private readonly TextBox search = Input("Filter by name…");
        private readonly TextBlock title;
        private readonly TextBlock status = Kit.Dim("", 11.5);
        private readonly Dictionary<OrreryItem, Tap> rows = new Dictionary<OrreryItem, Tap>();
        private readonly bool follow;
        private long shownAddress;
        private CancellationTokenSource cts;
        private string source = "";
        private string focusCommander;
        private string shipsSig = "";
        private string focusBody;

        public static void Open(long id64, string name) => new SystemMapWindow(id64, name, false).Show();

        /// <summary>Opens a system and selects one body in it (a bookmarked body).</summary>
        public static void Open(long id64, string name, string body) => new SystemMapWindow(id64, name, false) { focusBody = body }.Show();

        private SystemBookmark MarkOf(OrreryItem it) => it?.Body == null || orrery.Layout == null ? null : SystemBookmarks.Instance.ForBody(orrery.Layout.Id64, orrery.Layout.Name, it.Body);

        /// <summary>Opens the system a friend (or you) is in and flies to their ship.</summary>
        public static void OpenFor(ShipPosition p)
        {
            if (p == null || string.IsNullOrEmpty(p.System)) return;
            var w = new SystemMapWindow(p.Address, p.System, false) { focusCommander = p.IsMe ? null : p.Commander };
            if (p.IsMe) w.focusCommander = "\u0001me";
            w.Show();
        }

        /// <summary>The system you are in; follows your jumps while open.</summary>
        public static void OpenCurrent()
        {
            var lj = LiveJournal.Instance;
            string name;
            long id;
            lock (lj.Sync)
            {
                name = lj.System?.Name;
                id = lj.System?.Address ?? 0;
            }

            if (string.IsNullOrEmpty(name)) name = CommanderTracker.Instance.System;
            new SystemMapWindow(id, name ?? "", true).Show();
        }

        private SystemMapWindow(long id64, string name, bool followMe)
        {
            follow = followMe;
            Title = "ED Toolbox · System map · " + name;
            Width = 1360;
            Height = 860;
            MinWidth = 900;
            MinHeight = 560;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);

            title = Title(string.IsNullOrEmpty(name) ? "System map" : name);
            title.FontSize = 28;
            var head = Dock(Hz(8,
                    Btn("Whole system", orrery.FitAll, BtnKind.Soft, "Show everything (Home)"),
                    Btn("◎ My ship", () =>
                    {
                        var me = orrery.Items.FirstOrDefault(i => i.Ship != null && i.Ship.IsMe);
                        if (me != null) orrery.FocusOn(me);
                        else status.Text = "You're not in this system.";
                    }, BtnKind.Ghost, "Fly to your ship (when you're in this system)"),
                    Btn("⧉ Copy name", () => Copy(this, orrery.Layout?.Name ?? name), BtnKind.Ghost),
                    Btn("Tree ⧉", () =>
                    {
                        if (orrery.Layout?.Id64 > 0) LayoutWindow.Open(orrery.Layout.Id64, orrery.Layout.Name);
                        else LayoutWindow.OpenByName(orrery.Layout?.Name ?? name);
                    }, BtnKind.Ghost, "The same system as a tree, with all the details")),
                V(0, title, status));
            head.Margin = new Thickness(0, 0, 0, 10);

            // filters
            var bar = new WrapPanel();
            void Add(Control c)
            {
                c.Margin = new Thickness(0, 0, 6, 6);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            foreach (var f in KindFilters) Add(Pill(f, true, KindTip(f)));
            Add(Gap());
            foreach (var f in BodyFilters) Add(Pill(f, false, BodyTip(f)));
            Add(Gap());
            Add(Pill("Orbits", true, "Draw the orbits", v =>
            {
                orrery.ShowOrbits = v;
                orrery.InvalidateVisual();
            }));
            Add(Pill("Focus", true, "Zoomed in on a body: show only that body and what orbits it (moons, stations), so the rest of the system doesn't get in the way", v =>
            {
                orrery.Isolate = v;
                orrery.InvalidateVisual();
            }));
            var labels = new ComboBox { MinWidth = 130, ItemsSource = new[] { "No labels", "Main labels", "All labels" }, SelectedIndex = 1 };
            labels.SelectionChanged += (s, e) =>
            {
                orrery.LabelMode = labels.SelectedIndex;
                orrery.InvalidateVisual();
            };
            ToolTip.SetTip(labels, "Names and distances from the arrival star on the map");
            Add(labels);
            Add(Gap());
            var speeds = new (string label, double dps)[] { ("⏸ Paused", 0), ("▶ 1 h/s", 1 / 24.0), ("▶ 1 day/s", 1), ("▶ 10 days/s", 10), ("▶ 100 days/s", 100) };
            var speed = new ComboBox { MinWidth = 140, ItemsSource = speeds.Select(x => x.label).ToArray(), SelectedIndex = 0 };
            speed.SelectionChanged += (s, e) => orrery.SetSpeed(speeds[Math.Max(0, speed.SelectedIndex)].dps);
            ToolTip.SetTip(speed, "Run time forward to watch the orbits move");
            Add(speed);
            Add(Btn("Now", () =>
            {
                speed.SelectedIndex = 0;
                orrery.ResetTime();
            }, BtnKind.Ghost, "Back to the current positions"));

            orrery.Filter = Passes;
            orrery.Marked = it => MarkOf(it) != null;
            Action marksChanged = () => Ui(() =>
            {
                orrery.InvalidateVisual();
                BuildList();
                if (orrery.Selected != null) ShowDetails(orrery.Selected);
            });
            SystemBookmarks.Instance.Changed += marksChanged;
            Closed += (s, e) => SystemBookmarks.Instance.Changed -= marksChanged;
            orrery.SelectionChanged += ShowDetails;
            var mapCard = new Border { CornerRadius = new CornerRadius(20), ClipToBounds = true, Child = orrery, BoxShadow = Look.CardShadow, Background = Brushes.Black };
            var note = Kit.Dim("Distances are compressed so moons and far companions fit; orbits use the real orbital elements, moved to the current time. Station and settlement positions are schematic.", 11);
            note.Margin = new Thickness(0, 8, 0, 0);
            var left = new DockPanel();
            DockPanel.SetDock(note, Avalonia.Controls.Dock.Bottom);
            left.Children.Add(note);
            left.Children.Add(mapCard);

            search.TextChanged += (s, e) => BuildList();
            var right = new DockPanel();
            var top = V(10, details, Sep(), Dock(listHeader, H("Locations", 15)), search);
            DockPanel.SetDock(top, Avalonia.Controls.Dock.Top);
            right.Children.Add(top);
            var listScroll = Scroll(list);
            listScroll.Margin = new Thickness(0, 8, 0, 0);
            listScroll.Padding = new Thickness(0, 0, 10, 0);
            right.Children.Add(listScroll);

            var root = new DockPanel { Margin = new Thickness(24, 16, 24, 18) };
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top);
            root.Children.Add(head);
            root.Children.Add(bar);
            root.Children.Add(Cols("*,380", 16, left, Card(right, 16)));
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
            ShowHint();

            Opened += async (s, e) => await Load(id64, name);
            if (follow)
            {
                LiveJournal.Instance.Changed += OnJournal;
                Closed += (s, e) => LiveJournal.Instance.Changed -= OnJournal;
            }

            Closed += (s, e) => cts?.Cancel();
            Action ships = () => Ui(UpdateShips);
            Friends.Instance.Changed += ships;
            LiveJournal.Instance.StatusChanged += ships;
            LiveJournal.Instance.Changed += ships;
            Closed += (s, e) =>
            {
                Friends.Instance.Changed -= ships;
                LiveJournal.Instance.StatusChanged -= ships;
                LiveJournal.Instance.Changed -= ships;
            };
        }

        private DateTime lastShips;

        /// <summary>Your ship and friends' ships that are in the shown system.</summary>
        private void UpdateShips()
        {
            if (orrery.Layout == null) return;
            if (DateTime.UtcNow - lastShips < TimeSpan.FromMilliseconds(400)) return;
            lastShips = DateTime.UtcNow;
            var name = orrery.Layout.Name;
            var id = orrery.Layout.Id64;
            bool Here(ShipPosition p) => p != null && (id != 0 && p.Address == id || string.Equals(p.System, name, StringComparison.OrdinalIgnoreCase));
            var list = new List<ShipPosition>();
            try
            {
                var me = Friends.Instance.Me();
                if (Here(me)) list.Add(me);
                list.AddRange(Friends.Instance.Positions().Where(Here));
            }
            catch
            {
                // journal not read yet
            }

            orrery.SetShips(list);
            var sig = string.Join("|", list.Select(p => p.Commander + ":" + p.Where + ":" + p.Source));
            if (sig != shipsSig)
            {
                shipsSig = sig;
                BuildList();
            }

            if (focusCommander != null)
            {
                var it = orrery.Items.FirstOrDefault(i => i.Ship != null && (focusCommander == "\u0001me" ? i.Ship.IsMe : string.Equals(i.Ship.Commander, focusCommander, StringComparison.OrdinalIgnoreCase)));
                if (it != null)
                {
                    focusCommander = null;
                    orrery.FocusOn(it);
                }
            }
        }

        private static Control Gap() => new Border { Width = 1, Height = 22, Background = Look.Line, Margin = new Thickness(4, 0, 10, 6) };

        private static string KindTip(string f) =>
            f == "Stations" ? "Orbital stations, outposts, asteroid bases and megaships" :
            f == "Settlements" ? "Planetary ports and Odyssey settlements (on the surface)" :
            f == "Carriers" ? "Fleet carriers" :
            f == "Ships" ? "Your ship and friends' ships in this system (Galaxy map → Friends)" : "Show " + f.ToLowerInvariant();

        private static string BodyTip(string f) =>
            f == "Bio" ? "Only bodies with biological signals" :
            f == "Geo" ? "Only bodies with geological signals" :
            f == "Rings" ? "Only bodies with rings" :
            f == "Valuable" ? "Only high-value bodies (ELW, water / ammonia worlds, terraformables…)" :
            f == "Bookmarked" ? "Only bodies you bookmarked (select a body and press \"☆ Bookmark\")" :
            "Only " + f.ToLowerInvariant() + " bodies";

        private Tap Pill(string name, bool active, string tip, Action<bool> changed = null)
        {
            if (active) on.Add(name);
            else on.Remove(name);
            var label = T(name, 12.5, active ? Look.OnActivePill : Look.Text, FontWeight.Medium, false);
            var tap = new Tap { Child = label, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Active = active };
            ToolTip.SetTip(tap, tip);
            tap.Click += () =>
            {
                if (!on.Remove(name)) on.Add(name);
                tap.Active = on.Contains(name);
                label.Foreground = tap.Active ? Look.OnActivePill : Look.Text;
                if (changed != null) changed(tap.Active);
                else
                {
                    orrery.InvalidateVisual();
                    BuildList();
                }
            };
            return tap;
        }

        // ------------------------------------------------------------------ filters

        private bool BodyMatches(LayoutBody b)
        {
            if (on.Contains("Landable") && !b.Landable) return false;
            if (on.Contains("Bio") && b.Count("Biological") == 0 && b.Organics.Count == 0) return false;
            if (on.Contains("Geo") && b.Count("Geological") == 0) return false;
            if (on.Contains("Rings") && !b.Rings.Any(r => !r.IsBelt)) return false;
            if (on.Contains("Valuable") && !b.Valuable) return false;
            if (on.Contains("Terraformable") && !b.Terraformable) return false;
            if (on.Contains("Bookmarked") && (orrery.Layout == null || SystemBookmarks.Instance.ForBody(orrery.Layout.Id64, orrery.Layout.Name, b) == null)) return false;
            return true;
        }

        private bool Passes(OrreryItem it)
        {
            switch (it.Kind)
            {
                case OrreryKind.Barycentre: return false;
                case OrreryKind.Star: return on.Contains("Stars");
                case OrreryKind.Planet: return on.Contains("Planets") && BodyMatches(it.Body);
                case OrreryKind.Moon: return on.Contains("Moons") && BodyMatches(it.Body);
                case OrreryKind.Station: return on.Contains("Stations");
                case OrreryKind.Settlement: return on.Contains("Settlements");
                case OrreryKind.Carrier: return on.Contains("Carriers");
                case OrreryKind.Ship: return on.Contains("Ships");
                default: return true;
            }
        }

        // ------------------------------------------------------------------ loading

        private void OnJournal()
        {
            Ui(() =>
            {
                long id;
                string name;
                var lj = LiveJournal.Instance;
                lock (lj.Sync)
                {
                    id = lj.System?.Address ?? 0;
                    name = lj.System?.Name;
                }

                if (id != 0 && id != shownAddress && !string.IsNullOrEmpty(name)) _ = Load(id, name);
            });
        }

        private async Task Load(long id64, string name)
        {
            cts?.Cancel();
            var my = cts = new CancellationTokenSource();
            shownAddress = id64;
            status.Text = "Loading " + name + "…";
            SystemLayout journal = null;
            var lj = LiveJournal.Instance;
            lock (lj.Sync)
            {
                if (lj.System != null && (lj.System.Address == id64 && id64 != 0 || string.Equals(lj.System.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    if (id64 == 0) id64 = lj.System.Address;
                    journal = lj.System.ToLayout(lj.Settlements.ToList());
                }
            }

            SystemLayout layout = null;
            try
            {
                if (id64 == 0)
                {
                    var rec = VisitedDb.Instance.Search(name, 20).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (rec != null && rec.Address > 0) id64 = rec.Address;
                }

                if (id64 == 0) id64 = await Spansh.IdForNameAsync(name, my.Token);
                if (id64 != 0) layout = await Spansh.LayoutAsync(id64, my.Token);
                source = "Spansh" + (string.IsNullOrEmpty(layout?.Updated) ? "" : ", updated " + layout.Updated.Split(' ')[0]);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (my.IsCancellationRequested) return;
                source = journal != null ? "your journal (Spansh: " + ex.GetBaseException().Message + ")" : null;
                if (journal == null)
                {
                    status.Text = ex is Spansh.NotFoundException
                        ? name + ": Spansh has no data for this system yet. Jump there and scan it, and the map fills in from your journal."
                        : "Couldn't load " + name + ": " + ex.GetBaseException().Message;
                    return;
                }
            }

            if (my.IsCancellationRequested) return;
            // the journal knows more when you scanned bodies Spansh doesn't have yet
            if (journal != null && (layout == null || journal.Bodies.Count > layout.Bodies.Count))
            {
                layout = journal;
                source = "your journal";
            }

            if (layout == null)
            {
                status.Text = $"Couldn't find a system called \"{name}\".";
                return;
            }

            if (string.IsNullOrEmpty(layout.Name)) layout.Name = name;
            shownAddress = layout.Id64 != 0 ? layout.Id64 : shownAddress;
            title.Text = layout.Name;
            Title = "ED Toolbox · System map · " + layout.Name;
            orrery.SetLayout(layout);
            lastShips = DateTime.MinValue;
            shipsSig = "";
            UpdateShips();
            var stars = layout.Bodies.Count(b => b.IsStar);
            var stations = layout.AllStations.Count(s => !s.IsSettlement && !s.IsCarrier);
            status.Text = $"{stars} star{(stars == 1 ? "" : "s")} · {layout.Bodies.Count - stars} planets and moons · {stations} stations · {layout.Settlements} settlements · {layout.AllStations.Count(s => s.IsCarrier)} carriers   ·   from {source}" +
                          (follow ? "   ·   follows your jumps" : "");
            ShowHint();
            BuildList();
            if (focusBody != null)
            {
                var it = orrery.Items.FirstOrDefault(i => i.Body != null && string.Equals(i.Body.Name, focusBody, StringComparison.OrdinalIgnoreCase));
                focusBody = null;
                if (it != null) orrery.FocusOn(it);
            }
        }

        // ------------------------------------------------------------------ list

        private static IBrush KindBrush(OrreryItem it)
        {
            if (it.IsBody) return new SolidColorBrush(SystemTree.BodyColor(it.Body));
            if (it.Kind == OrreryKind.Ship) return it.Ship.IsMe ? Orrery.MeBrush : Orrery.FriendBrush;
            return it.Kind == OrreryKind.Carrier ? Look.Purple : it.Kind == OrreryKind.Settlement ? Look.Warn : Look.Info;
        }

        private static string KindName(OrreryItem it)
        {
            switch (it.Kind)
            {
                case OrreryKind.Star: return it.Body.SubType ?? "Star";
                case OrreryKind.Planet:
                case OrreryKind.Moon:
                    return (it.Kind == OrreryKind.Moon ? "Moon · " : "") + (it.Body.SubType ?? "Planet") + (it.Body.Landable ? " · landable" : "");
                case OrreryKind.Ship:
                    return Orrery.ShipKindLine(it.Ship) + " · " + it.Ship.Where;
                default:
                    var st = it.Station;
                    return (st.Type ?? "Station") + (string.IsNullOrEmpty(st.Pads) ? "" : " · " + st.Pads + " pad");
            }
        }

        private void BuildList()
        {
            list.Children.Clear();
            rows.Clear();
            var text = search.Text?.Trim() ?? "";
            var items = orrery.Items.Where(i => i.Kind != OrreryKind.Barycentre && Passes(i))
                              .Where(i => text.Length == 0 || i.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 || (i.Station?.Type ?? i.Body?.SubType ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                              .OrderBy(i => i.Kind == OrreryKind.Ship ? 0 : 1).ThenBy(i => i.DistanceLs ?? double.MaxValue).ThenBy(i => i.IsStation ? 1 : 0).ThenBy(i => i.Name).ToList();
            listHeader.Text = $"{items.Count} shown";
            foreach (var it in items)
            {
                var item = it;
                var name = SystemLayoutParser.ShortName(it.Name, orrery.Layout?.Name);
                if (string.IsNullOrEmpty(name)) name = it.Name;
                var dot = new Border
                {
                    Width = it.IsStation ? 9 : 12, Height = it.IsStation ? 9 : 12, CornerRadius = new CornerRadius(it.IsStation ? 2 : 6), Background = KindBrush(it), VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(it.Kind == OrreryKind.Moon || it.IsStation && it.Kind != OrreryKind.Carrier ? 12 : 0, 0, 0, 0)
                };
                var ls = it.DistanceLs;
                var right = Kit.Dim(it.Ship != null ? (it.Ship.IsMe ? "you" : it.Ship.Age) : ls.HasValue ? (ls.Value < 0.5 ? "arrival" : $"{ls.Value:N0} Ls") : "", 11.5);
                right.VerticalAlignment = VerticalAlignment.Center;
                var badges = new List<string>();
                if (it.Body != null)
                {
                    if (it.Body.Count("Biological") > 0) badges.Add($"{it.Body.Count("Biological")} bio");
                    if (it.Body.Count("Geological") > 0) badges.Add($"{it.Body.Count("Geological")} geo");
                    if (it.Body.Rings.Any(r => !r.IsBelt)) badges.Add("rings");
                    if (it.Body.Valuable) badges.Add("valuable");
                    if (MarkOf(it) != null) badges.Add("🔖 bookmarked");
                }

                var sub = KindName(it) + (badges.Count > 0 ? " · " + string.Join(", ", badges) : "");
                var row = new Tap { Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(10), Normal = Look.Surface2, Child = Dock(right, Hz(8, dot, V(0, T(name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(sub, 11)))) };
                ToolTip.SetTip(row, "Click to select, double click to fly there");
                row.Click += () => orrery.Select(item);
                row.DoubleTapped += (s, e) => orrery.FocusOn(item);
                row.Paint();
                rows[it] = row;
                list.Children.Add(row);
            }

            if (items.Count == 0) list.Children.Add(Kit.Dim(orrery.Items.Count == 0 ? "Nothing loaded yet." : "Nothing matches these filters.", 12));
            HighlightRow(orrery.Selected);
        }

        private void HighlightRow(OrreryItem sel)
        {
            foreach (var kv in rows)
            {
                kv.Value.Normal = kv.Key == sel ? Look.AccentSoft : Look.Surface2;
                kv.Value.Paint();
            }

            if (sel != null && rows.TryGetValue(sel, out var r)) r.BringIntoView();
        }

        // ------------------------------------------------------------------ details

        private void ShowHint()
        {
            details.Children.Clear();
            details.Children.Add(CardHeader("Explore the system", "Click a body or a station"));
            details.Children.Add(Kit.Dim("Left drag moves the map, right drag turns it, the wheel zooms where the pointer is (right down to a planet's surface), double click a body to fly to it and its moons. Every label shows the distance from the star you jump in at.", 12));
        }

        private void ShowDetails(OrreryItem it)
        {
            HighlightRow(it);
            details.Children.Clear();
            if (it == null)
            {
                ShowHint();
                return;
            }

            var name = SystemLayoutParser.ShortName(it.Name, orrery.Layout?.Name);
            if (string.IsNullOrEmpty(name)) name = it.Name;
            var kindChip = Chip(it.Kind == OrreryKind.Moon ? "Moon" : it.Kind.ToString(), Look.Surface2, KindBrush(it));
            details.Children.Add(Dock(Hz(6,
                Btn("Fly to", () => orrery.FocusOn(it), BtnKind.Soft, "Centre the view on it"),
                Btn("⧉", () => Copy(this, it.Name), BtnKind.Ghost, "Copy the name")), kindChip));
            details.Children.Add(T(name, 20, Look.Text, FontWeight.SemiBold));
            if (it.Ship != null)
            {
                var sp = it.Ship;
                details.Children.Add(Kit.Dim(Orrery.ShipKindLine(sp), 12.5));
                details.Children.Add(T(char.ToUpper(sp.Where[0]) + sp.Where.Substring(1), 13, Look.AccentText, FontWeight.Medium));
                if (!string.IsNullOrEmpty(sp.Ship)) details.Children.Add(KeyValue("Ship", (sp.ShipName != null ? sp.ShipName + " · " : "") + sp.Ship));
                if (sp.Alt.HasValue && !sp.Docked && !sp.Landed) details.Children.Add(KeyValue("Altitude", sp.Alt.Value >= 10000 ? $"{sp.Alt.Value / 1000:N0} km" : $"{sp.Alt.Value:N0} m"));
                if (!sp.IsMe) details.Children.Add(KeyValue("Updated", sp.Age + " · from " + sp.Source));
                if (it.Parent != null && it.Parent.Kind == OrreryKind.Star && string.IsNullOrEmpty(sp.Body) && !sp.Docked)
                    details.Children.Add(Kit.Dim("Shown next to the arrival star: " + (sp.Source == "EDSM" || sp.Source == "Shared folder" ? sp.Source + " only knows the system." : "not near a body or station right now."), 11.5));
                return;
            }

            var ls = it.DistanceLs;
            if (ls.HasValue) details.Children.Add(T(ls.Value < 0.5 ? "The arrival star" : $"{ls.Value:N0} Ls from the arrival star", 13, Look.AccentText, FontWeight.Medium));

            if (it.Station != null)
            {
                var st = it.Station;
                details.Children.Add(Kit.Dim(KindName(it), 12.5));
                if (!string.IsNullOrEmpty(st.Body)) details.Children.Add(KeyValue(it.Kind == OrreryKind.Settlement ? "On" : "Orbits", SystemLayoutParser.ShortName(st.Body, orrery.Layout?.Name)));
                else if (it.NearBody && it.Parent?.Body != null) details.Children.Add(KeyValue("Near", SystemLayoutParser.ShortName(it.Parent.Name, orrery.Layout?.Name) + " (same distance from arrival)"));
                if (!string.IsNullOrEmpty(st.Economy)) details.Children.Add(KeyValue("Economy", st.Economy));
                if (!string.IsNullOrEmpty(st.Faction)) details.Children.Add(KeyValue("Faction", st.Faction));
                var pads = new[] { st.LargePads > 0 ? $"{st.LargePads} L" : null, st.MediumPads > 0 ? $"{st.MediumPads} M" : null, st.SmallPads > 0 ? $"{st.SmallPads} S" : null }.Where(x => x != null).ToList();
                if (pads.Count > 0) details.Children.Add(KeyValue("Pads", string.Join(" · ", pads)));
                if (st.Services.Count > 0)
                {
                    var wrap = new WrapPanel();
                    foreach (var s in st.Services.Take(18))
                    {
                        var c = Chip(s, Look.Surface2, Look.Dim, 10.5);
                        c.Margin = new Thickness(0, 0, 4, 4);
                        wrap.Children.Add(c);
                    }

                    details.Children.Add(wrap);
                }

                return;
            }

            var b = it.Body;
            details.Children.Add(Kit.Dim(KindName(it), 12.5));
            var mark = MarkOf(it);
            var layoutNow = orrery.Layout;
            var markBtn = Btn(mark != null ? "🔖 Edit bookmark" : "☆ Bookmark this body", () => _ = BookmarkDialog.Open(this, layoutNow.Name, layoutNow.Id64, layoutNow, b, layoutNow.Coords),
                mark != null ? BtnKind.Soft : BtnKind.Ghost, "Mark it to come back to, with a note (saved in ED Toolbox)");
            markBtn.HorizontalAlignment = HorizontalAlignment.Left;
            details.Children.Add(markBtn);
            if (mark != null && (mark.Reason != null || !string.IsNullOrEmpty(mark.Note)))
                details.Children.Add(new Border { Background = Look.WarnSoft, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8), Child = T("🔖 " + (mark.Reason ?? "") + (mark.Reason != null && !string.IsNullOrEmpty(mark.Note) ? ": " : "") + (mark.Note ?? ""), 12.5, Look.Text) });
            void KV(string k, string v)
            {
                if (!string.IsNullOrEmpty(v)) details.Children.Add(KeyValue(k, v));
            }

            if (b.IsStar)
            {
                KV("Class", (b.SpectralClass ?? "") + (string.IsNullOrEmpty(b.Luminosity) ? "" : " " + b.Luminosity));
                KV("Mass", b.SolarMasses.HasValue ? $"{b.SolarMasses:0.###} solar masses" : null);
                KV("Radius", b.SolarRadius.HasValue ? $"{b.SolarRadius:0.###} solar radii" : null);
                KV("Temperature", b.Temperature.HasValue ? $"{b.Temperature:N0} K" : null);
                KV("Scoopable", b.Scoopable ? "yes" : "no");
                KV("Age", b.Age.HasValue ? $"{b.Age:N0} million years" : null);
            }
            else
            {
                KV("Gravity", b.Gravity.HasValue ? $"{b.Gravity:0.00} g" : null);
                KV("Temperature", b.Temperature.HasValue ? $"{b.Temperature:N0} K" : null);
                KV("Radius", b.Radius.HasValue ? $"{b.Radius:N0} km" : null);
                KV("Atmosphere", string.IsNullOrEmpty(b.Atmosphere) ? null : b.Atmosphere);
                KV("Volcanism", string.IsNullOrEmpty(b.Volcanism) ? null : b.Volcanism);
                KV("Terraforming", b.Terraformable ? "terraformable" : null);
                KV("Landable", b.Landable ? "yes" : "no");
                KV("Value", ShortCr(b.Payout(true, false, false)) + " mapped");
            }

            KV("Orbit", b.OrbitDays.HasValue ? $"{(b.OrbitDays.Value >= 1 ? b.OrbitDays.Value.ToString("N1") + " days" : (b.OrbitDays.Value * 24).ToString("N1") + " h")}" + (b.SemiMajorAxisAu.HasValue ? $" · {b.SemiMajorAxisAu:0.####} AU" : "") : null);
            KV("Day", b.RotationDays.HasValue ? (b.TidallyLocked ? "tidally locked" : Math.Abs(b.RotationDays.Value) >= 1 ? $"{Math.Abs(b.RotationDays.Value):N1} days" : $"{Math.Abs(b.RotationDays.Value) * 24:N1} h") : null);
            var signals = b.Signals.Where(s => s.Value > 0).Select(s => $"{s.Value} {s.Key.ToLowerInvariant()}").ToList();
            KV("Signals", signals.Count > 0 ? string.Join(", ", signals) : null);
            KV("Genera", b.Genuses.Count > 0 ? string.Join(", ", b.Genuses) : null);
            foreach (var r in b.Rings) KV(r.IsBelt ? "Belt" : "Ring", (r.Type ?? "") + (r.Hotspots.Count > 0 ? " · hotspots: " + string.Join(", ", r.Hotspots.Select(h => $"{h.Value} {h.Key}")) : ""));

            var here = orrery.Items.Where(i => i.IsStation && i.Parent == it).ToList();
            var moons = orrery.Items.Where(i => i.IsBody && i.Parent != null && (i.Parent == it || i.Parent.Kind == OrreryKind.Barycentre && i.Parent.Parent == it)).ToList();
            if (here.Count + moons.Count > 0)
            {
                details.Children.Add(Sep());
                foreach (var x in moons.Concat(here))
                {
                    var target = x;
                    var row = new Tap { Padding = new Thickness(8, 5), CornerRadius = new CornerRadius(8), Normal = Look.Surface2,
                        Child = Dock(Kit.Dim(target.DistanceLs.HasValue ? $"{target.DistanceLs:N0} Ls" : "", 11), T(SystemLayoutParser.ShortName(target.Name, orrery.Layout?.Name) + "  ·  " + KindName(target), 12, Look.Text, FontWeight.Normal, false)) };
                    row.Click += () => orrery.FocusOn(target);
                    row.Paint();
                    details.Children.Add(row);
                }
            }
        }
    }
}
