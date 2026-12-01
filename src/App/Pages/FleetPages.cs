using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Models.Loadout;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    internal static class FleetText
    {
        /// <summary>"$int_shieldgenerator_size5_class3_name;" → "int_shieldgenerator_size5_class3".</summary>
        public static string Symbol(string item)
        {
            var s = (item ?? "").Trim().TrimStart('$').TrimEnd(';').ToLowerInvariant();
            return s.EndsWith("_name") ? s.Substring(0, s.Length - 5) : s;
        }

        private static Dictionary<string, ModuleDef> bySymbol;

        public static ModuleDef Module(string item)
        {
            if (bySymbol == null)
                bySymbol = OutfittingData.Instance.Modules.Where(m => m.Symbol != null).GroupBy(m => m.Symbol.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.OrderBy(m => m.PreEngineered).First());
            return bySymbol.TryGetValue(Symbol(item), out var m) ? m : null;
        }

        /// <summary>Slot size for a module: internal/standard "size5" → 5, hardpoints small..huge → 1..4, utilities 0.</summary>
        public static int Size(string item, ModuleDef def)
        {
            if (def != null && def.Category != "utility") return def.Class;
            var s = Symbol(item);
            var m = Regex.Match(s, @"size(\d+)");
            if (m.Success) return int.Parse(m.Groups[1].Value);
            if (s.EndsWith("_small")) return 1;
            if (s.EndsWith("_medium")) return 2;
            if (s.EndsWith("_large")) return 3;
            if (s.EndsWith("_huge")) return 4;
            return 0;
        }

        public static string SizeText(int size, ModuleDef def, string item)
        {
            var s = Symbol(item);
            if (def?.Category == "utility" || s.StartsWith("hpt_") && size == 0) return "Utility";
            if (def?.Category == "hardpoint" || s.StartsWith("hpt_")) return new[] { "", "Small", "Medium", "Large", "Huge" }[Math.Max(0, Math.Min(4, size))] + " hardpoint";
            return size > 0 ? $"Size {size}" : "—";
        }

        public static string Category(ModuleDef def, string item)
        {
            if (def != null) return def.Category == "hardpoint" ? "Hardpoint" : def.Category == "utility" ? "Utility" : def.Category == "standard" ? "Core internal" : def.Category == "armour" ? "Armour" : "Optional internal";
            var s = Symbol(item);
            return s.StartsWith("hpt_") ? "Hardpoint" : s.StartsWith("int_") ? "Internal" : "Other";
        }

        /// <summary>"ShieldGenerator_Reinforced" → "Shield Generator · Reinforced".</summary>
        public static string Blueprint(string b)
        {
            if (string.IsNullOrEmpty(b)) return null;
            var parts = b.Split('_').Select(p => Regex.Replace(p, "(?<=[a-z])([A-Z])", " $1"));
            return string.Join(" · ", parts);
        }
    }

    // ====================================================================== stored modules

    /// <summary>Everything in module storage (StoredModules journal event): where, slot size, type, engineering and stats.</summary>
    public class StoredModulesPage : Page, ISearchTarget
    {
        private readonly TextBox filter = Input("Filter modules, systems, blueprints…", null, 300);
        private readonly Segmented group = new Segmented(new[] { ("system", "By location"), ("type", "By type"), ("slot", "By slot size"), ("eng", "By engineering"), ("none", "List") }, "system", 12);
        private readonly CheckBox engineeredOnly = new CheckBox { Content = "Engineered only", VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel list = new StackPanel { Spacing = 8 };
        private string subtitle = "";
        public override string Title => "Stored modules";
        public override string Subtitle => subtitle;

        public StoredModulesPage()
        {
            filter.TextChanged += (s, e) => Refresh();
            group.Changed += k => Refresh();
            engineeredOnly.IsCheckedChanged += (s, e) => Refresh();
            Content = Toolbar(Hz(14, filter, group, engineeredOnly), Scroll(list));
            Live(Refresh, f => FleetData.Instance.Changed += f);
        }

        public void ShowSearch(string text) => filter.Text = text;

        private new void Refresh()
        {
            var (mods, when) = FleetData.Instance.Stored();
            var q = (filter.Text ?? "").Trim();
            var rows = mods.Select(m => (m, def: FleetText.Module(m.Item))).Where(x =>
                    (engineeredOnly.IsChecked != true || x.m.Blueprint != null) &&
                    (q.Length == 0 || q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => (x.m.Name + " " + x.m.System + " " + x.m.Blueprint + " " + x.m.Experimental + " " + x.def?.DisplayName).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)))
                .ToList();
            subtitle = mods.Count == 0 ? "Open Outfitting → Stored modules at any station in game once: the journal then lists them" : $"{mods.Count} stored · {mods.Count(m => m.Blueprint != null)} engineered · list from {when.ToLocalTime():d MMM HH:mm}";
            NotifyHeader();
            list.Children.Clear();
            if (rows.Count == 0)
            {
                list.Children.Add(Card(Empty(mods.Count == 0 ? "No stored modules in your journals yet. In game, open Outfitting → Stored modules at any station and they'll show here." : "Nothing matches.", "▦")));
                return;
            }

            IEnumerable<IGrouping<string, (FleetData.StoredModule m, ModuleDef def)>> groups;
            switch (group.Selected)
            {
                case "type": groups = rows.GroupBy(x => FleetText.Category(x.def, x.m.Item) + " · " + (x.def?.GroupDef?.Name ?? "Other")).OrderBy(g => g.Key); break;
                case "slot": groups = rows.GroupBy(x => FleetText.SizeText(FleetText.Size(x.m.Item, x.def), x.def, x.m.Item)).OrderBy(g => g.Key); break;
                case "eng": groups = rows.GroupBy(x => x.m.Blueprint == null ? "Not engineered" : $"Grade {x.m.Level}").OrderByDescending(g => g.Key); break;
                case "none": groups = rows.GroupBy(x => "All").ToList(); break;
                default: groups = rows.GroupBy(x => x.m.System ?? "Unknown").OrderByDescending(g => g.Count()); break;
            }

            foreach (var g in groups)
            {
                var first = g.First();
                var head = Hz(10, T(g.Key, 17, Look.Text, FontWeight.SemiBold, false), Kit.Dim($"{g.Count()} module{(g.Count() == 1 ? "" : "s")}", 12));
                if (group.Selected == "system" && first.m.System != null && first.m.System != "in transit")
                    head.Children.Add(BlueprintCard.SystemLink(first.m.System, first.m.TransferCost > 0 ? $"transfer {first.m.TransferCost:N0} cr · {Duration(first.m.TransferTime)}" : "here"));
                foreach (var c in head.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;
                list.Children.Add(new Border { Margin = new Thickness(4, 10, 0, 2), Child = head });
                foreach (var (m, def) in g.OrderBy(x => x.def?.GroupDef?.Name).ThenByDescending(x => x.def?.Class)) list.Children.Add(Row(m, def));
            }
        }

        private static string Duration(int seconds) => seconds <= 0 ? "instant" : seconds < 3600 ? $"{seconds / 60} min" : $"{seconds / 3600} h {seconds % 3600 / 60} min";

        private static Control Row(FleetData.StoredModule m, ModuleDef def)
        {
            var size = FleetText.Size(m.Item, def);
            var title = def?.DisplayName ?? m.Name;
            var left = V(2, Kit.Dim(FleetText.Category(def, m.Item) + " · " + FleetText.SizeText(size, def, m.Item), 11),
                Hz(8, T(title, 14.5, Look.Text, FontWeight.SemiBold, false), def != null ? Chip($"{def.Class}{def.Rating}", Look.Surface2, Look.AccentText, 11) : null,
                    m.BuyPrice > 0 ? Chip(ShortCr(m.BuyPrice), Look.WarnSoft, Look.Warn, 11) : def != null ? Chip(OutfittingPage.Price(def), Look.WarnSoft, Look.Warn, 11) : null, m.Hot ? Bad("hot") : null),
                m.System == "in transit" ? Warn("in transit") : m.System != null ? BlueprintCard.SystemLink(m.System, m.TransferCost > 0 ? $"transfer {m.TransferCost:N0} cr · {Duration(m.TransferTime)}" : null) : null);
            left.Width = 380;

            var eng = V(3);
            if (m.Blueprint != null)
            {
                eng.Children.Add(Hz(6, Chip($"G{m.Level}", Look.Surface2, EngineeringPage.GradeBrush(m.Level), 11), T(FleetText.Blueprint(m.Blueprint), 12.5, Look.AccentText, FontWeight.SemiBold, false)));
                eng.Children.Add(new HatchBar { Value = m.Quality, Fill = Look.Accent, Height = 5, Width = 160, HorizontalAlignment = HorizontalAlignment.Left });
                eng.Children.Add(Kit.Dim($"{m.Quality * 100:0}% into grade {m.Level}" + (m.Engineer != null ? $" · by {m.Engineer}" : ""), 10.5));
                if (m.Experimental != null) eng.Children.Add(AccentChip("★ " + m.Experimental));
                else eng.Children.Add(Kit.Dim("experimental: not known (store it from your ship with ED Toolbox running to record it)", 10.5));
            }
            else eng.Children.Add(Kit.Dim("Not engineered", 12));
            eng.Width = 330;

            var stats = new WrapPanel();
            void Stat(string k, string v, IBrush b = null)
            {
                var c = V(0, Kit.Dim(k, 10), T(v, 12, b ?? Look.Text, FontWeight.Medium, false));
                c.Margin = new Thickness(0, 0, 14, 6);
                stats.Children.Add(c);
            }

            if (m.Modifiers.Count > 0)
                foreach (var mod in m.Modifiers.Take(8))
                {
                    var good = mod.Change.HasValue && (mod.LessIsGood ? mod.Change < 0 : mod.Change > 0);
                    Stat(mod.Label, $"{mod.Value:0.##}" + (mod.Change.HasValue ? $" ({(mod.Change > 0 ? "+" : "")}{mod.Change:0}%)" : ""), mod.Change.HasValue ? (good ? Look.Good : Look.Bad) : null);
                }
            else if (def != null)
                foreach (var kv in def.Props.Where(p => !OutfittingPage.Hidden.Contains(p.Key)).OrderBy(p => OutfittingPage.Order(p.Key)).Take(7))
                    Stat(OutfittingPage.Name(kv.Key), OutfittingPage.Format(kv.Key, kv.Value));
            if (m.BuyPrice > 0) Stat("Value", $"{m.BuyPrice:N0} cr");

            var grid = new DockPanel();
            DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
            DockPanel.SetDock(eng, Avalonia.Controls.Dock.Left);
            left.Margin = new Thickness(0, 0, 16, 0);
            eng.Margin = new Thickness(0, 0, 16, 0);
            grid.Children.Add(left);
            grid.Children.Add(eng);
            grid.Children.Add(stats);
            return new Border { Background = Look.Surface, CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 12), Child = grid };
        }
    }

    // ====================================================================== hangar

    /// <summary>All your ships: where each is docked, its value and transfer cost, and its last known build.</summary>
    public class HangarPage : Page
    {
        private readonly WrapPanel ships = new WrapPanel();
        private string subtitle = "";
        private double width;
        public override string Title => "Hangar";
        public override string Subtitle => subtitle;

        public HangarPage()
        {
            ships.SizeChanged += (s, e) =>
            {
                if (Math.Abs(e.NewSize.Width - width) < 1) return;
                width = e.NewSize.Width;
                Fit();
            };
            Content = Scroll(ships);
            Live(Refresh, f => FleetData.Instance.Changed += f, f => CommanderTracker.Instance.Changed += f);
        }

        private void Fit()
        {
            if (width <= 0) return;
            var cols = Math.Max(1, (int)(width / 420));
            var w = Math.Floor((width - 16 * cols) / cols) - 0.5;
            foreach (var c in ships.Children) c.Width = w;
        }

        private new void Refresh()
        {
            var all = FleetData.Instance.Ships();
            subtitle = all.Count == 0 ? "Open the shipyard at any station in game once: the journal then lists your ships" : $"{all.Count} ships · {all.Sum(s => s.Value):N0} cr in hulls and modules";
            NotifyHeader();
            ships.Children.Clear();
            if (all.Count == 0)
            {
                ships.Children.Add(Card(Empty("No ships in your journals yet. In game, open the shipyard at any station once and your fleet shows up here.", "⛴")));
                return;
            }

            foreach (var s in all) ships.Children.Add(Tile(s));
            Fit();
        }

        private static Control Tile(FleetData.ShipEntry s)
        {
            var data = OutfittingData.Instance;
            var type = ShipType(s);
            var p = V(8);
            var badge = s.Current ? Good("flying now") : s.InTransit ? Warn("in transit") : s.Hot ? Bad("hot") : null;
            p.Children.Add(Dock(badge ?? (Control)new Border(), V(0, T(s.DisplayName, 17, Look.Text, FontWeight.SemiBold, false), Kit.Dim(type + (string.IsNullOrEmpty(s.Ident) ? "" : " · " + s.Ident.ToUpperInvariant()), 12))));
            if (s.Current) p.Children.Add(T("With you" + (CommanderTracker.Instance.System is string sys ? " · " + sys : ""), 12, Look.Good));
            else if (s.System != null) p.Children.Add(BlueprintCard.SystemLink(s.System, s.Station));
            else p.Children.Add(Kit.Dim("location unknown: open the shipyard in game", 11.5));
            if (!s.Current && s.TransferPrice > 0) p.Children.Add(Kit.Dim($"Transfer here: {s.TransferPrice:N0} cr · {s.TransferTime / 60} min", 11));

            var build = Build(s, out _);
            if (build != null)
            {
                var st = ShipStats.Compute(build);
                var w = new WrapPanel();
                void Stat(string k, string v)
                {
                    var c = V(0, Kit.Dim(k, 10), T(v, 13, Look.AccentText, FontWeight.SemiBold, false));
                    c.Margin = new Thickness(0, 0, 16, 4);
                    w.Children.Add(c);
                }

                Stat("Jump", $"{st.JumpLaden:0.0} ly");
                Stat("Cargo", $"{st.CargoCapacity:0} t");
                Stat("Shields", $"{st.ShieldStrength:0} MJ");
                Stat("Armour", $"{st.Armour:0}");
                if (st.WeaponsDps > 0) Stat("DPS", $"{st.WeaponsDps:0}");
                Stat("Speed", $"{st.Speed:0}/{st.Boost:0}");
                p.Children.Add(Inset(w, 10));
                var eng = FleetData.ToLoadout(s)?.Modules.Count(m => m.Grade > 0) ?? 0;
                p.Children.Add(Kit.Dim($"{eng} engineered module{(eng == 1 ? "" : "s")} · build as of {s.LoadoutTime.ToLocalTime():d MMM}", 11));
            }
            else p.Children.Add(Kit.Dim("Build not known yet: fly it once with ED Toolbox running.", 11.5));
            if (s.Value > 0) p.Children.Add(Kit.Dim($"Value {s.Value:N0} cr", 11));

            var card = Card(p, 18);
            card.Margin = new Thickness(0, 0, 16, 16);
            card.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            ToolTip.SetTip(card, "Click for the full build and stats");
            card.PointerReleased += (o, e) =>
            {
                for (var v = e.Source as Visual; v != null && v != card; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v))
                    if (v is Tap) return;
                ShipWindow.Open(s);
            };
            return card;
        }

        public static string ShipType(FleetData.ShipEntry s)
        {
            if (!string.IsNullOrEmpty(s.TypeLocalised)) return s.TypeLocalised;
            return LoadoutImport.ShipName(OutfittingData.Instance, s.Type) ?? s.Type;
        }

        public static Build Build(FleetData.ShipEntry s, out List<string> notes)
        {
            notes = new List<string>();
            var l = FleetData.ToLoadout(s);
            if (l == null) return null;
            try
            {
                return LoadoutImport.Import(OutfittingData.Instance, l, notes);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>One ship's build: stats like the outfitting page, every module with its engineering, cargo if it's the ship you fly.</summary>
    public class ShipWindow : Window
    {
        public static ShipWindow Open(FleetData.ShipEntry s)
        {
            var w = new ShipWindow(s);
            w.Show();
            return w;
        }

        private ShipWindow(FleetData.ShipEntry s)
        {
            Title = "ED Toolbox · " + s.DisplayName;
            Width = 1100;
            Height = 820;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);
            var build = HangarPage.Build(s, out var notes);
            var loadout = FleetData.ToLoadout(s);
            var title = Title(s.DisplayName);
            title.FontSize = 30;
            var where = s.Current ? (Control)T("Flying now" + (CommanderTracker.Instance.System is string sys ? " · " + sys : ""), 12.5, Look.Good) :
                s.System != null ? BlueprintCard.SystemLink(s.System, s.Station) : Kit.Dim("location unknown", 12);
            var open = Btn("Open in Outfitting", () =>
            {
                if (build == null) return;
                (Shell.Instance?.Go("outfitting", "ships") as OutfittingPage)?.ShowBuild(HangarPage.Build(s, out _));
                Shell.Instance?.Activate();
            }, BtnKind.Primary, "Edit this build in the outfitting planner");
            open.VerticalAlignment = VerticalAlignment.Top;
            var head = Dock(open, V(4, title, Kit.Dim(HangarPage.ShipType(s) + (string.IsNullOrEmpty(s.Ident) ? "" : " · " + s.Ident.ToUpperInvariant()) + (s.Value > 0 ? $" · {s.Value:N0} cr" : ""), 12.5), where));
            head.Margin = new Thickness(0, 0, 0, 16);

            var content = new StackPanel { Spacing = 14 };
            if (build == null) content.Children.Add(Card(Empty("This ship's build isn't in your journals yet: fly it once with ED Toolbox running.", "⛴")));
            else
            {
                var st = ShipStats.Compute(build);
                content.Children.Add(Tiles(st, s));
                if (s.Current) content.Children.Add(Card(Cargo(), 18));
                content.Children.Add(Card(Modules(loadout), 18));
                if (notes.Count > 0) content.Children.Add(Kit.Dim("Notes: " + string.Join(" ", notes.Take(5)), 11));
            }

            var root = new DockPanel { Margin = new Thickness(26, 18, 26, 20) };
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            root.Children.Add(head);
            root.Children.Add(Scroll(content));
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
        }

        private static Control Tiles(ShipStats st, FleetData.ShipEntry s)
        {
            Border Tile(string label, string value, string note, IBrush brush = null) => Card(V(2, Kit.Dim(label, 11.5), T(value, 22, brush ?? Look.AccentText, FontWeight.SemiBold, false), Kit.Dim(note, 10.5)), 14);
            var w = new WrapPanel();
            foreach (var t in new[]
            {
                Tile("Jump range", $"{st.JumpLaden:0.0} ly", $"unladen {st.JumpUnladen:0.0} · max {st.JumpMax:0.0}"),
                Tile("Cargo", $"{st.CargoCapacity:0} t", st.Passengers > 0 ? $"{st.Passengers:0} passengers" : "capacity"),
                Tile("Mass", $"{st.UnladenMass:0} t", $"laden {st.LadenMass:0} t"),
                Tile("Power", st.PowerGenerated > 0 ? $"{st.PowerDeployed / st.PowerGenerated * 100:0}%" : "—", $"{st.PowerDeployed:0.0} / {st.PowerGenerated:0.0} MW", st.PowerDeployed > st.PowerGenerated ? Look.Bad : null),
                Tile("Shields", $"{st.ShieldStrength:0} MJ", st.ShieldBoost > 0 ? $"boost +{st.ShieldBoost * 100:0}%" : "no boosters", Look.Info),
                Tile("Armour", $"{st.Armour:0}", $"module protection {st.ModuleProtection:0}", Look.Purple),
                Tile("Weapons", $"{st.WeaponsDps:0} DPS", "sustained, all hardpoints", Look.Bad),
                Tile("Speed", $"{st.Speed:0} m/s", $"boost {st.Boost:0} m/s"),
                Tile("Heat", $"{st.IdleHeat:0.00}", "idle heat (lower is cooler)"),
                Tile("Fuel", $"{st.FuelCapacity:0} t", $"max {st.MaxFuelPerJump:0.0} t per jump"),
                Tile("Value", $"{(st.Cost > 0 ? st.Cost : s.Value):N0}", "credits", Look.Warn)
            })
            {
                t.Width = 190;
                t.Margin = new Thickness(0, 0, 12, 12);
                w.Children.Add(t);
            }

            foreach (var x in st.Warnings) w.Children.Add(new Border { Child = Warn(x), Margin = new Thickness(0, 0, 8, 8) });
            return w;
        }

        private static Control Cargo()
        {
            Dictionary<string, int> cargo;
            lock (LiveJournal.Instance.Sync) cargo = LiveJournal.Instance.Cargo.ToDictionary(k => k.Key, v => v.Value);
            var p = V(6, CardHeader("Cargo now", cargo.Count == 0 ? "empty" : $"{cargo.Values.Sum():N0} t"));
            foreach (var kv in cargo.OrderByDescending(k => k.Value)) p.Children.Add(Dock(T($"{kv.Value:N0} t", 12.5, Look.AccentText, FontWeight.SemiBold, false), T(LiveJournal.CommodityName(kv.Key), 12.5, Look.Text, FontWeight.Normal, false)));
            return p;
        }

        private static Control Modules(ShipLoadout loadout)
        {
            var p = V(6, CardHeader("Modules", "From the ship's last loadout in your journals"));
            if (loadout == null) return p;
            foreach (var g in loadout.Modules.GroupBy(m => m.Category).OrderBy(g => g.Key))
            {
                p.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 2), Child = T(g.Key.ToString(), 13, Look.AccentText, FontWeight.SemiBold, false) });
                foreach (var m in g)
                {
                    var def = FleetText.Module(m.TechnicalType);
                    var name = def?.DisplayName ?? m.Type;
                    if (string.IsNullOrEmpty(name) || m.TechnicalType != null && (m.TechnicalType.Contains("paintjob") || m.TechnicalType.Contains("decal") || m.TechnicalType.Contains("nameplate") || m.TechnicalType.Contains("voicepack") || m.TechnicalType.Contains("bobble") || m.TechnicalType.Contains("weaponcustomisation") || m.TechnicalType.Contains("enginecustomisation") || m.TechnicalType.Contains("shipkit") || m.TechnicalType.Contains("string_lights"))) continue;
                    var left = V(0, T(name, 13, Look.Text, FontWeight.SemiBold, false), Kit.Dim(m.Slot ?? m.TechnicalSlot, 10.5));
                    var right = V(2);
                    if (m.Grade > 0)
                    {
                        right.Children.Add(Hz(6, Chip($"G{m.Grade}", Look.Surface2, EngineeringPage.GradeBrush(m.Grade), 11), T(m.BlueprintName ?? "", 12, Look.AccentText, FontWeight.SemiBold, false),
                            m.Engineer != null ? Kit.Dim("· " + m.Engineer, 11) : null));
                        if (!string.IsNullOrEmpty(m.ExperimentalEffect)) right.Children.Add(AccentChip("★ " + m.ExperimentalEffect));
                        var mods = new WrapPanel();
                        foreach (var mod in m.Modifiers.Take(8))
                        {
                            var good = mod.Change.HasValue && (mod.LessIsGood ? mod.Change < 0 : mod.Change > 0);
                            var c = T($"{mod.Label} {(mod.Change > 0 ? "+" : "")}{mod.Change:0}%", 11, mod.Change.HasValue ? (good ? Look.Good : Look.Bad) : Look.Dim, FontWeight.Normal, false);
                            c.Margin = new Thickness(0, 0, 10, 2);
                            mods.Children.Add(c);
                        }

                        right.Children.Add(mods);
                    }
                    else right.Children.Add(Kit.Dim("not engineered", 11));

                    p.Children.Add(Inset(Cols("300,*", 14, left, right), 9));
                }
            }

            return p;
        }
    }
}
