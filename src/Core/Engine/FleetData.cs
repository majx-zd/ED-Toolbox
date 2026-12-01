using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using EDEngineer.Models.Loadout;
using EDEngineer.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// Your ships and stored modules from the journals: StoredShips (where each ship is), the last Loadout of every ship
    /// (its build and engineering), StoredModules (what's in storage and where), and the engineering of modules you
    /// stored, remembered from the ship they came off (StoredModules itself has no experimental effect or modifiers).
    /// Also your squadron (name, rank) from SquadronStartup and friends.
    /// </summary>
    public class FleetData
    {
        public static readonly FleetData Instance = new FleetData();
        public readonly object Sync = new object();
        public event Action Changed;
        public bool Ready { get; private set; }

        public class ShipEntry
        {
            public long ShipId;
            public string Type, TypeLocalised, Name, Ident;
            public string System, Station;
            public long? MarketId;
            public bool InTransit, Hot, Current;
            public long Value, TransferPrice;
            public int TransferTime;
            public DateTime Seen;
            public JObject Loadout;          // last Loadout event of this ship
            public DateTime LoadoutTime;
            public string DisplayName => !string.IsNullOrEmpty(Name) ? Name : TypeLocalised ?? Type;
        }

        public class StoredModule
        {
            public string Item, Name, System;
            public long? MarketId;
            public int StorageSlot, TransferTime;
            public long TransferCost, BuyPrice;
            public bool Hot, InTransit;
            public string Blueprint;
            public int Level;
            public double Quality;
            public string Experimental;
            public List<ModuleModifier> Modifiers = new List<ModuleModifier>();
            public string Engineer;
        }

        public class SquadronInfo
        {
            public string Name, Tag;
            public int Rank = -1;
            public string RankName;
            public DateTime Seen;
        }

        private readonly Dictionary<long, ShipEntry> ships = new Dictionary<long, ShipEntry>();
        private List<StoredModule> stored = new List<StoredModule>();
        private DateTime storedTime;
        private readonly Dictionary<string, JObject> engineeringMemory = new Dictionary<string, JObject>();
        private long currentShipId = -1;
        public SquadronInfo Squadron { get; private set; }
        private Func<string> journalFolder = () => null;

        private static readonly string[] Events =
        {
            "Loadout", "StoredShips", "StoredModules", "ModuleStore", "ShipyardSwap", "ShipyardTransfer", "ShipyardSell", "SellShipOnRebuy", "ShipyardNew",
            "SetUserShipName", "LoadGame", "SquadronStartup", "JoinedSquadron", "LeftSquadron", "SquadronCreated", "DisbandedSquadron", "SquadronPromotion",
            "SquadronDemotion", "KickedFromSquadron", "Docked", "Location", "FSDJump", "CarrierJump", "Undocked"
        };

        public static IEnumerable<string> HandledEvents => Events;

        public void Start(Func<string> folder)
        {
            journalFolder = folder;
            LoadMemory();
            LiveJournal.Instance.JournalEvent += e =>
            {
                var name = (string)e["event"];
                if (Array.IndexOf(Events, name) < 0) return;
                lock (Sync)
                {
                    if (!Ready) return;
                    Apply(e);
                }

                if (name == "ModuleStore") SaveMemory();
                Changed?.Invoke();
            };
            Scan();
        }

        public void Rescan()
        {
            lock (Sync)
            {
                if (!Ready) return;
                Ready = false;
                ships.Clear();
                stored.Clear();
                Squadron = null;
            }

            Scan();
        }

        private void Scan()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var f = journalFolder() ?? NavRoute.DefaultJournalFolder;
                    if (Directory.Exists(f))
                        foreach (var file in new DirectoryInfo(f).GetFiles("Journal.*.log").OrderBy(x => x.LastWriteTimeUtc))
                        {
                            try
                            {
                                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                                using var reader = new StreamReader(stream);
                                string line;
                                while ((line = reader.ReadLine()) != null)
                                {
                                    if (!Wanted(line)) continue;
                                    try
                                    {
                                        var e = JObject.Parse(line);
                                        lock (Sync) Apply(e);
                                    }
                                    catch
                                    {
                                        // malformed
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

                lock (Sync) Ready = true;
                SaveMemory();
                Changed?.Invoke();
            });
        }

        private static bool Wanted(string line)
        {
            foreach (var e in Events)
                if (line.IndexOf("\"event\":\"" + e + "\"", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private ShipEntry Ship(long id)
        {
            if (!ships.TryGetValue(id, out var s)) ships[id] = s = new ShipEntry { ShipId = id };
            return s;
        }

        private static DateTime Ts(JObject e) => (DateTime?)e["timestamp"] ?? DateTime.UtcNow;

        private string lastSystem, lastStation;
        private long? lastMarket;

        private void Apply(JObject e)
        {
            var name = (string)e["event"];
            var ts = Ts(e);
            switch (name)
            {
                case "LoadGame":
                {
                    var id = (long?)e["ShipID"];
                    if (id == null) break;
                    currentShipId = id.Value;
                    var s = Ship(id.Value);
                    s.Type = (string)e["Ship"] ?? s.Type;
                    s.TypeLocalised = (string)e["Ship_Localised"] ?? s.TypeLocalised;
                    s.Name = (string)e["ShipName"] ?? s.Name;
                    s.Ident = (string)e["ShipIdent"] ?? s.Ident;
                    break;
                }

                case "Loadout":
                {
                    var id = (long?)e["ShipID"];
                    var type = (string)e["Ship"];
                    if (id == null || type == null || type.ToLowerInvariant().Contains("fighter") || !((e["Modules"] as JArray)?.Count > 0)) break;
                    currentShipId = id.Value;
                    var s = Ship(id.Value);
                    s.Type = type;
                    s.Name = (string)e["ShipName"] ?? s.Name;
                    s.Ident = (string)e["ShipIdent"] ?? s.Ident;
                    s.Value = ((long?)e["HullValue"] ?? 0) + ((long?)e["ModulesValue"] ?? 0);
                    s.Loadout = e;
                    s.LoadoutTime = ts;
                    break;
                }

                case "ShipyardSwap":
                {
                    var id = (long?)e["ShipID"];
                    if (id != null) currentShipId = id.Value;
                    var old = (long?)e["StoreShipID"];
                    if (old != null)
                    {
                        var s = Ship(old.Value);
                        s.Type = (string)e["StoreOldShip"] ?? s.Type;
                        s.System = lastSystem;
                        s.Station = lastStation;
                        s.MarketId = (long?)e["MarketID"] ?? lastMarket;
                        s.Seen = ts;
                    }

                    break;
                }

                case "ShipyardNew":
                {
                    var id = (long?)e["NewShipID"];
                    if (id != null)
                    {
                        var s = Ship(id.Value);
                        s.Type = (string)e["ShipType"];
                        s.TypeLocalised = (string)e["ShipType_Localised"];
                    }

                    break;
                }

                case "ShipyardTransfer":
                {
                    var id = (long?)e["ShipID"];
                    if (id == null) break;
                    var s = Ship(id.Value);
                    s.System = lastSystem;
                    s.Station = lastStation;
                    s.MarketId = (long?)e["MarketID"] ?? lastMarket;
                    s.InTransit = true;
                    s.TransferTime = (int?)e["TransferTime"] ?? 0;
                    s.Seen = ts;
                    break;
                }

                case "ShipyardSell":
                case "SellShipOnRebuy":
                {
                    var id = (long?)e["SellShipID"] ?? (long?)e["SellShipId"];
                    if (id != null) ships.Remove(id.Value);
                    break;
                }

                case "SetUserShipName":
                {
                    var id = (long?)e["ShipID"];
                    if (id == null) break;
                    var s = Ship(id.Value);
                    s.Name = (string)e["UserShipName"];
                    s.Ident = (string)e["UserShipId"];
                    break;
                }

                case "StoredShips":
                {
                    var sys = (string)e["StarSystem"];
                    var station = (string)e["StationName"];
                    var market = (long?)e["MarketID"];
                    var listed = new HashSet<long>();
                    foreach (var x in e["ShipsHere"] as JArray ?? new JArray())
                    {
                        var s = Ship((long)x["ShipID"]);
                        listed.Add(s.ShipId);
                        Fill(s, x, ts);
                        s.System = sys;
                        s.Station = station;
                        s.MarketId = market;
                        s.InTransit = false;
                        s.TransferPrice = 0;
                        s.TransferTime = 0;
                    }

                    foreach (var x in e["ShipsRemote"] as JArray ?? new JArray())
                    {
                        var s = Ship((long)x["ShipID"]);
                        listed.Add(s.ShipId);
                        Fill(s, x, ts);
                        s.InTransit = (bool?)x["InTransit"] == true;
                        s.System = (string)x["StarSystem"] ?? (s.InTransit ? s.System : null);
                        s.MarketId = (long?)x["ShipMarketID"];
                        s.Station = s.MarketId != null && s.MarketId == market ? station : null;
                        s.TransferPrice = (long?)x["TransferPrice"] ?? 0;
                        s.TransferTime = (int?)x["TransferTime"] ?? 0;
                    }

                    // ships no longer in the list were sold (keep the one you're flying)
                    foreach (var id in ships.Keys.Where(k => !listed.Contains(k) && k != currentShipId).ToList()) ships.Remove(id);
                    break;
                }

                case "StoredModules":
                {
                    storedTime = ts;
                    var list = new List<StoredModule>();
                    foreach (var x in e["Items"] as JArray ?? new JArray())
                    {
                        var m = new StoredModule
                        {
                            Item = (string)x["Name"], Name = (string)x["Name_Localised"] ?? (string)x["Name"], System = (string)x["StarSystem"], MarketId = (long?)x["MarketID"],
                            StorageSlot = (int?)x["StorageSlot"] ?? 0, TransferCost = (long?)x["TransferCost"] ?? 0, TransferTime = (int?)x["TransferTime"] ?? 0,
                            BuyPrice = (long?)x["BuyPrice"] ?? 0, Hot = (bool?)x["Hot"] == true, InTransit = (bool?)x["InTransit"] == true,
                            Blueprint = (string)x["EngineerModifications"], Level = (int?)x["Level"] ?? 0, Quality = (double?)x["Quality"] ?? 0
                        };
                        if (m.InTransit && m.System == null) m.System = "in transit";
                        if (m.Blueprint != null && engineeringMemory.TryGetValue(MemoryKey(m.Item, m.Blueprint, m.Level, m.Quality), out var eng)) TakeEngineering(m, eng);
                        list.Add(m);
                    }

                    stored = list;
                    break;
                }

                case "ModuleStore":
                {
                    // remember the engineering of the module you just stored, from the ship's last loadout
                    var blueprint = (string)e["EngineerModifications"];
                    var shipId = (long?)e["ShipID"];
                    var slot = (string)e["Slot"];
                    if (blueprint == null || shipId == null || slot == null || !ships.TryGetValue(shipId.Value, out var s) || s.Loadout == null) break;
                    var module = (s.Loadout["Modules"] as JArray)?.OfType<JObject>().FirstOrDefault(m => string.Equals((string)m["Slot"], slot, StringComparison.OrdinalIgnoreCase));
                    if (module?["Engineering"] is JObject eng)
                        engineeringMemory[MemoryKey((string)e["StoredItem"], blueprint, (int?)e["Level"] ?? 0, (double?)e["Quality"] ?? 0)] = eng;
                    break;
                }

                case "SquadronStartup":
                case "JoinedSquadron":
                case "SquadronCreated":
                case "SquadronPromotion":
                case "SquadronDemotion":
                {
                    var sq = Squadron ?? new SquadronInfo();
                    sq.Name = (string)e["SquadronName"] ?? sq.Name;
                    var rank = (int?)e["CurrentRank"] ?? (int?)e["NewRank"];
                    if (rank != null) sq.Rank = rank.Value;
                    sq.RankName = (string)e["CurrentRankName_Localised"] ?? (string)e["CurrentRankName"] ?? (string)e["NewRankName_Localised"] ?? (string)e["NewRankName"] ?? sq.RankName;
                    sq.Seen = ts;
                    Squadron = sq;
                    break;
                }

                case "LeftSquadron":
                case "DisbandedSquadron":
                case "KickedFromSquadron":
                    Squadron = null;
                    break;

                case "Docked":
                    lastStation = (string)e["StationName"];
                    lastSystem = (string)e["StarSystem"] ?? lastSystem;
                    lastMarket = (long?)e["MarketID"];
                    break;

                case "Undocked":
                    lastStation = null;
                    lastMarket = null;
                    break;

                case "Location":
                case "FSDJump":
                case "CarrierJump":
                    lastSystem = (string)e["StarSystem"] ?? lastSystem;
                    if ((bool?)e["Docked"] == true)
                    {
                        lastStation = (string)e["StationName"];
                        lastMarket = (long?)e["MarketID"];
                    }

                    break;
            }
        }

        private static void Fill(ShipEntry s, JToken x, DateTime ts)
        {
            s.Type = (string)x["ShipType"] ?? s.Type;
            s.TypeLocalised = (string)x["ShipType_Localised"] ?? s.TypeLocalised;
            s.Name = (string)x["Name"] ?? s.Name;
            s.Value = (long?)x["Value"] ?? s.Value;
            s.Hot = (bool?)x["Hot"] == true;
            s.Seen = ts;
        }

        private static string MemoryKey(string item, string blueprint, int level, double quality) =>
            $"{(item ?? "").ToLowerInvariant()}|{(blueprint ?? "").ToLowerInvariant()}|{level}|{Math.Round(quality, 3)}";

        private static void TakeEngineering(StoredModule m, JObject eng)
        {
            m.Experimental = (string)eng["ExperimentalEffect_Localised"] ?? (string)eng["ExperimentalEffect"];
            m.Engineer = (string)eng["Engineer"];
            foreach (var mod in eng["Modifiers"] as JArray ?? new JArray())
            {
                var label = (string)mod["Label"];
                var value = (float?)mod["Value"];
                if (label == null || value == null) continue;
                m.Modifiers.Add(new ModuleModifier(label, value.Value, (float?)mod["OriginalValue"], (int?)mod["LessIsGood"] == 1));
            }
        }

        private static string MemoryPath => Path.Combine(BuildStore.Folder, "stored-engineering.json");

        private void LoadMemory()
        {
            try
            {
                if (!File.Exists(MemoryPath)) return;
                var o = JObject.Parse(File.ReadAllText(MemoryPath));
                lock (Sync)
                    foreach (var p in o.Properties())
                        if (p.Value is JObject j) engineeringMemory[p.Name] = j;
            }
            catch
            {
                // corrupt: start over
            }
        }

        private void SaveMemory()
        {
            try
            {
                JObject o;
                lock (Sync) o = new JObject(engineeringMemory.Select(kv => new JProperty(kv.Key, kv.Value)));
                File.WriteAllText(MemoryPath, o.ToString(Formatting.None));
            }
            catch
            {
                // read-only
            }
        }

        // ------------------------------------------------------------------ reading

        public List<ShipEntry> Ships()
        {
            lock (Sync)
            {
                foreach (var s in ships.Values) s.Current = s.ShipId == currentShipId;
                return ships.Values.Where(s => s.Type != null).OrderByDescending(s => s.Current).ThenBy(s => s.System).ThenBy(s => s.DisplayName).ToList();
            }
        }

        public (List<StoredModule> modules, DateTime when) Stored()
        {
            lock (Sync) return (stored.ToList(), storedTime);
        }

        /// <summary>The journal Loadout of a ship as the app's loadout model (for the outfitting engine).</summary>
        public static ShipLoadout ToLoadout(ShipEntry s) => s?.Loadout == null ? null : JournalEntryConverter.ParseLoadout(s.Loadout);
    }
}
