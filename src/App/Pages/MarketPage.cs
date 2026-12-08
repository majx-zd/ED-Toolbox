using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    public static class MarketPages
    {
        public static GroupPage Group() => new GroupPage("Market", new List<(string, string, Func<Page>)>
        {
            ("docked", "Docked market", () => new DockedMarketView()),
            ("station", "Station markets", () => new StationMarketView()),
            ("find", "Buy / sell commodity", () => new FindCommodityView())
        });

        /// <summary>Header + rows of a commodity market, with what you hold of each (ship and carriers).</summary>
        public static Segmented GroupSelector() => new Segmented(new[] { ("category", "By category"), ("az", "A–Z"), ("deals", "Best deals"), ("held", "What I hold") }, "category", 12);

        private static double Deal(MarketItem i)
        {
            if (i.MeanPrice <= 0) return 0;
            var sell = i.SellPrice > 0 && i.Demand > 0 ? (i.SellPrice - i.MeanPrice) / (double)i.MeanPrice : -1;
            var buy = i.BuyPrice > 0 && i.Supply > 0 ? (i.MeanPrice - i.BuyPrice) / (double)i.MeanPrice : -1;
            return Math.Max(sell, buy);
        }

        public static Control Table(IEnumerable<MarketItem> items, string filter, bool onlyTraded = true, string group = "category")
        {
            var words = (filter ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var held0 = Held();
            var filtered = items.Where(i => words.All(w => (i.Name + " " + i.Category).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                                .Where(i => !onlyTraded || i.BuyPrice > 0 || i.SellPrice > 0);
            List<object> list;
            switch (group)
            {
                case "az":
                    list = filtered.OrderBy(i => i.Name).Cast<object>().ToList();
                    break;
                case "deals":
                    list = filtered.Where(i => Deal(i) > 0).OrderByDescending(Deal).Cast<object>().ToList();
                    break;
                case "held":
                    list = filtered.Where(i => held0.ContainsKey(i.Name)).OrderByDescending(i => (i.SellPrice) * (long)held0[i.Name]).Cast<object>().ToList();
                    break;
                default:
                    list = new List<object>();
                    foreach (var g in filtered.GroupBy(i => i.Category ?? "Other").OrderBy(g => g.Key))
                    {
                        list.Add(g.Key);
                        list.AddRange(g.OrderBy(i => i.Name));
                    }

                    break;
            }
            var held = Held();
            var head = Row(T("Commodity", 11.5, Look.Dim, FontWeight.SemiBold, false), "Buy", "Sell", "Avg", "Stock", "Demand", "You hold", Look.Dim, true);
            var ic = new ItemsControl { ItemsPanel = new FuncTemplate<Panel>(() => new VirtualizingStackPanel()) };
            ic.ItemTemplate = new FuncDataTemplate<object>((o, ns) =>
            {
                if (o is string cat) return new Border { Margin = new Thickness(4, 10, 0, 4), Child = T(cat, 13.5, Look.AccentText, FontWeight.SemiBold, false) };
                if (!(o is MarketItem i)) return new Border();
                held.TryGetValue(i.Name, out var h);
                var name = V(0, T(i.Name + (i.Rare ? "  ★" : ""), 13, Look.Text, FontWeight.SemiBold, false), T(i.Category ?? "", 10.5, Look.Faint, FontWeight.Normal, false));
                var good = i.MeanPrice > 0 && i.SellPrice > i.MeanPrice * 1.1;
                var cheap = i.MeanPrice > 0 && i.BuyPrice > 0 && i.BuyPrice < i.MeanPrice * 0.85;
                var r = Row(name, P(i.BuyPrice), P(i.SellPrice), P(i.MeanPrice), i.Supply > 0 ? i.Supply.ToString("N0") : "–", i.Demand > 0 ? i.Demand.ToString("N0") : "–", h > 0 ? h.ToString("N0") : "", Look.Text, false);
                if (cheap) ((TextBlock)((Grid)r.Child).Children[1]).Foreground = Look.Good;
                if (good) ((TextBlock)((Grid)r.Child).Children[2]).Foreground = Look.Good;
                return r;
            });
            ic.ItemsSource = list;
            var n = list.OfType<MarketItem>().Count();
            var note = Kit.Dim(n == 0 ? (group == "held" ? "You don't hold anything this market trades." : group == "deals" ? "No prices better than the galactic average here." : "Nothing matches.") : $"{n} commodities · green = buy price 15% under average / sell price 10% over average", 11);
            var table = V(4, head, ic, note);
            Kit.StickyHeader(head, table);
            return table;
        }

        private static string P(long v) => v > 0 ? v.ToString("N0", CultureInfo.InvariantCulture) : "–";

        private static Border Row(Control name, string buy, string sell, string avg, string stock, string demand, string hold, IBrush brush, bool header)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("2.4*,*,*,*,*,*,0.9*") };
            Grid.SetColumn(name, 0);
            g.Children.Add(name);
            var cells = new[] { buy, sell, avg, stock, demand, hold };
            for (var c = 0; c < cells.Length; c++)
            {
                var t = T(cells[c], header ? 11.5 : 13, c == 5 ? Look.AccentText : brush, header ? FontWeight.SemiBold : FontWeight.Medium, false);
                t.HorizontalAlignment = HorizontalAlignment.Right;
                t.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(t, c + 1);
                g.Children.Add(t);
            }

            return new Border { Child = g, Padding = new Thickness(12, header ? 4 : 7), CornerRadius = new CornerRadius(10), Background = header ? null : Look.Surface2, Margin = new Thickness(0, 0, 0, header ? 2 : 4) };
        }

        /// <summary>Tons of each commodity in your ship and on your carriers (by display name).</summary>
        public static Dictionary<string, int> Held()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Dictionary<string, int> ship;
                lock (LiveJournal.Instance.Sync) ship = LiveJournal.Instance.Cargo.ToDictionary(k => k.Key, k => k.Value);
                foreach (var kv in ship)
                {
                    var n = LiveJournal.CommodityName(kv.Key);
                    d[n] = (d.TryGetValue(n, out var v) ? v : 0) + kv.Value;
                }

                foreach (var (_, item) in CarrierData.Instance.AllCargo())
                    d[item.Name] = (d.TryGetValue(item.Name, out var v) ? v : 0) + item.Count;
            }
            catch
            {
                // not ready
            }

            return d;
        }

        public static string Here()
        {
            lock (LiveJournal.Instance.Sync)
                return LiveJournal.Instance.System?.Name ?? CommanderTracker.Instance.System;
        }
    }

    // ====================================================================== docked market (Market.json)

    public class DockedMarketView : Page
    {
        private readonly AutoCompleteBox filter = FillOnPick(new AutoCompleteBox { Watermark = "Filter commodities…", Width = 260, MinHeight = 38, CornerRadius = new CornerRadius(18), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MaxDropDownHeight = 340 });
        private readonly CheckBox traded = new CheckBox { Content = "Only traded here", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        private DockedMarket suggestFor;
        private readonly Segmented group = MarketPages.GroupSelector();
        private readonly ContentControl body = new ContentControl();
        private readonly StackPanel head = new StackPanel { Spacing = 2 };
        private string subtitle = "";

        public override string Title => "Docked market";
        public override string Subtitle => subtitle;

        public DockedMarketView()
        {
            filter.TextChanged += (s, e) => Refresh();
            traded.IsCheckedChanged += (s, e) => Refresh();
            group.Changed += k => Refresh();
            Content = Toolbar(Hz(14, filter, traded, group), Scroll(V(14, Card(head, 16), Card(body, 16))));
            Live(Render, f => MarketData.Instance.Changed += f, f => CarrierData.Instance.Changed += f);
        }

        public void ShowSearch(string text) => filter.Text = text;

        private void Render()
        {
            DockedMarket m;
            lock (MarketData.Instance.Sync) m = MarketData.Instance.Current;
            head.Children.Clear();
            if (m == null)
            {
                subtitle = "Open a station's commodity market in game";
                NotifyHeader();
                body.Content = Empty("No market yet. Dock and open Commodities Market in game: the game writes Market.json and it shows up here.", "⚖");
                return;
            }

            subtitle = $"{m.Station} · {m.System} · {Ago(m.Time.ToUniversalTime())}";
            NotifyHeader();
            head.Children.Add(Hz(10, T(m.Station ?? "?", 20, Look.Text, FontWeight.SemiBold, false), Chip(m.StationType ?? "", Look.Surface2, Look.Dim, 11)));
            head.Children.Add(BlueprintCard.SystemLink(m.System ?? ""));
            head.Children.Add(Kit.Dim($"{m.Items.Count(i => i.BuyPrice > 0)} for sale · {m.Items.Count(i => i.SellPrice > 0 && i.Demand > 0)} wanted · read {Ago(m.Time.ToUniversalTime())}", 11.5));
            // Suggestions = this market's commodities. Only swap the list when the market itself changes: this runs on every
            // letter typed, and replacing ItemsSource while the drop-down is open closes it.
            if (!ReferenceEquals(suggestFor, m))
            {
                suggestFor = m;
                filter.ItemsSource = m.Items.Select(i => i.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
            }

            body.Content = MarketPages.Table(m.Items, filter.Text, traded.IsChecked == true, group.Selected);
        }
    }

    // ====================================================================== any station (Spansh)

    public class StationMarketView : Page
    {
        private readonly AutoCompleteBox system = SystemBox("System: start typing");
        private readonly TextBox filter = Input("Filter commodities…", null, 220);
        private readonly Segmented group = MarketPages.GroupSelector();
        private readonly StackPanel stations = new StackPanel { Spacing = 6 };
        private readonly ContentControl market = new ContentControl();
        private readonly TextBlock status = Kit.Dim("", 12);
        private List<NearStation> loaded = new List<NearStation>();
        private NearStation selected;
        private string loadedSystem;
        private CancellationTokenSource cts;
        private string subtitle = "Pick a system";

        public override string Title => "Station markets";
        public override string Subtitle => subtitle;

        public StationMarketView()
        {
            system.Width = 320;
            system.DropDownClosed += (s, e) => Load();
            system.KeyDown += (s, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter && !system.IsDropDownOpen) Load();
            };
            filter.TextChanged += (s, e) => ShowMarket();
            group.Changed += k => ShowMarket();
            var left = Card(V(10, CardHeader("Stations", "With a market, from Spansh (EDDN uploads)"), status, stations), 16);
            var right = Card(market, 16);
            var grid = Cols("340,*", 16, left, right);
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Toolbar(Hz(12, system, Btn("Load", Load, BtnKind.Primary), Btn("Here", () => { system.Text = MarketPages.Here() ?? ""; Load(); }, BtnKind.Soft, "Your current system"), filter, group), Scroll(grid));
            market.Content = Empty("Pick a station on the left.", "⚖");
        }

        public void Open(string systemName, string station = null)
        {
            system.Text = systemName;
            Load(station);
        }

        private void Load() => Load(null);

        private async void Load(string pick)
        {
            var name = (system.Text ?? "").Trim();
            if (name.Length == 0) return;
            if (string.Equals(name, loadedSystem, StringComparison.OrdinalIgnoreCase) && loaded.Count > 0)
            {
                if (pick != null) Select(loaded.FirstOrDefault(s => string.Equals(s.Name, pick, StringComparison.OrdinalIgnoreCase)));
                return;
            }

            cts?.Cancel();
            var my = cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            stations.Children.Clear();
            status.Text = "Loading " + name + "…";
            try
            {
                var id = await Spansh.IdForNameAsync(name, my.Token);
                if (id == 0) throw new InvalidOperationException("Spansh doesn't know a system called \"" + name + "\".");
                var d = await Spansh.DumpAsync(id, my.Token);
                if (my.IsCancellationRequested) return;
                loadedSystem = name;
                loaded = d.Stations.Where(s => s.Market.Count > 0).OrderBy(s => s.IsCarrier).ThenBy(s => s.DistanceLs ?? 1e9).ToList();
                MarketData.Saw(loaded.SelectMany(s => s.Market.Select(i => i.Name)));
                subtitle = $"{name} · {loaded.Count} markets";
                NotifyHeader();
                status.Text = loaded.Count == 0 ? "No market data for this system." : "";
                foreach (var st in loaded)
                {
                    var s = st;
                    var tap = new Tap { Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(12), ActiveBrush = Look.AccentSoft,
                        Child = V(1, Hz(8, T(st.Name, 13.5, Look.Text, FontWeight.SemiBold, false), st.Pads != "" ? Chip(st.Pads, Look.Surface2, Look.Dim, 10.5) : null),
                                  Kit.Dim($"{st.Type} · {(st.DistanceLs.HasValue ? st.DistanceLs.Value.ToString("N0") + " ls" : "?")} · {(st.MarketUpdated.HasValue ? Ago(st.MarketUpdated.Value.ToUniversalTime()) : "")}", 11)) };
                    tap.Click += () => Select(s);
                    stations.Children.Add(tap);
                }

                Select(pick != null ? loaded.FirstOrDefault(s => string.Equals(s.Name, pick, StringComparison.OrdinalIgnoreCase)) ?? loaded.FirstOrDefault() : loaded.FirstOrDefault());
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                status.Text = "Couldn't load: " + ex.GetBaseException().Message;
            }
        }

        private void Select(NearStation st)
        {
            selected = st;
            var i = 0;
            foreach (var tap in stations.Children.OfType<Tap>()) tap.Active = i < loaded.Count && loaded[i++] == st;
            ShowMarket();
        }

        private void ShowMarket()
        {
            if (selected == null) return;
            var head = V(2, Hz(10, T(selected.Name, 20, Look.Text, FontWeight.SemiBold, false), Chip(selected.Type ?? "", Look.Surface2, Look.Dim, 11)),
                BlueprintCard.SystemLink(loadedSystem ?? "", selected.DistanceLs.HasValue ? selected.DistanceLs.Value.ToString("N0") + " ls from arrival" : null),
                Kit.Dim("Market data " + (selected.MarketUpdated.HasValue ? Ago(selected.MarketUpdated.Value.ToUniversalTime()) : "age unknown") + (selected.Prohibited.Count > 0 ? " · prohibited: " + string.Join(", ", selected.Prohibited.Take(8)) : ""), 11));
            market.Content = V(12, head, MarketPages.Table(selected.Market, filter.Text, true, group.Selected));
        }
    }

    // ====================================================================== where to buy / sell

    public class FindCommodityView : Page
    {
        private readonly AutoCompleteBox commodity = new AutoCompleteBox { Watermark = "Commodity (e.g. Tritium, Steel, Gold)", Width = 300, MinHeight = 38, CornerRadius = new CornerRadius(18), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1, MaxDropDownHeight = 340 };
        private readonly AutoCompleteBox near = SystemBox("Near system");
        private readonly Segmented mode = new Segmented(new[] { ("sell", "Sell to"), ("buy", "Buy from") }, "sell", 12.5);
        private readonly TextBox radius = Input("Radius ly", "40", 90);
        private readonly CheckBox large = new CheckBox { Content = "Large pad", VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel results = new StackPanel { Spacing = 6 };
        private readonly TextBlock status = Kit.Dim("Pick a commodity and search.", 12);
        private CancellationTokenSource cts;
        private string subtitle = "";

        public override string Title => "Buy / sell commodity";
        public override string Subtitle => subtitle;

        public FindCommodityView()
        {
            near.Width = 260;
            commodity.ItemsSource = MarketData.CommodityNames();
            FillOnPick(commodity);
            // Refresh the list (new names seen in markets) only when the text field itself gets focus with the list closed:
            // focus moving into the drop-down also bubbles GotFocus here, and swapping the list then ate the clicked item.
            commodity.GotFocus += (s, e) =>
            {
                if (commodity.IsDropDownOpen || e.Source is not TextBox) return;
                var names = MarketData.CommodityNames();
                if (commodity.ItemsSource is not System.Collections.Generic.List<string> cur || cur.Count != names.Count) commodity.ItemsSource = names;
            };
            commodity.KeyDown += (s, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter && !commodity.IsDropDownOpen) Search();
            };
            mode.Changed += k => { if (results.Children.Count > 0) Search(); };
            var bar = V(10, Hz(12, commodity, mode, Btn("Search", Search, BtnKind.Primary)), Hz(12, Kit.Dim("Near", 12), near, Kit.Dim("within", 12), radius, Kit.Dim("ly", 12), large));
            foreach (var c in ((StackPanel)bar.Children[1]).Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;
            Content = Toolbar(bar, Scroll(Card(V(10, status, results), 16)));
            Live(() => { if (string.IsNullOrEmpty(near.Text)) near.Text = MarketPages.Here() ?? ""; }, f => LiveJournal.Instance.Changed += f);
        }

        public void ShowSearch(string text, bool buying)
        {
            commodity.Text = text;
            mode.Select(buying ? "buy" : "sell", false);
            Search();
        }

        private async void Search()
        {
            var what = (commodity.Text ?? "").Trim();
            if (what.Length == 0) return;
            var from = (near.Text ?? "").Trim();
            if (from.Length == 0) from = MarketPages.Here() ?? "Sol";
            var r = double.TryParse((radius.Text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Max(5, Math.Min(500, v)) : 40;
            var buying = mode.Selected == "buy";
            var largePad = large.IsChecked == true; // read here: controls can only be touched on the UI thread
            cts?.Cancel();
            var my = cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            results.Children.Clear();
            status.Text = "Searching…";
            try
            {
                var progress = new Progress<string>(m => status.Text = m);
                var (hits, source) = await Task.Run(() => MarketData.FindAsync(from, null, what, buying, r, largePad, progress, my.Token));
                if (my.IsCancellationRequested) return;
                subtitle = $"{(buying ? "Buy" : "Sell")} {what} near {from}";
                NotifyHeader();
                status.Text = hits.Count == 0 ? $"No station within {r:0} ly {(buying ? "sells" : "buys")} {what} (that Spansh knows of). Try a bigger radius." : $"{hits.Count} stations · best first · from {source}";
                foreach (var h in hits.Take(60)) results.Children.Add(HitRow(h, buying));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                status.Text = "Search failed: " + ex.GetBaseException().Message;
            }
        }

        private Control HitRow(MarketHit h, bool buying)
        {
            var price = T(((buying ? h.Item.BuyPrice : h.Item.SellPrice)).ToString("N0", CultureInfo.InvariantCulture) + " cr", 16, Look.Good, FontWeight.SemiBold, false);
            var qty = Kit.Dim(buying ? $"stock {h.Item.Supply:N0}" : $"demand {h.Item.Demand:N0}", 11.5);
            var left = V(2, Hz(8, T(h.Station ?? "?", 14, Look.Text, FontWeight.SemiBold, false), h.LargePad ? Chip("L", Look.Surface2, Look.Dim, 10.5) : null, Kit.Dim(h.Type ?? "", 11)),
                BlueprintCard.SystemLink(h.System ?? "", $"{h.Distance:N1} ly" + (h.DistanceLs.HasValue ? $" · {h.DistanceLs.Value:N0} ls" : "") + (h.Updated.HasValue ? " · " + Ago(h.Updated.Value.ToUniversalTime()) : "")));
            var hit = h;
            var open = Btn("Market", () => Shell.Instance?.Open<StationMarketView>("market", "station")?.Open(hit.System, hit.Station), BtnKind.Soft, "Show this station's whole market");
            open.VerticalAlignment = VerticalAlignment.Center;
            var right = V(0, price, qty);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            return Inset(Cols("*,Auto,Auto", 14, left, right, open), 10);
        }
    }
}
