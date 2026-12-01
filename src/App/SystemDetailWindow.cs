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
    /// A window about one thing in a system: geological or biological signals, valuable bodies, ring hotspots, the main
    /// star, or a station / settlement with its services and market. Opened from the system info on the galaxy map.
    /// </summary>
    public class SystemDetailWindow : Window
    {
        private SystemDetailWindow(SystemLayout l, string kind, string title, string sub, Control content)
        {
            Title = $"ED Toolbox · {l.Name} · {title}";
            Width = 900;
            Height = 760;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);
            var head = V(4, T(kind.ToUpperInvariant(), 11, Look.Faint, FontWeight.SemiBold, false), Big(title), sub != null ? Kit.Dim(sub, 12.5) : null, BlueprintCard.SystemLink(l.Name));
            ((TextBlock)head.Children[1]).FontSize = 30;
            var bodies = Btn("Whole system ›", () => LayoutWindow.Open(l.Id64, l.Name), BtnKind.Soft, "Every body, signal and station in this system");
            bodies.VerticalAlignment = VerticalAlignment.Top;
            var top = Dock(bodies, head);
            top.Margin = new Thickness(0, 0, 0, 16);
            var root = new DockPanel { Margin = new Thickness(26, 18, 26, 20) };
            DockPanel.SetDock(top, Avalonia.Controls.Dock.Top);
            root.Children.Add(top);
            root.Children.Add(Scroll(content));
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
        }

        private static Window Show(SystemLayout l, string kind, string title, string sub, Control content)
        {
            var w = new SystemDetailWindow(l, kind, title, sub, content);
            w.Show();
            return w;
        }

        // ------------------------------------------------------------------ helpers

        private static string N(double? v, string fmt, string unit) => v.HasValue ? v.Value.ToString(fmt, CultureInfo.InvariantCulture) + unit : null;

        private static Control Fact(string key, string value, IBrush brush = null) =>
            string.IsNullOrEmpty(value) ? null : Cols("150,*", 8, T(key, 12, Look.Dim, FontWeight.Normal, false), T(value, 12.5, brush ?? Look.Text, FontWeight.Medium));

        private static Control Facts(params Control[] rows)
        {
            var p = new StackPanel { Spacing = 4 };
            foreach (var r in rows.Where(r => r != null)) p.Children.Add(r);
            return p;
        }

        private static WrapPanel ChipRow(IEnumerable<Border> chips)
        {
            var w = new WrapPanel();
            foreach (var c in chips.Where(c => c != null))
            {
                c.Margin = new Thickness(0, 0, 6, 6);
                w.Children.Add(c);
            }

            return w;
        }

        private static string ShortName(SystemLayout l, string body) =>
            body != null && l.Name != null && body.StartsWith(l.Name + " ", StringComparison.OrdinalIgnoreCase) ? body.Substring(l.Name.Length + 1) : body;

        private static Control BodyHeader(SystemLayout l, LayoutBody b, Control right = null) =>
            Dock(right ?? new Border(), V(1, T(b.Name, 16, Look.Text, FontWeight.SemiBold, false),
                Kit.Dim(string.Join(" · ", new[] { b.SubType, b.DistanceLs.HasValue ? $"{b.DistanceLs.Value:N0} ls" : null, b.Landable ? "landable" : null }.Where(x => !string.IsNullOrEmpty(x))), 12)));

        /// <summary>What scanning the body pays: FSS scan and DSS mapping, flagged when it's worth the trip.</summary>
        private static Control ScanValue(LayoutBody b)
        {
            if (b.EstimatedScan <= 0) return null;
            var worth = b.Valuable;
            var text = b.IsStar ? $"Scan {ShortCr(b.EstimatedScan)}" : $"Scan {ShortCr(b.EstimatedScan)} · mapped {ShortCr(b.EstimatedScan + b.EstimatedMapped)}";
            return Hz(8, worth ? AccentChip("★ worth mapping") : Chip("scan value", null, null, 11), T(text, 12.5, worth ? Look.AccentText : Look.Dim, FontWeight.SemiBold, false));
        }

        private static Border BioChip(LayoutBody b, BioOutlook o)
        {
            var range = o != null ? SystemTree.BioRange(o) : null;
            return Good($"{b.Count("Biological")} bio" + (range != null ? " · " + range : ""));
        }

        private static Control PhysicalFacts(LayoutBody b) => Facts(
            Fact("Gravity", N(b.Gravity, "0.00", " g")),
            Fact("Temperature", N(b.Temperature, "N0", " K")),
            Fact("Pressure", N(b.Pressure, "0.###", " atm")),
            Fact("Atmosphere", string.IsNullOrEmpty(b.Atmosphere) ? null : b.Atmosphere + (b.AtmosphereComposition.Count > 0 ? "  (" + string.Join(", ", b.AtmosphereComposition.OrderByDescending(a => a.Value).Take(3).Select(a => $"{a.Key} {a.Value:0.#}%")) + ")" : "")),
            Fact("Volcanism", string.IsNullOrEmpty(b.Volcanism) ? null : b.Volcanism, Look.Warn),
            Fact("Terraforming", b.Terraformable ? "Terraformable" : null, Look.Good),
            Fact("Mass", b.IsStar ? N(b.SolarMasses, "0.###", " solar masses") : N(b.EarthMasses, "0.####", " Earth masses")),
            Fact("Radius", b.IsStar ? N(b.SolarRadius, "0.###", " solar radii") : N(b.Radius, "N0", " km")),
            Fact("Day", N(b.RotationDays, "0.##", " days") + (b.TidallyLocked ? " · tidally locked" : "")),
            Fact("Year", N(b.OrbitDays, "0.##", " days")),
            Fact("Footfall", b.WasFootfalled == true ? "already walked on" : b.WasFootfalled == false ? "nobody has walked here yet" : null, b.WasFootfalled == false ? Look.Good : null));

        private static Control MaterialsRow(LayoutBody b)
        {
            if (b.Materials.Count == 0) return null;
            var rare = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Polonium", "Ruthenium", "Technetium", "Tellurium", "Yttrium", "Antimony", "Selenium", "Arsenic", "Germanium", "Niobium", "Tin", "Tungsten", "Molybdenum", "Cadmium", "Mercury", "Zirconium", "Boron" };
            return V(4, Kit.Dim("Surface materials", 11.5), ChipRow(b.Materials.OrderByDescending(m => m.Value).Select(m =>
                rare.Contains(m.Key) ? AccentChip($"{m.Key} {m.Value:0.#}%") : Chip($"{m.Key} {m.Value:0.#}%", null, null, 11))));
        }

        // ------------------------------------------------------------------ signals (geo / bio)

        public static Window OpenSignals(SystemLayout l, string signal)
        {
            var bio = signal == "Biological";
            var bodies = l.Bodies.Where(b => b.Count(signal) > 0).OrderBy(b => b.DistanceLs ?? 1e9).ToList();
            var p = new StackPanel { Spacing = 14 };
            foreach (var b in bodies)
            {
                var outlook = bio ? BioPredict.Outlook(b, l) : null;
                var card = V(10, BodyHeader(l, b, bio ? BioChip(b, outlook) : Warn($"{b.Count(signal)} geo")));
                if (bio)
                {
                    if (b.Genuses.Count > 0) card.Children.Add(ChipRow(b.Genuses.Select(g => Good(g))));
                    var species = new StackPanel { Spacing = 3 };
                    SystemTree.BioSection(b, l, species, false);
                    if (species.Children.Count > 0) card.Children.Add(Inset(species, 12));
                    else card.Children.Add(Kit.Dim("Species not known yet: scan the signals with your DSS, then use the genetic sampler.", 12));
                }
                else
                {
                    card.Children.Add(T(string.IsNullOrEmpty(b.Volcanism) || b.Volcanism.StartsWith("No", StringComparison.OrdinalIgnoreCase)
                        ? "Geological sites (fumaroles, geysers, lava spouts). Land near them and scan them with the composition scanner, or pick up materials from them."
                        : $"{b.Volcanism}: geological sites (fumaroles, geysers, lava spouts) on the surface. Scan them with the composition scanner, or pick up materials from them.", 12.5, Look.Dim));
                }

                var scan = ScanValue(b);
                if (scan != null) card.Children.Add(scan);
                card.Children.Add(PhysicalFacts(b));
                var mats = MaterialsRow(b);
                if (mats != null) card.Children.Add(mats);
                p.Children.Add(Card(card, 18));
            }

            if (bodies.Count == 0) p.Children.Add(Empty("No body with these signals is known.", "◌"));

            // other bodies in the system worth scanning
            var others = l.Bodies.Where(b => b.Valuable && !bodies.Contains(b)).OrderByDescending(b => b.EstimatedScan + b.EstimatedMapped).ToList();
            if (others.Count > 0)
            {
                var list = V(6, CardHeader("Also worth scanning here", "Valuable bodies in this system · FSS scan, then map with the DSS"));
                foreach (var b in others)
                    list.Children.Add(Dock(T(ShortCr(b.EstimatedScan + b.EstimatedMapped), 12.5, Look.AccentText, FontWeight.SemiBold, false),
                        V(0, T(b.Name, 13, Look.Text, FontWeight.SemiBold, false), Kit.Dim(string.Join(" · ", new[] { b.SubType, b.DistanceLs.HasValue ? $"{b.DistanceLs.Value:N0} ls" : null, b.Terraformable ? "terraformable" : null }.Where(x => x != null)), 11.5))));
                p.Children.Add(Card(list, 18));
            }
            var looks = bio ? bodies.Select(b => BioPredict.Outlook(b, l)).Where(o => o != null).ToList() : null;
            var total = bio && looks.Sum(o => o.MaxPayout) > 0 ? $" · {Charts.Short(looks.Sum(o => o.MinPayout))} – {ShortCr(looks.Sum(o => o.MaxPayout))} est." : "";
            return Show(l, bio ? "Biological signals" : "Geological signals", $"{bodies.Sum(b => b.Count(signal))} on {bodies.Count} bod{(bodies.Count == 1 ? "y" : "ies")}",
                bio ? "Organic life to sample with the genetic sampler (Vista Genomics buys the data)" + total : "Volcanic sites worth landing at", p);
        }

        // ------------------------------------------------------------------ valuable bodies

        public static Window OpenValuable(SystemLayout l)
        {
            var bodies = l.Bodies.Where(b => b.Valuable).OrderByDescending(b => b.EstimatedScan + b.EstimatedMapped).ToList();
            var p = new StackPanel { Spacing = 14 };
            foreach (var b in bodies)
            {
                var value = V(0, T(ShortCr(b.EstimatedScan + b.EstimatedMapped), 16, Look.AccentText, FontWeight.SemiBold, false), Kit.Dim($"scan {ShortCr(b.EstimatedScan)} · mapped {ShortCr(b.EstimatedMapped)}", 11));
                value.HorizontalAlignment = HorizontalAlignment.Right;
                p.Children.Add(Card(V(10, BodyHeader(l, b, value), PhysicalFacts(b)), 18));
            }

            if (bodies.Count == 0) p.Children.Add(Empty("No valuable body known.", "◌"));
            return Show(l, "Valuable bodies", $"{bodies.Count} valuable · {ShortCr(l.EstimatedValue)}", "Estimated exploration value (scan + map with the DSS, first discovery bonuses not included)", p);
        }

        // ------------------------------------------------------------------ ring hotspots

        public static Window OpenHotspots(SystemLayout l)
        {
            var p = new StackPanel { Spacing = 14 };
            var count = 0;
            foreach (var b in l.Bodies.Where(b => b.Rings.Any(r => r.Hotspots.Count > 0)).OrderBy(b => b.DistanceLs ?? 1e9))
            {
                var card = V(10, BodyHeader(l, b));
                foreach (var r in b.Rings.Where(r => r.Hotspots.Count > 0))
                {
                    count += r.Hotspots.Sum(h => h.Value);
                    var list = V(4, Hz(8, T(r.Name, 13.5, Look.Text, FontWeight.SemiBold, false), Chip((r.Type ?? "") + (r.IsBelt ? " belt" : " ring"), null, null, 11)));
                    foreach (var h in r.Hotspots.OrderByDescending(h => h.Value))
                    {
                        var find = Btn("Best price", () => Shell.Instance?.Open<FindCommodityView>("market", "find")?.ShowSearch(h.Key, false), BtnKind.Ghost, $"Where to sell {h.Key}");
                        list.Children.Add(Dock(find, Hz(8, Info($"{h.Value}×"), T(h.Key, 12.5, Look.Text, FontWeight.Medium, false))));
                    }

                    card.Children.Add(Inset(list, 10));
                }

                card.Children.Add(Kit.Dim("Hotspots show up after you map the ring with probes (DSS). Overlapping hotspots are the best spots to mine.", 11.5));
                p.Children.Add(Card(card, 18));
            }

            if (count == 0) p.Children.Add(Empty("No hotspots known.", "◌"));
            return Show(l, "Mining hotspots", $"{count} hotspot{(count == 1 ? "" : "s")}", "Rings and belts with mapped hotspots", p);
        }

        // ------------------------------------------------------------------ star

        public static Window OpenStar(SystemLayout l, LayoutBody star)
        {
            var p = new StackPanel { Spacing = 14 };
            var stars = l.Bodies.Where(b => b.IsStar).OrderBy(b => b.DistanceLs ?? 0).ToList();
            foreach (var b in stars)
            {
                var chips = ChipRow(new[]
                {
                    b.MainStar ? AccentChip("main star") : null,
                    b.Scoopable ? Good("scoopable") : Chip("not scoopable", null, null, 11),
                    b.SubType != null && (b.SubType.Contains("Neutron") || b.SubType.Contains("White Dwarf")) ? Warn("jet cone: FSD supercharge") : null
                });
                p.Children.Add(Card(V(10, BodyHeader(l, b), chips, Facts(
                    Fact("Spectral class", b.SpectralClass), Fact("Luminosity", b.Luminosity), Fact("Age", b.Age.HasValue ? $"{b.Age:N0} million years" : null),
                    Fact("Temperature", N(b.Temperature, "N0", " K")), Fact("Mass", N(b.SolarMasses, "0.###", " solar masses")), Fact("Radius", N(b.SolarRadius, "0.###", " solar radii")),
                    Fact("Value", b.EstimatedScan > 0 ? ShortCr(b.EstimatedScan) : null))), 18));
            }

            return Show(l, "Stars", star?.SubType ?? "Stars", $"{stars.Count} star{(stars.Count == 1 ? "" : "s")} in this system · scoopable: O B A F G K M", p);
        }

        // ------------------------------------------------------------------ station / settlement

        public static Window OpenStation(SystemLayout l, NearStation st)
        {
            var p = new StackPanel { Spacing = 14 };
            var facts = Facts(
                Fact("Type", st.Type), Fact("Orbits / on", st.Body), Fact("Distance", st.DistanceLs.HasValue ? $"{st.DistanceLs.Value:N0} ls from arrival" : null),
                Fact("Landing pads", string.Join(" · ", new[] { st.LargePads > 0 ? $"{st.LargePads} large" : null, st.MediumPads > 0 ? $"{st.MediumPads} medium" : null, st.SmallPads > 0 ? $"{st.SmallPads} small" : null }.Where(x => x != null))),
                Fact("Economy", st.Economy), Fact("Faction", st.Faction), Fact("Material trader", st.MaterialTraderType),
                Fact("Market updated", st.MarketUpdated.HasValue ? st.MarketUpdated.Value.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) : null));
            var copy = Btn("Copy station name", () => Copy(p, st.Name), BtnKind.Soft);
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(Card(V(12, CardHeader("Station"), facts, copy), 18));

            if (st.Services.Count > 0)
                p.Children.Add(Card(V(10, CardHeader("Services", $"{st.Services.Count} available"), ChipRow(st.Services.OrderBy(s => s).Select(s => Service(s)))), 18));

            if (st.Market.Count > 0)
            {
                var rows = V(2);
                rows.Children.Add(Cols("*,90,90,90", 10, Kit.Dim("Commodity", 11), Kit.Dim("Buy", 11), Kit.Dim("Sell", 11), Kit.Dim("Stock / demand", 11)));
                foreach (var g in st.Market.GroupBy(m => m.Category ?? "Other").OrderBy(g => g.Key))
                {
                    rows.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 2), Child = T(g.Key, 12.5, Look.AccentText, FontWeight.SemiBold, false) });
                    foreach (var m in g.OrderBy(m => m.Name))
                        rows.Children.Add(Cols("*,90,90,90", 10, T(m.Name + (m.Rare ? "  ★" : ""), 12, Look.Text, FontWeight.Normal, false),
                            T(m.BuyPrice > 0 ? $"{m.BuyPrice:N0}" : "—", 12, m.BuyPrice > 0 ? Look.Text : Look.Faint, FontWeight.Normal, false),
                            T(m.SellPrice > 0 ? $"{m.SellPrice:N0}" : "—", 12, Look.Text, FontWeight.Normal, false),
                            T(m.BuyPrice > 0 ? $"{m.Supply:N0}" : m.Demand > 0 ? $"{m.Demand:N0} wanted" : "", 12, Look.Dim, FontWeight.Normal, false)));
                }

                p.Children.Add(Card(V(8, CardHeader("Market", $"{st.Market.Count} commodities"), rows), 18));
            }
            else if (st.Has("Market")) p.Children.Add(Card(V(6, CardHeader("Market"), Kit.Dim("No market data for this station yet. Docking there with ED Toolbox running saves its market.", 12)), 18));

            if (st.Prohibited.Count > 0)
                p.Children.Add(Card(V(8, CardHeader("Prohibited here"), ChipRow(st.Prohibited.Select(x => Bad(x)))), 18));

            var body = l.Bodies.FirstOrDefault(b => string.Equals(b.Name, st.Body, StringComparison.OrdinalIgnoreCase));
            if (body != null && st.IsSettlement) p.Children.Add(Card(V(10, CardHeader("The body it's on"), BodyHeader(l, body), PhysicalFacts(body)), 18));

            return Show(l, st.IsSettlement ? "Settlement" : st.IsCarrier ? "Fleet carrier" : "Station", st.Name, st.Type, p);
        }

        private static Border Service(string s)
        {
            switch (s)
            {
                case "Material Trader":
                case "Technology Broker":
                case "Interstellar Factors Contact":
                    return AccentChip(s);
                case "Shipyard":
                case "Outfitting":
                    return Info(s);
                case "Vista Genomics":
                case "Universal Cartographics":
                    return Good(s);
                case "Black Market":
                    return Bad(s);
                default:
                    return Chip(s, null, null, 11);
            }
        }
    }
}
