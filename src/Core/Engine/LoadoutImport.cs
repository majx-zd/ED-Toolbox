using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EDEngineer.Models.Loadout;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// Builds a planner build from the ship EDEngineer last saw in the journal (Loadout event),
    /// including the applied blueprints, grades and experimental effects.
    /// The roll inside each grade isn't kept by EDEngineer, so imported modules use the best roll.
    /// </summary>
    public static class LoadoutImport
    {
        private static readonly Dictionary<string, string> shipKeys = new Dictionary<string, string>
        {
            ["sidewinder"] = "sidewinder", ["eagle"] = "eagle", ["hauler"] = "hauler", ["adder"] = "adder",
            ["empireeagle"] = "imperial_eagle", ["viper"] = "viper", ["cobramkiii"] = "cobra_mk_iii", ["vipermkiv"] = "viper_mk_iv",
            ["diamondback"] = "diamondback", ["cobramkiv"] = "cobra_mk_iv", ["type6"] = "type_6_transporter", ["dolphin"] = "dolphin",
            ["diamondbackxl"] = "diamondback_explorer", ["empirecourier"] = "imperial_courier", ["independanttrader"] = "keelback",
            ["aspscout"] = "asp_scout", ["vulture"] = "vulture", ["asp"] = "asp", ["federationdropship"] = "federal_dropship",
            ["type7"] = "type_7_transport", ["typex"] = "alliance_chieftain", ["federationdropshipmkii"] = "federal_assault_ship",
            ["empiretrader"] = "imperial_clipper", ["typex2"] = "alliance_crusader", ["typex3"] = "alliance_challenger",
            ["federationgunship"] = "federal_gunship", ["kraitlight"] = "krait_phantom", ["kraitmkii"] = "krait_mkii", ["orca"] = "orca",
            ["ferdelance"] = "fer_de_lance", ["mamba"] = "mamba", ["python"] = "python", ["type9"] = "type_9_heavy",
            ["belugaliner"] = "beluga", ["type9military"] = "type_10_defender", ["anaconda"] = "anaconda",
            ["federationcorvette"] = "federal_corvette", ["cutter"] = "imperial_cutter", ["pythonnx"] = "python_nx",
            ["mandalay"] = "mandalay", ["cobramkv"] = "cobramkv", ["type8"] = "type_8_transport", ["corsair"] = "imperial_corsair",
            ["explorernx"] = "explorer_nx", ["lakonminer"] = "type_11_prospector", ["panthermkii"] = "panthermkii",
            ["smallcombat01nx"] = "kestrel", ["anacondamkii"] = "anaconda2", ["anaconda2"] = "anaconda2"
        };

        private static readonly Dictionary<string, string> standardSlots = new Dictionary<string, string>
        {
            ["powerplant"] = "pp", ["mainengines"] = "t", ["frameshiftdrive"] = "fsd", ["lifesupport"] = "ls",
            ["powerdistributor"] = "pd", ["radar"] = "s", ["fueltank"] = "ft"
        };

        private static readonly Dictionary<string, int> hardpointSizes = new Dictionary<string, int>
        {
            ["small"] = 1, ["medium"] = 2, ["large"] = 3, ["huge"] = 4
        };

        public static string Normalize(string s) => s == null ? "" : new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        /// <summary>A journal ship type ("type9", "krait_mkii") as the ship's name, or null.</summary>
        public static string ShipName(OutfittingData data, string journalType)
        {
            if (string.IsNullOrEmpty(journalType)) return null;
            var j = Normalize(journalType);
            var key = shipKeys.TryGetValue(j, out var k) ? k : null;
            var ship = data.Ships.FirstOrDefault(s => s.Key == key) ?? data.Ships.FirstOrDefault(s => Normalize(s.Name) == j || Normalize(s.Key) == j);
            return ship?.Name;
        }

        public static Build Import(OutfittingData data, ShipLoadout loadout, List<string> notes)
        {
            if (loadout?.Ship == null || loadout.Modules == null) return null;
            var journalShip = Normalize(loadout.Ship);
            if (!shipKeys.TryGetValue(journalShip, out var key))
            {
                // ships newer than this table (e.g. Anaconda Mk II, Lynx Highliner): match on name or data key
                var byName = data.Ships.FirstOrDefault(s => Normalize(s.Name) == journalShip || Normalize(s.Key) == journalShip ||
                                                            Normalize(s.Name).Replace("mkii", "2") == journalShip.Replace("mkii", "2"));
                if (byName == null)
                {
                    notes.Add($"Unknown ship type '{loadout.Ship}'.");
                    return null;
                }

                key = byName.Key;
            }

            var ship = data.Ships.FirstOrDefault(s => s.Key == key);
            if (ship == null) return null;

            var build = new Build(data, ship, false)
            {
                Name = string.IsNullOrWhiteSpace(loadout.ShipName) ? ship.Name + " (imported)" : loadout.ShipName.Trim() + " (imported)"
            };
            build.Mounts["Armour0"] = new Mount { Module = ship.Bulkheads.First() };

            var symbols = data.Modules.Where(m => m.Symbol != null)
                              .GroupBy(m => m.Symbol.ToLowerInvariant())
                              .ToDictionary(g => g.Key, g => g.OrderBy(m => m.PreEngineered).First());

            var usedInternal = new HashSet<string>();
            var hardpointsBySize = ship.Slots.Where(s => s.Category == SlotCategory.Hardpoint).GroupBy(s => s.Size).ToDictionary(g => g.Key, g => g.ToList());
            var utilities = ship.Slots.Where(s => s.Category == SlotCategory.Utility).ToList();
            var regular = ship.Slots.Where(s => s.Category == SlotCategory.Internal && s.Name != "Military" && s.Name != "PlanetaryApproachSuite").ToList();
            var military = ship.Slots.Where(s => s.Category == SlotCategory.Internal && s.Name == "Military").ToList();

            foreach (var sm in loadout.Modules)
            {
                var slotName = sm.TechnicalSlot ?? "";
                var type = sm.TechnicalType ?? "";
                SlotDef slot = null;
                ModuleDef module = null;

                if (slotName == "armour")
                {
                    slot = ship.Slots.First(s => s.Category == SlotCategory.Armour);
                    var index = type.Contains("grade1") ? 0 : type.Contains("grade2") ? 1 : type.Contains("grade3") ? 2 :
                                type.Contains("mirrored") ? 3 : type.Contains("reactive") ? 4 : -1;
                    if (index >= 0 && index < ship.Bulkheads.Count) module = ship.Bulkheads[index];
                }
                else if (standardSlots.TryGetValue(slotName, out var grp))
                {
                    slot = ship.Slots.First(s => s.Category == SlotCategory.Standard && s.StandardGroup == grp);
                }
                else if (slotName.StartsWith("tinyhardpoint"))
                {
                    var n = Number(slotName);
                    if (n >= 1 && n <= utilities.Count) slot = utilities[n - 1];
                }
                else if (hardpointSizes.Keys.Any(k => slotName.StartsWith(k + "hardpoint")))
                {
                    var size = hardpointSizes.First(k => slotName.StartsWith(k.Key + "hardpoint")).Value;
                    var n = Number(slotName);
                    if (hardpointsBySize.TryGetValue(size, out var list) && n >= 1 && n <= list.Count) slot = list[n - 1];
                }
                else if (slotName.StartsWith("military"))
                {
                    var n = Number(slotName);
                    if (n >= 1 && n <= military.Count) slot = military[n - 1];
                }
                else if (slotName == "planetaryapproachsuite")
                {
                    slot = ship.Slots.FirstOrDefault(s => s.Name == "PlanetaryApproachSuite");
                }
                else if (slotName.StartsWith("slot"))
                {
                    var m = Regex.Match(slotName, @"slot(\d+)_size(\d+)");
                    if (m.Success)
                    {
                        var n = int.Parse(m.Groups[1].Value);
                        var size = int.Parse(m.Groups[2].Value);
                        slot = n >= 1 && n <= regular.Count && regular[n - 1].Size == size && !usedInternal.Contains(regular[n - 1].Id)
                            ? regular[n - 1]
                            : regular.FirstOrDefault(s => s.Size == size && !usedInternal.Contains(s.Id));
                    }
                }

                if (slot == null) continue; // cargo hatch, paint, decals...

                if (module == null && !symbols.TryGetValue(type, out module))
                {
                    notes.Add($"No data for module '{type}' in {sm.Slot}.");
                    continue;
                }

                if (!data.CanFit(ship, slot, module))
                {
                    notes.Add($"'{module.DisplayName}' doesn't fit {slot.Label}, skipped.");
                    continue;
                }

                usedInternal.Add(slot.Id);
                var mount = MountFor(data, module, sm.BlueprintName, sm.Grade, 1, sm.ExperimentalEffect, notes);
                build.Mounts[slot.Id] = mount;
            }

            return build;
        }

        /// <summary>
        /// A fitted module with the journal's engineering: blueprint (by key, by name, or by the part after the module
        /// prefix, e.g. journal "Weapon_Overcharged" = multi-cannon "MC_Overcharged"), grade, roll (0..1) and experimental.
        /// </summary>
        public static Mount MountFor(OutfittingData data, ModuleDef module, string blueprintName, int? grade, double roll, string experimental, List<string> notes = null)
        {
            var mount = new Mount { Module = module, Roll = Math.Max(0, Math.Min(1, roll)) };
            if (!string.IsNullOrEmpty(blueprintName))
            {
                var bpKey = Normalize(blueprintName);
                var all = Engineering.BlueprintsFor(data, module).ToList();
                var bp = all.FirstOrDefault(b => Normalize(b.Key) == bpKey || Normalize(b.Name) == bpKey);
                if (bp == null)
                {
                    var tail = Normalize(Tail(blueprintName));
                    bp = all.FirstOrDefault(b => Normalize(Tail(b.Key)) == tail) ?? all.FirstOrDefault(b => Normalize(b.Name) == tail);
                }

                if (bp != null)
                {
                    mount.Blueprint = bp.Key;
                    mount.Grade = Math.Max(1, Math.Min(bp.MaxGrade, grade ?? bp.MaxGrade));
                }
                else notes?.Add($"Blueprint '{blueprintName}' on {module.DisplayName} not recognised.");
            }

            if (!string.IsNullOrEmpty(experimental))
            {
                var exp = Normalize(experimental);
                var sp = Engineering.SpecialsFor(data, module).FirstOrDefault(x => Normalize(x.Name) == exp || Normalize(x.Key) == exp);
                if (sp != null) mount.Special = sp.Key;
            }

            return mount;
        }

        /// <summary>"Weapon_Overcharged" / " Weapon  Overcharged" → "Overcharged".</summary>
        private static string Tail(string s)
        {
            var parts = (s ?? "").Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? "" : parts[parts.Length - 1];
        }

        private static int Number(string s)
        {
            var m = Regex.Match(s, @"(\d+)$");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }
    }
}
