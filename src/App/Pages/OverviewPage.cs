using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Models;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>One tile on the Overview, as saved in toolbox-ui.json.</summary>
    public class TileDef
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Kind { get; set; }
        public int W { get; set; } = 3;      // columns of 12
        public int H { get; set; } = 1;      // rows of ~170 px
        public string Option { get; set; }
    }

    /// <summary>
    /// Customisable home dashboard. The gear menu adds tiles (grouped by what you're doing), each tile's own menu
    /// changes what it shows and its size, tiles can be dragged into place, and the lock keeps the layout fixed.
    /// </summary>
    public class OverviewPage : Page
    {
        public const double Unit = 170, Gap = 18;

        private readonly TileGrid grid = new TileGrid();
        private readonly StackPanel tools;
        private readonly Tap lockBtn;
        private readonly List<(TileDef Def, Tile Tile)> live = new List<(TileDef, Tile)>();
        private Border editBanner;

        public override string Title => "Overview";
        public override Control Tools => tools;

        public override string Subtitle
        {
            get
            {
                var c = CommanderTracker.Instance;
                var where = c.Station != null ? $"Docked at {c.Station}, {c.System}" : c.System != null ? "In " + c.System : "Waiting for the game";
                return $"{DateTime.Now:dddd, d MMMM}   ·   {where}";
            }
        }

        private static List<TileDef> Defs
        {
            get
            {
                if (Look.Current.Overview == null || Look.Current.Overview.Count == 0) Look.Current.Overview = Defaults();
                return Look.Current.Overview;
            }
        }

        private static bool Locked => Look.Current.OverviewLocked;

        public static List<TileDef> Defaults() => new List<TileDef>
        {
            new TileDef { Kind = "stat", Option = "credits", W = 3 },
            new TileDef { Kind = "stat", Option = "earned_week", W = 3 },
            new TileDef { Kind = "stat", Option = "jumps_week", W = 3 },
            new TileDef { Kind = "stat", Option = "unsold", W = 3 },
            new TileDef { Kind = "activity", Option = "earned", W = 8, H = 2 },
            new TileDef { Kind = "commander", W = 4, H = 2 },
            new TileDef { Kind = "materials", W = 4, H = 2 },
            new TileDef { Kind = "route", W = 4, H = 2 },
            new TileDef { Kind = "system", W = 4, H = 2 },
        };

        public OverviewPage()
        {
            lockBtn = Icon("🔒", "Lock / unlock the layout", ToggleLock);
            var gear = Icon("⚙", "Add tiles and customise the Overview", () => { });
            gear.Click += () => GearMenu().ShowAt(gear);
            tools = Hz(10, lockBtn, gear);
            editBanner = new Border
            {
                Background = Look.AccentSoft, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10), Margin = new Thickness(0, 0, 0, 14),
                Child = Dock(Btn("Done, lock layout", ToggleLock, BtnKind.Primary), T("Editing the Overview: drag a tile by ⠿ to move it, use each tile's ⋯ menu to change what it shows or its size, ⚙ adds tiles.", 12.5, Look.AccentText, FontWeight.Medium))
            };
            Content = Scroll(V(0, editBanner, grid, new Border { Height = 8 }));
            Build();
            // countdown tiles tick every second
            var clock = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += (s, e) =>
            {
                if (!IsVisible) return;
                foreach (var (def, tile) in live.Where(x => (x.Def.Option ?? "").EndsWith("_jump")).ToList())
                {
                    try { tile.Refresh(); }
                    catch { }
                }
            };
            clock.Start();
            Live(RefreshAll, f => PickupTracker.Instance.Changed += f, f => CommanderTracker.Instance.Changed += f, f => Inventory.Instance.Changed += f, f => LiveJournal.Instance.Changed += f,
                f => CarrierData.Instance.Changed += f, f => MarketData.Instance.Changed += f, f => CodexData.Instance.Changed += f, f => GameStatistics.Instance.Changed += f, f => LocalSystem.Instance.Changed += f, f => MissionTracker.Instance.Changed += f);
        }

        private void Save() => Look.Save();

        private void ToggleLock()
        {
            Look.Current.OverviewLocked = !Look.Current.OverviewLocked;
            Save();
            Build();
            RefreshAll();
        }

        private void Build()
        {
            grid.Children.Clear();
            live.Clear();
            editBanner.IsVisible = !Locked;
            ((TextBlock)lockBtn.Child).Text = Locked ? "🔒" : "🔓";
            ToolTip.SetTip(lockBtn, Locked ? "Layout locked: click to edit tiles" : "Editing: click to lock the layout");
            foreach (var def in Defs)
            {
                var tile = Tiles.Create(def);
                live.Add((def, tile));
                var host = Host(def, tile);
                TileGrid.SetDef(host, def);
                grid.Children.Add(host);
            }
        }

        public void Rebuild()
        {
            Build();
            RefreshAll();
        }

        private void RefreshAll()
        {
            foreach (var (def, tile) in live.ToList())
            {
                try
                {
                    tile.Refresh();
                }
                catch (Exception ex)
                {
                    App.Log("Overview tile " + def.Kind + ": " + ex.Message);
                }
            }

            NotifyHeader();
        }

        // ------------------------------------------------------------------ tile chrome

        private Control Host(TileDef def, Tile tile)
        {
            var card = tile.View;
            card.ClipToBounds = true;
            // content taller than the tile scrolls inside it
            if (!(tile is StatTile) && card.Child is Control inner && !(inner is ScrollViewer))
            {
                card.Child = null;
                inner.Margin = new Thickness(0, 0, 8, 0);
                card.Child = new ScrollViewer { Content = inner, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            }

            if (Locked) return card;

            var g = new Grid();
            g.Children.Add(card);
            var handle = new Border { Child = T("⠿", 16, Look.Dim, FontWeight.Normal, false), Padding = new Thickness(8, 2), Background = Look.Surface2, CornerRadius = new CornerRadius(8), Cursor = new Cursor(StandardCursorType.SizeAll) };
            ToolTip.SetTip(handle, "Drag to move");
            var more = Icon("⋯", "What this tile shows, size, remove", () => { }, 28);
            more.Click += () => TileMenu(def, tile).ShowAt(more);
            var bar = Hz(6, handle, more);
            // number tiles: top right (their text is on the left); panels: top centre (their buttons are on the right)
            bar.HorizontalAlignment = tile is StatTile ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            bar.VerticalAlignment = VerticalAlignment.Top;
            bar.Margin = tile is StatTile ? new Thickness(0, 8, 8, 0) : new Thickness(0, 6, 0, 0);
            g.Children.Add(bar);
            var outline = new Border { BorderBrush = Look.Accent, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(22), IsHitTestVisible = false, Opacity = 0.55 };
            g.Children.Add(outline);

            // drag to reorder
            Point? start = null;
            handle.PointerPressed += (s, e) =>
            {
                start = e.GetPosition(grid);
                e.Pointer.Capture(handle);
                g.ZIndex = 10;
                g.Opacity = 0.85;
            };
            handle.PointerMoved += (s, e) =>
            {
                if (start == null) return;
                var p = e.GetPosition(grid);
                g.RenderTransform = new TranslateTransform(p.X - start.Value.X, p.Y - start.Value.Y);
            };
            handle.PointerReleased += (s, e) =>
            {
                if (start == null) return;
                var p = e.GetPosition(grid);
                start = null;
                e.Pointer.Capture(null);
                g.RenderTransform = null;
                g.ZIndex = 0;
                g.Opacity = 1;
                var target = grid.Children.FirstOrDefault(c => c != g && c.Bounds.Contains(p));
                if (target == null) return;
                var to = TileGrid.GetDef(target);
                var list = Defs;
                var from = list.IndexOf(def);
                var idx = list.IndexOf(to);
                if (from < 0 || idx < 0) return;
                list.RemoveAt(from);
                list.Insert(idx, def);
                Save();
                Build();
                RefreshAll();
            };
            return g;
        }

        private MenuFlyout TileMenu(TileDef def, Tile tile)
        {
            var m = new MenuFlyout();
            var info = Tiles.Catalog.FirstOrDefault(c => c.Kind == def.Kind);
            if (tile.Options.Count > 0)
            {
                var show = new MenuItem { Header = "Shows" };
                foreach (var (key, label) in tile.Options)
                {
                    var k = key;
                    show.Items.Add(new MenuItem { Header = (def.Option == key ? "✓ " : "    ") + label, Command = new Cmd(() => { def.Option = k; Save(); Build(); RefreshAll(); }) });
                }

                m.Items.Add(show);
            }

            var width = new MenuItem { Header = "Width" };
            foreach (var (w, label) in new[] { (3, "Quarter"), (4, "Third"), (6, "Half"), (8, "Two thirds"), (12, "Full width") })
            {
                var ww = w;
                width.Items.Add(new MenuItem { Header = (def.W == w ? "✓ " : "    ") + label, Command = new Cmd(() => { def.W = ww; Save(); Build(); RefreshAll(); }) });
            }

            var height = new MenuItem { Header = "Height" };
            foreach (var (h, label) in new[] { (1, "Small"), (2, "Medium"), (3, "Tall"), (4, "Very tall") })
            {
                var hh = h;
                height.Items.Add(new MenuItem { Header = (def.H == h ? "✓ " : "    ") + label, Command = new Cmd(() => { def.H = hh; Save(); Build(); RefreshAll(); }) });
            }

            m.Items.Add(width);
            m.Items.Add(height);
            m.Items.Add(new MenuItem { Header = "Move to start", Command = new Cmd(() => Move(def, int.MinValue)) });
            m.Items.Add(new MenuItem { Header = "Move left", Command = new Cmd(() => Move(def, -1)) });
            m.Items.Add(new MenuItem { Header = "Move right", Command = new Cmd(() => Move(def, 1)) });
            m.Items.Add(new MenuItem { Header = "Duplicate", Command = new Cmd(() => { Defs.Insert(Defs.IndexOf(def) + 1, new TileDef { Kind = def.Kind, Option = def.Option, W = def.W, H = def.H }); Save(); Build(); RefreshAll(); }) });
            m.Items.Add(new Separator());
            m.Items.Add(new MenuItem { Header = "Remove " + (info?.Name ?? "tile"), Command = new Cmd(() => { Defs.Remove(def); Save(); Build(); RefreshAll(); }) });
            return m;
        }

        private void Move(TileDef def, int by)
        {
            var list = Defs;
            var i = list.IndexOf(def);
            var j = by == int.MinValue ? 0 : Math.Max(0, Math.Min(list.Count - 1, i + by));
            if (i < 0 || i == j) return;
            list.RemoveAt(i);
            list.Insert(j, def);
            Save();
            Build();
            RefreshAll();
        }

        private MenuFlyout GearMenu()
        {
            var m = new MenuFlyout();
            foreach (var group in Tiles.Catalog.GroupBy(c => c.Group))
            {
                var g = new MenuItem { Header = "Add: " + group.Key };
                foreach (var c in group)
                {
                    var entry = c;
                    if (c.Options.Count > 0 && c.Kind == "stat")
                    {
                        // one entry per monitored value
                        foreach (var (key, label) in c.Options.Where(o => Tiles.StatGroup(o.Key) == group.Key))
                        {
                            var k = key;
                            g.Items.Add(new MenuItem { Header = label, Command = new Cmd(() => Add(new TileDef { Kind = "stat", Option = k, W = 3, H = 1 })) });
                        }

                        continue;
                    }

                    var head = V(1, T(c.Name, 13.5, Look.Text, FontWeight.SemiBold, false), T(c.Description, 11.5, Look.Dim, FontWeight.Normal, false));
                    var item = new MenuItem { Header = head, Command = new Cmd(() => Add(new TileDef { Kind = entry.Kind, Option = entry.Default ?? entry.Options.FirstOrDefault().Key, W = entry.W, H = entry.H })) };
                    g.Items.Add(item);
                }

                if (g.Items.Count > 0) m.Items.Add(g);
            }

            m.Items.Add(new Separator());
            m.Items.Add(new MenuItem { Header = Locked ? "Unlock layout (edit tiles)" : "Lock layout", Command = new Cmd(ToggleLock) });
            m.Items.Add(new MenuItem { Header = "Reset to the default layout", Command = new Cmd(() => { Look.Current.Overview = Defaults(); Save(); Build(); RefreshAll(); }) });
            return m;
        }

        private void Add(TileDef def)
        {
            Defs.Add(def);
            Save();
            Build();
            RefreshAll();
            if (Content is ScrollViewer sv) Avalonia.Threading.Dispatcher.UIThread.Post(() => sv.ScrollToEnd(), Avalonia.Threading.DispatcherPriority.Background);
        }

        private class Cmd : System.Windows.Input.ICommand
        {
            private readonly Action run;
            public Cmd(Action run) => this.run = run;
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object p) => true;
            public void Execute(object p) => run();
        }
    }

    /// <summary>12-column layout: each tile takes W columns and H rows, placed in order into the first free spot.</summary>
    public class TileGrid : Panel
    {
        public static readonly AttachedProperty<TileDef> DefProperty = AvaloniaProperty.RegisterAttached<TileGrid, Control, TileDef>("Def");
        public static void SetDef(Control c, TileDef d) => c.SetValue(DefProperty, d);
        public static TileDef GetDef(Control c) => c.GetValue(DefProperty);

        private readonly List<Rect> slots = new List<Rect>();

        private double Place(double width)
        {
            slots.Clear();
            var colW = (width - OverviewPage.Gap * 11) / 12;
            var used = new List<bool[]>();
            bool Free(int r, int c, int w, int h)
            {
                for (var y = r; y < r + h; y++)
                {
                    while (used.Count <= y) used.Add(new bool[12]);
                    for (var x = c; x < c + w; x++)
                        if (used[y][x]) return false;
                }

                return true;
            }

            var bottom = 0.0;
            foreach (var child in Children)
            {
                var d = GetDef(child) ?? new TileDef();
                var w = Math.Max(1, Math.Min(12, d.W));
                var h = Math.Max(1, Math.Min(6, d.H));
                int row = 0, col = 0;
                for (var found = false; !found; row++)
                {
                    for (col = 0; col + w <= 12; col++)
                        if (Free(row, col, w, h)) { found = true; break; }
                    if (found) break;
                }

                for (var y = row; y < row + h; y++)
                    for (var x = col; x < col + w; x++)
                        used[y][x] = true;
                var rect = new Rect(col * (colW + OverviewPage.Gap), row * (OverviewPage.Unit + OverviewPage.Gap), w * colW + (w - 1) * OverviewPage.Gap, h * OverviewPage.Unit + (h - 1) * OverviewPage.Gap);
                slots.Add(rect);
                bottom = Math.Max(bottom, rect.Bottom);
            }

            return bottom;
        }

        protected override Size MeasureOverride(Size available)
        {
            var width = double.IsInfinity(available.Width) ? 1200 : available.Width;
            var height = Place(width);
            for (var i = 0; i < Children.Count; i++) Children[i].Measure(slots[i].Size);
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Place(final.Width);
            for (var i = 0; i < Children.Count; i++) Children[i].Arrange(slots[i]);
            return final;
        }
    }

    // ====================================================================== tiles

    public abstract class Tile
    {
        public Border View { get; protected set; }
        public TileDef Def { get; set; }
        public virtual List<(string Key, string Label)> Options => new List<(string, string)>();
        public abstract void Refresh();
        public virtual void Setup() { }
        protected double Height => Def.H * OverviewPage.Unit + (Def.H - 1) * OverviewPage.Gap;
    }

    public class TileInfo
    {
        public string Kind, Name, Description, Group;
        public int W = 4, H = 2;
        public string Default;
        public List<(string Key, string Label)> Options = new List<(string, string)>();
    }

    public static class Tiles
    {
        public static readonly List<(string Key, string Label, string Group)> StatMetrics = new List<(string, string, string)>
        {
            ("credits", "Credits", "Commander"),
            ("fuel", "Fuel in tank (live)", "Commander"),
            ("cargo_now", "Cargo on board (live)", "Commander"),
            ("life_time", "Time played (lifetime)", "Commander"),
            ("life_distance", "Distance travelled (lifetime)", "Commander"),
            ("life_kills", "Kills (lifetime)", "Commander"),
            ("life_systems", "Systems visited (lifetime)", "Commander"),
            ("earned_week", "Earned this week", "Activity"),
            ("earned_today", "Earned today", "Activity"),
            ("jumps_week", "Jumps this week", "Activity"),
            ("jumps_today", "Jumps today", "Activity"),
            ("distance_week", "Distance this week", "Activity"),
            ("unsold", "Unsold data on board", "Exploration"),
            ("unsold_carto", "Unsold cartographics", "Exploration"),
            ("unsold_exo", "Unsold exobiology", "Exploration"),
            ("system_scan", "System discovery (FSS %)", "Exploration"),
            ("system_bio", "Exobiology in this system", "Exploration"),
            ("scans_week", "Bodies scanned this week", "Exploration"),
            ("exo_week", "Bio samples this week", "Exploration"),
            ("codex_week", "Codex finds this week", "Exploration"),
            ("fc_fuel", "Tritium in tank", "Fleet carrier"),
            ("fc_storage", "Tritium in storage", "Fleet carrier"),
            ("fc_jump", "Next jump / countdown", "Fleet carrier"),
            ("fc_location", "Location", "Fleet carrier"),
            ("fc_capacity", "Capacity used", "Fleet carrier"),
            ("fc_balance", "Balance", "Fleet carrier"),
            ("sq_fuel", "Tritium in tank", "Squadron carrier"),
            ("sq_storage", "Tritium in storage", "Squadron carrier"),
            ("sq_jump", "Next jump / countdown", "Squadron carrier"),
            ("sq_location", "Location", "Squadron carrier"),
            ("sq_capacity", "Capacity used", "Squadron carrier"),
            ("cargo", "Ship cargo", "Trade"),
            ("market_hold", "Value of my cargo here", "Trade"),
            ("mining_tons", "Mining: refined this session", "Mining"),
            ("mining_rate", "Mining: tons per hour", "Mining"),
            ("mining_week", "Mining: tons this week", "Mining"),
            ("shopping", "Shopping list progress", "Engineering"),
            ("craftable", "Blueprints craftable now", "Engineering"),
            ("engineers", "Engineers unlocked", "Engineering"),
            ("raw_fill", "Raw materials storage", "Engineering"),
            ("odyssey_fill", "Ship locker (Odyssey)", "Engineering"),
        };

        public static string StatGroup(string key) => StatMetrics.FirstOrDefault(m => m.Key == key).Group;

        public static readonly List<TileInfo> Catalog = new List<TileInfo>
        {
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "One value to keep an eye on", Group = "Activity", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "", Group = "Exploration", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "", Group = "Fleet carrier", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "", Group = "Squadron carrier", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "", Group = "Trade", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "", Group = "Mining", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "", Group = "Engineering", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "stat", Name = "Number tile", Description = "", Group = "Commander", W = 3, H = 1, Options = StatMetrics.Select(m => (m.Key, m.Label)).ToList() },
            new TileInfo { Kind = "activity", Name = "Activity chart", Description = "Earnings, jumps, scans, bio or mining per day", Group = "Activity", W = 8, H = 2, Options = ActivityTile.Metrics },
            new TileInfo { Kind = "system", Name = "This system", Description = "Bodies, value, signals", Group = "Exploration", W = 4, H = 2 },
            new TileInfo { Kind = "exobio", Name = "Exobiology here", Description = "Bodies with life, species and value, first footfall", Group = "Exploration", W = 4, H = 2 },
            new TileInfo { Kind = "route", Name = "Route", Description = "Jumps left, scoopable stars", Group = "Exploration", W = 4, H = 2 },
            new TileInfo { Kind = "codex", Name = "Codex finds", Description = "Your latest Codex entries", Group = "Exploration", W = 4, H = 2 },
            new TileInfo { Kind = "carrier", Name = "Fleet carrier panel", Description = "Fuel, location, next jump, storage", Group = "Fleet carrier", W = 4, H = 2, Default = "fleet", Options = new List<(string, string)> { ("fleet", "Fleet carrier"), ("squadron", "Squadron carrier") } },
            new TileInfo { Kind = "carrier", Name = "Squadron carrier panel", Description = "Fuel, location, next jump, storage", Group = "Squadron carrier", W = 4, H = 2, Default = "squadron", Options = new List<(string, string)> { ("fleet", "Fleet carrier"), ("squadron", "Squadron carrier") } },
            new TileInfo { Kind = "market", Name = "Docked market", Description = "Best prices here, what your cargo is worth", Group = "Trade", W = 4, H = 2 },
            new TileInfo { Kind = "mining", Name = "Mining session", Description = "Rocks, refined tons, rate", Group = "Mining", W = 4, H = 2 },
            new TileInfo { Kind = "materials", Name = "Materials", Description = "Storage fill and shopping list", Group = "Engineering", W = 4, H = 2 },
            new TileInfo { Kind = "collected", Name = "Collected this session", Description = "Materials and cargo picked up since loading the game, and what you have in storage", Group = "Engineering", W = 4, H = 2 },
            new TileInfo { Kind = "shopping", Name = "Shopping list", Description = "What you still need", Group = "Engineering", W = 4, H = 2 },
            new TileInfo { Kind = "missions", Name = "Missions", Description = "Active missions, rewards, expiry, massacre kills", Group = "Commander", W = 4, H = 2 },
            new TileInfo { Kind = "cg", Name = "Community goals", Description = "Running goals, your contribution and tier", Group = "Commander", W = 4, H = 2 },
            new TileInfo { Kind = "commander", Name = "Commander", Description = "Ship, location, ranks", Group = "Commander", W = 4, H = 2 },
        };

        public static Tile Create(TileDef d)
        {
            Tile t;
            switch (d.Kind)
            {
                case "stat": t = new StatTile(); break;
                case "activity": t = new ActivityTile(); break;
                case "commander": t = new CommanderTile(); break;
                case "materials": t = new MaterialsTile(); break;
                case "route": t = new RouteTile(); break;
                case "system": t = new SystemTile(); break;
                case "exobio": t = new ExobioTile(); break;
                case "codex": t = new CodexTile(); break;
                case "carrier": t = new CarrierTile(); break;
                case "market": t = new MarketTile(); break;
                case "mining": t = new MiningTile(); break;
                case "shopping": t = new ShoppingTile(); break;
                case "collected": t = new CollectedTile(); break;
                case "missions": t = new MissionsTile(); break;
                case "cg": t = new GoalsTile(); break;
                default: t = new StatTile(); break;
            }

            t.Def = d;
            t.Setup();
            return t;
        }
    }

    /// <summary>A card with a header and a body panel that tiles fill on refresh.</summary>
    public abstract class TileBase : Tile
    {
        protected readonly StackPanel Body = new StackPanel { Spacing = 8 };
        protected abstract string Header { get; }
        protected virtual string Sub => null;
        protected virtual Control HeaderRight => null;

        public override void Setup()
        {
            View = Card(V(12, CardHeader(Header, Sub, HeaderRight), Body), 20);
        }
    }

    // ---------------------------------------------------------------- number tile

    public class StatTile : Tile
    {
        private TextBlock value, note;
        private Border delta;
        private readonly Sparkline spark = new Sparkline();
        private TextBlock label;
        public override List<(string Key, string Label)> Options => Tiles.StatMetrics.Select(m => (m.Key, m.Label)).ToList();

        public override void Setup()
        {
            value = Big("—");
            delta = Chip("", Look.GoodSoft, Look.Good);
            delta.IsVisible = false;
            note = Kit.Dim("", 12);
            note.TextWrapping = TextWrapping.Wrap;
            label = T("", 13, Look.Dim, FontWeight.Medium, false);
            View = Card(V(6, label, Hz(10, value, delta), note, spark), 20);
        }

        private void Ensure()
        {
        }

        public override void Refresh()
        {
            Ensure();
            var key = Def.Option ?? "credits";
            var renamed = new Dictionary<string, string> { ["carrier_fuel"] = "fc_fuel", ["carrier_storage"] = "fc_storage", ["carrier_balance"] = "fc_balance", ["carrier_jump"] = "fc_jump", ["squadron_fuel"] = "sq_fuel" };
            if (renamed.TryGetValue(key, out var nk)) key = Def.Option = nk;
            value.FontSize = 30;
            label.Text = Tiles.StatMetrics.FirstOrDefault(m => m.Key == key).Label ?? key;
            spark.IsVisible = false;
            delta.IsVisible = false;
            var c = CommanderTracker.Instance;
            var days = c.LastDays(14);
            var week = days.Skip(7).ToList();
            var prev = days.Take(7).ToList();
            var today = days.Last();
            double Pct(double now, double before) => before <= 0 ? double.NaN : (now - before) / before * 100;
            void Spark(Func<DayStats, double> f)
            {
                spark.Set(days.Select(f));
                spark.IsVisible = Def.H >= 1;
            }

            var lj = LiveJournal.Instance;
            switch (key)
            {
                case "credits":
                    value.Text = c.Credits.HasValue ? ShortCr(c.Credits.Value) : "—";
                    note.Text = c.ShipValue > 0 ? $"{c.Ship} worth {ShortCr(c.ShipValue)}" : c.Ship ?? "Start the game to read your balance";
                    break;
                case "fuel":
                {
                    var st = lj.Status;
                    value.Text = st?.FuelMain != null ? $"{st.FuelMain:0.0} t" : "—";
                    note.Text = st?.FuelMain == null ? "Shows while you fly" : (c.FuelCapacity > 0 ? $"of {c.FuelCapacity:0} t · {st.FuelMain / c.FuelCapacity * 100:0}%" : "in the main tank") + (st.FuelReservoir != null ? $" · reservoir {st.FuelReservoir:0.00} t" : "");
                    break;
                }

                case "cargo_now":
                {
                    var st = lj.Status;
                    value.Text = st?.Cargo != null ? $"{st.Cargo:0} t" : "—";
                    note.Text = st?.Cargo == null ? "Shows while you fly" : "in your hold right now";
                    break;
                }
                case "life_time":
                case "life_distance":
                case "life_kills":
                case "life_systems":
                    {
                        var gs = GameStatistics.Instance;
                        long G(string sec, string k) => gs.Get(sec, k);
                        if (gs.Latest == null)
                        {
                            value.Text = "—";
                            note.Text = "Start the game once";
                            break;
                        }

                        if (key == "life_time")
                        {
                            value.Text = $"{G("Exploration", "Time_Played") / 3600:N0} h";
                            note.Text = "in game, from the game's statistics";
                        }
                        else if (key == "life_distance")
                        {
                            value.Text = $"{G("Exploration", "Total_Hyperspace_Distance"):N0} ly";
                            note.Text = $"{G("Exploration", "Total_Hyperspace_Jumps"):N0} jumps";
                        }
                        else if (key == "life_kills")
                        {
                            value.Text = (G("Combat", "Bounties_Claimed") + G("Combat", "Combat_Bonds") + G("Combat", "Assassinations") + G("Combat", "Skimmers_Killed") + G("Combat", "OnFoot_Combat_Bonds")).ToString("N0");
                            note.Text = $"{G("TG_ENCOUNTERS", "TG_ENCOUNTER_KILLED"):N0} Thargoids";
                        }
                        else
                        {
                            value.Text = G("Exploration", "Systems_Visited").ToString("N0");
                            note.Text = $"furthest {G("Exploration", "Greatest_Distance_From_Start"):N0} ly from start";
                        }

                        break;
                    }

                case "earned_week":
                    value.Text = ShortCr(week.Sum(d => d.Earned));
                    SetDelta(delta, Pct(week.Sum(d => d.Earned), prev.Sum(d => d.Earned)));
                    note.Text = "vs previous 7 days";
                    Spark(d => d.Earned);
                    break;
                case "earned_today":
                    value.Text = ShortCr(today.Earned);
                    note.Text = $"exo {ShortCr(today.ExoSold)} · exploration {ShortCr(today.ExplorationSold)} · market {ShortCr(today.MarketSold)}";
                    break;
                case "jumps_week":
                    value.Text = week.Sum(d => d.Jumps).ToString("N0");
                    SetDelta(delta, Pct(week.Sum(d => d.Jumps), prev.Sum(d => d.Jumps)));
                    note.Text = $"{week.Sum(d => d.Distance):N0} ly travelled";
                    Spark(d => d.Jumps);
                    break;
                case "jumps_today":
                    value.Text = today.Jumps.ToString("N0");
                    note.Text = $"{today.Distance:N0} ly today";
                    break;
                case "distance_week":
                    value.Text = $"{week.Sum(d => d.Distance):N0} ly";
                    note.Text = $"{week.Sum(d => d.Jumps):N0} jumps";
                    Spark(d => d.Distance);
                    break;
                case "unsold":
                case "unsold_carto":
                case "unsold_exo":
                    {
                        long exo;
                        int samples;
                        lock (lj.Sync)
                        {
                            exo = lj.UnsoldOrganics.Sum(o => o.Value);
                            samples = lj.UnsoldOrganics.Count;
                        }

                        var carto = lj.UnsoldExplorationValue;
                        value.Text = ShortCr(key == "unsold" ? exo + carto : key == "unsold_carto" ? carto : exo);
                        note.Text = key == "unsold_exo" ? $"{samples} sample{(samples == 1 ? "" : "s")} · sell at Vista Genomics" : key == "unsold_carto" ? $"{lj.UnsoldSystemCount} systems · sell at Universal Cartographics" : $"{ShortCr(carto)} cartographics · {samples} bio ({ShortCr(exo)})";
                        break;
                    }

                case "system_scan":
                    {
                        lock (lj.Sync)
                        {
                            var s = lj.System;
                            var total = s.BodyCount ?? 0;
                            var found = s.DiscoveredCount;
                            value.Text = total > 0 ? $"{Math.Min(100, found * 100 / total)}%" : "—";
                            note.Text = string.IsNullOrEmpty(s.Name) ? "No system yet" : $"{found} of {(total > 0 ? total.ToString() : "?")} discovered · {s.ScannedCount} scanned · {s.Name}";
                        }

                        break;
                    }

                case "system_bio":
                    {
                        SystemLayout lay;
                        lock (lj.Sync) lay = lj.System.ToLayout();
                        var outs = lay.Bodies.Select(b => BioPredict.Outlook(b, lay)).Where(o => o != null).ToList();
                        value.Text = outs.Count == 0 ? "0" : (outs.Sum(o => o.MinPayout) == outs.Sum(o => o.MaxPayout) ? ShortCr(outs.Sum(o => o.MaxPayout)) : $"{Charts.Short(outs.Sum(o => o.MinPayout))}–{ShortCr(outs.Sum(o => o.MaxPayout))}");
                        note.Text = outs.Count == 0 ? "No biological signals here" : $"{outs.Sum(o => o.Signals)} signals on {outs.Count} bodies · {outs.Count(o => o.FirstFootfall == true)} first footfall";
                        break;
                    }

                case "scans_week":
                    value.Text = week.Sum(d => d.Scans).ToString("N0");
                    note.Text = $"{week.Sum(d => d.Mapped)} mapped";
                    Spark(d => d.Scans);
                    break;
                case "exo_week":
                    value.Text = week.Sum(d => d.ExoSamples).ToString("N0");
                    note.Text = $"sold {ShortCr(week.Sum(d => d.ExoSold))}";
                    Spark(d => d.ExoSamples);
                    break;
                case "codex_week":
                    {
                        List<CodexFind> finds;
                        lock (CodexData.Instance.Sync) finds = CodexData.Instance.Finds.Where(f => f.Time > DateTime.UtcNow.AddDays(-7)).ToList();
                        value.Text = finds.Count.ToString("N0");
                        note.Text = finds.Count(f => f.IsNew) + " new to the Codex";
                        break;
                    }

                case "fc_fuel":
                case "fc_storage":
                case "fc_jump":
                case "fc_location":
                case "fc_capacity":
                case "fc_balance":
                case "sq_fuel":
                case "sq_storage":
                case "sq_jump":
                case "sq_location":
                case "sq_capacity":
                    {
                        var cd = CarrierData.Instance;
                        var squadron = key.StartsWith("sq_");
                        var what = key.Substring(3);
                        var kind = squadron ? "Squadron carrier" : "Fleet carrier";
                        label.Text = kind + " · " + (Tiles.StatMetrics.FirstOrDefault(m => m.Key == key).Label ?? what);
                        lock (cd.Sync)
                        {
                            var fc = squadron ? cd.Squadron : cd.Own;
                            if (fc == null)
                            {
                                value.Text = "—";
                                note.Text = $"No {kind.ToLowerInvariant()} in your journals yet";
                                break;
                            }

                            var per = fc.FuelForJump(fc.Range);
                            switch (what)
                            {
                                case "storage":
                                    value.Text = $"{fc.TritiumStored:N0} t";
                                    note.Text = $"≈ {(per > 0 ? fc.TritiumStored / per : 0)} more jumps · {fc.Display}";
                                    break;
                                case "balance":
                                    value.Text = fc.Balance.HasValue ? ShortCr(fc.Balance.Value) : "?";
                                    note.Text = fc.AvailableBalance.HasValue ? $"available {ShortCr(fc.AvailableBalance.Value)}" : "open Carrier Management";
                                    break;
                                case "jump":
                                    if (fc.JumpTarget == null)
                                    {
                                        value.Text = "—";
                                        note.Text = $"No jump planned · at {fc.System ?? "?"}";
                                    }
                                    else
                                    {
                                        var left = fc.JumpDeparture.HasValue ? fc.JumpDeparture.Value - DateTime.UtcNow : TimeSpan.Zero;
                                        value.Text = left > TimeSpan.Zero ? (left.TotalHours >= 1 ? $"{(int)left.TotalHours} h {left.Minutes} min" : $"{left.Minutes}:{left.Seconds:00}") : "jumping";
                                        note.Text = "to " + fc.JumpTarget + (fc.JumpDeparture.HasValue ? $" · departs {fc.JumpDeparture.Value.ToLocalTime():HH:mm}" : "");
                                    }

                                    break;
                                case "location":
                                    value.Text = fc.System ?? "?";
                                    value.FontSize = 22;
                                    note.Text = fc.Display + (fc.LocationTime.HasValue ? " · since " + Ago(fc.LocationTime.Value) : "");
                                    break;
                                case "capacity":
                                    value.Text = $"{fc.UsedSpace:N0} t";
                                    note.Text = $"of {fc.Capacity:N0} t · {(fc.HasStats ? fc.FreeSpace : fc.Capacity - fc.UsedSpace):N0} t free";
                                    break;
                                default:
                                    value.Text = fc.FuelLevel.HasValue ? $"{fc.FuelLevel:N0} t" : "?";
                                    note.Text = $"{(per > 0 ? (fc.FuelLevel ?? 0) / per : 0)} full jumps · {fc.TritiumStored:N0} t in storage";
                                    break;
                            }
                        }

                        break;
                    }

                case "cargo":
                    {
                        Dictionary<string, int> cargo;
                        int cap;
                        lock (lj.Sync)
                        {
                            cargo = lj.Cargo.ToDictionary(k => k.Key, k => k.Value);
                            cap = lj.CargoCapacity;
                        }

                        value.Text = $"{cargo.Values.Sum():N0}" + (cap > 0 ? $" / {cap:N0} t" : " t");
                        note.Text = cargo.Count == 0 ? "Empty hold" : string.Join(", ", cargo.OrderByDescending(k => k.Value).Take(3).Select(k => $"{LiveJournal.CommodityName(k.Key)} {k.Value}"));
                        break;
                    }

                case "market_hold":
                    {
                        DockedMarket m;
                        lock (MarketData.Instance.Sync) m = MarketData.Instance.Current;
                        Dictionary<string, int> cargo;
                        lock (lj.Sync) cargo = lj.Cargo.ToDictionary(k => LiveJournal.CommodityName(k.Key), k => k.Value, StringComparer.OrdinalIgnoreCase);
                        if (m == null)
                        {
                            value.Text = "—";
                            note.Text = "Open a market in game";
                            break;
                        }

                        var worth = m.Items.Where(i => cargo.ContainsKey(i.Name) && i.SellPrice > 0).Sum(i => i.SellPrice * (long)cargo[i.Name]);
                        value.Text = ShortCr(worth);
                        note.Text = $"selling your hold at {m.Station}";
                        break;
                    }

                case "mining_tons":
                case "mining_rate":
                    {
                        MiningSession s;
                        lock (lj.Sync) s = lj.Mining ?? lj.PreviousMining;
                        value.Text = s == null ? "—" : key == "mining_rate" ? $"{s.TonsPerHour:0} t/h" : $"{s.RefinedTotal} t";
                        note.Text = s == null ? "Not mining" : $"{s.Asteroids.Count} rocks · {s.Location}";
                        break;
                    }

                case "mining_week":
                    value.Text = $"{week.Sum(d => d.MiningTons):N0} t";
                    note.Text = "refined in 7 days";
                    Spark(d => d.MiningTons);
                    break;
                case "shopping":
                    {
                        var needs = Inventory.Instance.ShoppingNeeds();
                        value.Text = needs.Count == 0 ? "—" : $"{needs.Count(n => n.Missing == 0)} / {needs.Count}";
                        note.Text = needs.Count == 0 ? "Shopping list is empty" : "materials ready · " + string.Join(", ", needs.Where(n => n.Missing > 0).Take(2).Select(n => $"{n.Entry.Data.Name} −{n.Missing}"));
                        break;
                    }

                case "craftable":
                    {
                        var inv = Inventory.Instance;
                        List<Blueprint> bps;
                        lock (inv.Sync) bps = inv.Blueprints.ToList();
                        value.Text = bps.Count(b => b.CanCraftCount > 0).ToString("N0");
                        note.Text = $"of {bps.Count:N0} blueprints";
                        break;
                    }

                case "engineers":
                    {
                        var ed = EngineerData.Instance;
                        lock (ed.Sync)
                        {
                            value.Text = $"{ed.Status.Values.Count(s => s.Unlocked)} / {OutfittingData.Instance.Engineers.Count}";
                            note.Text = $"{ed.Status.Values.Count(s => s.Unlocked && s.Rank >= 5)} at grade 5";
                        }

                        break;
                    }

                case "raw_fill":
                case "odyssey_fill":
                    {
                        var inv = Inventory.Instance;
                        var entries = inv.Loaded ? inv.Entries().ToList() : new List<Entry>();
                        if (key == "raw_fill")
                        {
                            var list = entries.Where(e => e.Data.Kind == Kind.Material && e.Data.Subkind == Subkind.Raw).ToList();
                            var cap = list.Sum(e => (double)e.Data.MaximumCapacity);
                            value.Text = cap > 0 ? $"{list.Sum(e => Math.Max(0, e.Count)) / cap * 100:0}%" : "—";
                            note.Text = $"{list.Count(e => e.Count >= e.Data.MaximumCapacity)} materials full";
                        }
                        else
                        {
                            var list = entries.Where(e => e.Data.Kind == Kind.OdysseyIngredient).ToList();
                            int Sum(string t) => list.Where(e => MaterialsView.OdysseyType(e) == t).Sum(e => Math.Max(0, e.Count));
                            value.Text = $"{Sum("Assets")} / 1,000";
                            note.Text = $"assets · goods {Sum("Goods")} · data {Sum("Data")}";
                        }

                        break;
                    }
            }
        }
    }

    // ---------------------------------------------------------------- activity chart

    public class ActivityTile : TileBase
    {
        public static readonly List<(string Key, string Label)> Metrics = new List<(string, string)> { ("earned", "Earnings"), ("jumps", "Jumps"), ("scans", "Scans"), ("exo", "Exobiology"), ("mining", "Mining") };
        private readonly BarChart chart = new BarChart();
        private readonly TextBlock total = Big("", 26);
        private readonly TextBlock unit = Kit.Dim("");
        private Segmented metric;
        public override List<(string Key, string Label)> Options => Metrics;
        protected override string Header => "Activity";
        protected override string Sub => "Last 14 days, from your journals";

        public override void Setup()
        {
            metric = new Segmented(Metrics, Def.Option ?? "earned", 12);
            metric.BoxShadow = default;
            metric.Background = Look.Surface2;
            metric.Changed += k =>
            {
                Def.Option = k;
                Look.Save();
                Refresh();
            };
            unit.VerticalAlignment = VerticalAlignment.Bottom;
            unit.Margin = new Thickness(0, 0, 0, 5);
            chart.Height = Math.Max(120, Height - 140);
            View = Card(V(12, Dock(Def.W >= 6 ? metric : null, V(2, H("Activity"), Kit.Dim("Last 14 days, from your journals"))), Hz(12, total, unit), chart), 20);
        }

        public override void Refresh()
        {
            var days = CommanderTracker.Instance.LastDays(14);
            Func<DayStats, double> pick;
            string u;
            switch (Def.Option)
            {
                case "jumps": pick = d => d.Jumps; u = "jumps"; break;
                case "scans": pick = d => d.Scans; u = "bodies scanned"; break;
                case "exo": pick = d => d.ExoSamples; u = "organic samples"; break;
                case "mining": pick = d => d.MiningTons; u = "tons refined"; break;
                default: pick = d => d.Earned; u = "credits earned"; break;
            }

            var values = days.Select(pick).ToArray();
            chart.Set(values, days.Select(d => d.Day.ToString("ddd d")).ToArray(), values.Length - 1, v => Charts.Short(v));
            total.Text = Def.Option == "earned" || Def.Option == null ? ShortCr(values.Sum()) : values.Sum().ToString("N0");
            unit.Text = u + " in 14 days";
        }
    }

    // ---------------------------------------------------------------- panels

    public class CommanderTile : Tile
    {
        private readonly StackPanel p = new StackPanel { Spacing = 10 };

        public override void Setup() => View = Card(p);

        public override void Refresh()
        {
            var c = CommanderTracker.Instance;
            p.Children.Clear();
            var who = V(2, T("CMDR " + (c.Name ?? "—"), 18, Look.Text, FontWeight.SemiBold, false),
                Kit.Dim(c.Ship == null ? "No ship yet" : (string.IsNullOrEmpty(c.ShipName) ? c.Ship : $"{c.ShipName}  ·  {c.Ship}") + (string.IsNullOrEmpty(c.ShipIdent) ? "" : $"  ·  {c.ShipIdent}")));
            who.VerticalAlignment = VerticalAlignment.Center;
            p.Children.Add(Hz(14, Avatar(c.Name ?? "?", 56), who));
            var chips = new WrapPanel();
            void Add(Border b)
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(b);
            }

            if (c.System != null) Add(AccentChip("◉ " + c.System));
            if (c.Station != null) Add(Chip("⚓ " + c.Station));
            if (c.JumpRange > 0) Add(Chip($"⤢ {c.JumpRange:0.0} ly jump"));
            if (c.GameMode != null) Add(Chip(c.GameMode));
            var st = LiveJournal.Instance.Status;
            if (st?.FuelMain != null) Add(st.FuelMain < Math.Max(1, c.FuelCapacity * 0.25) ? Warn($"⛽ {st.FuelMain:0.0} t fuel") : Chip($"⛽ {st.FuelMain:0.0}" + (c.FuelCapacity > 0 ? $" / {c.FuelCapacity:0} t" : " t")));
            if (st?.Cargo > 0) Add(Chip($"▣ {st.Cargo:0} t cargo"));
            if (!string.IsNullOrEmpty(st?.LegalState) && st.LegalState != "Clean") Add(Bad(st.LegalState));
            if (!string.IsNullOrEmpty(st?.Destination)) Add(Info("→ " + st.Destination));
            p.Children.Add(chips);
            p.Children.Add(H("Ranks", 14));
            var order = new[] { "Combat", "Trade", "Explore", "Exobiologist", "Soldier", "Empire", "Federation" };
            List<RankInfo> ranks;
            lock (c.Sync) ranks = order.Where(c.Ranks.ContainsKey).Select(k => c.Ranks[k]).ToList();
            if (ranks.Count == 0) p.Children.Add(Kit.Dim("Ranks appear after the next game start."));
            foreach (var r in ranks) p.Children.Add(Meter($"{(r.Name == "Explore" ? "Exploration" : r.Name)} · {r.Title}", r.Progress / 100.0, r.Progress + "%"));
        }
    }

    public class MaterialsTile : TileBase
    {
        protected override string Header => "Materials";
        protected override string Sub => "Storage fill and your shopping list";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("engineering"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            var inv = Inventory.Instance;
            if (!inv.Loaded)
            {
                Body.Children.Add(Kit.Dim(inv.Status));
                return;
            }

            var entries = inv.Entries();
            void Fill(string label, Func<Entry, bool> which, IBrush brush, double capOverride = 0)
            {
                var list = entries.Where(which).ToList();
                var cap = capOverride > 0 ? capOverride : list.Sum(e => (double)e.Data.MaximumCapacity);
                var have = list.Sum(e => (double)Math.Max(0, e.Count));
                if (cap <= 0) return;
                Body.Children.Add(Meter(label, have / cap, $"{have:N0} / {cap:N0}", brush));
            }

            Fill("Raw", e => e.Data.Kind == Kind.Material && e.Data.Subkind == Subkind.Raw, Look.Accent);
            Fill("Manufactured", e => e.Data.Kind == Kind.Material && e.Data.Subkind == Subkind.Manufactured, Look.Info);
            Fill("Encoded data", e => e.Data.Kind == Kind.Data, Look.Purple);
            Fill("Odyssey assets", e => e.Data.Kind == Kind.OdysseyIngredient && MaterialsView.OdysseyType(e) == "Assets", Look.Warn, 1000);
            var needs = inv.ShoppingNeeds();
            Body.Children.Add(Sep());
            if (needs.Count == 0)
            {
                Body.Children.Add(Kit.Dim("Shopping list is empty: add blueprints in Engineering."));
                return;
            }

            Body.Children.Add(Dock(AccentChip($"{needs.Count(n => n.Missing == 0)}/{needs.Count} ready"), H("Shopping list", 14)));
            foreach (var n in needs.Where(n => n.Missing > 0).Take(Math.Max(2, Def.H * 3 - 3)))
                Body.Children.Add(Meter(n.Entry.Data.Name, n.Progress, $"{n.Have}/{n.Need}", Look.Warn));
        }
    }

    public class CollectedTile : TileBase
    {
        protected override string Header => "Collected this session";
        protected override string Sub => "Since you loaded the game, with what you have now";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("engineering"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            var all = PickupTracker.Instance.Session();
            if (all.Count == 0)
            {
                Body.Children.Add(Empty("Nothing collected yet this session. Materials, data and cargo you pick up show up here.", "◇"));
                return;
            }

            var start = PickupTracker.Instance.SessionStart;
            var chips = new WrapPanel();
            foreach (var g in all.GroupBy(x => x.Category).OrderBy(g => Array.IndexOf(PickupTracker.Categories, g.Key)))
                chips.Children.Add(new Border { Margin = new Thickness(0, 0, 6, 4), Child = Chip($"{g.Key} +{g.Sum(x => x.Count):N0}", g.Key == "Commodities" ? Look.WarnSoft : g.Key == "Encoded" ? Look.InfoSoft : Look.AccentSoft, g.Key == "Commodities" ? Look.Warn : g.Key == "Encoded" ? Look.Info : Look.AccentText) });
            Body.Children.Add(Kit.Dim($"{all.Sum(x => x.Count):N0} items" + (start.HasValue ? " since " + start.Value.ToLocalTime().ToString("HH:mm") : ""), 11.5));
            Body.Children.Add(chips);
            foreach (var r in all.Take(Math.Max(3, Def.H * 3 - 1)))
            {
                var st = OverlayContent.Storage(r);
                var label = $"+{r.Count}{(r.Category == "Commodities" ? " t" : "")}  {r.Name}";
                if (r.Category != "Commodities" && st.Cap > 0)
                    Body.Children.Add(Meter(label, Math.Min(1, st.Have / (double)st.Cap), $"{st.Have}/{st.Cap}", st.Have >= st.Cap ? Look.Warn : Look.Accent));
                else
                    Body.Children.Add(Dock(T(r.Category == "Commodities" ? $"{st.Have} t in hold" : st.Have > 0 ? $"{st.Have} in locker" : "", 12.5, Look.Dim, FontWeight.Normal, false), T(label, 12.5, Look.Text, FontWeight.Normal, false)));
            }
        }
    }

    public class ShoppingTile : TileBase
    {
        protected override string Header => "Shopping list";
        protected override string Sub => "What you still need";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("engineering", "shopping"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            var needs = Inventory.Instance.ShoppingNeeds();
            if (needs.Count == 0)
            {
                Body.Children.Add(Empty("Empty. Use \"Shopping list +\" on any blueprint.", "☐"));
                return;
            }

            foreach (var n in needs.OrderBy(n => n.Missing == 0).ThenByDescending(n => n.Missing).Take(Def.H * 4))
                Body.Children.Add(Meter(n.Entry.Data.Name, n.Progress, n.Missing == 0 ? "✓" : $"{n.Have}/{n.Need}", n.Missing == 0 ? Look.Good : Look.Warn));
        }
    }

    public class RouteTile : TileBase
    {
        protected override string Header => "Route";
        protected override string Sub => "Your plotted route";
        protected override Control HeaderRight => Btn("Survey", () => Shell.Instance.Go("exploration", "survey"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            List<RouteHop> hops;
            try { hops = NavRoute.Load(App.JournalFolder, out _); }
            catch { hops = new List<RouteHop>(); }
            var here = CommanderTracker.Instance.System;
            var rest = hops.Skip(hops.FindIndex(h => h.Name == here) + 1).ToList();
            if (rest.Count == 0)
            {
                Body.Children.Add(Empty("No route plotted. Plot one in the galaxy map and it appears here.", "⤳"));
                return;
            }

            var head = Hz(8, Big(rest.Count.ToString(), 26), Kit.Dim($"jumps left · {rest.Sum(h => h.JumpLy):N0} ly"));
            ((Control)head.Children[1]).VerticalAlignment = VerticalAlignment.Bottom;
            Body.Children.Add(head);
            foreach (var h in rest.Take(Def.H * 3))
            {
                var visited = VisitedDb.Instance.Get(h.Address, h.Name);
                var tag = h.Neutron ? Info("Neutron") : h.WhiteDwarf ? Warn("White dwarf") : h.Scoopable ? Good("Scoop " + h.StarClass) : Chip(h.StarClass ?? "?");
                Body.Children.Add(Inset(Dock(tag, V(0, T(h.Name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(visited != null ? "visited · " + visited.Summary : $"{h.JumpLy:0.0} ly", 11.5))), 10));
            }
        }
    }

    public class SystemTile : TileBase
    {
        protected override string Header => "This system";
        protected override string Sub => "Bodies, values and signals";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("exploration", "system"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            var lj = LiveJournal.Instance;
            ExploredSystem sys;
            List<ExploredBody> bodies;
            lock (lj.Sync)
            {
                sys = lj.System;
                // honk-revealed bodies in known systems have no Scan events: fill them from Spansh when loaded
                bodies = sys == null ? new List<ExploredBody>() : sys.WithKnown(sys.ScannedCount < sys.Bodies.Count || sys.ScannedCount < sys.DiscoveredCount ? SystemInfoCard.Cached(sys.Name) : null, out _);
            }

            if (string.IsNullOrEmpty(sys?.Name))
            {
                Body.Children.Add(Empty("Waiting for your first jump.", "✦"));
                return;
            }

            var scanned = bodies.Count(b => b.Scanned);
            var total = sys.BodyCount ?? 0;
            var nameRow = new Tap { Child = Dock(Kit.Dim("details ›", 11.5), T(sys.Name, 18, Look.Text, FontWeight.SemiBold, false)), CornerRadius = new CornerRadius(8), Padding = new Thickness(0) };
            ToolTip.SetTip(nameRow, "Factions, reputation, Powerplay, fines and bounties, services (click)");
            nameRow.Click += () => { LocalSystemWindow.Open("system"); };
            Body.Children.Add(nameRow);
            var local = LocalSystemWindow.TileChips(sys.Name, Refresh);
            if (local.Children.Count > 0) Body.Children.Add(local);
            int found;
            lock (lj.Sync) found = sys.DiscoveredCount;
            Body.Children.Add(Meter("Bodies discovered", total > 0 ? found / (double)total : 0, total > 0 ? $"{found} / {total} · {scanned} scanned" : $"{scanned} / ?"));
            var chips = new WrapPanel();
            void Add(Border b)
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(b);
            }

            Add(AccentChip($"≈ {ShortCr(bodies.Sum(b => b.EstimatedPayout))}"));
            var bio = bodies.Sum(b => b.Count("Biological"));
            var geo = bodies.Sum(b => b.Count("Geological"));
            if (bio > 0) Add(Good($"{bio} biological"));
            if (geo > 0) Add(Warn($"{geo} geological"));
            var firsts = bodies.Count(b => b.FirstDiscovery);
            if (firsts > 0) Add(Info($"{firsts} first discoveries"));
            Body.Children.Add(chips);
            foreach (var b in bodies.Where(b => !b.IsStar).OrderByDescending(b => b.PotentialPayout).Take(Math.Max(1, Def.H * 3 - 2 - (local.Children.Count > 0 ? 1 + local.Children.Count / 6 : 0))))
            {
                var shortName = b.Name != null && b.Name.StartsWith(sys.Name) ? b.Name.Substring(sys.Name.Length).Trim() : b.Name;
                var pay = b.MappedByMe || !b.Valuable ? b.EstimatedPayout : b.PotentialPayout;
                Body.Children.Add(Inset(Dock(T(ShortCr(pay) + (b.FirstDiscovery ? " ★" : ""), 13, b.MappedByMe ? Look.Dim : b.Valuable ? Look.AccentText : Look.Dim, FontWeight.SemiBold, false),
                    V(0, T(string.IsNullOrEmpty(shortName) ? b.Name : shortName, 13, Look.Text, FontWeight.Medium, false), Kit.Dim($"{b.SubType}{(b.DistanceLs.HasValue ? $" · {b.DistanceLs:N0} ls" : "")}{(b.MappedByMe ? " · mapped" : "")}", 11.5))), 10));
            }
        }
    }

    public class MissionsTile : TileBase
    {
        protected override string Header => "Missions";
        protected override string Sub => "Active, rewards, expiry, kills";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("commander", "missions"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            var active = MissionTracker.Instance.Active();
            if (active.Count == 0)
            {
                Body.Children.Add(Empty("No active missions.", "✉"));
                return;
            }

            var left = Def.H * 3;
            var massacre = MissionsPage.MassacreSummary(active, true);
            if (massacre != null)
            {
                Body.Children.Add(massacre);
                left -= 2 * ((StackPanel)massacre).Children.Count;
            }

            foreach (var m in active.Where(m => !m.IsMassacre || massacre == null).Take(Math.Max(1, left / 2 + 1)))
                Body.Children.Add(MissionsPage.MissionCard(m, true));
        }
    }

    public class GoalsTile : TileBase
    {
        protected override string Header => "Community goals";
        protected override string Sub => "Your contribution and tier";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Open<MissionsPage>("commander", "missions")?.ShowGoals(), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            var goals = MissionTracker.Instance.Goals().Where(g => !g.Complete || g.Joined).ToList();
            if (goals.Count == 0)
            {
                Body.Children.Add(Empty("No community goals yet. Visit a CG system or open the CG list in game.", "⚑"));
                return;
            }

            foreach (var g in goals.Take(Math.Max(1, Def.H)))
                Body.Children.Add(MissionsPage.GoalCard(g, true));
        }
    }

    public class ExobioTile : TileBase
    {
        protected override string Header => "Exobiology here";
        protected override string Sub => "Predicted species, value, first footfall";

        public override void Refresh()
        {
            Body.Children.Clear();
            SystemLayout lay;
            lock (LiveJournal.Instance.Sync) lay = LiveJournal.Instance.System.ToLayout();
            var rows = lay.Bodies.Select(b => (b, o: BioPredict.Outlook(b, lay))).Where(x => x.o != null).OrderByDescending(x => x.o.MaxPayout).ToList();
            if (rows.Count == 0)
            {
                Body.Children.Add(Empty("No biological signals in this system (yet). Scan with the FSS.", "❀"));
                return;
            }

            foreach (var (b, o) in rows.Take(Def.H * 2))
            {
                var range = SystemTree.BioRange(o) ?? "?";
                var names = string.Join(", ", o.ByGenus.Select(g => g.Count() == 1 ? g.First().Species : g.Key).Take(4));
                var head = Hz(6, T(SystemLayoutParser.ShortName(b.Name, lay.Name), 13.5, Look.Text, FontWeight.SemiBold, false), Good($"BIO {o.Signals}"));
                if (o.FirstFootfall == true) head.Children.Add(AccentChip("FIRST FOOTFALL ×5"));
                Body.Children.Add(Inset(V(2, Dock(T(range, 12.5, Look.AccentText, FontWeight.SemiBold, false), head), Kit.Dim(names, 11.5)), 10));
            }
        }
    }

    public class CodexTile : TileBase
    {
        protected override string Header => "Codex finds";
        protected override string Sub => "Your latest entries";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("codex"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            List<CodexFind> finds;
            lock (CodexData.Instance.Sync) finds = CodexData.Instance.Finds.OrderByDescending(f => f.Time).Take(Def.H * 3).ToList();
            if (finds.Count == 0) Body.Children.Add(Empty("No Codex entries yet.", "◈"));
            foreach (var f in finds)
                Body.Children.Add(Inset(Dock(f.IsNew ? Good("NEW") : Kit.Dim(Ago(f.Time), 11), V(0, T(f.Name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(f.System + (f.Region != null ? " · " + f.Region : ""), 11))), 10));
        }
    }

    public class CarrierTile : TileBase
    {
        public override List<(string Key, string Label)> Options => new List<(string, string)> { ("fleet", "Fleet carrier"), ("squadron", "Squadron carrier") };
        protected override string Header => Def.Option == "squadron" ? "Squadron carrier" : "Fleet carrier";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("carrier", Def.Option == "squadron" ? "squadron" : "fleet"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            var cd = CarrierData.Instance;
            lock (cd.Sync)
            {
                var c = Def.Option == "squadron" ? cd.Squadron : cd.Own;
                if (c == null)
                {
                    Body.Children.Add(Empty("No carrier in your journals yet.", "⛴"));
                    return;
                }

                Body.Children.Add(T(c.Display, 16, Look.Text, FontWeight.SemiBold, false));
                Body.Children.Add(BlueprintCard.SystemLink(c.System ?? "?"));
                var per = c.FuelForJump(c.Range);
                Body.Children.Add(Meter("Tritium in tank", (c.FuelLevel ?? 0) / 1000.0, $"{c.FuelLevel ?? 0:N0} / 1,000 t · {(per > 0 ? (c.FuelLevel ?? 0) / per : 0)} jumps", (c.FuelLevel ?? 0) < per ? Look.Bad : Look.Good));
                Body.Children.Add(Meter("Tritium in storage", Math.Min(1, c.TritiumStored / 5000.0), $"{c.TritiumStored:N0} t", Look.Info));
                Body.Children.Add(Meter("Capacity used", c.UsedSpace / (double)Math.Max(1, c.Capacity), $"{c.UsedSpace:N0} / {c.Capacity:N0} t", Look.AccentText));
                if (c.JumpTarget != null)
                    Body.Children.Add(Inset(V(0, T("⇢ " + c.JumpTarget, 13, Look.AccentText, FontWeight.SemiBold, false), Kit.Dim(c.JumpDeparture.HasValue && c.JumpDeparture > DateTime.UtcNow ? $"departs in {(int)(c.JumpDeparture.Value - DateTime.UtcNow).TotalMinutes} min" : "jumping", 11)), 8));
            }
        }
    }

    public class MarketTile : TileBase
    {
        protected override string Header => "Docked market";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("market", "docked"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            DockedMarket m;
            lock (MarketData.Instance.Sync) m = MarketData.Instance.Current;
            if (m == null)
            {
                Body.Children.Add(Empty("Open a station's commodities market in game.", "⚖"));
                return;
            }

            Body.Children.Add(V(0, T(m.Station, 15, Look.Text, FontWeight.SemiBold, false), Kit.Dim($"{m.System} · {Ago(m.Time.ToUniversalTime())}", 11)));
            Dictionary<string, int> held;
            lock (LiveJournal.Instance.Sync) held = LiveJournal.Instance.Cargo.GroupBy(k => LiveJournal.CommodityName(k.Key), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Value), StringComparer.OrdinalIgnoreCase);
            var mine = m.Items.Where(i => held.ContainsKey(i.Name) && i.SellPrice > 0).OrderByDescending(i => i.SellPrice * (long)held[i.Name]).Take(3).ToList();
            foreach (var i in mine)
                Body.Children.Add(Dock(T(ShortCr(i.SellPrice * (long)held[i.Name]), 12.5, Look.Good, FontWeight.SemiBold, false), T($"Sell {held[i.Name]} {i.Name} · {i.SellPrice:N0}", 12.5, Look.Text, FontWeight.Normal, false)));
            Body.Children.Add(Kit.Dim("Best prices vs average", 11));
            foreach (var i in m.Items.Where(i => i.MeanPrice > 0 && i.SellPrice > 0 && i.Demand > 0).OrderByDescending(i => (i.SellPrice - i.MeanPrice) / (double)i.MeanPrice).Take(Def.H * 2))
                Body.Children.Add(Dock(T($"{(i.SellPrice - i.MeanPrice) * 100.0 / i.MeanPrice:+0;-0}%", 12.5, i.SellPrice > i.MeanPrice ? Look.Good : Look.Dim, FontWeight.SemiBold, false), T($"{i.Name} · sells {i.SellPrice:N0}", 12.5, Look.Text, FontWeight.Normal, false)));
        }
    }

    public class MiningTile : TileBase
    {
        protected override string Header => "Mining session";
        protected override Control HeaderRight => Btn("Open", () => Shell.Instance.Go("mining"), BtnKind.Ghost);

        public override void Refresh()
        {
            Body.Children.Clear();
            MiningSession s;
            lock (LiveJournal.Instance.Sync) s = LiveJournal.Instance.Mining ?? LiveJournal.Instance.PreviousMining;
            if (s == null)
            {
                Body.Children.Add(Empty("Not mining. Prospect a rock and the session shows up here.", "⬡"));
                return;
            }

            Body.Children.Add(Kit.Dim((LiveJournal.Instance.Mining == null ? "Last session · " : "Now · ") + (s.Location ?? ""), 11.5));
            Body.Children.Add(Hz(16, V(0, Big(s.RefinedTotal.ToString(), 26), Kit.Dim("tons refined", 11)), V(0, Big($"{s.TonsPerHour:0}", 26), Kit.Dim("t / hour", 11)), V(0, Big(s.Asteroids.Count.ToString(), 26), Kit.Dim("rocks", 11))));
            foreach (var r in s.Refined.OrderByDescending(r => r.Value).Take(Def.H * 2))
                Body.Children.Add(Dock(T(r.Value + " t", 12.5, Look.AccentText, FontWeight.SemiBold, false), T(r.Key, 12.5, Look.Text, FontWeight.Normal, false)));
        }
    }
}
