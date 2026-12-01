using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Models;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Suit and weapon planner, the on-foot twin of the ship outfitting page: pick a suit and its weapons, the grade you
    /// have and the grade you want, the modifications for each slot; it totals the materials and lists the engineers.
    /// Loadouts can be imported from the journals and saved.
    /// </summary>
    public class SuitPlannerPage : Page
    {
        private SuitData.Plan plan = Default();
        private SuitData.PlanItem selected;
        private int selectedSlot = -1;
        private string subtitle = "";
        private readonly TextBox name = Input("Loadout name", null, 220);
        private readonly ComboBox saved = new ComboBox { Width = 260, PlaceholderText = "Saved and in-game loadouts…" };
        private readonly ContentControl body = new ContentControl();
        private readonly TextBlock status = Kit.Dim("", 11.5);
        private List<SuitData.Plan> choices = new List<SuitData.Plan>();
        private bool loading;

        public override string Title => "Suits & weapons";
        public override string Subtitle => subtitle;

        private static SuitData.Plan Default() => new SuitData.Plan();

        public SuitPlannerPage()
        {
            selected = plan.Suit;
            name.Text = plan.Name;
            name.TextChanged += (s, e) =>
            {
                if (!loading) plan.Name = name.Text ?? "";
            };
            saved.SelectionChanged += (s, e) =>
            {
                if (loading || saved.SelectedIndex < 0 || saved.SelectedIndex >= choices.Count) return;
                Load(SuitData.Clone(choices[saved.SelectedIndex]));
            };
            var save = Btn("Save", () =>
            {
                if (string.IsNullOrWhiteSpace(plan.Name)) plan.Name = "Loadout";
                SuitData.Save(plan);
                status.Text = $"Saved \"{plan.Name}\"";
                FillSaved();
            }, BtnKind.Primary);
            var fresh = Btn("New", () => Load(Default()), BtnKind.Soft, "Start a new plan");
            var import = Btn("Import my loadouts", () =>
            {
                var list = SuitData.FromJournals(LiveJournal.Instance.Folder ?? NavRoute.DefaultJournalFolder);
                FillSaved(list);
                if (list.Count > 0)
                {
                    Load(SuitData.Clone(list[0]));
                    status.Text = $"{list.Count} loadout{(list.Count == 1 ? "" : "s")} from your journals: pick one in the list";
                }
                else status.Text = "No suit loadouts in your journals yet (they're written when you board or change loadout on foot).";
            }, BtnKind.Primary, "Read your suit loadouts from the journals");
            var delete = Btn("Delete", () =>
            {
                SuitData.Delete(plan.Name);
                status.Text = $"Deleted \"{plan.Name}\"";
                FillSaved();
            }, BtnKind.Soft);
            var bar = Hz(10, name, save, fresh, import, saved, delete);
            foreach (var c in bar.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;
            Content = Toolbar(V(6, bar, status), body);
            FillSaved();
            Live(Build, f => Inventory.Instance.Changed += f, f => EngineerData.Instance.Changed += f);
        }

        public void ImportFromJournals(string folder, string pick = null)
        {
            var list = SuitData.FromJournals(folder);
            FillSaved(list);
            var p = list.FirstOrDefault(x => x.Name == pick) ?? list.FirstOrDefault();
            if (p != null) Load(SuitData.Clone(p));
        }

        private void FillSaved(List<SuitData.Plan> journal = null)
        {
            loading = true;
            journal ??= choices.Where(c => c.Source == "journal").ToList();
            choices = SuitData.LoadAll().Concat(journal).ToList();
            saved.ItemsSource = choices.Select(c => c.Source == "journal" ? $"{c.Name}  (in game)" : c.Name).ToList();
            saved.SelectedIndex = -1;
            loading = false;
        }

        private void Load(SuitData.Plan p)
        {
            loading = true;
            plan = p;
            name.Text = p.Name;
            loading = false;
            selected = plan.Suit;
            selectedSlot = -1;
            Build();
        }

        // ------------------------------------------------------------------ blueprints

        private static List<Blueprint> All()
        {
            var inv = Inventory.Instance;
            if (!inv.Loaded) return new List<Blueprint>();
            lock (inv.Sync) return inv.Blueprints.Where(b => b.Type == "Suit" || b.Type == "Weapon").ToList();
        }

        private static string Simple(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant().Replace("pp", "p");

        private static Blueprint Upgrade(List<Blueprint> all, string gear, int grade) =>
            all.FirstOrDefault(b => b.Grade == grade && Simple(b.BlueprintName) == Simple(gear));

        private static List<Blueprint> ModsFor(List<Blueprint> all, SuitData.Gear gear) =>
            gear == null ? new List<Blueprint>() : all.Where(b => !b.Grade.HasValue && b.Type == (gear.Suit ? "Suit" : "Weapon") && (gear.Suit || SuitData.Fits(b.BlueprintName, gear))).ToList();

        private static Blueprint Mod(List<Blueprint> all, SuitData.Gear gear, string mod) =>
            ModsFor(all, gear).FirstOrDefault(b => string.Equals(SuitData.ModBase(b.BlueprintName), mod, StringComparison.OrdinalIgnoreCase));

        /// <summary>Every blueprint still to do for the plan: upgrades from now to target, modifications not yet applied.</summary>
        private List<(SuitData.PlanItem item, Blueprint bp, string label)> Steps(List<Blueprint> all)
        {
            var steps = new List<(SuitData.PlanItem, Blueprint, string)>();
            foreach (var item in plan.Items().Where(i => i?.Gear != null))
            {
                for (var g = item.Grade + 1; g <= item.Target; g++)
                {
                    var bp = Upgrade(all, item.Gear, g);
                    if (bp != null) steps.Add((item, bp, $"{item.Gear}: upgrade to G{g}"));
                }

                var gear = SuitData.Find(item.Gear);
                foreach (var m in item.Mods.Where(m => !item.Applied.Contains(m)))
                {
                    var bp = Mod(all, gear, m);
                    if (bp != null) steps.Add((item, bp, $"{item.Gear}: {m}"));
                }
            }

            return steps;
        }

        // ------------------------------------------------------------------ UI

        private void Build()
        {
            var all = All();
            foreach (var i in plan.Items().Where(i => i != null))
            {
                i.Target = Math.Max(i.Target, i.Grade);
                var slots = SuitData.ModSlots(i.Target);
                if (i.Mods.Count > slots) i.Mods = i.Mods.Take(slots).ToList();
                i.Applied = i.Applied.Where(i.Mods.Contains).ToList();
            }

            var steps = Steps(all);
            var need = Needs(steps);
            var missing = need.Where(n => n.have < n.need).ToList();
            var engineers = steps.Where(s => !s.bp.Grade.HasValue).SelectMany(s => s.bp.Engineers.Where(e => !e.StartsWith("@"))).Distinct().ToList();
            var upgrades = steps.Count(s => s.bp.Grade.HasValue);
            var mods = steps.Count - upgrades;
            subtitle = $"{plan.Suit.Gear} G{plan.Suit.Grade}" + (plan.Suit.Target > plan.Suit.Grade ? $" → G{plan.Suit.Target}" : "") + " · " +
                       string.Join(" · ", plan.Primaries.Concat(new[] { plan.Secondary }).Where(p => p?.Gear != null).Select(p => p.Gear));
            NotifyHeader();

            Border Tile(string label, string value, string note, IBrush brush) =>
                Card(V(3, Kit.Dim(label, 12), T(value, 24, brush, FontWeight.SemiBold, false), Kit.Dim(note, 11)), 16);
            var tiles = Cols("*,*,*,*", 14,
                Tile("Upgrades to do", upgrades.ToString(), "grade steps, from Pioneer Supplies", upgrades == 0 ? Look.Good : (IBrush)Look.AccentText),
                Tile("Modifications to apply", mods.ToString(), "by on-foot engineers", mods == 0 ? Look.Good : (IBrush)Look.AccentText),
                Tile("Materials missing", missing.Count == 0 ? "none" : missing.Sum(m => m.need - m.have).ToString(), missing.Count == 0 ? "you have everything" : $"across {missing.Count} items", missing.Count == 0 ? Look.Good : (IBrush)Look.Warn),
                Tile("Engineers to visit", engineers.Count == 0 ? "none" : engineers.Count.ToString(), "any one per modification", Look.Purple));
            tiles.Margin = new Thickness(0, 0, 0, 14);

            var left = Card(Library(all), 18);
            left.Width = 300;
            var center = new StackPanel { Spacing = 14 };
            center.Children.Add(ItemCard(plan.Suit, "Suit", SuitData.Suits));
            var suitGear = SuitData.Find(plan.Suit.Gear);
            var primaries = SuitData.PrimarySlots(suitGear);
            while (plan.Primaries.Count < primaries) plan.Primaries.Add(new SuitData.PlanItem { Gear = null });
            if (plan.Primaries.Count > primaries) plan.Primaries = plan.Primaries.Take(primaries).ToList();
            for (var i = 0; i < plan.Primaries.Count; i++)
                center.Children.Add(ItemCard(plan.Primaries[i], primaries > 1 ? $"Primary weapon {i + 1}" : "Primary weapon", SuitData.Weapons.Where(w => !w.Secondary).ToList()));
            plan.Secondary ??= new SuitData.PlanItem { Gear = null };
            center.Children.Add(ItemCard(plan.Secondary, "Secondary weapon", SuitData.Weapons.Where(w => w.Secondary).ToList()));
            var right = Card(Materials(steps, need), 18);
            right.Width = 380;

            var grid = new DockPanel();
            DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
            DockPanel.SetDock(right, Avalonia.Controls.Dock.Right);
            left.Margin = new Thickness(0, 0, 14, 0);
            right.Margin = new Thickness(14, 0, 0, 0);
            left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(left);
            grid.Children.Add(right);
            grid.Children.Add(center);
            body.Content = Scroll(V(0, tiles, grid, new Border { Height = 10 }));
        }

        private Control ItemCard(SuitData.PlanItem item, string role, List<SuitData.Gear> options)
        {
            var isSelected = item == selected;
            var gear = SuitData.Find(item.Gear);
            var pick = new ComboBox { MinWidth = 230 };
            var labels = new List<string>();
            if (!role.StartsWith("Suit")) labels.Add("— empty —");
            labels.AddRange(options.Select(o => o.Name));
            pick.ItemsSource = labels;
            pick.SelectedIndex = gear == null ? 0 : labels.IndexOf(gear.Name);
            pick.SelectionChanged += (s, e) =>
            {
                var l = pick.SelectedItem as string;
                var g = l == null || l.StartsWith("—") ? null : l;
                if (g == item.Gear) return;
                item.Gear = g;
                item.Mods.Clear();
                item.Applied.Clear();
                selected = item;
                selectedSlot = -1;
                Build();
            };

            ComboBox GradeBox(int value, int min, Action<int> set)
            {
                var b = new ComboBox { ItemsSource = Enumerable.Range(1, 5).Select(g => "G" + g).ToList(), SelectedIndex = value - 1, Width = 76 };
                b.SelectionChanged += (s, e) =>
                {
                    var v = b.SelectedIndex + 1;
                    if (v < 1) return;
                    set(Math.Max(v, min));
                    Build();
                };
                return b;
            }

            var now = GradeBox(item.Grade, 1, v =>
            {
                item.Grade = v;
                if (item.Target < v) item.Target = v;
            });
            var target = GradeBox(item.Target, item.Grade, v => item.Target = v);
            var grades = Hz(8, V(2, Kit.Dim("Have", 11), now), V(2, Kit.Dim("Target", 11), target));

            var head = Dock(grades, V(4, T(role.ToUpperInvariant(), 10.5, Look.Faint, FontWeight.SemiBold, false), pick, gear != null ? Kit.Dim(gear.Kind + (gear.Family != null ? " · " + gear.Family : ""), 11.5) : null));
            var p = V(12, head);
            if (gear != null)
            {
                var slots = SuitData.ModSlots(item.Target);
                var row = new WrapPanel();
                if (slots == 0) row.Children.Add(T("G1 has no modification slots: set a higher target grade to plan modifications.", 12, Look.Dim));
                for (var i = 0; i < slots; i++)
                {
                    var slot = i;
                    var mod = i < item.Mods.Count ? item.Mods[i] : null;
                    var applied = mod != null && item.Applied.Contains(mod);
                    var on = isSelected && selectedSlot == slot;
                    var text = V(1, T($"SLOT {i + 1}" + (i >= SuitData.ModSlots(item.Grade) ? $" · G{i + 2}" : ""), 9.5, Look.Faint, FontWeight.SemiBold, false),
                        T(mod ?? "Empty", 12.5, mod == null ? Look.Dim : Look.Text, FontWeight.Medium, false));
                    var right = mod == null ? null : Hz(2, MiniTap(applied ? "✓" : "planned", applied ? Look.Good : Look.AccentText, applied ? "Mark as still to apply" : "Mark as already applied to this item", () =>
                    {
                        if (applied) item.Applied.Remove(mod);
                        else item.Applied.Add(mod);
                        Build();
                    }), MiniTap("✕", Look.Dim, "Remove", () =>
                    {
                        item.Mods.Remove(mod);
                        item.Applied.Remove(mod);
                        Build();
                    }));
                    var tap = new Tap
                    {
                        Child = Dock(right ?? (Control)new Border(), text), Width = 250, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(12),
                        Normal = Look.Surface2, BorderBrush = on ? Look.Accent : Brushes.Transparent, BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 0, 8, 8)
                    };
                    tap.Background = Look.Surface2;
                    ToolTip.SetTip(tap, mod == null ? "Select, then pick a modification on the left" : "Select to replace it from the list on the left");
                    tap.Click += () =>
                    {
                        selected = item;
                        selectedSlot = slot;
                        Build();
                    };
                    row.Children.Add(tap);
                }

                p.Children.Add(row);
            }

            var card = Card(p, 18);
            card.BorderBrush = isSelected ? Look.Accent : Brushes.Transparent;
            card.BorderThickness = new Thickness(1.5);
            card.PointerPressed += (s, e) =>
            {
                if (selected == item) return;
                selected = item;
                selectedSlot = -1;
                Avalonia.Threading.Dispatcher.UIThread.Post(Build);
            };
            return card;
        }

        private static Control MiniTap(string text, IBrush brush, string tip, Action click)
        {
            var t = new Tap { Child = T(text, 11, brush, FontWeight.SemiBold, false), Padding = new Thickness(6, 2), CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(t, tip);
            t.Click += click;
            return t;
        }

        private Control Library(List<Blueprint> all)
        {
            var gear = SuitData.Find(selected?.Gear);
            var p = V(8, CardHeader("Modifications", gear == null ? "Pick an item first" : $"For the {gear.Name} · click to add to the selected slot"));
            if (gear == null) return p;
            Dictionary<string, EngineerStatus> status;
            lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
            var slots = SuitData.ModSlots(selected.Target);
            foreach (var bp in ModsFor(all, gear).OrderBy(b => b.BlueprintName))
            {
                var mod = SuitData.ModBase(bp.BlueprintName);
                var taken = selected.Mods.Contains(mod);
                var engs = bp.Engineers.Where(e => !e.StartsWith("@")).ToList();
                var unlocked = engs.Any(e => EngineersPage.StatusFor(e, status)?.Unlocked == true);
                var effects = string.Join(" · ", bp.Effects.Select(x => $"{(x.IsGood ? "▲" : "▼")} {x.Property} {x.Effect}"));
                var line = V(1, Hz(6, T(mod, 13, taken ? Look.Dim : Look.Text, FontWeight.SemiBold, false), taken ? Good("✓") : null),
                    T(string.Join(", ", engs), 11, unlocked ? Look.Good : Look.Faint, FontWeight.Normal),
                    bp.CanCraftCount > 0 ? T("materials in hand", 10.5, Look.Good, FontWeight.Medium, false) : T($"{bp.Progress:0}% of materials", 10.5, Look.Dim, FontWeight.Normal, false));
                var tap = new Tap { Child = line, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(10), IsEnabled = !taken && slots > 0 };
                ToolTip.SetTip(tap, (effects.Length > 0 ? effects + "\n\n" : "") + "Materials: " + string.Join(", ", bp.Ingredients.Select(i => $"{i.Size}× {i.Entry.Data.Name} ({i.Entry.Count})")) +
                                    "\nEngineers: " + string.Join(", ", engs) + (slots == 0 ? "\n\nSet a target grade of G2 or more to get modification slots." : ""));
                tap.Click += () =>
                {
                    if (selectedSlot >= 0 && selectedSlot < selected.Mods.Count)
                    {
                        selected.Applied.Remove(selected.Mods[selectedSlot]);
                        selected.Mods[selectedSlot] = mod;
                    }
                    else if (selected.Mods.Count < slots) selected.Mods.Add(mod);
                    else
                    {
                        selected.Applied.Remove(selected.Mods[slots - 1]);
                        selected.Mods[slots - 1] = mod;
                    }

                    selectedSlot = -1;
                    Build();
                };
                p.Children.Add(tap);
            }

            return p;
        }

        private static List<(string name, int need, int have)> Needs(List<(SuitData.PlanItem item, Blueprint bp, string label)> steps) =>
            steps.SelectMany(s => s.bp.Ingredients).GroupBy(i => i.Entry.Data.Name)
                 .Select(g => (g.Key, g.Sum(i => i.Size), Math.Max(0, g.First().Entry.Count)))
                 .OrderBy(x => x.Item3 >= x.Item2).ThenBy(x => x.Key).ToList();

        private Control Materials(List<(SuitData.PlanItem item, Blueprint bp, string label)> steps, List<(string name, int need, int have)> need)
        {
            var inv = Inventory.Instance;
            var p = V(8, CardHeader("Materials for this loadout", steps.Count == 0 ? "Nothing left to do" : "Upgrades from your grade to the target, plus modifications not yet applied"));
            if (steps.Count == 0)
            {
                p.Children.Add(T("Set a target grade above what you have, or plan modifications, to see what it takes.", 12.5, Look.Dim));
                return p;
            }

            p.Children.Add(Btn("Add everything to the shopping list", () =>
            {
                foreach (var s in steps) inv.AddToShopping(s.bp, 1);
            }, BtnKind.Primary, "Adds each upgrade and modification once"));
            foreach (var (n, req, have) in need)
            {
                var ok = have >= req;
                var row = Dock(T($"{have} / {req}", 12.5, ok ? Look.Good : Look.Bad, FontWeight.SemiBold, false), T(n, 12.5, Look.Text, FontWeight.Normal, false));
                var entry = inv.Entries().FirstOrDefault(e => e.Data.Name == n);
                if (entry != null) ToolTip.SetTip(row, EngineeringPage.Where(entry));
                p.Children.Add(row);
            }

            p.Children.Add(new Border { Height = 6 });
            p.Children.Add(H("Steps", 14));
            Dictionary<string, EngineerStatus> status;
            lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
            foreach (var s in steps)
            {
                var engs = s.bp.Engineers.Where(e => !e.StartsWith("@")).ToList();
                var where = engs.Count == 0 ? T("Pioneer Supplies, at a station", 11, Look.Dim, FontWeight.Normal) : (Control)EngineerLinks(engs, status);
                var can = s.bp.CanCraftCount > 0;
                var box = Inset(V(2, Dock(can ? Good("ready") : Warn($"{s.bp.Progress:0}%"), T(s.label, 12.5, Look.Text, FontWeight.Medium)), where), 9);
                BlueprintCard.Attach(box, () => BlueprintCard.Build(s.bp));
                p.Children.Add(box);
            }

            return p;
        }

        private static Control EngineerLinks(List<string> engineers, Dictionary<string, EngineerStatus> status)
        {
            var w = new WrapPanel();
            foreach (var e in engineers)
            {
                var st = EngineersPage.StatusFor(e, status);
                var t = new Tap { Child = T(e + (st?.Unlocked == true ? " ✓" : ""), 11, st?.Unlocked == true ? Look.Good : Look.AccentText, FontWeight.SemiBold, false), Padding = new Thickness(4, 1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 6, 0) };
                ToolTip.SetTip(t, $"Open {e}" + (st?.Unlocked == true ? " (unlocked)" : ""));
                var name = e;
                t.Click += () => EngineerWindow.Open(name);
                w.Children.Add(t);
            }

            return w;
        }
    }
}
