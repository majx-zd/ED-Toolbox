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
    /// Live mining session: every prospected asteroid is fingerprinted by its composition (the journal has no asteroid
    /// IDs), so a rock you already prospected, mined or depleted is flagged at once. Mine / skip advice from your
    /// targets, tons per hour, limpets, and the in-game overlay.
    /// </summary>
    public class MiningPage : Page
    {
        private static readonly string[] Commodities =
        {
            "Platinum", "Painite", "Osmium", "Palladium", "Gold", "Silver", "Low Temperature Diamonds", "Void Opal", "Alexandrite", "Benitoite",
            "Monazite", "Musgravite", "Rhodplumsite", "Serendibite", "Grandidierite", "Bromellite", "Tritium", "Bertrandite", "Indite", "Gallite",
            "Coltan", "Samarium", "Praseodymium", "Lepidolite", "Uraninite", "Methane Clathrate", "Lithium Hydroxide", "Water"
        };

        private readonly StackPanel last = new StackPanel { Spacing = 6 };
        private readonly Grid tiles;
        private readonly TextBlock tProspected = Big("0"), tMined = Big("0"), tDepleted = Big("0"), tTons = Big("0"), tRate = Big("0");
        private readonly StackPanel rocks = new StackPanel { Spacing = 8 };
        private readonly StackPanel refined = new StackPanel { Spacing = 10 };
        private readonly StackPanel deposits = new StackPanel { Spacing = 6 };
        private readonly Dictionary<string, (CheckBox on, TextBox min)> editors = new Dictionary<string, (CheckBox, TextBox)>();
        private string subtitle = "Not mining";

        public override string Title => "Mining";
        public override string Subtitle => subtitle;

        public MiningPage()
        {
            Border Tile(string label, TextBlock value) => Card(V(4, Kit.Dim(label, 12.5), value), 18);
            tiles = Cols("*,*,*,*,*", 14, Tile("Prospected", tProspected), Tile("Mined", tMined), Tile("Depleted", tDepleted), Tile("Refined (t)", tTons), Tile("Tons / hour", tRate));

            var lastCard = Card(V(10, CardHeader("Last prospect", "Flags rocks you've already prospected or emptied"), last));
            var rocksCard = Card(V(12, CardHeader("Asteroids this session", "Newest first · a session ends when you jump, enter supercruise or quit"), rocks));
            var left = V(18, lastCard, tiles, rocksCard);

            var targets = new StackPanel { Spacing = 6 };
            var saved = LiveJournal.Instance.Settings.MiningTargets;
            foreach (var c in Commodities)
            {
                var on = new CheckBox { Content = c, IsChecked = saved.ContainsKey(c), VerticalAlignment = VerticalAlignment.Center };
                var min = new TextBox { Width = 64, Text = saved.TryGetValue(c, out var v) ? v.ToString("0.#", CultureInfo.InvariantCulture) : "20", CornerRadius = new CornerRadius(10), MinHeight = 30, Padding = new Thickness(8, 4), VerticalContentAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(min, "Minimum % worth mining");
                editors[c] = (on, min);
                on.IsCheckedChanged += (s, e) => SaveTargets();
                min.LostFocus += (s, e) => SaveTargets();
                targets.Children.Add(Dock(Hz(6, Kit.Dim("min %", 11.5), min), on));
                ((Control)((StackPanel)((DockPanel)targets.Children[targets.Children.Count - 1]).Children[0]).Children[0]).VerticalAlignment = VerticalAlignment.Center;
            }

            var markBtn = Btn("📍 Mark deposit here", () =>
            {
                if (!DepositHotkey.MarkHere()) deposits.Children.Insert(0, Kit.Dim("No position yet: be on a planet surface (Rhino, on foot or landed)."));
            }, BtnKind.Soft, $"Saves the spot under you now. In game: {DepositHotkey.Label}");
            var depositsCard = Card(V(12, CardHeader("Rhino deposits", $"Spots you refined at in the SRV are saved by themselves; {DepositHotkey.Label} marks one by hand. The overlay radar guides you back to them.", markBtn), deposits));
            var right = V(18, depositsCard, Card(V(12, CardHeader("Refined this session"), refined)), Card(V(12, CardHeader("What I'm mining", "Targets drive the MINE / LOW / SKIP advice. Cores of a target always count."), targets)));
            var body = Cols("2*,*", 18, left, right);
            body.VerticalAlignment = VerticalAlignment.Top;
            Content = Scroll(V(18, OverlayManager.Controls(OverlayContent.MiningId, "mining advice and depleted rocks"), body, new Border { Height = 6 }));
            Live(Refresh, f => LiveJournal.Instance.Changed += f, f => SurfaceDeposits.Instance.Changed += f);
        }

        private void SaveTargets()
        {
            var targets = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in editors)
            {
                if (kv.Value.on.IsChecked != true) continue;
                var text = kv.Value.min.Text?.Replace(',', '.');
                targets[kv.Key] = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Max(0, Math.Min(100, v)) : 20;
            }

            LiveJournal.Instance.SetMiningTargets(targets);
        }

        private new void Refresh()
        {
            var lj = LiveJournal.Instance;
            MiningSession m, previous;
            List<(Asteroid a, string verdict, bool good)> list;
            lock (lj.Sync)
            {
                m = lj.Mining;
                previous = lj.PreviousMining;
                list = m == null ? new List<(Asteroid, string, bool)>() : m.Asteroids.OrderByDescending(a => a.Last).Select(a =>
                {
                    var (v, g) = lj.Verdict(a);
                    return (a, v, g);
                }).ToList();
            }

            subtitle = m != null ? $"Mining at {m.Location ?? lj.System.Name}   ·   since {m.Start.ToLocalTime():t}" : (lj.System.Name ?? "Waiting for the game") + "   ·   not mining right now";
            NotifyHeader();

            FillDeposits();
            last.Children.Clear();
            rocks.Children.Clear();
            refined.Children.Clear();
            var shown = m ?? previous;
            tProspected.Text = (shown?.Asteroids.Count ?? 0).ToString();
            tMined.Text = (shown?.Asteroids.Count(a => a.RefinedTotal > 0) ?? 0).ToString();
            tDepleted.Text = (shown?.Asteroids.Count(a => a.Depleted) ?? 0).ToString();
            tTons.Text = (shown?.RefinedTotal ?? 0).ToString();
            tRate.Text = (shown?.TonsPerHour ?? 0).ToString("0");

            if (shown != null)
            {
                var total = Math.Max(1, shown.RefinedTotal);
                foreach (var kv in shown.Refined.OrderByDescending(k => k.Value)) refined.Children.Add(Meter(kv.Key, kv.Value / (double)total, kv.Value + " t"));
                refined.Children.Add(Kit.Dim($"Limpets: {shown.Prospectors} prospectors · {shown.Collectors} collectors · {shown.Cracked} cores cracked", 12));
                if (m == null) refined.Children.Insert(0, Chip("Previous session" + (previous.Location != null ? " · " + previous.Location : "")));
            }
            else refined.Children.Add(Kit.Dim("Nothing refined yet."));

            if (m == null)
            {
                last.Children.Add(Empty("No mining session. Drop into a ring and fire a prospector: everything shows up here live, and on the overlay.", "⬡"));
                rocks.Children.Add(Kit.Dim("—"));
                return;
            }

            var lastRock = m.Last;
            if (lastRock != null)
            {
                var (verdict, good) = lj.Verdict(lastRock);
                if (m.LastWasRepeat)
                {
                    var warn = new Border { Background = lastRock.Depleted || lastRock.RefinedTotal > 0 ? Look.BadSoft : Look.WarnSoft, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10),
                        Child = T($"⚠ Already prospected: asteroid #{lastRock.Index}, seen {lastRock.Prospects}×, you mined {lastRock.RefinedTotal} t, {lastRock.Remaining:0}% left", 14, lastRock.Depleted || lastRock.RefinedTotal > 0 ? Look.Bad : Look.Warn, FontWeight.SemiBold) };
                    last.Children.Add(warn);
                }

                last.Children.Add(Hz(12, T("#" + lastRock.Index, 34, Look.Faint, FontWeight.Light, false), T(verdict, 34, lastRock.Depleted ? Look.Bad : good ? Look.Good : Look.Dim, FontWeight.SemiBold, false)));
                last.Children.Add(T(lastRock.Summary, 14, Look.Text));
                var chips = new WrapPanel();
                foreach (var c in new[] { Chip(lastRock.Content + " content"), string.IsNullOrEmpty(lastRock.Motherlode) ? null : AccentChip("Core: " + lastRock.Motherlode + (lastRock.Cracked ? " (cracked)" : "")), Chip($"{lastRock.Remaining:0}% remaining"), Chip("prospected " + lastRock.Last.ToLocalTime().ToString("T")) })
                {
                    if (c == null) continue;
                    c.Margin = new Thickness(0, 4, 6, 0);
                    chips.Children.Add(c);
                }

                last.Children.Add(chips);
            }
            else last.Children.Add(Kit.Dim("Fire a prospector limpet at an asteroid."));

            foreach (var (a, verdict, good) in list.Take(60))
            {
                var status = a.Depleted ? Bad("Depleted") : a.Cracked ? Info("Core cracked") : a.RefinedTotal > 0 ? Warn("Mined") : a.Prospects > 1 ? Chip("Re-prospected") : Chip("Prospected");
                var right = Hz(10, T(a.RefinedTotal > 0 ? a.RefinedTotal + " t" : "", 12.5, Look.Dim, FontWeight.Medium, false), new HatchBar { Value = a.Remaining / 100, Width = 90, Height = 7, Fill = a.Depleted ? (IBrush)Look.Bad : Look.Accent, VerticalAlignment = VerticalAlignment.Center }, status);
                right.VerticalAlignment = VerticalAlignment.Center;
                var left = V(1, Hz(8, T("#" + a.Index, 13, Look.Faint, FontWeight.SemiBold, false), T(verdict, 13, good ? Look.Good : Look.Dim, FontWeight.SemiBold, false), T(a.Content, 12, Look.Dim, FontWeight.Normal, false)),
                    T(a.Summary + (string.IsNullOrEmpty(a.Motherlode) ? "" : "  ·  core " + a.Motherlode), 12, Look.Dim, FontWeight.Normal, false));
                rocks.Children.Add(Inset(Dock(right, left), 12));
            }
        }

        /// <summary>Saved Rhino spots: on this body when you're on one, else the latest anywhere.</summary>
        private void FillDeposits()
        {
            var lj = LiveJournal.Instance;
            StatusInfo st;
            lock (lj.Sync) st = lj.Status;
            var body = st?.HasPosition == true ? st.BodyName ?? lj.CurrentBody : null;
            var list = body != null ? SurfaceDeposits.Instance.On(body) : SurfaceDeposits.Instance.All().Take(8).ToList();
            deposits.Children.Clear();
            if (list.Count == 0)
            {
                deposits.Children.Add(Kit.Dim(body != null ? "None on this body yet." : "None saved yet. Drill a deposit in the Rhino, or park on one and press " + DepositHotkey.Label + "."));
                return;
            }

            var radius = st?.PlanetRadius ?? 0;
            foreach (var d in list)
            {
                var spot = d;
                var dist = body != null && radius > 0 ? LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, d.Lat, d.Lon, radius) : (double?)null;
                var title = dist.HasValue ? LiveJournal.FormatDistance(dist.Value) + " away" : d.Body;
                var info = (string.IsNullOrEmpty(d.Summary) ? "" : d.Summary + "  ·  ") + $"{d.Lat:0.00000}, {d.Lon:0.00000}  ·  {d.LastUsed:g}";
                var del = Btn("✕", () => SurfaceDeposits.Instance.Remove(spot), BtnKind.Ghost, "Forget this spot");
                deposits.Children.Add(Inset(Dock(del, V(1, T((d.Manual && d.RefinedTotal == 0 ? "📍 " : "⛏ ") + title, 13, Look.Text, FontWeight.SemiBold, false), T(info, 11.5, Look.Dim, FontWeight.Normal, true))), 10));
            }
        }
    }
}
