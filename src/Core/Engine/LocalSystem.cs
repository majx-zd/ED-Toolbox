using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class LocalFaction
    {
        public string Name { get; set; }
        public string Government { get; set; }
        public string Allegiance { get; set; }
        public double Influence { get; set; }
        public string State { get; set; }
        public string Happiness { get; set; }
        public double? MyReputation { get; set; }
        public List<string> Active { get; set; } = new List<string>();
        public List<string> Pending { get; set; } = new List<string>();
        public List<string> Recovering { get; set; } = new List<string>();
        public bool Controlling { get; set; }

        public static string RepLabel(double? r)
        {
            if (!r.HasValue) return null;
            var v = r.Value;
            return v <= -90 ? "Hostile" : v <= -35 ? "Unfriendly" : v < 4 ? "Neutral" : v < 35 ? "Cordial" : v < 90 ? "Friendly" : "Allied";
        }
    }

    public class LocalConflict
    {
        public string Type { get; set; }
        public string Status { get; set; }
        public string Faction1 { get; set; }
        public string Faction2 { get; set; }
        public int Won1 { get; set; }
        public int Won2 { get; set; }
        public string Stake1 { get; set; }
        public string Stake2 { get; set; }
    }

    /// <summary>What the journal says about the system you are in (from the last Location / FSDJump / CarrierJump).</summary>
    /// <summary>The last kill that paid a bounty voucher (journal Bounty event).</summary>
    public class BountyKill
    {
        public string Target { get; set; }
        public string Pilot { get; set; }
        public string VictimFaction { get; set; }
        public long Reward { get; set; }
        public bool Shared { get; set; }
        public DateTime Time { get; set; }
    }

    public class LocalSystemInfo
    {
        public string Name { get; set; }
        public long Address { get; set; }
        public double[] StarPos { get; set; }
        public DateTime Time { get; set; }
        public string Allegiance { get; set; }
        public string Economy { get; set; }
        public string SecondEconomy { get; set; }
        public string Government { get; set; }
        public string Security { get; set; }
        public long Population { get; set; }
        public string ControllingFaction { get; set; }
        public string ControllingState { get; set; }
        public List<LocalFaction> Factions { get; set; } = new List<LocalFaction>();
        public List<LocalConflict> Conflicts { get; set; } = new List<LocalConflict>();
        public string ControllingPower { get; set; }
        public List<string> Powers { get; set; } = new List<string>();
        public string PowerplayState { get; set; }
        public double? ControlProgress { get; set; }
        public long? Reinforcement { get; set; }
        public long? Undermining { get; set; }
        public List<(string Power, double Progress)> PowerConflict { get; set; } = new List<(string, double)>();
        public string ThargoidState { get; set; }

        public LocalFaction Controlling => Factions.FirstOrDefault(f => f.Controlling);
    }

    public class PowerSystem
    {
        public string Name { get; set; }
        public long Address { get; set; }
        public double[] Pos { get; set; }
        public string Power { get; set; }
        public string State { get; set; }
        public List<string> Powers { get; set; } = new List<string>();
        public DateTime Time { get; set; }
        public string Source { get; set; }
    }

    public class LegalEntry
    {
        public string Faction { get; set; }
        public long Fines { get; set; }
        public long Bounties { get; set; }
        public DateTime? OldestFine { get; set; }
        public DateTime Last { get; set; }
        public List<string> Crimes { get; set; } = new List<string>();
    }

    /// <summary>
    /// Local system facts, your reputation with its factions, Powerplay (system and your pledge), and your outstanding
    /// fines, bounties and uncashed vouchers, all from the journals.
    /// </summary>
    public class LocalSystem
    {
        private static LocalSystem instance;
        public static LocalSystem Instance => instance ?? (instance = new LocalSystem());
        public readonly object Sync = new object();
        public event Action Changed;

        public LocalSystemInfo Current { get; private set; }
        public string PledgedPower { get; private set; }
        public int? PowerRank { get; private set; }
        public long? Merits { get; private set; }
        public DateTime? PledgedSince { get; private set; }
        public BountyKill LastBounty { get; private set; }
        private readonly Dictionary<string, LegalEntry> legal = new Dictionary<string, LegalEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> bountyVouchers = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> bondVouchers = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PowerSystem> powerSeen = new Dictionary<string, PowerSystem>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, PowerSystem> thargoidSeen = new Dictionary<string, PowerSystem>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Thargoid war state of systems you jumped to (latest visit; State = journal CurrentState, Power unused).</summary>
        public List<PowerSystem> ThargoidSystemsSeen()
        {
            lock (Sync) return thargoidSeen.Values.ToList();
        }

        /// <summary>Powerplay state of every system you jumped to (latest visit), from the journals.</summary>
        public List<PowerSystem> PowerSystemsSeen()
        {
            lock (Sync) return powerSeen.Values.ToList();
        }

        private readonly Dictionary<string, double> repMemory = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        public static readonly string[] Events =
        {
            "CommitCrime", "PayFines", "PayBounties", "PayLegacyFines", "Bounty", "FactionKillBond", "RedeemVoucher", "Died", "Resurrect",
            "Powerplay", "PowerplayJoin", "PowerplayLeave", "PowerplayDefect", "PowerplayMerits", "PowerplayRank", "Location", "FSDJump", "CarrierJump", "Docked"
        };

        public void Start() => LiveJournal.Instance.JournalEvent += Apply;

        /// <summary>Fines older than 7 days turn into bounties in game.</summary>
        public List<LegalEntry> Legal()
        {
            lock (Sync)
            {
                var now = DateTime.UtcNow;
                return legal.Values.Where(l => l.Fines > 0 || l.Bounties > 0).Select(l =>
                {
                    var c = new LegalEntry { Faction = l.Faction, Fines = l.Fines, Bounties = l.Bounties, OldestFine = l.OldestFine, Last = l.Last, Crimes = l.Crimes.ToList() };
                    if (c.Fines > 0 && c.OldestFine.HasValue && (now - c.OldestFine.Value).TotalDays > 7)
                    {
                        c.Bounties += c.Fines;
                        c.Fines = 0;
                    }

                    return c;
                }).OrderByDescending(l => l.Bounties + l.Fines).ToList();
            }
        }

        public Dictionary<string, long> BountyVouchers()
        {
            lock (Sync) return bountyVouchers.Where(v => v.Value > 0).ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        }

        public Dictionary<string, long> BondVouchers()
        {
            lock (Sync) return bondVouchers.Where(v => v.Value > 0).ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Your last known reputation with a faction (from any system you met it in).</summary>
        public double? Reputation(string faction)
        {
            lock (Sync) return faction != null && repMemory.TryGetValue(faction, out var r) ? r : (double?)null;
        }

        private static string S(JToken t) => t == null || t.Type == JTokenType.Null ? null : (string)t;

        private static string Loc(JObject e, string key) => S(e[key + "_Localised"]) ?? Clean(S(e[key]));

        private static string Clean(string v)
        {
            if (string.IsNullOrEmpty(v)) return v;
            v = v.Trim('$', ';');
            foreach (var p in new[] { "economy_", "government_", "SYSTEM_SECURITY_", "GAlSecurity_", "Faction_HappinessBand" })
                if (v.StartsWith(p, StringComparison.OrdinalIgnoreCase)) v = v.Substring(p.Length);
            return v.Replace('_', ' ');
        }

        private static List<string> States(JToken t) => (t as JArray)?.Select(x => S(x["State"])).Where(x => !string.IsNullOrEmpty(x)).ToList() ?? new List<string>();

        private LegalEntry Entry(string faction)
        {
            faction = faction ?? "Unknown";
            if (!legal.TryGetValue(faction, out var l)) legal[faction] = l = new LegalEntry { Faction = faction };
            return l;
        }

        private void Apply(JObject e)
        {
            var name = S(e["event"]);
            if (!Events.Contains(name)) return;
            var time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            lock (Sync)
            {
                switch (name)
                {
                    case "Location":
                    case "FSDJump":
                    case "CarrierJump":
                        Current = Parse(e, time);
                        foreach (var f in Current.Factions.Where(f => f.MyReputation.HasValue)) repMemory[f.Name] = f.MyReputation.Value;
                        if (Current.Name != null && Current.StarPos != null && Current.StarPos.Length == 3)
                        {
                            powerSeen[Current.Name] = new PowerSystem { Name = Current.Name, Address = Current.Address, Pos = Current.StarPos, Power = Current.ControllingPower, State = Current.PowerplayState, Powers = Current.Powers, Time = time, Source = "journal" };
                            if (ThargoidWar.IsWarState(Current.ThargoidState))
                                thargoidSeen[Current.Name] = new PowerSystem { Name = Current.Name, Address = Current.Address, Pos = Current.StarPos, State = Current.ThargoidState, Time = time, Source = "journal" };
                            else thargoidSeen.Remove(Current.Name);
                        }

                        break;
                    case "Docked":
                        if (Current != null && string.Equals(S(e["StarSystem"]), Current.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            var fac = (S(e["StationFaction"]?["Name"]));
                            var st = S(e["StationFaction"]?["FactionState"]);
                            var f = Current.Factions.FirstOrDefault(x => x.Name == fac);
                            if (f != null && st != null) f.State = st;
                        }

                        break;
                    case "CommitCrime":
                    {
                        var l = Entry(S(e["Faction"]));
                        var fine = (long?)e["Fine"] ?? 0;
                        var bounty = (long?)e["Bounty"] ?? 0;
                        if (fine > 0)
                        {
                            l.Fines += fine;
                            l.OldestFine = l.OldestFine ?? time;
                        }

                        l.Bounties += bounty;
                        l.Last = time;
                        var crime = S(e["CrimeType_Localised"]);
                        if (crime == null && S(e["CrimeType"]) is string raw)
                        {
                            crime = System.Text.RegularExpressions.Regex.Replace(raw, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
                            crime = char.ToUpperInvariant(crime[0]) + crime.Substring(1);
                        }
                        if (crime != null && !l.Crimes.Contains(crime)) l.Crimes.Add(crime);
                        break;
                    }
                    case "PayFines":
                    case "PayLegacyFines":
                        if ((bool?)e["AllFines"] == true || name == "PayLegacyFines" || e["Faction"] == null)
                            foreach (var l in legal.Values)
                            {
                                l.Fines = 0;
                                l.OldestFine = null;
                            }
                        else if (legal.TryGetValue(S(e["Faction"]), out var one))
                        {
                            one.Fines = Math.Max(0, one.Fines - ((long?)e["Amount"] ?? one.Fines));
                            if (one.Fines == 0) one.OldestFine = null;
                        }

                        Tidy();
                        break;
                    case "PayBounties":
                        if ((bool?)e["AllFines"] == true || e["Faction"] == null)
                            foreach (var l in legal.Values) l.Bounties = 0;
                        else if (legal.TryGetValue(Clean(S(e["Faction_Localised"]) ?? S(e["Faction"])), out var one) || legal.TryGetValue(S(e["Faction"]), out one))
                        {
                            one.Bounties = 0;
                            // a fine past 7 days was a bounty in game
                            if (one.OldestFine.HasValue && (time - one.OldestFine.Value).TotalDays > 7)
                            {
                                one.Fines = 0;
                                one.OldestFine = null;
                            }
                        }

                        Tidy();
                        break;
                    case "Died":
                        // bounties are cleared and uncashed vouchers lost when you are destroyed
                        foreach (var l in legal.Values) l.Bounties = 0;
                        bountyVouchers.Clear();
                        bondVouchers.Clear();
                        Tidy();
                        break;
                    case "Bounty":
                        foreach (var r in (e["Rewards"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                        {
                            var f = S(r["Faction"]) ?? "";
                            bountyVouchers[f] = (bountyVouchers.TryGetValue(f, out var v) ? v : 0) + ((long?)r["Reward"] ?? 0);
                        }

                        if (e["Rewards"] == null && e["Faction"] != null)
                        {
                            var f = S(e["Faction"]);
                            bountyVouchers[f] = (bountyVouchers.TryGetValue(f, out var v) ? v : 0) + ((long?)e["Reward"] ?? 0);
                        }

                        LastBounty = new BountyKill
                        {
                            Target = S(e["Target_Localised"]) ?? S(e["Target"]),
                            Pilot = S(e["PilotName_Localised"]),
                            VictimFaction = S(e["VictimFaction_Localised"]) ?? S(e["VictimFaction"]),
                            Reward = (long?)e["TotalReward"] ?? (long?)e["Reward"] ?? (e["Rewards"] as JArray)?.Sum(r => (long?)r["Reward"] ?? 0) ?? 0,
                            Shared = (bool?)e["SharedWithOthers"] == true || (int?)e["SharedWithOthers"] > 0,
                            Time = time
                        };

                        break;
                    case "FactionKillBond":
                    {
                        var f = S(e["AwardingFaction_Localised"]) ?? S(e["AwardingFaction"]) ?? "";
                        bondVouchers[f] = (bondVouchers.TryGetValue(f, out var v) ? v : 0) + ((long?)e["Reward"] ?? 0);
                        break;
                    }
                    case "RedeemVoucher":
                    {
                        var type = S(e["Type"]) ?? "";
                        var target = type.Equals("bounty", StringComparison.OrdinalIgnoreCase) ? bountyVouchers : type.Equals("CombatBond", StringComparison.OrdinalIgnoreCase) ? bondVouchers : null;
                        if (target == null) break;
                        if (e["Factions"] is JArray fs)
                            foreach (var f in fs.OfType<JObject>()) target.Remove(S(f["Faction"]) ?? "");
                        else if (e["Faction"] != null) target.Remove(S(e["Faction"]));
                        else target.Clear();
                        break;
                    }
                    case "Powerplay":
                        PledgedPower = S(e["Power"]);
                        PowerRank = (int?)e["Rank"];
                        Merits = (long?)e["Merits"];
                        var secs = (long?)e["TimePledged"];
                        PledgedSince = secs.HasValue ? time.AddSeconds(-secs.Value) : PledgedSince;
                        break;
                    case "PowerplayJoin":
                        PledgedPower = S(e["Power"]);
                        PowerRank = 1;
                        Merits = 0;
                        PledgedSince = time;
                        break;
                    case "PowerplayDefect":
                        PledgedPower = S(e["ToPower"]);
                        PowerRank = 1;
                        Merits = 0;
                        PledgedSince = time;
                        break;
                    case "PowerplayLeave":
                        PledgedPower = null;
                        PowerRank = null;
                        Merits = null;
                        PledgedSince = null;
                        break;
                    case "PowerplayMerits":
                        PledgedPower = S(e["Power"]) ?? PledgedPower;
                        Merits = (long?)e["TotalMerits"] ?? (Merits ?? 0) + ((long?)e["MeritsGained"] ?? 0);
                        break;
                    case "PowerplayRank":
                        PledgedPower = S(e["Power"]) ?? PledgedPower;
                        PowerRank = (int?)e["Rank"] ?? PowerRank;
                        break;
                    default:
                        return;
                }
            }

            if (LiveJournal.Instance.Loaded) Changed?.Invoke();
        }

        private void Tidy()
        {
            foreach (var k in legal.Where(l => l.Value.Fines <= 0 && l.Value.Bounties <= 0).Select(l => l.Key).ToList()) legal.Remove(k);
        }

        public static LocalSystemInfo Parse(JObject e, DateTime time)
        {
            var i = new LocalSystemInfo
            {
                Name = S(e["StarSystem"]),
                Address = (long?)e["SystemAddress"] ?? 0,
                StarPos = (e["StarPos"] as JArray)?.Select(x => (double)x).ToArray(),
                Time = time,
                Allegiance = S(e["SystemAllegiance"]),
                Economy = Loc(e, "SystemEconomy"),
                SecondEconomy = Loc(e, "SystemSecondEconomy"),
                Government = Loc(e, "SystemGovernment"),
                Security = Loc(e, "SystemSecurity"),
                Population = (long?)e["Population"] ?? 0,
                ControllingFaction = S(e["SystemFaction"]?["Name"]) ?? S(e["SystemFaction"]),
                ControllingState = S(e["SystemFaction"]?["FactionState"]),
                ControllingPower = S(e["ControllingPower"]),
                Powers = (e["Powers"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>(),
                PowerplayState = S(e["PowerplayState"]),
                ControlProgress = (double?)e["PowerplayStateControlProgress"],
                Reinforcement = (long?)e["PowerplayStateReinforcement"],
                Undermining = (long?)e["PowerplayStateUndermining"],
                ThargoidState = S(e["ThargoidWar"]?["CurrentState"])
            };
            if (string.IsNullOrEmpty(i.Allegiance)) i.Allegiance = null;
            foreach (var p in (e["PowerplayConflictProgress"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                i.PowerConflict.Add((S(p["Power"]), (double?)p["ConflictProgress"] ?? 0));
            foreach (var f in (e["Factions"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var fac = new LocalFaction
                {
                    Name = S(f["Name"]),
                    Government = S(f["Government"]),
                    Allegiance = S(f["Allegiance"]),
                    Influence = (double?)f["Influence"] ?? 0,
                    State = S(f["FactionState"]),
                    Happiness = S(f["Happiness_Localised"]) ?? Clean(S(f["Happiness"])),
                    MyReputation = (double?)f["MyReputation"],
                    Active = States(f["ActiveStates"]),
                    Pending = States(f["PendingStates"]),
                    Recovering = States(f["RecoveringStates"])
                };
                if (string.IsNullOrEmpty(fac.Happiness)) fac.Happiness = null;
                fac.Controlling = fac.Name == i.ControllingFaction;
                i.Factions.Add(fac);
            }

            i.Factions = i.Factions.OrderByDescending(f => f.Controlling).ThenByDescending(f => f.Influence).ToList();
            if (i.ControllingState == null) i.ControllingState = i.Controlling?.State;
            foreach (var c in (e["Conflicts"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                i.Conflicts.Add(new LocalConflict
                {
                    Type = S(c["WarType"]), Status = S(c["Status"]),
                    Faction1 = S(c["Faction1"]?["Name"]), Faction2 = S(c["Faction2"]?["Name"]),
                    Won1 = (int?)c["Faction1"]?["WonDays"] ?? 0, Won2 = (int?)c["Faction2"]?["WonDays"] ?? 0,
                    Stake1 = S(c["Faction1"]?["Stake"]), Stake2 = S(c["Faction2"]?["Stake"])
                });
            return i;
        }
    }
}
