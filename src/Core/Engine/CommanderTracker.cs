using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class DayStats
    {
        public DateTime Day;
        public int Jumps;
        public double Distance;
        public int Scans;
        public int Mapped;
        public int ExoSamples;
        public long ExoSold;
        public long ExplorationSold;
        public long MarketSold;
        public long Bounties;
        public long Missions;
        public int MiningTons;
        public long Earned => ExoSold + ExplorationSold + MarketSold + Bounties + Missions;
    }

    public class RankInfo
    {
        public string Name;
        public int Rank;
        public int Progress;
        public string Title => RankTitles.TryGetValue(Name, out var t) && Rank >= 0 && Rank < t.Length ? t[Rank] : "Rank " + Rank;

        private static readonly Dictionary<string, string[]> RankTitles = new Dictionary<string, string[]>
        {
            ["Combat"] = new[] { "Harmless", "Mostly Harmless", "Novice", "Competent", "Expert", "Master", "Dangerous", "Deadly", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["Trade"] = new[] { "Penniless", "Mostly Penniless", "Peddler", "Dealer", "Merchant", "Broker", "Entrepreneur", "Tycoon", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["Explore"] = new[] { "Aimless", "Mostly Aimless", "Scout", "Surveyor", "Trailblazer", "Pathfinder", "Ranger", "Pioneer", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["Soldier"] = new[] { "Defenceless", "Mostly Defenceless", "Rookie", "Soldier", "Gunslinger", "Warrior", "Gladiator", "Deadeye", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["Exobiologist"] = new[] { "Directionless", "Mostly Directionless", "Compiler", "Collector", "Cataloguer", "Taxonomist", "Ecologist", "Geneticist", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["Empire"] = new[] { "None", "Outsider", "Serf", "Master", "Squire", "Knight", "Lord", "Baron", "Viscount", "Count", "Earl", "Marquis", "Duke", "Prince", "King" },
            ["Federation"] = new[] { "None", "Recruit", "Cadet", "Midshipman", "Petty Officer", "Chief Petty Officer", "Warrant Officer", "Ensign", "Lieutenant", "Lt. Commander", "Post Commander", "Post Captain", "Rear Admiral", "Vice Admiral", "Admiral" },
            ["CQC"] = new[] { "Helpless", "Mostly Helpless", "Amateur", "Semi Professional", "Professional", "Champion", "Hero", "Legend", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" }
        };
    }

    /// <summary>Commander, ship, ranks and per-day activity from the journal (live and the history backfill).</summary>
    public class CommanderTracker
    {
        private static CommanderTracker instance;
        public static CommanderTracker Instance => instance ?? (instance = new CommanderTracker());

        public readonly object Sync = new object();
        public string Name { get; private set; }
        private long? journalCredits;

        /// <summary>Your balance: the game's Status.json "Balance" when it has one (always current), otherwise the
        /// LoadGame balance kept up to date with every buy, sell, reward and fee in the journal since.</summary>
        public long? Credits => LiveJournal.Instance.Status?.Balance ?? journalCredits;

        /// <summary>Credit change of one journal event (0 when it doesn't touch your balance).</summary>
        public static long CreditDelta(JObject e)
        {
            long L(string k) => (long?)e[k] ?? 0;
            switch ((string)e["event"])
            {
                case "MarketBuy": return -L("TotalCost");
                case "MarketSell": return L("TotalSale");
                case "SellExplorationData": return L("TotalEarnings") != 0 ? L("TotalEarnings") : L("BaseValue") + L("Bonus");
                case "MultiSellExplorationData": return L("TotalEarnings");
                case "SellOrganicData": return (e["BioData"] as JArray)?.Sum(b => ((long?)b["Value"] ?? 0) + ((long?)b["Bonus"] ?? 0)) ?? 0;
                case "RedeemVoucher": return L("Amount");
                case "MissionCompleted": return L("Reward") - L("Donated");
                case "CommunityGoalReward": return L("Reward");
                case "SearchAndRescue": return L("Reward");
                case "PowerplaySalary": return L("Amount");
                case "PayFines": case "PayBounties": case "PayLegacyFines": return -L("Amount");
                case "BuyExplorationData": case "BuyTradeData": case "BuyAmmo": case "RefuelAll": case "RefuelPartial": case "Repair": case "RepairAll": case "RestockVehicle":
                case "Resurrect": case "CrewHire": case "PowerplayFastTrack": case "UpgradeSuit": case "UpgradeWeapon": case "FetchRemoteModule": case "BuyDrones":
                    return -(L("Cost") + L("TotalCost") + L("TransferCost"));
                case "SellDrones": return L("TotalSale");
                case "NpcCrewPaidWage": return -L("Amount");
                case "ModuleBuy": return L("SellPrice") - L("BuyPrice");
                case "ModuleSell": case "ModuleSellRemote": return L("SellPrice");
                case "ModuleStore": case "ModuleRetrieve": return -L("Cost");
                case "ShipyardBuy": return L("SellPrice") - L("ShipPrice");
                case "ShipyardSell": case "SellShipOnRebuy": return L("ShipPrice");
                case "ShipyardTransfer": return -L("TransferPrice");
                case "CarrierBuy": return -L("Price");
                case "CarrierBankTransfer": return L("Withdraw") - L("Deposit");
                case "BuyMicroResources": return -(L("TotalCost") != 0 ? L("TotalCost") : L("Price"));
                case "SellMicroResources": return L("Price");
                case "BuySuit": case "BuyWeapon": return -L("Price");
                case "SellSuit": case "SellWeapon": return L("Price");
                default: return 0;
            }
        }

        public static readonly string[] CreditEvents =
        {
            "MarketBuy", "MarketSell", "SellExplorationData", "MultiSellExplorationData", "SellOrganicData", "RedeemVoucher", "MissionCompleted", "CommunityGoalReward",
            "SearchAndRescue", "PowerplaySalary", "PayFines", "PayBounties", "PayLegacyFines", "BuyExplorationData", "BuyTradeData", "BuyAmmo", "RefuelAll", "RefuelPartial",
            "Repair", "RepairAll", "RestockVehicle", "Resurrect", "CrewHire", "PowerplayFastTrack", "UpgradeSuit", "UpgradeWeapon", "FetchRemoteModule", "BuyDrones",
            "SellDrones", "NpcCrewPaidWage", "ModuleBuy", "ModuleSell", "ModuleSellRemote", "ModuleStore", "ModuleRetrieve", "ShipyardBuy", "ShipyardSell",
            "SellShipOnRebuy", "ShipyardTransfer", "CarrierBuy", "CarrierBankTransfer", "BuyMicroResources", "SellMicroResources", "BuySuit", "BuyWeapon", "SellSuit", "SellWeapon"
        };
        public string Ship { get; private set; }
        public string ShipName { get; private set; }
        public string ShipIdent { get; private set; }
        public double JumpRange { get; private set; }
        public long ShipValue { get; private set; }
        public string System { get; private set; }
        public string Station { get; private set; }
        public string GameMode { get; private set; }
        public DateTime LastSeen { get; private set; }
        public Dictionary<string, RankInfo> Ranks { get; } = new Dictionary<string, RankInfo>();
        public Dictionary<string, double> Reputation { get; } = new Dictionary<string, double>();
        private readonly Dictionary<DateTime, DayStats> days = new Dictionary<DateTime, DayStats>();
        public event Action Changed;

        public double FuelCapacity { get; private set; }
        private string liveSignature;

        public void Start()
        {
            LiveJournal.Instance.JournalEvent += Apply;

            // Status.json changes every second in flight: only tell the pages when something they show changed
            LiveJournal.Instance.StatusChanged += () =>
            {
                var s = LiveJournal.Instance.Status;
                if (s == null) return;
                var sig = $"{s.Balance}|{Math.Round((s.FuelMain ?? 0) * 2) / 2}|{s.Cargo}|{s.LegalState}|{s.Destination}";
                if (sig == liveSignature) return;
                liveSignature = sig;
                Changed?.Invoke();
            };
        }

        public List<DayStats> LastDays(int count)
        {
            lock (Sync)
            {
                var today = DateTime.Now.Date;
                return Enumerable.Range(0, count).Select(i => today.AddDays(i - count + 1))
                                 .Select(d => days.TryGetValue(d, out var s) ? s : new DayStats { Day = d }).ToList();
            }
        }

        public DayStats Today => LastDays(1)[0];

        private DayStats DayOf(JObject e)
        {
            var t = ((DateTime?)e["timestamp"] ?? DateTime.UtcNow).ToLocalTime().Date;
            if (!days.TryGetValue(t, out var s)) days[t] = s = new DayStats { Day = t };
            return s;
        }

        private static string Pretty(string ship)
        {
            if (string.IsNullOrEmpty(ship)) return ship;
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["krait_mkii"] = "Krait Mk II", ["anaconda"] = "Anaconda", ["asp"] = "Asp Explorer", ["diamondbackxl"] = "Diamondback Explorer", ["federation_corvette"] = "Federal Corvette",
                ["cutter"] = "Imperial Cutter", ["python"] = "Python", ["python_nx"] = "Python Mk II", ["mandalay"] = "Mandalay", ["type9"] = "Type-9 Heavy", ["type8"] = "Type-8 Transporter",
                ["sidewinder"] = "Sidewinder", ["cobramkiii"] = "Cobra Mk III", ["cobramkv"] = "Cobra Mk V", ["ferdelance"] = "Fer-de-Lance", ["krait_light"] = "Krait Phantom",
                ["dolphin"] = "Dolphin", ["orca"] = "Orca", ["belugaliner"] = "Beluga Liner", ["vulture"] = "Vulture", ["empire_courier"] = "Imperial Courier", ["corsair"] = "Corsair",
                ["typex"] = "Alliance Chieftain", ["typex_3"] = "Alliance Challenger", ["typex_2"] = "Alliance Crusader", ["type10"] = "Type-10 Defender", ["mamba"] = "Mamba", ["panthermkii"] = "Panther Clipper Mk II"
            };
            return known.TryGetValue(ship, out var nice) ? nice : char.ToUpper(ship[0]) + ship.Substring(1).Replace('_', ' ');
        }

        private void Apply(JObject e)
        {
            var name = (string)e["event"];
            lock (Sync)
            {
                LastSeen = (DateTime?)e["timestamp"] ?? LastSeen;
                if (journalCredits.HasValue && name != "LoadGame")
                {
                    var delta = CreditDelta(e);
                    if (delta != 0) journalCredits += delta;
                }

                switch (name)
                {
                    case "LoadGame":
                        Name = (string)e["Commander"] ?? Name;
                        journalCredits = (long?)e["Credits"] ?? journalCredits;
                        FuelCapacity = (double?)e["FuelCapacity"] ?? FuelCapacity;
                        Ship = (string)e["Ship_Localised"] ?? Pretty((string)e["Ship"]) ?? Ship;
                        ShipName = (string)e["ShipName"] ?? ShipName;
                        ShipIdent = (string)e["ShipIdent"] ?? ShipIdent;
                        GameMode = (string)e["GameMode"] ?? GameMode;
                        break;
                    case "Commander":
                        Name = (string)e["Name"] ?? Name;
                        break;
                    case "Loadout":
                        Ship = Pretty((string)e["Ship"]) ?? Ship;
                        ShipName = (string)e["ShipName"] ?? ShipName;
                        ShipIdent = (string)e["ShipIdent"] ?? ShipIdent;
                        JumpRange = (double?)e["MaxJumpRange"] ?? JumpRange;
                        FuelCapacity = (double?)(e["FuelCapacity"] as JObject)?["Main"] ?? FuelCapacity;
                        ShipValue = ((long?)e["HullValue"] ?? 0) + ((long?)e["ModulesValue"] ?? 0);
                        break;
                    case "Location":
                    case "FSDJump":
                    case "CarrierJump":
                        System = (string)e["StarSystem"] ?? System;
                        Station = (bool?)e["Docked"] == true ? (string)e["StationName"] : null;
                        if (name == "FSDJump")
                        {
                            var d = DayOf(e);
                            d.Jumps++;
                            d.Distance += (double?)e["JumpDist"] ?? 0;
                        }

                        break;
                    case "Docked":
                        Station = (string)e["StationName"];
                        System = (string)e["StarSystem"] ?? System;
                        break;
                    case "Undocked":
                        Station = null;
                        break;
                    case "Scan":
                        if ((string)e["ScanType"] != "NavBeaconDetail") DayOf(e).Scans++;
                        break;
                    case "SAAScanComplete":
                        DayOf(e).Mapped++;
                        break;
                    case "ScanOrganic":
                        if ((string)e["ScanType"] == "Analyse") DayOf(e).ExoSamples++;
                        break;
                    case "SellOrganicData":
                        DayOf(e).ExoSold += (e["BioData"] as JArray)?.Sum(b => ((long?)b["Value"] ?? 0) + ((long?)b["Bonus"] ?? 0)) ?? 0;
                        break;
                    case "SellExplorationData":
                    case "MultiSellExplorationData":
                        DayOf(e).ExplorationSold += (long?)e["TotalEarnings"] ?? 0;
                        break;
                    case "MarketSell":
                        DayOf(e).MarketSold += (long?)e["TotalSale"] ?? 0;
                        break;
                    case "RedeemVoucher":
                        DayOf(e).Bounties += (long?)e["Amount"] ?? 0;
                        break;
                    case "MissionCompleted":
                        DayOf(e).Missions += (long?)e["Reward"] ?? 0;
                        break;
                    case "MiningRefined":
                        DayOf(e).MiningTons++;
                        break;
                    case "Rank":
                    case "Progress":
                        foreach (var p in e.Properties())
                        {
                            if (p.Name == "timestamp" || p.Name == "event" || p.Value.Type != JTokenType.Integer) continue;
                            if (!Ranks.TryGetValue(p.Name, out var r)) Ranks[p.Name] = r = new RankInfo { Name = p.Name };
                            if (name == "Rank") r.Rank = (int)p.Value;
                            else r.Progress = (int)p.Value;
                        }

                        break;
                    case "Promotion":
                        foreach (var p in e.Properties())
                        {
                            if (p.Value.Type != JTokenType.Integer) continue;
                            if (!Ranks.TryGetValue(p.Name, out var r)) Ranks[p.Name] = r = new RankInfo { Name = p.Name };
                            r.Rank = (int)p.Value;
                            r.Progress = 0;
                        }

                        break;
                    case "Reputation":
                        foreach (var f in new[] { "Empire", "Federation", "Alliance", "Independent" })
                            if (e[f] != null) Reputation[f] = (double)e[f];
                        break;
                    default:
                        return;
                }
            }

            Changed?.Invoke();
        }
    }
}
