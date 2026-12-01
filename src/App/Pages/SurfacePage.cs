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
    /// <summary>Surface (SRV survey): live exobiology with radar, system bio / geo, Guardian sites, colonisation depots.</summary>
    public static class SurfacePages
    {
        public static Page Group() => new GroupPage("Surface", new List<(string, string, Func<Page>)>
        {
            ("exobiology", "Exobiology", () => new ExoPage()),
            ("signals", "Bio / geo", () => new SignalsPage()),
            ("guardian", "Guardian", () => new GuardianPage())
        });

        public static string Footfall(ExploredBody b) => b?.WasFootfalled == false ? "×5 first footfall" : null;

        public static string Range(List<SpeciesInfo> species) => species.Count == 0 ? "" : $"{ShortCr(species.Min(s => s.Reward))} – {ShortCr(species.Max(s => s.Reward))}";

        public static bool Matches(string genus, ExoSpecies o) => o.Genus != null && genus.StartsWith(o.Genus.Substring(0, Math.Min(5, o.Genus.Length)), StringComparison.OrdinalIgnoreCase);
    }

    // ====================================================================== radar

    public class Radar : Control
    {
        public class Mark
        {
            public double Lat, Lon;
            public IBrush Brush;
            public string Label;
        }

        public StatusInfo Status;
        public ExoSpecies Active;
        public List<Mark> Pois = new List<Mark>();
        public double PlanetRadius;

        public Radar()
        {
            Width = Height = 320;
            Look.Changed += InvalidateVisual;
        }

        public void Set(StatusInfo st, ExoSpecies active, List<Mark> pois, double radius)
        {
            Status = st;
            Active = active;
            Pois = pois;
            PlanetRadius = radius;
            InvalidateVisual();
        }

        public override void Render(DrawingContext ctx)
        {
            var w = Bounds.Width;
            var h = Bounds.Height;
            var c = new Point(w / 2, h / 2);
            var r0 = Math.Min(w, h) / 2 - 6;
            ctx.DrawEllipse(Look.Surface2, null, c, r0, r0);
            var st = Status;
            if (st == null || !st.HasPosition || PlanetRadius <= 0)
            {
                var t = Charts.Text("No surface position", 12, Look.Dim);
                ctx.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
                return;
            }

            var extent = 250.0;
            var samples = Active?.Samples.Select(s => LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, s[0], s[1], PlanetRadius)).ToList() ?? new List<double>();
            if (Active != null) extent = Math.Max(extent, Active.Range * 1.6);
            if (samples.Count > 0) extent = Math.Max(extent, Math.Min(5000, samples.Max() + Active.Range));
            else if (Pois.Count > 0) extent = Math.Max(extent, Math.Min(5000, Pois.Min(p => LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, p.Lat, p.Lon, PlanetRadius)) * 1.2));
            var scale = r0 / extent;
            var heading = st.Heading ?? 0;
            Point Project(double lat, double lon)
            {
                var d = LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, lat, lon, PlanetRadius);
                var a = (LiveJournal.Bearing(st.Latitude.Value, st.Longitude.Value, lat, lon) - heading) * Math.PI / 180;
                return new Point(c.X + Math.Sin(a) * d * scale, c.Y - Math.Cos(a) * d * scale);
            }

            var ring = new Pen(Look.Line, 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) };
            foreach (var f in new[] { 0.25, 0.5, 0.75, 1.0 }) ctx.DrawEllipse(null, ring, c, r0 * f, r0 * f);
            var scaleText = Charts.Text(LiveJournal.FormatDistance(extent), 11, Look.Dim);
            ctx.DrawText(scaleText, new Point(w - scaleText.Width - 8, 4));
            var north = -heading * Math.PI / 180;
            var n = Charts.Text("N", 12, Look.AccentText, FontWeight.Bold);
            ctx.DrawText(n, new Point(c.X + Math.Sin(north) * (r0 - 12) - n.Width / 2, c.Y - Math.Cos(north) * (r0 - 12) - n.Height / 2));

            if (Active != null)
            {
                for (var i = 0; i < Active.Samples.Count; i++)
                {
                    var p = Project(Active.Samples[i][0], Active.Samples[i][1]);
                    var rr = Active.Range * scale;
                    var inside = samples[i] < Active.Range;
                    var col = inside ? Look.Bad.Color : Look.Good.Color;
                    ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x26, col.R, col.G, col.B)), new Pen(new SolidColorBrush(col), 2), p, rr, rr);
                    ctx.DrawEllipse(new SolidColorBrush(col), null, p, 4, 4);
                    ctx.DrawText(Charts.Text((i + 1).ToString(), 11, Look.Text, FontWeight.SemiBold), new Point(p.X + 6, p.Y - 8));
                }
            }

            foreach (var poi in Pois)
            {
                var p = Project(poi.Lat, poi.Lon);
                var dx = p.X - c.X;
                var dy = p.Y - c.Y;
                var len = Math.Sqrt(dx * dx + dy * dy);
                if (len > r0 - 4) p = new Point(c.X + dx / len * (r0 - 4), c.Y + dy / len * (r0 - 4));
                ctx.DrawRectangle(poi.Brush, null, new RoundedRect(new Rect(p.X - 4, p.Y - 4, 8, 8), 2));
            }

            var me = new StreamGeometry();
            using (var g = me.Open())
            {
                g.BeginFigure(new Point(c.X, c.Y - 10), true);
                g.LineTo(new Point(c.X - 7, c.Y + 7));
                g.LineTo(new Point(c.X, c.Y + 3));
                g.LineTo(new Point(c.X + 7, c.Y + 7));
                g.EndFigure(true);
            }

            ctx.DrawGeometry(Look.Accent, null, me);
        }
    }

    // ====================================================================== exobiology (surface)

    public class ExoPage : Page
    {
        private readonly StackPanel body = new StackPanel { Spacing = 12 };
        private readonly StackPanel scan = new StackPanel { Spacing = 8 };
        private readonly StackPanel bio = new StackPanel { Spacing = 8 };
        private readonly StackPanel pois = new StackPanel { Spacing = 8 };
        private readonly Radar radar = new Radar();
        private readonly TextBox note = Input("Bookmark note (optional)");
        private string subtitle = "";
        public override string Title => "Exobiology";
        public override string Subtitle => subtitle;

        public ExoPage()
        {
            var left = V(18, Card(body), Card(V(12, CardHeader("Scanning", "Colony range check against your previous samples"), scan)), Card(V(12, CardHeader("Life on this body"), bio)), Card(V(12, CardHeader("Points of interest", "Codex finds, settlements, Guardian sites and your bookmarks"), pois)));
            var radarCard = Card(V(12, CardHeader("Radar", "You're the arrow, heading up"), radar,
                Kit.Dim("Circles: colony range around each sample of the species you're scanning (you must be outside all of them). Squares: points of interest.", 11.5),
                Sep(), note, Btn("📍 Bookmark this spot", () =>
                {
                    LiveJournal.Instance.AddBookmark(string.IsNullOrWhiteSpace(note.Text) ? null : note.Text.Trim());
                    note.Text = "";
                }, BtnKind.Dark)));
            radar.HorizontalAlignment = HorizontalAlignment.Center;
            var grid = Cols("*,Auto", 18, left, radarCard);
            radarCard.Width = 380;
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Scroll(V(18, OverlayManager.Controls(OverlayContent.SrvId, "the exobiology sample check and nearby points"), grid, new Border { Height = 8 }));
            Live(Refresh, f => LiveJournal.Instance.Changed += f, f => LiveJournal.Instance.StatusChanged += f);
        }

        private new void Refresh()
        {
            var lj = LiveJournal.Instance;
            StatusInfo st;
            ExploredBody b;
            ExoSpecies active;
            ExploredSystem sys;
            List<Bookmark> bookmarks;
            lock (lj.Sync)
            {
                st = lj.Status;
                b = lj.CurrentExploredBody;
                active = lj.ActiveScan;
                sys = lj.System;
                bookmarks = lj.Bookmarks.ToList();
            }

            subtitle = (sys.Name ?? "Waiting for the game") + (st.Mode.Length > 0 ? "   ·   " + st.Mode : "");
            NotifyHeader();
            body.Children.Clear();
            scan.Children.Clear();
            bio.Children.Clear();
            pois.Children.Clear();

            var bodyName = st.BodyName ?? b?.Name ?? lj.CurrentBody;
            if (bodyName == null)
            {
                body.Children.Add(Empty("Not near a planet. Approach a body (orbital cruise, landed, SRV or on foot) and this fills in live.", "◒"));
                scan.Children.Add(active != null ? T($"Unfinished scan: {active.Species} ({active.Stage}/3) on {lj.ActiveScanBody?.Name}", 13, Look.Warn) : Kit.Dim("No active scan."));
                bio.Children.Add(Kit.Dim("—"));
                pois.Children.Add(Kit.Dim("—"));
                radar.Set(st, null, new List<Radar.Mark>(), 0);
                return;
            }

            body.Children.Add(Kit.Dim("You're at", 12));
            body.Children.Add(T(SystemLayoutParser.ShortName(bodyName, sys.Name), 26, Look.Text, FontWeight.SemiBold, false));
            var chips = new WrapPanel();
            void Add(Border c)
            {
                if (c == null) return;
                c.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(c);
            }

            if (b != null)
            {
                Add(Chip(b.SubType));
                if (b.Gravity.HasValue) Add(Chip($"{b.Gravity.Value:0.00} g"));
                if (b.Temperature.HasValue) Add(Chip($"{b.Temperature.Value:N0} K"));
                Add(Chip(string.IsNullOrEmpty(b.Atmosphere) ? "no atmosphere" : b.Atmosphere));
                if (!string.IsNullOrEmpty(b.Volcanism)) Add(Chip(b.Volcanism));
                if (b.FirstDiscovery) Add(Info("★ first discovery"));
                if (SurfacePages.Footfall(b) != null) Add(Good(SurfacePages.Footfall(b)));
            }
            else Add(Chip("not scanned yet: FSS it for details"));

            if (st.HasPosition) Add(Chip($"{st.Latitude.Value:0.0000}, {st.Longitude.Value:0.0000} · {st.Heading ?? 0:0}°"));
            if (st.Mode.Length > 0) Add(AccentChip(st.Mode));
            body.Children.Add(chips);

            var radius = st.PlanetRadius ?? (b?.RadiusKm * 1000) ?? 0;
            if (active != null)
            {
                var dots = Hz(4, Enumerable.Range(1, 3).Select(i => (Control)new Border { Width = 26, Height = 8, CornerRadius = new CornerRadius(4), Background = i <= active.Stage ? Look.Good : Look.Surface2 }).ToArray());
                dots.VerticalAlignment = VerticalAlignment.Center;
                var value = active.Reward * (b?.WasFootfalled == false ? 5 : 1);
                scan.Children.Add(Hz(12, T(active.Species, 20, Look.Text, FontWeight.SemiBold, false), dots));
                scan.Children.Add(Kit.Dim($"Sample {Math.Min(active.Stage + 1, 3)} of 3 next   ·   {ShortCr(value)}   ·   colony range {active.Range} m"));
                if (st.HasPosition && radius > 0 && active.Samples.Count > 0)
                {
                    var distances = active.Samples.Select(s => LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, s[0], s[1], radius)).ToList();
                    var nearest = distances.Min();
                    var ok = nearest >= active.Range;
                    scan.Children.Add(new Border { Background = ok ? Look.GoodSoft : Look.BadSoft, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10),
                        Child = T(ok ? $"✓ OK to sample: nearest previous sample is {LiveJournal.FormatDistance(nearest)} away" : $"✗ Too close: move {LiveJournal.FormatDistance(active.Range - nearest)} further", 15, ok ? Look.Good : Look.Bad, FontWeight.SemiBold) });
                    for (var i = 0; i < active.Samples.Count; i++)
                    {
                        var s = active.Samples[i];
                        var bearing = LiveJournal.Bearing(st.Latitude.Value, st.Longitude.Value, s[0], s[1]);
                        scan.Children.Add(Dock(T($"{LiveJournal.FormatDistance(distances[i])}  {Arrow(bearing - (st.Heading ?? 0))} {bearing:0}°", 13, distances[i] >= active.Range ? Look.Dim : Look.Bad, FontWeight.Medium, false), T($"Sample {i + 1}", 13, Look.Text, FontWeight.Normal, false)));
                    }
                }
                else if (active.Samples.Count == 0) scan.Children.Add(Kit.Dim("Sample positions are recorded from now on.", 11.5));
            }
            else scan.Children.Add(Kit.Dim("Not scanning. Use the genetic sampler on a plant: the range check appears here and on the overlay."));

            if (b != null && (b.Count("Biological") > 0 || b.Organics.Count > 0))
            {
                var total = Math.Max(b.Count("Biological"), b.Organics.Count);
                bio.Children.Add(Meter($"{b.BioDone} of {total} species done", b.BioDone / (double)Math.Max(1, total), SurfacePages.Footfall(b) ?? ""));
                foreach (var o in b.Organics.Values)
                {
                    var bonus = b.WasFootfalled == false ? 5 : 1;
                    var right = T(ShortCr(o.Reward * bonus), 13, o.Complete ? Look.Dim : Look.AccentText, FontWeight.SemiBold, false);
                    bio.Children.Add(Inset(Dock(right, V(0, T($"{(o.Complete ? "✓ " : "")}{o.Species}", 13.5, o.Complete ? Look.Dim : Look.Text, FontWeight.Medium, false), Kit.Dim($"{o.Stage}/3 samples · range {o.Range} m", 11.5))), 10));
                }

                foreach (var g in b.Genuses.Where(g => !b.Organics.Values.Any(o => SurfacePages.Matches(g, o))))
                {
                    var species = BioData.SpeciesOf(g);
                    bio.Children.Add(Inset(Dock(T(SurfacePages.Range(species), 12.5, Look.Dim, FontWeight.Medium, false), V(0, T("○ " + g, 13.5, Look.Text, FontWeight.Medium, false), Kit.Dim($"not scanned yet · range {BioData.ColonyRange(g)} m", 11.5))), 10));
                }

                if (b.Genuses.Count == 0 && b.Count("Biological") > b.Organics.Count) bio.Children.Add(Kit.Dim($"{b.Count("Biological") - b.Organics.Count} unknown: map the body with probes (DSS) to reveal the genuses."));
            }
            else bio.Children.Add(Kit.Dim("No biological signals on this body."));

            var marks = new List<(Radar.Mark mark, string kind, Bookmark bm)>();
            if (b != null)
                foreach (var p in b.Pois) marks.Add((new Radar.Mark { Lat = p.Lat, Lon = p.Lon, Brush = p.Kind == "Settlement" ? Look.Info : Look.Purple, Label = p.Name }, p.Kind + (p.Note != null ? ", " + p.Note : ""), null));
            var shortBody = SystemLayoutParser.ShortName(bodyName, sys.Name);
            foreach (var g in GuardianData.InSystem(sys.Address, sys.Name).Where(g => g.Lat.HasValue && string.Equals(g.Body, shortBody, StringComparison.OrdinalIgnoreCase)))
                marks.Add((new Radar.Mark { Lat = g.Lat.Value, Lon = g.Lon.Value, Brush = Look.Warn, Label = g.Title }, "Guardian" + (g.Heading.HasValue ? $", site heading {g.Heading}°" : ""), null));
            foreach (var bm in bookmarks.Where(x => string.Equals(x.Body, bodyName, StringComparison.OrdinalIgnoreCase)))
                marks.Add((new Radar.Mark { Lat = bm.Lat, Lon = bm.Lon, Brush = Look.Accent, Label = "📍 " + (bm.Note ?? "Bookmark " + bm.Time.ToString("g", CultureInfo.CurrentCulture)) }, "Bookmark", bm));

            if (marks.Count == 0) pois.Children.Add(Kit.Dim("None yet. Codex scans, settlements you approach, known Guardian sites and your bookmarks show up here with bearing and distance."));
            foreach (var (m, kind, bm) in marks.OrderBy(x => st.HasPosition && radius > 0 ? LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, x.mark.Lat, x.mark.Lon, radius) : 0))
            {
                var where = "";
                if (st.HasPosition && radius > 0)
                {
                    var d = LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, m.Lat, m.Lon, radius);
                    var bearing = LiveJournal.Bearing(st.Latitude.Value, st.Longitude.Value, m.Lat, m.Lon);
                    where = $"{LiveJournal.FormatDistance(d)}  {Arrow(bearing - (st.Heading ?? 0))} {bearing:0}°";
                }

                var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = m.Brush, VerticalAlignment = VerticalAlignment.Center };
                var right = Hz(8, T(where, 13, Look.Text, FontWeight.SemiBold, false), bm != null ? Btn("Delete", () => LiveJournal.Instance.RemoveBookmark(bm), BtnKind.Ghost) : null);
                right.VerticalAlignment = VerticalAlignment.Center;
                pois.Children.Add(Inset(Dock(right, Hz(10, dot, V(0, T(m.Label, 13, Look.Text, FontWeight.Medium, false), Kit.Dim($"{kind} · {m.Lat:0.0000}, {m.Lon:0.0000}", 11.5)))), 10));
            }

            radar.Set(st, radius > 0 ? active : null, radius > 0 ? marks.Select(x => x.mark).ToList() : new List<Radar.Mark>(), radius);
        }
    }

    // ====================================================================== bio / geo in the system

    public class SignalsPage : Page
    {
        private readonly WrapPanel cards = new WrapPanel();
        private string subtitle = "";
        public override string Title => "Bio / geo signals";
        public override string Subtitle => subtitle;

        public SignalsPage()
        {
            Content = Scroll(cards);
            Live(Refresh, f => LiveJournal.Instance.Changed += f);
        }

        private new void Refresh()
        {
            var lj = LiveJournal.Instance;
            ExploredSystem sys;
            List<ExploredBody> bodies;
            lock (lj.Sync)
            {
                sys = lj.System;
                bodies = sys.Bodies.Values.Where(b => b.Count("Biological") > 0 || b.Count("Geological") > 0 || b.Organics.Count > 0 || b.Count("Thargoid") + b.Count("Guardian") > 0).OrderBy(b => b.DistanceLs ?? 0).ToList();
            }

            subtitle = sys.Name ?? "Waiting for the game";
            NotifyHeader();
            cards.Children.Clear();
            if (bodies.Count == 0)
            {
                cards.Children.Add(Card(Empty("No biological or geological signals found yet. Honk and scan with the FSS: bodies with signals appear here.", "◒")));
                return;
            }

            foreach (var b in bodies)
            {
                var content = V(10);
                content.Children.Add(Dock(b.Landable ? Good("landable") : Chip("not landable"), V(0, T(SystemLayoutParser.ShortName(b.Name, sys.Name), 17, Look.Text, FontWeight.SemiBold, false),
                    Kit.Dim($"{b.SubType}{(b.DistanceLs.HasValue ? $" · {b.DistanceLs.Value:N0} ls" : "")}{(b.Gravity.HasValue ? $" · {b.Gravity.Value:0.00} g" : "")}", 11.5))));
                var sig = new WrapPanel();
                foreach (var s in b.Signals)
                {
                    var c = s.Key == "Biological" ? Good($"{s.Value} biological") : s.Key == "Geological" ? Warn($"{s.Value} geological") : Info($"{s.Value} {s.Key.ToLowerInvariant()}");
                    c.Margin = new Thickness(0, 0, 6, 0);
                    sig.Children.Add(c);
                }

                content.Children.Add(sig);
                if (b.Count("Biological") > 0)
                {
                    var total = Math.Max(b.Count("Biological"), b.Organics.Count);
                    content.Children.Add(Meter("Exobiology", b.BioDone / (double)Math.Max(1, total), $"{b.BioDone}/{total}" + (b.WasFootfalled == false ? " · ×5" : "")));
                    foreach (var o in b.Organics.Values) content.Children.Add(Dock(Kit.Dim(ShortCr(o.Reward), 12), T($"{(o.Complete ? "✓" : "…")} {o.Species} {o.Stage}/3", 12.5, o.Complete ? Look.Dim : Look.Text, FontWeight.Normal, false)));
                    foreach (var g in b.Genuses.Where(g => !b.Organics.Values.Any(o => SurfacePages.Matches(g, o))))
                        content.Children.Add(Dock(Kit.Dim(SurfacePages.Range(BioData.SpeciesOf(g)), 12), T("○ " + g, 12.5, Look.Text, FontWeight.Normal, false)));
                    if (b.Genuses.Count == 0) content.Children.Add(Kit.Dim("Genuses unknown: map with probes.", 11.5));
                }

                var card = Card(content, 18);
                card.Width = 360;
                card.Margin = new Thickness(0, 0, 18, 18);
                cards.Children.Add(card);
            }
        }
    }

    // ====================================================================== guardian

    public class GuardianPage : Page
    {
        private readonly StackPanel here = new StackPanel { Spacing = 8 };
        private readonly StackPanel nearest = new StackPanel { Spacing = 8 };
        public override string Title => "Guardian sites";
        public override string Subtitle => "Ruins, structures and beacons from SrvSurvey's community surveys";

        public GuardianPage()
        {
            var grid = Cols("*,*", 18, Card(V(12, CardHeader("In this system"), here)), Card(V(12, CardHeader("Nearest sites", "From your current position"), nearest)));
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Scroll(grid);
            Live(Refresh, f => LiveJournal.Instance.Changed += f);
        }

        private new void Refresh()
        {
            var lj = LiveJournal.Instance;
            ExploredSystem sys;
            lock (lj.Sync) sys = lj.System;
            here.Children.Clear();
            nearest.Children.Clear();
            var sites = GuardianData.InSystem(sys.Address, sys.Name).ToList();
            if (sites.Count == 0) here.Children.Add(Kit.Dim("No known Guardian sites in " + (sys.Name ?? "this system") + "."));
            foreach (var g in sites.OrderBy(g => g.Body))
                here.Children.Add(Inset(V(2, T($"{g.Body}: {g.Title}", 13.5, Look.Text, FontWeight.Medium), Kit.Dim(string.Join(" · ", new[] { g.Lat.HasValue ? $"{g.Lat:0.0000}, {g.Lon:0.0000}" : null, g.Ls.HasValue ? $"{g.Ls:N0} ls" : null, g.Related != null ? "points to " + g.Related : null }.Where(x => x != null)), 11.5)), 12));

            var pos = sys.StarPos;
            if (pos == null)
            {
                nearest.Children.Add(Kit.Dim("Your position is unknown until you jump."));
                return;
            }

            foreach (var x in GuardianData.All.Where(g => g.Pos != null && g.Pos.Length == 3).GroupBy(g => g.System)
                                              .Select(grp => new { System = grp.Key, Sites = grp.ToList(), Distance = LocationsData.Distance(pos, grp.First().Pos) ?? 0 })
                                              .OrderBy(x => x.Distance).Take(15))
            {
                var kinds = string.Join(", ", x.Sites.GroupBy(s => s.Kind == "Ruins" ? "ruins" : s.Kind == "Beacon" ? "beacon" : "structure").Select(k => $"{k.Count()} {k.Key}"));
                var system = x.System;
                var right = Hz(8, T($"{x.Distance:N1} ly", 13, Look.AccentText, FontWeight.SemiBold, false), Btn("Copy", () => Copy(this, system), BtnKind.Ghost));
                right.VerticalAlignment = VerticalAlignment.Center;
                nearest.Children.Add(Inset(Dock(right, V(0, T(x.System, 13.5, Look.Text, FontWeight.Medium, false), Kit.Dim($"{kinds} · bodies {string.Join(", ", x.Sites.Select(s => s.Body).Distinct())}", 11.5))), 10));
            }
        }
    }

    // ====================================================================== colonisation

    public class ColonyPage : Page
    {
        private readonly StackPanel list = new StackPanel { Spacing = 18 };
        private string subtitle = "";
        public override string Title => "Colonisation";
        public override string Subtitle => subtitle;

        public ColonyPage()
        {
            Content = Scroll(list);
            Live(Refresh, f => LiveJournal.Instance.Changed += f);
        }

        private new void Refresh()
        {
            var lj = LiveJournal.Instance;
            List<ConstructionDepot> depots;
            Dictionary<string, int> cargo;
            long? docked;
            int capacity;
            lock (lj.Sync)
            {
                depots = lj.Depots.Values.OrderBy(d => d.Complete).ThenByDescending(d => d.Updated).ToList();
                cargo = new Dictionary<string, int>(lj.Cargo, StringComparer.OrdinalIgnoreCase);
                docked = lj.DockedMarket;
                capacity = lj.CargoCapacity;
            }

            subtitle = "In your hold: " + (cargo.Count == 0 ? "nothing" : string.Join(", ", cargo.Select(c => $"{c.Value} {c.Key}"))) + (capacity > 0 ? $"   ·   capacity {capacity} t" : "");
            NotifyHeader();
            list.Children.Clear();
            if (depots.Count == 0)
            {
                list.Children.Add(Card(Empty("No construction depots seen yet. Dock at a colonisation ship or construction site: its shopping list is recorded from the journal and kept between sessions.", "⌂")));
                return;
            }

            foreach (var d in depots)
            {
                var market = d.MarketId;
                var status = d.Complete ? Good("complete") : d.Failed ? Bad("failed") : AccentChip($"{d.Progress:P1} delivered");
                var head = Dock(Hz(8, docked == d.MarketId ? Info("docked") : null, status, Btn("Forget", () => LiveJournal.Instance.RemoveDepot(market), BtnKind.Ghost)), V(2, T(d.Title, 18, Look.Text, FontWeight.SemiBold, false),
                    Kit.Dim($"{d.Remaining:N0} t still needed" + (capacity > 0 && d.Remaining > 0 ? $" · ≈ {Math.Ceiling(d.Remaining / (double)capacity):N0} trips of {capacity} t" : "") + $" · updated {d.Updated.ToLocalTime():g}", 12)));
                var rows = new StackPanel { Spacing = 8 };
                foreach (var n in d.Needs.OrderByDescending(n => n.Remaining).ThenBy(n => n.Name))
                {
                    if (n.Remaining == 0 && d.Needs.Count > 12) continue;
                    var inHold = cargo.TryGetValue(n.Key ?? "", out var c) ? c : 0;
                    var toBuy = Math.Max(0, n.Remaining - inHold);
                    var right = n.Remaining == 0 ? "✓ done" : $"{n.Provided:N0} / {n.Required:N0}" + (inHold > 0 ? $" · {inHold} in hold" : "") + (toBuy > 0 ? $" · buy {toBuy:N0}" : " · hold covers it");
                    rows.Children.Add(Meter(n.Name, n.Required > 0 ? n.Provided / (double)n.Required : 1, right, n.Remaining == 0 ? (IBrush)Look.Good : inHold >= n.Remaining ? Look.Info : Look.Accent));
                }

                var bar = new HatchBar { Value = d.Progress, Height = 10, Fill = d.Complete ? (IBrush)Look.Good : Look.Accent };
                list.Children.Add(Card(V(14, head, bar, rows)));
            }

            list.Children.Add(Kit.Dim("Delivered amounts update when you dock at the depot (the game writes its list then) and with each contribution.", 11.5));
        }
    }
}
