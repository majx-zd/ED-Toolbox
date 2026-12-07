using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Every system on the route plotted in the galaxy map (NavRoute.json) with what's there, loaded ahead of you from
    /// Spansh. Click a system for its tree; "Layout window" opens it on its own (second monitor).
    /// </summary>
    public class SurveyPage : Page
    {
        private class HopRow
        {
            public RouteHop Hop;
            public Tap Tap;
            public WrapPanel Chips;
            public StackPanel Detail;
            public TextBlock Name;
            public SystemLayout Layout;
            public bool NotFound, Loading;
            public string Error;
            public List<EdsmDiscovery.Discovery> Discovery;
        }

        private static readonly string[] FilterNames = { "Bio + valuable", "Exobiology", "Valuable bodies", "Geological", "Stations", "Traders / brokers", "Hotspots", "Not in Spansh", "Not visited", "Hide visited", "Bookmarked" };
        private readonly StackPanel listPanel = new StackPanel { Spacing = 8 };
        private readonly List<HopRow> rows = new List<HopRow>();
        private readonly HashSet<string> active = new HashSet<string>();
        private readonly SystemTree tree = new SystemTree(false);
        private readonly TextBlock treeTitle = H("Pick a system on the route");
        private readonly TextBlock treeStatus = Kit.Dim("", 11.5);
        private readonly StackPanel treeNotes = new StackPanel { Spacing = 6 };
        private readonly DispatcherTimer timer;
        private DateTime routeStamp = DateTime.MinValue;
        private CancellationTokenSource loader;
        private HopRow selected;
        private string lastCurrent, subtitle = "";
        private int autoLoad = 40;

        public override string Title => "Route survey";
        public override string Subtitle => subtitle;
        public override Control Tools => Hz(8, Btn("Load all", () =>
        {
            autoLoad = 1000;
            StartLoader();
        }, BtnKind.Soft, "Load every system on the route from Spansh"), Btn("Reload route", () => CheckRoute(true), BtnKind.Ghost));

        public SurveyPage()
        {
            var chips = new WrapPanel();
            foreach (var name in FilterNames)
            {
                var label = T(name, 12.5, Look.Text, FontWeight.Medium, false);
                var tap = new Tap { Child = label, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Margin = new Thickness(0, 0, 6, 6) };
                var n = name;
                tap.Click += () =>
                {
                    if (!active.Remove(n)) active.Add(n);
                    tap.Active = active.Contains(n);
                    label.Foreground = tap.Active ? Look.OnActivePill : Look.Text;
                    ApplyFilter();
                };
                tap.Paint();
                chips.Children.Add(tap);
            }

            tree.StatusChanged += s => treeStatus.Text = s;
            tree.Clear("Click a system on the route to see its bodies, stations and signals here.");
            var layoutBtn = Btn("Layout window ⧉", () =>
            {
                if (selected?.Hop.Address > 0) LayoutWindow.Open(selected.Hop.Address, selected.Hop.Name);
            }, BtnKind.Dark, "Open this system's layout in its own window (second monitor)");
            var markBtn = Btn("☆ Bookmark", () =>
            {
                if (selected != null) _ = BookmarkDialog.Open(this, selected.Hop.Name, selected.Hop.Address, selected.Layout ?? tree.Layout, null, selected.Hop.StarPos);
            }, BtnKind.Soft, "Mark this system (or one of its bodies) to come back to, with a note");
            var treeCard = Card(V(10, Dock(Hz(6, Btn("Copy", () => { if (selected != null) Copy(this, selected.Hop.Name); }, BtnKind.Ghost), markBtn, layoutBtn), V(2, treeTitle, treeStatus)), treeNotes, tree), 18);
            var listScroll = Scroll(listPanel);
            listScroll.Padding = new Thickness(0, 0, 12, 0);
            Border Key(string text, IBrush edge, IBrush fill)
            {
                var b = new Border { Child = T(text, 11.5, Look.Text, FontWeight.Medium, false), Background = fill, BorderBrush = edge, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2) };
                return b;
            }

            var legend = Hz(8, Kit.Dim("Highlighted:", 11.5), Key("exobiology", Look.Good, Look.GoodSoft), Key("valuable bodies to scan", Look.Warn, Look.WarnSoft), Key("★ both", Look.Purple, new SolidColorBrush(Look.Purple.Color, 0.16)));
            foreach (var c in legend.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;
            Content = Toolbar(V(6, chips, legend), Cols("*,*", 18, listScroll, treeCard));

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (s, e) => CheckRoute(false);
            LiveJournal.Instance.JournalEvent += e =>
            {
                var n = (string)e["event"];
                if (n == "NavRoute" || n == "NavRouteClear") Ui(() => DispatcherTimer.RunOnce(() => CheckRoute(false), TimeSpan.FromMilliseconds(400)));
            };
            CommanderTracker.Instance.Changed += () => Ui(UpdateCurrent);
            SystemBookmarks.Instance.Changed += () => Ui(() =>
            {
                foreach (var r in rows) Summary(r);
                ShowNotes();
                ApplyFilter();
            });
        }

        /// <summary>The selected system's bookmarks (notes) and who discovered it, above its tree.</summary>
        private void ShowNotes()
        {
            treeNotes.Children.Clear();
            var row = selected;
            if (row == null) return;
            var notes = BookmarkDialog.NotesFor(row.Hop.Name, row.Hop.Address, row.Layout ?? tree.Layout, this);
            if (notes != null) treeNotes.Children.Add(notes);
            var disc = new StackPanel { Spacing = 4 };
            treeNotes.Children.Add(disc);
            DiscoveryInfo.FillSystem(disc, row.Hop.Name, row.Hop.Address, () => selected == row);
        }

        protected override void OnShown()
        {
            timer.Start();
            CheckRoute(false);
        }

        protected override void OnHidden() => timer.Stop();

        public static Color StarColor(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return Colors.Gray;
            if (cls == "N") return Color.FromRgb(0x9F, 0xE8, 0xFF);
            if (cls.StartsWith("D")) return Color.FromRgb(0xE8, 0xEC, 0xFF);
            if (cls == "H" || cls == "SupermassiveBlackHole") return Color.FromRgb(0x30, 0x30, 0x38);
            return SystemTree.BodyColor(new LayoutBody { Type = "Star", SubType = cls });
        }

        private string routeHash;

        /// <summary>
        /// Re-reads NavRoute.json every few seconds and when the journal says the route changed. Compares the content, not
        /// only the file time: Windows doesn't always update the time while the game still has the file open.
        /// </summary>
        public void CheckRoute(bool force)
        {
            List<RouteHop> hops;
            DateTime stamp;
            string hash;
            try
            {
                var path = System.IO.Path.Combine(App.JournalFolder, "NavRoute.json");
                string text = "";
                if (File.Exists(path))
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream))
                        text = reader.ReadToEnd();
                hash = text.Length + ":" + text.GetHashCode();
                if (!force && hash == routeHash)
                {
                    UpdateCurrent();
                    return;
                }

                hops = string.IsNullOrWhiteSpace(text) ? new List<RouteHop>() : NavRoute.Parse(text);
                stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch (Exception ex)
            {
                // the game may be half-way through writing it: try again on the next tick
                subtitle = "Reading NavRoute.json… (" + ex.GetBaseException().Message + ")";
                NotifyHeader();
                return;
            }

            routeHash = hash;
            routeStamp = stamp;
            autoLoad = 40;
            Build(hops);
        }

        private void Build(List<RouteHop> hops)
        {
            loader?.Cancel();
            rows.Clear();
            listPanel.Children.Clear();
            selected = null;
            lastCurrent = null;
            treeTitle.Text = "Pick a system on the route";
            treeNotes.Children.Clear();
            tree.Clear("Click a system on the route to see its bodies, stations and signals here.");
            if (hops.Count == 0)
            {
                subtitle = "No route plotted";
                NotifyHeader();
                listPanel.Children.Add(Card(Empty("Plot a route in the galaxy map: it shows up here automatically (read from NavRoute.json in your journal folder).", "⤳")));
                return;
            }

            foreach (var hop in hops)
            {
                var row = new HopRow { Hop = hop };
                var dot = new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(StarColor(hop.StarClass)), VerticalAlignment = VerticalAlignment.Center };
                var index = T(hop.Index == 0 ? "start" : hop.Index.ToString(), 11.5, Look.Faint, FontWeight.SemiBold, false);
                index.Width = 34;
                index.VerticalAlignment = VerticalAlignment.Center;
                row.Name = T(hop.Name, 14, Look.Text, FontWeight.SemiBold, false);
                row.Chips = new WrapPanel();
                row.Detail = new StackPanel { Spacing = 1, Margin = new Thickness(0, 3, 0, 0) };
                var cls = hop.Neutron ? Info("Neutron") : hop.WhiteDwarf ? Warn("White dwarf") : hop.Scoopable ? Good("Scoop " + hop.StarClass) : Chip(hop.StarClass ?? "?");
                var right = V(0, T(hop.Index == 0 ? "" : $"{hop.JumpLy:N1} ly", 13, Look.Dim, FontWeight.Medium, false), cls);
                right.HorizontalAlignment = HorizontalAlignment.Right;
                var left = Hz(10, index, dot, V(2, row.Name, row.Chips, row.Detail));
                var tap = row.Tap = new Tap { Child = Dock(right, left), Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(16), Normal = Look.Surface, ActiveBrush = Look.AccentSoft };
                tap.Click += () => Select(row);
                tap.Paint();
                rows.Add(row);
                listPanel.Children.Add(tap);
                Summary(row);
            }

            UpdateCurrent();
            StartLoader();
        }

        private async void Select(HopRow row)
        {
            if (selected != null) selected.Tap.Active = false;
            selected = row;
            row.Tap.Active = true;
            treeTitle.Text = row.Hop.Name;
            ShowNotes();
            if (row.Layout != null) tree.SetLayout(row.Layout);
            else await tree.LoadAsync(row.Hop.Address, row.Hop.Name);
        }

        private int CurrentIndex() => rows.FindIndex(r => string.Equals(r.Hop.Name, CommanderTracker.Instance.System, StringComparison.OrdinalIgnoreCase));

        private void UpdateCurrent()
        {
            var current = CommanderTracker.Instance.System;
            if (string.Equals(current, lastCurrent, StringComparison.OrdinalIgnoreCase) && rows.Count > 0) return;
            lastCurrent = current;
            var index = CurrentIndex();
            foreach (var r in rows)
            {
                var here = r.Hop.Index == index;
                r.Name.Foreground = here ? Look.AccentText : Look.Text;
                r.Tap.Opacity = index >= 0 && r.Hop.Index < index ? 0.55 : 1;
                r.Tap.Normal = here ? Look.AccentSoft : Look.Surface;
                r.Tap.Paint();
            }

            if (rows.Count > 0)
            {
                var total = rows.Sum(r => r.Hop.JumpLy);
                subtitle = $"{rows[0].Hop.Name} → {rows[rows.Count - 1].Hop.Name}   ·   {rows.Count - 1} jumps   ·   {total:N0} ly" +
                           (index >= 0 ? $"   ·   you're at jump {index}, {rows.Count - 1 - index} to go" : "");
                NotifyHeader();
            }

            ApplyFilter();
        }

        private void StartLoader()
        {
            loader?.Cancel();
            var cts = loader = new CancellationTokenSource();
            LoadAhead(cts);
        }

        private async void LoadAhead(CancellationTokenSource cts)
        {
            var start = Math.Max(0, CurrentIndex());
            var queue = rows.Skip(start).Concat(rows.Take(start)).Where(r => r.Layout == null && !r.NotFound).Take(autoLoad).ToList();
            foreach (var row in queue)
            {
                if (cts.IsCancellationRequested) return;
                await Load(row, cts.Token);
                try
                {
                    await Task.Delay(Spansh.CachedLayout(row.Hop.Address) != null ? 250 : 50, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            ApplyFilter();
        }

        private async Task Load(HopRow row, CancellationToken token)
        {
            if (row.Layout != null || row.NotFound || row.Loading || row.Hop.Address == 0) return;
            row.Loading = true;
            Summary(row);
            try
            {
                row.Layout = await Spansh.LayoutAsync(row.Hop.Address, token);
                row.Error = null;
            }
            catch (Spansh.NotFoundException)
            {
                row.NotFound = true;
            }
            catch (OperationCanceledException)
            {
                row.Loading = false;
                Summary(row);
                return;
            }
            catch (Exception ex)
            {
                row.Error = ex.GetBaseException().Message;
            }

            // who discovered it (EDSM): the name Spansh / ED Discovery don't show
            try
            {
                if (row.Discovery == null && !token.IsCancellationRequested) row.Discovery = await DiscoveryInfo.GetAsync(row.Hop.Name);
            }
            catch
            {
                // EDSM offline or busy: the row works without it
            }

            row.Loading = false;
            Summary(row);
        }

        private void Summary(HopRow r)
        {
            var c = r.Chips;
            c.Children.Clear();
            void Add(Border b)
            {
                b.Margin = new Thickness(0, 4, 6, 0);
                c.Children.Add(b);
            }

            var visited = VisitedDb.Instance.Get(r.Hop.Address, r.Hop.Name);
            var marks = SystemBookmarks.Instance.ForSystem(r.Hop.Address, r.Hop.Name);
            if (marks.Count > 0) Add(Warn("🔖 " + (marks.Select(m => m.Reason).FirstOrDefault(x => x != null) ?? "bookmarked") + (marks.Count > 1 ? $" ×{marks.Count}" : "")));
            if (visited != null) Add(Info(visited.FullyScanned ? "✓ scanned by you" : "visited"));
            if (r.Loading) Add(Chip("loading…"));
            else if (r.NotFound) Add(Good("not in Spansh: undiscovered?"));
            else if (r.Error != null) Add(Bad("error"));
            else if (r.Layout != null)
            {
                var l = r.Layout;
                if (l.BioSignals > 0) Add(Good($"{l.BioSignals} bio on {l.BioBodies}"));
                if (l.GeoSignals > 0) Add(Warn($"{l.GeoSignals} geo"));
                if (l.ValuableBodies > 0) Add(AccentChip($"★ {l.ValuableBodies} · {ShortCr(l.EstimatedValue)}"));
                if (l.Ports > 0) Add(Chip($"{l.Ports} stations"));
                if (l.Settlements > 0) Add(Chip($"{l.Settlements} settlements"));
                if (l.Has("Material Trader") || l.Has("Technology Broker")) Add(AccentChip("trader / broker"));
                if (l.Hotspots > 0) Add(Info($"{l.Hotspots} hotspots"));
                if (c.Children.Count == 0 || (c.Children.Count == 1 && visited != null)) Add(Chip($"{l.Bodies.Count} bodies known"));
            }

            Details(r, visited);
            Highlight(r, visited);
        }

        /// <summary>Which bodies have exobiology and which are worth scanning, plus FSS completeness (everyone's vs yours), right in the list.</summary>
        private static void Details(HopRow r, SystemRecord visited)
        {
            var d = r.Detail;
            d.Children.Clear();
            var l = r.Layout;
            string Short(string body) => body != null && body.StartsWith(r.Hop.Name + " ", StringComparison.OrdinalIgnoreCase) ? body.Substring(r.Hop.Name.Length + 1) : body;
            TextBlock Line(string text, IBrush brush)
            {
                var t = T(text, 11.5, brush, FontWeight.Medium);
                t.TextWrapping = TextWrapping.Wrap;
                t.MaxWidth = 470;
                return t;
            }

            if (l != null)
            {
                // Spansh knows the body = someone discovered it already; an unknown system can still pay the ×2.6 first-discovery bonus
                var bio = l.Bodies.Where(b => b.Count("Biological") > 0).OrderBy(b => b.DistanceLs ?? 0).ToList();
                if (bio.Count > 0)
                {
                    long lo = 0, hi = 0;
                    var items = new List<string>();
                    foreach (var b in bio)
                    {
                        var o = BioPredict.Outlook(b, l);
                        var ff = b.WasFootfalled == false || o?.FirstFootfall == true;
                        var range = o != null && o.MaxValue > 0 ? Range(o.MinValue * (ff ? 5 : 1), o.MaxValue * (ff ? 5 : 1)) : "";
                        if (o != null)
                        {
                            lo += o.MinValue * (ff ? 5 : 1);
                            hi += o.MaxValue * (ff ? 5 : 1);
                        }

                        items.Add($"{Short(b.Name)} {b.Count("Biological")} bio" + (range.Length > 0 ? " " + range : "") + (ff ? " ×5 FF" : "") + (b.DistanceLs > 0 ? $" · {b.DistanceLs:N0} ls" : ""));
                    }

                    d.Children.Add(Line("🌿 Exobiology" + (hi > 0 ? $" ({Range(lo, hi)})" : "") + ": " + string.Join(", ", items), Look.Good));
                }

                var val = l.Bodies.Where(b => b.Valuable && !b.IsStar).OrderByDescending(b => b.EstimatedScan).ToList();
                if (val.Count > 0)
                {
                    var dss = val.Where(b => visited?.Mapped.Contains(b.BodyId) != true).Sum(b => b.Payout(true, false, false));
                    d.Children.Add(Line($"★ DSS ({ShortCr(dss)}): " + string.Join(", ", val.Take(6).Select(b =>
                        $"{Short(b.Name)} {Abbrev(b)} {ShortCr(b.Payout(true, false, false))}" + (visited?.Mapped.Contains(b.BodyId) == true ? " ✓mapped" : visited?.Scanned.Contains(b.BodyId) == true ? " ✓scanned" : ""))) + (val.Count > 6 ? $" +{val.Count - 6} more" : ""), Look.Warn));
                }

                if (l.Bodies.Count == 0 && visited == null)
                    d.Children.Add(Line("✦ Not on Spansh: possibly undiscovered, first discovery pays ×2.6 (×9.6 with first mapping)", Look.AccentText));
            }
            else if (visited == null)
                d.Children.Add(Line("✦ Not on Spansh: possibly undiscovered, first discovery pays ×2.6 (×9.6 with first mapping)", Look.AccentText));

            // FSS: how much of the system is known publicly (somebody scanned it before) and how much you scanned
            var total = l?.BodyCount > 0 ? l.BodyCount : visited?.BodyCount ?? 0;
            var parts = new List<string>();
            if (l != null && total > 0) parts.Add($"FSS (Spansh, others): {Math.Min(100, l.Bodies.Count * 100 / total)}% · {l.Bodies.Count} / {total} bodies");
            else if (l != null && l.Bodies.Count > 0) parts.Add($"FSS (Spansh, others): {l.Bodies.Count} bodies known, total unknown");
            if (visited != null)
            {
                var mineTotal = visited.BodyCount ?? total;
                parts.Add(mineTotal > 0 ? $"you: {(visited.FullyScanned ? 100 : Math.Min(100, visited.Scanned.Count * 100 / mineTotal))}% ({visited.Scanned.Count} / {mineTotal})" : $"you: {visited.Scanned.Count} scanned");
            }

            if (parts.Count > 0) d.Children.Add(Line("◎ " + string.Join("   ·   ", parts), Look.Dim));
            var who = DiscoveryInfo.ShortLine(r.Discovery);
            if (who != null) d.Children.Add(Line("⚑ " + (who == "not on EDSM" ? "Not on EDSM: nobody reported it there" : char.ToUpper(who[0]) + who.Substring(1) + " (EDSM)"), who == "not on EDSM" ? Look.AccentText : Look.Dim));
            var note = SystemBookmarks.Instance.ForSystem(r.Hop.Address, r.Hop.Name).Select(m => m.Note).FirstOrDefault(n => !string.IsNullOrEmpty(n));
            if (note != null) d.Children.Add(Line("🔖 " + note, Look.Warn));
        }

        private static string Range(long lo, long hi) => lo == hi || lo <= 0 ? ShortCr(hi) : $"{Charts.Short(lo)}–{ShortCr(hi)}";

        private static string Abbrev(LayoutBody b)
        {
            var t = b.SubType ?? "";
            var s = t == "Earth-like world" ? "ELW" : t == "Water world" ? "WW" : t == "Ammonia world" ? "AW" : t.Contains("metal") ? "HMC" : t.Contains("Metal") ? "Metal" : t.Contains("Rocky") ? "Rocky" : t.Contains("giant") ? "GG" : "";
            return (b.Terraformable ? "TF " : "") + s;
        }

        /// <summary>
        /// Marks the systems worth stopping at: green = exobiology, gold = valuable bodies to scan / map,
        /// purple with a badge = both. Value you've already scanned yourself doesn't count.
        /// </summary>
        private static void Highlight(HopRow r, SystemRecord visited)
        {
            var l = r.Layout;
            var bio = l?.BioSignals > 0;
            var value = l?.ValuableBodies > 0 && visited?.FullyScanned != true;
            IBrush edge = null, fill = Look.Surface;
            var width = 1.5;
            if (bio && value)
            {
                edge = Look.Purple;
                fill = new SolidColorBrush(Look.Purple.Color, 0.16);
                width = 2.5;
                var badge = Chip("★ bio + value", new SolidColorBrush(Look.Purple.Color, 0.28), Look.Purple, 11);
                badge.Margin = new Thickness(0, 4, 6, 0);
                r.Chips.Children.Insert(0, badge);
            }
            else if (bio)
            {
                edge = Look.Good;
                fill = Look.GoodSoft;
            }
            else if (value)
            {
                edge = Look.Warn;
                fill = Look.WarnSoft;
            }

            r.Tap.Normal = fill;
            r.Tap.BorderBrush = edge ?? Brushes.Transparent;
            r.Tap.BorderThickness = new Thickness(edge == null ? 0 : width);
            r.Tap.Paint();
        }

        private bool On(string n) => active.Contains(n);

        private void ApplyFilter()
        {
            foreach (var r in rows)
            {
                var l = r.Layout;
                var visited = VisitedDb.Instance.Get(r.Hop.Address, r.Hop.Name) != null;
                var show = true;
                if (On("Bio + valuable") && !(l?.BioSignals > 0 && l.ValuableBodies > 0)) show = false;
                if (On("Exobiology") && !(l?.BioSignals > 0)) show = false;
                if (On("Valuable bodies") && !(l?.ValuableBodies > 0)) show = false;
                if (On("Geological") && !(l?.GeoSignals > 0)) show = false;
                if (On("Stations") && !(l?.Ports + l?.Settlements > 0)) show = false;
                if (On("Traders / brokers") && !(l != null && (l.Has("Material Trader") || l.Has("Technology Broker")))) show = false;
                if (On("Hotspots") && !(l?.Hotspots > 0)) show = false;
                if (On("Not in Spansh") && !r.NotFound) show = false;
                if ((On("Not visited") || On("Hide visited")) && visited) show = false;
                if (On("Bookmarked") && !SystemBookmarks.Instance.Has(r.Hop.Address, r.Hop.Name)) show = false;
                r.Tap.IsVisible = show;
            }
        }
    }

    /// <summary>A system's layout in its own window (for a second monitor).</summary>
    public class LayoutWindow : Window
    {
        public static void Open(long id64, string name) => new LayoutWindow(id64, name).Show();

        /// <summary>Opens a system by name (typed or pasted in the global search): your history first, then Spansh.</summary>
        public static Window OpenByName(string name)
        {
            name = (name ?? "").Trim().Trim('"', '\'', '\u201C', '\u201D').Trim();
            if (name.Length == 0) return null;
            var w = new LayoutWindow(0, name);
            w.Show();
            return w;
        }

        private async Task Resolve(SystemTree tree, string name)
        {
            tree.Clear("Looking up " + name + "…");
            long id = 0;
            var rec = VisitedDb.Instance.Search(name, 20).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            if (rec != null && rec.Address > 0) id = rec.Address;
            LiveJournal lj = LiveJournal.Instance;
            SystemLayout journal = null;
            lock (lj.Sync)
            {
                if (lj.System != null && string.Equals(lj.System.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (id == 0) id = lj.System.Address;
                    journal = lj.System.ToLayout();
                }
            }

            try
            {
                if (id == 0) id = await Spansh.IdForNameAsync(name, CancellationToken.None);
            }
            catch
            {
                // offline: fall through
            }

            if (id == 0)
            {
                if (journal != null) tree.SetLayout(journal);
                else tree.Clear($"Couldn't find a system called \"{name}\". Check the spelling (or Spansh may be unreachable).");
                return;
            }

            await tree.LoadAsync(id, name);
            if (tree.Layout == null && journal != null) tree.SetLayout(journal);
        }

        private LayoutWindow(long id64, string name)
        {
            Title = "ED Toolbox · " + name;
            Width = 1100;
            Height = 780;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);
            var tree = new SystemTree();
            var status = Kit.Dim("", 11.5);
            tree.StatusChanged += s => status.Text = s;
            var title = Title(name);
            title.FontSize = 30;
            var root = new DockPanel { Margin = new Thickness(26, 18, 26, 20) };
            var map3d = Btn("3D map ⧉", () => SystemMapWindow.Open(tree.Layout?.Id64 ?? id64, tree.Layout?.Name ?? name), BtnKind.Soft, "The system as a 3D orrery in its own window");
            map3d.VerticalAlignment = VerticalAlignment.Top;
            var head = Dock(map3d, V(2, title, status));
            head.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            root.Children.Add(head);
            root.Children.Add(Card(tree));
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
            Opened += async (s, e) =>
            {
                if (id64 > 0) await tree.LoadAsync(id64, name);
                else await Resolve(tree, name);
                if (!string.IsNullOrEmpty(tree.Layout?.Name))
                {
                    title.Text = tree.Layout.Name;
                    Title = "ED Toolbox · " + tree.Layout.Name;
                }
            };
        }
    }
}
