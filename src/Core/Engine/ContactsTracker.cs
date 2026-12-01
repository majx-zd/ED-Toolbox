using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class SignalContact
    {
        public string Name { get; set; }
        public string Type { get; set; }      // Station, FleetCarrier, SquadronCarrier, Combat, ResourceExtraction, USS, Installation, Megaship, NavBeacon, Titan, Generic
        public string Category { get; set; }  // Stations, Carriers, Combat zones, Resource sites, Signal sources, Installations, Other signals
        public string UssType { get; set; }
        public int? Threat { get; set; }
        public DateTime? Expires { get; set; }
        public string Faction { get; set; }
        public string FactionState { get; set; }
        public DateTime Seen { get; set; }
    }

    public class ShipContact
    {
        public string Name { get; set; }      // pilot or commander
        public string Ship { get; set; }
        public string Note { get; set; }      // "scanned you", "targeted", "local chat"
        public string Legal { get; set; }
        public long Bounty { get; set; }
        public bool Commander { get; set; }
        public bool Hostile { get; set; }
        public DateTime Seen { get; set; }
    }

    /// <summary>
    /// What's around you, from the journal: the system's signals (stations, carriers, conflict zones, resource sites,
    /// signal sources, installations) and the ships you've targeted, that scanned you, attacked you or spoke in local chat.
    /// </summary>
    public class ContactsTracker
    {
        private static ContactsTracker instance;
        public static ContactsTracker Instance => instance ?? (instance = new ContactsTracker());
        public readonly object Sync = new object();
        public event Action Changed;

        private readonly Dictionary<string, SignalContact> signals = new Dictionary<string, SignalContact>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ShipContact> ships = new Dictionary<string, ShipContact>(StringComparer.OrdinalIgnoreCase);
        public string System { get; private set; }
        public long Address { get; private set; }

        public static readonly string[] Events = { "FSSSignalDiscovered", "Scanned", "ReceiveText", "UnderAttack", "Interdicted", "ShipTargeted", "Location", "FSDJump", "CarrierJump", "SupercruiseEntry", "SupercruiseExit" };

        public void Start() => LiveJournal.Instance.JournalEvent += Apply;

        public List<SignalContact> Signals()
        {
            lock (Sync)
            {
                var now = DateTime.UtcNow;
                return signals.Values.Where(s => s.Expires == null || s.Expires > now).ToList();
            }
        }

        /// <summary>Ships seen in the last 15 minutes, newest first.</summary>
        public List<ShipContact> Ships()
        {
            lock (Sync)
            {
                var since = DateTime.UtcNow.AddMinutes(-15);
                return ships.Values.Where(s => s.Seen > since).OrderByDescending(s => s.Seen).ToList();
            }
        }

        private static string S(JToken t) => t == null || t.Type == JTokenType.Null ? null : (string)t;

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = s.Trim('$', ';');
            if (s.StartsWith("npc_name_decorate:#name=", StringComparison.OrdinalIgnoreCase)) s = s.Substring("npc_name_decorate:#name=".Length);
            return s.Replace("_name", "").Replace('_', ' ');
        }

        private static (string type, string category) Classify(JObject e)
        {
            var type = S(e["SignalType"]) ?? "";
            var name = (S(e["SignalName"]) ?? "").ToLowerInvariant();
            if ((bool?)e["IsStation"] == true || type == "Station" || type == "Outpost" || type == "StationONeilCylinder" || type == "StationCoriolis" || type == "StationAsteroid" || type == "StationBernalSphere" || type == "StationMegaShip" && name.Contains("station"))
                return ("Station", "Stations");
            if (type == "FleetCarrier" || type == "SquadronCarrier") return (type, "Carriers");
            if (type == "Combat" || name.Contains("warzone") || name.Contains("conflict")) return ("Combat", "Combat zones");
            if (type == "ResourceExtraction" || name.Contains("resource") || name.Contains("extraction")) return ("ResourceExtraction", "Resource sites");
            if (type == "USS" || name.Contains("uss") || e["USSType"] != null) return ("USS", "Signal sources");
            if (type == "Installation" || type == "Megaship" || type == "Titan" || name.Contains("installation") || name.Contains("megaship")) return (type == "" ? "Installation" : type, "Installations");
            if (type == "NavBeacon" || name.Contains("navbeacon") || name.Contains("nav beacon")) return ("NavBeacon", "Other signals");
            return (type == "" ? "Generic" : type, "Other signals");
        }

        private void Apply(JObject e)
        {
            var name = S(e["event"]);
            if (Array.IndexOf(Events, name) < 0) return;
            var t0 = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            var time = t0.Kind == DateTimeKind.Local ? t0.ToUniversalTime() : DateTime.SpecifyKind(t0, DateTimeKind.Utc);
            lock (Sync)
            {
                switch (name)
                {
                    case "Location":
                    case "FSDJump":
                    case "CarrierJump":
                    {
                        var sys = S(e["StarSystem"]);
                        if (sys != System)
                        {
                            signals.Clear();
                            ships.Clear();
                        }

                        System = sys;
                        Address = (long?)e["SystemAddress"] ?? 0;
                        break;
                    }
                    case "FSSSignalDiscovered":
                    {
                        var addr = (long?)e["SystemAddress"] ?? Address;
                        if (Address != 0 && addr != Address) break;
                        var (type, category) = Classify(e);
                        var display = S(e["SignalName_Localised"]) ?? Clean(S(e["SignalName"])) ?? "Signal";
                        var key = display + "|" + type;
                        var secs = (double?)e["TimeRemaining"];
                        signals[key] = new SignalContact
                        {
                            Name = display, Type = type, Category = category,
                            UssType = S(e["USSType_Localised"]) ?? Clean(S(e["USSType"])),
                            Threat = (int?)e["ThreatLevel"],
                            Expires = secs.HasValue ? time.AddSeconds(secs.Value) : (DateTime?)null,
                            Faction = S(e["SpawningFaction_Localised"]) ?? Clean(S(e["SpawningFaction"])),
                            FactionState = S(e["SpawningState_Localised"]) ?? Clean(S(e["SpawningState"])),
                            Seen = time
                        };
                        break;
                    }
                    case "Scanned":
                    {
                        var key = "scan:" + (S(e["ScanType"]) ?? "");
                        ships[key] = new ShipContact { Name = "Someone", Note = "scanned you (" + (S(e["ScanType"]) ?? "scan").ToLowerInvariant() + ")", Seen = time };
                        break;
                    }
                    case "ReceiveText":
                    {
                        var channel = S(e["Channel"]);
                        if (channel != "local" && channel != "npc" && channel != "player" && channel != "starsystem") break;
                        var from = S(e["From_Localised"]) ?? Clean(S(e["From"]));
                        if (string.IsNullOrEmpty(from)) break;
                        var isCmdr = channel == "player" || channel == "local" || channel == "starsystem";
                        if (!ships.TryGetValue(from, out var c)) ships[from] = c = new ShipContact { Name = from };
                        c.Commander = c.Commander || isCmdr && channel != "npc";
                        var msg = S(e["Message_Localised"]) ?? S(e["Message"]) ?? "";
                        c.Note = channel == "npc" ? "says: " + Short(msg) : "in local chat";
                        c.Hostile = c.Hostile || msg.IndexOf("Pirate", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("cargo", StringComparison.OrdinalIgnoreCase) >= 0 && msg.IndexOf("drop", StringComparison.OrdinalIgnoreCase) >= 0;
                        c.Seen = time;
                        break;
                    }
                    case "ShipTargeted":
                    {
                        if ((bool?)e["TargetLocked"] != true) break;
                        var pilot = S(e["PilotName_Localised"]) ?? Clean(S(e["PilotName"]));
                        var ship = S(e["Ship_Localised"]) ?? S(e["Ship"]);
                        var key = pilot ?? ("ship:" + ship);
                        if (!ships.TryGetValue(key, out var c)) ships[key] = c = new ShipContact { Name = pilot ?? ship };
                        c.Ship = ship ?? c.Ship;
                        c.Legal = S(e["LegalStatus"]) ?? c.Legal;
                        c.Bounty = (long?)e["Bounty"] ?? c.Bounty;
                        c.Commander = c.Commander || (pilot ?? "").StartsWith("CMDR", StringComparison.OrdinalIgnoreCase) || (S(e["PilotName"]) ?? "").StartsWith("$cmdr", StringComparison.OrdinalIgnoreCase);
                        c.Note = "targeted";
                        c.Seen = time;
                        break;
                    }
                    case "UnderAttack":
                        ships["attack"] = new ShipContact { Name = "Under attack", Note = "target: " + (S(e["Target"]) ?? "you"), Hostile = true, Seen = time };
                        break;
                    case "Interdicted":
                    {
                        var by = S(e["Interdictor_Localised"]) ?? Clean(S(e["Interdictor"])) ?? "Interdictor";
                        ships[by] = new ShipContact { Name = by, Commander = (bool?)e["IsPlayer"] == true, Note = "interdicted you", Hostile = true, Seen = time };
                        break;
                    }
                    case "SupercruiseEntry":
                    case "SupercruiseExit":
                        // signal sources you dropped into are gone from the list in game too; keep them until they expire
                        break;
                }
            }

            if (LiveJournal.Instance.Loaded) Changed?.Invoke();
        }

        private static string Short(string s) => s.Length > 60 ? s.Substring(0, 57) + "…" : s;
    }
}
