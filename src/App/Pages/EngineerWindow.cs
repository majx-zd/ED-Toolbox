using System;
using System.Collections.Generic;
using System.Linq;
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
    /// One engineer in their own window, laid out like the in-game engineer screen: who and where, reputation, every unlock
    /// step (click one for where to get the item or how to meet the requirement), what they offer, and who they introduce.
    /// </summary>
    public class EngineerWindow : Window
    {
        private static readonly Dictionary<string, EngineerWindow> open = new Dictionary<string, EngineerWindow>();

        public static EngineerWindow Open(string name)
        {
            var info = EngineerInfo.Find(name);
            if (info == null) return null;
            if (open.TryGetValue(info.Name, out var w))
            {
                w.Activate();
                return w;
            }

            w = new EngineerWindow(info);
            open[info.Name] = w;
            w.Closed += (s, e) => open.Remove(info.Name);
            w.Show();
            return w;
        }

        public void Expand(params string[] ids)
        {
            foreach (var i in ids) expanded.Add(i);
            Build();
        }

        private readonly EngineerInfo info;
        private readonly ContentControl body = new ContentControl();

        private EngineerWindow(EngineerInfo info)
        {
            this.info = info;
            Title = "ED Toolbox · " + info.Name;
            Width = 1040;
            Height = 800;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);
            Content = new LayoutTransformControl { Child = body, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
            Action refresh = () => Avalonia.Threading.Dispatcher.UIThread.Post(Build);
            EngineerData.Instance.Changed += refresh;
            Inventory.Instance.Changed += refresh;
            Closed += (s, e) =>
            {
                EngineerData.Instance.Changed -= refresh;
                Inventory.Instance.Changed -= refresh;
            };
            Build();
        }

        private readonly HashSet<string> expanded = new HashSet<string>();

        private void Build()
        {
            Dictionary<string, EngineerStatus> status;
            lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
            var s = EngineersPage.StatusFor(info.Name, status);
            var counts = EngineersPage.Holdings();
            var ranks = EngineersPage.CommanderRanks();
            var key = EngineersPage.OutfitKey(info.Name, OutfittingData.Instance.Engineers.Keys.ToList());

            // header: name, status, kind, where
            var title = Title(info.Name);
            title.FontSize = 32;
            var kind = info.OnFoot ? Chip("On-foot engineer", Look.Surface2, Look.Purple, 11) : Chip("Ship engineer", Look.Surface2, Look.Info, 11);
            var region = info.Region != "Bubble" ? Chip(info.Region, Look.Surface2, Look.Warn, 11) : null;
            var chain = Btn("Unlock chain", () => EngineerTreeWindow.Open(info.OnFoot, info.Name), BtnKind.Soft, "Who introduces whom");
            chain.VerticalAlignment = VerticalAlignment.Top;
            var head = Dock(chain, V(6, title, Hz(6, EngineersPage.StatusChip(s), kind, region), BlueprintCard.SystemLink(info.System, info.Base)));
            head.Margin = new Thickness(0, 0, 0, 16);

            // left: reputation + unlock steps + chain
            var left = new StackPanel { Spacing = 16 };
            left.Children.Add(Card(Reputation(s), 18));
            left.Children.Add(Card(Steps(s, counts, ranks), 18));
            left.Children.Add(Card(Relations(status), 18));

            // right: pinned blueprint + modifications offered
            var right = new StackPanel { Spacing = 16 };
            var offers = Offers(key, s);
            if (offers != null) right.Children.Add(Card(offers, 18));
            if (info.OnFoot) right.Children.Add(Card(V(8, CardHeader("Suit and weapon upgrades"), T("On-foot engineers modify suits and weapons with Odyssey goods, assets and data. Bring the items to their workshop; the modifications they offer are listed in the game's engineer screen when you visit.", 12.5, Look.Dim)), 18));

            var grid = Cols("*,1.25*", 16, left, right);
            var root = new DockPanel { Margin = new Thickness(26, 18, 26, 20) };
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            root.Children.Add(head);
            root.Children.Add(Scroll(grid));
            body.Content = root;
        }

        private Control Reputation(EngineerStatus s)
        {
            var p = V(10, CardHeader("Reputation", info.OnFoot ? "On-foot engineers have no grades: once unlocked, every upgrade is available" : "Grade access, from your journals"));
            if (s == null)
                p.Children.Add(T("You haven't met this engineer yet. Follow the steps below to get an invitation.", 12.5, Look.Dim));
            else if (!s.Unlocked)
                p.Children.Add(T(s.Progress == "Invited" ? "You're invited: fly to the workshop and hand in what they ask for to unlock them." :
                    s.Progress == "Acquainted" ? "You know about this engineer. Meet their invitation requirement next." : $"Status: {s.Progress}", 12.5, Look.Text));
            else if (!info.OnFoot)
            {
                var rank = Math.Max(1, s.Rank);
                p.Children.Add(Meter($"Grade {rank}", rank >= 5 ? 1 : (rank - 1 + s.RankProgress / 100.0) / 4.0, rank >= 5 ? "G5 · max" : $"{s.RankProgress}% to grade {rank + 1}", rank >= 5 ? (IBrush)Look.Good : Look.AccentText));
                if (rank < 5) p.Children.Add(T("Gain reputation by crafting modifications here (every roll counts, on the grade you've reached) or by selling commodities at their workshop.", 12, Look.Dim));
            }
            else
                p.Children.Add(T("Unlocked: all their suit and weapon modifications are available.", 12.5, Look.Good));

            return p;
        }

        private Control Steps(EngineerStatus s, Dictionary<string, int> counts, Dictionary<string, RankInfo> ranks)
        {
            var p = V(8, CardHeader("How to unlock", "Click a step for where to get things and how to do it"));
            var known = s != null;
            var invited = s != null && (s.Progress == "Invited" || s.Progress == "Acquainted" || s.Unlocked);
            p.Children.Add(StepRow("discover", "Discover", info.Discover, known, null, () => DiscoverGuide()));
            string rankNote = null;
            var rankOk = false;
            if (info.RankCategory != null && ranks.TryGetValue(info.RankCategory, out var r))
            {
                rankOk = r.Rank >= info.RankNeeded;
                rankNote = $"you: {r.Title}" + (rankOk ? " ✓" : "");
            }

            p.Children.Add(StepRow("meet", "Invitation", info.Meet, invited || rankOk && known, invited ? null : rankNote, () => TextGuide(info.Meet)));
            if (!info.OnFoot)
            {
                var have = info.UnlockItem != null ? EngineersPage.Have(counts, info.UnlockItem) : 0;
                var note = info.UnlockItem != null && s?.Unlocked != true ? $"you have {have} / {info.UnlockQty}" : null;
                p.Children.Add(StepRow("unlock", "Unlock", info.Unlock, s?.Unlocked == true, note, () => info.UnlockItem != null ? ItemGuide(info.UnlockItem, have, info.UnlockQty) : TextGuide(info.Unlock)));
            }
            else
            {
                p.Children.Add(StepRow("unlock", "Unlock", "Once invited, visit the workshop: on-foot engineers unlock when you arrive", s?.Unlocked == true, null, null));
                if (info.Referral != null)
                {
                    var have = info.ReferralItem != null ? EngineersPage.Have(counts, info.ReferralItem) : 0;
                    var note = info.ReferralItem != null ? $"you have {have} / {info.ReferralQty}" : null;
                    p.Children.Add(StepRow("referral", "Referral", info.Referral, false, note, () => info.ReferralItem != null ? ItemGuide(info.ReferralItem, have, info.ReferralQty) : TextGuide(info.Referral)));
                }
            }

            return p;
        }

        private Control StepRow(string id, string label, string text, bool done, string note, Func<Control> guide)
        {
            var mark = T(done ? "✓" : "○", 15, done ? Look.Good : Look.Faint, FontWeight.SemiBold, false);
            var arrow = guide != null ? T(expanded.Contains(id) ? "▾" : "▸", 13, Look.Dim, FontWeight.Normal, false) : null;
            var line = V(1, T(label.ToUpperInvariant(), 10.5, Look.Faint, FontWeight.SemiBold, false), T(text, 13.5, done ? Look.Dim : Look.Text, FontWeight.Medium), note != null ? T(note, 11.5, Look.AccentText, FontWeight.Medium, false) : null);
            var inner = new DockPanel();
            mark.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(mark, Avalonia.Controls.Dock.Left);
            inner.Children.Add(mark);
            inner.Children.Add(line);
            var row = Dock(arrow ?? (Control)new Border(), inner);
            mark.VerticalAlignment = VerticalAlignment.Top;
            if (arrow != null) arrow.VerticalAlignment = VerticalAlignment.Center;
            var box = new StackPanel { Spacing = 0 };
            if (guide == null)
            {
                box.Children.Add(Inset(row, 12));
                return box;
            }

            var tap = new Tap { Child = row, Padding = new Thickness(12), CornerRadius = new CornerRadius(14), Normal = Look.Surface2 };
            tap.Background = Look.Surface2;
            ToolTip.SetTip(tap, "Where to get it / how to do it");
            tap.Click += () =>
            {
                if (!expanded.Remove(id)) expanded.Add(id);
                Build();
            };
            box.Children.Add(tap);
            if (expanded.Contains(id))
            {
                var g = guide();
                var holder = new Border { Child = g, BorderBrush = Look.Accent, BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(14, 10, 6, 6), Margin = new Thickness(18, 6, 0, 4) };
                box.Children.Add(holder);
            }

            return box;
        }

        private Control DiscoverGuide()
        {
            var parents = EngineerGuides.Parents(info);
            if (parents.Count == 0)
                return T("Public knowledge: every commander knows about this engineer. Go straight to the invitation step.", 12.5, Look.Text);
            var p = V(8, T(info.OnFoot
                ? "You learn about this engineer from a referral: hand the engineer(s) below the items they ask for."
                : "You learn about this engineer from the one below: reach roughly grade 3 with them (keep crafting there) and they'll introduce you.", 12.5, Look.Text));
            foreach (var n in parents) p.Children.Add(EngineerLink(n));
            return p;
        }

        private Control TextGuide(string text)
        {
            var g = EngineerGuides.ForText(text);
            var p = V(8);
            p.Children.Add(T(g?.How ?? "No guide for this one yet: check the engineer's page on Inara or the ED wiki.", 12.5, Look.Text));
            if (g?.System != null) p.Children.Add(BlueprintCard.SystemLink(g.System, g.Station));
            if (text.IndexOf("Travel", StringComparison.OrdinalIgnoreCase) >= 0)
                p.Children.Add(Btn("Open the galaxy map", () => Shell.Instance?.Open<GalaxyPage>("galaxy"), BtnKind.Soft));
            return p;
        }

        private Control ItemGuide(string item, int have, int need)
        {
            var g = EngineerGuides.ForItem(item);
            var p = V(8);
            p.Children.Add(Hz(8, T(item, 14, Look.Text, FontWeight.SemiBold, false), have >= need ? Good($"{have} / {need}") : Warn($"{have} / {need}")));
            p.Children.Add(T(g?.How ?? "No guide for this item yet: search it on Inara or in the Market tab.", 12.5, Look.Text));
            if (g?.System != null) p.Children.Add(Hz(6, Kit.Dim("Go to", 12), BlueprintCard.SystemLink(g.System, g.Station)));

            // where you already have some
            foreach (var (carrier, c) in CarrierData.Instance.AllCargo().Where(x => Same(x.Item.Name, item)))
                p.Children.Add(T($"⛴ {c.Count} in your {(carrier.Squadron ? "squadron carrier" : "fleet carrier")}'s cargo", 12, Look.Purple));
            foreach (var (carrier, c) in CarrierData.Instance.AllLocker().Where(x => Same(x.Item.Name, item)))
                p.Children.Add(T($"⛴ {c.Count} with your {(carrier.Squadron ? "squadron carrier" : "fleet carrier")}'s bartender", 12, Look.Purple));

            // known places for materials
            var places = LocationsData.All.Where(l => l.AllMaterials.Any(m => Same(m, item))).Take(4).ToList();
            foreach (var l in places) p.Children.Add(Hz(4, Kit.Dim("•", 12), BlueprintCard.SystemLink(l.System, l.Name + (string.IsNullOrEmpty(l.Body) ? "" : " (" + l.Body + ")"))));

            var buttons = new WrapPanel();
            void Add(Control c)
            {
                c.Margin = new Thickness(0, 0, 8, 6);
                buttons.Children.Add(c);
            }

            if (g == null || g.Market || g.Station != null)
                Add(Btn("Find nearest seller", () => Shell.Instance?.Open<FindCommodityView>("market", "find")?.ShowSearch(item, true), BtnKind.Primary, "Market → Buy / sell commodity (Spansh)"));
            if (g?.Material == true)
                Add(Btn("Material traders", () => Shell.Instance?.Open<PlacesPage>("exploration", "places")?.ShowSearch("Material trader"), BtnKind.Soft));
            Add(Btn("Copy name", () => Copy(buttons, item), BtnKind.Soft));
            p.Children.Add(buttons);
            return p;
        }

        private static bool Same(string a, string b)
        {
            string k(string x)
            {
                var v = EngineersPage.Simple(x);
                return v.EndsWith("s") ? v.Substring(0, v.Length - 1) : v;
            }

            return k(a) == k(b);
        }

        private Control Relations(Dictionary<string, EngineerStatus> status)
        {
            var p = V(8, CardHeader("Unlock chain"));
            var parents = EngineerGuides.Parents(info);
            var children = EngineerInfo.All.Where(e => EngineerGuides.Parents(e).Contains(info.Name)).ToList();
            p.Children.Add(Kit.Dim("Introduced by", 11.5));
            if (parents.Count == 0) p.Children.Add(T("Nobody: public knowledge", 12.5, Look.Text));
            foreach (var n in parents) p.Children.Add(EngineerLink(n, status));
            p.Children.Add(Kit.Dim("Introduces", 11.5));
            if (children.Count == 0) p.Children.Add(T("Nobody", 12.5, Look.Text));
            foreach (var c in children) p.Children.Add(EngineerLink(c.Name, status));
            return p;
        }

        internal static Control EngineerLink(string name, Dictionary<string, EngineerStatus> status = null)
        {
            if (status == null) lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
            var st = EngineersPage.StatusFor(name, status);
            var row = Dock(EngineersPage.StatusChip(st), T(name + "  ›", 13, Look.AccentText, FontWeight.SemiBold, false));
            var tap = new Tap { Child = row, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10) };
            ToolTip.SetTip(tap, "Open " + name);
            tap.Click += () => Open(name);
            return tap;
        }

        private static Dictionary<string, int> MaterialCounts()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Inventory.Instance.Entries())
                if (e.Data?.Name != null) d[e.Data.Name] = Math.Max(0, e.Count);
            return d;
        }

        /// <summary>"+45% to +55% Optimal mass": one effect of a blueprint grade or an experimental.</summary>
        private static (string text, bool good) Effect(string attr, double min, double max)
        {
            var data = OutfittingData.Instance;
            data.Attributes.TryGetValue(attr, out var def);
            var higher = def?.HigherBetter ?? true;
            string F(double v)
            {
                if (def?.Type == "percentage" && def.Method == "additive") return $"{v * 100:+0.#;-0.#} pt";
                if (def?.Type == "percentage" || def == null) return $"{v * 100:+0.#;-0.#}%";
                return $"{v:+0.##;-0.##}";
            }

            var range = Math.Abs(max - min) < 1e-9 ? F(max) : $"{F(min)} to {F(max)}";
            var good = higher ? (min + max) / 2 >= 0 : (min + max) / 2 <= 0;
            return ($"{range} {OutfittingPage.Name(attr).Replace(" (t)", "").Replace(" (MW)", "").Replace(" (s)", "").Replace(" (m)", "")}", good);
        }

        private static Control EffectList(IEnumerable<(string text, bool good)> effects)
        {
            var w = new WrapPanel();
            foreach (var (text, good) in effects.OrderBy(e => e.good ? 0 : 1))
            {
                var c = Chip(text, good ? Look.GoodSoft : Look.BadSoft, good ? Look.Good : Look.Bad, 11);
                c.Margin = new Thickness(0, 0, 5, 5);
                w.Children.Add(c);
            }

            return w;
        }

        /// <summary>A short sentence from a blueprint's top-grade effects: what it improves and what it costs.</summary>
        private static string Explain(List<(string text, bool good)> fx)
        {
            var good = fx.Where(f => f.good).Select(f => f.text).ToList();
            var bad = fx.Where(f => !f.good).Select(f => f.text).ToList();
            return (good.Count > 0 ? "Improves: " + string.Join(", ", good) + "." : "") + (bad.Count > 0 ? " Trade-off: " + string.Join(", ", bad) + "." : "");
        }

        /// <summary>One module type at this engineer: every blueprint with effects and materials per grade, and the experimentals.</summary>
        private Control ModuleDetails(string module, int maxGrade, int canNow, Dictionary<string, int> counts, EngineerStatus st)
        {
            var data = OutfittingData.Instance;
            var groups = data.Groups.Values.Where(g => string.Equals(g.Name, module, StringComparison.OrdinalIgnoreCase)).ToList();
            var p = new StackPanel { Spacing = 10, Margin = new Thickness(10, 4, 4, 10) };
            foreach (var key in groups.SelectMany(g => g.Blueprints).Distinct())
            {
                if (!data.Blueprints.TryGetValue(key, out var bp) || bp.Grades.Count == 0) continue;
                var top = Math.Min(maxGrade, bp.MaxGrade);
                var topGrade = bp.Grades.Where(g => g.Key <= top).OrderByDescending(g => g.Key).FirstOrDefault().Value;
                var fx = topGrade?.Features.Select(f => Effect(f.Key, f.Value.Length > 0 ? f.Value[0] : 0, f.Value.Length > 1 ? f.Value[1] : f.Value[0])).ToList() ?? new List<(string, bool)>();
                var box = V(6, Dock(Chip($"up to G{top}" + (canNow < top ? $" · you: G{Math.Max(canNow, 0)}" : ""), Look.Surface2, EngineeringPage.GradeBrush(top), 10.5), T(bp.Name, 13.5, Look.AccentText, FontWeight.SemiBold, false)));
                var why = T(Explain(fx), 11.5, Look.Dim, FontWeight.Normal);
                why.TextWrapping = TextWrapping.Wrap;
                box.Children.Add(why);
                box.Children.Add(Kit.Dim($"Effects at G{top} (range from a weak to a perfect roll):", 10.5));
                box.Children.Add(EffectList(fx));

                // materials per grade
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*") };
                var row = 0;
                foreach (var g in bp.Grades.Where(g => g.Key <= top))
                {
                    grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var label = T("G" + g.Key, 11.5, EngineeringPage.GradeBrush(g.Key), FontWeight.SemiBold, false);
                    label.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetRow(label, row);
                    grid.Children.Add(label);
                    var mats = new WrapPanel();
                    foreach (var c in g.Value.Components)
                    {
                        var have = counts.TryGetValue(c.Key, out var h) ? h : 0;
                        var chip = Chip($"{c.Value}× {c.Key} ({have})", have >= c.Value ? Look.GoodSoft : Look.BadSoft, have >= c.Value ? Look.Good : Look.Bad, 10.5);
                        chip.Margin = new Thickness(0, 0, 4, 4);
                        mats.Children.Add(chip);
                    }

                    Grid.SetRow(mats, row);
                    Grid.SetColumn(mats, 1);
                    grid.Children.Add(mats);
                    row++;
                }

                box.Children.Add(Kit.Dim("Materials per roll (you have):", 10.5));
                box.Children.Add(grid);
                var costs = EngineerData.GradeCosts(key, top, st);
                box.Children.Add(Kit.Dim("Typical rolls here: " + string.Join(", ", costs.Select(c => $"G{c.Grade} {c.Rolls}" + (c.Leveled ? "" : " (first time)"))) + ". Hover for the total.", 10.5));
                var tip = EngineersPage.MaterialsTip($"{bp.Name}: G1 to G{top}, typical rolls", EngineerData.Sum(costs));
                var inset = Inset(box, 10);
                if (tip != null) ToolTip.SetTip(inset, tip);
                p.Children.Add(inset);
            }

            var specials = groups.SelectMany(g => g.Specials).Distinct().Select(k => data.Specials.TryGetValue(k, out var sp) ? sp : null).Where(x => x != null).OrderBy(x => x.Name).ToList();
            if (specials.Count > 0)
            {
                p.Children.Add(T("Experimental effects", 13, Look.Purple, FontWeight.SemiBold, false));
                foreach (var sp in specials)
                {
                    var box = V(5, T("★ " + sp.Name, 13, Look.Text, FontWeight.SemiBold, false));
                    if (!string.IsNullOrEmpty(sp.Description))
                    {
                        var d = T(sp.Description, 11.5, Look.Dim, FontWeight.Normal);
                        d.TextWrapping = TextWrapping.Wrap;
                        box.Children.Add(d);
                    }

                    if (sp.Actions.Count > 0) box.Children.Add(EffectList(sp.Actions.Select(a => Effect(a.Key, a.Value, a.Value))));
                    var mats = new WrapPanel();
                    foreach (var c in sp.Components)
                    {
                        var have = counts.TryGetValue(c.Key, out var h) ? h : 0;
                        var chip = Chip($"{c.Value}× {c.Key} ({have})", have >= c.Value ? Look.GoodSoft : Look.BadSoft, have >= c.Value ? Look.Good : Look.Bad, 10.5);
                        chip.Margin = new Thickness(0, 0, 4, 4);
                        mats.Children.Add(chip);
                    }

                    box.Children.Add(mats);
                    var inset = Inset(box, 10);
                    var tip = EngineersPage.MaterialsTip(sp.Name, sp.Components);
                    if (tip != null) ToolTip.SetTip(inset, tip);
                    p.Children.Add(inset);
                }
            }

            if (p.Children.Count == 0) p.Children.Add(Kit.Dim("No blueprint data for this module.", 12));
            return p;
        }

        private Control Offers(string key, EngineerStatus s)
        {
            if (key == null || !OutfittingData.Instance.Engineers.TryGetValue(key, out var mods)) return null;
            var p = V(6, CardHeader("Modifications offered", "Module · highest grade · what you can roll here now"));
            var ed = EngineerData.Instance;
            var pin = ed.Pinned(key);
            if (pin != null) p.Children.Add(Inset(V(2, Kit.Dim("Pinned here", 11), T($"{pin.Label} · G{pin.MaxGrade}", 13.5, Look.AccentText, FontWeight.SemiBold, false)), 10));
            var reach = s?.Unlocked == true ? Math.Max(1, s.Rank) : 0;
            p.Children.Add(Kit.Dim("Click a module for its blueprints (effects and materials per grade) and experimental effects.", 11.5));
            var counts = MaterialCounts();
            foreach (var m in mods.OrderBy(m => m.Key))
            {
                var can = Math.Min(m.Value, reach);
                var id = "mod:" + m.Key;
                var open = expanded.Contains(id);
                var right = Hz(6, Chip("G" + m.Value, Look.Surface2, EngineeringPage.GradeBrush(m.Value), 11), reach == 0 ? Chip("locked", Look.Surface2, Look.Faint, 10.5) : can >= m.Value ? Good("✓") : Warn($"G{can} now"), T(open ? "▾" : "▸", 13, Look.Dim, FontWeight.Normal, false));
                var tap = new Tap { Child = Dock(right, T(m.Key, 13.5, Look.Text, FontWeight.SemiBold, false)), Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = open ? Look.Surface2 : Brushes.Transparent };
                tap.Paint();
                tap.Click += () =>
                {
                    if (!expanded.Remove(id)) expanded.Add(id);
                    Build();
                };
                p.Children.Add(tap);
                if (open) p.Children.Add(ModuleDetails(m.Key, m.Value, can, counts, s));
                p.Children.Add(new Border { Height = 1, Background = Look.Line, Opacity = 0.6 });
            }

            var options = EngineerData.Options(key);
            if (options.Count > 0)
            {
                p.Children.Add(Kit.Dim($"{options.Count} blueprints in all · pin one on the Engineers page", 11.5));
            }

            return p;
        }
    }

    /// <summary>Who introduces whom, drawn as a tree. Click an engineer to open them.</summary>
    public class EngineerTreeWindow : Window
    {
        private static EngineerTreeWindow open;

        public static EngineerTreeWindow Open(bool onFoot = false, string highlight = null)
        {
            if (open != null)
            {
                open.ShowTree(onFoot, highlight);
                open.Activate();
                return open;
            }

            open = new EngineerTreeWindow();
            open.Closed += (s, e) => open = null;
            open.ShowTree(onFoot, highlight);
            open.Show();
            return open;
        }

        private readonly Segmented which = new Segmented(new[] { ("ship", "Ship engineers"), ("foot", "On-foot engineers") }, "ship", 12);
        private readonly ContentControl area = new ContentControl();
        private string highlight;

        private EngineerTreeWindow()
        {
            Title = "ED Toolbox · Engineer unlock chain";
            Width = 1180;
            Height = 900;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);
            var title = Title("Unlock chain");
            title.FontSize = 30;
            var legend = Hz(8, Good("Unlocked"), Info("Invited"), Warn("Acquainted"), Chip("not met"));
            var head = Dock(legend, V(4, title, Kit.Dim("Each engineer introduces the ones to the right of them. Click an engineer for details and how to unlock them."), which));
            legend.VerticalAlignment = VerticalAlignment.Bottom;
            which.HorizontalAlignment = HorizontalAlignment.Left;
            which.Margin = new Thickness(0, 8, 0, 0);
            head.Margin = new Thickness(0, 0, 0, 14);
            which.Changed += k => Draw();
            var root = new DockPanel { Margin = new Thickness(26, 18, 26, 20) };
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            root.Children.Add(head);
            var scroll = new ScrollViewer { Content = area, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            root.Children.Add(Card(scroll, 18));
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
            Action refresh = () => Avalonia.Threading.Dispatcher.UIThread.Post(Draw);
            EngineerData.Instance.Changed += refresh;
            Closed += (s, e) => EngineerData.Instance.Changed -= refresh;
        }

        private void ShowTree(bool onFoot, string highlight)
        {
            this.highlight = highlight;
            which.Select(onFoot ? "foot" : "ship", false);
            Draw();
        }

        private const double NodeW = 210, NodeH = 54, ColGap = 70, RowGap = 14;

        private void Draw()
        {
            var foot = which.Selected == "foot";
            var list = EngineerInfo.All.Where(e => e.OnFoot == foot).ToList();
            Dictionary<string, EngineerStatus> status;
            lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

            // first parent is the layout parent, the others get extra lines
            var parentOf = list.ToDictionary(e => e.Name, e => EngineerGuides.Parents(e));
            var kids = list.ToDictionary(e => e.Name, e => list.Where(c => parentOf[c.Name].FirstOrDefault() == e.Name).OrderBy(c => c.Region).ThenBy(c => c.Name).ToList());
            var pos = new Dictionary<string, Point>();
            var next = 0.0;
            var maxDepth = 0;

            double Place(EngineerInfo e, int depth)
            {
                maxDepth = Math.Max(maxDepth, depth);
                double y;
                if (kids[e.Name].Count == 0)
                {
                    y = next;
                    next += NodeH + RowGap;
                }
                else
                {
                    var ys = kids[e.Name].Select(k => Place(k, depth + 1)).ToList();
                    y = (ys.First() + ys.Last()) / 2;
                }

                pos[e.Name] = new Point(depth * (NodeW + ColGap), y);
                return y;
            }

            var roots = list.Where(e => parentOf[e.Name].Count == 0 || !list.Any(p => p.Name == parentOf[e.Name][0])).OrderBy(e => e.Region).ThenBy(e => e.Name).ToList();
            foreach (var r in roots)
            {
                Place(r, 0);
                next += RowGap * 1.5;
            }

            var canvas = new Canvas { Width = (maxDepth + 1) * (NodeW + ColGap), Height = Math.Max(next, NodeH) };

            // lines first, under the nodes
            foreach (var e in list)
            foreach (var parent in parentOf[e.Name])
            {
                if (!pos.TryGetValue(parent, out var a) || !pos.TryGetValue(e.Name, out var b)) continue;
                var x1 = a.X + NodeW;
                var y1 = a.Y + NodeH / 2;
                var x2 = b.X;
                var y2 = b.Y + NodeH / 2;
                var mid = x1 + ColGap / 2;
                var done = EngineersPage.StatusFor(e.Name, status)?.Unlocked == true;
                var line = new Polyline
                {
                    Points = new List<Point> { new Point(x1, y1), new Point(mid, y1), new Point(mid, y2), new Point(x2, y2) },
                    Stroke = done ? Look.Good : Look.Line,
                    StrokeThickness = done ? 2 : 1.5,
                    StrokeDashArray = parent == parentOf[e.Name][0] ? null : new Avalonia.Collections.AvaloniaList<double> { 3, 3 }
                };
                canvas.Children.Add(line);
            }

            foreach (var e in list)
            {
                var st = EngineersPage.StatusFor(e.Name, status);
                IBrush edge = st == null ? Look.Line : st.Unlocked ? Look.Good : st.Progress == "Invited" ? Look.Info : st.Progress == "Acquainted" ? Look.Warn : Look.Line;
                var grade = st?.Unlocked == true && !e.OnFoot && st.Rank > 0 ? $"G{st.Rank}" : st?.Progress ?? "not met";
                var region = e.Region != "Bubble" ? " · " + e.Region : "";
                var content = V(1, T(e.Name, 13, Look.Text, FontWeight.SemiBold, false), T($"{grade} · {e.System}{region}", 11, Look.Dim, FontWeight.Normal, false));
                content.VerticalAlignment = VerticalAlignment.Center;
                var node = new Tap
                {
                    Child = content, Width = NodeW, Height = NodeH, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(12),
                    Normal = Look.Surface2, BorderBrush = e.Name == highlight ? Look.Accent : edge, BorderThickness = new Thickness(e.Name == highlight ? 3 : 1.5)
                };
                node.Background = Look.Surface2;
                ToolTip.SetTip(node, $"{e.Name}\n{e.System} · {e.Base}\nInvitation: {e.Meet}" + (e.Unlock != null ? $"\nUnlock: {e.Unlock}" : "") + (e.Referral != null ? $"\nReferral: {e.Referral}" : ""));
                var name = e.Name;
                node.Click += () => EngineerWindow.Open(name);
                Canvas.SetLeft(node, pos[e.Name].X);
                Canvas.SetTop(node, pos[e.Name].Y);
                canvas.Children.Add(node);
            }

            area.Content = canvas;
        }
    }
}
