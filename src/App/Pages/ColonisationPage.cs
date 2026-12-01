using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    public static class ColonisationPages
    {
        public static Page Group() => new GroupPage("Colonisation", new List<(string, string, Func<Page>)>
        {
            ("planner", "System planner", () => new ColonyPlannerPage()),
            ("haul", "Haul lists", () => new HaulListsPage()),
            ("construction", "Construction", () => new ColonyPage()),
            ("frontier", "Frontier account", () => new FrontierPage())
        });
    }

    // ====================================================================== system planner

    /// <summary>
    /// Plan a colonised system the way ravencolonial.com does: every body with its existing and planned facilities,
    /// construction points (T2 / T3), economies, known system effects and the commodities still to haul.
    /// </summary>
    public class ColonyPlannerPage : Page, ISearchTarget
    {
        private Colonisation.SystemPlan plan;
        private SystemLayout layout;
        private Colonisation.PlannedSite selected;
        private string subtitle = "Pick a system to plan";
        private readonly AutoCompleteBox systemBox = SystemBox("System name…");
        private readonly WrapPanel mine = new WrapPanel();
        private readonly ContentControl body = new ContentControl();
        private readonly TextBlock status = Kit.Dim("", 11.5);
        private CancellationTokenSource cts;
        private bool dirty;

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
            var raven = Btn("Import from Raven Colonial", ImportRaven, BtnKind.Soft, "Load the plan saved for this system on ravencolonial.com");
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
                var chip = new Tap { Child = Hz(6, T(n, 12, plan?.System == n ? Look.OnActivePill : Look.Text, FontWeight.SemiBold, false), T(string.Join(", ", g.Select(x => x.why).Distinct()), 10.5, plan?.System == n ? Look.OnActivePill : Look.Dim, FontWeight.Normal, false)),
                    Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(14), Normal = plan?.System == n ? Look.ActivePill : Look.Surface2, Margin = new Thickness(0, 0, 6, 6) };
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
            systemBox.Text = name;
            selected = null;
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

                status.Text = l == null ? "Spansh doesn't know this system yet: you can still plan sites, they'll sit under the system." : $"{l.Bodies.Count} bodies, {l.AllStations.Count(s => !s.IsCarrier)} stations from Spansh";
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
            layout = l;
            systemBox.Text = p.System;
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

            var stats = Stats();
            subtitle = $"{plan.Sites.Count} site{(plan.Sites.Count == 1 ? "" : "s")} · T2 {Signed(stats.t2)} · T3 {Signed(stats.t3)}" + (string.IsNullOrEmpty(plan.Architect) ? "" : $" · architect {plan.Architect}");
            NotifyHeader();
            var tree = Card(Tree(), 18);
            var side = new StackPanel { Spacing = 14, Width = 420 };
            side.Children.Add(Card(Summary(stats), 18));
            if (selected != null && plan.Sites.Contains(selected)) side.Children.Add(Card(SiteCard(selected), 18));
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

        private (int t2, int t3, Dictionary<string, int> economies, int[] effects, int unknown, int sites) Stats()
        {
            int t2 = 0, t3 = 0, t2Ports = 0, t3Ports = 0, unknown = 0;
            var eff = new int[7];
            var econ = new Dictionary<string, int>();
            var primary = plan.Sites.FirstOrDefault(x => x.Primary) ?? plan.Sites.FirstOrDefault(x => Colonisation.Find(x.BuildType)?.IsPort == true);
            foreach (var s in plan.Sites)
            {
                var t = Colonisation.Find(s.BuildType);
                if (t == null) continue;
                if (s == primary) { }   // the primary port costs nothing
                else if (t.PortClass == "T2") t2 -= Colonisation.PortCost(t, t2Ports++).t2;
                else if (t.PortClass == "T3") t3 -= Colonisation.PortCost(t, t3Ports++).t3;
                else
                {
                    t2 -= t.CostT2;
                    t3 -= t.CostT3;
                }

                t2 += t.RewardT2;
                t3 += t.RewardT3;
                if (!string.IsNullOrEmpty(t.Economy)) econ[t.Economy] = (econ.TryGetValue(t.Economy, out var v) ? v : 0) + 1;
                if (t.Effects == null) unknown++;
                else
                {
                    var e = t.Effects;
                    var a = new[] { e.Pop, e.MaxPop, e.Security, e.Tech, e.Wealth, e.Living, e.Development };
                    for (var i = 0; i < 7; i++) eff[i] += a[i];
                }
            }

            return (t2, t3, econ, eff, unknown, plan.Sites.Count);
        }

        private Control Summary((int t2, int t3, Dictionary<string, int> economies, int[] effects, int unknown, int sites) s)
        {
            var p = V(8, CardHeader("System", "Construction points and what the plan adds"));
            Border Point(string label, int v, string note) => Card(V(2, Kit.Dim(label, 11.5), T(Signed(v), 26, v < 0 ? Look.Bad : v == 0 ? Look.Dim : Look.Good, FontWeight.SemiBold, false), Kit.Dim(note, 10.5)), 12);
            p.Children.Add(Cols("*,*", 10, Point("Tier 2 points", s.t2, "yellow: for T2 facilities"), Point("Tier 3 points", s.t3, "green: for T3 ports")));
            if (s.t2 < 0 || s.t3 < 0) p.Children.Add(T("Not enough points: build more Tier 1 / Tier 2 facilities first, or change the order.", 12, Look.Bad));
            var byStatus = plan.Sites.GroupBy(x => x.Status).ToDictionary(g => g.Key, g => g.Count());
            p.Children.Add(Hz(6, Chip($"{(byStatus.TryGetValue("plan", out var a) ? a : 0)} planned"), Warn($"{(byStatus.TryGetValue("build", out var b) ? b : 0)} building"), Good($"{(byStatus.TryGetValue("complete", out var c) ? c : 0)} complete")));
            if (s.economies.Count > 0)
                p.Children.Add(V(4, Kit.Dim("Economies", 11.5), Wrap(s.economies.OrderByDescending(e => e.Value).Select(e => Info($"{e.Key} ×{e.Value}")))));
            var names = new[] { "Population", "Max population", "Security", "Tech level", "Wealth", "Standard of living", "Development" };
            var rows = V(3, Kit.Dim("System effects (known)", 11.5));
            for (var i = 0; i < 7; i++)
                rows.Children.Add(Dock(T(Signed(s.effects[i]), 12.5, s.effects[i] > 0 ? Look.Good : s.effects[i] < 0 ? Look.Bad : Look.Dim, FontWeight.SemiBold, false), T(names[i], 12.5, Look.Text, FontWeight.Normal, false)));
            if (s.unknown > 0) rows.Children.Add(Kit.Dim($"{s.unknown} site{(s.unknown == 1 ? "" : "s")} without published numbers are not counted. The game shows the real values in the System Architect screen.", 10.5));
            p.Children.Add(Inset(rows, 10));
            p.Children.Add(Kit.Dim("Ports after the primary cost more each time (T2: 3, 3, 5, 7… · T3: 6, 6, 12, 18…). The site marked primary is free.", 10.5));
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

        // ------------------------------------------------------------------ bodies and sites

        private Control Tree()
        {
            var p = V(4, CardHeader(plan.System, layout == null ? "Bodies load from Spansh" : $"{layout.Bodies.Count} bodies · click + to plan a facility, click a facility for details"));
            if (layout == null || layout.Bodies.Count == 0)
            {
                p.Children.Add(BodyRow(null, 0));
                return p;
            }

            void Walk(LayoutBody b, int depth)
            {
                p.Children.Add(BodyRow(b, depth));
                foreach (var c in b.Children) Walk(c, depth + 1);
            }

            var roots = layout.Roots.Count > 0 ? layout.Roots : layout.Bodies.OrderBy(b => b.BodyId).ToList();
            foreach (var r in roots) Walk(r, 0);
            var orphans = plan.Sites.Where(s => s.BodyId < 0 || layout.Bodies.All(b => b.BodyId != s.BodyId)).ToList();
            if (orphans.Count > 0) p.Children.Add(BodyRow(null, 0));
            return p;
        }

        private Control BodyRow(LayoutBody b, int depth)
        {
            var id = b?.BodyId ?? -1;
            var name = b == null ? (layout == null ? plan.System : "Not on a known body") : Short(b.Name);
            var icons = b == null ? "" : (b.IsStar ? "☀ " : "") + (b.Landable ? "▲ landable  " : "") + (b.Rings.Count > 0 ? "◎ rings  " : "");
            var head = V(0, Hz(8, T(name, 14, Look.Text, FontWeight.SemiBold, false), Kit.Dim(icons + (b?.SubType ?? ""), 11)), b?.DistanceLs > 0 ? Kit.Dim($"{b.DistanceLs:N0} ls", 10.5) : null);
            var sites = new WrapPanel();

            // stations Spansh already knows about (not in the plan)
            if (b != null)
                foreach (var st in b.Stations.Where(st => !st.IsCarrier && !plan.Sites.Any(x => string.Equals(x.Name, st.Name, StringComparison.OrdinalIgnoreCase))))
                {
                    var station = st;
                    var chip = SiteChip($"{st.Name}", st.Type, Look.Surface2, Look.Dim, "Existing station (Spansh) · click to add it to the plan", () =>
                    {
                        var site = new Colonisation.PlannedSite { Name = station.Name, BodyId = id, Body = b.Name, BuildType = GuessType(station), Status = "complete", MarketId = station.MarketId > 0 ? station.MarketId : null };
                        plan.Sites.Add(site);
                        selected = site;
                        Changed();
                    });
                    sites.Children.Add(chip);
                }

            foreach (var s in plan.Sites.Where(s => s.BodyId == id || (b == null && (layout == null || layout.Bodies.All(x => x.BodyId != s.BodyId)))))
            {
                var t = Colonisation.Find(s.BuildType);
                var (back, fore) = s.Status == "complete" ? ((IBrush)Look.GoodSoft, (IBrush)Look.Good) : s.Status == "build" ? (Look.WarnSoft, Look.Warn) : (Look.InfoSoft, Look.Info);
                var site = s;
                var chip = SiteChip((s.Primary ? "★ " : "") + (string.IsNullOrEmpty(s.Name) ? t?.Name ?? "Unknown facility" : s.Name), (t?.Name ?? "type?") + (t != null ? $" · T{t.Tier}" : "") + " · " + StatusText(s.Status), back, fore,
                    "Click for details", () =>
                    {
                        selected = site;
                        Build();
                    }, selected == s);
                sites.Children.Add(chip);
            }

            var add = new Button { Content = "+", Padding = new Thickness(10, 2), VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(add, "Plan a facility here");
            add.Flyout = AddMenu(b);
            var row = new DockPanel { Margin = new Thickness(depth * 22, 4, 0, 4) };
            DockPanel.SetDock(add, Avalonia.Controls.Dock.Right);
            row.Children.Add(add);
            row.Children.Add(V(4, head, sites.Children.Count > 0 ? sites : null));
            return new Border { Child = row, BorderBrush = Look.Line, BorderThickness = new Thickness(depth > 0 ? 1 : 0, 0, 0, 0), Padding = new Thickness(depth > 0 ? 10 : 0, 0, 0, 0) };
        }

        private string Short(string n) => n != null && plan?.System != null && n.StartsWith(plan.System + " ", StringComparison.OrdinalIgnoreCase) ? n.Substring(plan.System.Length + 1) : n;

        private static string StatusText(string s) => s == "complete" ? "complete" : s == "build" ? "building" : "planned";

        private static Control SiteChip(string title, string sub, IBrush back, IBrush fore, string tip, Action click, bool on = false)
        {
            var t = new Tap
            {
                Child = V(0, T(title, 12, fore, FontWeight.SemiBold, false), T(sub, 10.5, Look.Dim, FontWeight.Normal, false)), Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(10),
                Normal = back, BorderBrush = on ? Look.Accent : Brushes.Transparent, BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 0, 6, 6)
            };
            t.Background = back;
            ToolTip.SetTip(t, tip);
            t.Click += click;
            return t;
        }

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
                ("Orbital ports", t => !t.Surface && t.IsPort),
                ("Orbital installations", t => !t.Surface && !t.IsPort),
                ("Surface ports", t => t.Surface && t.IsPort),
                ("Surface settlements", t => t.Surface && t.Name.Contains("Settlement -")),
                ("Surface hubs", t => t.Surface && t.Name.Contains("Hub")),
            };
            foreach (var (title, pick) in groups)
            {
                var list = Colonisation.Types.Where(pick).ToList();
                if (list.Count == 0) continue;
                var head = new MenuItem { Header = title };
                var isSurface = list[0].Surface;
                head.IsEnabled = !isSurface || surface;
                foreach (var t in list.OrderBy(t => t.Tier).ThenBy(t => t.Name))
                {
                    var type = t;
                    var pts = PointsText(t);
                    var item = new MenuItem { Header = $"T{t.Tier} · {t.Name}" + (pts.Length > 0 ? $"   ({pts})" : "") };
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

        // ------------------------------------------------------------------ the selected site

        private Control SiteCard(Colonisation.PlannedSite s)
        {
            var t = Colonisation.Find(s.BuildType);
            var p = V(10, CardHeader("Facility", s.Body ?? plan.System));
            var name = Input("Name (optional)", s.Name);
            name.LostFocus += (o, e) =>
            {
                if (name.Text != s.Name)
                {
                    s.Name = name.Text;
                    Changed();
                }
            };
            var b = layout?.Bodies.FirstOrDefault(x => x.BodyId == s.BodyId);
            var types = Colonisation.Types.Where(x => b == null || b.Landable || !x.Surface).OrderBy(x => x.Surface).ThenBy(x => x.Tier).ThenBy(x => x.Name).ToList();
            var pick = new ComboBox { ItemsSource = types.Select(x => $"T{x.Tier} · {x.Name}{(x.Surface ? " (surface)" : "")}").ToList(), SelectedIndex = t == null ? -1 : types.IndexOf(t), HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Pick the facility type" };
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
            var primary = new CheckBox { Content = "Primary port (built first, costs no points)", IsChecked = s.Primary, IsEnabled = t?.IsPort == true };
            primary.IsCheckedChanged += (o, e) =>
            {
                foreach (var x in plan.Sites) x.Primary = false;
                s.Primary = primary.IsChecked == true;
                Changed();
            };
            p.Children.Add(name);
            p.Children.Add(pick);
            p.Children.Add(state);
            p.Children.Add(primary);
            if (t != null)
            {
                var facts = V(3);
                void F(string k, string v)
                {
                    if (!string.IsNullOrEmpty(v)) facts.Children.Add(Cols("130,*", 8, T(k, 12, Look.Dim, FontWeight.Normal, false), T(v, 12.5, Look.Text, FontWeight.Medium)));
                }

                F("Tier", "T" + t.Tier + (t.Surface ? " · surface" : " · orbital"));
                F("Points", PointsText(t));
                F("Landing pad", t.Pad);
                F("Economy", t.Economy);
                F("Needs first", t.Requires);
                F("Layouts", string.Join(", ", t.Layouts));
                F("Commodities", $"{t.Total:N0} t" + (LiveJournal.Instance.CargoCapacity > 0 ? $" · {Math.Ceiling(t.Total / (double)LiveJournal.Instance.CargoCapacity):N0} trips at {LiveJournal.Instance.CargoCapacity} t" : ""));
                if (t.Effects != null)
                    F("Effects", $"pop {Signed(t.Effects.Pop)} · sec {Signed(t.Effects.Security)} · tech {Signed(t.Effects.Tech)} · wealth {Signed(t.Effects.Wealth)} · living {Signed(t.Effects.Living)} · dev {Signed(t.Effects.Development)}");
                p.Children.Add(Inset(facts, 10));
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

            // target haul list
            var lists = SharedSync.Instance.Lists().Select(l => l.Name).ToList();
            listName ??= lists.FirstOrDefault() ?? plan.System;
            var target = new AutoCompleteBox { Text = listName, ItemsSource = lists, Watermark = "Haul list name", FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, Width = 220 };
            target.TextChanged += (o, e) => listName = target.Text;
            var addSel = Btn("Shopping list +", () =>
            {
                var name = (target.Text ?? "").Trim();
                if (name.Length == 0 || picked.Count == 0) return;
                foreach (var k in picked.ToList())
                {
                    var n = need.FirstOrDefault(x => x.key == k).n;
                    var h = have.TryGetValue(Key(Colonisation.CommodityName(k)), out var hv) ? hv : 0;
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
                p.Children.Add(Dock(T(h > 0 ? $"{n:N0} · have {h:N0}" : $"{n:N0}", 12, h >= n ? Look.Good : h > 0 ? Look.Warn : Look.Text, FontWeight.SemiBold, false), tick));
            }

            p.Children.Add(Kit.Dim("\"have\" counts your ship's hold and your carriers (journal and Frontier account). Live delivery progress is on the Construction tab.", 10.5));
            return p;
        }

        private static string Key(string name) => new string((name ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        private readonly HashSet<string> picked = new HashSet<string>();
        private string listName;
    }

    // ====================================================================== Frontier account

    /// <summary>Connect your Frontier account (Companion API): profile, docked market and fleet carrier straight from Frontier.</summary>
    public class FrontierPage : Page
    {
        private readonly ContentControl body = new ContentControl();
        private string subtitle = "";
        public override string Title => "Frontier account";
        public override string Subtitle => subtitle;

        public FrontierPage()
        {
            Content = Scroll(body);
            Live(Build, f => FrontierApi.Instance.Changed += f);
        }

        public void ShowSearch(string text) { }

        private void Build()
        {
            var api = FrontierApi.Instance;
            subtitle = api.Connected ? $"Connected{(api.Commander != null ? " as CMDR " + api.Commander : "")}" : "Not connected";
            NotifyHeader();
            var left = new StackPanel { Spacing = 14 };
            left.Children.Add(Card(Setup(api), 18));
            var right = new StackPanel { Spacing = 14 };
            if (api.Connected)
            {
                right.Children.Add(Card(ProfileCard(api), 18));
                right.Children.Add(Card(CarrierCard(api), 18));
                if (api.Market != null) right.Children.Add(Card(MarketCard(api), 18));
            }
            else right.Children.Add(Card(V(8, CardHeader("What you get"),
                T("• Your commander, credits, ship and location straight from Frontier, even when the game isn't running\n• Your fleet carrier's full cargo, fuel and balance (handy for colonisation hauling: the planner counts it)\n• The market of the station you're docked at\n\nYour journals keep working without this: connecting only adds data the journals don't have.", 12.5, Look.Text)), 18));
            body.Content = Cols("*,*", 16, left, right);
        }

        private Control Setup(FrontierApi api)
        {
            var p = V(10, CardHeader("Connect", "Frontier login (OAuth), the same way EDMC and other tools do it"));
            p.Children.Add(T("1.  Frontier only lets registered apps log in. Create your own (free) client in Frontier's Developer Zone: log in, create a client with the scopes \"auth\" and \"capi\", and use this redirect URI:", 12.5, Look.Text));
            var uri = Hz(8, T(FrontierApi.RedirectUri, 13, Look.AccentText, FontWeight.SemiBold, false), Btn("Copy", () => Copy(p, FrontierApi.RedirectUri), BtnKind.Ghost));
            p.Children.Add(uri);
            var dz = Btn("Open the Developer Zone", () => Kit.Open("https://user.frontierstore.net/developer"), BtnKind.Soft);
            dz.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(dz);
            p.Children.Add(T("2.  Paste the Client ID it gives you (Frontier may take a while to activate a new client):", 12.5, Look.Text));
            var id = Input("Client ID", api.ClientId);
            id.LostFocus += (s, e) => api.ClientId = id.Text;
            p.Children.Add(id);
            p.Children.Add(T("3.  Connect: your browser opens Frontier's login page; after you allow access it comes back here by itself.", 12.5, Look.Text));
            var connect = Btn(api.Connected ? "Connect again" : "Connect to Frontier", () =>
            {
                api.ClientId = id.Text;
                try
                {
                    Kit.Open(api.BeginLogin());
                }
                catch (Exception ex)
                {
                    subtitle = ex.Message;
                    NotifyHeader();
                }
            }, BtnKind.Primary);
            var row = Hz(8, connect);
            if (api.Connected)
            {
                row.Children.Add(Btn("Refresh data", async () => await api.FetchAllAsync(), BtnKind.Soft));
                row.Children.Add(Btn("Disconnect", api.Disconnect, BtnKind.Ghost));
            }

            p.Children.Add(row);
            var paste = Input("If the browser doesn't come back: paste the address it ends on", null);
            var finish = Btn("Finish login", async () => await api.CompleteLogin(paste.Text), BtnKind.Soft);
            p.Children.Add(Dock(finish, paste));
            if (!string.IsNullOrEmpty(api.Status)) p.Children.Add(T(api.Status, 12, api.Status.StartsWith("Connected") || api.Status.StartsWith("Updated") ? Look.Good : Look.Warn, FontWeight.Medium));
            if (api.AuthorizedAt.HasValue) p.Children.Add(Kit.Dim($"Logged in {api.AuthorizedAt.Value.ToLocalTime():d MMM HH:mm}. Frontier makes you log in again after 25 days.", 11));
            p.Children.Add(Kit.Dim("Your login is stored only on this PC (%APPDATA%\\ED Toolbox\\frontier.json). ED Toolbox only reads data; it can't change anything in your account.", 11));
            return p;
        }

        private static string S(Newtonsoft.Json.Linq.JToken t) => t?.Type == Newtonsoft.Json.Linq.JTokenType.Null ? null : (string)t;

        private static Control Fact(string k, string v) => string.IsNullOrEmpty(v) ? null : Cols("130,*", 8, T(k, 12, Look.Dim, FontWeight.Normal, false), T(v, 12.5, Look.Text, FontWeight.Medium));

        private static Control Facts(params Control[] rows)
        {
            var p = V(3);
            foreach (var r in rows.Where(r => r != null)) p.Children.Add(r);
            return p;
        }

        private Control ProfileCard(FrontierApi api)
        {
            var c = api.Profile?["commander"];
            var p = V(8, CardHeader("Commander", api.Fetched.HasValue ? $"from Frontier · {api.Fetched:HH:mm}" : "not read yet"));
            if (c == null)
            {
                p.Children.Add(Kit.Dim("No profile yet: press Refresh data.", 12));
                return p;
            }

            p.Children.Add(Facts(
                Fact("Name", S(c["name"])),
                Fact("Credits", (long?)c["credits"] is long cr ? $"{cr:N0} cr" : null),
                Fact("Debt", (long?)c["debt"] is long d && d > 0 ? $"{d:N0} cr" : null),
                Fact("System", S(api.Profile["lastSystem"]?["name"])),
                Fact("Docked at", (bool?)c["docked"] == true ? S(api.Profile["lastStarport"]?["name"]) : "not docked"),
                Fact("Ship", S(api.Profile["ship"]?["shipName"]) is string sn && sn.Length > 0 ? $"{sn} ({S(api.Profile["ship"]?["name"])})" : S(api.Profile["ship"]?["name"]))));
            return p;
        }

        private Control CarrierCard(FrontierApi api)
        {
            var fc = api.Carrier;
            var p = V(8, CardHeader("Fleet carrier"));
            if (fc == null)
            {
                p.Children.Add(Kit.Dim("No carrier on this account (or Frontier didn't return it).", 12));
                return p;
            }

            var name = S(fc["name"]?["vanityName"]);
            try
            {
                if (name != null && name.Length % 2 == 0 && name.All(Uri.IsHexDigit)) name = System.Text.Encoding.UTF8.GetString(Convert.FromHexString(name));
            }
            catch
            {
                // plain text name
            }

            p.Children.Add(Facts(
                Fact("Name", name),
                Fact("Callsign", S(fc["name"]?["callsign"])),
                Fact("Location", S(fc["currentStarSystem"])),
                Fact("Fuel", (int?)fc["fuel"] is int f ? $"{f:N0} t tritium" : null),
                Fact("Balance", (long?)fc["balance"] is long b ? $"{b:N0} cr" : null),
                Fact("Cargo", $"{FrontierApi.Instance.CarrierCargo().Values.Sum():N0} t")));
            foreach (var kv in api.CarrierCargo().OrderByDescending(x => x.Value).Take(25))
                p.Children.Add(Dock(T($"{kv.Value:N0} t", 12, Look.AccentText, FontWeight.SemiBold, false), T(kv.Key, 12, Look.Text, FontWeight.Normal, false)));
            return p;
        }

        private Control MarketCard(FrontierApi api)
        {
            var m = api.Market;
            var p = V(6, CardHeader("Docked market", S(m["name"])));
            foreach (var c in (m["commodities"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray()).OfType<Newtonsoft.Json.Linq.JObject>().Where(c => (int?)c["stock"] > 0).OrderBy(c => S(c["locName"])).Take(40))
                p.Children.Add(Dock(T($"{(int?)c["buyPrice"]:N0} cr · {(int?)c["stock"]:N0}", 12, Look.Dim, FontWeight.Normal, false), T(S(c["locName"]) ?? S(c["name"]), 12, Look.Text, FontWeight.Normal, false)));
            return p;
        }
    }
}
