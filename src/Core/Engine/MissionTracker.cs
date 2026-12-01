using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class MissionInfo
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Title { get; set; }
        public string Faction { get; set; }
        public string DestinationSystem { get; set; }
        public string DestinationStation { get; set; }
        public string DestinationSettlement { get; set; }
        public string OriginSystem { get; set; }
        public string OriginStation { get; set; }
        public DateTime Accepted { get; set; }
        public DateTime? Expiry { get; set; }
        public long Reward { get; set; }
        public long Donation { get; set; }
        public string Commodity { get; set; }
        public int Count { get; set; }
        public int KillCount { get; set; }
        public int Kills { get; set; }
        public string TargetFaction { get; set; }
        public string Target { get; set; }
        public string TargetType { get; set; }
        public int Passengers { get; set; }
        public string PassengerType { get; set; }
        public bool PassengerVips { get; set; }
        public bool PassengerWanted { get; set; }
        public bool Wing { get; set; }
        public string Influence { get; set; }
        public string Reputation { get; set; }
        public string State { get; set; } = "Active"; // Active, Redirected, Complete, Completed, Failed, Abandoned
        public DateTime? Ended { get; set; }
        public int Collected { get; set; }
        public int Delivered { get; set; }
        public int ToDeliver { get; set; }
        public List<string> Materials { get; set; } = new List<string>();

        public bool IsActive => State == "Active" || State == "Redirected" || State == "Complete";
        public bool IsMassacre => (Name ?? "").IndexOf("Massacre", StringComparison.OrdinalIgnoreCase) >= 0 && KillCount > 0;

        public string Kind
        {
            get
            {
                var n = (Name ?? "").ToLowerInvariant();
                if (IsMassacre) return "Massacre";
                if (n.Contains("assassinate") || n.Contains("hitman")) return "Assassination";
                if (n.Contains("passenger") || n.Contains("sightseeing") || n.Contains("longdistance") || Passengers > 0) return "Passengers";
                if (n.Contains("collect") || n.Contains("mining")) return "Source / mine";
                if (n.Contains("delivery") || n.Contains("courier") || n.Contains("smuggle")) return n.Contains("courier") ? "Courier" : n.Contains("smuggle") ? "Smuggling" : "Delivery";
                if (n.Contains("salvage")) return "Salvage";
                if (n.Contains("scan") || n.Contains("survey") || n.Contains("onfoot")) return n.Contains("onfoot") ? "On foot" : "Scan / survey";
                if (n.Contains("rescue")) return "Rescue";
                if (n.Contains("disable") || n.Contains("piracy") || n.Contains("pirate")) return "Combat";
                return "Other";
            }
        }
    }

    public class CommunityGoal
    {
        public long Id { get; set; }
        public string Title { get; set; }
        public string System { get; set; }
        public string Market { get; set; }
        public DateTime? Expiry { get; set; }
        public bool Complete { get; set; }
        public long Total { get; set; }
        public long MyContribution { get; set; }
        public long Contributors { get; set; }
        public int PercentileBand { get; set; }
        public string TierReached { get; set; }
        public string TopTier { get; set; }
        public string TopTierBonus { get; set; }
        public int TopRankSize { get; set; }
        public bool InTopRank { get; set; }
        public long Bonus { get; set; }
        public bool Joined { get; set; }
        public long? Reward { get; set; }
        public bool Discarded { get; set; }
        public DateTime Updated { get; set; }
    }

    /// <summary>Active and recent missions (with massacre kill stacks and cargo progress) and community goals, from the journals.</summary>
    public class MissionTracker
    {
        private static MissionTracker instance;
        public static MissionTracker Instance => instance ?? (instance = new MissionTracker());
        public readonly object Sync = new object();
        public event Action Changed;

        private readonly Dictionary<long, MissionInfo> missions = new Dictionary<long, MissionInfo>();
        private readonly Dictionary<long, CommunityGoal> goals = new Dictionary<long, CommunityGoal>();
        private string system, station;

        public static readonly string[] Events =
        {
            "Missions", "MissionAccepted", "MissionCompleted", "MissionFailed", "MissionAbandoned", "MissionRedirected", "CargoDepot", "Bounty", "FactionKillBond",
            "CommunityGoal", "CommunityGoalJoin", "CommunityGoalDiscard", "CommunityGoalReward", "Docked", "Location", "FSDJump", "Died"
        };

        public void Start() => LiveJournal.Instance.JournalEvent += Apply;

        public List<MissionInfo> All()
        {
            lock (Sync) return missions.Values.ToList();
        }

        public List<MissionInfo> Active()
        {
            lock (Sync) return missions.Values.Where(m => m.IsActive && (m.Expiry == null || m.Expiry > DateTime.UtcNow || m.State == "Complete")).OrderBy(m => m.Expiry ?? DateTime.MaxValue).ToList();
        }

        public List<CommunityGoal> Goals()
        {
            lock (Sync) return goals.Values.Where(g => !g.Discarded).OrderBy(g => g.Complete).ThenBy(g => g.Expiry ?? DateTime.MaxValue).ToList();
        }

        private static string S(JToken t) => t == null || t.Type == JTokenType.Null ? null : (string)t;

        private MissionInfo Get(long id, string name)
        {
            if (!missions.TryGetValue(id, out var m)) missions[id] = m = new MissionInfo { Id = id, Name = name };
            if (m.Name == null) m.Name = name;
            return m;
        }

        private static string Pretty(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Mission";
            var n = name.Replace("Mission_", "").Replace("_name", "");
            n = System.Text.RegularExpressions.Regex.Replace(n, "_", " ");
            return System.Text.RegularExpressions.Regex.Replace(n, "(?<=[a-z])(?=[A-Z])", " ");
        }

        private void Apply(JObject e)
        {
            var name = S(e["event"]);
            if (Array.IndexOf(Events, name) < 0) return;
            var time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            var changed = true;
            lock (Sync)
            {
                switch (name)
                {
                    case "Location":
                    case "FSDJump":
                        system = S(e["StarSystem"]) ?? system;
                        station = (bool?)e["Docked"] == true ? S(e["StationName"]) : null;
                        changed = false;
                        break;
                    case "Docked":
                        system = S(e["StarSystem"]) ?? system;
                        station = S(e["StationName"]);
                        changed = false;
                        break;
                    case "Missions":
                    {
                        // the game's own list at login: what's still active, failed, or done and waiting
                        var active = new HashSet<long>();
                        void Mark(JToken list, string state)
                        {
                            foreach (var m in (list as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                            {
                                var id = (long?)m["MissionID"] ?? 0;
                                if (id == 0) continue;
                                var mi = Get(id, S(m["Name"]));
                                if (mi.Title == null) mi.Title = Pretty(mi.Name);
                                var secs = (long?)m["Expires"];
                                if (secs.HasValue && secs > 0) mi.Expiry = time.AddSeconds(secs.Value);
                                if (!(state == "Active" && mi.State == "Redirected")) mi.State = state;
                                if (state != "Failed") active.Add(id);
                                if ((bool?)m["PassengerMission"] == true && mi.Passengers == 0) mi.Passengers = 1;
                            }
                        }

                        Mark(e["Active"], "Active");
                        Mark(e["Complete"], "Complete");
                        Mark(e["Failed"], "Failed");
                        foreach (var m in missions.Values.Where(x => x.IsActive && !active.Contains(x.Id)).ToList())
                        {
                            m.State = "Gone";
                            m.Ended = m.Ended ?? time;
                        }

                        break;
                    }
                    case "MissionAccepted":
                    {
                        var m = Get((long?)e["MissionID"] ?? 0, S(e["Name"]));
                        m.Title = S(e["LocalisedName"]) ?? Pretty(m.Name);
                        m.Faction = S(e["Faction"]);
                        m.DestinationSystem = S(e["DestinationSystem"]);
                        m.DestinationStation = S(e["DestinationStation"]);
                        m.DestinationSettlement = S(e["DestinationSettlement"]);
                        m.OriginSystem = system;
                        m.OriginStation = station;
                        m.Accepted = time;
                        m.Expiry = (DateTime?)e["Expiry"] ?? m.Expiry;
                        m.Reward = (long?)e["Reward"] ?? 0;
                        m.Donation = (long?)e["Donation"] ?? 0;
                        m.Commodity = S(e["Commodity_Localised"]) ?? S(e["Commodity"]);
                        m.Count = (int?)e["Count"] ?? 0;
                        m.KillCount = (int?)e["KillCount"] ?? 0;
                        m.TargetFaction = S(e["TargetFaction"]);
                        m.Target = S(e["Target_Localised"]) ?? S(e["Target"]);
                        m.TargetType = S(e["TargetType_Localised"]) ?? S(e["TargetType"]);
                        m.Passengers = (int?)e["PassengerCount"] ?? 0;
                        m.PassengerType = S(e["PassengerType"]);
                        m.PassengerVips = (bool?)e["PassengerVIPs"] == true;
                        m.PassengerWanted = (bool?)e["PassengerWanted"] == true;
                        m.Wing = (bool?)e["Wing"] == true;
                        m.Influence = S(e["Influence"]);
                        m.Reputation = S(e["Reputation"]);
                        m.State = "Active";
                        break;
                    }
                    case "MissionRedirected":
                    {
                        var m = Get((long?)e["MissionID"] ?? 0, S(e["Name"]));
                        m.DestinationSystem = S(e["NewDestinationSystem"]) ?? m.DestinationSystem;
                        m.DestinationStation = S(e["NewDestinationStation"]) ?? m.DestinationStation;
                        m.State = "Redirected";
                        break;
                    }
                    case "CargoDepot":
                    {
                        var m = Get((long?)e["MissionID"] ?? 0, null);
                        m.Collected = (int?)e["ItemsCollected"] ?? m.Collected;
                        m.Delivered = (int?)e["ItemsDelivered"] ?? m.Delivered;
                        m.ToDeliver = (int?)e["TotalItemsToDeliver"] ?? m.ToDeliver;
                        if (m.Commodity == null) m.Commodity = S(e["CargoType_Localised"]) ?? S(e["CargoType"]);
                        break;
                    }
                    case "MissionCompleted":
                    {
                        var m = Get((long?)e["MissionID"] ?? 0, S(e["Name"]));
                        if (m.Title == null) m.Title = S(e["LocalisedName"]) ?? Pretty(m.Name);
                        m.Faction = m.Faction ?? S(e["Faction"]);
                        m.Reward = (long?)e["Reward"] ?? m.Reward;
                        m.State = "Completed";
                        m.Ended = time;
                        m.Materials = (e["MaterialsReward"] as JArray)?.OfType<JObject>().Select(x => $"{(int?)x["Count"] ?? 1}× {S(x["Name_Localised"]) ?? S(x["Name"])}").ToList() ?? new List<string>();
                        foreach (var c in (e["CommodityReward"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                            m.Materials.Add($"{(int?)c["Count"] ?? 1}× {S(c["Name_Localised"]) ?? S(c["Name"])}");
                        break;
                    }
                    case "MissionFailed":
                    case "MissionAbandoned":
                    {
                        var m = Get((long?)e["MissionID"] ?? 0, S(e["Name"]));
                        if (m.Title == null) m.Title = S(e["LocalisedName"]) ?? Pretty(m.Name);
                        m.State = name == "MissionFailed" ? "Failed" : "Abandoned";
                        m.Ended = time;
                        break;
                    }
                    case "Bounty":
                    case "FactionKillBond":
                    {
                        // massacre stacking: a kill counts for the oldest unfinished mission of each issuing faction
                        var victim = S(e["VictimFaction_Localised"]) ?? S(e["VictimFaction"]);
                        if (victim == null) break;
                        var open = missions.Values.Where(m => m.IsActive && m.IsMassacre && m.Kills < m.KillCount && string.Equals(m.TargetFaction, victim, StringComparison.OrdinalIgnoreCase) && m.Accepted <= time)
                                           .GroupBy(m => m.Faction).Select(g => g.OrderBy(m => m.Accepted).First()).ToList();
                        foreach (var m in open) m.Kills++;
                        changed = open.Count > 0;
                        break;
                    }
                    case "Died":
                        changed = false;
                        break;
                    case "CommunityGoal":
                        foreach (var c in (e["CurrentGoals"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                        {
                            var id = (long?)c["CGID"] ?? 0;
                            if (!goals.TryGetValue(id, out var g)) goals[id] = g = new CommunityGoal { Id = id };
                            g.Title = S(c["Title"]);
                            g.System = S(c["SystemName"]);
                            g.Market = S(c["MarketName"]);
                            g.Expiry = (DateTime?)c["Expiry"];
                            g.Complete = (bool?)c["IsComplete"] == true;
                            g.Total = (long?)c["CurrentTotal"] ?? 0;
                            g.MyContribution = (long?)c["PlayerContribution"] ?? 0;
                            g.Contributors = (long?)c["NumContributors"] ?? 0;
                            g.PercentileBand = (int?)c["PlayerPercentileBand"] ?? 0;
                            g.TierReached = S(c["TierReached"]);
                            g.TopTier = S(c["TopTier"]?["Name"]);
                            g.TopTierBonus = S(c["TopTier"]?["Bonus"]);
                            g.TopRankSize = (int?)c["TopRankSize"] ?? 0;
                            g.InTopRank = (bool?)c["PlayerInTopRank"] == true;
                            g.Bonus = (long?)c["Bonus"] ?? 0;
                            g.Joined = g.Joined || g.MyContribution > 0;
                            g.Updated = time;
                        }

                        break;
                    case "CommunityGoalJoin":
                    case "CommunityGoalDiscard":
                    case "CommunityGoalReward":
                    {
                        var id = (long?)e["CGID"] ?? 0;
                        if (!goals.TryGetValue(id, out var g)) goals[id] = g = new CommunityGoal { Id = id, Title = S(e["Name"]), System = S(e["System"]) };
                        if (name == "CommunityGoalJoin") g.Joined = true;
                        if (name == "CommunityGoalDiscard") g.Discarded = true;
                        if (name == "CommunityGoalReward")
                        {
                            g.Reward = (long?)e["Reward"];
                            g.Complete = true;
                        }

                        g.Updated = time;
                        break;
                    }
                    default:
                        changed = false;
                        break;
                }
            }

            if (changed && LiveJournal.Instance.Loaded) Changed?.Invoke();
        }
    }
}
