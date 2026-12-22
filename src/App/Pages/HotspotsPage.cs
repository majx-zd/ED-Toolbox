using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Mining hotspot finder (Spansh body search): ring hotspots by mineral, with double hotspots in one ring, ring type,
    /// reserve level and arrival distance; and landable bodies with surface mining sites, filtered by raw material share,
    /// body type and gravity. Results are nearest first, with copy-able system names and the best nearby sell price.
    /// </summary>
    public class HotspotsPage : Page
    {
        private const string Any = "Any mineral", AnyMat = "Any material", None = "—";

        private readonly Segmented mode = new Segmented(new[] { ("rings", "Ring hotspots"), ("surface", "Surface mining") }, "rings", 12.5);
        private readonly AutoCompleteBox near = SystemBox("Near system");
        private readonly TextBox radius = Input("ly", "100", 80);
        private readonly StackPanel results = new StackPanel { Spacing = 6 };
        private readonly StackPanel sell = new StackPanel { Spacing = 6 };
        private readonly Border sellCard;
        private readonly TextBlock status = Kit.Dim("Pick a mineral and search.", 12);
        private readonly ContentControl filterHost = new ContentControl();
        private Control ringFilters, surfaceFilters;
        private CancellationTokenSource cts;
        private string subtitle = "Find ring hotspots and surface mining sites (Spansh)";

        // ring filters
        private readonly ComboBox mineral = Combo(new[] { Any }.Concat(Spansh.HotspotMinerals), "Platinum");
        private readonly ComboBox mineral2 = Combo(new[] { None }.Concat(Spansh.HotspotMinerals), None);
        private readonly Segmented minCount = new Segmented(new[] { ("1", "1+"), ("2", "2+ double"), ("3", "3+") }, "1", 12);
        private readonly Dictionary<string, CheckBox> ringTypes = new Dictionary<string, CheckBox>();
        private readonly Dictionary<string, CheckBox> reserves = new Dictionary<string, CheckBox>();
        private readonly TextBox ringLs = Input("any", "", 90);
        private readonly CheckBox showSell = new CheckBox { Content = "Best sell price nearby", IsChecked = true };
        private readonly CheckBox largePad = new CheckBox { Content = "Large pad", IsChecked = true };
        private readonly TextBlock ringHint = Kit.Dim("", 11.5);

        // surface filters
        private readonly Segmented minSites = new Segmented(new[] { ("1", "1+"), ("5", "5+"), ("10", "10+"), ("20", "20+") }, "1", 12);
        private readonly ComboBox material = Combo(new[] { AnyMat }.Concat(Spansh.RawMaterials), AnyMat);
        private readonly ComboBox rhinoMineral = Combo(new[] { Any }.Concat(SurfaceMinerals.Minerals), Any);
        private readonly TextBlock rhinoHint = Kit.Dim("", 11.5);
        private readonly TextBox minShare = Input("min %", "", 80);
        private readonly Dictionary<string, CheckBox> bodyTypes = new Dictionary<string, CheckBox>();
        private readonly TextBox maxGravity = Input("any", "", 80);
        private readonly TextBox surfaceLs = Input("any", "", 90);

        public override string Title => "Hotspot finder";
        public override string Subtitle => subtitle;

        public HotspotsPage()
        {
            near.Width = 240;
            foreach (var box in new[] { ringLs, minShare, maxGravity, surfaceLs }) box.HorizontalAlignment = HorizontalAlignment.Left;
            near.KeyDown += (s, e) => { if (e.Key == Avalonia.Input.Key.Enter && !near.IsDropDownOpen) Search(); };
            var bar = Hz(12, mode, Kit.Dim("Near", 12), near, Kit.Dim("within", 12), radius, Kit.Dim("ly", 12), Btn("Search", Search, BtnKind.Primary));
            foreach (var c in bar.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;

            ringFilters = BuildRingFilters();
            surfaceFilters = BuildSurfaceFilters();
            filterHost.Content = ringFilters;
            mode.Changed += k =>
            {
                filterHost.Content = k == "rings" ? ringFilters : surfaceFilters;
                if (k == "surface" && radius.Text == "100") radius.Text = "40";
                else if (k == "rings" && radius.Text == "40") radius.Text = "100";
                results.Children.Clear();
                sell.Children.Clear();
                sellCard.IsVisible = false;
                status.Text = k == "rings" ? "Pick a mineral and search." : "Bodies with Rhino mining sites. Pick a mineral if you want one, and search.";
            };

            sellCard = Card(V(10, CardHeader("Where to sell", "Best prices near the reference system (Spansh markets)"), sell), 16);
            sellCard.IsVisible = false;

            var filterCard = Card(V(14, filterHost), 18);
            filterCard.Width = 320;
            filterCard.VerticalAlignment = VerticalAlignment.Top;
            var right = V(14, sellCard, Card(V(10, status, results), 16));
            var body = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(filterCard, Avalonia.Controls.Dock.Left);
            filterCard.Margin = new Thickness(0, 0, 18, 0);
            body.Children.Add(filterCard);
            body.Children.Add(right);
            Content = Toolbar(bar, Scroll(V(0, body, new Border { Height = 6 })));
            Live(() => { if (string.IsNullOrEmpty(near.Text)) near.Text = MarketPages.Here() ?? ""; }, f => LiveJournal.Instance.Changed += f);
        }

        private static ComboBox Combo(IEnumerable<string> items, string selected)
        {
            var list = items.ToList();
            return new ComboBox { ItemsSource = list, SelectedItem = list.Contains(selected) ? selected : list[0], HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 380, CornerRadius = new CornerRadius(12), MinHeight = 34 };
        }

        private static Control Label(string text) => T(text, 12, Look.Dim, FontWeight.SemiBold, false);

        private static WrapPanel Checks(IEnumerable<string> names, Dictionary<string, CheckBox> into, Func<string, bool> on = null)
        {
            var wrap = new WrapPanel();
            foreach (var n in names)
            {
                var cb = new CheckBox { Content = n, IsChecked = on?.Invoke(n) ?? false, Margin = new Thickness(0, 0, 12, 0) };
                into[n] = cb;
                wrap.Children.Add(cb);
            }

            return wrap;
        }

        private Control BuildRingFilters()
        {
            mineral.SelectionChanged += (s, e) => UpdateRingHint();
            UpdateRingHint();
            return V(14,
                V(6, Label("Mineral"), mineral, ringHint),
                V(6, Label("Also in the same ring"), mineral2),
                V(6, Label("Hotspots of it in one ring"), minCount, Kit.Dim("2+ = a double hotspot: the rings where hotspots can overlap. Confirm the overlap in game.", 11.5)),
                V(6, Label("Ring type"), Checks(Spansh.RingTypeNames, ringTypes), Kit.Dim("None ticked = any type", 11.5)),
                V(6, Label("Reserves"), Checks(Spansh.ReserveNames, reserves), Kit.Dim("None ticked = any. Pristine gives the most per rock.", 11.5)),
                V(6, Label("Max distance from arrival (ls)"), ringLs),
                V(6, Label("Selling"), showSell, largePad));
        }

        private void UpdateRingHint()
        {
            var m = mineral.SelectedItem as string;
            ringHint.Text = m != null && Spansh.MineralRings.TryGetValue(m, out var types) ? "Found in " + string.Join(" / ", types) + " rings" : "";
            ringHint.IsVisible = ringHint.Text.Length > 0;
        }

        private Control BuildSurfaceFilters()
        {
            var matRow = Cols("*,Auto", 8, material, minShare);
            ToolTip.SetTip(minShare, "Minimum share of the material in the body's crust, in %");
            rhinoMineral.SelectionChanged += (s, e) => UpdateRhinoHint();
            UpdateRhinoHint();
            return V(14,
                Kit.Dim("Landable bodies with Rhino mining sites (\"Planetary Mining Location\"), from Spansh plus your own scans. The game only shows what a site holds in orbital cruise and doesn't log it, so the minerals here are the odds for that kind of ground.", 11.5),
                V(6, Label("Mineral (Rhino)"), rhinoMineral, rhinoHint),
                V(6, Label("Mining sites on the body"), minSites),
                V(6, Label("Body type"), Checks(new[] { "Rocky body", "Icy body", "Rocky ice", "Metal rich", "High metal content" }, bodyTypes), Kit.Dim("None ticked = any", 11.5)),
                V(6, Label("Rich in raw material (SRV materials)"), matRow),
                V(6, Label("Max gravity (g)"), maxGravity),
                V(6, Label("Max distance from arrival (ls)"), surfaceLs));
        }

        private void UpdateRhinoHint()
        {
            var m = rhinoMineral.SelectedItem as string;
            if (m == null || !SurfaceMinerals.Table.TryGetValue(m, out var grounds))
            {
                rhinoHint.Text = "";
                rhinoHint.IsVisible = false;
                return;
            }

            rhinoHint.Text = "Best ground: " + string.Join(" · ", grounds.OrderByDescending(g => g.Value).Select(g => $"{g.Key} {g.Value:0}%"));
            ToolTip.SetTip(rhinoHint, SurfaceMinerals.Source);
            rhinoHint.IsVisible = true;
        }

        private static double? Num(TextBox box)
        {
            var t = (box.Text ?? "").Trim().Replace(',', '.');
            return t.Length > 0 && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : (double?)null;
        }

        private async void Search()
        {
            var from = (near.Text ?? "").Trim();
            if (from.Length == 0) from = MarketPages.Here() ?? "Sol";
            var rings = mode.Selected == "rings";
            var r = Math.Max(5, Math.Min(rings ? 500 : 200, Num(radius) ?? (rings ? 100 : 40)));
            cts?.Cancel();
            var my = cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            results.Children.Clear();
            sell.Children.Clear();
            sellCard.IsVisible = false;
            status.Text = "Searching…";
            var progress = new Progress<string>(m => { if (!my.IsCancellationRequested) status.Text = m; });
            try
            {
                if (rings) await SearchRings(from, r, progress, my);
                else await SearchSurface(from, r, progress, my);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!my.IsCancellationRequested) status.Text = "Search failed: " + ex.GetBaseException().Message;
            }
        }

        private async Task SearchRings(string from, double r, IProgress<string> progress, CancellationTokenSource my)
        {
            // read every control here: they can only be touched on the UI thread
            var q = new HotspotQuery { Reference = from, Radius = r, MinCount = int.Parse(minCount.Selected ?? "1"), MaxLs = Num(ringLs) };
            var m1 = mineral.SelectedItem as string;
            var m2 = mineral2.SelectedItem as string;
            if (m1 != null && m1 != Any) q.Minerals.Add(m1);
            if (m2 != null && m2 != None && m2 != m1) q.Minerals.Add(m2);
            q.RingTypes.AddRange(ringTypes.Where(k => k.Value.IsChecked == true).Select(k => k.Key));
            q.Reserves.AddRange(reserves.Where(k => k.Value.IsChecked == true).Select(k => k.Key));
            var wantSell = showSell.IsChecked == true && q.Minerals.Count > 0;
            var large = largePad.IsChecked == true;

            var sellTask = wantSell ? Task.Run(() => MarketData.FindAsync(from, null, q.Minerals[0], false, Math.Min(r, 150), large, null, my.Token)) : null;
            var hits = await Task.Run(() => Spansh.SearchHotspotRingsAsync(q, progress, my.Token));
            if (my.IsCancellationRequested) return;

            var what = q.Minerals.Count == 0 ? "hotspots" : string.Join(" + ", q.Minerals) + (q.MinCount > 1 ? $" ({q.MinCount}+ in a ring)" : "");
            subtitle = $"{what} near {from}";
            NotifyHeader();
            status.Text = hits.Count == 0
                ? $"No mapped ring within {r:0} ly matches. Try a bigger radius or fewer filters (Spansh only knows rings players have scanned with the DSS)."
                : $"{hits.Count} rings · nearest first · within {r:0} ly of {from} · Spansh";
            foreach (var h in hits) results.Children.Add(RingRow(h, q));

            if (sellTask != null) await ShowSell(sellTask, q.Minerals[0], from, my);
        }

        private async Task ShowSell(Task<(List<MarketHit> Hits, string Source)> task, string commodity, string from, CancellationTokenSource my)
        {
            sellCard.IsVisible = true;
            sell.Children.Add(Kit.Dim($"Looking for {commodity} buyers…", 12));
            try
            {
                var (hits, _) = await task;
                if (my.IsCancellationRequested) return;
                sell.Children.Clear();
                if (hits.Count == 0)
                {
                    sell.Children.Add(Kit.Dim($"No station near {from} buys {commodity} (that Spansh knows of).", 12));
                    return;
                }

                foreach (var h in hits.OrderByDescending(h => h.Item.SellPrice).Take(3))
                {
                    var price = T(h.Item.SellPrice.ToString("N0", CultureInfo.InvariantCulture) + " cr/t", 15, Look.Good, FontWeight.SemiBold, false);
                    var left = V(2, Hz(8, T(h.Station ?? "?", 13.5, Look.Text, FontWeight.SemiBold, false), h.LargePad ? Chip("L", Look.Surface2, Look.Dim, 10.5) : null, Kit.Dim($"demand {h.Item.Demand:N0}", 11)),
                        BlueprintCard.SystemLink(h.System ?? "", $"{h.Distance:N1} ly from {from}" + (h.DistanceLs.HasValue ? $" · {h.DistanceLs.Value:N0} ls" : "") + (h.Updated.HasValue ? " · " + Ago(h.Updated.Value.ToUniversalTime()) : "")));
                    price.VerticalAlignment = VerticalAlignment.Center;
                    sell.Children.Add(Inset(Cols("*,Auto", 12, left, price), 10));
                }

                var more = Btn("All buyers", () => Shell.Instance?.Open<FindCommodityView>("market", "find")?.ShowSearch(commodity, false), BtnKind.Ghost);
                more.HorizontalAlignment = HorizontalAlignment.Left;
                sell.Children.Add(more);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                sell.Children.Clear();
                sell.Children.Add(Kit.Dim("Sell prices unavailable: " + ex.GetBaseException().Message, 12));
            }
        }

        private static IBrush ReserveColour(string reserve, out IBrush back)
        {
            switch (reserve)
            {
                case "Pristine": back = Look.GoodSoft; return Look.Good;
                case "Major": back = Look.InfoSoft; return Look.Info;
                case "Low":
                case "Depleted": back = Look.WarnSoft; return Look.Warn;
                default: back = Look.Surface; return Look.Dim;
            }
        }

        private Control RingRow(HotspotRing h, HotspotQuery q)
        {
            var title = Hz(8, T((h.Body ?? "?") + "  " + (h.RingShort ?? ""), 14, Look.Text, FontWeight.SemiBold, false), Chip(h.RingType ?? "?", Look.Surface, Look.Dim, 10.5));
            if (!string.IsNullOrEmpty(h.Reserve))
            {
                var fore = ReserveColour(h.Reserve, out var back);
                title.Children.Add(Chip(h.Reserve, back, fore, 10.5));
            }

            var first = q.Minerals.FirstOrDefault();
            if (first != null && h.Count(first) >= 2) title.Children.Add(AccentChip(h.Count(first) >= 3 ? $"{h.Count(first)}× {Short(first)}" : "Double hotspot"));
            foreach (var c in title.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;

            var detail = $"{h.Distance:N1} ly" + (h.DistanceLs.HasValue ? $" · {h.DistanceLs.Value:N0} ls from arrival" : "") + (h.Updated.HasValue ? " · mapped " + Ago(h.Updated.Value.ToUniversalTime()) : "");
            var chips = new WrapPanel();
            foreach (var kv in h.Signals.OrderByDescending(k => q.Minerals.Contains(k.Key, StringComparer.OrdinalIgnoreCase)).ThenByDescending(k => k.Value).ThenBy(k => k.Key))
            {
                var picked = q.Minerals.Contains(kv.Key, StringComparer.OrdinalIgnoreCase);
                var chip = picked ? AccentChip(kv.Key + (kv.Value > 1 ? " ×" + kv.Value : "")) : Chip(kv.Key + (kv.Value > 1 ? " ×" + kv.Value : ""), Look.Surface, Look.Dim, 11);
                chip.Margin = new Thickness(0, 4, 6, 0);
                chips.Children.Add(chip);
            }

            return Inset(V(3, title, BlueprintCard.SystemLink(h.System ?? "", detail), chips), 12);
        }

        private static string Short(string mineral) => mineral == "Low Temperature Diamonds" ? "LTD" : mineral;

        private async Task SearchSurface(string from, double r, IProgress<string> progress, CancellationTokenSource my)
        {
            var mat = material.SelectedItem as string;
            var q = new SurfaceQuery
            {
                Reference = from,
                Radius = r,
                MinSites = int.Parse(minSites.Selected ?? "1"),
                Material = mat == AnyMat ? null : mat,
                MinShare = Num(minShare) ?? 0,
                MaxGravity = Num(maxGravity),
                MaxLs = Num(surfaceLs)
            };
            var rm = rhinoMineral.SelectedItem as string;
            if (rm != null && rm != Any) q.Mineral = rm;
            q.BodyTypes.AddRange(bodyTypes.Where(k => k.Value.IsChecked == true).Select(k => k.Key));

            // your own scans: Spansh only has a body's mining sites once someone's EDDN upload reached it
            var lj = LiveJournal.Instance;
            List<SurfaceMiningBody> mine;
            lock (lj.Sync)
            {
                var refCoords = string.Equals(lj.System?.Name, from, StringComparison.OrdinalIgnoreCase) ? lj.System.StarPos : lj.Explored(0, from)?.StarPos ?? Edsm.CachedCoordinates(from);
                mine = Spansh.FromJournal(lj.AllExplored(), from, refCoords, q);
            }

            List<SurfaceMiningBody> spansh;
            string error = null;
            try
            {
                spansh = await Task.Run(() => Spansh.SearchSurfaceMiningAsync(q, progress, my.Token));
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) && mine.Count > 0)
            {
                spansh = new List<SurfaceMiningBody>();
                error = ex.GetBaseException().Message;
            }

            if (my.IsCancellationRequested) return;
            var hits = Spansh.Merge(spansh, mine, q.Max);
            var own = hits.Count(h => h.FromJournal);

            subtitle = "Surface mining" + (q.Mineral != null ? " · " + q.Mineral : "") + (q.Material != null ? " · " + q.Material : "") + " near " + from;
            NotifyHeader();
            status.Text = hits.Count == 0
                ? $"No landable body with mining sites within {r:0} ly matches. Try a bigger radius or fewer filters."
                : $"{hits.Count} bodies · nearest first · within {r:0} ly of {from} · Spansh" + (own > 0 ? $" + {own} from your scans" : "") + (error != null ? " (Spansh failed: " + error + ")" : "");
            foreach (var b in hits) results.Children.Add(SurfaceRow(b, q));
        }

        private Control SurfaceRow(SurfaceMiningBody b, SurfaceQuery q)
        {
            var title = Hz(8, T(b.Body ?? "?", 14, Look.Text, FontWeight.SemiBold, false), Chip(b.SubType ?? "?", Look.Surface, Look.Dim, 10.5), AccentChip($"{b.Sites} mining site{(b.Sites == 1 ? "" : "s")}"));
            if (b.Geological > 0) title.Children.Add(Chip($"{b.Geological} geo", Look.Surface, Look.Dim, 10.5));
            if (b.Biological > 0) title.Children.Add(Chip($"{b.Biological} bio", Look.GoodSoft, Look.Good, 10.5));
            if (!string.IsNullOrEmpty(b.Volcanism) && b.Grounds.Any(g => g.StartsWith("Volcanic"))) title.Children.Add(Chip(b.Volcanism, Look.WarnSoft, Look.Warn, 10.5));
            if (b.FromJournal) title.Children.Add(Info("your scan"));
            foreach (var c in title.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;

            var bits = new List<string> { $"{b.Distance:N1} ly" };
            if (b.DistanceLs.HasValue) bits.Add($"{b.DistanceLs.Value:N0} ls from arrival");
            if (b.Gravity.HasValue) bits.Add($"{b.Gravity.Value:0.00} g");
            if (b.Temperature.HasValue) bits.Add($"{b.Temperature.Value:N0} K");
            if (!string.IsNullOrEmpty(b.Atmosphere) && !b.Atmosphere.StartsWith("No atmosphere", StringComparison.OrdinalIgnoreCase)) bits.Add(b.Atmosphere);

            var likely = new WrapPanel();
            var odds = b.LikelyMinerals;
            if (q.Mineral != null) odds = odds.OrderByDescending(k => string.Equals(k.Key, q.Mineral, StringComparison.OrdinalIgnoreCase)).ThenByDescending(k => k.Value).ToList();
            if (odds.Count > 0)
            {
                var lbl = T("Likely at its sites", 11, Look.Dim, FontWeight.SemiBold, false);
                lbl.Margin = new Thickness(0, 6, 8, 0);
                lbl.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(lbl, SurfaceMinerals.Source);
                likely.Children.Add(lbl);
                foreach (var kv in odds.Take(7))
                {
                    var text = $"{kv.Key} {kv.Value:0}%";
                    var chip = string.Equals(kv.Key, q.Mineral, StringComparison.OrdinalIgnoreCase) ? AccentChip(text) : kv.Value >= 25 ? Chip(text, Look.GoodSoft, Look.Good, 11) : Chip(text, Look.Surface, Look.Text, 11);
                    chip.Margin = new Thickness(0, 4, 6, 0);
                    ToolTip.SetTip(chip, SurfaceMinerals.Source);
                    likely.Children.Add(chip);
                }
            }

            var chips = new WrapPanel();
            var mats = b.Materials.Take(8).ToList();
            if (q.Material != null && mats.All(m => !string.Equals(m.Key, q.Material, StringComparison.OrdinalIgnoreCase)))
            {
                var picked = b.Materials.FirstOrDefault(m => string.Equals(m.Key, q.Material, StringComparison.OrdinalIgnoreCase));
                if (picked.Key != null) mats.Insert(0, picked);
            }

            foreach (var m in mats)
            {
                var text = $"{m.Key} {m.Value.ToString(m.Value < 10 ? "0.0" : "0", CultureInfo.InvariantCulture)}%";
                var chip = string.Equals(m.Key, q.Material, StringComparison.OrdinalIgnoreCase) ? AccentChip(text) : Chip(text, Look.Surface, Look.Dim, 11);
                chip.Margin = new Thickness(0, 4, 6, 0);
                chips.Children.Add(chip);
            }

            if (chips.Children.Count > 0)
            {
                var lbl = T("Raw materials", 11, Look.Dim, FontWeight.SemiBold, false);
                lbl.Margin = new Thickness(0, 6, 8, 0);
                lbl.VerticalAlignment = VerticalAlignment.Center;
                chips.Children.Insert(0, lbl);
            }

            return Inset(V(3, title, BlueprintCard.SystemLink(b.System ?? "", string.Join(" · ", bits)), likely, chips), 12);
        }
    }
}
