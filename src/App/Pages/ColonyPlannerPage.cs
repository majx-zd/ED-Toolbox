using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Plan a colonised system: the system as a tree (stars, planets, moons, rings) with every body's features, facility
    /// slots and the economy a port there starts with; existing and planned facilities on each body; tier points in build
    /// order, system effects, estimated economies, unlocks and what's still to haul. Works with ravencolonial.com plans.
    /// </summary>
    public class ColonyPlannerPage : Page, ISearchTarget
    {
        private Colonisation.SystemPlan plan;
        private SystemLayout layout;
        private Colonisation.PlannedSite selected;
        private ColonyModel.Result calc;
        private string subtitle = "Pick a system to plan";
        private readonly AutoCompleteBox systemBox = SystemBox("System name…");
        private readonly WrapPanel mine = new WrapPanel();
        private readonly ContentControl body = new ContentControl();
        private readonly TextBlock status = Kit.Dim("", 11.5);
        private readonly HashSet<int> collapsed = new HashSet<int>();
        private CancellationTokenSource cts;
        private bool dirty, hideEmpty, builtOnly;

        public override string Title => plan?.System ?? "System planner";
        public override string Subtitle => subtitle;

        public ColonyPlannerPage()
        {
            systemBox.Width = 300;
            systemBox.KeyDown += (s, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter) OpenSystem(systemBox.Text);
            };
            var open = Btn("Open", () => OpenSystem(systemBox.Text), BtnKind.Primary);
            var raven = Btn("Import from Raven Colonial", ImportRaven, BtnKind.Soft, "Load the plan saved for this system on ravencolonial.com (sites in build order, slots, reserves)");
            var save = Btn("Save", SavePlan, BtnKind.Primary, "Saved in %APPDATA%\\ED Toolbox\\colonisation");
            var web = Btn("ravencolonial.com", () => Kit.Open("https://ravencolonial.com/#sys=" + Uri.EscapeDataString(plan?.System ?? systemBox.Text ?? "")), BtnKind.Ghost, "Open this system on ravencolonial.com");
            var bar = Hz(10, systemBox, open, save, raven, web);
            foreach (var c in bar.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;
            Content = Toolbar(V(8, bar, mine, status), body);
            Live(() =>
            {
                FillMine();
                Build();
            }, f => LiveJournal.Instance.Changed += f, f => FrontierApi.Instance.Changed += f);
        }

        public void ShowSearch(string text) => OpenSystem(text);

        private void FillMine()
        {
            mine.Children.Clear();
            var names = new List<(string name, string why)>();
            foreach (var s in Colonisation.ClaimedSystems(LiveJournal.Instance.Folder ?? NavRoute.DefaultJournalFolder)) names.Add((s, "claimed"));
            List<ConstructionDepot> depots;
            lock (LiveJournal.Instance.Sync) depots = LiveJournal.Instance.Depots.Values.ToList();
            foreach (var d in depots.Where(d => !string.IsNullOrEmpty(d.System))) names.Add((d.System, "construction"));
            foreach (var s in Colonisation.SavedSystems()) names.Add((s, "saved plan"));
            if (names.Count == 0) return;
            mine.Children.Add(new Border { Child = Kit.Dim("Your systems:", 12), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) });
            foreach (var g in names.GroupBy(n => n.name, StringComparer.OrdinalIgnoreCase))
            {
                var n = g.Key;
                var on = string.Equals(plan?.System, n, StringComparison.OrdinalIgnoreCase);
                var chip = new Tap { Child = Hz(6, T(n, 12, on ? Look.OnActivePill : Look.Text, FontWeight.SemiBold, false), T(string.Join(", ", g.Select(x => x.why).Distinct()), 10.5, on ? Look.OnActivePill : Look.Dim, FontWeight.Normal, false)),
                    Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(14), Normal = on ? Look.ActivePill : Look.Surface2, Margin = new Thickness(0, 0, 6, 6) };
                chip.Background = chip.Normal;
                chip.Click += () => OpenSystem(n);
                mine.Children.Add(chip);
            }
        }

        public void OpenSystem(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return;
            if (dirty && plan != null) SavePlan();
            plan = Colonisation.Load(name) ?? new Colonisation.SystemPlan { System = name };
            plan.Slots ??= new Dictionary<int, int[]>();
            plan.Bodies ??= new List<Colonisation.RavenBody>();
            systemBox.Text = name;
            selected = null;
            collapsed.Clear();
            layout = SystemInfoCard.Cached(name);
            dirty = false;
            FillMine();
            Build();
            if (layout == null) LoadLayout(name);
        }

        private async void LoadLayout(string name)
        {
            cts?.Cancel();
            var my = cts = new CancellationTokenSource();
            status.Text = "Loading bodies and stations from Spansh…";
            try
            {
                var l = await SystemInfoCard.LoadAsync(name, plan?.Address ?? 0, my.Token);
                if (my.IsCancellationRequested) return;
                layout = l;
                if (l != null && plan != null)
                {
                    plan.Address = l.Id64;
                    if (!string.Equals(plan.System, l.Name, StringComparison.Ordinal) && string.Equals(plan.System, l.Name, StringComparison.OrdinalIgnoreCase)) plan.System = l.Name;
                }

                status.Text = l == null
                    ? plan?.Bodies.Count > 0 ? "Spansh doesn't know this system: showing Raven Colonial's bodies." : "Spansh doesn't know this system yet: you can still plan sites, they'll sit under the system."
                    : $"{l.Bodies.Count} bodies, {l.AllStations.Count(s => !s.IsCarrier)} stations from Spansh";
                Build();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                status.Text = "Couldn't reach Spansh: " + ex.GetBaseException().Message;
                Build();
            }
        }

        /// <summary>For tests and the overview: show a plan and bodies directly.</summary>
        public void Show(Colonisation.SystemPlan p, SystemLayout l)
        {
            plan = p;
            plan.Slots ??= new Dictionary<int, int[]>();
            plan.Bodies ??= new List<Colonisation.RavenBody>();
            layout = l;
            systemBox.Text = p.System;
            Build();
        }

        public void Select(Colonisation.PlannedSite s)
        {
            selected = s;
            Build();
        }

        private async void ImportRaven()
        {
            var name = plan?.System ?? systemBox.Text;
            if (string.IsNullOrWhiteSpace(name)) return;
            status.Text = "Asking ravencolonial.com…";
            try
            {
                var p = await Colonisation.FromRavenColonial(name.Trim(), CancellationToken.None);
                if (p == null || p.Sites.Count == 0)
                {
                    status.Text = "Raven Colonial has no plan for this system.";
                    return;
                }

                plan = p;
                selected = null;
                dirty = true;
                status.Text = $"Imported {p.Sites.Count} sites from Raven Colonial" + (string.IsNullOrEmpty(p.Architect) ? "" : $" (architect: {p.Architect})") + ". Save to keep them.";
                if (layout == null || !string.Equals(layout.Name, p.System, StringComparison.OrdinalIgnoreCase)) LoadLayout(p.System);
                Build();
            }
            catch (Exception ex)
            {
                status.Text = "Couldn't reach ravencolonial.com: " + ex.GetBaseException().Message;
            }
        }

        private void SavePlan()
        {
            if (plan == null) return;
            Colonisation.Save(plan);
            dirty = false;
            status.Text = $"Saved {plan.System} ({plan.Sites.Count} sites).";
            FillMine();
        }

        private void Changed()
        {
            dirty = true;
            Build();
        }

        /// <summary>The bodies to draw: Spansh's, else Raven Colonial's.</summary>
        private SystemLayout Bodies => layout ?? ColonyModel.FromRaven(plan);

        // ------------------------------------------------------------------ build

        private void Build()
        {
            NotifyHeader();
            if (plan == null)
            {
                subtitle = "Pick one of your systems or type a name";
                body.Content = Card(Empty("Open a system to plan it: bodies come from Spansh, and you can import an existing plan from ravencolonial.com.", "⌂"));
                return;
            }

            var bodies = Bodies;
            calc = ColonyModel.Calculate(plan, bodies, !builtOnly);
            subtitle = $"{plan.Sites.Count} site{(plan.Sites.Count == 1 ? "" : "s")} · T2 {Signed(calc.T2)} · T3 {Signed(calc.T3)}" + (string.IsNullOrEmpty(plan.Architect) ? "" : $" · architect {plan.Architect}");
            NotifyHeader();
            var tree = Card(Tree(bodies), 18);
            var side = new StackPanel { Spacing = 14, Width = 430 };
            side.Children.Add(Card(Summary(), 18));
            if (selected != null && plan.Sites.Contains(selected)) side.Children.Add(Card(SiteCard(selected, bodies), 18));
            side.Children.Add(Card(BuildOrder(), 18));
            side.Children.Add(Card(Unlocks(), 18));
            side.Children.Add(Card(Commodities(), 18));
            side.Margin = new Thickness(14, 0, 0, 0);
            var grid = new DockPanel();
            DockPanel.SetDock(side, Avalonia.Controls.Dock.Right);
            side.VerticalAlignment = tree.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(side);
            grid.Children.Add(tree);
            body.Content = Scroll(grid);
        }

        private static string Signed(int v) => v > 0 ? "+" + v : v.ToString();

        // ------------------------------------------------------------------ summary

        private Control Summary()
        {
            var p = V(8, CardHeader("System", builtOnly ? "Only what's complete" : "Everything in the plan, as if built"));
            var mode = new Segmented(new[] { ("plan", "Whole plan"), ("built", "Complete only") }, builtOnly ? "built" : "plan", 12);
            mode.Changed += k =>
            {
                builtOnly = k == "built";
                Build();
            };
            p.Children.Add(mode);
            Border Point(string label, int v, string note) => Card(V(2, Kit.Dim(label, 11.5), T(Signed(v), 26, v < 0 ? Look.Bad : v == 0 ? Look.Dim : Look.Good, FontWeight.SemiBold, false), Kit.Dim(note, 10.5)), 12);
            p.Children.Add(Cols("*,*", 10, Point("Tier 2 points", calc.T2, $"now {Signed(calc.T2Now)} · for T2 facilities"), Point("Tier 3 points", calc.T3, $"now {Signed(calc.T3Now)} · for T3 ports")));
            if (calc.T2 < 0 || calc.T3 < 0) p.Children.Add(T("Not enough points: build more Tier 1 / Tier 2 facilities first, or change the build order.", 12, Look.Bad));
            var byStatus = plan.Sites.GroupBy(x => x.Status).ToDictionary(g => g.Key, g => g.Count());
            p.Children.Add(Hz(6, Chip($"{(byStatus.TryGetValue("plan", out var a) ? a : 0)} planned"), Warn($"{(byStatus.TryGetValue("build", out var b) ? b : 0)} building"), Good($"{(byStatus.TryGetValue("complete", out var c) ? c : 0)} complete")));
            if (calc.Economies.Count > 0)
                p.Children.Add(V(4, Kit.Dim("Economies (estimated, one per facility)", 11.5), Wrap(calc.Economies.OrderByDescending(e => e.Value).Select(e => ColonyIcons.EconomyChip(e.Key, $" ×{e.Value}")))));
            var names = new[] { "Population", "Max population", "Security", "Tech level", "Wealth", "Standard of living", "Development" };
            var rows = V(3, Kit.Dim("System effects", 11.5));
            for (var i = 0; i < 7; i++)
                rows.Children.Add(Dock(T(Signed(calc.Effects[i]), 12.5, calc.Effects[i] > 0 ? Look.Good : calc.Effects[i] < 0 ? Look.Bad : Look.Dim, FontWeight.SemiBold, false), T(names[i], 12.5, Look.Text, FontWeight.Normal, false)));
            p.Children.Add(Inset(rows, 10));

            var reserves = new ComboBox { ItemsSource = new[] { "Pristine", "Major", "Common", "Low", "Depleted" }, HorizontalAlignment = HorizontalAlignment.Stretch };
            reserves.SelectedItem = ((string)reserves.ItemsSource.Cast<string>().FirstOrDefault(x => x.Equals(calc.ReserveLevel, StringComparison.OrdinalIgnoreCase))) ?? "Pristine";
            reserves.SelectionChanged += (o, e) =>
            {
                var v = (reserves.SelectedItem as string)?.ToLowerInvariant();
                if (v == null || v == calc.ReserveLevel) return;
                plan.ReserveLevel = v;
                Changed();
            };
            p.Children.Add(Cols("130,*", 8, new Border { Child = T("Reserves", 12, Look.Dim, FontWeight.Normal, false), VerticalAlignment = VerticalAlignment.Center }, reserves));
            p.Children.Add(Kit.Dim("Starports after the primary cost more: the first two cost 3 (T2) or 6 (T3) points, then each one costs more than the last. Economies and effects use Raven Colonial's community model; the System Architect screen in game shows the real values.", 10.5));
            return p;
        }

        private static WrapPanel Wrap(IEnumerable<Border> chips)
        {
            var w = new WrapPanel();
            foreach (var c in chips)
            {
                c.Margin = new Thickness(0, 0, 6, 6);
                w.Children.Add(c);
            }

            return w;
        }

        // ------------------------------------------------------------------ the tree

        private Control Tree(SystemLayout bodies)
        {
            var count = bodies?.Bodies.Count ?? 0;
            var expand = Btn(collapsed.Count > 0 ? "Expand all" : "Collapse all", () =>
            {
                if (collapsed.Count > 0) collapsed.Clear();
                else if (bodies != null)
                    foreach (var b in bodies.Bodies.Where(b => b.Children.Count > 0 || b.Rings.Count > 0)) collapsed.Add(b.BodyId);
                Build();
            }, BtnKind.Ghost);
            var empty = new CheckBox { Content = T("Only bodies with facilities", 12, Look.Text, FontWeight.Normal, false), IsChecked = hideEmpty, VerticalAlignment = VerticalAlignment.Center };
            empty.IsCheckedChanged += (o, e) =>
            {
                hideEmpty = empty.IsChecked == true;
                Build();
            };
            var head = CardHeader(plan.System, bodies == null ? "Bodies load from Spansh" : $"{count} bodies{(layout == null ? " (Raven Colonial)" : "")} · + plans a facility · click a facility for details", Hz(8, empty, expand));
            var p = V(2, head, Legend());
            if (bodies == null || bodies.Bodies.Count == 0)
            {
                p.Children.Add(BodyNode(null, bodies));
                return p;
            }

            var roots = bodies.Roots.Count > 0 ? bodies.Roots : bodies.Bodies.OrderBy(b => b.BodyId).ToList();
            foreach (var r in roots.Where(r => Visible(r)))
                p.Children.Add(BodyNode(r, bodies));
            var orphans = plan.Sites.Where(s => s.BodyId < 0 || bodies.Bodies.All(b => b.BodyId != s.BodyId)).ToList();
            if (orphans.Count > 0 || bodies.UnassignedStations.Any(s => !s.IsCarrier)) p.Children.Add(BodyNode(null, bodies));
            return p;
        }

        private Control Legend()
        {
            var w = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
            void Item(Control icon, string text)
            {
                w.Children.Add(new Border { Margin = new Thickness(0, 0, 12, 4), Child = Hz(5, icon, T(text, 10.5, Look.Dim, FontWeight.Normal, false)) });
            }

            Item(Dot(Look.Info), "planned");
            Item(Dot(Look.Warn), "building");
            Item(Dot(Look.Good), "complete");
            Item(Dot(Look.Faint), "existing (Spansh)");
            foreach (var f in new[] { "landable", "atmosphere", "bio", "geo", "volcanism", "rings", "terraformable", "tidal" })
            {
                var icon = ColonyIcons.Feature(f, ColonyIcons.FeatureBrush(f), 0, 10);
                ((Border)icon).Padding = new Thickness(2);
                Item(icon, ColonyIcons.FeatureName(f).ToLowerInvariant());
            }

            return w;
        }

        private static Control Dot(IBrush b) => new Ellipse { Width = 8, Height = 8, Fill = b, VerticalAlignment = VerticalAlignment.Center };

        private bool HasSites(LayoutBody b) => plan.Sites.Any(s => s.BodyId == b.BodyId) || b.Stations.Any(s => !s.IsCarrier);

        private bool Visible(LayoutBody b) => !hideEmpty || HasSites(b) || b.Children.Any(Visible);

        /// <summary>One body with its rings and children, joined by tree lines.</summary>
        private Control BodyNode(LayoutBody b, SystemLayout bodies)
        {
            var node = new StackPanel();
            node.Children.Add(BodyRow(b, bodies));
            if (b == null || collapsed.Contains(b.BodyId)) return node;
            var kids = new List<Control>();
            foreach (var r in b.Rings) kids.Add(RingRow(r, bodies));
            foreach (var c in b.Children.Where(Visible)) kids.Add(BodyNode(c, bodies));
            if (kids.Count == 0) return node;
            var list = new StackPanel { Margin = new Thickness(22, 0, 0, 0) };
            for (var i = 0; i < kids.Count; i++) list.Children.Add(Branch(kids[i], i == kids.Count - 1));
            node.Children.Add(list);
            return node;
        }

        /// <summary>Tree connector: a vertical line down the side (half-height for the last child) and a tick into the child.</summary>
        private static Control Branch(Control child, bool last)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("18,*") };
            var line = new Border { Width = 1.5, Background = Look.Line, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = last ? VerticalAlignment.Top : VerticalAlignment.Stretch, Height = last ? 30 : double.NaN };
            var tick = new Border { Height = 1.5, Width = 16, Background = Look.Line, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 29, 0, 0) };
            g.Children.Add(line);
            g.Children.Add(tick);
            Grid.SetColumn(child, 1);
            g.Children.Add(child);
            return g;
        }

        private Control RingRow(LayoutRing r, SystemLayout bodies)
        {
            var icon = new Grid { Width = 32, Height = 32 };
            icon.Children.Add(new Ellipse { Width = 28, Height = 9, Stroke = new SolidColorBrush(r.IsBelt ? Color.FromRgb(0xA8, 0x98, 0x80) : Color.FromRgb(0xD8, 0xC8, 0xA4)), StrokeThickness = r.IsBelt ? 1.4 : 2.4, StrokeDashArray = r.IsBelt ? new Avalonia.Collections.AvaloniaList<double> { 1, 1.5 } : null, RenderTransform = new RotateTransform(-14) });
            var name = T(SystemLayoutParser.ShortName(r.Name, bodies?.Name ?? plan.System), 12.5, Look.Text, FontWeight.Medium, false);
            var p = Hz(8, icon, name, T((r.Type ?? "") + (r.IsBelt ? " belt" : " ring"), 11, Look.Dim, FontWeight.Normal, false));
            foreach (var v in p.Children) ((Control)v).VerticalAlignment = VerticalAlignment.Center;
            foreach (var h in r.Hotspots.OrderByDescending(x => x.Value)) p.Children.Add(Chip($"{h.Key} ×{h.Value}", Look.InfoSoft, Look.Purple, 10.5));
            return new Border { Child = p, Padding = new Thickness(6, 6), Margin = new Thickness(0, 6, 0, 0) };
        }

        private Control BodyRow(LayoutBody b, SystemLayout bodies)
        {
            var id = b?.BodyId ?? -1;
            var name = b == null ? (bodies == null ? plan.System : "Not on a known body") : Short(b.Name);
            // ---- left: expand chevron and icon
            var hasKids = b != null && (b.Children.Count > 0 || b.Rings.Count > 0);
            Control chevron = new Border { Width = 16 };
            if (hasKids)
            {
                var c = new Tap { Child = T(collapsed.Contains(id) ? "▸" : "▾", 13, Look.Dim, FontWeight.Normal, false), Width = 16, Padding = new Thickness(2, 0), CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0) };
                ToolTip.SetTip(c, collapsed.Contains(id) ? "Show moons and rings" : "Hide moons and rings");
                c.Click += () =>
                {
                    if (!collapsed.Remove(id)) collapsed.Add(id);
                    Build();
                };
                chevron = c;
            }

            var icon = ColonyIcons.Body(b, 44);
            icon.VerticalAlignment = VerticalAlignment.Top;

            // ---- middle: name, type, features, slots, economy
            var title = new WrapPanel();
            title.Children.Add(new Border { Child = T(name, 14.5, Look.Text, FontWeight.SemiBold, false), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            if (b != null)
            {
                title.Children.Add(new Border { Child = T(b.SubType ?? "", 11.5, Look.Dim, FontWeight.Normal, false), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                if (b.DistanceLs > 0) title.Children.Add(new Border { Child = T($"{b.DistanceLs:N0} ls", 11, Look.Faint, FontWeight.Normal, false), VerticalAlignment = VerticalAlignment.Center });
            }

            var info = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            void AddInfo(Control c)
            {
                if (c == null) return;
                c.Margin = new Thickness(0, 0, 5, 4);
                info.Children.Add(c);
            }

            if (b != null)
            {
                var feat = ColonyModel.Features(b);
                foreach (var f in new[] { "landable", "atmosphere", "bio", "geo", "volcanism", "rings", "terraformable", "tidal" }.Where(feat.Contains))
                    AddInfo(ColonyIcons.Feature(f, ColonyIcons.FeatureBrush(f), f == "bio" ? b.Count("Biological") : f == "geo" ? b.Count("Geological") : 0));
                AddInfo(SlotPill(b, true));
                if (b.Landable) AddInfo(SlotPill(b, false));
                var econ = ColonyModel.BodyEconomies(b);
                if (econ.Count > 0)
                {
                    var e = Hz(4, econ.Select(x => (Control)ColonyIcons.EconomyChip(x, null, 10)).ToArray());
                    var holder = new Border { Child = e, VerticalAlignment = VerticalAlignment.Center };
                    ToolTip.SetTip(holder, "A colony port here starts with " + string.Join(", ", econ.Select(Colonisation.EconomyName)) + " (body type and features), before links from other facilities.");
                    AddInfo(holder);
                }
            }

            // ---- facilities
            var sites = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            var stationsHere = b != null ? b.Stations : bodies?.UnassignedStations ?? new List<NearStation>();
            foreach (var st in stationsHere.Where(st => !st.IsCarrier && !plan.Sites.Any(x => string.Equals(x.Name, st.Name, StringComparison.OrdinalIgnoreCase))))
            {
                var station = st;
                var type = Colonisation.Find(GuessType(station));
                sites.Children.Add(SiteTile(type, st.Name, (st.Type ?? "") + " · existing", Look.Surface2, Look.Faint, null, "Existing station (Spansh) · click to add it to the plan", () =>
                {
                    var site = new Colonisation.PlannedSite { Name = station.Name, BodyId = id, Body = b?.Name, BuildType = GuessType(station), Status = "complete", MarketId = station.MarketId > 0 ? station.MarketId : null };
                    plan.Sites.Add(site);
                    selected = site;
                    Changed();
                }));
            }

            foreach (var s in plan.Sites.Where(s => s.BodyId == id || (b == null && (bodies == null || bodies.Bodies.All(x => x.BodyId != s.BodyId)))))
            {
                var c = calc.For(s);
                var t = c?.Type;
                var (back, fore) = StatusBrushes(s.Status);
                var site = s;
                var sub = (t != null ? $"{t.Name} · T{t.Tier}" : "type?") + " · " + StatusText(s.Status);
                sites.Children.Add(SiteTile(t, (c?.IsPrimaryPort == true ? "★ " : "") + (c?.Name ?? s.Name ?? "Unknown facility"), sub, back, fore, c, "Click for details", () =>
                {
                    selected = site;
                    Build();
                }, selected == s));
            }

            var add = new Button { Content = "+", Padding = new Thickness(10, 2), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 10, 0, 0) };
            ToolTip.SetTip(add, "Plan a facility here");
            add.Flyout = AddMenu(b);

            var middle = V(0, title, info.Children.Count > 0 ? info : null, sites.Children.Count > 0 ? sites : null);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("18,50,*,Auto") };
            row.Children.Add(chevron);
            Grid.SetColumn(icon, 1);
            row.Children.Add(icon);
            Grid.SetColumn(middle, 2);
            row.Children.Add(middle);
            Grid.SetColumn(add, 3);
            row.Children.Add(add);
            var has = b == null || HasSites(b);
            return new Border
            {
                Child = row, Padding = new Thickness(4, 6, 8, 6), Margin = new Thickness(0, 6, 0, 0), CornerRadius = new CornerRadius(14),
                Background = has ? Look.Surface2 : Brushes.Transparent, BorderBrush = Look.Line, BorderThickness = new Thickness(has ? 0 : 1)
            };
        }

        /// <summary>"orbital 1/3" style pill: used / known (or predicted) slots; click to set the real number from the game.</summary>
        private Control SlotPill(LayoutBody b, bool orbital)
        {
            var known = plan.Slots.TryGetValue(b.BodyId, out var sl) ? (orbital ? sl[0] : sl[1]) : -1;
            var predicted = orbital ? -1 : ColonyModel.PredictSurfaceSlots(b);
            var max = known >= 0 ? known : predicted;
            var used = plan.Sites.Count(s => s.BodyId == b.BodyId && (Colonisation.Find(s.BuildType)?.Orbital ?? true) == orbital)
                       + b.Stations.Count(s => !s.IsCarrier && s.IsSettlement != orbital && !plan.Sites.Any(x => string.Equals(x.Name, s.Name, StringComparison.OrdinalIgnoreCase)));
            if (max < 0 && used == 0 && orbital && !b.IsStar && b.Children.Count == 0 && known < 0)
            {
                // nothing to say yet: still allow setting it
            }

            var over = max >= 0 && used > max;
            var text = (orbital ? "orbital " : "surface ") + (max >= 0 ? $"{used}/{max}" : used > 0 ? $"{used}/?" : "?") + (known < 0 && max >= 0 ? " est." : "");
            var pill = new Tap
            {
                Child = Hz(4, ColonyIcons.Facility(null, over ? Look.Bad : Look.Dim, 9), T(text, 10.5, over ? Look.Bad : Look.Dim, FontWeight.SemiBold, false)),
                Padding = new Thickness(6, 3), CornerRadius = new CornerRadius(7), Normal = over ? Look.BadSoft : Look.Surface, VerticalAlignment = VerticalAlignment.Center
            };
            pill.Background = pill.Normal;
            ToolTip.SetTip(pill, (orbital ? "Orbital" : "Surface") + " facility slots: used / available. " +
                                 (known >= 0 ? "Set by you or Raven Colonial." : predicted >= 0 ? "Estimated from the body's size and features; the game shows the real number when you're there." : "Unknown: the game shows it in the System Architect screen.") + " Click to set it.");
            var menu = new MenuFlyout();
            for (var n = -1; n <= 8; n++)
            {
                var v = n;
                var item = new MenuItem { Header = v < 0 ? "Unknown" : v.ToString() + (v == predicted && known < 0 ? "  (estimate)" : "") };
                item.Click += (o, e) =>
                {
                    var cur = plan.Slots.TryGetValue(b.BodyId, out var c) ? c : new[] { -1, -1 };
                    cur[orbital ? 0 : 1] = v;
                    if (cur[0] < 0 && cur[1] < 0) plan.Slots.Remove(b.BodyId);
                    else plan.Slots[b.BodyId] = cur;
                    Changed();
                };
                menu.Items.Add(item);
            }

            pill.Click += () => menu.ShowAt(pill);
            return pill;
        }

        private static (IBrush back, IBrush fore) StatusBrushes(string status) =>
            status == "complete" ? (Look.GoodSoft, Look.Good) : status == "build" ? ((IBrush)Look.WarnSoft, (IBrush)Look.Warn) : (Look.InfoSoft, Look.Info);

        private Control SiteTile(SiteType t, string title, string sub, IBrush back, IBrush fore, ColonyModel.SiteCalc c, string tip, Action click, bool on = false)
        {
            var text = V(1, T(title, 12, fore, FontWeight.SemiBold, false), T(sub, 10.5, Look.Dim, FontWeight.Normal, false));
            var tags = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            if (c != null)
            {
                if (c.PrimaryEconomy != null) tags.Children.Add(ColonyIcons.EconomyChip(c.PrimaryEconomy, null, 10));
                else if (c.Type?.Inf != null && c.Type.Inf != "none" && c.Type.Inf != "colony") tags.Children.Add(ColonyIcons.EconomyChip(c.Type.Inf, null, 10));
                if (c.Short) tags.Children.Add(Chip("not enough points", Look.BadSoft, Look.Bad, 10));
                if (c.MissingPreReq) tags.Children.Add(Chip("needs " + c.Type.Requires, Look.WarnSoft, Look.Warn, 10));
                foreach (var x in tags.Children) ((Control)x).Margin = new Thickness(0, 0, 4, 0);
            }

            var icon = new Border { Child = ColonyIcons.Facility(t, fore, 20), Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Look.Surface, VerticalAlignment = VerticalAlignment.Top };
            var inner = Hz(8, icon, V(0, text, tags.Children.Count > 0 ? tags : null));
            var tile = new Tap
            {
                Child = inner, Padding = new Thickness(6, 5, 10, 5), CornerRadius = new CornerRadius(11), Normal = back,
                BorderBrush = on ? Look.Accent : Brushes.Transparent, BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 4, 6, 2)
            };
            tile.Background = back;
            ToolTip.SetTip(tile, tip);
            tile.Click += click;
            return tile;
        }

        private string Short(string n) => n != null && plan?.System != null && n.StartsWith(plan.System + " ", StringComparison.OrdinalIgnoreCase) ? n.Substring(plan.System.Length + 1) : n;

        private static string StatusText(string s) => s == "complete" ? "complete" : s == "build" ? "building" : "planned";

        private static string GuessType(NearStation st)
        {
            var t = (st.Type ?? "").ToLowerInvariant();
            if (t.Contains("coriolis")) return "no_truss";
            if (t.Contains("orbis")) return "apollo";
            if (t.Contains("ocellus")) return "ocellus";
            if (t.Contains("dodec")) return "dodec";
            if (t.Contains("asteroid")) return "asteroid";
            if (t.Contains("outpost") && !st.IsSettlement) return "plutus";
            return null;   // settlements and installations: pick the type yourself
        }

        private MenuFlyout AddMenu(LayoutBody b)
        {
            var menu = new MenuFlyout();
            var surface = b == null || b.Landable;
            var groups = new (string title, Func<SiteType, bool> pick)[]
            {
                ("Orbital starports", t => t.Orbital && t.Class == "starport"),
                ("Orbital outposts", t => t.Orbital && t.Class == "outpost"),
                ("Orbital installations", t => t.Orbital && t.Class == "installation"),
                ("Surface ports and outposts", t => !t.Orbital && (t.Class == "starport" || t.Class == "outpost")),
                ("Surface settlements", t => !t.Orbital && t.Class == "settlement"),
                ("Surface hubs", t => !t.Orbital && t.Class == "hub"),
            };
            foreach (var (title, pick) in groups)
            {
                var list = Colonisation.Types.Where(pick).ToList();
                if (list.Count == 0) continue;
                var head = new MenuItem { Header = title };
                head.IsEnabled = list[0].Orbital || surface;
                foreach (var t in list.OrderBy(t => t.Tier).ThenBy(t => t.Name))
                {
                    var type = t;
                    var pts = PointsText(t);
                    var item = new MenuItem { Header = Hz(8, ColonyIcons.Facility(t, Look.Text, 14), T($"T{t.Tier} · {t.Name}" + (pts.Length > 0 ? $"   ({pts})" : "") + (t.Requires != null ? $"   needs {t.Requires}" : ""), 12.5, Look.Text, FontWeight.Normal, false)) };
                    item.Click += (s, e) =>
                    {
                        var site = new Colonisation.PlannedSite { BodyId = b?.BodyId ?? -1, Body = b?.Name, BuildType = type.BuildType, Status = "plan", Primary = plan.Sites.Count == 0 && type.IsPort };
                        plan.Sites.Add(site);
                        selected = site;
                        Changed();
                    };
                    head.Items.Add(item);
                }

                menu.Items.Add(head);
            }

            return menu;
        }

        private static string PointsText(SiteType t)
        {
            var parts = new List<string>();
            if (t.CostT2 > 0) parts.Add($"−{t.CostT2} T2" + (t.PortClass == "T2" ? "+" : ""));
            if (t.CostT3 > 0) parts.Add($"−{t.CostT3} T3" + (t.PortClass == "T3" ? "+" : ""));
            if (t.RewardT2 > 0) parts.Add($"+{t.RewardT2} T2");
            if (t.RewardT3 > 0) parts.Add($"+{t.RewardT3} T3");
            return string.Join(", ", parts);
        }

        // ------------------------------------------------------------------ build order

        private void Move(Colonisation.PlannedSite s, int to)
        {
            var from = plan.Sites.IndexOf(s);
            if (from < 0) return;
            to = Math.Max(0, Math.Min(plan.Sites.Count - 1, to));
            if (to == from) return;
            plan.Sites.RemoveAt(from);
            plan.Sites.Insert(to, s);
            foreach (var x in plan.Sites) x.Primary = false;
            if (Colonisation.Find(plan.Sites[0].BuildType)?.IsPort == true) plan.Sites[0].Primary = true;
            Changed();
        }

        private Control BuildOrder()
        {
            var p = V(4, CardHeader("Build order", "The first site is the primary port (free). Points after each step."));
            if (plan.Sites.Count == 0)
            {
                p.Children.Add(Kit.Dim("Nothing planned yet: use + on a body.", 12));
                return p;
            }

            foreach (var c in calc.Sites)
            {
                var s = c.Site;
                var (_, fore) = StatusBrushes(s.Status);
                var cost = new List<string>();
                if (c.NeedT2 > 0) cost.Add($"−{c.NeedT2} T2");
                if (c.NeedT3 > 0) cost.Add($"−{c.NeedT3} T3");
                if (c.GiveT2 > 0) cost.Add($"+{c.GiveT2} T2");
                if (c.GiveT3 > 0) cost.Add($"+{c.GiveT3} T3");
                if (c.Index == 0 && c.Type?.IsPort == true) cost.Insert(0, "primary, free");
                var up = new Tap { Child = T("↑", 13, Look.Dim, FontWeight.SemiBold, false), Padding = new Thickness(6, 1), CornerRadius = new CornerRadius(6), IsEnabled = c.Index > 0 };
                var down = new Tap { Child = T("↓", 13, Look.Dim, FontWeight.SemiBold, false), Padding = new Thickness(6, 1), CornerRadius = new CornerRadius(6), IsEnabled = c.Index < plan.Sites.Count - 1 };
                ToolTip.SetTip(up, "Build earlier");
                ToolTip.SetTip(down, "Build later");
                up.Click += () => Move(s, c.Index - 1);
                down.Click += () => Move(s, c.Index + 1);
                var balance = T($"{Signed(c.RunT2)} / {Signed(c.RunT3)}", 11.5, c.RunT2 < 0 || c.RunT3 < 0 ? Look.Bad : Look.Dim, FontWeight.SemiBold, false);
                ToolTip.SetTip(balance, "T2 / T3 points after this step");
                var text = V(0, T($"{c.Index + 1}. {(c.IsPrimaryPort ? "★ " : "")}{c.Name}", 12, c.Short ? Look.Bad : fore, FontWeight.SemiBold, false),
                    T((c.Type?.Name ?? "type?") + (cost.Count > 0 ? " · " + string.Join(", ", cost) : ""), 10.5, Look.Dim, FontWeight.Normal, false));
                var row = new Tap { Child = Dock(Hz(2, balance, up, down), Hz(8, ColonyIcons.Facility(c.Type, fore, 15), text)), Padding = new Thickness(6, 4), CornerRadius = new CornerRadius(8), ActiveBrush = Look.AccentSoft };
                foreach (var x in ((StackPanel)((DockPanel)row.Child).Children[0]).Children) ((Control)x).VerticalAlignment = VerticalAlignment.Center;
                row.Active = selected == s;
                row.Click += () =>
                {
                    selected = s;
                    Build();
                };
                p.Children.Add(row);
            }

            var shortCount = calc.Sites.Count(c => c.Short);
            if (shortCount > 0) p.Children.Add(T($"{shortCount} site{(shortCount == 1 ? " doesn't" : "s don't")} have enough points when reached: move Tier 1 / Tier 2 facilities earlier.", 11.5, Look.Bad));
            return p;
        }

        // ------------------------------------------------------------------ unlocks

        private Control Unlocks()
        {
            var done = calc.Unlocks.Count(u => u.Done);
            var p = V(4, CardHeader("Unlocks", $"{done} of {calc.Unlocks.Count} unlocked by the {(builtOnly ? "complete sites" : "plan")}"));
            foreach (var u in calc.Unlocks.OrderByDescending(u => u.Done))
            {
                var line = Hz(8, T(u.Done ? "✓" : "○", 12.5, u.Done ? Look.Good : Look.Faint, FontWeight.SemiBold, false), T(u.Title, 12, u.Done ? Look.Text : Look.Dim, FontWeight.Normal, false));
                ToolTip.SetTip(line, "Needs " + u.Needs);
                p.Children.Add(line);
            }

            return p;
        }

        // ------------------------------------------------------------------ the selected site

        private Control SiteCard(Colonisation.PlannedSite s, SystemLayout bodies)
        {
            var c = calc.For(s);
            var t = c?.Type ?? Colonisation.Find(s.BuildType);
            var b = bodies?.Bodies.FirstOrDefault(x => x.BodyId == s.BodyId);
            var p = V(10, CardHeader("Facility", b != null ? Short(b.Name) + " · " + b.SubType : Short(s.Body) ?? plan.System));
            var name = Input("Name (optional)", s.Name);
            name.LostFocus += (o, e) =>
            {
                if (name.Text != s.Name)
                {
                    s.Name = name.Text;
                    Changed();
                }
            };
            var types = Colonisation.Types.Where(x => b == null || b.Landable || x.Orbital || x == t).OrderBy(x => !x.Orbital).ThenBy(x => x.Tier).ThenBy(x => x.Name).ToList();
            var pick = new ComboBox { ItemsSource = types.Select(x => $"T{x.Tier} · {x.Name}{(x.Orbital ? "" : " (surface)")}").ToList(), SelectedIndex = t == null ? -1 : types.IndexOf(t), HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Pick the facility type" };
            pick.SelectionChanged += (o, e) =>
            {
                if (pick.SelectedIndex < 0 || types[pick.SelectedIndex] == t) return;
                s.BuildType = types[pick.SelectedIndex].BuildType;
                Changed();
            };
            var state = new Segmented(new[] { ("plan", "Planned"), ("build", "Building"), ("complete", "Complete") }, s.Status, 12);
            state.Changed += k =>
            {
                s.Status = k;
                Changed();
            };
            p.Children.Add(Hz(10, ColonyIcons.Facility(t, Look.AccentText, 28), V(0, T(c?.Name ?? s.Name ?? "Facility", 15, Look.Text, FontWeight.SemiBold, false), Kit.Dim(ColonyIcons.FacilityKind(t) + (t != null ? $" · Tier {t.Tier}" : ""), 11.5))));
            p.Children.Add(name);
            p.Children.Add(pick);
            p.Children.Add(state);
            var index = plan.Sites.IndexOf(s);
            if (t?.IsPort == true && index != 0)
            {
                var prim = Btn("Make primary port (build first, free)", () => Move(s, 0), BtnKind.Soft);
                prim.HorizontalAlignment = HorizontalAlignment.Left;
                p.Children.Add(prim);
            }
            else if (index == 0 && t?.IsPort == true) p.Children.Add(Good("★ Primary port: built first, costs no points"));

            if (c?.MissingPreReq == true) p.Children.Add(T($"Needs {t.Requires} earlier in the build order.", 12, Look.Warn));
            if (c?.Short == true) p.Children.Add(T("Not enough points when this one is reached in the build order.", 12, Look.Bad));
            if (t != null)
            {
                var facts = V(3);
                void F(string k, string v)
                {
                    if (!string.IsNullOrEmpty(v)) facts.Children.Add(Cols("130,*", 8, T(k, 12, Look.Dim, FontWeight.Normal, false), T(v, 12.5, Look.Text, FontWeight.Medium)));
                }

                F("Where", t.Orbital ? "Orbital" : "Surface");
                var pts = new List<string>();
                if (c != null)
                {
                    if (c.NeedT2 > 0) pts.Add($"costs {c.NeedT2} T2");
                    if (c.NeedT3 > 0) pts.Add($"costs {c.NeedT3} T3");
                    if (c.GiveT2 > 0) pts.Add($"gives {c.GiveT2} T2");
                    if (c.GiveT3 > 0) pts.Add($"gives {c.GiveT3} T3");
                }

                F("Points", pts.Count > 0 ? string.Join(", ", pts) : PointsText(t));
                F("Landing pad", t.Pad);
                F("Economy", t.Inf == "colony" ? "Colony: from the body and nearby facilities" : t.Economy);
                F("Needs first", t.Requires);
                F("Layouts", string.Join(", ", t.Layouts));
                F("Commodities", $"{t.Total:N0} t" + (LiveJournal.Instance.CargoCapacity > 0 ? $" · {Math.Ceiling(t.Total / (double)LiveJournal.Instance.CargoCapacity):N0} trips at {LiveJournal.Instance.CargoCapacity} t" : ""));
                var (siteCost, guessed) = CommodityPrices.Cost(t.Cargo);
                if (siteCost > 0) F("Cost to buy", $"≈ {ShortCr(siteCost)}" + (guessed > 0 ? " (some prices estimated)" : " (galactic average)"));
                if (t.Effects != null)
                    F("Effects", $"pop {Signed(t.Effects.Pop)} · max pop {Signed(t.Effects.MaxPop)} · sec {Signed(t.Effects.Security)} · tech {Signed(t.Effects.Tech)} · wealth {Signed(t.Effects.Wealth)} · living {Signed(t.Effects.Living)} · dev {Signed(t.Effects.Development)}");
                if (c?.ParentLink != null) F("Strong link to", c.ParentLink.Name);
                p.Children.Add(Inset(facts, 10));
            }

            if (c?.Economies != null && c.Economies.Values.Any(v => v > 0))
            {
                var max = Math.Max(1, c.Economies.Values.Max());
                var ec = V(4, Kit.Dim("Estimated economy mix", 11.5));
                foreach (var kv in c.Economies.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value))
                {
                    var color = new SolidColorBrush(ColonyIcons.EconomyColor(kv.Key));
                    var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = color, HorizontalAlignment = HorizontalAlignment.Left, Width = 160 * kv.Value / max };
                    ec.Children.Add(Cols("110,170,*", 6, T(Colonisation.EconomyName(kv.Key), 12, color, FontWeight.SemiBold, false), new Border { Child = bar, VerticalAlignment = VerticalAlignment.Center }, T(kv.Value.ToString("0.##"), 11.5, Look.Dim, FontWeight.Normal, false)));
                }

                var why = V(2);
                foreach (var a in c.Audit.Take(30)) why.Children.Add(T($"{(a.Delta >= 0 ? "+" : "")}{a.Delta:0.##} {Colonisation.EconomyName(a.Economy)}: {a.Reason}", 11, Look.Dim, FontWeight.Normal));
                if (c.Audit.Count > 0) ec.Children.Add(new Expander { Header = T("Why", 11.5, Look.Dim, FontWeight.Medium, false), Content = why, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(6) });
                p.Children.Add(Inset(ec, 10));
            }

            var remove = Btn("Remove from plan", () =>
            {
                plan.Sites.Remove(s);
                selected = null;
                Changed();
            }, BtnKind.Ghost);
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(remove);
            return p;
        }

        // ------------------------------------------------------------------ commodities

        private Control Commodities()
        {
            var todo = plan.Sites.Where(s => s.Status != "complete").Select(s => Colonisation.Find(s.BuildType)).Where(t => t != null).ToList();
            var p = V(6, CardHeader("Still to haul", todo.Count == 0 ? "Nothing planned or building" : $"For {todo.Count} planned / building site{(todo.Count == 1 ? "" : "s")} · full cost, before deliveries"));
            if (todo.Count == 0) return p;
            var need = todo.SelectMany(t => t.Cargo).GroupBy(kv => kv.Key).Select(g => (key: g.Key, n: g.Sum(x => x.Value))).OrderByDescending(x => x.n).ToList();
            var have = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Add(string name, int n)
            {
                if (string.IsNullOrEmpty(name)) return;
                var k = Key(name);
                have[k] = (have.TryGetValue(k, out var v) ? v : 0) + n;
            }

            lock (LiveJournal.Instance.Sync)
                foreach (var c in LiveJournal.Instance.Cargo) Add(c.Key, c.Value);
            foreach (var (_, item) in CarrierData.Instance.AllCargo()) Add(item.Name, item.Count);
            foreach (var kv in FrontierApi.Instance.CarrierCargo()) Add(kv.Key, kv.Value);
            var total = need.Sum(x => x.n);
            var cap = LiveJournal.Instance.CargoCapacity;
            p.Children.Add(T($"{total:N0} t" + (cap > 0 ? $" · about {Math.Ceiling(total / (double)cap):N0} trips at {cap} t" : ""), 15, Look.AccentText, FontWeight.SemiBold, false));
            long costAll = 0, costLeft = 0;
            var guessedPrices = 0;
            foreach (var (key, n) in need)
            {
                var (price, game) = CommodityPrices.Get(key);
                var h = have.TryGetValue(Key(key), out var hv) ? hv : have.TryGetValue(Key(Colonisation.CommodityName(key)), out var hv2) ? hv2 : 0;
                costAll += price * n;
                costLeft += price * Math.Max(0, n - h);
                if (!game) guessedPrices++;
            }

            var costLine = T($"≈ {ShortCr(costAll)} to buy" + (costLeft < costAll ? $" · ≈ {ShortCr(costLeft)} after what you already have" : ""), 13, Look.Text, FontWeight.SemiBold, false);
            ToolTip.SetTip(costLine, guessedPrices == 0
                ? "At galactic average prices, learnt from the markets you open in game."
                : $"At galactic average prices. {guessedPrices} of {need.Count} commodities use a rough built-in price until you open a market that trades them in game.");
            p.Children.Add(costLine);

            // target haul list
            var lists = SharedSync.Instance.Lists().Select(l => l.Name).ToList();
            listName ??= lists.FirstOrDefault() ?? plan.System;
            var target = FillOnPick(new AutoCompleteBox { Text = listName, ItemsSource = lists, Watermark = "Haul list name", FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, Width = 220 });
            target.TextChanged += (o, e) => listName = target.Text;
            var addSel = Btn("Shopping list +", () =>
            {
                var name = (target.Text ?? "").Trim();
                if (name.Length == 0 || picked.Count == 0) return;
                foreach (var k in picked.ToList())
                {
                    var n = need.FirstOrDefault(x => x.key == k).n;
                    HaulListsPage.AddTo(name, k, Colonisation.CommodityName(k), Math.Max(1, n));
                }

                status.Text = $"Added {picked.Count} commodit{(picked.Count == 1 ? "y" : "ies")} to \"{name}\" (Colonisation → Haul lists).";
                picked.Clear();
                Build();
            }, BtnKind.Primary, "Add the ticked commodities to this haul list");
            var all = new CheckBox { Content = "all", IsChecked = picked.Count == need.Count && need.Count > 0 };
            all.IsCheckedChanged += (o, e) =>
            {
                picked.Clear();
                if (all.IsChecked == true) foreach (var x in need) picked.Add(x.key);
                Build();
            };
            p.Children.Add(Dock(Hz(6, all, addSel), target));
            foreach (var (key, n) in need)
            {
                var h = have.TryGetValue(Key(key), out var v) ? v : have.TryGetValue(Key(Colonisation.CommodityName(key)), out var v2) ? v2 : 0;
                var k = key;
                var tick = new CheckBox { IsChecked = picked.Contains(key), Content = T(Colonisation.CommodityName(key), 12, Look.Text, FontWeight.Normal, false) };
                tick.IsCheckedChanged += (o, e) =>
                {
                    if (tick.IsChecked == true) picked.Add(k);
                    else picked.Remove(k);
                };
                var (unit, fromGame) = CommodityPrices.Get(key);
                var amount = T(h > 0 ? $"{n:N0} t · have {h:N0}" : $"{n:N0} t", 12, h >= n ? Look.Good : h > 0 ? Look.Warn : Look.Text, FontWeight.SemiBold, false);
                var money = T(unit > 0 ? "≈ " + ShortCr(unit * Math.Max(0, n - h)) : "", 11.5, Look.Dim, FontWeight.Normal, false);
                money.Width = 86;
                money.TextAlignment = TextAlignment.Right;
                var best = CommodityPrices.Best(key);
                var right = Hz(10, amount, money);
                right.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(right, (unit > 0 ? $"{unit:N0} cr/t {(fromGame ? "galactic average" : "rough estimate (open a market that trades it to learn the real average)")}" : "No price known yet")
                                      + (best != null ? $"\nCheapest you've seen: {best.BestBuy:N0} cr/t at {best.BestStation} ({best.BestSystem})" : ""));
                p.Children.Add(Dock(right, tick));
            }

            p.Children.Add(Kit.Dim("\"have\" counts your ship's hold and your carriers (journal and Frontier account). Costs use galactic average prices from the markets you open in game (hover a row for the cheapest you've seen). Live delivery progress is on the Construction tab.", 10.5));
            return p;
        }

        private static string Key(string name) => new string((name ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        private readonly HashSet<string> picked = new HashSet<string>();
        private string listName;
    }
}
