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
    /// <summary>Active missions (with massacre stacks and cargo progress), recent results, and community goals.</summary>
    public class MissionsPage : Page
    {
        private readonly Segmented view = new Segmented(new[] { ("active", "Active"), ("done", "Completed"), ("failed", "Failed / abandoned"), ("cg", "Community goals") }, "active", 12);
        private readonly Segmented grouping = new Segmented(new[] { ("expiry", "By expiry"), ("dest", "By destination"), ("faction", "By faction"), ("kind", "By type") }, "expiry", 12);
        private readonly TextBox search = Input("Filter missions, systems, factions…", null, 240);
        private readonly StackPanel body = new StackPanel { Spacing = 14 };

        public override string Title => "Missions";
        public override string Subtitle
        {
            get
            {
                var a = MissionTracker.Instance.Active();
                return a.Count == 0 ? "No active missions" : $"{a.Count} active · {ShortCr(a.Sum(m => m.Reward))} in rewards";
            }
        }

        public MissionsPage()
        {
            view.Changed += k => Build();
            grouping.Changed += k => Build();
            search.TextChanged += (s, e) => Build();
            var bar = new WrapPanel();
            foreach (var c in new Control[] { view, grouping, search })
            {
                c.Margin = new Thickness(0, 0, 10, 8);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            Content = Toolbar(bar, Scroll(body));
            Live(() =>
            {
                Build();
                NotifyHeader();
            }, f => MissionTracker.Instance.Changed += f);
        }

        public void ShowGoals() => view.Select("cg", true);

        // ------------------------------------------------------------------ shared bits (tiles too)

        public static string Left(DateTime? expiry)
        {
            if (!expiry.HasValue) return "no expiry";
            var t = expiry.Value - DateTime.UtcNow;
            if (t.TotalSeconds <= 0) return "expired";
            if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h left";
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes}m left";
            return $"{t.Minutes}m left";
        }

        public static Border ExpiryChip(MissionInfo m)
        {
            if (m.State == "Complete" || m.State == "Redirected") return Good(m.State == "Redirected" ? "↩ hand in" : "✓ ready to hand in");
            if (!m.Expiry.HasValue) return Chip("no expiry", Look.Surface2, Look.Dim, 10.5);
            var h = (m.Expiry.Value - DateTime.UtcNow).TotalHours;
            return h < 0 ? Bad("expired") : h < 2 ? Bad(Left(m.Expiry)) : h < 12 ? Warn(Left(m.Expiry)) : Chip(Left(m.Expiry), Look.Surface2, Look.Dim, 10.5);
        }

        public static string Progress(MissionInfo m, out double frac)
        {
            frac = -1;
            if (m.IsMassacre)
            {
                frac = m.KillCount > 0 ? Math.Min(1, m.Kills / (double)m.KillCount) : 0;
                return $"{m.Kills} / {m.KillCount} kills · {m.TargetFaction}";
            }

            if (m.ToDeliver > 0)
            {
                frac = Math.Min(1, m.Delivered / (double)m.ToDeliver);
                return $"{m.Delivered} / {m.ToDeliver} delivered" + (m.Collected > 0 ? $" · {m.Collected} collected" : "") + (m.Commodity != null ? " · " + m.Commodity : "");
            }

            if (m.Count > 0 && m.Commodity != null) return $"{m.Count} t {m.Commodity}";
            if (m.Passengers > 0) return $"{m.Passengers} passenger{(m.Passengers == 1 ? "" : "s")}" + (m.PassengerType != null ? " · " + m.PassengerType : "") + (m.PassengerVips ? " · VIP" : "") + (m.PassengerWanted ? " · wanted" : "");
            if (m.Target != null) return "Target: " + m.Target + (m.TargetFaction != null ? " · " + m.TargetFaction : "");
            return null;
        }

        private static string Plus(string s) => string.IsNullOrEmpty(s) ? null : s;

        public static Control MissionCard(MissionInfo m, bool compact)
        {
            var right = Hz(6, m.Reward > 0 ? AccentChip(ShortCr(m.Reward)) : m.Donation > 0 ? Chip("donate " + ShortCr(m.Donation), Look.Surface2, Look.Warn, 10.5) : null, m.IsActive ? ExpiryChip(m) : null);
            var title = T(m.Title ?? m.Name ?? "Mission", compact ? 12.5 : 13.5, Look.Text, FontWeight.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            var box = V(4, Dock(right, title));
            var meta = new List<string> { m.Faction, m.Kind };
            if (m.Wing) meta.Add("wing");
            if (!compact && Plus(m.Reputation) != null) meta.Add("rep " + m.Reputation);
            if (!compact && Plus(m.Influence) != null) meta.Add("inf " + m.Influence);
            box.Children.Add(Kit.Dim(string.Join(" · ", meta.Where(x => !string.IsNullOrEmpty(x))), 11));
            var dest = m.DestinationSystem;
            if (m.State == "Redirected" || m.State == "Complete") dest = m.DestinationSystem ?? m.OriginSystem;
            if (dest != null) box.Children.Add(Hz(6, T("→", 12, Look.Dim, FontWeight.Normal, false), BlueprintCard.SystemLink(dest), Kit.Dim(m.DestinationStation ?? m.DestinationSettlement ?? "", 11)));
            var prog = Progress(m, out var frac);
            if (prog != null)
            {
                if (frac >= 0 && m.IsActive) box.Children.Add(Meter(prog, frac, $"{frac * 100:0}%", frac >= 1 ? Look.Good : Look.Accent));
                else box.Children.Add(Kit.Dim(prog, 11.5));
            }

            if (!compact && !m.IsActive)
                box.Children.Add(Kit.Dim((m.Ended.HasValue ? m.Ended.Value.ToLocalTime().ToString("d MMM, HH:mm") : "") + (m.Materials.Count > 0 ? " · " + string.Join(", ", m.Materials) : ""), 11));
            if (!compact && m.OriginStation != null && m.IsActive) box.Children.Add(Kit.Dim($"From {m.OriginStation}, {m.OriginSystem}", 10.5));
            return Inset(box, compact ? 10 : 12);
        }

        /// <summary>Massacre missions per target: how many kills the stack needs (the largest faction total) and per issuing faction.</summary>
        public static Control MassacreSummary(List<MissionInfo> active, bool compact)
        {
            var stacks = active.Where(m => m.IsMassacre).GroupBy(m => m.TargetFaction ?? "?").ToList();
            if (stacks.Count == 0) return null;
            var p = new StackPanel { Spacing = 8 };
            foreach (var s in stacks)
            {
                var byFaction = s.GroupBy(m => m.Faction ?? "?").Select(g => (faction: g.Key, need: g.Sum(m => m.KillCount), done: g.Sum(m => Math.Min(m.Kills, m.KillCount)), reward: g.Sum(m => m.Reward))).OrderByDescending(x => x.need).ToList();
                var need = byFaction.Max(x => x.need);
                var done = byFaction.Max(x => x.done);
                var box = V(5, Dock(AccentChip(ShortCr(s.Sum(m => m.Reward))), T($"⚔ {s.Key}", 13, Look.Text, FontWeight.SemiBold, false)),
                    Meter($"{Math.Max(0, need - done)} kills to go · {s.Count()} missions from {byFaction.Count} factions", need > 0 ? done / (double)need : 0, $"{done} / {need}", Look.Bad));
                if (!compact)
                    foreach (var f in byFaction)
                        box.Children.Add(Dock(Kit.Dim($"{f.done} / {f.need} · {ShortCr(f.reward)}", 11), Kit.Dim(f.faction, 11)));
                p.Children.Add(Inset(box, 12));
            }

            return p;
        }

        public static Control GoalCard(CommunityGoal g, bool compact)
        {
            var right = Hz(6, g.Complete ? Good("finished") : g.Expiry.HasValue ? Chip(Left(g.Expiry), Look.Surface2, (g.Expiry.Value - DateTime.UtcNow).TotalHours < 24 ? Look.Warn : Look.Dim, 10.5) : null, g.Joined ? Info("joined") : Chip("not joined", Look.Surface2, Look.Faint, 10.5));
            var title = T(g.Title ?? "Community goal", 13.5, Look.Text, FontWeight.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            var box = V(4, Dock(right, title));
            if (g.System != null) box.Children.Add(Hz(6, BlueprintCard.SystemLink(g.System), Kit.Dim(g.Market ?? "", 11)));
            var lines = new List<string>();
            if (g.MyContribution > 0) lines.Add($"you: {g.MyContribution:N0}" + (g.PercentileBand > 0 ? $" · top {g.PercentileBand}%" : "") + (g.InTopRank ? $" · in the top {g.TopRankSize}" : ""));
            if (g.Total > 0) lines.Add($"total {g.Total:N0} from {g.Contributors:N0} commanders");
            if (g.TierReached != null) lines.Add($"{g.TierReached}" + (g.TopTier != null ? $" of {g.TopTier}" : ""));
            foreach (var l in lines.Take(compact ? 2 : 3)) box.Children.Add(Kit.Dim(l, 11.5));
            if (g.Bonus > 0 || g.Reward.HasValue) box.Children.Add(AccentChip(g.Reward.HasValue ? "reward paid " + ShortCr(g.Reward.Value) : "bonus now " + ShortCr(g.Bonus)));
            if (!compact && !string.IsNullOrWhiteSpace(g.TopTierBonus)) box.Children.Add(Kit.Dim("Top tier: " + g.TopTierBonus, 11));
            if (!compact) box.Children.Add(Kit.Dim("Updated " + g.Updated.ToLocalTime().ToString("d MMM, HH:mm") + " (the game sends this when you're in its system or open the CG)", 10.5));
            return Inset(box, 12);
        }

        // ------------------------------------------------------------------ page

        private bool Match(MissionInfo m)
        {
            var q = (search.Text ?? "").Trim();
            if (q.Length == 0) return true;
            return new[] { m.Title, m.Name, m.Faction, m.DestinationSystem, m.DestinationStation, m.TargetFaction, m.Commodity, m.Kind }.Any(x => x != null && x.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static Border Tile(string label, string value, string sub, IBrush brush = null)
        {
            var big = Big(value, 28);
            if (brush != null) big.Foreground = brush;
            var v = V(3, T(label, 12, Look.Dim, FontWeight.Medium, false), big);
            if (sub != null) v.Children.Add(Kit.Dim(sub, 11.5));
            return Card(v, 18);
        }

        private void Build()
        {
            body.Children.Clear();
            grouping.IsVisible = view.Selected != "cg";
            var all = MissionTracker.Instance.All();
            var active = MissionTracker.Instance.Active();
            if (view.Selected == "cg")
            {
                var goals = MissionTracker.Instance.Goals();
                body.Children.Add(Cols("*,*,*", 14,
                    Tile("Community goals", goals.Count(g => !g.Complete).ToString(), $"{goals.Count(g => g.Complete)} finished"),
                    Tile("Joined", goals.Count(g => g.Joined && !g.Complete).ToString(), "running goals you're in"),
                    Tile("Rewards paid", ShortCr(goals.Sum(g => g.Reward ?? 0)), "from finished goals", Look.AccentText)));
                if (goals.Count == 0) body.Children.Add(Card(Empty("No community goals in your journals. The game writes them when you visit a CG system or check the CG list.", "⚑"), 20));
                var wrap = new WrapPanel();
                foreach (var g in goals)
                {
                    var c = GoalCard(g, false);
                    c.Width = 420;
                    c.Margin = new Thickness(0, 0, 12, 12);
                    wrap.Children.Add(c);
                }

                body.Children.Add(wrap);
                return;
            }

            // header tiles
            var next = active.Where(m => m.State == "Active" && m.Expiry.HasValue).OrderBy(m => m.Expiry).FirstOrDefault();
            var ready = active.Count(m => m.State == "Complete" || m.State == "Redirected");
            var weekDone = all.Where(m => m.State == "Completed" && m.Ended > DateTime.UtcNow.AddDays(-7)).ToList();
            body.Children.Add(Cols("*,*,*,*", 14,
                Tile("Active", active.Count.ToString(), ready > 0 ? $"{ready} ready to hand in" : $"{active.Count(m => m.Wing)} wing missions"),
                Tile("Rewards waiting", ShortCr(active.Sum(m => m.Reward)), "credits on active missions", Look.AccentText),
                Tile("Next to expire", next != null ? Left(next.Expiry).Replace(" left", "") : "–", next?.Title, next != null && (next.Expiry.Value - DateTime.UtcNow).TotalHours < 2 ? Look.Bad : null),
                Tile("Done this week", weekDone.Count.ToString(), ShortCr(weekDone.Sum(m => m.Reward)) + " earned")));

            IEnumerable<MissionInfo> list;
            switch (view.Selected)
            {
                case "done":
                    list = all.Where(m => m.State == "Completed").OrderByDescending(m => m.Ended);
                    break;
                case "failed":
                    list = all.Where(m => m.State == "Failed" || m.State == "Abandoned" || m.State == "Gone" || m.IsActive && m.Expiry < DateTime.UtcNow && m.State == "Active").OrderByDescending(m => m.Ended ?? m.Expiry);
                    break;
                default:
                    list = active;
                    var massacre = MassacreSummary(active, false);
                    if (massacre != null) body.Children.Add(Card(V(10, CardHeader("Massacre stacks", "Each kill of the target faction counts for one mission per issuing faction: the biggest faction total is what you need"), massacre), 20));
                    break;
            }

            var items = list.Where(Match).Take(200).ToList();
            if (items.Count == 0)
            {
                body.Children.Add(Card(Empty(view.Selected == "active" ? "No active missions. Accept some at a mission board and they show up here live." : "Nothing here in the journal history you load (Settings → History).", "✉"), 20));
                return;
            }

            Func<MissionInfo, string> key;
            switch (view.Selected == "active" ? grouping.Selected : "none")
            {
                case "dest":
                    key = m => m.DestinationSystem ?? m.OriginSystem ?? "Unknown destination";
                    break;
                case "faction":
                    key = m => m.Faction ?? "Unknown faction";
                    break;
                case "kind":
                    key = m => m.Kind;
                    break;
                default:
                    key = m => "";
                    break;
            }

            foreach (var g in items.GroupBy(key))
            {
                var wrap = new WrapPanel();
                foreach (var m in g)
                {
                    var c = MissionCard(m, false);
                    c.Width = 400;
                    c.Margin = new Thickness(0, 0, 12, 12);
                    wrap.Children.Add(c);
                }

                if (g.Key == "") body.Children.Add(wrap);
                else body.Children.Add(V(8, Dock(Kit.Dim($"{g.Count()} · {ShortCr(g.Sum(m => m.Reward))}", 12), H(g.Key, 15)), wrap));
            }
        }
    }
}
