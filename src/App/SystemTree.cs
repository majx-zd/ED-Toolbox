using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// System layout as a tree: stars, planets, rings, stations and settlements with signal / service chips. Click an
    /// item for its details card (beside the tree, or in a flyout when narrow); hover for a quick tooltip.
    /// </summary>
    public class SystemTree : UserControl
    {
        private readonly StackPanel rows = new StackPanel { Spacing = 2 };
        private readonly StackPanel details = new StackPanel { Spacing = 8 };
        private readonly Border detailsCard;
        private readonly bool side;
        private CancellationTokenSource cts;
        private SystemLayout layout;
        private Tap selected;
        private object selectedTag;
        private readonly Func<string, int?> have;
        public string Status { get; private set; }
        public event Action<string> StatusChanged;
        public SystemLayout Layout => layout;

        public SystemTree(bool sideDetails = true)
        {
            side = sideDetails;
            have = name => Inventory.Instance.Entries().FirstOrDefault(e => string.Equals(e.Data.Name, name, StringComparison.OrdinalIgnoreCase))?.Count;
            var treeScroll = Scroll(rows);
            treeScroll.Padding = new Thickness(0, 0, 10, 0);
            if (side)
            {
                detailsCard = Inset(Scroll(details), 18);
                detailsCard.Background = Look.Surface2;
                var grid = Cols("*,360", 16, treeScroll, detailsCard);
                Content = grid;
            }
            else Content = treeScroll;

            // bookmarks added or edited elsewhere (or from the details here): redraw the marks, keep the selection
            Action changed = () => Ui(() =>
            {
                if (layout != null) Build(selectedTag);
            });
            AttachedToVisualTree += (s, e) => SystemBookmarks.Instance.Changed += changed;
            DetachedFromVisualTree += (s, e) => SystemBookmarks.Instance.Changed -= changed;
        }

        public void Clear(string message)
        {
            cts?.Cancel();
            layout = null;
            rows.Children.Clear();
            details.Children.Clear();
            if (message != null) rows.Children.Add(Empty(message, "✦"));
        }

        public async Task LoadAsync(long id64, string name)
        {
            cts?.Cancel();
            var my = new CancellationTokenSource();
            Clear("Loading " + name + "…");
            cts = my;
            try
            {
                var l = await Spansh.LayoutAsync(id64, my.Token);
                if (my.IsCancellationRequested) return;
                SetLayout(l);
            }
            catch (Spansh.NotFoundException)
            {
                if (my.IsCancellationRequested) return;
                Clear(name + ": Spansh has no data for this system. Probably nobody has scanned and uploaded it yet: a possible first discovery!");
                Status = "No data for " + name + ".";
                StatusChanged?.Invoke(Status);
            }
            catch (OperationCanceledException)
            {
                // another system chosen
            }
            catch (Exception ex)
            {
                if (my.IsCancellationRequested) return;
                Clear("Couldn't load " + name + " from Spansh: " + ex.GetBaseException().Message);
            }
        }

        public void SetLayout(SystemLayout l)
        {
            layout = l;
            Build();
        }

        // ------------------------------------------------------------------ colours

        public static Color BodyColor(LayoutBody b)
        {
            var st = b.SubType ?? "";
            if (b.IsStar)
            {
                if (st.StartsWith("Neutron")) return Color.FromRgb(0x9F, 0xE8, 0xFF);
                if (st.StartsWith("White Dwarf")) return Color.FromRgb(0xE8, 0xEC, 0xFF);
                if (st.IndexOf("Black Hole", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromRgb(0x30, 0x30, 0x38);
                switch (st.Length > 0 ? st[0] : ' ')
                {
                    case 'O': return Color.FromRgb(0x9B, 0xB0, 0xFF);
                    case 'B': return Color.FromRgb(0xAA, 0xBF, 0xFF);
                    case 'A': return Color.FromRgb(0xD8, 0xDE, 0xFF);
                    case 'F': return Color.FromRgb(0xFF, 0xF1, 0xD0);
                    case 'G': return Color.FromRgb(0xFF, 0xE0, 0x5E);
                    case 'K': return Color.FromRgb(0xFF, 0xAE, 0x52);
                    case 'M': return Color.FromRgb(0xFF, 0x6B, 0x4B);
                    case 'L': return Color.FromRgb(0xD0, 0x4A, 0x3A);
                    case 'T': return Color.FromRgb(0xA0, 0x40, 0x60);
                    case 'Y': return Color.FromRgb(0x80, 0x50, 0x50);
                    default: return Color.FromRgb(0xFF, 0xD0, 0x80);
                }
            }

            if (st.StartsWith("Earth")) return Color.FromRgb(0x2E, 0xA8, 0x62);
            if (st == "Water world") return Color.FromRgb(0x3A, 0x6C, 0xF0);
            if (st == "Ammonia world") return Color.FromRgb(0xB0, 0x8A, 0x3A);
            if (st.StartsWith("High metal")) return Color.FromRgb(0xA0, 0x90, 0x80);
            if (st.StartsWith("Metal-rich") || st.StartsWith("Metal rich")) return Color.FromRgb(0x78, 0x70, 0x6C);
            if (st.StartsWith("Icy")) return Color.FromRgb(0xA8, 0xE0, 0xE8);
            if (st.StartsWith("Rocky Ice") || st.StartsWith("Rocky ice")) return Color.FromRgb(0x9C, 0xB8, 0xB8);
            if (st.StartsWith("Rocky")) return Color.FromRgb(0x96, 0x74, 0x56);
            if (st.IndexOf("Water giant", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromRgb(0x3A, 0x7A, 0xFF);
            if (st.IndexOf("Helium", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromRgb(0xC8, 0xC0, 0xA0);
            if (st.IndexOf("ammonia-based life", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromRgb(0xC8, 0x90, 0x50);
            if (st.IndexOf("water-based life", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromRgb(0x50, 0xA0, 0xC8);
            if (st.IndexOf("gas giant", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromRgb(0xE0, 0x68, 0x80);
            return Color.FromRgb(0x88, 0x88, 0x88);
        }

        private static double BodySize(LayoutBody b)
        {
            if (b.IsStar) return b.MainStar ? 30 : 24;
            var st = b.SubType ?? "";
            if (st.IndexOf("giant", StringComparison.OrdinalIgnoreCase) >= 0) return 22;
            var r = b.Radius ?? 2000;
            return Math.Max(10, Math.Min(20, 8 + r / 900));
        }

        private static Color StationColor(NearStation st)
        {
            if (st.IsCarrier) return Color.FromRgb(0x90, 0x90, 0x98);
            if (st.IsSettlement) return Color.FromRgb(0x7C, 0xD6, 0x3C);
            if ((st.Type ?? "").IndexOf("Construction", StringComparison.OrdinalIgnoreCase) >= 0) return Color.FromRgb(0xFF, 0xA0, 0x20);
            if ((st.Type ?? "").IndexOf("Starport", StringComparison.OrdinalIgnoreCase) >= 0 || st.Type == "Asteroid base") return Color.FromRgb(0x30, 0xC8, 0xF0);
            if (st.Type == "Outpost") return Color.FromRgb(0xF0, 0x50, 0xC0);
            return Color.FromRgb(0x40, 0x90, 0xFF);
        }

        // ------------------------------------------------------------------ tree

        private void Build(object keep = null)
        {
            rows.Children.Clear();
            Item(0, SystemHeader(), layout);
            foreach (var b in layout.Roots) BodyItem(b, 1);
            if (layout.UnassignedStations.Count > 0)
            {
                rows.Children.Add(new Border { Margin = new Thickness(28, 10, 0, 4), Child = Kit.Dim($"Orbital stations and carriers ({layout.UnassignedStations.Count}, body unknown)", 12) });
                foreach (var st in layout.UnassignedStations.OrderBy(s => s.IsCarrier).ThenBy(s => s.DistanceLs ?? 0)) StationItem(st, 1);
            }

            Status = $"{layout.Bodies.Count} of {layout.BodyCount} bodies known  ·  {layout.Ports} stations  ·  {layout.Settlements} settlements  ·  ≈ {ShortCr(layout.EstimatedValue)} (scan + map)  ·  Spansh / EDDN";
            StatusChanged?.Invoke(Status);
            var again = keep == null ? null : rows.Children.OfType<Tap>().FirstOrDefault(t => ReferenceEquals(t.Tag, keep));
            if (again != null) Select(again, keep);
            else Select(rows.Children.OfType<Tap>().FirstOrDefault(), layout);
        }

        private static Border Badge(string text, IBrush back, IBrush fore)
        {
            var c = Chip(text, back, fore, 10.5);
            c.Margin = new Thickness(6, 2, 0, 2);
            c.Padding = new Thickness(6, 2);
            c.VerticalAlignment = VerticalAlignment.Center;
            return c;
        }

        private Tap Item(int depth, Control content, object tag)
        {
            var tap = new Tap { Child = content, Padding = new Thickness(8 + depth * 22, 6, 8, 6), CornerRadius = new CornerRadius(12), ActiveBrush = Look.AccentSoft };
            tap.Tag = tag;
            tap.Click += () => Select(tap, tag);
            ToolTip.SetShowDelay(tap, 450);
            tap.PointerEntered += (s, e) =>
            {
                if (ToolTip.GetTip(tap) == null) ToolTip.SetTip(tap, TipCard(tag));
            };
            rows.Children.Add(tap);
            return tap;
        }

        /// <summary>Compact hover card in the app's own colours (not the default tooltip style).</summary>
        private ToolTip TipCard(object tag)
        {
            var p = new StackPanel { Spacing = 6, Width = 320 };
            Fill(tag, p, true);
            return new ToolTip
            {
                Content = p,
                Background = Look.Surface,
                Foreground = Look.Text,
                BorderBrush = Look.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16, 14),
                MaxWidth = 380
            };
        }

        private void Select(Tap tap, object tag)
        {
            if (selected != null) selected.Active = false;
            selected = tap;
            selectedTag = tag;
            if (tap != null) tap.Active = true;
            if (side)
            {
                details.Children.Clear();
                Fill(tag, details);
            }
            else if (tap != null && tag != null)
            {
                var p = new StackPanel { Spacing = 8, Width = 380 };
                Fill(tag, p);
                new Flyout { Content = Scroll(p), Placement = Avalonia.Controls.PlacementMode.LeftEdgeAlignedTop }.ShowAt(tap);
            }
        }

        private Control SystemHeader()
        {
            var p = Hz(0, T(layout.Name, 16, Look.Text, FontWeight.SemiBold, false));
            if (layout.BioSignals > 0) p.Children.Add(Badge($"BIO {layout.BioSignals}", Look.GoodSoft, Look.Good));
            if (layout.GeoSignals > 0) p.Children.Add(Badge($"GEO {layout.GeoSignals}", Look.WarnSoft, Look.Warn));
            if (layout.ValuableBodies > 0) p.Children.Add(Badge($"★ {layout.ValuableBodies}", Look.AccentSoft, Look.AccentText));
            if (!string.IsNullOrEmpty(layout.ControllingPower)) p.Children.Add(Badge(layout.ControllingPower, Look.InfoSoft, Look.Purple));
            if (SystemBookmarks.Instance.SystemOnly(layout.Id64, layout.Name) != null) p.Children.Add(Badge("🔖 BOOKMARKED", Look.WarnSoft, Look.Warn));
            return p;
        }

        private void BodyItem(LayoutBody b, int depth)
        {
            var size = BodySize(b);
            var color = BodyColor(b);
            var dot = new Grid { Width = 34, Height = Math.Max(size, 18) };
            dot.Children.Add(new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(color), Stroke = b.IsStar ? new SolidColorBrush(Color.FromArgb(0x70, color.R, color.G, color.B)) : null, StrokeThickness = b.IsStar ? 4 : 0 });
            if (b.Rings.Any(r => !r.IsBelt)) dot.Children.Add(new Ellipse { Width = size + 12, Height = size / 2.6, Stroke = new SolidColorBrush(Color.FromRgb(0xC8, 0xB8, 0x90)), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center });
            var name = T(SystemLayoutParser.ShortName(b.Name, layout.Name), 14, Look.Text, FontWeight.SemiBold, false);
            name.VerticalAlignment = VerticalAlignment.Center;
            var sub = T("  " + (b.SubType ?? ""), 11.5, Look.Dim, FontWeight.Normal, false);
            sub.VerticalAlignment = VerticalAlignment.Center;
            var p = new WrapPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(dot);
            p.Children.Add(name);
            p.Children.Add(sub);
            var mark = SystemBookmarks.Instance.ForBody(layout.Id64, layout.Name, b);
            if (mark != null) p.Children.Add(Badge("🔖 " + (mark.Reason ?? "BOOKMARKED").ToUpperInvariant(), Look.WarnSoft, Look.Warn));
            if (b.Scoopable) p.Children.Add(Badge("SCOOP", Look.InfoSoft, Look.Info));
            var bioLook = BioPredict.Outlook(b, layout);
            if (bioLook != null)
            {
                                p.Children.Add(Badge($"BIO {bioLook.Signals}" + (bioLook.MaxPayout > 0 ? "  ·  " + (bioLook.MinPayout == bioLook.MaxPayout ? Charts.Short(bioLook.MaxPayout) : Charts.Short(bioLook.MinPayout) + "–" + Charts.Short(bioLook.MaxPayout)) + " cr" : ""), Look.GoodSoft, Look.Good));
                var ff = FootfallBadge(bioLook);
                if (ff != null) p.Children.Add(ff);
            }

            if (b.Count("Geological") > 0) p.Children.Add(Badge($"GEO {b.Count("Geological")}", Look.WarnSoft, Look.Warn));
            foreach (var special in new[] { "Thargoid", "Guardian" })
                if (b.Count(special) > 0) p.Children.Add(Badge($"{special.ToUpperInvariant()} {b.Count(special)}", Look.WarnSoft, Look.Warn));
            if (b.Count("Human") > 0) p.Children.Add(Badge($"HUMAN {b.Count("Human")}", Look.Surface2, Look.Dim));
            if (b.Landable) p.Children.Add(Badge("Landable", Look.GoodSoft, Look.Good));
            if (b.Gravity.HasValue && !b.IsStar) p.Children.Add(Badge($"Gravity {b.Gravity.Value:0.00} g", b.Gravity > 2 ? Look.WarnSoft : Look.Surface2, b.Gravity > 2 ? Look.Warn : Look.Text));
            if (b.Terraformable && !b.IsStar) p.Children.Add(Badge("TF", Look.AccentSoft, Look.AccentText));
            if (b.Rings.Any(r => r.Hotspots.Count > 0)) p.Children.Add(Badge("HOTSPOTS", Look.InfoSoft, Look.Purple));
            if (b.Valuable) p.Children.Add(Badge("★ " + ShortCr(b.EstimatedScan + b.EstimatedMapped), Look.AccentSoft, Look.AccentText));
            if (b.DistanceLs.HasValue) p.Children.Add(Badge($"{b.DistanceLs.Value:N0} ls", Look.Surface2, Look.Dim));
            Item(depth, p, b);
            foreach (var belt in b.Rings)
            {
                var icon = T(belt.IsBelt ? "⁘" : "◎", 16, belt.IsBelt ? Look.Dim : new SolidColorBrush(Color.FromRgb(0xC8, 0xB8, 0x90)), FontWeight.Normal, false);
                icon.Width = 34;
                icon.TextAlignment = TextAlignment.Center;
                var bp = Hz(0, icon, T(SystemLayoutParser.ShortName(belt.Name, layout.Name), 13, Look.Text, FontWeight.Medium, false), T("  " + belt.Type + (belt.IsBelt ? " belt" : " ring"), 11.5, Look.Dim, FontWeight.Normal, false));
                if (belt.Hotspots.Count > 0) bp.Children.Add(Badge("HOTSPOTS " + belt.Hotspots.Sum(h => h.Value), Look.InfoSoft, Look.Purple));
                Item(depth + 1, bp, belt);
            }

            foreach (var st in b.Stations.OrderBy(s => s.IsSettlement).ThenBy(s => s.Name)) StationItem(st, depth + 1);
            foreach (var c in b.Children) BodyItem(c, depth + 1);
        }

        private void StationItem(NearStation st, int depth)
        {
            var sq = new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(StationColor(st)), Margin = new Thickness(11, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var p = Hz(0, sq, T(st.Name, 13, Look.Info, FontWeight.Medium, false), T("  " + st.Type, 11.5, Look.Dim, FontWeight.Normal, false));
            if (st.Pads.Length > 0) p.Children.Add(Badge(st.Pads, Look.Surface2, Look.Text));
            if (st.Has("Material Trader")) p.Children.Add(Badge("MAT TRADER" + (st.MaterialTraderType != null ? " · " + st.MaterialTraderType.ToUpperInvariant() : ""), Look.AccentSoft, Look.AccentText));
            if (st.Has("Technology Broker")) p.Children.Add(Badge("TECH BROKER", Look.AccentSoft, Look.AccentText));
            if (st.Has("Interstellar Factors Contact")) p.Children.Add(Badge("IF", Look.AccentSoft, Look.AccentText));
            if (st.Has("Shipyard")) p.Children.Add(Badge("SHIPYARD", Look.InfoSoft, Look.Info));
            if (st.Has("Vista Genomics")) p.Children.Add(Badge("VISTA", Look.GoodSoft, Look.Good));
            Item(depth, p, st);
        }

        // ------------------------------------------------------------------ details

        public static string BioRange(BioOutlook o)
        {
            if (o == null || o.MaxPayout <= 0) return null;
            return o.MinPayout == o.MaxPayout ? ShortCr(o.MaxPayout) : $"{Charts.Short(o.MinPayout)} – {ShortCr(o.MaxPayout)}";
        }

        public static Border FootfallBadge(BioOutlook o)
        {
            if (o.FootfallByMe && o.FirstFootfall == true) return Badge("YOUR FIRST FOOTFALL ×5", Look.AccentSoft, Look.AccentText);
            if (o.FirstFootfall == true) return Badge("FIRST FOOTFALL ×5", Look.AccentSoft, Look.AccentText);
            if (o.FirstFootfall == false) return Badge(o.FootfallByMe ? "YOU WALKED HERE" : "FOOTFALLED", Look.Surface2, Look.Dim);
            return null;
        }

        internal static void BioSection(LayoutBody b, SystemLayout sys, StackPanel d, bool compact)
        {
            var o = BioPredict.Outlook(b, sys);
            if (o == null) return;
            Section(d, $"Exobiology · {o.Signals} signal{(o.Signals == 1 ? "" : "s")}");
            var range = BioRange(o);
            Row(d, "Est. value", range != null ? range + (o.FirstFootfall == true ? " (incl. ×5 first-footfall bonus)" : "") : "unknown", Look.AccentText);
            Row(d, "First footfall", o.FirstFootfall == true ? (o.FootfallByMe ? "Yes, yours" : "Nobody has landed yet: ×5 bonus") : o.FirstFootfall == false ? (o.FootfallByMe ? "Already footfalled (you were here)" : "Someone has already landed") : "Unknown (scan the body with the FSS)",
                o.FirstFootfall == true ? Look.Good : Look.Dim);
            if (o.Species.Count == 0)
            {
                d.Children.Add(Kit.Dim(b.Landable ? "No species match this body's conditions; scan it with the DSS to see the genuses." : "Not landable: on-foot exobiology isn't possible here.", 11.5));
                return;
            }

            var maxRows = compact ? 7 : 40;
            var rows = 0;
            foreach (var g in o.ByGenus.OrderByDescending(g => g.Any(x => x.Confirmed)).ThenByDescending(g => g.Max(x => x.Reward)))
            {
                var known = g.Any(x => x.Confirmed) || o.KnownGenuses.Any(k => k.StartsWith(g.Key.Substring(0, Math.Min(5, g.Key.Length)), StringComparison.OrdinalIgnoreCase));
                if (rows < maxRows)
                {
                    var state = g.Any(x => x.Confirmed) ? "scanned" : known ? "confirmed by DSS" : g.Count() == 1 ? "possible" : $"{g.Count()} possible species";
                    d.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), Child = T($"{g.Key.ToUpperInvariant()}  ·  {state}", 10.5, known ? Look.Good : Look.Dim, FontWeight.SemiBold, false) });
                }

                foreach (var sp in g.OrderByDescending(x => x.Confirmed).ThenByDescending(x => x.Reward))
                {
                    if (rows++ >= maxRows) break;
                    var mark = sp.Confirmed ? (sp.Complete ? "✓ " : "◐ ") : known ? "● " : "○ ";
                    var value = sp.Reward > 0 ? ShortCr(sp.Reward * o.Multiplier) : "?";
                    d.Children.Add(Dock(T(value, 12.5, sp.Confirmed || known ? Look.AccentText : Look.Dim, FontWeight.SemiBold, false),
                        T(mark + sp.Species, 12.5, sp.Confirmed ? Look.Good : known ? Look.Text : Look.Dim, FontWeight.Normal, false)));
                }
            }

            if (rows > maxRows) d.Children.Add(Kit.Dim($"+{rows - maxRows} more possible species", 11));
            var missing = o.Signals - o.ByGenus.Count();
            if (missing > 0) d.Children.Add(Kit.Dim($"{missing} more genus{(missing == 1 ? "" : "es")} not predicted from the scan data (value not included). Map with the DSS to name them.", 11));
            var pays = o.FirstFootfall == true ? "Values include the ×5 first-footfall bonus." : "Values are what Vista Genomics pays.";
            d.Children.Add(Kit.Dim(o.KnownGenuses.Count > 0
                ? "● confirmed by DSS · ○ possible · ◐ / ✓ scanned by you. " + pays
                : "Predicted from FSS data (gravity, temperature, atmosphere, star, region); map with the DSS to confirm the genuses. " + pays, 11));
        }

        private static void Row(StackPanel d, string name, string value, IBrush brush = null)
        {
            if (string.IsNullOrEmpty(value)) return;
            var g = Cols("130,*", 8, T(name, 12.5, Look.Dim, FontWeight.Normal), T(value, 12.5, brush ?? Look.Text, FontWeight.Medium));
            d.Children.Add(g);
        }

        private static void Section(StackPanel d, string title) => d.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 0), Child = H(title, 14) });

        public void Fill(object tag, StackPanel d, bool compact = false)
        {
            if (layout == null) return;
            switch (tag)
            {
                case SystemLayout s:
                    ShowSystem(s, d, compact);
                    break;
                case LayoutBody b:
                    ShowBody(b, d, compact);
                    break;
                case NearStation st:
                    ShowStation(st, d);
                    break;
                case LayoutRing r:
                    d.Children.Add(T(SystemLayoutParser.ShortName(r.Name, layout.Name), 20, Look.Text, FontWeight.SemiBold));
                    d.Children.Add(AccentChip(r.Type + (r.IsBelt ? " asteroid belt" : " ring")));
                    Hotspots(r, d);
                    break;
                default:
                    d.Children.Add(Kit.Dim("Click a star, planet, ring, station or settlement for details."));
                    break;
            }
        }

        /// <summary>Bookmark button plus the notes already saved, for the system (body null) or one body.</summary>
        private void MarkControls(StackPanel d, SystemLayout s, LayoutBody body)
        {
            var existing = body != null ? SystemBookmarks.Instance.ForBody(s.Id64, s.Name, body) : SystemBookmarks.Instance.SystemOnly(s.Id64, s.Name);
            var btn = Btn(existing != null ? "🔖 Edit bookmark" : body != null ? "☆ Bookmark this body" : "☆ Bookmark system", () => _ = BookmarkDialog.Open(this, s.Name, s.Id64, s, body, s.Coords),
                existing != null ? BtnKind.Soft : BtnKind.Ghost, "Mark it to come back to, with a note on why (saved in ED Toolbox)");
            btn.HorizontalAlignment = HorizontalAlignment.Left;
            d.Children.Add(btn);
            if (existing != null)
            {
                var text = (existing.Reason != null ? existing.Reason + (string.IsNullOrEmpty(existing.Note) ? "" : ": ") : "") + (existing.Note ?? "");
                if (text.Length > 0) d.Children.Add(new Border { Background = Look.WarnSoft, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8), Child = T("🔖 " + text, 12.5, Look.Text) });
            }
        }

        private void ShowSystem(SystemLayout s, StackPanel d, bool compact = false)
        {
            d.Children.Add(T(s.Name, 22, Look.Text, FontWeight.SemiBold));
            if (!compact) MarkControls(d, s, null);
            var marked = SystemBookmarks.Instance.ForSystem(s.Id64, s.Name).Where(b => b.IsBody).ToList();
            if (marked.Count > 0) d.Children.Add(T("🔖 Bodies: " + string.Join(", ", marked.Select(b => b.ShortBody + (b.Reason != null ? " (" + b.Reason + ")" : ""))), 12, Look.Warn));
            Row(d, "Bodies", $"{s.Bodies.Count} known of {s.BodyCount}");
            Row(d, "Main star", s.MainStar?.SubType);
            if (s.Population > 0) Row(d, "Population", s.Population.ToString("N0", CultureInfo.CurrentCulture));
            Row(d, "Allegiance", s.Allegiance);
            Row(d, "Government", s.Government);
            Row(d, "Economy", s.Economy);
            Row(d, "Security", s.Security);
            Row(d, "Faction", s.Faction);
            if (!string.IsNullOrEmpty(s.ControllingPower)) Row(d, "Powerplay", s.ControllingPower + (string.IsNullOrEmpty(s.PowerState) ? "" : " · " + s.PowerState), Look.Purple);
            var others = s.Powers.Where(p => p != s.ControllingPower).ToList();
            if (others.Count > 0) Row(d, "Powers present", string.Join(", ", others), Look.Purple);
            Row(d, "Est. value", "≈ " + ShortCr(s.EstimatedValue) + " (scan + map)", Look.AccentText);
            Row(d, "Landable", s.Landable.ToString(CultureInfo.CurrentCulture));
            Row(d, "Stations", $"{s.Ports} stations · {s.Settlements} settlements · {s.AllStations.Count(x => x.IsCarrier)} carriers");
            var services = new List<string>();
            foreach (var svc in new[] { "Material Trader", "Technology Broker", "Interstellar Factors Contact", "Vista Genomics", "Universal Cartographics", "Shipyard", "Outfitting" })
            {
                var where = s.AllStations.Where(x => x.Has(svc) && !x.IsCarrier).Select(x => x.Name + (svc == "Material Trader" && x.MaterialTraderType != null ? " (" + x.MaterialTraderType + ")" : "")).ToList();
                if (where.Count > 0) services.Add(svc.Replace(" Contact", "") + ": " + string.Join(", ", where));
            }

            if (services.Count > 0)
            {
                Section(d, "Services");
                foreach (var line in services) d.Children.Add(T(line, 12.5, Look.AccentText));
            }

            var bio = s.Bodies.Where(b => b.Count("Biological") > 0).ToList();
            if (bio.Count > 0)
            {
                Section(d, "Exobiology");
                foreach (var b in bio)
                {
                    var o = BioPredict.Outlook(b, s);
                    var range = o != null ? BioRange(o) : null;
                    var names = o != null && o.Species.Count > 0 ? string.Join(", ", o.ByGenus.Select(g => g.Count() == 1 ? g.First().Species : g.Key)) : string.Join(", ", b.Genuses);
                    d.Children.Add(Dock(T(range ?? "", 12.5, Look.AccentText, FontWeight.SemiBold, false),
                        T($"{SystemLayoutParser.ShortName(b.Name, s.Name)}: {b.Count("Biological")} bio{(names.Length > 0 ? " — " + names : "")}", 12.5, Look.Good, FontWeight.Normal, false)));
                }
            }

            var valuable = s.Bodies.Where(b => b.Valuable).OrderByDescending(b => b.EstimatedScan).ToList();
            if (valuable.Count > 0)
            {
                Section(d, "Valuable bodies");
                foreach (var b in valuable) d.Children.Add(Dock(T(ShortCr(b.EstimatedScan + b.EstimatedMapped), 12.5, Look.AccentText, FontWeight.SemiBold, false), T($"{SystemLayoutParser.ShortName(b.Name, s.Name)} · {b.SubType}{(b.Terraformable ? " (TF)" : "")}", 12.5, Look.Text, FontWeight.Normal, false)));
            }

            var shown = layout;
            if (!compact) DiscoveryInfo.FillSystem(d, s.Name, s.Id64, () => layout == shown);
            d.Children.Add(Kit.Dim(string.IsNullOrEmpty(s.Updated) ? "From your own journal scans." : "Updated " + s.Updated + ". Spansh (EDDN): only what players have scanned and uploaded.", 11));
        }

        private void ShowBody(LayoutBody b, StackPanel d, bool compact = false)
        {
            var color = BodyColor(b);
            d.Children.Add(Hz(12, new Ellipse { Width = 34, Height = 34, Fill = new SolidColorBrush(color) }, V(0, T(SystemLayoutParser.ShortName(b.Name, layout.Name), 20, Look.Text, FontWeight.SemiBold, false), Kit.Dim(b.SubType + (b.Terraformable && !b.IsStar ? " · terraformable" : ""), 12.5))));
            if (!compact)
            {
                MarkControls(d, layout, b);
                var shown = layout;
                DiscoveryInfo.FillBody(d, layout.Name, b, () => layout == shown);
            }
            else if (SystemBookmarks.Instance.ForBody(layout.Id64, layout.Name, b) is SystemBookmark bm)
                d.Children.Add(T("🔖 " + (bm.Reason ?? "Bookmarked") + (string.IsNullOrEmpty(bm.Note) ? "" : ": " + bm.Note), 12, Look.Warn));

            Row(d, "Distance", b.DistanceLs.HasValue ? $"{b.DistanceLs.Value:N1} ls" : null);
            if (b.IsStar)
            {
                Row(d, "Class", (b.SpectralClass ?? "") + " " + (b.Luminosity ?? ""));
                Row(d, "Solar masses", b.SolarMasses?.ToString("0.####", CultureInfo.CurrentCulture));
                Row(d, "Solar radius", b.SolarRadius?.ToString("0.####", CultureInfo.CurrentCulture));
                Row(d, "Age", b.Age.HasValue ? b.Age.Value.ToString("N0", CultureInfo.CurrentCulture) + " My" : null);
                Row(d, "Fuel scoop", b.Scoopable ? "Yes" : "No", b.Scoopable ? Look.Good : Look.Dim);
            }
            else
            {
                Row(d, "Landable", b.Landable ? "Yes" : "No", b.Landable ? Look.Good : Look.Dim);
                Row(d, "Gravity", b.Gravity.HasValue ? $"{b.Gravity.Value:0.00} g" : null, b.Gravity > 2 ? Look.Warn : null);
                Row(d, "Temperature", b.Temperature.HasValue ? $"{b.Temperature.Value:N0} K" : null);
                Row(d, "Pressure", b.Pressure.HasValue && b.Pressure.Value > 0 ? $"{b.Pressure.Value:0.###} atm" : null);
                Row(d, "Atmosphere", b.Atmosphere ?? (b.AtmosphereComposition.Count > 0 ? string.Join(", ", b.AtmosphereComposition.OrderByDescending(a => a.Value).Take(3).Select(a => $"{a.Key} {a.Value:0.#}%")) : "None"));
                Row(d, "Volcanism", string.IsNullOrEmpty(b.Volcanism) ? "None" : b.Volcanism);
                Row(d, "Earth masses", b.EarthMasses?.ToString("0.####", CultureInfo.CurrentCulture));
                Row(d, "Radius", b.Radius.HasValue ? $"{b.Radius.Value:N0} km" : null);
                Row(d, "Rotation", b.RotationDays.HasValue ? $"{Math.Abs(b.RotationDays.Value):0.##} days{(b.TidallyLocked ? " (tidally locked)" : "")}" : null);
                Row(d, "Orbit", b.OrbitDays.HasValue ? $"{b.OrbitDays.Value:0.##} days" : null);
                Row(d, "Reserves", b.Reserve);
            }

            Row(d, "Est. value", "≈ " + ShortCr(b.EstimatedScan) + " scan" + (b.IsStar ? "" : ", ≈ " + ShortCr(b.EstimatedScan + b.EstimatedMapped) + " mapped"), Look.AccentText);
            if (b.Signals.Count > 0)
            {
                Section(d, "Signals");
                var chips = new WrapPanel();
                foreach (var s in b.Signals.OrderByDescending(x => x.Key == "Biological"))
                {
                    var c = s.Key == "Biological" ? Good($"{s.Value} biological") : s.Key == "Geological" ? Warn($"{s.Value} geological") : Info($"{s.Value} {s.Key.ToLowerInvariant()}");
                    c.Margin = new Thickness(0, 0, 6, 6);
                    chips.Children.Add(c);
                }

                d.Children.Add(chips);
            }

            BioSection(b, layout, d, compact);

            foreach (var r in b.Rings)
            {
                Section(d, SystemLayoutParser.ShortName(r.Name, layout.Name) + " · " + r.Type + (r.IsBelt ? " belt" : " ring"));
                Hotspots(r, d);
            }

            if (compact)
            {
                if (b.Materials.Count > 0) d.Children.Add(Kit.Dim("Materials: " + string.Join(", ", b.Materials.OrderByDescending(x => x.Value).Take(6).Select(m => $"{m.Key} {m.Value:0.#}%")) + (b.Materials.Count > 6 ? "…" : ""), 11.5));
                d.Children.Add(Kit.Dim("Click for the full details", 11));
                return;
            }

            if (b.Materials.Count > 0)
            {
                Section(d, "Materials");
                foreach (var m in b.Materials.OrderByDescending(x => x.Value))
                {
                    var h = have(m.Key);
                    d.Children.Add(Meter(m.Key, Math.Min(1, m.Value / 30), $"{m.Value:0.##}%" + (h.HasValue ? $" · you have {h.Value}" : ""), m.Value >= 5 ? (IBrush)Look.Accent : Look.Faint));
                }
            }

            if (b.Stations.Count > 0)
            {
                Section(d, "Stations & settlements");
                foreach (var st in b.Stations) d.Children.Add(T($"{st.Name} · {st.Type}", 12.5, Look.Info));
            }
        }

        private static void Hotspots(LayoutRing r, StackPanel d)
        {
            if (r.Hotspots.Count == 0)
            {
                d.Children.Add(Kit.Dim("No hotspots reported."));
                return;
            }

            foreach (var h in r.Hotspots) d.Children.Add(T($"{h.Key} hotspot ×{h.Value}", 12.5, Look.Purple, FontWeight.SemiBold));
        }

        private void ShowStation(NearStation st, StackPanel d)
        {
            d.Children.Add(T(st.Name, 20, Look.Text, FontWeight.SemiBold));
            d.Children.Add(AccentChip(st.Type));
            Row(d, "Body", st.Body != null ? SystemLayoutParser.ShortName(st.Body, layout.Name) : null);
            Row(d, "Distance", st.DistanceLs.HasValue ? $"{st.DistanceLs.Value:N0} ls" : null);
            Row(d, "Landing pads", $"L {st.LargePads} · M {st.MediumPads} · S {st.SmallPads}");
            Row(d, "Economy", st.Economy);
            Row(d, "Faction", st.Faction);
            if (st.Has("Material Trader")) Row(d, "Material trader", st.MaterialTraderType ?? "Yes", Look.AccentText);
            if (st.Has("Technology Broker")) Row(d, "Technology broker", "Yes", Look.AccentText);
            if (st.Has("Interstellar Factors Contact")) Row(d, "Interstellar Factors", "Yes", Look.AccentText);
            var services = st.Services.Where(x => !new[] { "Dock", "Autodock", "Station Menu", "Station Operations", "Flight Controller", "Missions Generated", "On Dock Mission" }.Contains(x)).OrderBy(x => x).ToList();
            if (services.Count > 0)
            {
                Section(d, "Services");
                var chips = new WrapPanel();
                foreach (var s in services)
                {
                    var c = Chip(s);
                    c.Margin = new Thickness(0, 0, 6, 6);
                    chips.Children.Add(c);
                }

                d.Children.Add(chips);
            }
        }
    }
}
