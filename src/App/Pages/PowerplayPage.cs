using System;
using System.Collections.Generic;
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
    /// Powerplay like the in-game Powerplay menu: your power, rank and merits, progress to the next rank, the perks
    /// (bonuses) and module unlocks as tiles, every rank with its reward, and the systems you've seen for that power.
    /// </summary>
    public class PowerplayPage : Page
    {
        private readonly ComboBox power = new ComboBox { MinWidth = 240 };
        private readonly Segmented rankFilter = new Segmented(new[] { ("all", "All ranks"), ("next", "Coming up"), ("module", "Modules"), ("perk", "Perks") }, "next", 12);
        private readonly StackPanel body = new StackPanel { Spacing = 16 };
        private string selected;
        private bool userPicked;

        public override string Title => "Powerplay";
        public override string Subtitle
        {
            get
            {
                var p = LocalSystem.Instance.PledgedPower;
                return p == null ? "Not pledged to a power" : $"Pledged to {PowerplayData.Find(p)?.Name ?? p} · rank {MyRank()} · {LocalSystem.Instance.Merits ?? 0:N0} merits";
            }
        }

        public static IBrush PowerBrush(string name)
        {
            var p = PowerplayData.Find(name);
            if (p == null) return Look.Purple;
            return new SolidColorBrush(Color.FromUInt32(p.Color));
        }

        /// <summary>The rank the game reports (journal). Only if it never did, the rank your merits give.</summary>
        private static int MyRank() => LocalSystem.Instance.PowerRank ?? PowerplayData.RankFor(LocalSystem.Instance.Merits ?? 0);

        /// <summary>The rank your merits are enough for (the game promotes you at your next Powerplay activity).</summary>
        private static int MeritRank() => PowerplayData.RankFor(LocalSystem.Instance.Merits ?? 0);

        public PowerplayPage()
        {
            foreach (var p in PowerplayData.Powers) power.Items.Add(p.Name);
            power.SelectionChanged += (s, e) =>
            {
                if (power.SelectedItem is string n && n != selected)
                {
                    selected = n;
                    userPicked = true;
                    Build();
                }
            };
            rankFilter.Changed += k => Build();
            var bar = new WrapPanel();
            foreach (var c in new Control[] { T("Power", 12.5, Look.Dim, FontWeight.Medium, false), power, rankFilter })
            {
                c.Margin = new Thickness(0, 0, 10, 8);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            Content = Toolbar(bar, Scroll(body));
            Live(Refresh, f => LocalSystem.Instance.Changed += f);
        }

        private new void Refresh()
        {
            if (!userPicked || selected == null)
            {
                var mine = PowerplayData.Find(LocalSystem.Instance.PledgedPower)?.Name;
                selected = mine ?? selected ?? PowerplayData.Powers[0].Name;
                power.SelectedItem = selected;
                userPicked = false;
            }

            Build();
            NotifyHeader();
        }

        private static Border Tile(string label, Control value, string sub, IBrush accent = null)
        {
            var v = V(4, T(label, 12, Look.Dim, FontWeight.Medium, false), value);
            if (sub != null) v.Children.Add(Kit.Dim(sub, 11.5));
            var c = Card(v, 18);
            if (accent != null)
            {
                c.BorderBrush = accent;
                c.BorderThickness = new Thickness(0, 3, 0, 0);
            }

            return c;
        }

        private void Build()
        {
            body.Children.Clear();
            var p = PowerplayData.Find(selected);
            if (p == null) return;
            var brush = PowerBrush(p.Name);
            var pledged = PowerplayData.Find(LocalSystem.Instance.PledgedPower);
            var mine = pledged?.Name == p.Name;
            var merits = mine ? LocalSystem.Instance.Merits ?? 0 : 0;
            var rank = mine ? MyRank() : 0;

            // header tiles
            var nextRank = Math.Max(rank + 1, 2);
            var need = PowerplayData.MeritsFor(nextRank);
            var from = PowerplayData.MeritsFor(Math.Max(rank, 1));
            var frac = mine && need > from ? (merits - from) / (double)(need - from) : 0;
            var powerTile = Tile("Power", T(p.Name, 22, brush, FontWeight.SemiBold, false), $"{p.Superpower} · HQ {p.Hq}", brush);
            var rankTile = Tile("Rank", Big(mine ? rank.ToString() : "–", 34), mine ? (LocalSystem.Instance.PledgedSince.HasValue ? "pledged " + LocalSystem.Instance.PledgedSince.Value.ToLocalTime().ToString("d MMM yyyy") : "pledged") : pledged == null ? "you're not pledged" : "you're pledged to " + pledged.Name);
            var meritTile = Tile("Merits", Big(mine ? merits.ToString("N0") : "–", 34), mine ? "never reset" : null);
            var nextPanel = V(6, T(mine ? $"Rank {nextRank}" : "Rank 2", 22, Look.Text, FontWeight.SemiBold, false),
                Meter(mine ? $"{Math.Max(0, need - merits):N0} merits to go" : "2,000 merits", Math.Max(0, Math.Min(1, frac)), $"{need:N0}", brush));
            var reward = PowerplayData.Ranks(p).FirstOrDefault(r => r.Rank == nextRank);
            if (reward != null) nextPanel.Children.Add(Kit.Dim("Reward: " + reward.Reward, 11.5));
            if (mine && MeritRank() > rank)
                {
                var chip = Info($"Merits reach rank {MeritRank()}");
                ToolTip.SetTip(chip, $"By the published merit table, {merits:N0} merits is rank {MeritRank()}. The game raises your rank after your next Powerplay activity (and only once your weekly tasks are done).");
                nextPanel.Children.Insert(0, chip);
            }
            var nextTile = Tile("Next rank", nextPanel, null);
            body.Children.Add(Cols("1.3*,*,*,1.5*", 14, powerTile, rankTile, meritTile, nextTile));

            // perks
            var perks = new WrapPanel();
            foreach (var perk in p.Perks)
            {
                var good = perk.StartsWith("+") || perk.StartsWith("−") || perk.StartsWith("-");
                var m = System.Text.RegularExpressions.Regex.Match(perk, @"^([+−-]\d+%)\s*(.*)$");
                var big = m.Success ? m.Groups[1].Value : "★";
                var text = m.Success ? m.Groups[2].Value : perk;
                var tile = Inset(V(4, T(big, 24, brush, FontWeight.SemiBold, false), T(char.ToUpper(text[0]) + text.Substring(1), 12.5, Look.Text, FontWeight.Medium)), 14);
                ((TextBlock)((StackPanel)tile.Child).Children[1]).TextWrapping = TextWrapping.Wrap;
                tile.Width = 250;
                tile.Margin = new Thickness(0, 0, 10, 10);
                perks.Children.Add(tile);
            }

            body.Children.Add(Card(V(10, CardHeader("Perks (bonuses)", "Full values at rank 100. Each perk starts smaller and steps up as you rank (rebuy: −20% at rank 2, −100% at rank 36)."), perks), 20));

            // modules
            var mods = new WrapPanel();
            for (var i = 0; i < p.Modules.Length && i < PowerplayData.ModuleRanks.Length; i++)
            {
                var r = PowerplayData.ModuleRanks[i];
                var got = mine && rank >= r;
                var tile = Inset(V(4, Dock(got ? Good("✓ unlocked") : mine ? (PowerplayData.MeritsFor(r) <= merits ? Info("merits reached") : Chip($"{PowerplayData.MeritsFor(r) - merits:N0} to go", Look.Surface2, Look.Dim, 10.5)) : null, T("Rank " + r, 12, brush, FontWeight.SemiBold, false)),
                    T(p.Modules[i], 13, got ? Look.Text : Look.Dim, FontWeight.SemiBold), Kit.Dim($"{PowerplayData.MeritsFor(r):N0} merits", 11)), 12);
                ((TextBlock)((StackPanel)tile.Child).Children[1]).TextWrapping = TextWrapping.Wrap;
                tile.Width = 220;
                tile.Margin = new Thickness(0, 0, 10, 10);
                if (got) tile.BorderBrush = Look.Good;
                tile.BorderThickness = new Thickness(got ? 1 : 0);
                mods.Children.Add(tile);
            }

            body.Children.Add(Card(V(10, CardHeader("Module unlocks", "Powerplay modules become buyable at any station once unlocked. Order depends on the power."), mods), 20));

            // ranks
            var list = new StackPanel { Spacing = 4 };
            var ranks = PowerplayData.Ranks(p);
            IEnumerable<PowerRank> shown = ranks;
            switch (rankFilter.Selected)
            {
                case "next":
                    shown = ranks.Where(r => r.Rank >= Math.Max(rank, 1) - 1).Take(16);
                    break;
                case "module":
                    shown = ranks.Where(r => r.Kind == "module" || r.Kind == "decal");
                    break;
                case "perk":
                    shown = ranks.Where(r => r.Kind == "perk");
                    break;
            }

            foreach (var r in shown)
            {
                var reached = mine && rank >= r.Rank;
                var current = mine && rank == r.Rank;
                var kindChip = r.Kind == "module" ? Chip("module", Look.Surface2, brush, 10.5) : r.Kind == "perk" ? Info("perk") : r.Kind == "decal" ? Chip("decal", Look.Surface2, Look.Dim, 10.5) : Chip("package", Look.Surface2, Look.Faint, 10.5);
                var row = Cols("70,110,*,auto", 10,
                    T(r.Rank > PowerplayData.MaxRank ? "100+" : r.Rank.ToString(), 14, current ? brush : reached ? Look.Text : Look.Dim, FontWeight.SemiBold, false),
                    T($"{r.Merits:N0}", 12.5, Look.Dim, FontWeight.Normal, false),
                    T(r.Reward, 13, reached ? Look.Text : Look.Dim, r.Kind == "module" ? FontWeight.SemiBold : FontWeight.Normal),
                    Hz(6, kindChip, current ? AccentChip("you are here") : reached ? Good("✓") : null));
                var box = new Border { Child = row, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(10), Background = current ? Look.Surface2 : Brushes.Transparent };
                list.Children.Add(box);
            }

            var note = p.Name == "Felicia Winters" ? "Published rank list." : "Merits and module ranks follow the published Powerplay 2.0 list. Which perk steps up at each perk rank differs per power: the in-game Powerplay menu has the exact step.";
            body.Children.Add(Card(V(10, CardHeader("Ranks", "Merits needed: 2,000 for rank 2, 5,000 for 3, 9,000 for 4, then +8,000 per rank"), Cols("70,110,*,auto", 10, Kit.Dim("Rank", 11), Kit.Dim("Merits", 11), Kit.Dim("Reward", 11), new Border()), list, Kit.Dim(note, 11)), 20));

            // systems seen
            var seen = LocalSystem.Instance.PowerSystemsSeen().Where(s => PowerplayData.Find(s.Power)?.Name == p.Name).OrderByDescending(s => s.Time).ToList();
            var sys = new StackPanel { Spacing = 6 };
            if (seen.Count == 0) sys.Children.Add(Kit.Dim($"None of the systems in your journals are controlled by {p.Name}. The galaxy map's Powerplay layer shows their territory.", 12));
            foreach (var s in seen.Take(40))
                sys.Children.Add(Inset(Dock(Kit.Dim(s.Time.ToLocalTime().ToString("d MMM yyyy"), 11), Hz(8, BlueprintCard.SystemLink(s.Name), Chip(LocalSystemWindow.Pretty(s.State) ?? "controlled", Look.Surface2, brush, 10.5))), 10));
            var map = Btn("Show on galaxy map ›", () => Shell.Instance.Open<GalaxyPage>("galaxy")?.ShowPower(p.Name), BtnKind.Soft);
            body.Children.Add(Card(V(10, CardHeader($"{p.Short} systems you've visited", $"{seen.Count} from your journals", map), sys), 20));
        }
    }
}
