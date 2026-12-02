using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Outfitting and engineering planner: pick a ship (or import the one you fly), drag modules onto slots, plan
    /// blueprints / grades / rolls / experimentals, see jump range, power, shields and the materials it needs.
    /// </summary>
    public class OutfittingPage : Page
    {
        private const string DragFormat = "edtoolbox-module";
        private readonly OutfittingData data = OutfittingData.Instance;
        private Build build;
        private SlotDef selectedSlot;
        private bool refreshing, keepDetails;
        private readonly ComboBox shipBox = new ComboBox { MinWidth = 220, VerticalAlignment = VerticalAlignment.Center };
        private readonly ComboBox savedBox = new ComboBox { MinWidth = 240, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBox nameBox = Input("Build name", null, 200);
        private readonly ComboBox categoryBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly ComboBox groupBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly TextBox searchBox = Input("Search modules");
        private readonly CheckBox onlyFitting = new CheckBox { Content = "Only for the selected slot", IsChecked = true };
        private readonly ListBox catalog = new ListBox { Background = Brushes.Transparent };
        private readonly WrapPanel shop = new WrapPanel();
        private readonly ContentControl shopNav = new ContentControl();
        private string shopGroup;
        private ShipStats lastStats;
        private string lastStatsShip;
        private readonly StackPanel board = new StackPanel { Spacing = 10 };
        private readonly Path hull = new Path { Stretch = Stretch.Uniform, StrokeThickness = 2, Opacity = 0.22, Margin = new Thickness(40, 30), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly List<WrapPanel> slotRows = new List<WrapPanel>();
        private readonly Dictionary<string, Tap> tiles = new Dictionary<string, Tap>();
        private readonly StackPanel details = new StackPanel { Spacing = 10 };
        private readonly StackPanel buildMaterials = new StackPanel { Spacing = 8 };
        private readonly Avalonia.Controls.Primitives.UniformGrid stats = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1 };
        private ContentControl attributeHost;
        private Point dragStart;
        private ModuleDef dragCandidate;
        private string subtitle = "";
        private bool planView = Look.Current.OutfittingView != "list";
        private readonly Tap planBtn = Btn("Plan", null, BtnKind.Soft, "Slots drawn where they sit on the ship");
        private readonly Tap listBtn = Btn("List", null, BtnKind.Soft, "Slots in rows by type");

        private class Option
        {
            public string Label;
            public object Value;
            public override string ToString() => Label;
        }

        public override string Title => "Outfitting";
        public override string Subtitle => subtitle;

        public OutfittingPage()
        {
            shipBox.ItemsSource = data.Ships;
            shipBox.SelectionChanged += (s, e) =>
            {
                if (!refreshing && shipBox.SelectedItem is ShipDef ship) LoadBuild(new Build(data, ship));
            };
            nameBox.TextChanged += (s, e) =>
            {
                if (!refreshing && build != null) build.Name = nameBox.Text;
            };
            savedBox.SelectionChanged += (s, e) =>
            {
                if (refreshing || !(savedBox.SelectedItem is Option o) || !(o.Value is BuildStore.SavedBuild saved)) return;
                var loaded = BuildStore.FromSaved(data, saved);
                if (loaded != null) LoadBuild(loaded);
            };
            var bar = new WrapPanel();
            foreach (var c in new Control[]
            {
                shipBox, nameBox, Btn("Save", SaveBuild, BtnKind.Primary), Btn("Stock", () => LoadBuild(new Build(data, build.Ship)), BtnKind.Ghost),
                Btn("Import my ship", ImportCurrent, BtnKind.Dark, "Load the ship you're flying (from the journal), with its engineering"), savedBox,
                Btn("Delete", DeleteSaved, BtnKind.Ghost)
            })
            {
                c.Margin = new Thickness(0, 0, 8, 8);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            // catalogue
            categoryBox.ItemsSource = new[] { "All", "Standard", "Hardpoints", "Utility", "Optional internals" };
            categoryBox.SelectedIndex = 0;
            categoryBox.SelectionChanged += (s, e) =>
            {
                shopGroup = null;
                RefreshGroups();
                RefreshCatalog();
            };
            groupBox.SelectionChanged += (s, e) => RefreshCatalog();
            searchBox.TextChanged += (s, e) => RefreshCatalog();
            onlyFitting.IsCheckedChanged += (s, e) => RefreshCatalog();
            catalog.ItemTemplate = new FuncDataTemplate<ModuleDef>((m, ns) => m == null ? new Border() : ModuleRow(m));
            catalog.DoubleTapped += (s, e) =>
            {
                if (catalog.SelectedItem is ModuleDef m) FitSomewhere(m);
            };
            catalog.AddHandler(PointerPressedEvent, (s, e) =>
            {
                dragStart = e.GetPosition(catalog);
                dragCandidate = (e.Source as Control)?.DataContext as ModuleDef ?? FindModule(e.Source as Visual);
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            catalog.AddHandler(PointerMovedEvent, async (s, e) =>
            {
                if (dragCandidate == null || !e.GetCurrentPoint(catalog).Properties.IsLeftButtonPressed) return;
                var p = e.GetPosition(catalog);
                if (Math.Abs(p.X - dragStart.X) < 6 && Math.Abs(p.Y - dragStart.Y) < 6) return;
                var module = dragCandidate;
                dragCandidate = null;
                Highlight(module);
                try
                {
                    var obj = new DataObject();
                    obj.Set(DragFormat, module);
                    await DragDrop.DoDragDrop(e, obj, DragDropEffects.Copy);
                }
                finally
                {
                    Highlight(null);
                }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            var catalogCard = Card(new DockPanel
            {
                Children =
                {
                    Top(V(10, CardHeader("Modules", "Pick a type, then drag a module onto a slot (or double-click it)"), onlyFitting, categoryBox, searchBox, shopNav)),
                    Scroll(shop)
                }
            }, 16);

            // board over the hull silhouette
            hull.Stroke = Look.Accent;
            hull.Fill = Look.AccentSoft;
            board.Margin = new Thickness(8, 4, 14, 8);
            board.SizeChanged += (s, e) => SpreadSlots(e.NewSize.Width);
            var boardScroll = Scroll(board);
            var boardHost = new Grid { ClipToBounds = true };
            boardHost.Children.Add(hull);
            boardHost.Children.Add(boardScroll);
            planBtn.Click += () => SetView(true);
            listBtn.Click += () => SetView(false);
            foreach (var b in new[] { planBtn, listBtn })
            {
                b.MinHeight = 28;
                b.Padding = new Thickness(12, 4);
            }

            var viewToggle = Hz(4, planBtn, listBtn);
            viewToggle.HorizontalAlignment = HorizontalAlignment.Right;
            viewToggle.VerticalAlignment = VerticalAlignment.Top;
            viewToggle.Margin = new Thickness(0, 0, 14, 0);
            boardHost.Children.Add(viewToggle);
            PaintViewToggle();
            var boardCard = Card(boardHost, 16);

            details.Margin = new Thickness(0, 0, 14, 0);
            buildMaterials.Margin = new Thickness(0, 0, 14, 0);
            var detailsCard = Card(Scroll(V(14, details, Sep(), new Expander { Header = T("Materials for this build", 14, Look.Text, FontWeight.SemiBold), Content = buildMaterials, HorizontalAlignment = HorizontalAlignment.Stretch })), 18);

            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("350,16,*,16,380") };
            columns.Children.Add(catalogCard);
            Grid.SetColumn(boardCard, 2);
            columns.Children.Add(boardCard);
            Grid.SetColumn(detailsCard, 4);
            columns.Children.Add(detailsCard);

            stats.Margin = new Thickness(0, 0, 0, 14);
            var dock = new DockPanel();
            DockPanel.SetDock(stats, Avalonia.Controls.Dock.Top);
            dock.Children.Add(stats);
            dock.Children.Add(columns);
            Content = Toolbar(bar, dock);

            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Delete && selectedSlot != null && !(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox)) build.Fit(selectedSlot, null);
            };

            Look.Changed += () =>
            {
                if (build != null) RebuildBoard();
            };
            var ship = data.Ships.FirstOrDefault(s => s.Key == "cobramkv") ?? data.Ships.First();
            LoadBuild(new Build(data, ship));
            RefreshSaved();
        }

        private static Control Top(Control c)
        {
            DockPanel.SetDock(c, Avalonia.Controls.Dock.Top);
            c.Margin = new Thickness(0, 0, 0, 10);
            return c;
        }

        private ModuleDef FindModule(Visual v)
        {
            while (v != null && v != catalog)
            {
                if (v is Control c && c.DataContext is ModuleDef m) return m;
                v = v.GetVisualParent();
            }

            return null;
        }

        private Control ModuleRow(ModuleDef m)
        {
            var t = V(0, T(m.DisplayName, 13, Look.Text, FontWeight.Medium, false));
            var info = new List<string>();
            if (m.Has("mass")) info.Add($"{m["mass"]:0.##} t");
            if (m.Has("power")) info.Add($"{m["power"]:0.##} MW");
            if (m.Has("cost")) info.Add(ShortCr(m["cost"]));
            if (info.Count > 0) t.Children.Add(Kit.Dim(string.Join(" · ", info), 11));
            t.Margin = new Thickness(2, 2);
            return t;
        }

        // ------------------------------------------------------------------ builds

        private void RefreshSaved()
        {
            refreshing = true;
            var items = new List<Option> { new Option { Label = "Saved builds…" } };
            items.AddRange(BuildStore.LoadAll().Select(b => new Option { Label = $"{b.Name} · {data.Ships.FirstOrDefault(s => s.Key == b.Ship)?.Name ?? b.Ship}", Value = b }));
            savedBox.ItemsSource = items;
            savedBox.SelectedIndex = 0;
            refreshing = false;
        }

        private void Status(string text)
        {
            subtitle = text;
            NotifyHeader();
        }

        private void SaveBuild()
        {
            if (string.IsNullOrWhiteSpace(build.Name)) build.Name = build.Ship.Name;
            try
            {
                BuildStore.Save(build);
                RefreshSaved();
                Status($"Saved \"{build.Name}\".");
            }
            catch (Exception ex)
            {
                Status("Couldn't save: " + ex.Message);
            }
        }

        private async void DeleteSaved()
        {
            if (!(savedBox.SelectedItem is Option o) || !(o.Value is BuildStore.SavedBuild saved)) return;
            if (!await Dialogs.Confirm(this, "Delete saved build?", $"\"{saved.Name}\" is removed from your saved builds.", "Delete", true)) return;
            BuildStore.Delete(saved.Name);
            RefreshSaved();
        }

        private void ImportCurrent()
        {
            var loadout = Inventory.Instance.State?.Loadout?.Loadout;
            if (loadout?.Modules == null || loadout.Modules.Count == 0)
            {
                Status("No ship loadout in the journal yet: board your ship in game (or switch ships) and try again.");
                return;
            }

            var notes = new List<string>();
            var imported = LoadoutImport.Import(data, loadout, notes);
            if (imported == null)
            {
                Status("Couldn't import: " + string.Join(" ", notes));
                return;
            }

            LoadBuild(imported);
            Status(notes.Count == 0 ? "Imported your current ship. Rolls inside each grade aren't in the journal, so they're set to best: adjust the sliders if needed." : "Imported with notes: " + string.Join(" ", notes.Take(4)));
        }

        public void ShowBuild(Build b) => LoadBuild(b);

        private void LoadBuild(Build b)
        {
            if (build != null) build.Changed -= OnChanged;
            build = b;
            build.Changed += OnChanged;
            refreshing = true;
            shipBox.SelectedItem = build.Ship;
            nameBox.Text = build.Name;
            refreshing = false;
            selectedSlot = null;
            subtitle = $"{build.Ship.Name} · {build.Ship.Manufacturer} · {(build.Ship.Size == 1 ? "small" : build.Ship.Size == 2 ? "medium" : "large")} pad";
            NotifyHeader();
            RebuildBoard();
            RefreshGroups();
            RefreshCatalog();
            RefreshDetails();
            RefreshStats();
        }

        private void OnChanged()
        {
            if (!keepDetails) RebuildBoard();
            else RefreshTiles();
            var mount = selectedSlot == null ? null : build[selectedSlot];
            if (keepDetails && attributeHost != null && mount != null) attributeHost.Content = AttributeTable(mount);
            else RefreshDetails();
            RefreshStats();
        }

        // ------------------------------------------------------------------ catalogue

        private IEnumerable<ModuleDef> CategoryModules()
        {
            switch (categoryBox.SelectedIndex)
            {
                case 1: return data.Modules.Where(m => m.Category == "standard").Concat(Bulkheads());
                case 2: return data.Modules.Where(m => m.Category == "hardpoint");
                case 3: return data.Modules.Where(m => m.Category == "utility");
                case 4: return data.Modules.Where(m => m.Category == "internal");
                default: return data.Modules.Concat(Bulkheads());
            }
        }

        /// <summary>This ship's armour (bulkheads are per ship, not in the shared module list).</summary>
        private IEnumerable<ModuleDef> Bulkheads() => build?.Ship.Bulkheads ?? Enumerable.Empty<ModuleDef>();

        private void RefreshGroups()
        {
            var items = new List<Option> { new Option { Label = "All module types" } };
            items.AddRange(CategoryModules().Select(m => m.GroupDef).Where(g => g != null).Distinct().OrderBy(g => g.Name).Select(g => new Option { Label = g.Name, Value = g.Key }));
            groupBox.ItemsSource = items;
            groupBox.SelectedIndex = 0;
        }

        /// <summary>Modules the shop offers: for the selected slot, or anything that fits somewhere on this ship.</summary>
        private List<ModuleDef> ShopModules()
        {
            var ship = build.Ship;
            IEnumerable<ModuleDef> modules = onlyFitting.IsChecked == true && selectedSlot != null
                ? data.Modules.Concat(ship.Bulkheads).Where(m => FitsSlotKind(selectedSlot, m))
                : CategoryModules().Where(m => ship.Slots.Any(sl => FitsSlotKind(sl, m)));
            return modules.ToList();
        }

        /// <summary>Right slot type and size (mass limits are shown, not hidden, so you can see why).</summary>
        private bool FitsSlotKind(SlotDef slot, ModuleDef m) => data.CanFit(build.Ship, slot, m) || OutfittingData.TooHeavy(build.Ship, m) && SizeTypeOnly(slot, m);

        private bool SizeTypeOnly(SlotDef slot, ModuleDef m)
        {
            switch (slot.Category)
            {
                case SlotCategory.Standard: return m.Category == "standard" && m.Group == slot.StandardGroup && m.Class <= slot.Size;
                case SlotCategory.Internal: return m.Category == "internal" && m.Class <= slot.Size;
                default: return false;
            }
        }

        private static readonly Dictionary<string, string> DamageTypes = new Dictionary<string, string>
        {
            ["bl"] = "Thermal", ["ul"] = "Thermal", ["pl"] = "Thermal", ["ml"] = "Thermal", ["abl"] = "Thermal", ["c"] = "Kinetic", ["fc"] = "Kinetic", ["mc"] = "Kinetic",
            ["advmc"] = "Kinetic", ["axmc"] = "Kinetic", ["axmce"] = "Kinetic", ["mvr"] = "Kinetic", ["pa"] = "Kinetic · Thermal", ["rg"] = "Kinetic · Thermal", ["mr"] = "Explosive",
            ["amr"] = "Explosive", ["axmr"] = "Explosive", ["axmre"] = "Explosive", ["tp"] = "Explosive", ["ntp"] = "Explosive", ["nl"] = "Explosive · Thermal", ["sdm"] = "Explosive",
            ["scl"] = "Explosive", ["tbem"] = "Caustic", ["tbsc"] = "Kinetic", ["ggc"] = "Thermal", ["gpc"] = "Absolute", ["gsc"] = "Thermal", ["rfl"] = "Explosive", ["tbrfl"] = "Kinetic"
        };

        private static IBrush DamageBrush(string d) => d.StartsWith("Thermal") ? Look.Warn : d.StartsWith("Kinetic") ? Look.Info : d.StartsWith("Explosive") ? Look.Bad : Look.Purple;

        private void RefreshCatalog()
        {
            if (build == null) return;
            shop.Children.Clear();
            var all = ShopModules();
            var words = (searchBox.Text ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string Hay(ModuleDef m) => $"{m.DisplayName} {m.GroupDef?.Name} {m.MountName} {m.Class}{m.Rating} {m.Variant}";
            if (words.Length > 0)
            {
                var hits = all.Where(m => words.All(w => Hay(m).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                shopNav.Content = Kit.Dim($"{hits.Count} module{(hits.Count == 1 ? "" : "s")} match \"{string.Join(" ", words)}\"" + (hits.Count > 150 ? " (first 150)" : ""), 11.5);
                foreach (var m in Sort(hits).Take(150)) shop.Children.Add(ModuleTile(m));
                if (hits.Count == 0) shop.Children.Add(Kit.Dim("Nothing matches" + (selectedSlot != null && onlyFitting.IsChecked == true ? " for this slot: untick \"Only for the selected slot\"." : "."), 12));
                return;
            }

            var groups = all.GroupBy(m => m.Group).OrderBy(g => g.First().Category == "hardpoint" ? 0 : 1).ThenBy(g => g.First().GroupDef?.Name ?? g.Key).ToList();
            if (shopGroup != null && groups.Any(g => g.Key == shopGroup))
            {
                var g = groups.First(x => x.Key == shopGroup);
                var back = Btn("‹ All types", () =>
                {
                    shopGroup = null;
                    RefreshCatalog();
                }, BtnKind.Ghost);
                shopNav.Content = Dock(back, T(g.First().GroupDef?.Name ?? g.Key, 15, Look.Text, FontWeight.SemiBold, false));
                foreach (var m in Sort(g)) shop.Children.Add(ModuleTile(m));
                return;
            }

            shopGroup = null;
            shopNav.Content = Kit.Dim(selectedSlot != null && onlyFitting.IsChecked == true ? $"Suitable for {selectedSlot.Label}" : "Everything that fits this ship", 11.5);
            if (groups.Count == 1)
            {
                shopGroup = groups[0].Key;
                RefreshCatalog();
                return;
            }

            foreach (var g in groups) shop.Children.Add(GroupTile(g.Key, g.ToList()));
        }

        private static IEnumerable<ModuleDef> Sort(IEnumerable<ModuleDef> m) => m.OrderByDescending(x => x.Class).ThenBy(x => x.Rating).ThenBy(x => x.Mount).ThenBy(x => x.DisplayName);

        /// <summary>A module type, like the game's shop categories: name, damage type, the sizes on offer.</summary>
        private Control GroupTile(string group, List<ModuleDef> modules)
        {
            var first = modules[0];
            var name = T((first.GroupDef?.Name ?? group).ToUpperInvariant(), 11.5, Look.Text, FontWeight.SemiBold, false);
            name.TextWrapping = TextWrapping.Wrap;
            var classes = modules.Select(m => m.Class).Distinct().OrderBy(c => c).ToList();
            var dots = T(string.Join(" ", classes.Select(c => new string('●', Math.Max(1, Math.Min(8, c))))), 8, Look.AccentText, FontWeight.Normal, false);
            dots.TextWrapping = TextWrapping.Wrap;
            var content = V(4, name, dots, Kit.Dim($"{modules.Count} option{(modules.Count == 1 ? "" : "s")}", 10.5));
            if (DamageTypes.TryGetValue(group, out var dmg)) content.Children.Add(T(dmg.ToUpperInvariant(), 10, DamageBrush(dmg), FontWeight.SemiBold, false));
            var color = ColorFor(first);
            var tile = new Tap { Child = content, Width = 150, MinHeight = 92, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = Soft(color, 0x22), Hovered = Soft(color, 0x40), Margin = new Thickness(0, 0, 8, 8), BorderBrush = Soft(color, 0x70), BorderThickness = new Thickness(0, 2, 0, 0) };
            tile.Paint();
            tile.Click += () =>
            {
                shopGroup = group;
                RefreshCatalog();
            };
            return tile;
        }

        /// <summary>The main figure of a module for its tile.</summary>
        private static string KeyStat(ModuleDef m)
        {
            double V(string a) => m[a];
            if (m.Category == "hardpoint" && m.Has("damage"))
            {
                var dps = m.Has("fireint") && V("fireint") > 0 ? V("damage") / V("fireint") * Math.Max(1, m.Has("roundspershot") ? V("roundspershot") : 1) : V("damage");
                return $"{dps:0.#} dps";
            }

            switch (m.Group)
            {
                case "bh": return $"+{V("hullboost") * 100:0}% hull · K {V("kinres") * 100:0}% T {V("thermres") * 100:0}% E {V("explres") * 100:0}%";
                case "fsd": return $"opt. mass {V("optmass"):0} t";
                case "pp": return $"{V("pgen"):0.#} MW";
                case "t": return $"opt. mass {V("optmass"):0} t · max {V("maxmass"):0} t";
                case "sg": case "bsg": case "psg": return $"hull ≤ {V("maxmass"):0} t · ×{V("optmul"):0.##}";
                case "pd": return $"WEP {V("wepcap"):0} / SYS {V("syscap"):0} / ENG {V("engcap"):0}";
                case "cr": case "crl": return $"{V("cargo"):0} t cargo";
                case "ft": return $"{V("fuel"):0} t fuel";
                case "hr": return $"+{V("hullreinforcement"):0} armour";
                case "sb": return $"+{V("shieldboost") * 100:0}% shields";
                case "scb": return $"{V("shieldreinforcement"):0} MJ";
                case "fs": return $"{V("rate"):0} kg/s";
            }

            return m.Has("integrity") ? $"integrity {V("integrity"):0}" : "";
        }

        private Control ModuleTile(ModuleDef m)
        {
            var heavy = OutfittingData.TooHeavy(build.Ship, m);
            var fitsSelected = selectedSlot == null || data.CanFit(build.Ship, selectedSlot, m);
            var badge = new Border { Background = Soft(ColorFor(m), 0x50), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1), Child = T($"{m.Class}{m.Rating}" + (string.IsNullOrEmpty(m.Mount) ? "" : " " + m.Mount), 12, Look.Text, FontWeight.Bold, false), HorizontalAlignment = HorizontalAlignment.Left };
            var name = T(m.DisplayName, 11.5, Look.Text, FontWeight.Medium, false);
            name.TextWrapping = TextWrapping.Wrap;
            var info = new List<string>();
            if (m.Has("mass")) info.Add($"{m["mass"]:0.##} t");
            if (m.Has("power")) info.Add($"{m["power"]:0.##} MW");
            var content = V(3, badge, name, Kit.Dim(KeyStat(m), 10.5), Kit.Dim(string.Join(" · ", info), 10), T(Price(m), 11, Look.Warn, FontWeight.SemiBold, false));
            if (heavy) content.Children.Add(T($"hull {build.Ship.HullMass:0} t too heavy", 10, Look.Bad, FontWeight.SemiBold, false));
            else if (!fitsSelected) content.Children.Add(T("not for the selected slot", 10, Look.Warn, FontWeight.Medium, false));
            var tile = new Tap { Child = content, Width = 150, Padding = new Thickness(9, 7), CornerRadius = new CornerRadius(12), Normal = Look.Surface2, Margin = new Thickness(0, 0, 8, 8), Opacity = heavy ? 0.55 : 1 };
            tile.Paint();
            ToolTip.SetTip(tile, ModuleTip(m, null));
            tile.DoubleTapped += (s, e) =>
            {
                if (heavy) Status($"{m.DisplayName}: this hull ({build.Ship.HullMass:0} t) is heavier than its maximum mass ({m["maxmass"]:0} t).");
                else FitSomewhere(m);
            };
            Point start = default;
            var pressed = false;
            tile.PointerPressed += (s, e) =>
            {
                start = e.GetPosition(shop);
                pressed = true;
            };
            tile.PointerReleased += (s, e) => pressed = false;
            tile.PointerMoved += async (s, e) =>
            {
                if (!pressed || heavy || !e.GetCurrentPoint(shop).Properties.IsLeftButtonPressed) return;
                var p = e.GetPosition(shop);
                if (Math.Abs(p.X - start.X) < 6 && Math.Abs(p.Y - start.Y) < 6) return;
                pressed = false;
                Highlight(m);
                try
                {
                    var obj = new DataObject();
                    obj.Set(DragFormat, m);
                    await DragDrop.DoDragDrop(e, obj, DragDropEffects.Copy);
                }
                finally
                {
                    Highlight(null);
                }
            };
            return tile;
        }

        /// <summary>Hover card: stock figures, and for a fitted module its engineering (grade, experimental) with the engineered values.</summary>
        private Control ModuleTip(ModuleDef m, Mount mount)
        {
            var p = new StackPanel { Spacing = 4, MaxWidth = 420 };
            p.Children.Add(T(m.DisplayName, 14, Look.Text, FontWeight.SemiBold, false));
            p.Children.Add(Kit.Dim($"Class {m.Class}, rating {m.Rating}" + (string.IsNullOrEmpty(m.MountName) ? "" : " · " + m.MountName) + (DamageTypes.TryGetValue(m.Group, out var dmg) ? " · " + dmg : ""), 11.5));
            p.Children.Add(T("Price: " + Price(m), 12, Look.Warn, FontWeight.SemiBold, false));
            if (OutfittingData.TooHeavy(build.Ship, m)) p.Children.Add(T($"Can't be fitted: the {build.Ship.Name}'s hull ({build.Ship.HullMass:0} t) is over its maximum mass ({m["maxmass"]:0} t).", 11.5, Look.Bad, FontWeight.Medium));
            var eng = mount != null && (mount.Blueprint != null || mount.Special != null);
            if (eng)
            {
                if (mount.Blueprint != null && data.Blueprints.TryGetValue(mount.Blueprint, out var bp)) p.Children.Add(T($"{bp.Name} · grade {mount.Grade} · roll {RollText(mount.Roll)}", 12, Look.AccentText, FontWeight.SemiBold, false));
                if (mount.Special != null && data.Specials.TryGetValue(mount.Special, out var sp))
                {
                    p.Children.Add(T("★ " + sp.Name, 12, Look.Purple, FontWeight.SemiBold, false));
                    if (!string.IsNullOrEmpty(sp.Description))
                    {
                        var d = T(sp.Description, 11, Look.Dim, FontWeight.Normal);
                        d.TextWrapping = TextWrapping.Wrap;
                        p.Children.Add(d);
                    }
                }
            }

            var attrs = m.Props.Keys.Concat(mount != null ? Engineering.ModifiedAttributes(data, mount).Select(a => a == "rof" ? "fireint" : a) : Enumerable.Empty<string>()).Distinct()
                         .Where(a => !Hidden.Contains(a)).OrderBy(Order).ThenBy(Name).Take(16).ToList();
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(eng ? "*,Auto,Auto,Auto" : "*,Auto"), Margin = new Thickness(0, 4, 0, 0) };
            var row = 0;
            void Cell(Control c, int col)
            {
                Grid.SetRow(c, row);
                Grid.SetColumn(c, col);
                c.Margin = new Thickness(col == 0 ? 0 : 14, 1, 0, 1);
                grid.Children.Add(c);
            }

            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Cell(Kit.Dim("", 10.5), 0);
            Cell(Kit.Dim("stock", 10.5), 1);
            if (eng)
            {
                Cell(Kit.Dim("engineered", 10.5), 2);
                Cell(Kit.Dim("change", 10.5), 3);
            }

            foreach (var a in attrs)
            {
                row++;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var baseValue = m[a];
                Cell(T(Name(a), 11.5, Look.Dim, FontWeight.Normal, false), 0);
                Cell(T(Format(a, baseValue), 11.5, Look.Text, FontWeight.Medium, false), 1);
                if (!eng) continue;
                var value = Engineering.Value(data, mount, a);
                var changed = Math.Abs(value - baseValue) > 1e-9;
                var brush = !changed ? Look.Dim : Better(a, value, baseValue) ? Look.Good : Look.Bad;
                Cell(T(Format(a, value), 11.5, changed ? brush : Look.Text, FontWeight.SemiBold, false), 2);
                var change = !changed ? "" : IsResistance(a) ? $"{(value - baseValue) * 100:+0.0;-0.0} pt" : Math.Abs(baseValue) > 1e-9 ? $"{(value / baseValue - 1) * 100:+0.0;-0.0}%" : $"{value - baseValue:+0.##;-0.##}";
                Cell(T(change, 11, brush, FontWeight.Medium, false), 3);
            }

            p.Children.Add(grid);
            return p;
        }

        private void FitSomewhere(ModuleDef module)
        {
            var target = selectedSlot != null && data.CanFit(build.Ship, selectedSlot, module) ? selectedSlot : build.Ship.Slots.FirstOrDefault(sl => build[sl] == null && data.CanFit(build.Ship, sl, module));
            if (target == null)
            {
                Status($"No free slot can take {module.DisplayName}. Select a slot first to replace its module.");
                return;
            }

            build.Fit(target, module);
            Select(target);
        }

        // ------------------------------------------------------------------ board

        private void RebuildBoard()
        {
            tiles.Clear();
            slotRows.Clear();
            board.Children.Clear();
            hull.Data = HullShapes.For(build.Ship);
            var title = T(build.Ship.Name, 26, Look.Text, FontWeight.Light, false);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            var sub = Kit.Dim($"{build.Ship.Manufacturer} · hull {build.Ship.HullMass:0} t · masslock {build.Ship.Masslock:0}", 12);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            board.Children.Add(V(2, title, sub));
            hull.IsVisible = !planView;
            if (planView)
            {
                board.Children.Add(PlanBoard());
                RefreshTiles();
                return;
            }

            var hardpoints = build.Ship.Slots.Where(s => s.Category == SlotCategory.Hardpoint).ToList();
            var utilities = build.Ship.Slots.Where(s => s.Category == SlotCategory.Utility).ToList();
            var standard = build.Ship.Slots.Where(s => s.Category == SlotCategory.Armour || s.Category == SlotCategory.Standard).ToList();
            var internals = build.Ship.Slots.Where(s => s.Category == SlotCategory.Internal).ToList();
            if (hardpoints.Count > 0) board.Children.Add(Group("Hardpoints", hardpoints));
            if (utilities.Count > 0) board.Children.Add(Group("Utility", utilities));
            board.Children.Add(Group("Core internals", standard));
            if (internals.Count > 0) board.Children.Add(Group("Optional internals", internals));
            RefreshTiles();
        }

        private void SetView(bool plan)
        {
            if (planView == plan) return;
            planView = plan;
            Look.Current.OutfittingView = plan ? "plan" : "list";
            Look.Save();
            PaintViewToggle();
            if (build != null) RebuildBoard();
        }

        private void PaintViewToggle()
        {
            foreach (var (b, on) in new[] { (planBtn, planView), (listBtn, !planView) })
            {
                b.Normal = on ? Look.ActivePill : Look.Surface2;
                b.Hovered = on ? Look.ActivePill : Look.Hover;
                if (b.Child is TextBlock t) t.Foreground = on ? Look.OnActivePill : Look.Text;
                b.Paint();
            }
        }

        /// <summary>The blueprint plan: a top-down hull with every slot tile placed where it sits on the ship.</summary>
        private Control PlanBoard()
        {
            var plan = ShipPlan.For(build.Ship);
            var canvas = new Canvas { Width = plan.Width, Height = plan.Height };
            canvas.Children.Add(new ShipPlanHull(plan));
            foreach (var slot in build.Ship.Slots)
            {
                if (!plan.Pads.TryGetValue(slot.Id, out var r)) continue;
                var tile = Tile(slot);
                tile.MinHeight = 0;
                tile.Width = r.Width;
                tile.Height = r.Height;
                tile.Padding = slot.Category == SlotCategory.Utility ? new Thickness(0) : new Thickness(6, 3, 8, 3);
                tile.CornerRadius = new CornerRadius(slot.Category == SlotCategory.Utility ? r.Width / 2 : 10);
                Canvas.SetLeft(tile, r.X);
                Canvas.SetTop(tile, r.Y);
                canvas.Children.Add(tile);
            }

            // bulkheads: the armour chip at the tail opens the armour slot
            var armour = build.Ship.Slots.FirstOrDefault(s => s.Category == SlotCategory.Armour);
            if (armour != null && plan.Armour.Width > 0)
            {
                var hit = new Tap { Width = plan.Armour.Width, Height = plan.Armour.Height, CornerRadius = new CornerRadius(10), Normal = Brushes.Transparent, Hovered = Soft(Look.Purple, 0x30) };
                hit.Click += () => Select(armour);
                ToolTip.SetTip(hit, "Bulkheads: click to change the armour");
                hit.Paint();
                Canvas.SetLeft(hit, plan.Armour.X);
                Canvas.SetTop(hit, plan.Armour.Y);
                canvas.Children.Add(hit);
            }

            return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxWidth = plan.Width * 1.25, Margin = new Thickness(0, 6, 0, 0) };
        }

        private static string CoreShort(string group)
        {
            switch (group)
            {
                case "pp": return "Power plant";
                case "t": return "Thrusters";
                case "fsd": return "FSD";
                case "ls": return "Life support";
                case "pd": return "Distributor";
                case "s": return "Sensors";
                case "ft": return "Fuel tank";
                default: return group;
            }
        }

        /// <summary>Small tile body for the plan: size badge, module name and one figure.</summary>
        private Control PlanTileContent(SlotDef slot, Mount mount)
        {
            var color = mount == null ? Look.Faint : ColorFor(mount.Module);
            if (slot.Category == SlotCategory.Utility)
            {
                var u = T(mount == null ? "U" : "●", mount == null ? 12 : 14, mount == null ? Look.Faint : color, FontWeight.Bold, false);
                u.HorizontalAlignment = HorizontalAlignment.Center;
                u.VerticalAlignment = VerticalAlignment.Center;
                return u;
            }

            string big;
            switch (slot.Category)
            {
                case SlotCategory.Hardpoint: big = new[] { "?", "S", "M", "L", "H" }[Math.Max(0, Math.Min(4, slot.Size))]; break;
                default: big = slot.Size.ToString(); break;
            }

            var badge = T(big, 16, mount == null ? Look.Faint : color, FontWeight.Bold, false);
            badge.Width = 22;
            badge.TextAlignment = TextAlignment.Center;
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.Margin = new Thickness(0, 0, 4, 0);
            string name;
            if (mount != null) name = slot.Category == SlotCategory.Standard ? $"{mount.Module.Class}{mount.Module.Rating} {CoreShort(slot.StandardGroup)}" : mount.Module.DisplayName;
            else if (slot.Category == SlotCategory.Standard) name = CoreShort(slot.StandardGroup);
            else name = slot.Label == "PAS" ? "Planetary approach" : slot.Category == SlotCategory.Hardpoint ? slot.Label : "Empty";
            var line1 = T(name, 12, mount == null ? Look.Faint : Look.Text, FontWeight.SemiBold, false);
            line1.TextTrimming = TextTrimming.CharacterEllipsis;
            var second = mount == null
                ? (slot.Category == SlotCategory.Standard ? "Empty" : slot.Category == SlotCategory.Hardpoint ? "Empty" : slot.Name == "Military" ? "Military" : slot.Eligible != null ? "Limited" : $"Class {slot.Size}")
                : EngSummary(mount) ?? SlotValue(slot, mount) ?? Price(mount.Module);
            var line2 = T(second ?? "", 10.5, mount != null && EngSummary(mount) != null ? Look.AccentText : Look.Dim, FontWeight.Medium, false);
            line2.TextTrimming = TextTrimming.CharacterEllipsis;
            var text = V(0, line1, line2);
            text.VerticalAlignment = VerticalAlignment.Center;
            return Dock2(badge, text);
        }

        /// <summary>A board section, its slots grouped by the type of module fitted (empty slots last).</summary>
        private Control Group(string label, List<SlotDef> slots)
        {
            var head = T(label.ToUpperInvariant(), 10.5, Look.Faint, FontWeight.SemiBold, false);
            head.LetterSpacing = 1;
            head.HorizontalAlignment = HorizontalAlignment.Center;
            var section = V(8, head);
            var core = slots.All(sl => sl.Category == SlotCategory.Armour || sl.Category == SlotCategory.Standard);
            var groups = core
                ? new List<IGrouping<string, SlotDef>> { slots.GroupBy(_ => "").First() }
                : slots.GroupBy(sl => build[sl]?.Module.GroupDef?.Name ?? build[sl]?.Module.Group ?? "\uffffEmpty")
                       .OrderBy(g => g.Key.StartsWith("\uffff") ? 1 : 0).ThenBy(g => Kind(build[g.First()]?.Module)).ThenBy(g => g.Key).ToList();
            foreach (var g in groups)
            {
                if (!core)
                {
                    var name = g.Key.StartsWith("\uffff") ? "Empty" : g.Key;
                    var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = name == "Empty" ? Look.Faint : ColorFor(build[g.First()]?.Module), VerticalAlignment = VerticalAlignment.Center };
                    var sub = Hz(6, dot, T(g.Count() > 1 ? $"{name} ×{g.Count()}" : name, 11.5, Look.Dim, FontWeight.Medium, false));
                    sub.HorizontalAlignment = HorizontalAlignment.Center;
                    sub.Margin = new Thickness(0, 4, 0, 0);
                    section.Children.Add(sub);
                }

                var wrap = new WrapPanel { ItemsAlignment = WrapPanelItemsAlignment.Center, ItemSpacing = 10, LineSpacing = 10 };
                foreach (var sl in g) wrap.Children.Add(Tile(sl));
                slotRows.Add(wrap);
                section.Children.Add(wrap);
            }

            SpreadSlots(board.Bounds.Width);
            return section;
        }

        /// <summary>Sort order of module kinds inside a section.</summary>
        private static int Kind(ModuleDef m)
        {
            var c = ColorKey(m);
            return Array.IndexOf(new[] { "weapon", "shield", "armour", "power", "jump", "cargo", "other" }, c);
        }

        /// <summary>Module kind → the same colours as the stat gauges.</summary>
        private static string ColorKey(ModuleDef m)
        {
            if (m == null) return "other";
            switch (m.Group)
            {
                case "fsd": case "t": case "gfsb": case "fi": case "sua": return "jump";
                case "pp": case "pd": return "power";
                case "sg": case "bsg": case "psg": case "sb": case "scb": case "gsrp": return "shield";
                case "bh": case "hr": case "mrp": case "mahr": case "ghrp": case "gmrp": return "armour";
                case "cr": case "crl": case "ft": case "fs": case "rf": case "cc": case "pc": case "fx": case "pce": case "pci": case "pcm": case "pcq": case "pcemkii": case "pcimkii": return "cargo";
            }

            return m.Category == "hardpoint" ? "weapon" : "other";
        }

        private static IBrush ColorFor(ModuleDef m)
        {
            switch (ColorKey(m))
            {
                case "jump": return Look.AccentText;
                case "power": return Look.Good;
                case "shield": return Look.Info;
                case "armour": return Look.Purple;
                case "cargo": return Look.Second;
                case "weapon": return Look.Bad;
                default: return Look.Warn;
            }
        }

        private static IBrush Soft(IBrush brush, byte alpha)
        {
            var c = (brush as ISolidColorBrush)?.Color ?? Colors.Gray;
            return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        /// <summary>Slots in even columns across the board (2–4 per row by width), rows centred under the ship.</summary>
        private void SpreadSlots(double width)
        {
            if (width <= 0) return;
            var cols = Math.Max(1, Math.Min(4, (int)((width + 10) / 210)));
            var itemWidth = Math.Floor((width - 10 * (cols - 1)) / cols);
            foreach (var w in slotRows)
            {
                w.ItemWidth = double.NaN;
                foreach (var c in w.Children.OfType<Control>())
                    if (c.Tag is SlotDef sl) c.Width = Math.Min(width, Math.Floor(itemWidth * SizeFactor(sl)));
            }
        }

        /// <summary>Bigger slots get wider tiles, like the game's outfitting screen.</summary>
        private static double SizeFactor(SlotDef s)
        {
            switch (s.Category)
            {
                case SlotCategory.Hardpoint: return 0.78 + 0.1 * Math.Max(1, Math.Min(4, s.Size));
                case SlotCategory.Utility: return 0.7;
                case SlotCategory.Internal: return 0.72 + 0.055 * Math.Max(1, Math.Min(8, s.Size));
                default: return 1.0;
            }
        }

        private Tap Tile(SlotDef slot)
        {
            var tile = new Tap { MinHeight = 62, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(14), Normal = Look.Surface2, ActiveBrush = Look.AccentSoft, BorderThickness = new Thickness(1.5), Tag = slot };
            tile.Click += () => Select(slot);
            DragDrop.SetAllowDrop(tile, true);
            tile.AddHandler(DragDrop.DragOverEvent, (s, e) =>
            {
                var module = e.Data.Get(DragFormat) as ModuleDef;
                e.DragEffects = module != null && data.CanFit(build.Ship, slot, module) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            });
            tile.AddHandler(DragDrop.DropEvent, (s, e) =>
            {
                if (!(e.Data.Get(DragFormat) is ModuleDef module)) return;
                if (OutfittingData.TooHeavy(build.Ship, module)) Status($"{module.DisplayName} can't go on the {build.Ship.Name}: the hull ({build.Ship.HullMass:0} t) is over its maximum mass ({module["maxmass"]:0} t).");
                else if (build.Fit(slot, module)) Select(slot);
                else Status($"{module.DisplayName} doesn't fit {slot.Label}: {(module.Class > slot.Size && slot.Category != SlotCategory.Utility ? $"class {module.Class} is bigger than the slot (class {slot.Size})" : "wrong slot type")}.");
                e.Handled = true;
            });
            var remove = new MenuItem { Header = "Remove module" };
            remove.Click += (s, e) => build.Fit(slot, null);
            var power = new MenuItem { Header = "Toggle power" };
            power.Click += (s, e) =>
            {
                var m = build[slot];
                if (m == null) return;
                m.Enabled = !m.Enabled;
                build.RaiseChanged();
            };
            var clear = new MenuItem { Header = "Clear engineering" };
            clear.Click += (s, e) =>
            {
                var m = build[slot];
                if (m == null) return;
                m.Blueprint = null;
                m.Special = null;
                build.RaiseChanged();
            };
            tile.ContextMenu = new ContextMenu { Items = { remove, power, clear } };
            tiles[slot.Id] = tile;
            return tile;
        }

        private static DockPanel Dock2(Control left, Control fill)
        {
            var d = new DockPanel();
            DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
            d.Children.Add(left);
            d.Children.Add(fill);
            return d;
        }

        /// <summary>The slot's size like the game shows it: a number (core / optional), S/M/L/H (hardpoints), U (utility).</summary>
        private Control SizeBadge(SlotDef slot, Mount mount)
        {
            string big, small;
            switch (slot.Category)
            {
                case SlotCategory.Hardpoint:
                    big = new[] { "?", "S", "M", "L", "H" }[Math.Max(0, Math.Min(4, slot.Size))];
                    small = "size " + slot.Size;
                    break;
                case SlotCategory.Utility:
                    big = "0";
                    small = "utility";
                    break;
                case SlotCategory.Armour:
                    big = "⛨";
                    small = "armour";
                    break;
                default:
                    big = slot.Size.ToString();
                    small = slot.Name == "Military" ? "military" : slot.Eligible != null || !string.IsNullOrEmpty(slot.Name) && slot.Name != "PlanetaryApproachSuite" ? "limited" : slot.Category == SlotCategory.Standard ? "core" : "size";
                    break;
            }

            var color = mount == null ? Look.Faint : ColorFor(mount.Module);
            var t1 = T(big, 20, mount == null ? Look.Dim : Look.Text, FontWeight.Bold, false);
            var t2 = T(small.ToUpperInvariant(), 8.5, Look.Dim, FontWeight.SemiBold, false);
            t1.HorizontalAlignment = HorizontalAlignment.Center;
            t2.HorizontalAlignment = HorizontalAlignment.Center;
            var box = new Border
            {
                Width = 42, MinHeight = 42, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = Soft(color, 0x30), BorderBrush = Soft(color, 0x80), BorderThickness = new Thickness(1), Child = V(0, t1, t2), Padding = new Thickness(2, 3)
            };
            ((StackPanel)box.Child).VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(box, slot.Category == SlotCategory.Utility ? "Utility mount (size 0)" : slot.Category == SlotCategory.Armour ? "Bulkheads" : $"{slot.Label}: class {slot.Size}" + (slot.Category == SlotCategory.Hardpoint ? " hardpoint (S 1, M 2, L 3, H 4)" : " and smaller fit"));
            return box;
        }

        /// <summary>What an empty slot takes.</summary>
        private static string SlotTakes(SlotDef slot)
        {
            switch (slot.Category)
            {
                case SlotCategory.Hardpoint: return $"weapons and mining tools up to size {slot.Size}";
                case SlotCategory.Utility: return "boosters, scanners, point defence…";
                default:
                    if (slot.Name == "Military") return $"military: armour, shield cells, boosters ≤ {slot.Size}";
                    if (slot.Eligible != null) return "limited: " + string.Join(", ", slot.Eligible.Take(3));
                    return $"class {slot.Size} and smaller";
            }
        }

        /// <summary>The headline figure of a fitted module with its engineering (grade, roll, experimental) applied.</summary>
        private string SlotValue(SlotDef slot, Mount mount)
        {
            if (mount == null) return null;
            var m = mount.Module;
            double V(string a) => Engineering.Value(data, mount, a);
            var st = tileStats;
            try
            {
                if (m.Category == "hardpoint" && m.Has("damage"))
                {
                    var fireint = m.Has("fireint") ? V("fireint") : 0;
                    var dps = fireint > 0 ? V("damage") / fireint * Math.Max(1, m.Has("roundspershot") ? V("roundspershot") : 1) : V("damage");
                    return $"{dps:0.#} DPS" + (m.Has("distdraw") ? $" · {V("distdraw"):0.##} MW/s" : "");
                }

                switch (m.Group)
                {
                    case "bh":
                    {
                        var hb = V("hullboost");
                        return $"{build.Ship.BaseArmour * (1 + hb):0} armour (+{hb * 100:0}%) · K {V("kinres") * 100:0} T {V("thermres") * 100:0} E {V("explres") * 100:0}";
                    }
                    case "t":
                        return st != null ? $"{st.Speed:0} m/s · boost {st.Boost:0}" : $"opt. mass {V("optmass"):0} t";
                    case "fsd":
                        return st != null ? $"{st.JumpUnladen:0.##} ly · max {st.JumpMax:0.##} ly" : $"opt. mass {V("optmass"):0} t";
                    case "pp": return $"{V("pgen"):0.##} MW";
                    case "pd": return $"W {V("wepcap"):0}/{V("weprate"):0.#} · S {V("syscap"):0}/{V("sysrate"):0.#} · E {V("engcap"):0}/{V("engrate"):0.#}";
                    case "sg": case "bsg": case "psg":
                        return st != null ? $"{st.ShieldStrength:0} MJ · K {V("kinres") * 100:0} T {V("thermres") * 100:0} E {V("explres") * 100:0}" : $"×{V("optmul"):0.##}";
                    case "sb": return $"+{V("shieldboost") * 100:0.#}% shields";
                    case "hr": return $"+{V("hullreinforcement"):0} armour";
                    case "mrp": case "gmrp": return $"{V("integrity"):0} integrity · protection {V("protection") * 100:0}%";
                    case "scb": return $"{V("shieldreinforcement"):0} MJ × {V("ammo"):0}";
                    case "cr": case "crl": return $"{V("cargo"):0} t cargo";
                    case "ft": return $"{V("fuel"):0} t fuel";
                    case "ls": return $"{V("time"):0} s oxygen";
                    case "s": return $"{V("range"):0.##} km range";
                    case "fs": return $"{V("rate"):0} kg/s";
                    case "fi": return $"{V("facinglimit"):0}° · {V("ranget"):0.#} s";
                    case "gfsb": case "fsdbooster": return $"+{V("jumpboost"):0.##} ly";
                }

                return m.Has("integrity") ? $"integrity {V("integrity"):0}" : null;
            }
            catch
            {
                return null;
            }
        }

        private string EngSummary(Mount mount)
        {
            if (mount == null) return null;
            var parts = new List<string>();
            if (mount.Blueprint != null && data.Blueprints.TryGetValue(mount.Blueprint, out var bp)) parts.Add($"{bp.Name} G{mount.Grade}");
            if (mount.Special != null && data.Specials.TryGetValue(mount.Special, out var sp)) parts.Add(sp.Name);
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }

        /// <summary>Shop price of a module (full price, before any discount).</summary>
        internal static string Price(ModuleDef m) => m == null ? null : !m.Has("cost") || m["cost"] <= 0 ? "free" : m["cost"] >= 1e6 ? $"{m["cost"] / 1e6:0.##}M cr" : $"{m["cost"]:N0} cr";

        private ShipStats tileStats;

        private void RefreshTiles()
        {
            try { tileStats = ShipStats.Compute(build); }
            catch { tileStats = null; }
            foreach (var kv in tiles)
            {
                var slot = build.Ship.Slots.First(s => s.Id == kv.Key);
                var mount = build[slot];
                var tile = kv.Value;
                var label = T((slot.Category == SlotCategory.Internal && !slot.Label.StartsWith(slot.Size.ToString()) ? $"SIZE {slot.Size} · " : "") + slot.Label.ToUpperInvariant() + (slot.Category == SlotCategory.Internal || slot.Category == SlotCategory.Standard ? $" · C{slot.Size}" : ""), 9.5, Look.Faint, FontWeight.SemiBold, false);
                label.LetterSpacing = 0.6;
                var panel = V(1, label, T(mount == null ? "Empty" : mount.Module.DisplayName, 12.5, mount == null ? Look.Faint : Look.Text, mount == null ? FontWeight.Normal : FontWeight.SemiBold, false));
                var value = SlotValue(slot, mount);
                if (value != null) panel.Children.Add(T(value, 11.5, Look.Text, FontWeight.Medium, false));
                else if (mount == null) panel.Children.Add(T(SlotTakes(slot), 10.5, Look.Faint, FontWeight.Normal, false));
                var eng = EngSummary(mount);
                if (eng != null) panel.Children.Add(T(eng, 11, Look.AccentText, FontWeight.Medium, false));
                if (mount != null) panel.Children.Add(T(Price(mount.Module), 10.5, Look.Warn, FontWeight.Medium, false));
                panel.HorizontalAlignment = HorizontalAlignment.Center;
                panel.VerticalAlignment = VerticalAlignment.Center;
                foreach (var t in panel.Children.OfType<TextBlock>())
                {
                    t.HorizontalAlignment = HorizontalAlignment.Center;
                    t.TextAlignment = TextAlignment.Center;
                }
                tile.Child = planView ? PlanTileContent(slot, mount) : Dock2(SizeBadge(slot, mount), panel);
                if (mount == null) ToolTip.SetTip(tile, $"{slot.Label}: empty · takes class {Math.Max(1, slot.Size)} and smaller\nClick to pick a module for it, or drag one here");
                else ToolTip.SetTip(tile, ModuleTip(mount.Module, mount));
                tile.Opacity = mount != null && !mount.Enabled ? 0.5 : 1;
                var sel = selectedSlot != null && selectedSlot.Id == slot.Id;
                var color = mount == null ? null : ColorFor(mount.Module);
                tile.Normal = color == null ? Look.Surface2 : Soft(color, (byte)(Look.Dark ? 0x30 : 0x26));
                tile.Hovered = color == null ? Look.Hover : Soft(color, (byte)(Look.Dark ? 0x48 : 0x3A));
                tile.ActiveBrush = color == null ? Look.AccentSoft : Soft(color, 0x60);
                tile.Active = sel;
                tile.BorderBrush = sel ? Look.Text : color != null ? Soft(color, 0x90) : planView ? Soft(Look.Dim, 0x70) : Brushes.Transparent;
                tile.BorderThickness = new Thickness(sel ? 2 : 1, sel ? 2 : 3, sel ? 2 : 1, sel ? 2 : 1);
                if (color != null && panel.Children.Count > 1) ((TextBlock)panel.Children[1]).Foreground = Look.Text;
                tile.Paint();
            }
        }

        private void Highlight(ModuleDef module)
        {
            foreach (var kv in tiles)
            {
                var slot = build.Ship.Slots.First(s => s.Id == kv.Key);
                if (module != null && data.CanFit(build.Ship, slot, module)) kv.Value.BorderBrush = Look.Good;
            }

            if (module == null) RefreshTiles();
        }

        private void Select(SlotDef slot)
        {
            selectedSlot = slot;
            RefreshTiles();
            RefreshDetails();
            RefreshCatalog();
            Focus();
        }

        // ------------------------------------------------------------------ details

        private void RefreshDetails()
        {
            details.Children.Clear();
            attributeHost = null;
            if (selectedSlot == null)
            {
                details.Children.Add(CardHeader("Module", "Select a slot on the ship to plan its module and engineering"));
                return;
            }

            var mount = build[selectedSlot];
            details.Children.Add(Kit.Dim(selectedSlot.Label, 12));
            if (mount == null)
            {
                details.Children.Add(H("Empty slot"));
                details.Children.Add(Kit.Dim("Drag a module here from the list, or double-click one."));
                return;
            }

            var module = mount.Module;
            details.Children.Add(T(module.DisplayName, 19, Look.Text, FontWeight.SemiBold));
            details.Children.Add(Hz(8, Chip(Price(module), Look.WarnSoft, Look.Warn, 12), Kit.Dim($"class {module.Class}{module.Rating}" + (module.Has("mass") ? $" · {module["mass"]:0.##} t" : "") + (module.Has("power") ? $" · {module["power"]:0.##} MW" : ""), 11.5)));
            var powered = new ToggleSwitch { IsChecked = mount.Enabled, OnContent = "Powered", OffContent = "Off" };
            powered.IsCheckedChanged += (s, e) =>
            {
                mount.Enabled = powered.IsChecked == true;
                build.RaiseChanged();
            };
            var row = Hz(10, powered);
            if (selectedSlot.Category != SlotCategory.Armour && selectedSlot.Category != SlotCategory.Standard) row.Children.Add(Btn("Remove", () => build.Fit(selectedSlot, null), BtnKind.Ghost));
            details.Children.Add(row);

            var blueprints = Engineering.BlueprintsFor(data, module).ToList();
            var specials = Engineering.SpecialsFor(data, module).ToList();
            details.Children.Add(H("Engineering", 15));
            if (blueprints.Count == 0 && specials.Count == 0) details.Children.Add(Kit.Dim("This module can't be engineered."));
            if (blueprints.Count > 0)
            {
                var items = new List<Option> { new Option { Label = "No blueprint" } };
                items.AddRange(blueprints.Select(b => new Option { Label = b.Name, Value = b }));
                var bpBox = new ComboBox { ItemsSource = items, HorizontalAlignment = HorizontalAlignment.Stretch };
                bpBox.SelectedItem = items.FirstOrDefault(o => (o.Value as BlueprintDef)?.Key == mount.Blueprint) ?? items[0];
                bpBox.SelectionChanged += (s, e) =>
                {
                    var bp = (bpBox.SelectedItem as Option)?.Value as BlueprintDef;
                    mount.Blueprint = bp?.Key;
                    if (bp != null) mount.Grade = Math.Min(Math.Max(mount.Grade, 1), bp.MaxGrade);
                    build.RaiseChanged();
                };
                details.Children.Add(bpBox);
                if (mount.Blueprint != null && data.Blueprints.TryGetValue(mount.Blueprint, out var current))
                {
                    var grades = new Segmented(current.Grades.Keys.Select(g => (g.ToString(), "G" + g)), mount.Grade.ToString(), 12) { BoxShadow = default, Background = Look.Surface2 };
                    grades.Changed += k =>
                    {
                        mount.Grade = int.Parse(k);
                        build.RaiseChanged();
                    };
                    var rollLabel = Kit.Dim(RollText(mount.Roll), 12);
                    var slider = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(mount.Roll * 100), SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 1 };
                    slider.ValueChanged += (s, e) =>
                    {
                        mount.Roll = slider.Value / 100.0;
                        rollLabel.Text = RollText(mount.Roll);
                        keepDetails = true;
                        build.RaiseChanged();
                        keepDetails = false;
                    };
                    details.Children.Add(grades);
                    details.Children.Add(V(0, rollLabel, slider));
                }
            }

            if (specials.Count > 0)
            {
                var items = new List<Option> { new Option { Label = "No experimental effect" } };
                items.AddRange(specials.Select(sp => new Option { Label = sp.Actions.Count == 0 ? sp.Name + " (special effect)" : sp.Name, Value = sp }));
                var spBox = new ComboBox { ItemsSource = items, HorizontalAlignment = HorizontalAlignment.Stretch };
                spBox.SelectedItem = items.FirstOrDefault(o => (o.Value as SpecialDef)?.Key == mount.Special) ?? items[0];
                spBox.SelectionChanged += (s, e) =>
                {
                    mount.Special = ((spBox.SelectedItem as Option)?.Value as SpecialDef)?.Key;
                    build.RaiseChanged();
                };
                details.Children.Add(spBox);
                if (mount.Special != null && data.Specials.TryGetValue(mount.Special, out var special) && !string.IsNullOrEmpty(special.Description)) details.Children.Add(Kit.Dim(special.Description, 11.5));
            }

            details.Children.Add(Dock(Kit.Dim(mount.Blueprint != null || mount.Special != null ? "stock → engineered" : "stock values", 11), H("Module stats", 15)));
            attributeHost = new ContentControl { Content = AttributeTable(mount) };
            details.Children.Add(attributeHost);
            var mats = ModuleMaterials(mount);
            if (mats.Count > 0)
            {
                details.Children.Add(H("Materials (one roll per grade)", 15));
                details.Children.Add(MaterialsList(mats));
            }
        }

        private static string RollText(double roll)
        {
            var pct = Math.Round(roll * 100);
            return pct >= 100 ? "Roll 100% (best)" : pct <= 0 ? "Roll 0% (worst)" : $"Roll {pct:0}%";
        }

        private Control AttributeTable(Mount mount)
        {
            var list = new StackPanel { Spacing = 4 };
            var attrs = mount.Module.Props.Keys.Concat(Engineering.ModifiedAttributes(data, mount).Select(a => a == "rof" ? "fireint" : a)).Distinct()
                             .Where(a => !Hidden.Contains(a)).OrderBy(Order).ThenBy(Name).ToList();
            foreach (var a in attrs)
            {
                var baseValue = mount.Module[a];
                var value = Engineering.Value(data, mount, a);
                string change = null;
                IBrush brush = Look.Dim;
                if (Math.Abs(value - baseValue) > 1e-9)
                {
                    brush = Better(a, value, baseValue) ? Look.Good : Look.Bad;
                    change = IsResistance(a) ? $"{(value - baseValue) * 100:+0.0;-0.0} pt" : Math.Abs(baseValue) > 1e-9 ? $"{(value / baseValue - 1) * 100:+0.0;-0.0}%" : $"{value - baseValue:+0.##;-0.##}";
                }

                // engineered values show the stock value first: "stock → engineered (change)"
                var right = change == null
                    ? Hz(8, T(Format(a, value), 12.5, Look.Text, FontWeight.SemiBold, false))
                    : Hz(6, T(Format(a, baseValue), 12, Look.Dim, FontWeight.Normal, false), T("→", 12, Look.Faint, FontWeight.Normal, false), T(Format(a, value), 12.5, brush, FontWeight.SemiBold, false), T(change, 11.5, brush, FontWeight.Medium, false));
                if (change != null) ToolTip.SetTip(right, $"Stock {Format(a, baseValue)} → engineered {Format(a, value)} ({change})");
                list.Children.Add(Dock(right, T(Name(a), 12.5, Look.Dim, FontWeight.Normal, false)));
            }

            return list;
        }

        private Dictionary<string, int> ModuleMaterials(Mount mount)
        {
            var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (mount.Blueprint != null && data.Blueprints.TryGetValue(mount.Blueprint, out var bp))
                foreach (var g in bp.Grades.Where(g => g.Key <= mount.Grade))
                foreach (var c in g.Value.Components)
                    totals[c.Key] = (totals.TryGetValue(c.Key, out var n) ? n : 0) + c.Value;
            if (mount.Special != null && data.Specials.TryGetValue(mount.Special, out var sp))
                foreach (var c in sp.Components)
                    totals[c.Key] = (totals.TryGetValue(c.Key, out var n) ? n : 0) + c.Value;
            return totals;
        }

        private static Control MaterialsList(Dictionary<string, int> mats)
        {
            var p = new StackPanel { Spacing = 8 };
            var entries = Inventory.Instance.Entries();
            foreach (var kv in mats.OrderBy(k => k.Key))
            {
                var have = entries.FirstOrDefault(e => string.Equals(e.Data.Name, kv.Key, StringComparison.OrdinalIgnoreCase))?.Count;
                p.Children.Add(Meter(kv.Key, have.HasValue ? Math.Min(1, have.Value / (double)kv.Value) : 0, have.HasValue ? $"{have} / {kv.Value}" : $"? / {kv.Value}", have >= kv.Value ? (IBrush)Look.Good : Look.Warn));
            }

            return p;
        }

        // ------------------------------------------------------------------ stats

        /// <summary>Stat tile: title, gauge (filled against a scale for that stat) with the value, and a note.</summary>
        private Border Stat(string title, string value, string sub, double fill, IBrush brush = null, string tip = null, string delta = null, bool? deltaGood = null)
        {
            var titleText = T(title, 12, Look.Dim, FontWeight.Normal, false);
            titleText.HorizontalAlignment = HorizontalAlignment.Center;
            var gauge = new Gauge { Value = fill, Text = value, Fill = brush ?? Look.Accent, TextBrush = brush ?? Look.Text, Margin = new Thickness(0, 4, 0, 2) };
            var subText = sub == null ? null : T(sub, 10.5, Look.Dim, FontWeight.Normal, false);
            if (subText != null) subText.HorizontalAlignment = HorizontalAlignment.Center;
            var deltaText = delta == null ? null : T(delta, 11, deltaGood == true ? Look.Good : deltaGood == false ? Look.Bad : Look.Dim, FontWeight.SemiBold, false);
            if (deltaText != null)
            {
                deltaText.HorizontalAlignment = HorizontalAlignment.Center;
                tip = (tip ?? title) + "\nLast change: " + delta;
            }

            var card = Card(V(0, titleText, gauge, subText, deltaText), 10);
            card.Margin = new Thickness(0, 0, 10, 0);
            if (tip == null && sub != null) tip = title + ": " + value + "\n" + sub;
            if (tip != null) ToolTip.SetTip(card, tip);
            return card;
        }

        private static double Fill(double value, double max) => max <= 0 ? 0 : Math.Max(0, Math.Min(1, value / max));

        private void RefreshStats()
        {
            var s = ShipStats.Compute(build);
            var prev = lastStatsShip == build.Ship.Key ? lastStats : null;
            lastStats = s;
            lastStatsShip = build.Ship.Key;
            stats.Children.Clear();

            // what the last change did, under each gauge
            (string, bool?) D(Func<ShipStats, double> f, string unit, string fmt = "0.0", bool higherBetter = true)
            {
                if (prev == null) return (null, null);
                var d = f(s) - f(prev);
                var text = d.ToString(fmt);
                if (Math.Abs(d) < 1e-9 || double.TryParse(text, out var shown) && shown == 0) return (null, null);
                return ($"{(d > 0 ? "▲ +" : "▼ ")}{text}{unit}", higherBetter ? d > 0 : d < 0);
            }

            var dJump = D(x => x.JumpUnladen, " ly");
            var dMass = D(x => x.UnladenMass, " t", "0.0", false);
            var dPower = D(x => x.PowerDeployed, " MW", "0.00", false);
            var dShield = D(x => x.ShieldStrength, " MJ", "0");
            var dArmour = D(x => x.Armour, "", "0");
            var dSpeed = D(x => x.Speed, " m/s", "0");
            var dHeat = D(x => x.HeatEfficiency, "", "0.00", false);
            var dCargo = D(x => x.CargoCapacity, " t", "0");
            var dDps = D(x => x.WeaponsDps, " dps", "0");
            var dCost = D(x => x.Cost, " cr", "N0", false);
            stats.Children.Add(Stat("Jump range", s.HasFsd ? $"{s.JumpUnladen:0.0} ly" : "—", s.HasFsd ? $"laden {s.JumpLaden:0.0} · max {s.JumpMax:0.0}" : "no FSD", Fill(s.JumpUnladen, 80), Look.AccentText,
                "Gauge: 0–80 ly. Unladen = full fuel, no cargo. Laden = full fuel + full cargo. Max = only enough fuel for one jump." + (s.JumpBoost > 0 ? $"\nIncludes Guardian FSD booster +{s.JumpBoost:0.00} ly." : "") + (s.HasFsd ? $"\nTank range {s.TotalRangeUnladen:0} ly · optimal mass {s.OptimalMass:0.0} t" : ""), delta: dJump.Item1, deltaGood: dJump.Item2));
            stats.Children.Add(Stat("Mass", $"{s.UnladenMass:0} t", $"laden {s.LadenMass:0} t", s.HasFsd && s.OptimalMass > 0 ? Fill(s.UnladenMass, s.OptimalMass) : Fill(s.UnladenMass, s.LadenMass),
                s.HasFsd && s.UnladenMass > s.OptimalMass ? (IBrush)Look.Warn : Look.Info, "Gauge: unladen mass against the FSD's optimal mass (the lower, the further you jump).", delta: dMass.Item1, deltaGood: dMass.Item2));
            var powerOk = s.PowerRetracted <= s.PowerGenerated;
            var deployedOk = s.PowerDeployed <= s.PowerGenerated;
            var load = s.PowerGenerated > 0 ? s.PowerDeployed / s.PowerGenerated : 0;
            stats.Children.Add(Stat("Power", $"{load * 100:0}%", $"{s.PowerDeployed:0.0} / {s.PowerGenerated:0.0} MW", load, !powerOk ? Look.Bad : !deployedOk ? Look.Warn : Look.Good,
                $"Deployed draw {s.PowerDeployed:0.00} MW of {s.PowerGenerated:0.00} MW (retracted {s.PowerRetracted:0.00} MW). Over 100% = modules switch off.", delta: dPower.Item1, deltaGood: dPower.Item2));
            stats.Children.Add(Stat("Shields", s.HasShield ? $"{s.ShieldStrength:0} MJ" : "—", s.HasShield ? $"boost +{s.ShieldBoost * 100:0}%" : "no shield generator", Fill(s.ShieldStrength, 1500), Look.Info, "Gauge: 0–1,500 MJ raw shield strength (resistances not included).", delta: dShield.Item1, deltaGood: dShield.Item2));
            stats.Children.Add(Stat("Armour", $"{s.Armour:0}", s.ModuleProtection > 0 ? $"protection {s.ModuleProtection:0}" : "hull + reinforcement", Fill(s.Armour, 4000), Look.Purple, "Gauge: 0–4,000 armour.", delta: dArmour.Item1, deltaGood: dArmour.Item2));
            stats.Children.Add(Stat("Speed", s.HasThrusters ? $"{s.Speed:0}" : "—", s.HasThrusters ? $"m/s · boost {s.Boost:0}" : "no thrusters", Fill(s.Speed, 500), Look.AccentText, "Gauge: 0–500 m/s top speed (unladen).", delta: dSpeed.Item1, deltaGood: dSpeed.Item2));
            stats.Children.Add(Stat("Heat", s.HasPowerPlant ? $"{s.HeatEfficiency:0.00}" : "—", $"idle ≈ {s.IdleHeat:0.0}", Fill(s.HeatEfficiency, 1.3), s.HeatEfficiency <= 0.4 ? (IBrush)Look.Good : s.HeatEfficiency <= 0.7 ? Look.Warn : Look.Bad,
                "Power plant heat efficiency: lower runs cooler (gauge 0–1.3).", delta: dHeat.Item1, deltaGood: dHeat.Item2));
            stats.Children.Add(Stat("Cargo", $"{s.CargoCapacity:0} t", $"fuel {s.FuelCapacity:0.#} t" + (s.Passengers > 0 ? $" · {s.Passengers:0} pax" : ""), Fill(s.CargoCapacity, 800), Look.Second, "Gauge: 0–800 t cargo capacity.", delta: dCargo.Item1, deltaGood: dCargo.Item2));
            if (s.WeaponsDps > 0) stats.Children.Add(Stat("Weapons", $"{s.WeaponsDps:0}", "dps (approx.)", Fill(s.WeaponsDps, 600), Look.Bad, "Gauge: 0–600 dps.", delta: dDps.Item1, deltaGood: dDps.Item2));
            stats.Children.Add(Stat("Cost", ShortCr(s.Cost), "hull + modules", Fill(s.Cost, 1_000_000_000), Look.Warn, "Gauge: 0–1 billion cr.", delta: dCost.Item1, deltaGood: dCost.Item2));
            if (s.Warnings.Count > 0) Status("⚠ " + string.Join("   ⚠ ", s.Warnings));

            buildMaterials.Children.Clear();
            var mats = ShipStats.Materials(build);
            if (mats.Count == 0) buildMaterials.Children.Add(Kit.Dim("No engineering planned yet."));
            else
            {
                buildMaterials.Children.Add(Kit.Dim("One roll of each grade up to the planned grade, plus experimentals. Higher grades usually need several rolls.", 11.5));
                buildMaterials.Children.Add(MaterialsList(mats));
            }
        }

        // ------------------------------------------------------------------ attributes

        internal static readonly HashSet<string> Hidden = new HashSet<string>
        {
            "cost", "rof", "id", "edID", "eddbID", "class", "fuelmul", "fuelpower", "passive", "minmulacceleration", "optmulacceleration",
            "maxmulacceleration", "minmulrotation", "optmulrotation", "maxmulrotation", "roundspershot", "breachmin", "breachmax", "breachdmg"
        };

        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["mass"] = "Mass (t)", ["power"] = "Power draw (MW)", ["pgen"] = "Power capacity (MW)", ["eff"] = "Heat efficiency",
            ["optmass"] = "Optimal mass (t)", ["minmass"] = "Min mass (t)", ["maxmass"] = "Max mass (t)", ["maxfuel"] = "Max fuel/jump (t)",
            ["integrity"] = "Integrity", ["boot"] = "Boot time (s)", ["thermload"] = "Thermal load", ["damage"] = "Damage",
            ["fireint"] = "Fire interval (s)", ["range"] = "Range (m)", ["shotspeed"] = "Shot speed (m/s)", ["clip"] = "Clip size",
            ["ammo"] = "Ammo", ["reload"] = "Reload (s)", ["distdraw"] = "Distributor draw", ["jitter"] = "Jitter (°)",
            ["piercing"] = "Armour piercing", ["falloff"] = "Damage falloff (m)", ["shieldboost"] = "Shield boost",
            ["kinres"] = "Kinetic resistance", ["thermres"] = "Thermal resistance", ["explres"] = "Explosive resistance",
            ["causres"] = "Caustic resistance", ["hullboost"] = "Hull boost", ["hullreinforcement"] = "Hull reinforcement",
            ["optmul"] = "Optimal multiplier", ["minmul"] = "Min multiplier", ["maxmul"] = "Max multiplier", ["regen"] = "Regen (MJ/s)",
            ["brokenregen"] = "Broken regen (MJ/s)", ["wepcap"] = "Weapons capacity (MJ)", ["weprate"] = "Weapons recharge (MW)",
            ["engcap"] = "Engines capacity (MJ)", ["engrate"] = "Engines recharge (MW)", ["syscap"] = "Systems capacity (MJ)",
            ["sysrate"] = "Systems recharge (MW)", ["fuel"] = "Fuel capacity (t)", ["cargo"] = "Cargo (t)", ["jumpboost"] = "Jump boost (ly)",
            ["shieldaddition"] = "Shield addition (MJ)", ["protection"] = "Protection", ["scanrate"] = "Scan rate", ["scantime"] = "Scan time (s)",
            ["maxangle"] = "Scan angle (°)", ["angle"] = "Angle (°)", ["facinglimit"] = "Facing limit (°)", ["proberadius"] = "Probe radius",
            ["ranget"] = "Range (ls)", ["spinup"] = "Spin-up (s)", ["burst"] = "Burst", ["burstrof"] = "Burst rate", ["minmulspeed"] = "Min speed mul",
            ["optmulspeed"] = "Optimal speed mul", ["maxmulspeed"] = "Max speed mul", ["scanrange"] = "Scan range (m)",
            ["chargetime"] = "Charge time (s)", ["passengers"] = "Passengers", ["bays"] = "Bays", ["rate"] = "Rate", ["time"] = "Time (s)",
            ["dps"] = "Damage per second", ["shieldreinforcement"] = "Shield reinforcement", ["duration"] = "Duration (s)"
        };

        internal static string Name(string a) => Names.TryGetValue(a, out var n) ? n : a;

        internal static int Order(string a)
        {
            var order = new[] { "mass", "power", "pgen", "eff", "optmass", "maxfuel", "fuel", "cargo", "damage", "fireint", "dps", "thermload", "integrity" };
            var i = Array.IndexOf(order, a);
            return i < 0 ? 100 : i;
        }

        private static bool IsResistance(string a) => a == "kinres" || a == "thermres" || a == "explres" || a == "causres";
        private static readonly HashSet<string> Percent = new HashSet<string> { "shieldboost", "hullboost", "kinres", "thermres", "explres", "causres" };

        internal static string Format(string a, double v)
        {
            if (Percent.Contains(a)) return $"{v * 100:0.0}%";
            if (Math.Abs(v) >= 1000) return v.ToString("N0", CultureInfo.CurrentCulture);
            if (Math.Abs(v) >= 100) return v.ToString("0.#", CultureInfo.CurrentCulture);
            return v.ToString("0.###", CultureInfo.CurrentCulture);
        }

        private bool Better(string a, double value, double baseValue)
        {
            if (data.Attributes.TryGetValue(a, out var def) && def.HigherBetter.HasValue) return def.HigherBetter.Value ? value > baseValue : value < baseValue;
            var lower = new[] { "mass", "power", "eff", "boot", "fireint", "thermload", "distdraw", "jitter", "reload", "scantime", "spinup", "chargetime" };
            return lower.Contains(a) ? value < baseValue : value > baseValue;
        }
    }
}
