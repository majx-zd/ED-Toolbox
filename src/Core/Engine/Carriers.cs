using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class CarrierItem
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public int Count { get; set; }
    }

    public class CarrierOrder
    {
        public string Commodity { get; set; }
        public bool Buy { get; set; }
        public int Amount { get; set; }
        public long Price { get; set; }
        public bool BlackMarket { get; set; }
    }

    public class CarrierService
    {
        public string Role { get; set; }
        public bool Activated { get; set; }
        public bool Enabled { get; set; }
        public string CrewName { get; set; }
    }

    public class CarrierInfo
    {
        public long Id { get; set; }
        public bool Squadron { get; set; }
        public string TypeName => Squadron ? "Squadron carrier" : "Fleet carrier";
        public string Callsign { get; set; }
        public string Name { get; set; }
        public string System { get; set; }
        public long SystemAddress { get; set; }
        public double[] Pos { get; set; }
        public int? BodyId { get; set; }
        public string Body { get; set; }
        public DateTime? LocationTime { get; set; }

        public int? FuelLevel { get; set; }
        public DateTime? FuelTime { get; set; }
        public bool FuelEstimated { get; set; }
        public double JumpRangeCurr { get; set; }
        public double JumpRangeMax { get; set; }

        public int TotalCapacity { get; set; }
        public int CrewSpace { get; set; }
        public int CargoSpace { get; set; }
        public int ReservedSpace { get; set; }
        public int ShipPacks { get; set; }
        public int ModulePacks { get; set; }
        public int FreeSpace { get; set; }
        public DateTime? StatsTime { get; set; }

        public long? Balance { get; set; }
        public long? ReserveBalance { get; set; }
        public long? AvailableBalance { get; set; }
        public double? ReservePercent { get; set; }
        public string DockingAccess { get; set; }
        public bool AllowNotorious { get; set; }
        public bool PendingDecommission { get; set; }
        public List<CarrierService> Services { get; set; } = new List<CarrierService>();

        public string JumpTarget { get; set; }
        public string JumpTargetBody { get; set; }
        public DateTime? JumpDeparture { get; set; }

        public Dictionary<string, CarrierItem> Cargo { get; } = new Dictionary<string, CarrierItem>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Odyssey goods, components, assets and data held by the carrier's bartender.</summary>
        public Dictionary<string, CarrierItem> Locker { get; } = new Dictionary<string, CarrierItem>(StringComparer.OrdinalIgnoreCase);
        public DateTime? LockerTime { get; set; }
        public Dictionary<string, CarrierOrder> Orders { get; } = new Dictionary<string, CarrierOrder>(StringComparer.OrdinalIgnoreCase);
        public List<(DateTime Time, string System)> Jumps { get; } = new List<(DateTime, string)>();

        public bool HasStats => StatsTime.HasValue;
        public int CarrierMass => Squadron ? 15000 : 25000;
        public int DefaultCapacity => Squadron ? 60000 : 25000;
        public int Capacity => TotalCapacity > 0 ? TotalCapacity : DefaultCapacity;
        public int UsedSpace => HasStats ? CrewSpace + CargoSpace + ReservedSpace + ShipPacks + ModulePacks : TrackedCargo;
        public int TrackedCargo => Cargo.Values.Sum(c => Math.Max(0, c.Count));
        public int TritiumStored => Cargo.TryGetValue("tritium", out var t) ? Math.Max(0, t.Count) : 0;
        public double Range => JumpRangeMax > 0 ? JumpRangeMax : 500;
        public string Display => string.IsNullOrEmpty(Name) ? Callsign ?? Id.ToString() : Name + (string.IsNullOrEmpty(Callsign) ? "" : " (" + Callsign + ")");

        /// <summary>Tritium for one jump (community formula: 5 t + distance × (used space + tank + carrier mass) / 200 000, rounded).</summary>
        public static int FuelForJump(double distanceLy, int usedSpace, int fuelInTank, int carrierMass) =>
            (int)Math.Max(5, Math.Round(5 + distanceLy * (usedSpace + fuelInTank + carrierMass) / 200000.0, MidpointRounding.AwayFromZero));

        public int FuelForJump(double distanceLy) => FuelForJump(distanceLy, UsedSpace, FuelLevel ?? 0, CarrierMass);
    }

    public class CarrierHop
    {
        public int Index { get; set; }
        public string System { get; set; }
        public double[] Pos { get; set; }
        public double Distance { get; set; }
        public int Fuel { get; set; }
        public int TankAfter { get; set; }
        public int StorageAfter { get; set; }
        public int Refuel { get; set; }   // moved from storage into the tank before this jump
        public bool Short { get; set; }   // not enough tritium in tank + storage
    }

    public class CarrierRoute
    {
        public string From { get; set; }
        public string To { get; set; }
        public double Straight { get; set; }
        public List<CarrierHop> Hops { get; } = new List<CarrierHop>();
        public int TotalFuel => Hops.Sum(h => h.Fuel);
        public double TotalDistance => Hops.Sum(h => h.Distance);
        public bool Complete { get; set; }
        public string Note { get; set; }
    }

    /// <summary>
    /// Your fleet carrier and your squadron's carrier from the journal: CarrierStats (fuel, capacity, finance, services),
    /// location and jumps, trade orders, and a cargo ledger built from transfers and market trades at the carrier.
    /// </summary>
    public class CarrierData
    {
        private static CarrierData instance;
        public static CarrierData Instance => instance ?? (instance = new CarrierData());

        public readonly object Sync = new object();
        public bool Ready { get; private set; }
        public event Action Changed;

        private readonly Dictionary<long, CarrierInfo> carriers = new Dictionary<long, CarrierInfo>();
        private long ownId, squadronId, dockedMarket;
        private DateTime lastTs = DateTime.MinValue;
        private readonly HashSet<string> lastKeys = new HashSet<string>();
        private readonly List<JObject> pending = new List<JObject>();

        public CarrierInfo Own { get { lock (Sync) return ownId != 0 && carriers.TryGetValue(ownId, out var c) ? c : null; } }
        public CarrierInfo Squadron { get { lock (Sync) return squadronId != 0 && carriers.TryGetValue(squadronId, out var c) ? c : null; } }
        public bool DockedAt(CarrierInfo c) { lock (Sync) return c != null && dockedMarket == c.Id; }

        public static readonly string[] Events =
        {
            "CarrierStats", "CarrierLocation", "CarrierJump", "CarrierJumpRequest", "CarrierJumpCancelled", "CarrierFinance", "CarrierBankTransfer",
            "CarrierDepositFuel", "CarrierCrewServices", "CarrierTradeOrder", "CarrierNameChange", "CarrierDockingPermission", "CarrierBuy",
            "CarrierDecommission", "CarrierCancelDecommission", "CargoTransfer", "MarketBuy", "MarketSell", "Docked", "Undocked", "Location",
            "SellMicroResources", "BuyMicroResources", "FCMaterials"
        };

        private static bool Wanted(string line)
        {
            foreach (var e in Events)
                if (line.IndexOf("\"event\":\"" + e + "\"", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private Timer fcPoll;

        public void Start(Func<string> folder)
        {
            journalFolder = folder;
            LiveJournal.Instance.JournalEvent += e =>
            {
                var name = (string)e["event"];
                if (Array.IndexOf(Events, name) < 0) return;
                lock (Sync)
                {
                    if (!Ready)
                    {
                        pending.Add(e);
                        return;
                    }
                }

                if (ApplyOrdered(e)) Changed?.Invoke();
            };

            Scan();
        }

        /// <summary>Forgets everything and reads all journals again (Refresh data).</summary>
        public void Rescan()
        {
            lock (Sync)
            {
                if (!Ready) return;
                Ready = false;
                carriers.Clear();
                ownId = squadronId = dockedMarket = 0;
                lastTs = DateTime.MinValue;
                lastKeys.Clear();
                fcFileTime = default;
            }

            Scan();
        }

        private void Scan()
        {
            var folder = journalFolder;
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
                                        if (!Wanted(line)) continue;
                                        try { ApplyOrdered(JObject.Parse(line)); }
                                        catch { /* malformed */ }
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

                List<JObject> late;
                lock (Sync)
                {
                    Ready = true;
                    late = pending.ToList();
                    pending.Clear();
                }

                foreach (var e in late) ApplyOrdered(e);
                ReadFcMaterials();
                Changed?.Invoke();
                if (fcPoll == null) fcPoll = new Timer(__ =>
                {
                    var before = fcFileTime;
                    ReadFcMaterials();
                    if (fcFileTime != before) Changed?.Invoke();
                }, null, 5000, 5000);
            });
        }

        /// <summary>Applies an event once, in time order (the startup scan and the live feed overlap).</summary>
        private bool ApplyOrdered(JObject e)
        {
            var ts = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            if (ts.Kind == DateTimeKind.Local) ts = ts.ToUniversalTime();
            var key = e.ToString(Newtonsoft.Json.Formatting.None);
            lock (Sync)
            {
                if (ts < lastTs) return false;
                if (ts == lastTs && !lastKeys.Add(key)) return false;
                if (ts > lastTs)
                {
                    lastTs = ts;
                    lastKeys.Clear();
                    lastKeys.Add(key);
                }

                try
                {
                    Apply(e, ts);
                }
                catch
                {
                    // one bad event must not stop the rest
                }
            }

            return true;
        }

        private static string Str(JToken t) => t == null || t.Type == JTokenType.Null ? null : (string)t;
        private static long? Long(JToken t) => t == null || t.Type == JTokenType.Null ? (long?)null : (long)t;
        private static double? Dbl(JToken t) => t == null || t.Type == JTokenType.Null ? (double?)null : (double)t;
        private static bool Bool(JToken t) => t != null && t.Type == JTokenType.Boolean && (bool)t;

        private CarrierInfo Get(long id, bool? squadron)
        {
            if (!carriers.TryGetValue(id, out var c)) carriers[id] = c = new CarrierInfo { Id = id };
            if (squadron.HasValue) c.Squadron = squadron.Value;
            if (c.Squadron) squadronId = id;
            else if (squadron == false) ownId = id;
            return c;
        }

        private static bool? IsSquadron(JObject e)
        {
            var t = Str(e["CarrierType"]);
            if (t == null) return null;
            return string.Equals(t, "SquadronCarrier", StringComparison.OrdinalIgnoreCase);
        }

        private CarrierInfo ById(JObject e)
        {
            var id = Long(e["CarrierID"]);
            if (id == null) return ownId != 0 ? carriers[ownId] : null;
            var sq = IsSquadron(e);
            if (sq == null && carriers.TryGetValue(id.Value, out var known)) return known;
            return Get(id.Value, sq ?? false);
        }

        private static void AddCargo(CarrierInfo c, JObject item, string typeField, int delta)
        {
            var key = LiveJournal.CommodityKey(Str(item[typeField]));
            if (string.IsNullOrEmpty(key)) return;
            if (!c.Cargo.TryGetValue(key, out var ci)) c.Cargo[key] = ci = new CarrierItem { Key = key, Name = Str(item[typeField + "_Localised"]) ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key) };
            else if (Str(item[typeField + "_Localised"]) is string loc) ci.Name = loc;
            lock (LiveJournal.CommodityNames) LiveJournal.CommodityNames[key] = ci.Name;
            ci.Count += delta;
            if (ci.Count <= 0) c.Cargo.Remove(key);
        }

        private void Apply(JObject e, DateTime ts)
        {
            switch ((string)e["event"])
            {
                case "CarrierBuy":
                    {
                        var c = Get(Long(e["CarrierID"]) ?? 0, false);
                        c.Callsign = Str(e["Callsign"]) ?? c.Callsign;
                        c.System = Str(e["Location"]) ?? c.System;
                        c.SystemAddress = Long(e["SystemAddress"]) ?? c.SystemAddress;
                        break;
                    }

                case "CarrierStats":
                    {
                        var c = Get(Long(e["CarrierID"]) ?? 0, IsSquadron(e) ?? false);
                        c.Callsign = Str(e["Callsign"]) ?? c.Callsign;
                        c.Name = Str(e["Name"]) ?? c.Name;
                        c.DockingAccess = Str(e["DockingAccess"]) ?? c.DockingAccess;
                        c.AllowNotorious = Bool(e["AllowNotorious"]);
                        c.PendingDecommission = Bool(e["PendingDecommission"]);
                        if (e["FuelLevel"] != null)
                        {
                            c.FuelLevel = (int)(Long(e["FuelLevel"]) ?? 0);
                            c.FuelTime = ts;
                            c.FuelEstimated = false;
                        }

                        c.JumpRangeCurr = Dbl(e["JumpRangeCurr"]) ?? c.JumpRangeCurr;
                        c.JumpRangeMax = Dbl(e["JumpRangeMax"]) ?? c.JumpRangeMax;
                        if (e["SpaceUsage"] is JObject su)
                        {
                            c.TotalCapacity = (int)(Long(su["TotalCapacity"]) ?? c.TotalCapacity);
                            c.CrewSpace = (int)(Long(su["Crew"]) ?? 0);
                            c.CargoSpace = (int)(Long(su["Cargo"]) ?? 0);
                            c.ReservedSpace = (int)(Long(su["CargoSpaceReserved"]) ?? 0);
                            c.ShipPacks = (int)(Long(su["ShipPacks"]) ?? 0);
                            c.ModulePacks = (int)(Long(su["ModulePacks"]) ?? 0);
                            c.FreeSpace = (int)(Long(su["FreeSpace"]) ?? 0);
                            if (c.CargoSpace == 0) c.Cargo.Clear();   // an empty hold resets the ledger
                            else
                            {
                                // other players buy from your sell orders without a journal entry for you:
                                // take the surplus off the commodities you're selling first
                                var excess = c.TrackedCargo - c.CargoSpace;
                                foreach (var o in c.Orders.Where(x => !x.Value.Buy).ToList())
                                {
                                    if (excess <= 0) break;
                                    if (!c.Cargo.TryGetValue(o.Key, out var item)) continue;
                                    var take = Math.Min(excess, item.Count);
                                    item.Count -= take;
                                    excess -= take;
                                    if (item.Count <= 0) c.Cargo.Remove(o.Key);
                                }
                            }
                        }

                        if (e["Finance"] is JObject fi)
                        {
                            c.Balance = Long(fi["CarrierBalance"]) ?? c.Balance;
                            c.ReserveBalance = Long(fi["ReserveBalance"]) ?? c.ReserveBalance;
                            c.AvailableBalance = Long(fi["AvailableBalance"]) ?? c.AvailableBalance;
                            c.ReservePercent = Dbl(fi["ReservePercent"]) ?? c.ReservePercent;
                        }

                        if (e["Crew"] is JArray crew)
                            c.Services = crew.OfType<JObject>().Select(x => new CarrierService { Role = Str(x["CrewRole"]), Activated = Bool(x["Activated"]), Enabled = Bool(x["Enabled"]), CrewName = Str(x["CrewName"]) }).Where(x => x.Role != null).ToList();
                        c.StatsTime = ts;
                        break;
                    }

                case "CarrierLocation":
                case "CarrierJump":
                    {
                        CarrierInfo c;
                        if ((string)e["event"] == "CarrierJump")
                        {
                            var mid = Long(e["MarketID"]);
                            if (mid == null || !carriers.TryGetValue(mid.Value, out c)) return;
                        }
                        else c = ById(e);

                        if (c == null) return;
                        var system = Str(e["StarSystem"]);
                        var moved = system != null && c.System != null && !string.Equals(system, c.System, StringComparison.OrdinalIgnoreCase);
                        if (moved)
                        {
                            // estimate the tritium the jump burned until the next CarrierStats says otherwise
                            var to = e["StarPos"] is JArray sp ? sp.Select(v => (double)v).ToArray() : PosFor(system);
                            if (c.Pos != null && to != null && c.FuelLevel.HasValue)
                            {
                                var d = Distance(c.Pos, to);
                                if (d > 0 && d <= 600)
                                {
                                    c.FuelLevel = Math.Max(0, c.FuelLevel.Value - c.FuelForJump(d));
                                    c.FuelEstimated = true;
                                }
                            }

                            c.Jumps.Add((ts, system));
                            if (c.Jumps.Count > 50) c.Jumps.RemoveAt(0);
                        }

                        if (system != null) c.System = system;
                        c.SystemAddress = Long(e["SystemAddress"]) ?? c.SystemAddress;
                        c.BodyId = (int?)Long(e["BodyID"]);
                        c.Body = Str(e["Body"]);
                        c.Pos = e["StarPos"] is JArray p ? p.Select(v => (double)v).ToArray() : (moved || c.Pos == null ? PosFor(system) : c.Pos);
                        c.LocationTime = ts;
                        if (c.JumpTarget != null && system != null && string.Equals(system, c.JumpTarget, StringComparison.OrdinalIgnoreCase))
                        {
                            c.JumpTarget = null;
                            c.JumpDeparture = null;
                        }

                        break;
                    }

                case "CarrierJumpRequest":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        c.JumpTarget = Str(e["SystemName"]);
                        c.JumpTargetBody = Str(e["Body"]);
                        c.JumpDeparture = (DateTime?)e["DepartureTime"];
                        break;
                    }

                case "CarrierJumpCancelled":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        c.JumpTarget = null;
                        c.JumpDeparture = null;
                        break;
                    }

                case "CarrierFinance":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        c.Balance = Long(e["CarrierBalance"]) ?? c.Balance;
                        c.ReserveBalance = Long(e["ReserveBalance"]) ?? c.ReserveBalance;
                        c.AvailableBalance = Long(e["AvailableBalance"]) ?? c.AvailableBalance;
                        c.ReservePercent = Dbl(e["ReservePercent"]) ?? c.ReservePercent;
                        break;
                    }

                case "CarrierBankTransfer":
                    {
                        var c = ById(e);
                        if (c != null) c.Balance = Long(e["CarrierBalance"]) ?? c.Balance;
                        break;
                    }

                case "CarrierDepositFuel":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        c.FuelLevel = (int?)Long(e["Total"]) ?? c.FuelLevel;
                        c.FuelTime = ts;
                        c.FuelEstimated = false;
                        break;
                    }

                case "CarrierCrewServices":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        var role = Str(e["CrewRole"]);
                        var op = (Str(e["Operation"]) ?? "").ToLowerInvariant();
                        var s = c.Services.FirstOrDefault(x => string.Equals(x.Role, role, StringComparison.OrdinalIgnoreCase));
                        if (s == null && role != null) c.Services.Add(s = new CarrierService { Role = role });
                        if (s == null) return;
                        s.CrewName = Str(e["CrewName"]) ?? s.CrewName;
                        if (op == "activate") s.Activated = s.Enabled = true;
                        else if (op == "deactivate") s.Activated = s.Enabled = false;
                        else if (op == "pause") s.Enabled = false;
                        else if (op == "resume") s.Enabled = true;
                        break;
                    }

                case "CarrierTradeOrder":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        var key = (Str(e["Commodity"]) ?? "").ToLowerInvariant();
                        if (key.Length == 0) return;
                        if (e["CancelTrade"] != null && Bool(e["CancelTrade"]))
                        {
                            c.Orders.Remove(key);
                            return;
                        }

                        c.Orders[key] = new CarrierOrder
                        {
                            Commodity = Str(e["Commodity_Localised"]) ?? key,
                            Buy = e["PurchaseOrder"] != null,
                            Amount = (int)(Long(e["PurchaseOrder"]) ?? Long(e["SaleOrder"]) ?? 0),
                            Price = Long(e["Price"]) ?? 0,
                            BlackMarket = Bool(e["BlackMarket"])
                        };
                        break;
                    }

                case "CarrierNameChange":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        c.Name = Str(e["Name"]) ?? c.Name;
                        c.Callsign = Str(e["Callsign"]) ?? c.Callsign;
                        break;
                    }

                case "CarrierDockingPermission":
                    {
                        var c = ById(e);
                        if (c == null) return;
                        c.DockingAccess = Str(e["DockingAccess"]) ?? c.DockingAccess;
                        c.AllowNotorious = Bool(e["AllowNotorious"]);
                        break;
                    }

                case "CarrierDecommission":
                    {
                        var c = ById(e);
                        if (c != null) c.PendingDecommission = true;
                        break;
                    }

                case "CarrierCancelDecommission":
                    {
                        var c = ById(e);
                        if (c != null) c.PendingDecommission = false;
                        break;
                    }

                case "Docked":
                case "Location":
                    {
                        var mid = Long(e["MarketID"]) ?? 0;
                        var isCarrier = string.Equals(Str(e["StationType"]), "FleetCarrier", StringComparison.OrdinalIgnoreCase);
                        var docked = (string)e["event"] == "Docked" || Bool(e["Docked"]);
                        dockedMarket = docked && isCarrier ? mid : 0;
                        if (!docked || !isCarrier || mid == 0) break;
                        var services = (e["StationServices"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>();
                        var squadronBank = services.Any(s => string.Equals(s, "squadronBank", StringComparison.OrdinalIgnoreCase));
                        if (carriers.TryGetValue(mid, out var known))
                        {
                            known.System = Str(e["StarSystem"]) ?? known.System;
                            known.Pos = e["StarPos"] is JArray sp2 ? sp2.Select(v => (double)v).ToArray() : known.Pos;
                        }
                        else if (squadronBank && squadronId == 0)
                        {
                            var c = Get(mid, true);
                            c.Callsign = Str(e["StationName"]);
                            c.System = Str(e["StarSystem"]);
                        }

                        break;
                    }

                case "Undocked":
                    dockedMarket = 0;
                    break;

                case "CargoTransfer":
                    {
                        if (dockedMarket == 0 || !carriers.TryGetValue(dockedMarket, out var c)) return;
                        foreach (var t in (e["Transfers"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                        {
                            var dir = (Str(t["Direction"]) ?? "").ToLowerInvariant();
                            var n = (int)(Long(t["Count"]) ?? 0);
                            if (dir == "tocarrier") AddCargo(c, t, "Type", n);
                            else if (dir == "toship") AddCargo(c, t, "Type", -n);
                        }

                        break;
                    }

                case "SellMicroResources":
                case "BuyMicroResources":
                    {
                        var mid = Long(e["MarketID"]) ?? 0;
                        if (mid == 0 || !carriers.TryGetValue(mid, out var c)) return;
                        var sign = (string)e["event"] == "SellMicroResources" ? 1 : -1;
                        var list = (e["MicroResources"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject> { e };
                        foreach (var m in list)
                        {
                            var key = LiveJournal.CommodityKey(Str(m["Name"]));
                            if (string.IsNullOrEmpty(key)) continue;
                            if (!c.Locker.TryGetValue(key, out var it)) c.Locker[key] = it = new CarrierItem { Key = key, Name = Str(m["Name_Localised"]) ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key) };
                            it.Count += sign * (int)(Long(m["Count"]) ?? 0);
                            if (it.Count <= 0) c.Locker.Remove(key);
                        }

                        c.LockerTime = ts;
                        break;
                    }

                case "FCMaterials":
                    ReadFcMaterials(ts);
                    break;

                case "MarketBuy":
                case "MarketSell":
                    {
                        var mid = Long(e["MarketID"]) ?? 0;
                        if (mid == 0 || !carriers.TryGetValue(mid, out var c)) return;
                        var n = (int)(Long(e["Count"]) ?? 0);
                        AddCargo(c, e, "Type", (string)e["event"] == "MarketBuy" ? -n : n);
                        break;
                    }
            }
        }

        private Func<string> journalFolder;
        private DateTime fcFileTime;

        /// <summary>FCMaterials.json (written when you open a carrier's bartender): what the bartender holds.</summary>
        private void ReadFcMaterials(DateTime? eventTime = null)
        {
            try
            {
                var f = Path.Combine(journalFolder?.Invoke() ?? NavRoute.DefaultJournalFolder, "FCMaterials.json");
                if (!File.Exists(f)) return;
                var write = File.GetLastWriteTimeUtc(f);
                if (write == fcFileTime && eventTime == null) return;
                string text;
                using (var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text)) return;
                var j = JObject.Parse(text);
                var ts = (DateTime?)j["timestamp"] ?? write;
                if (ts.Kind == DateTimeKind.Local) ts = ts.ToUniversalTime();
                var mid = Long(j["MarketID"]) ?? 0;
                lock (Sync)
                {
                    fcFileTime = write;
                    if (mid == 0 || !carriers.TryGetValue(mid, out var c)) return;
                    if (c.LockerTime.HasValue && c.LockerTime.Value > ts) return;   // newer trades already applied
                    c.Locker.Clear();
                    foreach (var it in (j["Items"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                    {
                        var stock = (int)(Long(it["Stock"]) ?? 0);
                        var key = LiveJournal.CommodityKey(Str(it["Name"]));
                        if (stock <= 0 || string.IsNullOrEmpty(key)) continue;
                        c.Locker[key] = new CarrierItem { Key = key, Name = Str(it["Name_Localised"]) ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key), Count = stock };
                    }

                    c.LockerTime = ts;
                }
            }
            catch
            {
                // being written; next poll
            }
        }

        public List<(CarrierInfo Carrier, CarrierItem Item)> AllLocker()
        {
            lock (Sync)
                return new[] { Own, Squadron }.Where(x => x != null).SelectMany(c => c.Locker.Values.Select(i => (c, i))).ToList();
        }

        // ------------------------------------------------------------------ positions & routing

        public static double Distance(double[] a, double[] b) =>
            Math.Sqrt(Math.Pow(a[0] - b[0], 2) + Math.Pow(a[1] - b[1], 2) + Math.Pow(a[2] - b[2], 2));

        private static double[] PosFor(string system)
        {
            if (string.IsNullOrEmpty(system)) return null;
            try
            {
                var rec = VisitedDb.Instance.All().FirstOrDefault(r => string.Equals(r.Name, system, StringComparison.OrdinalIgnoreCase) && r.Pos != null);
                return rec?.Pos;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Coordinates of a system (exact name): your history, cached EDSM coordinates, Spansh, then EDSM.</summary>
        public static async Task<(string Name, double[] Pos)> ResolveAsync(string system, CancellationToken token)
        {
            system = (system ?? "").Trim();
            var local = PosFor(system) ?? Edsm.CachedCoordinates(system);
            if (local != null) return (system, local);
            string near = null;
            try
            {
                var (list, _) = await Spansh.SearchSystemsAsync(system, null, 0.5, 5, token).ConfigureAwait(false);
                var hit = list.FirstOrDefault(s => string.Equals(s.Name, system, StringComparison.OrdinalIgnoreCase) && s.Coords != null);
                if (hit != null) return (hit.Name, hit.Coords);
                near = list.FirstOrDefault()?.Name;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // try EDSM
            }

            try
            {
                var names = await SystemNames.SuggestAsync(system, 5, token).ConfigureAwait(false);
                var exact = names.FirstOrDefault(n => string.Equals(n, system, StringComparison.OrdinalIgnoreCase));
                var pos = exact != null ? PosFor(exact) ?? Edsm.CachedCoordinates(exact) : null;
                if (pos != null) return (exact, pos);
                near = near ?? names.FirstOrDefault();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // offline
            }

            return (near, null);
        }

        /// <summary>
        /// Plots carrier jumps: each hop goes as far as the jump range allows towards the target, onto a real system
        /// near that point (Spansh). Tritium per jump uses the current space usage and the shrinking tank; storage
        /// tritium is moved into the tank when the next jump needs it.
        /// </summary>
        public static async Task<CarrierRoute> PlotAsync(CarrierInfo c, string from, string to, int usedSpace, int tank, int storage, IProgress<string> progress, CancellationToken token)
        {
            var route = new CarrierRoute();
            var a = await ResolveAsync(from, token).ConfigureAwait(false);
            var b = await ResolveAsync(to, token).ConfigureAwait(false);
            route.From = a.Name;
            route.To = b.Name;
            if (a.Pos == null) { route.Note = $"Can't find a system called \"{from}\"" + (a.Name != null ? $". Did you mean {a.Name}?" : "."); return route; }
            if (b.Pos == null) { route.Note = $"Can't find a system called \"{to}\"" + (b.Name != null ? $". Did you mean {b.Name}?" : "."); return route; }
            route.Straight = Distance(a.Pos, b.Pos);
            var range = c?.Range ?? 500;
            var mass = c?.CarrierMass ?? 25000;
            var cur = a.Pos;
            var curName = a.Name;
            var tankNow = tank;
            var store = storage;
            var used = usedSpace;
            var offline = false;
            for (var i = 1; i <= 400; i++)
            {
                token.ThrowIfCancellationRequested();
                var left = Distance(cur, b.Pos);
                if (left < 0.01) break;
                string nextName;
                double[] next;
                if (left <= range)
                {
                    nextName = b.Name;
                    next = b.Pos;
                }
                else
                {
                    progress?.Report($"Jump {i}: finding a system {range:0} ly further…");
                    var step = (range - 8) / left;
                    var aim = new[] { cur[0] + (b.Pos[0] - cur[0]) * step, cur[1] + (b.Pos[1] - cur[1]) * step, cur[2] + (b.Pos[2] - cur[2]) * step };
                    NearSystem best = null;
                    if (!offline)
                    {
                        try
                        {
                            foreach (var radius in new[] { 20.0, 50.0, 120.0 })
                            {
                                var (near, _) = await Spansh.SearchSystemsAsync(null, aim, radius, 100, token).ConfigureAwait(false);
                                best = near.Where(s => s.Coords != null && Distance(cur, s.Coords) <= range && Distance(cur, s.Coords) > 1)
                                           .OrderBy(s => Distance(s.Coords, b.Pos)).FirstOrDefault();
                                if (best != null) break;
                            }
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch
                        {
                            offline = true;
                            route.Note = "Spansh unreachable: waypoints are estimates without system names";
                        }

                        if (best == null && !offline)
                        {
                            route.Note = $"No system found within {range:0} ly after {curName}. Try the Spansh router.";
                            return route;
                        }
                    }

                    if (best != null)
                    {
                        nextName = best.Name;
                        next = best.Coords;
                    }
                    else
                    {
                        nextName = $"Waypoint {i} (≈ {range - 8:0} ly towards {b.Name})";
                        next = aim;
                    }
                }

                var d = Distance(cur, next);
                var hop = new CarrierHop { Index = i, System = nextName, Pos = next, Distance = d };
                var need = CarrierInfo.FuelForJump(d, used, tankNow, mass);
                if (need > tankNow && store > 0)
                {
                    // top the tank up to 1000 t (or what storage has); moving it out of the hold frees space
                    var move = Math.Min(store, 1000 - tankNow);
                    hop.Refuel = move;
                    store -= move;
                    used = Math.Max(0, used - move);
                    tankNow += move;
                    need = CarrierInfo.FuelForJump(d, used, tankNow, mass);
                }

                hop.Fuel = need;
                hop.Short = need > tankNow;
                tankNow = Math.Max(0, tankNow - need);
                hop.TankAfter = tankNow;
                hop.StorageAfter = store;
                route.Hops.Add(hop);
                cur = next;
                curName = nextName;
                if (ReferenceEquals(next, b.Pos)) break;
            }

            route.Complete = route.Hops.Count > 0 && ReferenceEquals(route.Hops[route.Hops.Count - 1].Pos, b.Pos);
            return route;
        }

        /// <summary>Where a commodity is: ship hold and carriers.</summary>
        public List<(string Where, int Count)> Locate(string name)
        {
            var result = new List<(string, int)>();
            lock (Sync)
            {
                foreach (var c in new[] { Own, Squadron }.Where(x => x != null))
                {
                    var item = c.Cargo.Values.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase));
                    if (item != null && item.Count > 0) result.Add((c.TypeName + " " + (c.Callsign ?? ""), item.Count));
                }
            }

            return result;
        }

        public List<(CarrierInfo Carrier, CarrierItem Item)> AllCargo()
        {
            lock (Sync)
                return new[] { Own, Squadron }.Where(x => x != null).SelectMany(c => c.Cargo.Values.Select(i => (c, i))).ToList();
        }
    }
}
