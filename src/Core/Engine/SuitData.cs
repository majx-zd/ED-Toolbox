using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>On-foot gear: suits and weapons, their upgrade and modification rules, journal loadouts and saved plans.</summary>
    public static class SuitData
    {
        public class Gear
        {
            public string Name;
            public bool Suit;
            public string Family;        // weapons: Kinetic, Laser, Plasma
            public string Kind;          // what it is (assault rifle, pistol…)
            public bool Secondary;       // weapons: pistols go in the secondary slot
            public string[] Ids;         // journal ModuleName / SuitName fragments
        }

        public static readonly List<Gear> Suits = new List<Gear>
        {
            new Gear { Name = "Maverick", Suit = true, Kind = "Scavenger suit · 1 primary, 1 secondary · arc cutter", Ids = new[] { "utilitysuit" } },
            new Gear { Name = "Dominator", Suit = true, Kind = "Combat suit · 2 primaries, 1 secondary", Ids = new[] { "tacticalsuit" } },
            new Gear { Name = "Artemis", Suit = true, Kind = "Exploration suit · 1 primary, 1 secondary · genetic sampler", Ids = new[] { "explorationsuit" } },
        };

        public static readonly List<Gear> Weapons = new List<Gear>
        {
            new Gear { Name = "Karma AR-50", Family = "Kinetic", Kind = "Assault rifle", Ids = new[] { "assaultrifle_kinetic" } },
            new Gear { Name = "Karma C-44", Family = "Kinetic", Kind = "Submachine gun", Ids = new[] { "submachinegun_kinetic" } },
            new Gear { Name = "Karma L-6", Family = "Kinetic", Kind = "Rocket launcher", Ids = new[] { "launcher_rocket" } },
            new Gear { Name = "Karma P-15", Family = "Kinetic", Kind = "Pistol", Secondary = true, Ids = new[] { "pistol_kinetic" } },
            new Gear { Name = "TK Aphelion", Family = "Laser", Kind = "Laser rifle", Ids = new[] { "assaultrifle_laser" } },
            new Gear { Name = "TK Eclipse", Family = "Laser", Kind = "Laser submachine gun", Ids = new[] { "submachinegun_laser" } },
            new Gear { Name = "TK Zenith", Family = "Laser", Kind = "Laser pistol", Secondary = true, Ids = new[] { "pistol_laser" } },
            new Gear { Name = "Manticore Executioner", Family = "Plasma", Kind = "Plasma sniper rifle", Ids = new[] { "sniper_plasma" } },
            new Gear { Name = "Manticore Intimidator", Family = "Plasma", Kind = "Plasma shotgun", Ids = new[] { "shotgun_plasma" } },
            new Gear { Name = "Manticore Oppressor", Family = "Plasma", Kind = "Plasma assault rifle", Ids = new[] { "assaultrifle_plasma" } },
            new Gear { Name = "Manticore Tormentor", Family = "Plasma", Kind = "Plasma pistol", Secondary = true, Ids = new[] { "pistol_plasma" } },
        };

        public static Gear Find(string name) =>
            Suits.Concat(Weapons).FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));

        public static int PrimarySlots(Gear suit) => suit?.Name == "Dominator" ? 2 : 1;

        /// <summary>Modification slots at a grade: none at G1, one more per grade, four at G5.</summary>
        public static int ModSlots(int grade) => Math.Max(0, Math.Min(4, grade - 1));

        // ------------------------------------------------------------------ modifications

        private static readonly Dictionary<string, string> FamilyWords = new Dictionary<string, string>
        {
            ["Kinetic"] = "kinetic", ["Laser"] = "laser", ["Plasma"] = "plasma"
        };

        /// <summary>The base name of a modification ("Greater range (Takada laser)" → "Greater range").</summary>
        public static string ModBase(string blueprintName)
        {
            var i = blueprintName.IndexOf(" (", StringComparison.Ordinal);
            return i > 0 ? blueprintName.Substring(0, i) : blueprintName;
        }

        /// <summary>Does a weapon modification blueprint fit this weapon (family-specific variants only fit their family)?</summary>
        public static bool Fits(string blueprintName, Gear weapon)
        {
            var i = blueprintName.IndexOf(" (", StringComparison.Ordinal);
            if (i < 0 || weapon?.Family == null) return true;
            var tag = blueprintName.Substring(i).ToLowerInvariant();
            if (weapon.Family == "Laser") return tag.Contains("laser") || tag.Contains("thermal");
            return tag.Contains(FamilyWords[weapon.Family]);
        }

        // journal names of modifications (keywords, best effort) → blueprint base names
        private static readonly (string key, string name)[] ModIds =
        {
            ("improvedradar", "Enhanced tracking"), ("backpackcapacity", "Extra backpack capacity"), ("toolbattery", "Reduced tool battery consumption"),
            ("meleedamage", "Added melee damage"), ("ammoreserves", "Extra ammo capacity"), ("shieldregen", "Faster shield regen"),
            ("armour", "Damage resistance"), ("jumpassist", "Improved jump assist"), ("o2capacity", "Increased air reserves"),
            ("sprintduration", "Increased sprint duration"), ("batterycapacity", "Improved battery capacity"), ("nightvision", "Night vision"),
            ("quieterfootsteps", "Quieter footsteps"), ("adsmovementspeed", "Combat Movement Speed"),
            ("backpackreloading", "Stowed reloading"), ("reloadspeed", "Reload speed"), ("magazinesize", "Magazine size"), ("clipsize", "Magazine size"),
            ("hipfire", "Improved Hip Fire Accuracy"), ("headshot", "Headshot damage"), ("suppression_unpressurised", "Audio Masking"),
            ("suppression_pressurised", "Noise suppressor"), ("stability", "Stability"), ("handling", "Faster handling"), ("scope", "Scope"),
            ("range", "Greater range"), ("accuracy", "Higher Accuracy"),
        };

        public static string ModName(string journalId)
        {
            var id = (journalId ?? "").ToLowerInvariant();
            foreach (var (key, name) in ModIds)
                if (id.Contains(key)) return name;
            var raw = id.Replace("suit_", "").Replace("weapon_", "").Replace('_', ' ');
            return raw.Length == 0 ? raw : char.ToUpperInvariant(raw[0]) + raw.Substring(1);
        }

        // ------------------------------------------------------------------ plans

        public class PlanItem
        {
            public string Gear;
            public int Grade = 1;          // what you have now
            public int Target = 1;         // what you want
            public List<string> Mods = new List<string>();      // planned modifications (base names)
            public List<string> Applied = new List<string>();   // of those, already on the item
        }

        public class Plan
        {
            public string Name = "New loadout";
            public string Source;          // "journal" when imported
            public DateTime Saved;
            public PlanItem Suit = new PlanItem { Gear = "Maverick" };
            public List<PlanItem> Primaries = new List<PlanItem> { new PlanItem { Gear = "Karma AR-50" } };
            public PlanItem Secondary = new PlanItem { Gear = "Karma P-15" };
            public override string ToString() => Name;

            public IEnumerable<PlanItem> Items()
            {
                yield return Suit;
                foreach (var p in Primaries) yield return p;
                yield return Secondary;
            }
        }

        private static string FilePath => Path.Combine(BuildStore.Folder, "suit-loadouts.json");

        // lists start with defaults: replace them when reading, don't append
        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };

        public static List<Plan> LoadAll()
        {
            try
            {
                return File.Exists(FilePath) ? JsonConvert.DeserializeObject<List<Plan>>(File.ReadAllText(FilePath), Json) ?? new List<Plan>() : new List<Plan>();
            }
            catch
            {
                return new List<Plan>();
            }
        }

        public static void Save(Plan plan)
        {
            var all = LoadAll();
            all.RemoveAll(p => string.Equals(p.Name, plan.Name, StringComparison.OrdinalIgnoreCase));
            plan.Saved = DateTime.Now;
            all.Add(Clone(plan));
            Write(all.OrderBy(p => p.Name).ToList());
        }

        public static void Delete(string name)
        {
            var all = LoadAll();
            all.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            Write(all);
        }

        private static void Write(List<Plan> all)
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(all, Formatting.Indented));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }

        public static Plan Clone(Plan p) => JsonConvert.DeserializeObject<Plan>(JsonConvert.SerializeObject(p), Json);

        // ------------------------------------------------------------------ journal

        /// <summary>Your loadouts as the journals last recorded them (SuitLoadout / SwitchSuitLoadout / CreateSuitLoadout events).</summary>
        public static List<Plan> FromJournals(string folder)
        {
            var found = new Dictionary<string, Plan>();
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return new List<Plan>();
                var files = new DirectoryInfo(folder).GetFiles("Journal*.log").OrderByDescending(f => f.LastWriteTimeUtc).Take(120).ToList();
                foreach (var f in files)
                {
                    IEnumerable<string> lines;
                    try
                    {
                        using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var r = new StreamReader(fs);
                        lines = r.ReadToEnd().Split('\n');
                    }
                    catch
                    {
                        continue;
                    }

                    // newest last within a file: walk backwards so the first loadout seen per id is the latest
                    foreach (var line in lines.Reverse())
                    {
                        if (line.IndexOf("SuitLoadout\"", StringComparison.Ordinal) < 0) continue;
                        JObject e;
                        try
                        {
                            e = JObject.Parse(line);
                        }
                        catch
                        {
                            continue;
                        }

                        var ev = (string)e["event"];
                        if (ev != "SuitLoadout" && ev != "SwitchSuitLoadout" && ev != "CreateSuitLoadout") continue;
                        var id = (string)e["LoadoutID"] ?? (string)e["LoadoutName"];
                        if (id == null || found.ContainsKey(id)) continue;
                        var plan = Parse(e);
                        if (plan != null) found[id] = plan;
                    }
                }
            }
            catch
            {
                // unreadable folder
            }

            return found.Values.OrderBy(p => p.Name).ToList();
        }

        private static Plan Parse(JObject e)
        {
            var suitName = ((string)e["SuitName"] ?? "").ToLowerInvariant();
            var suit = Suits.FirstOrDefault(s => s.Ids.Any(suitName.Contains));
            if (suit == null) return null;   // flight suit: nothing to plan
            var plan = new Plan
            {
                Name = (string)e["LoadoutName"] ?? suit.Name,
                Source = "journal",
                Suit = Item(suit.Name, Grade(suitName, (int?)e["SuitClass"]), e["SuitMods"]),
                Primaries = new List<PlanItem>(),
                Secondary = null
            };
            foreach (var m in e["Modules"] as JArray ?? new JArray())
            {
                var slot = (string)m["SlotName"] ?? "";
                var module = ((string)m["ModuleName"] ?? "").ToLowerInvariant();
                var gear = Weapons.FirstOrDefault(w => w.Ids.Any(module.Contains)) ?? Weapons.FirstOrDefault(w => string.Equals(w.Name, (string)m["ModuleName_Localised"], StringComparison.OrdinalIgnoreCase));
                if (gear == null) continue;
                var item = Item(gear.Name, (int?)m["Class"] ?? 1, m["WeaponMods"]);
                if (slot.StartsWith("Secondary", StringComparison.OrdinalIgnoreCase)) plan.Secondary = item;
                else plan.Primaries.Add(item);
            }

            while (plan.Primaries.Count < PrimarySlots(suit)) plan.Primaries.Add(new PlanItem { Gear = null });
            plan.Secondary ??= new PlanItem { Gear = null };
            return plan;
        }

        private static int Grade(string suitName, int? cls)
        {
            if (cls.HasValue && cls > 0) return cls.Value;
            var i = suitName.LastIndexOf("class", StringComparison.Ordinal);
            return i >= 0 && i + 5 < suitName.Length && int.TryParse(suitName.Substring(i + 5, 1), out var g) ? g : 1;
        }

        private static PlanItem Item(string gear, int grade, JToken mods)
        {
            var names = (mods as JArray ?? new JArray()).Select(x => ModName((string)x)).Where(x => x.Length > 0).Distinct().ToList();
            grade = Math.Max(1, Math.Min(5, grade));
            return new PlanItem { Gear = gear, Grade = grade, Target = grade, Mods = names.ToList(), Applied = names.ToList() };
        }
    }
}
