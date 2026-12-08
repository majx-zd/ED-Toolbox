using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class EngineerStatus
    {
        public string Name;
        public string Progress;   // Known / Invited / Acquainted / Unlocked / Barred
        public int Rank;          // 1-5 = highest grade you can have them craft
        public int RankProgress;  // % towards the next rank
        public DateTime Updated;
        public bool Unlocked => string.Equals(Progress, "Unlocked", StringComparison.OrdinalIgnoreCase);
    }

    public class PinOption
    {
        public string Engineer;
        public string Blueprint;   // key, e.g. FSD_LongRange
        public string Module;      // module type, e.g. Frame Shift Drive
        public string Name;        // blueprint name, e.g. Increased range
        public int MaxGrade;       // the engineer's max grade for it
        public string Label => $"{Module}: {Name}";
    }

    public class PinRecommendation
    {
        public PinOption Option;
        public string Reason;
        public bool InPlan;
    }

    /// <summary>
    /// Engineers from your whole journal history (status, rank, best grade you've rolled per blueprint), your pinned
    /// blueprints (the journal doesn't record pins, so you set them here, one per engineer like in game) and
    /// recommendations for what to pin where.
    /// </summary>
    public class EngineerData
    {
        private static EngineerData instance;
        public static EngineerData Instance => instance ?? (instance = new EngineerData());

        public readonly object Sync = new object();
        public Dictionary<string, EngineerStatus> Status { get; } = new Dictionary<string, EngineerStatus>(StringComparer.OrdinalIgnoreCase);
        /// <summary>"engineer|blueprint" -> best level crafted.</summary>
        public Dictionary<string, int> Crafted { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Pins { get; private set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool Ready { get; private set; }
        public event Action Changed;
        private readonly HashSet<string> seen = new HashSet<string>();

        private static string PinsPath => Path.Combine(BuildStore.Folder, "pinned-blueprints.json");

        /// <summary>Blueprints worth having remotely, roughly in order of how much they matter to most commanders.</summary>
        public static readonly (string blueprint, string module, int weight, string why)[] Priorities =
        {
            ("FSD_LongRange", "Frame Shift Drive", 100, "jump range on every ship"),
            ("Engine_Dirty", "Thrusters", 90, "speed on every ship"),
            ("PowerPlant_Boosted", "Power Plant", 85, "more power for everything else"),
            ("PowerDistributor_HighFrequency", "Power Distributor", 80, "faster capacitor recharge"),
            ("ShieldBooster_HeavyDuty", "Shield Booster", 80, "bigger shields, up to 8 boosters"),
            ("ShieldGenerator_Reinforced", "Shield Generator", 75, "stronger shields"),
            ("HullReinforcement_HeavyDuty", "Hull Reinforcement Package", 70, "hull for combat builds"),
            ("Armour_HeavyDuty", "Armour", 65, "bulkheads for combat builds"),
            ("ShieldBooster_Resistive", "Shield Booster", 55, "resistant shield builds"),
            ("Sensor_LongRange", "Sensors", 40, "targeting at range"),
            ("FuelScoop_Shielded", "Fuel Scoop", 25, "explorer durability"),
            ("ShieldCellBank_Rapid", "Shield Cell Bank", 35, "combat sustain"),
            ("Weapon_Overcharged", "Multi-cannon", 50, "damage"),
            ("Weapon_Overcharged", "Pulse Laser", 45, "damage"),
            ("Weapon_LongRange", "Beam Laser", 45, "damage at range"),
            ("Misc_LightWeight", "Frame Shift Wake Scanner", 10, "weight"),
            ("Sensor_LightWeight", "Sensors", 30, "weight for explorers"),
            ("LifeSupport_LightWeight", "Life Support", 20, "weight for explorers"),
            ("Engine_Tuned", "Thrusters", 30, "cool, efficient thrusters"),
            ("PowerDistributor_PriorityEngines", "Power Distributor", 40, "boost-heavy builds")
        };

        public void Start(Func<string> folder)
        {
            LoadPins();
            LiveJournal.Instance.JournalEvent += e =>
            {
                var name = (string)e["event"];
                if (name != "EngineerProgress" && name != "EngineerCraft") return;
                if (Apply(e)) Changed?.Invoke();
            };
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var f = folder() ?? NavRoute.DefaultJournalFolder;
                    if (Directory.Exists(f))
                        foreach (var file in new DirectoryInfo(f).GetFiles("Journal.*.log").OrderBy(x => x.LastWriteTimeUtc))
                        {
                            try
                            {
                                using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                                using (var reader = new StreamReader(stream))
                                {
                                    string line;
                                    while ((line = reader.ReadLine()) != null)
                                    {
                                        if (line.IndexOf("\"event\":\"EngineerProgress\"", StringComparison.Ordinal) < 0 && line.IndexOf("\"event\":\"EngineerCraft\"", StringComparison.Ordinal) < 0) continue;
                                        try
                                        {
                                            Apply(JObject.Parse(line));
                                        }
                                        catch
                                        {
                                            // malformed
                                        }
                                    }
                                }
                            }
                            catch
                            {
                                // locked
                            }
                        }
                }
                catch
                {
                    // no journals
                }

                Ready = true;
                Changed?.Invoke();
            });
        }

        private bool Apply(JObject e)
        {
            var time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            var key = time.ToString("o") + (string)e["event"] + (string)e["Engineer"] + (string)e["BlueprintName"];
            lock (Sync)
            {
                if (!seen.Add(key)) return false;
                if ((string)e["event"] == "EngineerCraft")
                {
                    var engineer = (string)e["Engineer"];
                    var bp = (string)e["BlueprintName"];
                    var level = (int?)e["Level"] ?? 0;
                    if (engineer == null || bp == null) return false;
                    var k = engineer + "|" + bp;
                    if (!Crafted.TryGetValue(k, out var best) || level > best) Crafted[k] = level;
                    // crafting proves at least this rank
                    Update(engineer, "Unlocked", null, null, time, level);
                    return true;
                }

                if (e["Engineers"] is JArray list)
                    foreach (var x in list) Update((string)x["Engineer"], (string)x["Progress"], (int?)x["Rank"], (int?)x["RankProgress"], time, 0);
                else Update((string)e["Engineer"], (string)e["Progress"], (int?)e["Rank"], (int?)e["RankProgress"], time, 0);
                return true;
            }
        }

        private void Update(string engineer, string progress, int? rank, int? rankProgress, DateTime time, int minRank)
        {
            if (string.IsNullOrEmpty(engineer)) return;
            if (!Status.TryGetValue(engineer, out var s)) Status[engineer] = s = new EngineerStatus { Name = engineer };
            if (time < s.Updated && minRank == 0) return;
            if (progress != null) s.Progress = progress;
            if (rank.HasValue) s.Rank = rank.Value;
            if (rankProgress.HasValue) s.RankProgress = rankProgress.Value;
            s.Rank = Math.Max(s.Rank, minRank);
            if (minRank == 0) s.Updated = time;
        }

        // ------------------------------------------------------------------ pins

        private void LoadPins()
        {
            try
            {
                if (File.Exists(PinsPath)) Pins = new Dictionary<string, string>(JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(PinsPath)) ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                Pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        /// <summary>Pins one blueprint with an engineer (option key "module|blueprint", null = unpin).</summary>
        public void SetPin(string engineer, string optionKey)
        {
            lock (Sync)
            {
                if (string.IsNullOrEmpty(optionKey)) Pins.Remove(engineer);
                else Pins[engineer] = optionKey;
                try
                {
                    Directory.CreateDirectory(BuildStore.Folder);
                    File.WriteAllText(PinsPath, JsonConvert.SerializeObject(Pins, Formatting.Indented));
                }
                catch
                {
                    // read-only
                }
            }

            Changed?.Invoke();
        }

        public static string OptionKey(PinOption o) => o.Module + "|" + o.Blueprint;

        // ------------------------------------------------------------------ planning extras: target grade and experimental per engineer

        public class PinPlan
        {
            public int Grade;          // 0 = engineer's access
            public string Experimental; // special key, null = none
        }

        private Dictionary<string, PinPlan> plans;
        private static string PlansPath => Path.Combine(BuildStore.Folder, "pinned-plans.json");

        public PinPlan Plan(string engineer)
        {
            lock (Sync)
            {
                if (plans == null)
                {
                    try
                    {
                        plans = File.Exists(PlansPath) ? JsonConvert.DeserializeObject<Dictionary<string, PinPlan>>(File.ReadAllText(PlansPath)) : null;
                    }
                    catch
                    {
                        plans = null;
                    }

                    plans = new Dictionary<string, PinPlan>(plans ?? new Dictionary<string, PinPlan>(), StringComparer.OrdinalIgnoreCase);
                }

                return plans.TryGetValue(engineer, out var p) ? p : new PinPlan();
            }
        }

        public void SetPlan(string engineer, int? grade = null, string experimental = "\u0001")
        {
            lock (Sync)
            {
                var p = Plan(engineer);
                if (grade.HasValue) p.Grade = grade.Value;
                if (experimental != "\u0001") p.Experimental = experimental;
                plans[engineer] = p;
                try
                {
                    File.WriteAllText(PlansPath, JsonConvert.SerializeObject(plans, Formatting.Indented));
                }
                catch
                {
                    // read-only
                }
            }

            Changed?.Invoke();
        }

        /// <summary>Experimental effects for the pinned module type.</summary>
        public static List<SpecialDef> Experimentals(PinOption pin)
        {
            var data = OutfittingData.Instance;
            return data.Groups.Values.Where(g => string.Equals(g.Name, pin.Module, StringComparison.OrdinalIgnoreCase))
                       .SelectMany(g => g.Specials).Distinct().Select(k => data.Specials.TryGetValue(k, out var s) ? s : null).Where(s => s != null).OrderBy(s => s.Name).ToList();
        }

        /// <summary>
        /// Typical rolls to complete each grade (index = grade). Frontier doesn't publish these and every roll is random, so
        /// they are community averages (Frontier forums, Steam). "Leveled": the engineer is already past that grade with you
        /// (or at grade 5 access), so each roll fills a lot of the grade. "First time": you're still earning reputation at
        /// that grade, so rolls fill less and it takes a few more.
        /// </summary>
        public static readonly int[] RollsLeveled = { 0, 1, 2, 3, 4, 7 };
        public static readonly int[] RollsFirstTime = { 0, 3, 4, 5, 6, 10 };

        /// <summary>True when the engineer is already leveled past this grade with you (rank above it, or grade 5 access).</summary>
        public static bool GradeLeveled(EngineerStatus s, int grade) => s != null && (s.Rank > grade || s.Rank >= 5);

        public static int Rolls(EngineerStatus s, int grade)
        {
            var g = Math.Max(1, Math.Min(5, grade));
            return GradeLeveled(s, g) ? RollsLeveled[g] : RollsFirstTime[g];
        }

        public class GradeCost
        {
            public int Grade;
            public int Rolls;
            public bool Leveled;
            /// <summary>Materials for one roll.</summary>
            public Dictionary<string, int> PerRoll = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            /// <summary>Per roll × rolls.</summary>
            public Dictionary<string, int> Total = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Per-grade cost of G1..grade with this engineer, using the typical roll counts for where you stand with them.</summary>
        public static List<GradeCost> GradeCosts(string blueprint, int grade, EngineerStatus s)
        {
            var list = new List<GradeCost>();
            if (!OutfittingData.Instance.Blueprints.TryGetValue(blueprint, out var bp)) return list;
            foreach (var g in bp.Grades.Where(g => g.Key <= grade).OrderBy(g => g.Key))
            {
                var c = new GradeCost { Grade = g.Key, Rolls = Rolls(s, g.Key), Leveled = GradeLeveled(s, g.Key) };
                foreach (var m in g.Value.Components)
                {
                    c.PerRoll[m.Key] = m.Value;
                    c.Total[m.Key] = m.Value * c.Rolls;
                }

                list.Add(c);
            }

            return list;
        }

        /// <summary>Sum of the per-grade totals.</summary>
        public static Dictionary<string, int> Sum(IEnumerable<GradeCost> costs)
        {
            var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in costs)
            foreach (var m in c.Total)
                totals[m.Key] = (totals.TryGetValue(m.Key, out var n) ? n : 0) + m.Value;
            return totals;
        }

        /// <summary>Materials for G1..grade of a blueprint, one roll each.</summary>
        public static Dictionary<string, int> GradeMaterials(string blueprint, int grade)
        {
            var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (!OutfittingData.Instance.Blueprints.TryGetValue(blueprint, out var bp)) return totals;
            foreach (var g in bp.Grades.Where(g => g.Key <= grade))
            foreach (var c in g.Value.Components)
                totals[c.Key] = (totals.TryGetValue(c.Key, out var n) ? n : 0) + c.Value;
            return totals;
        }

        /// <summary>Everything an engineer can be pinned for (their module types × that type's blueprints).</summary>
        public static List<PinOption> Options(string engineer)
        {
            var data = OutfittingData.Instance;
            var result = new List<PinOption>();
            if (!data.Engineers.TryGetValue(engineer, out var modules)) return result;
            foreach (var m in modules.OrderBy(m => m.Key))
            {
                var keys = data.Groups.Values.Where(g => string.Equals(g.Name, m.Key, StringComparison.OrdinalIgnoreCase)).SelectMany(g => g.Blueprints).Distinct();
                foreach (var key in keys)
                {
                    if (!data.Blueprints.TryGetValue(key, out var bp)) continue;
                    result.Add(new PinOption { Engineer = engineer, Blueprint = key, Module = m.Key, Name = bp.Name, MaxGrade = Math.Min(m.Value, bp.MaxGrade > 0 ? bp.MaxGrade : m.Value) });
                }
            }

            return result;
        }

        public PinOption Pinned(string engineer)
        {
            string key;
            lock (Sync)
                if (!Pins.TryGetValue(engineer, out key)) return null;
            return Options(engineer).FirstOrDefault(o => OptionKey(o) == key);
        }

        public int BestCrafted(string engineer, string blueprint)
        {
            lock (Sync) return Crafted.TryGetValue(engineer + "|" + blueprint, out var l) ? l : 0;
        }

        /// <summary>
        /// One pin per engineer, greedy by importance: each blueprint goes to the engineer with the highest grade for it,
        /// preferring engineers you've unlocked and engineers that are less useful for anything else. Blueprints in
        /// your saved outfitting builds count extra.
        /// </summary>
        public List<PinRecommendation> Recommend(IEnumerable<string> plannedBlueprints)
        {
            var data = OutfittingData.Instance;
            var planned = new HashSet<string>(plannedBlueprints ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var wishes = Priorities.Select(p => (p.blueprint, p.module, weight: p.weight + (planned.Contains(p.blueprint) ? 60 : 0), p.why)).ToList();
            foreach (var b in planned.Where(b => !Priorities.Any(p => p.blueprint == b)))
            {
                var module = data.Groups.Values.FirstOrDefault(g => g.Blueprints.Contains(b))?.Name;
                if (module != null) wishes.Add((b, module, 70, "in your outfitting builds"));
            }

            var all = data.Engineers.Keys.SelectMany(Options).ToList();
            // how valuable each engineer is (number of G5 options they have) — scarce engineers are used first
            var g5 = all.Where(o => o.MaxGrade >= 5).GroupBy(o => o.Engineer).ToDictionary(g => g.Key, g => g.Count());
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<PinRecommendation>();
            foreach (var w in wishes.OrderByDescending(w => w.weight))
            {
                if (result.Any(r => r.Option.Blueprint == w.blueprint && r.Option.Module == w.module)) continue;
                var candidates = all.Where(o => o.Blueprint == w.blueprint && string.Equals(o.Module, w.module, StringComparison.OrdinalIgnoreCase) && !used.Contains(o.Engineer)).ToList();
                if (candidates.Count == 0) continue;
                var best = candidates.Max(o => o.MaxGrade);
                int Rank(string engineer)
                {
                    lock (Sync) return Status.TryGetValue(engineer, out var st) ? (st.Rank > 0 ? st.Rank : st.Unlocked ? 1 : 0) : 0;
                }

                bool IsUnlocked(string engineer)
                {
                    lock (Sync) return Status.TryGetValue(engineer, out var st) && st.Unlocked;
                }

                var pick = candidates.Where(o => o.MaxGrade == best)
                                     .OrderByDescending(o => Math.Min(o.MaxGrade, Rank(o.Engineer)))   // full grade available to you already
                                     .ThenByDescending(o => BestCrafted(o.Engineer, o.Blueprint))      // you've rolled it with them
                                     .ThenByDescending(o => IsUnlocked(o.Engineer) ? 1 : 0)
                                     .ThenBy(o => g5.TryGetValue(o.Engineer, out var n) ? n : 0)       // keep versatile engineers free
                                     .First();
                used.Add(pick.Engineer);
                var reason = planned.Contains(w.blueprint) ? "in your outfitting builds · " + w.why : w.why;
                result.Add(new PinRecommendation { Option = pick, Reason = reason, InPlan = planned.Contains(w.blueprint) });
                if (result.Count >= 14) break;
            }

            return result;
        }
    }
}
