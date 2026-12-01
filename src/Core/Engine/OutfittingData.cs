using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public enum SlotCategory { Armour, Standard, Hardpoint, Utility, Internal }

    public class AttributeDef
    {
        public string Type;   // percentage | numeric | object
        public string Method; // multiplicative | additive | overwrite
        public bool? HigherBetter;
    }

    public class GroupDef
    {
        public string Key;
        public string Name;
        public string Category; // standard | hardpoints | internal
        public List<string> Blueprints = new List<string>();
        public List<string> Specials = new List<string>();
    }

    public class BlueprintGrade
    {
        public Dictionary<string, double[]> Features = new Dictionary<string, double[]>();
        public Dictionary<string, int> Components = new Dictionary<string, int>();
    }

    public class BlueprintDef
    {
        public string Key;
        public string Name;
        public SortedDictionary<int, BlueprintGrade> Grades = new SortedDictionary<int, BlueprintGrade>();
        public int MaxGrade => Grades.Count == 0 ? 0 : Grades.Keys.Max();
        public override string ToString() => Name;
    }

    public class SpecialDef
    {
        public string Key;
        public string Name;
        public string Description;
        public Dictionary<string, int> Components = new Dictionary<string, int>();
        public Dictionary<string, double> Actions = new Dictionary<string, double>();
        public override string ToString() => Name;
    }

    public class ModuleDef
    {
        public string Id;     // unique: group:id
        public string RawId;  // coriolis id (only unique within a group)
        public string Group;
        public string Category; // standard | hardpoint | utility | internal | armour
        public int Class;
        public string Rating;
        public string Mount;    // F, G, T for weapons
        public string Variant;  // name of special variants (e.g. "Enhanced Performance")
        public string Symbol;
        public bool PreEngineered;
        public HashSet<string> Ships;   // only fits these ships (null = any)
        public string Restriction;      // only fits slots with this name (e.g. "Cargo")
        public Dictionary<string, double> Props = new Dictionary<string, double>();
        public GroupDef GroupDef;

        public double this[string attr] => Props.TryGetValue(attr, out var v) ? v : 0;
        public bool Has(string attr) => Props.ContainsKey(attr);

        public string MountName
        {
            get
            {
                switch (Mount)
                {
                    case "F": return "Fixed";
                    case "G": return "Gimballed";
                    case "T": return "Turreted";
                    default: return null;
                }
            }
        }

        public string DisplayName
        {
            get
            {
                if (Category == "armour") return Variant;
                var size = Category == "utility" ? Rating + " " : $"{Class}{Rating} ";
                var groupName = GroupDef?.Name ?? Group;
                var name = groupName;
                var extra = new List<string>();
                if (MountName != null) extra.Add(MountName);
                if (!string.IsNullOrEmpty(Variant))
                {
                    if (Variant.IndexOf(groupName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        // e.g. "Frame Shift Drive (SCO)", "Advanced Planetary Approach Suite (Odyssey)"
                        name = Variant;
                    }
                    else if (!string.Equals(Variant, groupName, StringComparison.OrdinalIgnoreCase))
                    {
                        extra.Add(Variant);
                    }
                }

                if (PreEngineered) extra.Add("pre-engineered");
                return size + name + (extra.Count > 0 ? " (" + string.Join(", ", extra) + ")" : "");
            }
        }

        public override string ToString() => DisplayName;
    }

    public class SlotDef
    {
        public SlotCategory Category;
        public int Index;            // index within its category
        public int Size;
        public string StandardGroup; // pp, t, fsd, ls, pd, s, ft for standard slots
        public string Name;          // e.g. "Military", "PlanetaryApproachSuite"
        public HashSet<string> Eligible; // null = anything of the category
        public bool Mvr;                 // hardpoint that can take the Mk II Mining Volley Repeater

        public string Id => $"{Category}{Index}";

        public string Label
        {
            get
            {
                switch (Category)
                {
                    case SlotCategory.Armour: return "Armour";
                    case SlotCategory.Standard: return StandardNames.TryGetValue(StandardGroup, out var n) ? $"{Size} {n}" : StandardGroup;
                    case SlotCategory.Hardpoint:
                        if (Name == "Mining") return HardpointSizeName(Size) + " (mining)";
                        if (Mvr) return HardpointSizeName(Size) + " (MVR mount)";
                        return HardpointSizeName(Size);
                    case SlotCategory.Utility: return "Utility";
                    default:
                        if (Name == "PlanetaryApproachSuite") return "PAS";
                        if (Name == "MkIIPassenger") return $"{Size} Passenger";
                        if (!string.IsNullOrEmpty(Name)) return $"{Size} {Name}"; // Military, Cargo, Fighter, Limpets...
                        return $"{Size} Optional";
                }
            }
        }

        public static string HardpointSizeName(int size)
        {
            switch (size)
            {
                case 1: return "Small";
                case 2: return "Medium";
                case 3: return "Large";
                case 4: return "Huge";
                default: return "Hardpoint";
            }
        }

        public static readonly string[] StandardOrder = { "pp", "t", "fsd", "ls", "pd", "s", "ft" };

        public static readonly Dictionary<string, string> StandardNames = new Dictionary<string, string>
        {
            ["pp"] = "Power Plant", ["t"] = "Thrusters", ["fsd"] = "Frame Shift Drive", ["ls"] = "Life Support",
            ["pd"] = "Power Distributor", ["s"] = "Sensors", ["ft"] = "Fuel Tank"
        };
    }

    public class ShipDef
    {
        public string Key, Name, Manufacturer;
        public int Size; // 1 small, 2 medium, 3 large pad
        public double HullMass, Speed, Boost, BoostEnergy, BaseShield, BaseArmour, HeatCapacity, Hardness, Masslock, ReserveFuel, Cost;
        public int Crew;
        public bool FighterHangars;
        public HashSet<string> Flags = new HashSet<string>(); // e.g. vesselHangarsMkII, vehicleHangarsMkII, luxuryCabins
        public List<ModuleDef> Bulkheads = new List<ModuleDef>();
        public List<SlotDef> Slots = new List<SlotDef>();
        public Dictionary<string, string> Defaults = new Dictionary<string, string>(); // slot id -> module id
        public override string ToString() => Name;
    }

    public class OutfittingData
    {
        public List<ShipDef> Ships = new List<ShipDef>();
        public List<ModuleDef> Modules = new List<ModuleDef>();
        public Dictionary<string, ModuleDef> ModulesById = new Dictionary<string, ModuleDef>();
        public Dictionary<string, GroupDef> Groups = new Dictionary<string, GroupDef>();
        public Dictionary<string, BlueprintDef> Blueprints = new Dictionary<string, BlueprintDef>();
        public Dictionary<string, SpecialDef> Specials = new Dictionary<string, SpecialDef>();
        public Dictionary<string, AttributeDef> Attributes = new Dictionary<string, AttributeDef>();
        public Dictionary<string, Dictionary<string, int>> Engineers = new Dictionary<string, Dictionary<string, int>>(); // engineer -> module type -> max grade
        public string Source;

        private static OutfittingData instance;

        public static OutfittingData Instance
        {
            get
            {
                if (instance == null)
                {
                    using (var stream = typeof(OutfittingData).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.outfitting.json"))
                    using (var reader = new StreamReader(stream))
                    {
                        instance = Parse(reader.ReadToEnd());
                    }
                }

                return instance;
            }
        }

        public static OutfittingData Parse(string json)
        {
            var root = JObject.Parse(json);
            var data = new OutfittingData { Source = (string)root["source"] };
            if (root["engineers"] is JObject engineers)
            {
                foreach (var e in engineers)
                {
                    data.Engineers[e.Key] = ((JObject)e.Value).Properties().ToDictionary(p => p.Name, p => (int)p.Value);
                }
            }

            foreach (var a in (JObject)root["attributes"])
            {
                data.Attributes[a.Key] = new AttributeDef
                {
                    Type = (string)a.Value["type"], Method = (string)a.Value["method"], HigherBetter = (bool?)a.Value["higherbetter"]
                };
            }

            foreach (var g in (JObject)root["groups"])
            {
                data.Groups[g.Key] = new GroupDef
                {
                    Key = g.Key, Name = (string)g.Value["name"], Category = (string)g.Value["cat"],
                    Blueprints = g.Value["blueprints"]?.ToObject<List<string>>() ?? new List<string>(),
                    Specials = g.Value["specials"]?.ToObject<List<string>>() ?? new List<string>()
                };
            }

            foreach (var b in (JObject)root["blueprints"])
            {
                var def = new BlueprintDef { Key = b.Key, Name = (string)b.Value["name"] };
                foreach (var g in (JObject)b.Value["grades"])
                {
                    var grade = new BlueprintGrade();
                    foreach (var f in (JObject)g.Value["features"])
                    {
                        if (f.Value is JArray arr && arr.Count == 2 && arr[0].Type != JTokenType.Object)
                        {
                            grade.Features[f.Key] = new[] { (double)arr[0], (double)arr[1] };
                        }
                    }

                    foreach (var c in (JObject)g.Value["components"])
                    {
                        grade.Components[c.Key] = (int)c.Value;
                    }

                    def.Grades[int.Parse(g.Key)] = grade;
                }

                data.Blueprints[b.Key] = def;
            }

            foreach (var s in (JObject)root["specials"])
            {
                var def = new SpecialDef { Key = s.Key, Name = (string)s.Value["name"], Description = (string)s.Value["description"] };
                foreach (var c in (JObject)s.Value["components"]) def.Components[c.Key] = (int)c.Value;
                foreach (var c in (JObject)s.Value["actions"])
                {
                    if (c.Value.Type == JTokenType.Integer || c.Value.Type == JTokenType.Float) def.Actions[c.Key] = (double)c.Value;
                }

                data.Specials[s.Key] = def;
            }

            foreach (JObject m in (JArray)root["modules"])
            {
                var def = new ModuleDef
                {
                    Id = (string)m["id"], RawId = (string)m["rid"], Group = (string)m["grp"], Category = (string)m["cat"], Class = (int)m["cls"],
                    Rating = (string)m["rating"] ?? "", Mount = (string)m["mount"], Variant = (string)m["name"],
                    Symbol = (string)m["symbol"], PreEngineered = m["preEngineered"] != null && m["preEngineered"].Type == JTokenType.Boolean && (bool)m["preEngineered"]
                };
                foreach (var p in (JObject)m["props"]) def.Props[p.Key] = (double)p.Value;
                if (m["ships"] is JArray ships) def.Ships = new HashSet<string>(ships.Select(x => (string)x));
                def.Restriction = (string)m["restriction"];
                data.Groups.TryGetValue(def.Group, out def.GroupDef);
                data.Modules.Add(def);
                data.ModulesById[def.Id] = def;
            }

            data.Groups.TryGetValue("bh", out var armourGroup);

            foreach (JObject s in (JArray)root["ships"])
            {
                var ship = new ShipDef
                {
                    Key = (string)s["key"], Name = (string)s["name"], Manufacturer = (string)s["manufacturer"], Size = (int)s["size"],
                    HullMass = (double)s["hullMass"], Speed = (double)s["speed"], Boost = (double)s["boost"], BoostEnergy = (double)s["boostEnergy"],
                    BaseShield = (double)s["baseShield"], BaseArmour = (double)s["baseArmour"], HeatCapacity = (double)s["heatCapacity"],
                    Hardness = (double)s["hardness"], Masslock = (double)s["masslock"], ReserveFuel = (double)s["reserveFuel"],
                    Crew = (int)s["crew"], FighterHangars = (bool)s["fighterHangars"], Cost = (double)s["cost"]
                };
                if (s["flags"] is JArray flags) ship.Flags = new HashSet<string>(flags.Select(x => (string)x));

                foreach (JObject b in (JArray)s["bulkheads"])
                {
                    var bh = new ModuleDef
                    {
                        Id = ship.Key + ":" + (string)b["id"], Group = "bh", Category = "armour", Class = 1, Rating = "I",
                        Variant = (string)b["name"], GroupDef = armourGroup
                    };
                    foreach (var p in b.Properties())
                    {
                        if (p.Value.Type == JTokenType.Integer || p.Value.Type == JTokenType.Float) bh.Props[p.Name] = (double)p.Value;
                    }

                    ship.Bulkheads.Add(bh);
                    data.ModulesById[bh.Id] = bh;
                }

                ship.Slots.Add(new SlotDef { Category = SlotCategory.Armour, Index = 0, Size = 1 });

                var slots = (JObject)s["slots"];
                var standard = (JArray)slots["standard"];
                for (var i = 0; i < standard.Count; i++)
                {
                    var size = standard[i].Type == JTokenType.Object ? (int)standard[i]["class"] : (int)standard[i];
                    ship.Slots.Add(new SlotDef { Category = SlotCategory.Standard, Index = i, Size = size, StandardGroup = SlotDef.StandardOrder[i] });
                }

                int hp = 0, ut = 0;
                foreach (var h in (JArray)slots["hardpoints"])
                {
                    var size = h.Type == JTokenType.Object ? (int)h["class"] : (int)h;
                    if (size == 0)
                    {
                        ship.Slots.Add(new SlotDef { Category = SlotCategory.Utility, Index = ut++, Size = 0 });
                        continue;
                    }

                    var slot = new SlotDef { Category = SlotCategory.Hardpoint, Index = hp++, Size = size };
                    if (h is JObject ho)
                    {
                        slot.Name = (string)ho["name"];
                        slot.Eligible = ho["eligible"] is JObject el ? new HashSet<string>(el.Properties().Select(p => p.Name)) : null;
                        slot.Mvr = ho["mvr"] != null && ho["mvr"].Type == JTokenType.Boolean && (bool)ho["mvr"];
                    }

                    ship.Slots.Add(slot);
                }

                var idx = 0;
                foreach (var it in (JArray)slots["internal"])
                {
                    var slot = new SlotDef { Category = SlotCategory.Internal, Index = idx++ };
                    if (it.Type == JTokenType.Object)
                    {
                        slot.Size = (int)it["class"];
                        slot.Name = (string)it["name"];
                        slot.Eligible = it["eligible"] is JObject el ? new HashSet<string>(el.Properties().Select(p => p.Name)) : null;
                    }
                    else
                    {
                        slot.Size = (int)it;
                    }

                    ship.Slots.Add(slot);
                }

                // defaults (stock loadout)
                var defaults = s["defaults"] as JObject;
                if (defaults != null)
                {
                    void Map(string key, SlotCategory cat)
                    {
                        if (!(defaults[key] is JArray arr)) return;
                        var catSlots = key == "hardpoints"
                            ? ship.Slots.Where(x => x.Category == SlotCategory.Hardpoint || x.Category == SlotCategory.Utility).ToList()
                            : ship.Slots.Where(x => x.Category == cat).ToList();
                        for (var i = 0; i < arr.Count && i < catSlots.Count; i++)
                        {
                            if (arr[i].Type == JTokenType.String) ship.Defaults[catSlots[i].Id] = (string)arr[i];
                        }
                    }

                    Map("standard", SlotCategory.Standard);
                    Map("hardpoints", SlotCategory.Hardpoint);
                    Map("internal", SlotCategory.Internal);
                }

                data.Ships.Add(ship);
            }

            data.Ships = data.Ships.OrderBy(x => x.Name).ToList();
            return data;
        }

        /// <summary>Modules that can be fitted in this slot of this ship.</summary>
        public IEnumerable<ModuleDef> ModulesFor(ShipDef ship, SlotDef slot)
        {
            switch (slot.Category)
            {
                case SlotCategory.Armour:
                    return ship.Bulkheads;
                default:
                    return Modules.Where(m => CanFit(ship, slot, m));
            }
        }

        public bool CanFit(ShipDef ship, SlotDef slot, ModuleDef m)
        {
            if (m == null) return false;
            switch (slot.Category)
            {
                case SlotCategory.Armour: return ship.Bulkheads.Contains(m);
                case SlotCategory.Standard: return m.Category == "standard" && m.Group == slot.StandardGroup && m.Class <= slot.Size && FitsShip(m, ship) && !TooHeavy(ship, m);
                case SlotCategory.Hardpoint: return m.Category == "hardpoint" && m.Class <= slot.Size && FitsShip(m, ship) && CanGoInHardpoint(m, slot);
                case SlotCategory.Utility: return m.Category == "utility" && FitsShip(m, ship);
                default: return m.Category == "internal" && m.Class <= slot.Size && FitsShip(m, ship) && CanGoInInternal(m, ship, slot) && !TooHeavy(ship, m);
            }
        }

        /// <summary>Shield generators (and thrusters) have a maximum hull mass: the game won't fit them on a heavier hull.</summary>
        public static bool TooHeavy(ShipDef ship, ModuleDef m) =>
            m != null && (m.Group == "sg" || m.Group == "bsg" || m.Group == "psg" || m.Group == "t") && m.Has("maxmass") && ship.HullMass > m["maxmass"];

        private static bool FitsShip(ModuleDef m, ShipDef ship)
        {
            // ship-specific modules (e.g. Caspian/Kestrel thrusters, Mk II Mining Volley Repeater, Lynx Mk II cabins)
            return m.Ships == null || m.Ships.Contains(ship.Key);
        }

        private static bool CanGoInHardpoint(ModuleDef m, SlotDef slot)
        {
            if (slot.Eligible != null) return slot.Eligible.Contains(m.Group);  // e.g. Type-11 mining hardpoints
            if (m.Group == "mvr") return slot.Mvr;                              // Mk II Mining Volley Repeater mounts
            return true;
        }

        private static bool CanGoInInternal(ModuleDef m, ShipDef ship, SlotDef slot)
        {
            if (m.Restriction != null && m.Restriction != slot.Name) return false; // e.g. Mk II cargo racks: cargo slot only
            if (slot.Eligible != null) return slot.Eligible.Contains(m.Group);
            if (m.Group == "pas") return false; // only in its own slot
            if (m.Group == "fh" && !ship.FighterHangars) return false;
            if (m.Group == "fhmkii" && !ship.Flags.Contains("vesselHangarsMkII")) return false;
            if (m.Group == "lpvmkii" && !ship.Flags.Contains("vehicleHangarsMkII")) return false;
            if (m.Group == "pcq" && !ship.Flags.Contains("luxuryCabins")) return false;
            return true;
        }
    }
}
