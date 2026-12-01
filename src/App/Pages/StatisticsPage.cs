using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using Newtonsoft.Json.Linq;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>The game's lifetime statistics (Statistics journal event): every section the game records.</summary>
    public class StatisticsPage : Page
    {
        private readonly TextBox filter = Input("Filter statistics…", null, 260);
        private readonly Grid top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*") };
        private readonly WrapPanel cards = new WrapPanel();
        private string subtitle = "";
        private double width;

        public override string Title => "Statistics";
        public override string Subtitle => subtitle;

        private static readonly (string Key, string Title)[] Sections =
        {
            ("Bank_Account", "Bank account"), ("Combat", "Combat"), ("Crime", "Crime"), ("Smuggling", "Smuggling"), ("Trading", "Trading"),
            ("Mining", "Mining"), ("Exploration", "Exploration"), ("Exobiology", "Exobiology"), ("Passengers", "Passengers"),
            ("Search_And_Rescue", "Search and rescue"), ("TG_ENCOUNTERS", "Thargoid encounters"), ("Crafting", "Engineering & crafting"),
            ("Crew", "Crew"), ("Multicrew", "Multicrew"), ("Material_Trader_Stats", "Material traders"), ("FLEETCARRIER", "Fleet carrier"),
            ("CQC", "CQC"), ("Squadron", "Squadron")
        };

        public StatisticsPage()
        {
            filter.TextChanged += (s, e) => Refresh();
            cards.SizeChanged += (s, e) =>
            {
                if (Math.Abs(e.NewSize.Width - width) > 1)
                {
                    width = e.NewSize.Width;
                    Layout();
                }
            };
            var refresh = Btn("Refresh", Refresh, BtnKind.Soft, "The game writes new statistics every time it starts");
            Content = Toolbar(Hz(12, filter, refresh), Scroll(V(18, top, cards, new Border { Height = 6 })));
            Live(Refresh, f => GameStatistics.Instance.Changed += f);
        }

        private void Layout()
        {
            if (width <= 0) return;
            var cols = Math.Max(1, (int)(width / 360));
            var w = Math.Floor((width - 18 * cols) / cols) - 0.5;
            foreach (var c in cards.Children) c.Width = w;
        }

        private new void Refresh()
        {
            var gs = GameStatistics.Instance;
            JObject stats;
            DateTime? time;
            lock (gs.Sync)
            {
                stats = gs.Latest;
                time = gs.Time;
            }

            top.Children.Clear();
            cards.Children.Clear();
            if (stats == null)
            {
                subtitle = gs.Ready ? "No statistics found" : "Reading journals…";
                NotifyHeader();
                cards.Children.Add(Empty(gs.Ready ? "No Statistics entry in your journals yet. The game writes one each time you load into the game." : "Reading your journals…", "∑"));
                return;
            }

            subtitle = $"From the game, {(time.HasValue ? "recorded " + Ago(time.Value) : "")} · updated every time the game starts";
            NotifyHeader();

            long G(string s, string k) => gs.Get(s, k);
            var kills = G("Combat", "Bounties_Claimed") + G("Combat", "Combat_Bonds") + G("Combat", "Assassinations") + G("Combat", "Skimmers_Killed") + G("Combat", "OnFoot_Combat_Bonds") + G("Combat", "OnFoot_Skimmers_Killed");
            var tiles = new[]
            {
                ("Time played", Duration(G("Exploration", "Time_Played")), "in game"),
                ("Hyperspace distance", $"{G("Exploration", "Total_Hyperspace_Distance"):N0} ly", $"{G("Exploration", "Total_Hyperspace_Jumps"):N0} jumps"),
                ("Systems visited", G("Exploration", "Systems_Visited").ToString("N0"), $"furthest {G("Exploration", "Greatest_Distance_From_Start"):N0} ly from start"),
                ("Kills", kills.ToString("N0"), $"{G("Combat", "Bounties_Claimed"):N0} bounties · {G("Combat", "Combat_Bonds"):N0} bonds"),
                ("Thargoids killed", G("TG_ENCOUNTERS", "TG_ENCOUNTER_KILLED").ToString("N0"), $"{G("TG_ENCOUNTERS", "TG_ENCOUNTER_TOTAL"):N0} encounters"),
                ("Current wealth", ShortCr(G("Bank_Account", "Current_Wealth")), $"insurance claims {G("Bank_Account", "Insurance_Claims"):N0}")
            };
            for (var i = 0; i < tiles.Length; i++)
            {
                var (label, value, note) = tiles[i];
                var card = Card(V(4, Kit.Dim(label, 12.5), Big(value, 24), Kit.Dim(note, 11)), 16);
                card.Margin = new Thickness(i == 0 ? 0 : 7, 0, i == tiles.Length - 1 ? 0 : 7, 0);
                Grid.SetColumn(card, i);
                top.Children.Add(card);
            }

            var words = (filter.Text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var known = Sections.Select(s => s.Key).ToList();
            var sectionNames = Sections.Where(s => stats[s.Key] is JObject).Select(s => (s.Key, s.Title))
                .Concat(stats.Properties().Where(p => p.Value is JObject && !known.Contains(p.Name)).Select(p => (p.Name, Label(p.Name))));
            foreach (var (key, title) in sectionNames)
            {
                var section = (JObject)stats[key];
                var rows = new StackPanel { Spacing = 6 };
                foreach (var p in section.Properties())
                {
                    var label = Label(p.Name);
                    if (words.Length > 0 && !words.All(w => (title + " " + label).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    var value = Format(p.Name, p.Value);
                    var v = T(value, 13, Look.Text, FontWeight.SemiBold, false);
                    v.HorizontalAlignment = HorizontalAlignment.Right;
                    rows.Children.Add(Dock(v, T(label, 12.5, Look.Dim, FontWeight.Normal)));
                }

                if (rows.Children.Count == 0) continue;
                var card = Card(V(12, H(title, 15), rows), 18);
                card.Margin = new Thickness(0, 0, 18, 18);
                cards.Children.Add(card);
            }

            if (cards.Children.Count == 0) cards.Children.Add(Empty("Nothing matches.", "⌕"));
            Layout();
        }

        private static readonly Dictionary<string, string> Words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TG"] = "Thargoid", ["SRV"] = "SRV", ["CQC"] = "CQC", ["FSD"] = "FSD", ["NPC"] = "NPC", ["OnFoot"] = "on foot", ["FLEETCARRIER"] = "", ["KDR"] = "K/D ratio",
            ["Profits"] = "profits", ["MicroResources"] = "micro-resources", ["Engineers"] = "engineers"
        };

        private static string Label(string key)
        {
            var parts = key.Split('_').Where(p => p.Length > 0).Select(p => Words.TryGetValue(p, out var w) ? w : p.ToLowerInvariant()).Where(p => p.Length > 0);
            var s = string.Join(" ", parts).Trim();
            s = Regex.Replace(s, @"\btg\b", "Thargoid");
            return s.Length == 0 ? key : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        private static string Duration(long seconds)
        {
            if (seconds <= 0) return "0 h";
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalDays >= 1 ? $"{(int)t.TotalHours:N0} h {t.Minutes} min" : $"{t.Hours} h {t.Minutes} min";
        }

        private static readonly Regex CreditWords = new Regex(@"(profit|wealth|spent|cost|reward|payout|earning|insurance|total_fines|total_bounties|highest_bounty|value|balance|income|revenue|bounty_hunting|_credits|purchases|bounties_earned|refuel|repair|rearm|upkeep|transaction)", RegexOptions.IgnoreCase);

        private static string Format(string key, JToken v)
        {
            if (v == null || v.Type == JTokenType.Null) return "—";
            if (v.Type == JTokenType.String) return (string)v;
            if (v.Type == JTokenType.Boolean) return (bool)v ? "Yes" : "No";
            if (v.Type != JTokenType.Integer && v.Type != JTokenType.Float) return v.ToString();
            var d = (double)v;
            var k = key.ToLowerInvariant();
            if ((k.Contains("time") && !k.Contains("times")) || k.Contains("duration"))
                return k.Contains("timestamp") ? DateTimeOffset.FromUnixTimeSeconds((long)d).LocalDateTime.ToString("g", CultureInfo.CurrentCulture) : Duration((long)d);
            if (k.Contains("onfoot_distance")) return d >= 1000 ? $"{d / 1000:N1} km" : $"{d:N0} m";
            if (k.Contains("distance")) return $"{d:N0} ly";
            if (k.EndsWith("_ratio") || k.Contains("kdr")) return d.ToString("0.##", CultureInfo.InvariantCulture);
            if (k.Contains("percent")) return $"{d:0.#}%";
            if (CreditWords.IsMatch(k) && !k.Contains("count") && !k.Contains("number") && !k.Contains("claims")) return d >= 1_000_000 ? ShortCr(d) + $"  ({d:N0})" : $"{d:N0} cr";
            return d == Math.Floor(d) ? d.ToString("N0", CultureInfo.CurrentCulture) : d.ToString("N2", CultureInfo.CurrentCulture);
        }
    }
}
