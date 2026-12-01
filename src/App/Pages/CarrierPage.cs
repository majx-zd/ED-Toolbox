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
    public static class CarrierPages
    {
        public static GroupPage Group() => new GroupPage("Carrier", new List<(string, string, Func<Page>)>
        {
            ("fleet", "Fleet carrier", () => new CarrierPage(false)),
            ("squadron", "Squadron carrier", () => new CarrierPage(true)),
            ("hangar", "Hangar", () => new HangarPage())
        });
    }

    /// <summary>Your fleet carrier (or your squadron's): fuel, space, money, services, storage, trade orders and a jump planner.</summary>
    public class CarrierPage : Page
    {
        private readonly bool squadron;
        private readonly StackPanel root = new StackPanel { Spacing = 18 };
        private readonly StackPanel tiles = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly StackPanel info = new StackPanel { Spacing = 6 };
        private readonly StackPanel space = new StackPanel { Spacing = 10 };
        private readonly StackPanel storage = new StackPanel { Spacing = 4 };
        private readonly StackPanel orders = new StackPanel { Spacing = 4 };
        private readonly StackPanel locker = new StackPanel { Spacing = 4 };
        private readonly StackPanel jumps = new StackPanel { Spacing = 4 };
        private readonly StackPanel routeOut = new StackPanel { Spacing = 4 };
        private readonly TextBlock routeStatus = Kit.Dim("", 12);
        private readonly TextBox storageFilter = Input("Filter storage…");
        private readonly AutoCompleteBox from = SystemBox("From (carrier location)");
        private readonly AutoCompleteBox to = SystemBox("Destination system: start typing");
        private readonly TextBlock distance = new TextBlock { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Look.AccentText, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private CancellationTokenSource distCts;
        private readonly TextBox usedBox = Input("Used space t", null, 110);
        private readonly TextBox tankBox = Input("Tank t", null, 90);
        private readonly TextBox storeBox = Input("Storage t", null, 90);
        private readonly TextBlock estimate = Kit.Dim("", 12);
        private readonly Control content, empty;
        private CancellationTokenSource plotting;
        private CarrierRoute lastRoute;
        private string subtitle = "";
        private long prefilledFor;

        private string carrierName;
        public override string Title => (squadron ? "Squadron carrier" : "Fleet carrier") + (string.IsNullOrEmpty(carrierName) ? "" : "  ·  " + carrierName);
        public override string Subtitle => subtitle;

        public CarrierPage(bool squadron)
        {
            this.squadron = squadron;
            storageFilter.TextChanged += (s, e) => RenderStorage();
            foreach (var box in new[] { usedBox, tankBox, storeBox }) box.TextChanged += (s, e) => UpdateEstimate();
            foreach (var box in new[] { from, to })
            {
                box.DropDownClosed += (s, e) => UpdateDistance();
                box.LostFocus += (s, e) => UpdateDistance();
                box.KeyDown += (s, e) =>
                {
                    if (e.Key == Avalonia.Input.Key.Enter && !box.IsDropDownOpen && box == to) Plot();
                };
            }

            var overview = Card(V(10, CardHeader("Overview", "From the journal: open Carrier Management in game to refresh"), info));
            var spaceCard = Card(V(10, CardHeader("Space usage", "Capacity used counts towards the tritium each jump burns"), space));
            var storageCard = Card(V(10, CardHeader("Storage", "Commodities you moved or traded at the carrier"), storageFilter, storage));
            var ordersCard = Card(V(10, CardHeader("Trade orders"), orders));
            var lockerCard = Card(V(10, CardHeader("Odyssey materials (bartender)", "Goods, components, assets and data stored with the carrier's bartender · same filter as Storage"), locker));
            var jumpsCard = Card(V(10, CardHeader("Recent jumps"), jumps));

            var plot = Btn("Plot route", Plot, BtnKind.Primary);
            var spanshBtn = Btn("Spansh router", () => Open("https://spansh.co.uk/fleet-carrier"), BtnKind.Soft, "Opens Spansh's fleet carrier router in your browser");
            var copyNext = Btn("Copy next jump", () =>
            {
                var next = lastRoute?.Hops.FirstOrDefault();
                if (next != null) Copy(this, next.System);
            }, BtnKind.Soft, "Copies the first system of the plotted route, ready to paste into the galaxy map");
            var inputs = V(8,
                Cols("*,*", 8, Labeled("From", from), Labeled("To", to)),
                distance,
                Hz(8, Labeled("Used space", usedBox), Labeled("Tank", tankBox), Labeled("Tritium in storage", storeBox)),
                estimate,
                Hz(8, plot, copyNext, spanshBtn),
                routeStatus);
            var routeCard = Card(V(12, CardHeader("Route planner", "Jumps with the tritium each one burns at your current load. Storage tritium tops the tank up when needed."), inputs, routeOut));

            var left = V(18, overview, spaceCard, jumpsCard);
            var right = V(18, routeCard, storageCard, lockerCard, ordersCard);
            var body = Cols("*,*", 18, left, right);
            body.VerticalAlignment = VerticalAlignment.Top;
            content = V(18, tiles, body);
            empty = Empty(squadron
                ? "No squadron carrier yet. Dock at your squadron's carrier or open its management screen in game."
                : "No fleet carrier in your journals yet. Open Carrier Management in game once and it shows up here.", "⛴");
            root.Children.Add(content);
            Content = Scroll(V(0, root, new Border { Height = 6 }));
            Live(RefreshView, f => CarrierData.Instance.Changed += f, f => LiveJournal.Instance.Changed += f);
        }

        public void ShowSearch(string text)
        {
            storageFilter.Text = text;
            Refresh();
        }

        private static Control Labeled(string label, Control c) => V(2, Kit.Dim(label, 11), c);

        private CarrierInfo Carrier => squadron ? CarrierData.Instance.Squadron : CarrierData.Instance.Own;

        private static int ParseInt(TextBox b, int fallback) =>
            int.TryParse((b.Text ?? "").Replace(",", "").Replace(".", "").Replace(" ", "").Replace("t", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? Math.Max(0, v) : fallback;

        private Border Gauge(string title, string value, string sub, double fill, IBrush brush, string tip)
        {
            var t = T(title, 12, Look.Dim, FontWeight.Normal, false);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            var g = new Gauge { Value = Math.Max(0, Math.Min(1, fill)), Text = value, Fill = brush, TextBrush = brush, Margin = new Thickness(0, 4, 0, 2) };
            var s = T(sub, 10.5, Look.Dim, FontWeight.Normal, false);
            s.HorizontalAlignment = HorizontalAlignment.Center;
            var card = Card(V(0, t, g, s), 10);
            ToolTip.SetTip(card, tip);
            return card;
        }

        private void RefreshView()
        {
            CarrierInfo c;
            CarrierSnapshot snap;
            lock (CarrierData.Instance.Sync)
            {
                c = Carrier;
                snap = c == null ? null : new CarrierSnapshot(c, CarrierData.Instance.DockedAt(c));
            }

            lastSnap = snap;
            if (snap == null)
            {
                subtitle = CarrierData.Instance.Ready ? "Not found" : "Reading journals…";
                NotifyHeader();
                if (!root.Children.Contains(empty))
                {
                    root.Children.Clear();
                    Detach(empty);
                    root.Children.Add(empty);
                }

                return;
            }

            // swap only when needed: re-adding the content would take the keyboard focus away from the text boxes
            if (!root.Children.Contains(content))
            {
                root.Children.Clear();
                Detach(content);
                root.Children.Add(content);
            }
            carrierName = snap.Name ?? snap.Callsign;
            subtitle = $"{(snap.Name != null ? snap.Callsign + " · " : "")}{snap.System ?? "location unknown"}";
            NotifyHeader();

            if (prefilledFor != snap.Id)
            {
                prefilledFor = snap.Id;
                from.Text = snap.System ?? "";
                usedBox.Text = snap.Used.ToString(CultureInfo.InvariantCulture);
                tankBox.Text = (snap.Fuel ?? 0).ToString(CultureInfo.InvariantCulture);
                storeBox.Text = snap.Tritium.ToString(CultureInfo.InvariantCulture);
            }

            // ---- tiles
            tiles.Children.Clear();
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*") };
            var fuel = snap.Fuel ?? 0;
            var perJump = CarrierInfo.FuelForJump(snap.Range, snap.Used, fuel, snap.Mass);
            var fuelBrush = fuel < perJump ? Look.Bad : fuel < 300 ? Look.Warn : Look.Good;
            var cards = new List<Control>
            {
                Gauge("Tritium in tank", snap.Fuel.HasValue ? $"{fuel:N0} t" : "?", (snap.FuelEstimated ? "estimated · " : "") + $"of 1,000 t · {(perJump > 0 ? fuel / perJump : 0)} full jumps", fuel / 1000.0, fuelBrush,
                    $"Tank {fuel:N0} / 1,000 t." + (snap.FuelEstimated ? "\nEstimated: jumps since the last Carrier Management visit were subtracted." : "") + (snap.FuelTime.HasValue ? $"\nLast reading {Ago(snap.FuelTime.Value)}." : "") + $"\nA {snap.Range:0} ly jump at the current load burns ≈ {perJump} t."),
                Gauge("Tritium in storage", $"{snap.Tritium:N0} t", snap.Tritium > 0 ? $"≈ {(perJump > 0 ? snap.Tritium / perJump : 0)} more jumps" : "none in the hold", snap.Tritium / (double)Math.Max(1, snap.Capacity), Look.Info,
                    "Tritium in the carrier's hold (the 'bank'), from your transfers and trades at the carrier. Move it to the tank in Carrier Management → Tritium depot."),
                Gauge("Capacity used", $"{snap.Used:N0} t", $"of {snap.Capacity:N0} t · {snap.Free:N0} t free", snap.Used / (double)Math.Max(1, snap.Capacity), snap.Used > snap.Capacity * 0.9 ? Look.Warn : Look.AccentText,
                    "Services, cargo, reserved space for buy orders, ship and module packs. More used space means more tritium per jump."),
                Gauge("Balance", snap.Balance.HasValue ? ShortCr(snap.Balance.Value) : "?", snap.Available.HasValue ? $"available {ShortCr(snap.Available.Value)}" : squadron ? "not in your journal" : "open Carrier Management", snap.Balance.HasValue && snap.Balance > 0 && snap.Available.HasValue ? snap.Available.Value / (double)snap.Balance.Value : 0, Look.Purple,
                    "Carrier balance and what's available after the upkeep reserve." + (snap.ReservePercent.HasValue ? $"\nReserve {snap.ReservePercent:0}%" : "")),
                Gauge("Jump range", $"{snap.RangeCurr:0} ly", $"max {snap.Range:0} ly · ≈ {perJump} t per max jump", snap.RangeCurr / Math.Max(1, snap.Range), Look.AccentText,
                    "Current jump range (limited by tritium in the tank) and the maximum.")
            };
            for (var i = 0; i < cards.Count; i++)
            {
                cards[i].Margin = new Thickness(i == 0 ? 0 : 6, 0, i == cards.Count - 1 ? 0 : 6, 0);
                Grid.SetColumn(cards[i], i);
                grid.Children.Add(cards[i]);
            }

            tiles.Children.Add(grid);
            grid.Width = double.NaN;
            tiles.Orientation = Orientation.Vertical;

            // ---- overview
            info.Children.Clear();
            var nameLine = Hz(10, T(snap.Display, 20, Look.Text, FontWeight.SemiBold, false), squadron ? (Control)Info("SQUADRON") : AccentChip("FLEET CARRIER"));
            if (snap.Docked) nameLine.Children.Add(Good("Docked here"));
            if (snap.PendingDecommission) nameLine.Children.Add(Bad("Decommission pending"));
            info.Children.Add(nameLine);
            var where = snap.System ?? "unknown";
            var locRow = Dock(Btn("Copy", () => Copy(this, snap.System ?? ""), BtnKind.Soft, "Copy the system name"), V(0, T(where, 15, Look.Text, FontWeight.SemiBold, false), Kit.Dim(snap.Body != null ? snap.Body : snap.LocationTime.HasValue ? "since " + Ago(snap.LocationTime.Value) : "", 11.5)));
            info.Children.Add(locRow);
            if (snap.JumpTarget != null)
            {
                var when = snap.JumpDeparture.HasValue ? (snap.JumpDeparture.Value > DateTime.UtcNow ? "departs in " + Until(snap.JumpDeparture.Value) : "jumping") : "";
                info.Children.Add(Inset(V(2, T("⇢ " + snap.JumpTarget + (snap.JumpTargetBody != null && snap.JumpTargetBody != snap.JumpTarget ? " · " + snap.JumpTargetBody : ""), 13.5, Look.AccentText, FontWeight.SemiBold, false), Kit.Dim(when, 11.5)), 10));
            }

            info.Children.Add(KeyValue("Callsign", snap.Callsign ?? "?"));
            info.Children.Add(KeyValue("Docking", Access(snap.DockingAccess) + (snap.AllowNotorious ? " · notorious allowed" : "")));
            if (snap.StatsTime.HasValue) info.Children.Add(KeyValue("Last management visit", Ago(snap.StatsTime.Value)));
            if (snap.Services.Count > 0)
            {
                info.Children.Add(new Border { Margin = new Thickness(0, 6, 0, 0), Child = H("Services", 14) });
                var wrap = new WrapPanel();
                foreach (var s in snap.Services.OrderByDescending(s => s.Activated).ThenBy(s => s.Role))
                {
                    var label = Pretty(s.Role);
                    var chip = !s.Activated ? Chip(label, Look.Surface2, Look.Faint) : s.Enabled ? Good(label) : Warn(label + " (paused)");
                    if (s.CrewName != null) ToolTip.SetTip(chip, s.CrewName);
                    chip.Margin = new Thickness(0, 0, 6, 6);
                    wrap.Children.Add(chip);
                }

                info.Children.Add(wrap);
            }

            // ---- space
            space.Children.Clear();
            if (snap.HasStats)
            {
                double Part(int v) => v / (double)Math.Max(1, snap.Capacity);
                space.Children.Add(Meter("Services & crew", Part(snap.CrewSpace), $"{snap.CrewSpace:N0} t", Look.Purple));
                space.Children.Add(Meter("Cargo", Part(snap.CargoSpace), $"{snap.CargoSpace:N0} t", Look.AccentText));
                space.Children.Add(Meter("Reserved for buy orders", Part(snap.Reserved), $"{snap.Reserved:N0} t", Look.Info));
                space.Children.Add(Meter("Ship packs", Part(snap.ShipPacks), $"{snap.ShipPacks:N0} t", Look.Warn));
                space.Children.Add(Meter("Module packs", Part(snap.ModulePacks), $"{snap.ModulePacks:N0} t", Look.Warn));
                space.Children.Add(Meter("Free", Part(snap.Free), $"{snap.Free:N0} t", Look.Good));
            }
            else space.Children.Add(Kit.Dim("Open Carrier Management in game to read the space usage.", 12));

            RenderStorage();

            // ---- orders
            orders.Children.Clear();
            if (snap.Orders.Count == 0) orders.Children.Add(Kit.Dim("No buy or sell orders set.", 12));
            foreach (var o in snap.Orders.OrderBy(o => o.Buy).ThenBy(o => o.Commodity))
                orders.Children.Add(Dock(T($"{o.Amount:N0} t · {o.Price:N0} cr", 12.5, Look.Dim, FontWeight.Normal, false), Hz(8, o.Buy ? Info("BUY") : Good("SELL"), T(o.Commodity + (o.BlackMarket ? " (black market)" : ""), 13, Look.Text, FontWeight.Medium, false))));

            // ---- jumps
            jumps.Children.Clear();
            if (snap.Jumps.Count == 0) jumps.Children.Add(Kit.Dim("No jumps recorded yet.", 12));
            foreach (var j in snap.Jumps.AsEnumerable().Reverse().Take(10))
                jumps.Children.Add(Dock(Kit.Dim(Ago(j.Time), 11.5), T(j.System, 13, Look.Text, FontWeight.Normal, false)));

            UpdateEstimate();
        }

        private CarrierSnapshot lastSnap;

        private void RenderStorage()
        {
            var snap = lastSnap;
            storage.Children.Clear();
            locker.Children.Clear();
            if (snap == null) return;
            var filter = (storageFilter.Text ?? "").Trim();
            bool Match(CarrierItem i) => filter.Length == 0 || filter.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(w => i.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
            var items = snap.Cargo.Where(Match).OrderByDescending(i => i.Count).ToList();
            var tracked = snap.Cargo.Sum(i => i.Count);
            if (items.Count == 0) storage.Children.Add(Kit.Dim(snap.Cargo.Count == 0 ? "Nothing tracked yet: cargo you transfer or trade at the carrier appears here." : "No match.", 12));
            foreach (var i in items.Take(200))
            {
                var share = tracked > 0 ? i.Count / (double)Math.Max(tracked, snap.CargoSpace) : 0;
                storage.Children.Add(Meter(i.Name, share, $"{i.Count:N0} t", i.Key == "tritium" ? Look.Info : Look.AccentText));
            }

            if (snap.HasStats && tracked != snap.CargoSpace && filter.Length == 0)
                storage.Children.Add(Kit.Dim(tracked < snap.CargoSpace
                    ? $"Tracked {tracked:N0} t of the {snap.CargoSpace:N0} t in the hold. The rest was loaded before your journal history or by other players' sales."
                    : $"Tracked {tracked:N0} t, but the hold reported {snap.CargoSpace:N0} t: something was sold to other players or moved since.", 11));

            // Odyssey goods with the bartender
            var lk = snap.Locker.Where(Match).OrderByDescending(i => i.Count).ThenBy(i => i.Name).ToList();
            var total = Math.Max(1, snap.Locker.Max(i => (int?)i.Count) ?? 1);
            if (snap.Locker.Count == 0) locker.Children.Add(Kit.Dim("Nothing known. Open the bartender on the carrier once (it writes FCMaterials.json), or sell Odyssey items to it.", 12));
            else if (lk.Count == 0) locker.Children.Add(Kit.Dim("No match.", 12));
            foreach (var i in lk.Take(300))
            {
                var have = 0;
                try
                {
                    var e = Inventory.Instance.Entries().FirstOrDefault(x => string.Equals(x.Data.Name, i.Name, StringComparison.OrdinalIgnoreCase));
                    if (e != null) have = e.Count;
                }
                catch
                {
                    // inventory loading
                }

                locker.Children.Add(Meter(i.Name, i.Count / (double)total, $"{i.Count:N0}" + (have > 0 ? $"  ·  you carry {have}" : ""), Look.Purple));
            }

            if (snap.LockerTime.HasValue) locker.Children.Add(Kit.Dim("Updated " + Ago(snap.LockerTime.Value), 11));
        }

        private static string Pretty(string role)
        {
            if (string.IsNullOrEmpty(role)) return "";
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["BlackMarket"] = "Black market", ["Captain"] = "Captain", ["Refuel"] = "Refuel", ["Repair"] = "Repair", ["Rearm"] = "Rearm",
                ["Commodities"] = "Commodities", ["VoucherRedemption"] = "Redemption office", ["Exploration"] = "Universal Cartographics",
                ["Shipyard"] = "Shipyard", ["Outfitting"] = "Outfitting", ["CarrierFuel"] = "Tritium depot", ["VistaGenomics"] = "Vista Genomics",
                ["PioneerSupplies"] = "Pioneer supplies", ["Bartender"] = "Bartender"
            };
            if (map.TryGetValue(role, out var nice)) return nice;
            return System.Text.RegularExpressions.Regex.Replace(role, "(?<=[a-z])([A-Z])", " $1");
        }

        private static string Access(string a)
        {
            switch ((a ?? "").ToLowerInvariant())
            {
                case "all": return "Everyone";
                case "none": return "Nobody";
                case "friends": return "Friends";
                case "squadron": return "Squadron";
                case "squadronfriends": return "Squadron & friends";
                case "": return "?";
                default: return a;
            }
        }

        private static string Until(DateTime utc)
        {
            var d = utc - DateTime.UtcNow;
            return d.TotalMinutes < 1 ? "<1 min" : d.TotalHours < 1 ? $"{d.TotalMinutes:0} min" : $"{(int)d.TotalHours} h {d.Minutes} min";
        }

        private async void UpdateDistance()
        {
            var a = (from.Text ?? "").Trim();
            var b = (to.Text ?? "").Trim();
            distCts?.Cancel();
            if (a.Length == 0 || b.Length == 0)
            {
                distance.Text = "";
                distance.IsVisible = false;
                return;
            }

            var cts = distCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            distance.IsVisible = true;
            distance.Foreground = Look.Dim;
            distance.Text = "Looking up " + b + "…";
            try
            {
                var ra = await Task.Run(() => CarrierData.ResolveAsync(a, cts.Token));
                var rb = await Task.Run(() => CarrierData.ResolveAsync(b, cts.Token));
                if (cts.IsCancellationRequested) return;
                if (ra.Pos == null || rb.Pos == null)
                {
                    var bad = ra.Pos == null ? (a, ra.Name) : (b, rb.Name);
                    distance.Foreground = Look.Warn;
                    distance.Text = $"Unknown system \"{bad.Item1}\"" + (bad.Item2 != null ? $": did you mean {bad.Item2}?" : ": pick a name from the suggestions.");
                    return;
                }

                CarrierInfo c;
                lock (CarrierData.Instance.Sync) c = Carrier;
                var d = CarrierData.Distance(ra.Pos, rb.Pos);
                var range = c?.Range ?? 500;
                var hops = Math.Max(1, (int)Math.Ceiling(d / (range - 8)));
                var used = ParseInt(usedBox, c?.UsedSpace ?? 0);
                var tank = ParseInt(tankBox, c?.FuelLevel ?? 0);
                var fuel = 0;
                var left = d;
                var t = tank + ParseInt(storeBox, c?.TritiumStored ?? 0);
                for (var i = 0; i < hops; i++)
                {
                    var step = Math.Min(left, range - 8);
                    var f = CarrierInfo.FuelForJump(step, used, Math.Min(1000, Math.Max(0, t - fuel)), c?.CarrierMass ?? 25000);
                    fuel += f;
                    left -= step;
                }

                distance.Foreground = Look.AccentText;
                distance.Text = $"{ra.Name} → {rb.Name}: {d:N1} ly straight · ≈ {hops} jump{(hops == 1 ? "" : "s")} · ≈ {fuel:N0} t tritium";
                if (!string.Equals(from.Text, ra.Name, StringComparison.Ordinal) && ra.Name != null) from.Text = ra.Name;
                if (!string.Equals(to.Text, rb.Name, StringComparison.Ordinal) && rb.Name != null) to.Text = rb.Name;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                distance.Foreground = Look.Warn;
                distance.Text = "Couldn't look up: " + ex.GetBaseException().Message;
            }
        }

        private void UpdateEstimate()
        {
            CarrierInfo c;
            lock (CarrierData.Instance.Sync) c = Carrier;
            if (c == null) return;
            var used = ParseInt(usedBox, c.UsedSpace);
            var tank = ParseInt(tankBox, c.FuelLevel ?? 0);
            var store = ParseInt(storeBox, c.TritiumStored);
            var full = CarrierInfo.FuelForJump(c.Range, used, tank, c.CarrierMass);
            var empty = CarrierInfo.FuelForJump(c.Range, used, 0, c.CarrierMass);
            var total = tank + store;
            // rough reach: jumps until tank + storage runs out (tank shrinking as it burns)
            var reach = 0.0;
            var t = (double)total;
            for (var i = 0; i < 500 && t > 0; i++)
            {
                var f = CarrierInfo.FuelForJump(c.Range, used, (int)Math.Min(1000, t), c.CarrierMass);
                if (f > t) break;
                t -= f;
                reach += c.Range;
            }

            estimate.Text = $"A {c.Range:0} ly jump burns {empty}–{full} t at {used:N0} t used. Tank + storage ({total:N0} t) reach ≈ {reach:N0} ly.";
        }

        private async void Plot()
        {
            CarrierInfo c;
            lock (CarrierData.Instance.Sync) c = Carrier;
            var target = (to.Text ?? "").Trim();
            var start = (from.Text ?? "").Trim();
            if (target.Length == 0)
            {
                routeStatus.Text = "Type a destination system.";
                return;
            }

            if (start.Length == 0) start = c?.System ?? "";
            plotting?.Cancel();
            var cts = plotting = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            routeOut.Children.Clear();
            routeStatus.Text = "Plotting…";
            var used = ParseInt(usedBox, c?.UsedSpace ?? 0);
            var tank = ParseInt(tankBox, c?.FuelLevel ?? 0);
            var store = ParseInt(storeBox, c?.TritiumStored ?? 0);
            var progress = new Progress<string>(m => routeStatus.Text = m);
            try
            {
                var route = await Task.Run(() => CarrierData.PlotAsync(c, start, target, used, tank, store, progress, cts.Token));
                if (cts.IsCancellationRequested) return;
                lastRoute = route;
                ShowRoute(route);
            }
            catch (OperationCanceledException)
            {
                routeStatus.Text = "Stopped.";
            }
            catch (Exception ex)
            {
                routeStatus.Text = "Couldn't plot: " + ex.Message;
            }
        }

        private void ShowRoute(CarrierRoute r)
        {
            routeOut.Children.Clear();
            if (r.Hops.Count == 0)
            {
                routeStatus.Text = r.Note ?? "Nothing to plot.";
                return;
            }

            var shortHop = r.Hops.FirstOrDefault(h => h.Short);
            routeStatus.Text = $"{r.From} → {r.To}: {r.Hops.Count} jumps · {r.TotalDistance:N0} ly (straight {r.Straight:N0} ly) · {r.TotalFuel:N0} t tritium" + (r.Note != null ? " · " + r.Note : "");
            if (shortHop != null) routeOut.Children.Add(Inset(T($"⚠ Not enough tritium from jump {shortHop.Index} ({shortHop.System}). Load more before you leave.", 12.5, Look.Bad, FontWeight.SemiBold), 10));
            foreach (var h in r.Hops)
            {
                var hop = h;
                var copy = Btn("Copy", () => Copy(this, hop.System), BtnKind.Soft, "Copy system name for the galaxy map");
                var line = $"{h.Distance:0.0} ly · {h.Fuel} t · tank {h.TankAfter:N0} t" + (h.StorageAfter > 0 || h.Refuel > 0 ? $" · storage {h.StorageAfter:N0} t" : "");
                var title = Hz(8, T($"{h.Index}.", 13, Look.Dim, FontWeight.SemiBold, false), T(h.System, 13.5, h.Short ? Look.Bad : Look.Text, FontWeight.SemiBold, false));
                if (h.Refuel > 0) title.Children.Add(Info($"+{h.Refuel} t from storage"));
                routeOut.Children.Add(Inset(Dock(copy, V(2, title, Kit.Dim(line, 11.5))), 8));
            }
        }

        /// <summary>Copy of the carrier's state so the UI never reads it while the journal thread writes it.</summary>
        private class CarrierSnapshot
        {
            public long Id;
            public string Display, Name, Callsign, System, Body, JumpTarget, JumpTargetBody, DockingAccess;
            public DateTime? LocationTime, JumpDeparture, FuelTime, StatsTime;
            public int? Fuel;
            public bool FuelEstimated, AllowNotorious, PendingDecommission, HasStats, Docked;
            public int Used, Capacity, Free, Tritium, Mass, CrewSpace, CargoSpace, Reserved, ShipPacks, ModulePacks;
            public double Range, RangeCurr;
            public long? Balance, Available;
            public double? ReservePercent;
            public List<CarrierService> Services;
            public List<CarrierItem> Cargo, Locker;
            public DateTime? LockerTime;
            public List<CarrierOrder> Orders;
            public List<(DateTime Time, string System)> Jumps;

            public CarrierSnapshot(CarrierInfo c, bool docked)
            {
                Id = c.Id;
                Display = c.Display;
                Name = string.IsNullOrEmpty(c.Name) ? null : c.Name;
                Callsign = c.Callsign;
                System = c.System;
                Body = c.Body;
                JumpTarget = c.JumpTarget;
                JumpTargetBody = c.JumpTargetBody;
                DockingAccess = c.DockingAccess;
                LocationTime = c.LocationTime;
                JumpDeparture = c.JumpDeparture;
                FuelTime = c.FuelTime;
                StatsTime = c.StatsTime;
                Fuel = c.FuelLevel;
                FuelEstimated = c.FuelEstimated;
                AllowNotorious = c.AllowNotorious;
                PendingDecommission = c.PendingDecommission;
                HasStats = c.HasStats;
                Docked = docked;
                Used = c.UsedSpace;
                Capacity = c.Capacity;
                Free = c.HasStats ? c.FreeSpace : Math.Max(0, c.Capacity - c.UsedSpace);
                Tritium = c.TritiumStored;
                Mass = c.CarrierMass;
                CrewSpace = c.CrewSpace;
                CargoSpace = c.CargoSpace;
                Reserved = c.ReservedSpace;
                ShipPacks = c.ShipPacks;
                ModulePacks = c.ModulePacks;
                Range = c.Range;
                RangeCurr = c.JumpRangeCurr > 0 ? c.JumpRangeCurr : c.Range;
                Balance = c.Balance;
                Available = c.AvailableBalance;
                ReservePercent = c.ReservePercent;
                Services = c.Services.Select(s => new CarrierService { Role = s.Role, Activated = s.Activated, Enabled = s.Enabled, CrewName = s.CrewName }).ToList();
                Cargo = c.Cargo.Values.Select(i => new CarrierItem { Key = i.Key, Name = i.Name, Count = i.Count }).ToList();
                Locker = c.Locker.Values.Select(i => new CarrierItem { Key = i.Key, Name = i.Name, Count = i.Count }).ToList();
                LockerTime = c.LockerTime;
                Orders = c.Orders.Values.ToList();
                Jumps = c.Jumps.ToList();
            }
        }
    }
}
