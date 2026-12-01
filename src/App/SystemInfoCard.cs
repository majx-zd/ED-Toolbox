using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// System summary from Spansh: population, allegiance, government, economy, security, faction, powerplay, bodies
    /// and signals, stations with pad size, distance and services (market, traders, brokers…).
    /// </summary>
    public static class SystemInfoCard
    {
        private static string Short(long v) => v >= 1_000_000_000 ? $"{v / 1e9:0.##}B" : v >= 1_000_000 ? $"{v / 1e6:0.#}M" : v >= 1000 ? $"{v / 1e3:0.#}k" : v.ToString(CultureInfo.InvariantCulture);

        private static Control Row(string key, string value, IBrush brush = null) =>
            string.IsNullOrEmpty(value) ? null : Cols("110,*", 8, T(key, 12, Look.Dim, FontWeight.Normal, false), T(value, 12, brush ?? Look.Text, FontWeight.Medium));

        private static void Add(StackPanel p, Control c)
        {
            if (c != null) p.Children.Add(c);
        }

        /// <summary>Engineers, Places, Guardian sites and landmarks in this system, each clickable.</summary>
        public static void PointsOfInterest(StackPanel p, string system)
        {
            if (string.IsNullOrEmpty(system)) return;
            bool Here(string s) => string.Equals(s, system, StringComparison.OrdinalIgnoreCase);
            var rows = new List<Control>();
            Dictionary<string, EngineerStatus> status;
            lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

            foreach (var e in EngineerInfo.All.Where(e => Here(e.System)))
            {
                var name = e.Name;
                var line = Dock(EngineersPage.StatusChip(EngineersPage.StatusFor(e.Name, status)),
                    V(0, T("⚙ " + e.Name, 12.5, Look.AccentText, FontWeight.SemiBold, false), Kit.Dim((e.OnFoot ? "On-foot engineer" : "Engineer") + " · " + e.Base, 11)));
                rows.Add(Click(line, $"Open {e.Name}: unlock steps, modifications, where to get things", () => EngineerWindow.Open(name)));
            }

            foreach (var loc in LocationsData.All.Where(x => Here(x.System) && x.EngineerName == null))
            {
                var target = loc.Name;
                var line = V(0, T("◆ " + loc.Name, 12.5, Look.Text, FontWeight.SemiBold, false), Kit.Dim(string.Join(" · ", new[] { loc.Category, loc.Body }.Where(x => !string.IsNullOrEmpty(x))), 11));
                rows.Add(Click(line, (loc.Notes ?? loc.Name) + "\nOpen in Places", () => Shell.Instance?.Open<PlacesPage>("exploration", "places")?.ShowSearch(target)));
            }

            var guardian = GuardianData.All.Where(g => Here(g.System)).ToList();
            if (guardian.Count > 0)
            {
                var kinds = string.Join(", ", guardian.GroupBy(g => g.Kind ?? "site").Select(g => $"{g.Count()} {g.Key}"));
                var line = V(0, T($"◈ Guardian sites ({guardian.Count})", 12.5, Look.Info, FontWeight.SemiBold, false), Kit.Dim(kinds + " · " + string.Join(", ", guardian.Select(g => g.Body).Where(b => b != null).Distinct().Take(4)), 11));
                rows.Add(Click(line, "Open the Guardian sites list", () => Shell.Instance?.Go("surface", "guardian")));
            }

            foreach (var lm in GalaxyPage.Landmarks.Where(x => Here(x.name)))
                rows.Add(V(0, T("★ " + lm.name, 12.5, Look.Second, FontWeight.SemiBold, false), Kit.Dim(lm.note, 11)));

            if (rows.Count == 0) return;
            p.Children.Add(new Border { Margin = new Thickness(0, 6, 0, 0), Child = H("Points of interest", 13) });
            foreach (var r in rows)
            {
                var box = new Border { Background = Look.Surface2, CornerRadius = new CornerRadius(12), Child = r, Padding = new Thickness(8, 6) };
                p.Children.Add(box);
            }

            p.Children.Add(new Border { Height = 4 });
        }

        /// <summary>Wraps a chip or row so a click opens a details window.</summary>
        private static Border Click(Control c, string tip, Action open)
        {
            if (c == null) return null;
            var t = new Tap { Child = c, CornerRadius = new CornerRadius(10), Padding = new Thickness(0) };
            ToolTip.SetTip(t, tip + " (click)");
            t.Click += () => open();
            return t;
        }

        private static WrapPanel Chips(IEnumerable<Border> chips)
        {
            var w = new WrapPanel();
            foreach (var c in chips.Where(c => c != null))
            {
                c.Margin = new Thickness(0, 0, 5, 5);
                w.Children.Add(c);
            }

            return w;
        }

        public static void Fill(StackPanel p, SystemLayout l, bool compact)
        {
            if (l == null) return;
            if (l.Population > 0) Add(p, Row("Population", Short(l.Population)));
            else Add(p, Row("Population", "uninhabited", Look.Dim));
            Add(p, Row("Allegiance", l.Allegiance));
            Add(p, Row("Government", l.Government));
            Add(p, Row("Economy", l.Economy));
            Add(p, Row("Security", l.Security));
            Add(p, Row("Faction", l.Faction));
            PointsOfInterest(p, l.Name);
            if (!string.IsNullOrEmpty(l.ControllingPower) || l.Powers.Count > 0)
            {
                Add(p, Row("Powerplay", string.IsNullOrEmpty(l.ControllingPower) ? "contested" : l.ControllingPower + (string.IsNullOrEmpty(l.PowerState) ? "" : " · " + l.PowerState), Look.Purple));
                var others = l.Powers.Where(x => x != l.ControllingPower).ToList();
                if (others.Count > 0) Add(p, Row("Powers present", string.Join(", ", others), Look.Purple));
            }

            var bodiesRow = Row("Bodies", $"{l.Bodies.Count} known of {l.BodyCount}" + (l.MainStar != null ? " · " + l.MainStar.SubType : "") + "  ›");
            p.Children.Add(Click(bodiesRow, "Open the whole system: every body, signal and station", () => LayoutWindow.Open(l.Id64, l.Name)));
            p.Children.Add(Chips(new[]
            {
                l.BioSignals > 0 ? Click(Good($"{l.BioSignals} bio"), "Bodies with biological signals and their species", () => SystemDetailWindow.OpenSignals(l, "Biological")) : null,
                l.GeoSignals > 0 ? Click(Warn($"{l.GeoSignals} geo"), "Bodies with geological signals", () => SystemDetailWindow.OpenSignals(l, "Geological")) : null,
                l.ValuableBodies > 0 ? Click(AccentChip($"★ {l.ValuableBodies} valuable · {ShortCr(l.EstimatedValue)}"), "Valuable bodies and what they pay", () => SystemDetailWindow.OpenValuable(l)) : null,
                l.Hotspots > 0 ? Click(Info($"{l.Hotspots} hotspots"), "Ring hotspots for mining", () => SystemDetailWindow.OpenHotspots(l)) : null,
                l.MainStar != null ? Click(l.MainStar.Scoopable ? Info("scoopable star") : Chip("star: " + (l.MainStar.SubType ?? "?"), null, null, 11), "The stars in this system", () => SystemDetailWindow.OpenStar(l, l.MainStar)) : null
            }));

            var stations = l.AllStations.Where(s => !s.IsCarrier).OrderBy(s => s.IsSettlement).ThenByDescending(s => s.LargePads).ThenBy(s => s.DistanceLs ?? 1e9).ToList();
            var carriers = l.AllStations.Count(s => s.IsCarrier);
            if (stations.Count == 0)
            {
                p.Children.Add(Kit.Dim(carriers > 0 ? $"No stations · {carriers} fleet carrier{(carriers == 1 ? "" : "s")}" : "No stations or settlements known", 11.5));
                return;
            }

            p.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), Child = H($"Stations ({stations.Count}{(carriers > 0 ? $" + {carriers} carriers" : "")})", 13) });
            foreach (var st in stations.Take(compact ? 5 : 30))
            {
                var pad = st.LargePads > 0 ? "L" : st.MediumPads > 0 ? "M" : st.SmallPads > 0 ? "S" : "?";
                var padChip = Chip(pad, pad == "L" ? Look.GoodSoft : pad == "M" ? Look.WarnSoft : Look.Surface2, pad == "L" ? Look.Good : pad == "M" ? Look.Warn : Look.Dim, 11);
                var head = Dock(Hz(6, padChip, T(st.DistanceLs.HasValue ? $"{st.DistanceLs.Value:N0} ls" : "", 11.5, Look.Dim, FontWeight.Normal, false)),
                    V(0, T(st.Name, 12.5, Look.Text, FontWeight.SemiBold, false), Kit.Dim(st.Type + (string.IsNullOrEmpty(st.Economy) ? "" : " · " + st.Economy), 11)));
                var services = Chips(new[]
                {
                    st.Has("Market") ? Chip("Market", null, null, 10.5) : null,
                    st.Has("Material Trader") ? AccentChip("Mat trader" + (st.MaterialTraderType != null ? " · " + st.MaterialTraderType : "")) : null,
                    st.Has("Technology Broker") ? AccentChip("Tech broker") : null,
                    st.Has("Interstellar Factors Contact") ? AccentChip("IF") : null,
                    st.Has("Shipyard") ? Info("Shipyard") : null,
                    st.Has("Outfitting") ? Info("Outfitting") : null,
                    st.Has("Universal Cartographics") ? Chip("UC", null, null, 10.5) : null,
                    st.Has("Vista Genomics") ? Good("Vista") : null,
                    st.Has("Black Market") ? Bad("Black market") : null
                });
                var station = st;
                var row = new Tap { Child = V(4, head, services), Padding = new Thickness(8), CornerRadius = new CornerRadius(14), Normal = Look.Surface2 };
                row.Background = Look.Surface2;
                ToolTip.SetTip(row, "Services, market and details of " + st.Name);
                row.Click += () => SystemDetailWindow.OpenStation(l, station);
                p.Children.Add(row);
            }

            if (compact && stations.Count > 5) p.Children.Add(Kit.Dim($"+ {stations.Count - 5} more · click the system for all", 11));
        }

        /// <summary>Async loader with a cache by name, so hovering back and forth is instant.</summary>
        private static readonly Dictionary<string, SystemLayout> cache = new Dictionary<string, SystemLayout>(StringComparer.OrdinalIgnoreCase);

        public static SystemLayout Cached(string name) => name != null && cache.TryGetValue(name, out var l) ? l : null;

        public static async System.Threading.Tasks.Task<SystemLayout> LoadAsync(string name, long address, System.Threading.CancellationToken token)
        {
            if (Cached(name) is SystemLayout hit) return hit;
            var id = address > 0 ? address : await Spansh.IdForNameAsync(name, token);
            if (id == 0) return null;
            var l = await Spansh.LayoutAsync(id, token);
            if (l != null) cache[name] = l;
            return l;
        }
    }
}
