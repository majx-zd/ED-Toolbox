using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Every engineer (ship and on foot) as a tile: where they are, how to discover, meet and unlock them with your
    /// progress from the journal, grade progress, what they offer, the blueprint pinned with them and its materials.
    /// Recommended pins at the bottom.
    /// </summary>
    public class EngineersPage : EngineeringPage
    {
        private readonly TextBlock unlocked = Big("—"), pinned = Big("—"), g5 = Big("—"), todo = Big("—");
        private readonly StackPanel recommended = new StackPanel { Spacing = 8 };
        private readonly WrapPanel engineers = new WrapPanel();
        private readonly TextBox filter = Input("Filter engineers or blueprints…", null, 260);
        private string subtitle = "";
        private readonly Segmented show = new Segmented(new[] { ("all", "All"), ("ship", "Ship"), ("foot", "On foot"), ("unlocked", "Unlocked"), ("locked", "Not unlocked yet") }, "all", 12);
        public override string Title => "Engineers";
        public override string Subtitle => subtitle;

        private double tileWidth = 400, areaWidth;

        public EngineersPage()
        {
            void Fit(double width)
            {
                if (width <= 0 || Math.Abs(width - areaWidth) < 1) return;
                areaWidth = width;
                var cols = Math.Max(1, (int)((areaWidth + 16) / 396));
                tileWidth = Math.Floor((areaWidth - 16 * cols) / cols) - 0.5;
                foreach (var c in engineers.Children) c.Width = tileWidth;
            }


            Border Tile(string label, TextBlock big, string note) => Card(V(4, Kit.Dim(label, 12.5), big, Kit.Dim(note, 11.5)), 18);
            var tiles = Cols("*,*,*,*", 16, Tile("Engineers unlocked", unlocked, "ship engineers, from your journals"), Tile("Blueprints pinned", pinned, "one per engineer"), Tile("Pinned at grade 5", g5, "full remote rolls"), Tile("Recommended, not pinned", todo, "worth a visit"));
            filter.TextChanged += (s, e) => Refresh();
            show.Changed += k => Refresh();
            var recCard = Card(V(10, CardHeader("Recommended pins", "Best engineer for each important blueprint, one pin each · blueprints in your saved outfitting builds count extra"), recommended));
            var chainBtn = Btn("Unlock chain", () => EngineerTreeWindow.Open(show.Selected == "foot"), BtnKind.Primary, "Who introduces whom, as a tree");
            chainBtn.VerticalAlignment = VerticalAlignment.Center;
            var head = V(2, H("Engineers"), Kit.Dim("Status, grade and progress come from your journals (EngineerProgress). Pins are set here: the journal doesn't record them. Click an engineer for details."));
            head.SizeChanged += (s, e) => Fit(e.NewSize.Width);
            Content = Toolbar(Hz(10, filter, show, chainBtn), Scroll(V(18, tiles, head, engineers, recCard, new Border { Height = 8 })));
            Live(Refresh, f => EngineerData.Instance.Changed += f, f => Inventory.Instance.Changed += f, f => CommanderTracker.Instance.Changed += f, f => CarrierData.Instance.Changed += f);
        }

        public override void ShowSearch(string text) => filter.Text = text;

        private static string Where(string engineer)
        {
            var l = LocationsData.All.FirstOrDefault(x => string.Equals(x.EngineerName, engineer, StringComparison.OrdinalIgnoreCase));
            return l == null ? null : l.System + (string.IsNullOrEmpty(l.Body) ? "" : " · " + l.Body);
        }

        internal static Border StatusChip(EngineerStatus s)
        {
            if (s == null) return Chip("not met");
            switch (s.Progress)
            {
                case "Unlocked": return Good("Unlocked");
                case "Barred": return Bad("Barred");
                case "Invited": return Info("Invited");
                case "Acquainted": return Warn("Acquainted");
                default: return Chip(s.Progress ?? "known");
            }
        }

        private static HashSet<string> Planned()
        {
            try
            {
                return new HashSet<string>(BuildStore.LoadAll().SelectMany(b => b.Mounts).Select(m => m.Blueprint).Where(b => !string.IsNullOrEmpty(b)), StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return new HashSet<string>();
            }
        }

        private new void Refresh()
        {
            var ed = EngineerData.Instance;
            var data = OutfittingData.Instance;
            Dictionary<string, EngineerStatus> status;
            lock (ed.Sync) status = ed.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
            var names = data.Engineers.Keys.OrderBy(n => n).ToList();
            var pins = names.Select(n => (n, pin: ed.Pinned(n))).Where(x => x.pin != null).ToList();
            var recs = ed.Recommend(Planned());

            unlocked.Text = $"{names.Count(n => status.TryGetValue(n, out var s) && s.Unlocked)} / {names.Count}";
            pinned.Text = $"{pins.Count} / {names.Count}";
            g5.Text = pins.Count(p => Math.Min(p.pin.MaxGrade, status.TryGetValue(p.n, out var s) ? Math.Max(1, s.Rank) : 0) >= 5).ToString();
            var missing = recs.Where(r => !pins.Any(p => p.pin.Blueprint == r.Option.Blueprint && p.pin.Module == r.Option.Module && Grade(p.n, p.pin, status) >= r.Option.MaxGrade)).ToList();
            todo.Text = missing.Count.ToString();
            subtitle = ed.Ready ? $"{status.Count} engineers in your journals · pins are saved in ED Toolbox" : "Reading engineer progress from your journals…";
            NotifyHeader();

            recommended.Children.Clear();
            foreach (var r in recs)
            {
                var o = r.Option;
                status.TryGetValue(o.Engineer, out var s);
                var current = ed.Pinned(o.Engineer);
                var isPinned = current != null && EngineerData.OptionKey(current) == EngineerData.OptionKey(o);
                var already = pins.FirstOrDefault(p => p.pin.Blueprint == o.Blueprint && p.pin.Module == o.Module);
                var right = Hz(6, Chip("G" + o.MaxGrade, Look.Surface2, GradeBrush(o.MaxGrade), 11), StatusChip(s),
                    isPinned ? Good("✓ pinned") : (Control)Btn(current == null ? "Pin" : "Pin instead", () => ed.SetPin(o.Engineer, EngineerData.OptionKey(o)), BtnKind.Primary,
                        current == null ? $"Mark {o.Label} as pinned with {o.Engineer}" : $"Replaces your {current.Label} pin with {o.Engineer}"));
                right.VerticalAlignment = VerticalAlignment.Center;
                var note = r.Reason + (already.pin != null && !isPinned ? $" · you have it pinned with {already.n}" : "") + (current != null && !isPinned ? $" · {o.Engineer} currently has {current.Label}" : "");
                var left = V(1, Hz(8, T(o.Label, 14, Look.Text, FontWeight.SemiBold, false), r.InPlan ? AccentChip("in your builds") : null),
                    Kit.Dim($"{o.Engineer}" + (Where(o.Engineer) is string w ? " · " + w : ""), 12), Kit.Dim(note, 11.5));
                recommended.Children.Add(Inset(Dock(right, left), 12));
            }

            engineers.Children.Clear();
            var q = (filter.Text ?? "").Trim();
            var counts = Holdings();
            var ranks = CommanderRanks();
            var list = EngineerInfo.All.Select(info => (info, key: OutfitKey(info.Name, names), st: StatusFor(info.Name, status)))
                .OrderBy(x => Order(x.st)).ThenBy(x => x.info.OnFoot).ThenBy(x => x.info.Name).ToList();
            foreach (var (info, key, s) in list)
            {
                var unlockedNow = s?.Unlocked == true;
                if (show.Selected == "ship" && info.OnFoot) continue;
                if (show.Selected == "foot" && !info.OnFoot) continue;
                if (show.Selected == "unlocked" && !unlockedNow) continue;
                if (show.Selected == "locked" && unlockedNow) continue;
                var options = key != null ? EngineerData.Options(key) : new List<PinOption>();
                if (q.Length > 0 && !(info.Name + " " + info.System + " " + info.Base).ToLowerInvariant().Contains(q.ToLowerInvariant()) && !options.Any(o => o.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                engineers.Children.Add(EngineerTile(info, key, s, options, counts, ranks, status));
            }

            if (engineers.Children.Count == 0) engineers.Children.Add(Empty("No engineer matches.", "⚙"));
        }

        private static int Order(EngineerStatus s)
        {
            if (s == null) return 4;
            switch (s.Progress)
            {
                case "Unlocked": return 0;
                case "Acquainted": return 1;
                case "Invited": return 2;
                default: return 3;
            }
        }

        internal static string Simple(string n) => new string((n ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant().Replace("theblaster", "");

        internal static string OutfitKey(string name, List<string> keys) => keys.FirstOrDefault(k => Simple(k) == Simple(name));

        internal static EngineerStatus StatusFor(string name, Dictionary<string, EngineerStatus> status) =>
            status.TryGetValue(name, out var s) ? s : status.FirstOrDefault(kv => Simple(kv.Key) == Simple(name)).Value;

        /// <summary>What you hold of everything, by simplified name: materials, data, Odyssey items, ship cargo, carriers.</summary>
        internal static Dictionary<string, int> Holdings()
        {
            var d = new Dictionary<string, int>();
            void Add(string name, int n)
            {
                if (string.IsNullOrEmpty(name) || n <= 0) return;
                var k = Key(name);
                d[k] = (d.TryGetValue(k, out var v) ? v : 0) + n;
            }

            try
            {
                var inv = Inventory.Instance;
                if (inv.Loaded) foreach (var e in inv.Entries()) Add(e.Data.Name, e.Count);
                Dictionary<string, int> cargo;
                lock (LiveJournal.Instance.Sync) cargo = LiveJournal.Instance.Cargo.ToDictionary(k => k.Key, k => k.Value);
                foreach (var kv in cargo) Add(LiveJournal.CommodityName(kv.Key), kv.Value);
                foreach (var (_, item) in CarrierData.Instance.AllCargo()) Add(item.Name, item.Count);
                foreach (var (_, item) in CarrierData.Instance.AllLocker()) Add(item.Name, item.Count);
            }
            catch
            {
                // not ready
            }

            return d;
        }

        private static string Key(string name)
        {
            var k = Simple(name);
            return k.EndsWith("s") ? k.Substring(0, k.Length - 1) : k;
        }

        internal static int Have(Dictionary<string, int> counts, string item) => item != null && counts.TryGetValue(Key(item), out var n) ? n : 0;

        internal static Dictionary<string, RankInfo> CommanderRanks()
        {
            var c = CommanderTracker.Instance;
            lock (c.Sync) return c.Ranks.ToDictionary(k => k.Key, v => v.Value);
        }

        private Control EngineerTile(EngineerInfo info, string key, EngineerStatus s, List<PinOption> options, Dictionary<string, int> counts, Dictionary<string, RankInfo> ranks, Dictionary<string, EngineerStatus> status)
        {
            var ed = EngineerData.Instance;
            var card = V(10);
            var kind = info.OnFoot ? Chip("On foot", Look.Surface2, Look.Purple, 10.5) : Chip("Ship", Look.Surface2, Look.Info, 10.5);
            var region = info.Region != "Bubble" ? Chip(info.Region, Look.Surface2, Look.Warn, 10.5) : null;
            var more = T("Details ›", 11.5, Look.AccentText, FontWeight.SemiBold, false);
            card.Children.Add(Dock(V(4, StatusChip(s), more), V(2, T(info.Name, 17, Look.Text, FontWeight.SemiBold, false), Hz(6, kind, region))));
            card.Children.Add(BlueprintCard.SystemLink(info.System, info.Base + (LocationsData.All.FirstOrDefault(l => Simple(l.EngineerName) == Simple(info.Name))?.Body is string body && body.Length > 0 ? " · " + body : "")));

            // grade progress (ship engineers)
            if (!info.OnFoot && s != null && s.Unlocked)
            {
                var rank = Math.Max(1, s.Rank);
                card.Children.Add(Meter($"Grade {rank} access", rank >= 5 ? 1 : (rank - 1 + s.RankProgress / 100.0) / 4.0,
                    rank >= 5 ? "G5 · max" : $"{s.RankProgress}% to grade {rank + 1}", rank >= 5 ? (IBrush)Look.Good : Look.AccentText));
            }

            // the steps to unlock, with your progress
            var steps = new StackPanel { Spacing = 5 };
            var known = s != null;
            var invited = s != null && (s.Progress == "Invited" || s.Progress == "Acquainted" || s.Unlocked);
            steps.Children.Add(Step("Discover", info.Discover, known, null));
            string rankNote = null;
            var rankOk = false;
            if (info.RankCategory != null && ranks.TryGetValue(info.RankCategory, out var r))
            {
                rankOk = r.Rank >= info.RankNeeded;
                rankNote = $"you: {r.Title}";
            }

            steps.Children.Add(Step("Invitation", info.Meet, invited || rankOk && known, invited ? null : rankNote));
            if (!info.OnFoot)
            {
                string itemNote = null;
                if (info.UnlockItem != null)
                {
                    var have = Have(counts, info.UnlockItem);
                    itemNote = $"you have {have} / {info.UnlockQty}";
                }

                steps.Children.Add(Step("Unlock", info.Unlock, s?.Unlocked == true, s?.Unlocked == true ? null : itemNote));
            }
            else if (info.Referral != null)
            {
                string itemNote = null;
                if (info.ReferralItem != null) itemNote = $"you have {Have(counts, info.ReferralItem)} / {info.ReferralQty}";
                steps.Children.Add(Step("Referral", info.Referral, false, itemNote));
            }

            card.Children.Add(Inset(steps, 10));

            // pinned blueprint (ship engineers)
            if (key != null && options.Count > 0)
            {
                var items = new List<(string key, string label)> { (null, "Nothing pinned") };
                items.AddRange(options.Select(o => (EngineerData.OptionKey(o), $"{o.Label} (G{o.MaxGrade})")));
                var box = new ComboBox { ItemsSource = items.Select(i => i.label).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
                var pin = ed.Pinned(key);
                box.SelectedIndex = pin == null ? 0 : Math.Max(0, items.FindIndex(i => i.key == EngineerData.OptionKey(pin)));
                box.SelectionChanged += (sender, e) =>
                {
                    var i = box.SelectedIndex;
                    if (i < 0) return;
                    var k = items[i].key;
                    var currentKey = ed.Pinned(key) is PinOption p ? EngineerData.OptionKey(p) : null;
                    if (k != currentKey) ed.SetPin(key, k);
                };
                card.Children.Add(V(4, Kit.Dim("Pinned blueprint", 11.5), box));
                if (pin != null)
                {
                    var remote = Grade(key, pin, status);
                    var best = ed.BestCrafted(key, pin.Blueprint);
                    var chips = new WrapPanel();
                    foreach (var c in new[]
                    {
                        remote >= pin.MaxGrade ? Good($"Remote workshop up to G{remote}") : Warn($"Remote up to G{Math.Max(remote, 0)} of G{pin.MaxGrade}"),
                        best > 0 ? Info($"you've rolled G{best} here") : Chip("not rolled here yet")
                    })
                    {
                        c.Margin = new Thickness(0, 0, 6, 6);
                        chips.Children.Add(c);
                    }

                    card.Children.Add(chips);
                    var plan = ed.Plan(key);
                    var target = Math.Max(1, Math.Min(pin.MaxGrade, plan.Grade > 0 ? plan.Grade : remote > 0 ? remote : pin.MaxGrade));

                    // grade buttons: pick how far you want to take it; grades above your access are marked
                    var gradeRow = new WrapPanel();
                    for (var g = 1; g <= pin.MaxGrade; g++)
                    {
                        var grade = g;
                        var locked = grade > remote;
                        var on = grade <= target;
                        var b = new Tap
                        {
                            Child = T((locked ? "🔒 " : "") + "G" + grade, 12, on ? Look.OnActivePill : locked ? Look.Faint : Look.Text, FontWeight.SemiBold, false),
                            Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 6, 6),
                            Normal = on ? (locked ? Look.Warn : Look.ActivePill) : Look.Surface2
                        };
                        b.Paint();
                        ToolTip.SetTip(b, MaterialsTip($"{pin.Label}: G1 to G{grade} (typical rolls)", EngineerData.Sum(EngineerData.GradeCosts(pin.Blueprint, grade, s))) is Control tipC
                            ? V(4, tipC, locked ? T($"Your access with {key} is G{Math.Max(remote, 0)}: G{grade} needs more reputation (craft here).", 11, Look.Warn, FontWeight.Medium) : null) : null);
                        b.Click += () => ed.SetPlan(key, grade);
                        gradeRow.Children.Add(b);
                    }

                    card.Children.Add(V(4, Kit.Dim("Plan up to grade", 11.5), gradeRow));

                    // experimental
                    var exps = EngineerData.Experimentals(pin);
                    if (exps.Count > 0)
                    {
                        var expItems = new List<(string key, string label, SpecialDef sp)> { (null, "No experimental effect", null) };
                        expItems.AddRange(exps.Select(x => (x.Key, x.Name, x)));
                        var expBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                        expBox.ItemsSource = expItems.Select(x =>
                        {
                            var t = T(x.label, 12.5, Look.Text, FontWeight.Normal, false);
                            t.HorizontalAlignment = HorizontalAlignment.Left;
                            if (x.sp != null) ToolTip.SetTip(t, MaterialsTip(x.sp.Name + (string.IsNullOrEmpty(x.sp.Description) ? "" : "\n" + x.sp.Description), x.sp.Components));
                            return (Control)t;
                        }).ToList();
                        expBox.SelectedIndex = Math.Max(0, expItems.FindIndex(x => x.key == plan.Experimental));
                        expBox.SelectionChanged += (sender, e) =>
                        {
                            var i = expBox.SelectedIndex;
                            if (i < 0 || expItems[i].key == ed.Plan(key).Experimental) return;
                            ed.SetPlan(key, experimental: expItems[i].key);
                        };
                        card.Children.Add(V(4, Kit.Dim("Pinned experimental effect", 11.5), expBox));
                    }

                    // materials: per grade (recipe × typical rolls for where you stand with this engineer), the total, plus the experimental
                    var costs = EngineerData.GradeCosts(pin.Blueprint, target, s);
                    var gradeMats = EngineerData.Sum(costs);
                    var exp = plan.Experimental != null && OutfittingData.Instance.Specials.TryGetValue(plan.Experimental, out var spDef) ? spDef : null;
                    var matCounts = Counts();
                    var mats = new StackPanel { Spacing = 3 };
                    var missing = gradeMats.Count(kv => Have(matCounts, kv.Key) < kv.Value) + (exp?.Components.Count(kv => Have(matCounts, kv.Key) < kv.Value) ?? 0);
                    mats.Children.Add(Dock(missing == 0 ? Good("all in hand") : Warn($"{missing} short"), Kit.Dim($"Materials G1–G{target} (typical rolls)", 11.5)));
                    var running = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in costs)
                    {
                        var rollsText = $"{c.Rolls} roll{(c.Rolls == 1 ? "" : "s")} · " + (c.Leveled ? "leveled" : "first time");
                        var head = Dock(T(rollsText, 10.5, c.Leveled ? Look.Good : Look.Warn, FontWeight.Medium, false), T("G" + c.Grade, 11.5, GradeBrush(c.Grade), FontWeight.SemiBold, false));
                        head.Margin = new Thickness(0, 4, 0, 0);
                        ToolTip.SetTip(head, c.Leveled
                            ? $"You're past G{c.Grade} with {key}: about {c.Rolls} roll{(c.Rolls == 1 ? "" : "s")} fill this grade."
                            : $"You're still earning reputation with {key} at G{c.Grade}: rolls fill less, about {c.Rolls} to complete it (and level them up).");
                        mats.Children.Add(head);
                        foreach (var kv in c.Total.OrderBy(k => k.Key))
                        {
                            running[kv.Key] = (running.TryGetValue(kv.Key, out var r0) ? r0 : 0) + kv.Value;
                            var enough = Have(matCounts, kv.Key) >= running[kv.Key];
                            var per = c.PerRoll[kv.Key];
                            mats.Children.Add(Dock(T(c.Rolls > 1 ? $"{per} × {c.Rolls} = {kv.Value}" : $"{kv.Value}", 11.5, enough ? Look.Dim : Look.Bad, FontWeight.Medium, false),
                                T(kv.Key, 11.5, Look.Dim, FontWeight.Normal, false)));
                        }
                    }

                    mats.Children.Add(new Border { Margin = new Thickness(0, 6, 0, 1), Child = T($"Total G1–G{target} · ~{costs.Sum(c => c.Rolls)} rolls", 11.5, Look.Text, FontWeight.SemiBold, false) });
                    foreach (var kv in gradeMats.OrderBy(k => k.Key)) mats.Children.Add(MatRow(kv.Key, kv.Value, matCounts));
                    if (exp != null)
                    {
                        mats.Children.Add(new Border { Margin = new Thickness(0, 5, 0, 1), Child = T("★ " + exp.Name, 11.5, Look.Purple, FontWeight.SemiBold, false) });
                        foreach (var kv in exp.Components.OrderBy(k => k.Key)) mats.Children.Add(MatRow(kv.Key, kv.Value, matCounts));
                    }

                    var note = T("Rolls are random in game; counts are typical. First-time grades take more while you earn reputation with the engineer.", 10, Look.Faint, FontWeight.Normal);
                    note.TextWrapping = TextWrapping.Wrap;
                    note.Margin = new Thickness(0, 4, 0, 0);
                    mats.Children.Add(note);

                    var all = new Dictionary<string, int>(gradeMats, StringComparer.OrdinalIgnoreCase);
                    if (exp != null)
                        foreach (var kv in exp.Components) all[kv.Key] = (all.TryGetValue(kv.Key, out var n) ? n : 0) + kv.Value;
                    var matsBox = Inset(mats, 8);
                    ToolTip.SetTip(matsBox, MaterialsTip($"{pin.Label} G1–G{target}" + (exp != null ? " + " + exp.Name : ""), all));
                    card.Children.Add(matsBox);
                }
            }

            // what they do
            if (key != null && OutfittingData.Instance.Engineers.TryGetValue(key, out var mods))
            {
                var offers = new WrapPanel();
                foreach (var m in mods.OrderByDescending(m => m.Value).ThenBy(m => m.Key))
                {
                    var c = Chip($"{m.Key} G{m.Value}", Look.Surface2, GradeBrush(m.Value), 10.5);
                    c.Margin = new Thickness(0, 0, 5, 5);
                    offers.Children.Add(c);
                }

                card.Children.Add(offers);
            }

            var border = Card(card, 18);
            border.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            ToolTip.SetTip(border, "Open " + info.Name);
            var name = info.Name;
            border.PointerReleased += (sender, e) =>
            {
                if (e.Handled || e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left) return;
                for (var v = e.Source as Avalonia.Visual; v != null && v != border; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v))
                    if (v is ComboBox || v is Tap || v is ComboBoxItem || v is Avalonia.Controls.Primitives.Popup) return;
                EngineerWindow.Open(name);
            };
            border.Width = tileWidth;
            border.Margin = new Thickness(0, 0, 16, 16);
            return border;
        }

        private static Control Step(string label, string text, bool done, string note)
        {
            var mark = T(done ? "✓" : "○", 13, done ? Look.Good : Look.Faint, FontWeight.SemiBold, false);
            var body = V(0, T($"{label}: {text}", 12, done ? Look.Dim : Look.Text, FontWeight.Normal), note != null ? T(note, 11, Look.AccentText, FontWeight.Medium, false) : null);
            return Hz(8, mark, body);
        }

        /// <summary>Material counts by name (ship storage).</summary>
        private static Dictionary<string, int> Counts()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Inventory.Instance.Entries())
                if (e.Data?.Name != null) d[Key(e.Data.Name)] = Math.Max(0, e.Count);
            return d;
        }

        private static Control MatRow(string name, int need, Dictionary<string, int> counts)
        {
            var have = Have(counts, name);
            return Dock(T($"{have} / {need}", 12, have >= need ? Look.Good : Look.Bad, FontWeight.SemiBold, false), T(name, 12, Look.Text, FontWeight.Normal, false));
        }

        /// <summary>Hover card: what you have and what you're missing for a set of materials.</summary>
        internal static Control MaterialsTip(string title, Dictionary<string, int> need)
        {
            if (need == null || need.Count == 0) return null;
            var counts = Counts();
            var p = new StackPanel { Spacing = 3, MaxWidth = 380 };
            var head = T(title, 12.5, Look.Text, FontWeight.SemiBold);
            head.TextWrapping = TextWrapping.Wrap;
            p.Children.Add(head);
            var have = need.Where(kv => Have(counts, kv.Key) >= kv.Value).OrderBy(kv => kv.Key).ToList();
            var shortOf = need.Where(kv => Have(counts, kv.Key) < kv.Value).OrderBy(kv => kv.Key).ToList();
            if (shortOf.Count > 0)
            {
                p.Children.Add(T("Missing", 11, Look.Bad, FontWeight.SemiBold, false));
                foreach (var kv in shortOf) p.Children.Add(Dock(T($"need {kv.Value - Have(counts, kv.Key)} more ({Have(counts, kv.Key)} / {kv.Value})", 11.5, Look.Bad, FontWeight.Medium, false), T(kv.Key, 11.5, Look.Text, FontWeight.Normal, false)));
            }

            if (have.Count > 0)
            {
                p.Children.Add(T("You have", 11, Look.Good, FontWeight.SemiBold, false));
                foreach (var kv in have) p.Children.Add(Dock(T($"{Have(counts, kv.Key)} / {kv.Value}", 11.5, Look.Good, FontWeight.Medium, false), T(kv.Key, 11.5, Look.Text, FontWeight.Normal, false)));
            }

            return p;
        }

        internal static EDEngineer.Models.Blueprint FindBlueprint(PinOption pin, int grade)
        {
            var inv = Inventory.Instance;
            if (!inv.Loaded) return null;
            List<EDEngineer.Models.Blueprint> all;
            lock (inv.Sync) all = inv.Blueprints.ToList();
            bool Same(string a, string b) => string.Equals(Simple(a), Simple(b));
            bool SameModule(string t) => Same(t, pin.Module) || Simple(t).Contains(Simple(pin.Module)) || Simple(pin.Module).Contains(Simple(t));
            // blueprint names differ between the two data sets ("Increased range" / "Increased FSD Range"): every word of the pin's name must appear
            var words = (pin.Name ?? "").ToLowerInvariant().Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 2).ToList();
            bool SameName(string n) => Same(n, pin.Name) || (words.Count > 0 && words.All(w => (n ?? "").ToLowerInvariant().Contains(w)));
            var match = all.Where(b => b.Grade.HasValue && SameModule(b.Type) && SameName(b.BlueprintName)).ToList();
            return match.FirstOrDefault(b => b.Grade == grade) ?? match.Where(b => b.Grade.HasValue && b.Grade <= grade).OrderByDescending(b => b.Grade).FirstOrDefault();
        }

        /// <summary>Highest grade the remote workshop gives for a pin: the engineer's max for it, capped by your rank.</summary>
        internal static int Grade(string engineer, PinOption pin, Dictionary<string, EngineerStatus> status)
        {
            var rank = status.TryGetValue(engineer, out var s) && s.Rank > 0 ? s.Rank : (s?.Unlocked == true ? 1 : 0);
            return Math.Min(pin.MaxGrade, rank);
        }
    }
}
