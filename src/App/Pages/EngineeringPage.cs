using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Models;
using EDEngineer.Models.Utils;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Engineering: materials, data, Odyssey items, blueprints and the shopping list (real journal counts only).</summary>
    public abstract class EngineeringPage : Page, ISearchTarget
    {
        public static Page Group() => new GroupPage("Engineering", new List<(string, string, Func<Page>)>
        {
            ("materials", "Materials", () => new MaterialsView("Materials", e => e.Data.Kind == Kind.Material, false, true)),
            ("data", "Data", () => new MaterialsView("Data", e => e.Data.Kind == Kind.Data)),
            ("odyssey", "Odyssey", () => new MaterialsView("Odyssey items", e => e.Data.Kind == Kind.OdysseyIngredient, true)),
            ("engineers", "Engineers", () => new EngineersPage()),
            ("blueprints", "Blueprints", () => new BlueprintsView()),
            ("shopping", "Shopping list", () => new ShoppingView())
        });

        public static string KeyFor(Entry e) => e.Data.Kind == Kind.Data ? "data" : e.Data.Kind == Kind.OdysseyIngredient ? "odyssey" : "materials";

        public abstract void ShowSearch(string text);

        public static string Nice(EDEngineer.Models.Group? g)
        {
            if (g == null) return "Other";
            var s = g.Value.ToString();
            var m = Regex.Match(s, @"^Category(\d)$");
            if (m.Success) return "Raw · Grade column " + m.Groups[1].Value;
            return Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");
        }

        public static string Grade(Entry e)
        {
            var r = e.Data.Rarity.Rank();
            return r.HasValue ? "G" + r.Value : null;
        }

        public static IBrush GradeBrush(int? rank)
        {
            switch (rank)
            {
                case 1: return Look.Dim;
                case 2: return Look.Good;
                case 3: return Look.Info;
                case 4: return Look.Purple;
                case 5: return Look.Warn;
                default: return Look.Dim;
            }
        }

        /// <summary>Where to get a material: EDEngineer's origin notes plus matching places.</summary>
        public static string Where(Entry e)
        {
            var origins = e.Data.OriginDetails?.Where(o => !string.IsNullOrWhiteSpace(o)).ToList() ?? new List<string>();
            var places = LocationsData.All.Where(l => l.Materials.Any(m => string.Equals(m, e.Data.Name, StringComparison.OrdinalIgnoreCase))).Take(3).Select(l => $"{l.Name} ({l.System})").ToList();
            var parts = new List<string>();
            if (origins.Count > 0) parts.Add(string.Join(" · ", origins));
            if (places.Count > 0) parts.Add("Places: " + string.Join(", ", places));
            return parts.Count == 0 ? "No farming notes for this one." : string.Join("\n", parts);
        }
    }

    // ====================================================================== materials / data / odyssey

    public class MaterialsView : EngineeringPage
    {
        private readonly string title;
        private readonly Func<Entry, bool> filter;
        private readonly TextBox search = Input("Filter…", null, 200);
        private readonly CheckBox hideEmpty = new CheckBox { Content = "Hide empty", IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        private readonly WrapPanel cards = new WrapPanel();
        private readonly StackPanel tools;
        private double width;

        public override string Title => title;
        public override string Subtitle => subtitle;
        private string subtitle = "";
        private readonly bool odyssey;
        private readonly Segmented groupBy;

        private readonly bool all;

        public MaterialsView(string title, Func<Entry, bool> filter, bool odyssey = false, bool all = false)
        {
            this.title = title;
            this.filter = filter;
            this.odyssey = odyssey;
            this.all = all;
            groupBy = odyssey
                ? new Segmented(new[] { ("type", "By type"), ("category", "By category"), ("status", "By stock"), ("carrier", "On carrier"), ("az", "A–Z") }, "type", 12)
                : all
                    ? new Segmented(new[] { ("tg", "All by type & grade"), ("category", "By category"), ("grade", "By grade"), ("status", "By stock"), ("az", "A–Z") }, "tg", 12)
                    : new Segmented(new[] { ("category", "By category"), ("grade", "By grade"), ("status", "By stock"), ("az", "A–Z") }, "category", 12);
            groupBy.Changed += k => Refresh();
            tools = Hz(14, search, hideEmpty, groupBy);
            search.TextChanged += (s, e) => Refresh();
            hideEmpty.IsCheckedChanged += (s, e) => Refresh();
            var scroll = Scroll(cards);
            scroll.Padding = new Thickness(0, 0, 0, 0);
            cards.SizeChanged += (s, e) =>
            {
                if (Math.Abs(e.NewSize.Width - width) > 1)
                {
                    width = e.NewSize.Width;
                    Layout();
                }
            };
            Content = Toolbar(tools, scroll);
            Live(Refresh, f => Inventory.Instance.Changed += f);
        }

        public override void ShowSearch(string text) => search.Text = text;

        private void Layout()
        {
            if (width <= 0) return;
            var cols = Math.Max(1, (int)(width / 330));
            var w = Math.Floor((width - 18 * cols) / cols) - 0.5;
            foreach (var c in cards.Children) c.Width = c.Tag as string == "full" ? width - 1 : w;
        }

        private new void Refresh()
        {
            cards.Children.Clear();
            var inv = Inventory.Instance;
            if (!inv.Loaded)
            {
                cards.Children.Add(Empty(inv.Status, "⏳"));
                return;
            }

            var q = (search.Text ?? "").Trim();
            var shopping = inv.ShoppingNeeds().ToDictionary(n => n.Entry);
            var wide = this.all && groupBy.Selected == "tg";
            var suitMats = wide ? SuitWeaponGrades() : null;
            var all = inv.Entries().Where(e => wide ? e.Data.Kind == Kind.Material || e.Data.Kind == Kind.Data || e.Data.Kind == Kind.OdysseyIngredient && suitMats.ContainsKey(e.Data.Name) : filter(e)).ToList();
            var qWords = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            // every word must appear (in the name or the group), so "recipes" finds both Cocktail and Culinary Recipes;
            // a search also shows items you have none of, so nothing that matches is hidden
            var entries = all.Where(e => qWords.Length == 0 || qWords.All(w => e.Data.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || Nice(e.Data.Group).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                             .Where(e => q.Length > 0 || hideEmpty.IsChecked != true || e.Count > 0).ToList();
            var onCarrier = CarrierCounts();
            if (odyssey)
            {
                // the ship locker has one limit per type (1,000 goods, 1,000 assets, 1,000 data); consumables have none
                var parts = new[] { "Assets", "Goods", "Data" }.Select(t => $"{t} {all.Where(e => OdysseyType(e) == t).Sum(e => Math.Max(0, e.Count)):N0} / {LockerCap:N0}");
                var fc = onCarrier.Values.Sum();
                subtitle = string.Join("   ·   ", parts) + (fc > 0 ? $"   ·   {fc:N0} more with your carrier's bartender" : "");
            }
            else
            {
                var engineering = all.Where(e => e.Data.Kind != Kind.OdysseyIngredient).ToList();
                var cap = engineering.Sum(e => (double)e.Data.MaximumCapacity);
                subtitle = $"{engineering.Sum(e => Math.Max(0, e.Count)):N0} items across {engineering.Count(e => e.Count > 0)} types   ·   {(cap > 0 ? engineering.Sum(e => (double)Math.Max(0, e.Count)) / cap * 100 : 0):0}% of total capacity" + (wide ? "   ·   raw, manufactured, encoded and suit & weapon materials" : "");
            }

            NotifyHeader();

            string section = null;
            foreach (var g in Groups(entries, shopping, onCarrier))
            {
                if (g.Section != null && g.Section != section)
                {
                    section = g.Section;
                    var head = H(section, 19);
                    head.Margin = new Thickness(2, cards.Children.Count == 0 ? 0 : 8, 0, 12);
                    cards.Children.Add(new Border { Tag = "full", Child = head });
                }

                var list = g.Items;
                if (list.Count == 0) continue;
                var rows = new StackPanel { Spacing = 10 };
                var biggest = Math.Max(1, list.Max(e => e.Count));
                foreach (var e in list) rows.Children.Add(Row(e, shopping.TryGetValue(e, out var n) ? n : null, onCarrier.TryGetValue(e.Data.Name, out var c) ? c : 0, biggest));
                Control chip;
                if (odyssey && g.Cap > 0)
                {
                    var have = all.Where(e => OdysseyType(e) == g.Key).Sum(e => Math.Max(0, e.Count));
                    chip = Chip($"{have:N0} / {g.Cap:N0}  ·  {have * 100.0 / g.Cap:0}%", have >= g.Cap ? Look.WarnSoft : null, have >= g.Cap ? Look.Warn : null);
                }
                else if (!odyssey && g.Key != null)
                {
                    var gCap = list.Sum(e => (double)e.Data.MaximumCapacity);
                    var gHave = list.Sum(e => (double)Math.Min(Math.Max(0, e.Count), e.Data.MaximumCapacity));
                    chip = Chip(gCap > 0 ? $"{gHave / gCap * 100:0}% full" : $"{list.Count}");
                    ToolTip.SetTip(chip, "How full these slots are: the sum of what you hold against the sum of each material's cap");
                }
                else chip = Chip($"{list.Sum(e => Math.Max(0, e.Count)):N0}");

                var title = V(0, H(g.Title, 15), g.Note != null ? Kit.Dim(g.Note, 11) : null);
                var card = Card(V(14, Dock(chip, title), rows), 18);
                card.Margin = new Thickness(0, 0, 18, 18);
                cards.Children.Add(card);
            }

            if (cards.Children.Count == 0) cards.Children.Add(Empty(q.Length > 0 ? $"Nothing matches \"{q}\"." : "Nothing here yet.", "⌕"));
            // the card margin doubles as the gap; the last column's margin is absorbed by the width calculation
            Layout();
        }

        private const int LockerCap = 1000;

        private static string RarityText(Entry e)
        {
            var r = Regex.Replace(e.Data.Rarity.ToString(), "(?<=[a-z])([A-Z])", " $1").ToLowerInvariant();
            return r.Length == 0 ? "" : char.ToUpperInvariant(r[0]) + r.Substring(1);
        }

        private static Dictionary<string, int> suitGrades;

        /// <summary>Odyssey items used by suit and weapon blueprints, with the lowest upgrade grade that needs them (1 = modifications only).</summary>
        private static Dictionary<string, int> SuitWeaponGrades()
        {
            if (suitGrades != null) return suitGrades;
            var inv = Inventory.Instance;
            List<Blueprint> bps;
            lock (inv.Sync) bps = inv.Blueprints.ToList();
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in bps.Where(b => b.Type == "Suit" || b.Type == "Weapon"))
            foreach (var i in b.Ingredients)
            {
                var g = b.Grade ?? 1;
                var n = i.Entry.Data.Name;
                d[n] = d.TryGetValue(n, out var v) ? (v == 1 ? g : g == 1 ? v : Math.Min(v, g)) : g;
            }

            if (d.Count > 0) suitGrades = d;
            return d;
        }

        private class GroupDef
        {
            public string Key, Title, Note, Section;
            public int Cap;
            public List<Entry> Items;
        }

        /// <summary>Odyssey items the way the game's ship locker shows them.</summary>
        public static string OdysseyType(Entry e)
        {
            switch (e.Data.Group)
            {
                case EDEngineer.Models.Group.Item: return "Goods";
                case EDEngineer.Models.Group.Data: return "Data";
                case EDEngineer.Models.Group.Consumable: return "Consumables";
                default: return "Assets";   // chemicals, circuits, tech
            }
        }

        private static Dictionary<string, int> CarrierCounts()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var (_, item) in CarrierData.Instance.AllLocker()) d[item.Name] = (d.TryGetValue(item.Name, out var v) ? v : 0) + item.Count;
            }
            catch
            {
                // carrier data not ready
            }

            return d;
        }

        private static string Stock(Entry e, ShoppingNeed need)
        {
            if (need != null && need.Missing > 0) return "1|Needed for your shopping list";
            if (e.Count <= 0) return "5|None";
            var max = e.Data.MaximumCapacity;
            if (e.Data.Kind != Kind.OdysseyIngredient && max > 0)
            {
                var f = e.Count / (double)max;
                if (f >= 0.9) return "2|Full or nearly full (90%+)";
                if (f < 0.25) return "4|Low (under 25%)";
                return "3|Plenty";
            }

            return e.Count >= 20 ? "3|Plenty (20+)" : "4|Low (under 20)";
        }

        private IEnumerable<GroupDef> Groups(List<Entry> entries, Dictionary<Entry, ShoppingNeed> shopping, Dictionary<string, int> onCarrier)
        {
            IOrderedEnumerable<Entry> Sort(IEnumerable<Entry> x) => x.OrderBy(e => e.Data.Rarity.Rank() ?? 9).ThenBy(e => e.Data.Name);
            GroupDef Make(string key, string title, IEnumerable<Entry> items, string note = null, int cap = 0) => new GroupDef { Key = key, Title = title, Note = note, Cap = cap, Items = items.ToList() };
            switch (groupBy.Selected)
            {
                case "tg":
                    var suit = SuitWeaponGrades();
                    var sections = new (string title, Func<Entry, bool> pick, int max, Func<Entry, int> grade)[]
                    {
                        ("Raw materials", e => e.Data.Kind == Kind.Material && e.Data.Subkind == Subkind.Raw, 4, e => e.Data.Rarity.Rank() ?? 0),
                        ("Manufactured materials", e => e.Data.Kind == Kind.Material && e.Data.Subkind != Subkind.Raw, 5, e => e.Data.Rarity.Rank() ?? 0),
                        ("Encoded materials", e => e.Data.Kind == Kind.Data, 5, e => e.Data.Rarity.Rank() ?? 0),
                        ("Suit & weapon materials", e => e.Data.Kind == Kind.OdysseyIngredient, 5, e => suit.TryGetValue(e.Data.Name, out var gr) ? gr : 1),
                    };
                    foreach (var (sTitle, pick, max, gradeOf) in sections)
                    {
                        var inSection = entries.Where(pick).ToList();
                        for (var gr = 1; gr <= max; gr++)
                        {
                            var g = gr;
                            var items = inSection.Where(e => gradeOf(e) == g).OrderBy(e => e.Data.Name).ToList();
                            if (items.Count == 0) continue;
                            var odd = sTitle.StartsWith("Suit");
                            var note = !odd ? $"{RarityText(items[0])} · cap {items[0].Data.MaximumCapacity} each"
                                : g == 1 ? "used in modifications only" : $"first needed for grade {g} upgrades";
                            yield return new GroupDef { Key = odd ? null : "cat", Section = sTitle, Title = $"G{g}", Note = note, Items = items };
                        }
                    }

                    yield break;
                case "type":
                    foreach (var t in new[] { "Assets", "Goods", "Data", "Consumables" })
                    {
                        var items = entries.Where(e => OdysseyType(e) == t).OrderBy(e => e.Data.Group.HasValue ? (int)e.Data.Group.Value : 99).ThenBy(e => e.Data.Name).ToList();
                        if (items.Count == 0) continue;
                        var note = t == "Assets" ? "Chemicals, circuits and tech" : t == "Consumables" ? "Medkits, energy cells, grenades, E-breaches" : null;
                        yield return Make(t, t, items, note, t == "Consumables" ? 0 : LockerCap);
                    }

                    yield break;
                case "grade":
                    foreach (var g in entries.GroupBy(e => e.Data.Rarity.Rank() ?? 9).OrderBy(g => g.Key))
                        yield return Make(null, g.Key == 9 ? "Other" : $"Grade {g.Key} · {g.First().Data.Rarity}", Sort(g), $"cap {g.First().Data.MaximumCapacity} each");
                    yield break;
                case "status":
                    foreach (var g in entries.GroupBy(e => Stock(e, shopping.TryGetValue(e, out var n) ? n : null)).OrderBy(g => g.Key))
                        yield return Make(null, g.Key.Substring(2), Sort(g));
                    yield break;
                case "carrier":
                    var with = entries.Where(e => onCarrier.ContainsKey(e.Data.Name)).OrderByDescending(e => onCarrier[e.Data.Name]).ToList();
                    yield return Make(null, "With your carrier's bartender", with, with.Count == 0 ? "Nothing known: open the bartender on your carrier once" : null);
                    yield return Make(null, "Only with you", Sort(entries.Where(e => !onCarrier.ContainsKey(e.Data.Name) && e.Count > 0)));
                    yield break;
                case "az":
                    foreach (var g in entries.GroupBy(e => char.ToUpperInvariant(e.Data.Name.FirstOrDefault())).OrderBy(g => g.Key))
                        yield return Make(null, g.Key.ToString(), g.OrderBy(e => e.Data.Name));
                    yield break;
                default:
                    foreach (var g in entries.GroupBy(e => e.Data.Group).OrderBy(g => g.Key.HasValue ? (int)g.Key.Value : 999))
                        yield return Make("cat", Nice(g.Key), Sort(g));
                    yield break;
            }
        }

        private Control Row(Entry e, ShoppingNeed need, int onCarrier, int biggest)
        {
            var max = e.Data.Kind == Kind.OdysseyIngredient ? biggest : Math.Max(1, e.Data.MaximumCapacity);
            var rank = e.Data.Rarity.Rank();
            var name = T(e.Data.Name, 13, e.Count > 0 ? Look.Text : Look.Dim, FontWeight.Medium, false);
            var left = Hz(6, name);
            var grade = Grade(e);
            if (grade != null) left.Children.Add(Chip(grade, Look.Surface2, GradeBrush(rank), 10.5));
            if (need != null) left.Children.Add(need.Missing > 0 ? Warn($"need {need.Missing}") : Good("✓ list"));
            if (onCarrier > 0)
            {
                var fc = Chip($"+{onCarrier} on carrier", Look.InfoSoft, Look.Purple, 10.5);
                ToolTip.SetTip(fc, "Held by your carrier's bartender");
                left.Children.Add(fc);
            }
            var count = T(e.Data.MaximumCapacity > 0 && e.Data.Kind != Kind.OdysseyIngredient ? $"{e.Count} / {e.Data.MaximumCapacity}" : e.Count.ToString(), 12.5, e.Count >= max && e.Data.Kind != Kind.OdysseyIngredient ? Look.Warn : Look.Dim, FontWeight.Medium, false);
            var bar = new HatchBar { Value = e.Count / (double)max, Fill = need != null && need.Missing > 0 ? (IBrush)Look.Warn : Look.Accent, Height = 7, Margin = new Thickness(0, 6, 0, 0) };
            var row = V(0, Dock(count, left), bar);
            ToolTip.SetTip(row, $"{e.Data.Name}\n{EngineeringPage.Nice(e.Data.Group)}{(grade == null ? "" : "  ·  " + grade)}\n\n{Where(e)}");
            return row;
        }
    }

    // ====================================================================== blueprints

    public class BlueprintsView : EngineeringPage
    {
        private class Item
        {
            public Blueprint B;
            public string Header;
            public string HeaderNote;
        }

        private readonly TextBox search = Input("Search blueprints, engineers, materials…", null, 300);
        private readonly Segmented groupBy = new Segmented(new[] { ("none", "List"), ("kind", "Ship / suit"), ("module", "By module"), ("engineer", "By engineer"), ("unlocked", "Unlocked"), ("req", "Requirements"), ("craft", "Have / need"), ("grade", "By grade") }, "none", 12);
        private readonly CheckBox craftable = new CheckBox { Content = "Can craft now", VerticalAlignment = VerticalAlignment.Center };
        private readonly Segmented grade = new Segmented(new[] { ("all", "All"), ("1", "G1"), ("2", "G2"), ("3", "G3"), ("4", "G4"), ("5", "G5") }, "all", 12);
        private readonly ItemsControl list = new ItemsControl();
        private readonly StackPanel tools;
        private string subtitle = "";

        public override string Title => "Blueprints";
        public override string Subtitle => subtitle;
        public BlueprintsView()
        {
            tools = Hz(14, search, grade, craftable);
            search.TextChanged += (s, e) => Refresh();
            groupBy.Changed += k => Refresh();
            craftable.IsCheckedChanged += (s, e) => Refresh();
            grade.Changed += k => Refresh();
            list.ItemsPanel = new FuncTemplate<Panel>(() => new VirtualizingStackPanel());
            list.ItemTemplate = new FuncDataTemplate<Item>((item, ns) => item == null ? new Border() : item.Header != null ? GroupHeader(item) : Row(item.B));
            var scroll = Scroll(list);
            scroll.Padding = new Thickness(0, 0, 14, 0);
            var groupLabel = Kit.Dim("Group", 12);
            groupLabel.VerticalAlignment = VerticalAlignment.Center;
            var groupRow = Hz(10, groupLabel, groupBy);
            groupRow.Margin = new Thickness(0, 0, 0, 12);
            Content = Toolbar(tools, Toolbar(groupRow, scroll));
            Live(Refresh, f => Inventory.Instance.Changed += f);
        }

        public override void ShowSearch(string text) => search.Text = text;

        private new void Refresh()
        {
            var inv = Inventory.Instance;
            var q = (search.Text ?? "").Trim();
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<Blueprint> all;
            lock (inv.Sync) all = inv.Blueprints.ToList();
            var items = all.Where(b => words.All(w =>
                                    (b.Type + " " + b.BlueprintName).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    b.Engineers.Any(en => en.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                    b.Ingredients.Any(i => i.Entry.Data.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)))
                           .Where(b => grade.Selected == "all" || b.Grade?.ToString() == grade.Selected)
                           .Where(b => craftable.IsChecked != true || b.CanCraftCount > 0)
                           .OrderBy(b => b.Type).ThenBy(b => b.BlueprintName).ThenBy(b => b.Grade)
                           .ToList();
            lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
            list.ItemsSource = Grouped(items);
            subtitle = $"{items.Count:N0} of {all.Count:N0} blueprints   ·   {all.Count(b => b.CanCraftCount > 0):N0} craftable right now";
            NotifyHeader();
        }

        private Dictionary<string, EngineerStatus> status = new Dictionary<string, EngineerStatus>(StringComparer.OrdinalIgnoreCase);

        private static int Missing(Blueprint b) => b.Ingredients.Count(i => i.Entry.Count < i.Size);

        private static string Availability(Blueprint b)
        {
            var m = Missing(b);
            return m == 0 ? "1|Have all materials" : m == 1 ? "2|Need 1 material" : m == 2 ? "3|Need 2 materials" : "4|Need 3 or more materials";
        }

        private static string Kind(Blueprint b)
        {
            if (b.Type == "Suit") return "2|Suit modifications (on foot)";
            if (b.Type == "Weapon") return "3|Weapon modifications (on foot)";
            if (b.Engineers.Contains("@Synthesis")) return "4|Synthesis";
            if (b.Engineers.Contains("@Technology") || b.Engineers.Contains("@Bartender") || b.Type == "Unlock") return "5|Tech broker and other unlocks";
            return "1|Ship modules";
        }

        private List<string> Engineers(Blueprint b) => b.Engineers.Where(e => !e.StartsWith("@")).ToList();

        /// <summary>The best access you have to this blueprint's grade: 2 = can roll it, 1 = engineer unlocked but grade too low, 0 = no unlocked engineer, -1 = no engineer needed.</summary>
        private int Access(Blueprint b)
        {
            var engs = Engineers(b);
            if (engs.Count == 0) return -1;
            var best = 0;
            foreach (var e in engs)
            {
                var st = EngineersPage.StatusFor(e, status);
                if (st?.Unlocked != true) continue;
                var onFoot = EngineerInfo.Find(e)?.OnFoot == true;
                var rank = onFoot ? 5 : Math.Max(1, st.Rank);
                best = Math.Max(best, !b.Grade.HasValue || rank >= b.Grade ? 2 : 1);
            }

            return best;
        }

        private string Unlocked(Blueprint b)
        {
            var engs = Engineers(b);
            if (engs.Count == 0) return "4|No engineer needed (synthesis, tech brokers…)";
            var sts = engs.Select(e => EngineersPage.StatusFor(e, status)).ToList();
            if (sts.Any(x => x?.Unlocked == true)) return "1|Engineer unlocked";
            if (sts.Any(x => x != null)) return "2|Engineer known, not unlocked yet";
            return "3|Engineer not met yet";
        }

        private string Requirement(Blueprint b)
        {
            var mats = Missing(b) == 0;
            switch (Access(b))
            {
                case -1: return mats ? "1|Ready to craft now" : "6|Need materials";
                case 2: return mats ? "1|Ready to craft now" : "4|Engineer ready · need materials";
                case 1: return mats ? "2|Materials ready · need a higher engineer grade" : "5|Need materials and a higher engineer grade";
                default: return mats ? "3|Materials ready · need to unlock an engineer" : "7|Need materials and an engineer unlock";
            }
        }

        private List<Item> Grouped(List<Blueprint> items)
        {
            IEnumerable<(string Key, Blueprint B)> keyed;
            switch (groupBy.Selected)
            {
                case "module": keyed = items.Select(b => (b.Type ?? "Other", b)); break;
                case "engineer":
                    keyed = items.SelectMany(b =>
                    {
                        var engs = b.Engineers.Where(e => !e.StartsWith("@")).ToList();
                        return engs.Count == 0 ? new[] { ("Other (synthesis, tech brokers…)", b) } : engs.Select(e => (e, b));
                    });
                    break;
                case "craft": keyed = items.Select(b => (Availability(b), b)); break;
                case "kind": keyed = items.Select(b => (Kind(b), b)); break;
                case "unlocked": keyed = items.Select(b => (Unlocked(b), b)); break;
                case "req": keyed = items.Select(b => (Requirement(b), b)); break;
                case "grade": keyed = items.Select(b => (b.Grade.HasValue ? $"{b.Grade}|Grade {b.Grade}" : "9|Experimental and other", b)); break;
                default: return items.Select(b => new Item { B = b }).ToList();
            }

            var result = new List<Item>();
            foreach (var g in keyed.GroupBy(k => k.Key).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var title = g.Key.Contains("|") ? g.Key.Substring(g.Key.IndexOf('|') + 1) : g.Key;
                var list = g.Select(k => k.B).ToList();
                var craft = list.Count(b => b.CanCraftCount > 0);
                var note = $"{list.Count} blueprint{(list.Count == 1 ? "" : "s")}" + (groupBy.Selected != "craft" ? $"  ·  {craft} craftable now" : "");
                if (groupBy.Selected == "craft" || groupBy.Selected == "req")
                {
                    var short_ = list.SelectMany(b => b.Ingredients.Where(i => i.Entry.Count < i.Size)).GroupBy(i => i.Entry.Data.Name)
                                     .Select(x => (name: x.Key, n: x.Count())).OrderByDescending(x => x.n).Take(4).ToList();
                    if (short_.Count > 0) note += "  ·  most needed: " + string.Join(", ", short_.Select(x => x.name));
                }

                result.Add(new Item { Header = title, HeaderNote = note });
                result.AddRange(list.Select(b => new Item { B = b }));
            }

            return result;
        }

        private static Control GroupHeader(Item i)
        {
            var head = Hz(10, T(i.Header, 17, Look.Text, FontWeight.SemiBold, false), Kit.Dim(i.HeaderNote, 12));
            ((Control)head.Children[1]).VerticalAlignment = VerticalAlignment.Center;
            return new Border { Margin = new Thickness(4, 10, 0, 8), Child = head };
        }

        private Control Row(Blueprint b)
        {
            var inv = Inventory.Instance;
            var left = V(3,
                T(b.Type, 11.5, Look.Dim, FontWeight.Medium, false),
                Hz(8, T(b.BlueprintName, 15, Look.Text, FontWeight.SemiBold, false), b.Grade.HasValue ? Chip("G" + b.Grade, Look.Surface2, GradeBrush(b.Grade), 11) : null),
                T(string.Join(", ", b.Engineers.Where(e => !e.StartsWith("@"))), 11.5, Look.Faint, FontWeight.Normal, false));
            left.Width = 300;
            left.Background = Brushes.Transparent; // hoverable between the lines too

            var ingredients = new WrapPanel();
            foreach (var i in b.Ingredients)
            {
                var ok = i.Entry.Count >= i.Size;
                var chip = Chip($"{i.Size}× {i.Entry.Data.Name}  {i.Entry.Count}", ok ? Look.GoodSoft : Look.BadSoft, ok ? Look.Good : Look.Bad, 11.5);
                chip.Margin = new Thickness(0, 2, 6, 4);
                ToolTip.SetTip(chip, Where(i.Entry));
                ingredients.Children.Add(chip);
            }

            var progress = Math.Max(0, Math.Min(1, b.Progress / 100));
            var can = b.CanCraftCount;
            var status = V(6, T(can > 0 ? $"Can craft ×{can}" : $"{b.Progress:0}% ready", 12.5, can > 0 ? Look.Good : Look.Dim, FontWeight.SemiBold, false),
                new HatchBar { Value = can > 0 ? 1 : progress, Fill = can > 0 ? (IBrush)Look.Good : Look.Accent, Width = 130, Height = 7 });
            status.VerticalAlignment = VerticalAlignment.Center;

            var count = inv.ShoppingCount(b);
            var add = Btn(count > 0 ? $"Shopping list + ({count})" : "Shopping list +", () => inv.AddToShopping(b, 1), count > 0 ? BtnKind.Primary : BtnKind.Soft);
            add.VerticalAlignment = VerticalAlignment.Center;

            var effects = b.Effects.Count == 0 ? null : string.Join("\n", b.Effects.Select(e => $"{(e.IsGood ? "▲" : "▼")} {e.Property} {e.Effect}"));
            var grid = Cols("Auto,*,Auto,Auto", 18, left, ingredients, status, add);
            var card = new Border { Background = Look.Surface, CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 14), Margin = new Thickness(0, 0, 0, 10), Child = grid };

            // details open from the name only, below it, so they never cover the shopping list buttons
            BlueprintCard.Attach(left, () => BlueprintCard.Build(b), PlacementMode.BottomEdgeAlignedLeft);
            return card;
        }
    }

    // ====================================================================== shopping list

    public class ShoppingView : EngineeringPage
    {
        private readonly StackPanel left = new StackPanel { Spacing = 10 };
        private readonly StackPanel right = new StackPanel { Spacing = 14 };
        private readonly HashSet<string> expanded = new HashSet<string>();
        private string selected;
        private string subtitle = "";
        public override string Title => "Shopping list";
        public override string Subtitle => subtitle;
        public override Control Tools => Btn("Clear list", () => Inventory.Instance.ClearShopping(), BtnKind.Ghost);

        public ShoppingView()
        {
            var grid = Cols("*,*", 18, Card(V(14, CardHeader("Blueprints", "Click one to see what it needs · add more from the Blueprints tab"), left)), Card(right));
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Scroll(grid);
            Live(Refresh, f => Inventory.Instance.Changed += f);
        }

        public override void ShowSearch(string text) { }

        private new void Refresh()
        {
            left.Children.Clear();
            right.Children.Clear();
            var inv = Inventory.Instance;
            var items = inv.ShoppingBlueprints();
            var needs = inv.ShoppingNeeds();
            subtitle = items.Count == 0 ? "Empty" : $"{items.Sum(i => i.count)} crafts   ·   {needs.Count(n => n.Missing == 0)} of {needs.Count} materials ready";
            NotifyHeader();
            if (items.Count == 0)
            {
                selected = null;
                left.Children.Add(Empty("Your shopping list is empty. Use \"Shopping list +\" on any blueprint.", "☐"));
                right.Children.Add(CardHeader("What you still need", "Live from your inventory"));
                right.Children.Add(Empty("Nothing needed yet.", "✓"));
                return;
            }

            if (items.All(i => Inventory.Key(i.blueprint) != selected)) selected = null;
            foreach (var (b, count) in items) left.Children.Add(BlueprintRow(b, count));

            if (selected == null)
            {
                right.Children.Add(CardHeader("What you still need", "Whole list, live from your inventory · click a material for where to find it"));
                if (needs.All(n => n.Missing == 0)) right.Children.Add(Inset(T("✓ You have everything for the whole list.", 14, Look.Good, FontWeight.SemiBold), 14));
                foreach (var n in needs) right.Children.Add(MaterialRow(n, n.Need));
                return;
            }

            var (picked, crafts) = items.First(i => Inventory.Key(i.blueprint) == selected);
            var own = Inventory.Needs(new[] { (picked, crafts) });
            var all = Btn("Whole list", () => Select(null), BtnKind.Ghost);
            all.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(CardHeader("What you still need", $"{Name(picked)} ×{crafts} · click a material for where to find it", all));
            var missing = own.Where(n => n.Missing > 0).ToList();
            right.Children.Add(Inset(missing.Count == 0
                ? T("✓ You have everything for this blueprint.", 14, Look.Good, FontWeight.SemiBold)
                : T($"{missing.Count} of {own.Count} materials short", 14, Look.Warn, FontWeight.SemiBold), 14));
            var totals = needs.ToDictionary(n => n.Entry, n => n.Need);
            foreach (var n in own) right.Children.Add(MaterialRow(n, totals[n.Entry]));
        }

        private static string Name(Blueprint b) => b.BlueprintName + (b.Grade.HasValue ? "  G" + b.Grade : "");

        private void Select(string key)
        {
            selected = key;
            expanded.Clear();
            Safe(Refresh);
        }

        private Control BlueprintRow(Blueprint b, int count)
        {
            var inv = Inventory.Instance;
            var key = Inventory.Key(b);
            var on = key == selected;
            var title = V(1, T(Name(b), 14, Look.Text, FontWeight.SemiBold, false), Kit.Dim(b.Type, 11.5));
            var actions = Hz(6, b.CanCraftCount >= count ? Good("ready") : null, Chip("×" + count, Look.AccentSoft, Look.AccentText, 12),
                Btn("Add", () => inv.AddToShopping(b, 1), BtnKind.Soft), Btn("Remove", () => inv.AddToShopping(b, -1), BtnKind.Ghost));
            actions.VerticalAlignment = VerticalAlignment.Center;
            var row = new Tap
            {
                Child = Dock(actions, title), Normal = Look.Surface2, CornerRadius = new CornerRadius(14), Padding = new Thickness(12),
                BorderThickness = new Thickness(1.5), BorderBrush = on ? Look.Accent : Brushes.Transparent,
            };
            row.Click += () => Select(on ? null : key);
            row.Paint();
            return row;
        }

        /// <summary>One material: have / need, how many are short, and where to find it once clicked.</summary>
        private Control MaterialRow(ShoppingNeed n, int listNeed)
        {
            var name = n.Entry.Data.Name;
            var open = expanded.Contains(name);
            var enough = n.Missing == 0;
            var meter = Meter((open ? "▾  " : "▸  ") + name, n.Progress, (enough ? "" : $"{n.Missing} more   ·   ") + $"{n.Have} / {n.Need}", enough ? (IBrush)Look.Good : Look.Warn);
            var tap = new Tap { Child = meter, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 6), Margin = new Thickness(-8, -6) };
            tap.Click += () =>
            {
                if (!expanded.Remove(name)) expanded.Add(name);
                Safe(Refresh);
            };
            if (!open) return tap;

            var box = new StackPanel { Spacing = 3 };
            box.Children.Add(T($"You have {n.Have}, you need {n.Need}" + (enough ? "" : $": {n.Missing} more to find"), 12.5, enough ? Look.Good : Look.Warn, FontWeight.SemiBold));
            if (listNeed > n.Need) box.Children.Add(T($"The whole list needs {listNeed}, shared with your other blueprints", 11.5, Look.Dim));
            var plain = box.Children.Count;
            BlueprintCard.AddSources(box, n.Entry, enough);
            if (box.Children.Count == plain) box.Children.Add(T("No farming notes for this one.", 11.5, Look.Dim));
            return V(12, tap, Inset(box, 12));
        }
    }
}
