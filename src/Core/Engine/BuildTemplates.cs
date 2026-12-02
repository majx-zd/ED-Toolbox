using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>A ready-made loadout a commander can start from (stock, best modules or a role build).</summary>
    public class BuildTemplate
    {
        public string Key;
        public string Name;
        public string Category;     // General, Exploration, Trade, Mining, Combat
        public string Description;  // what the build is for and how it is laid out
        public bool CanEngineer = true;
        public Func<ShipDef, bool> Applies = _ => true;
        public override string ToString() => Name;
    }

    /// <summary>
    /// Generates role loadouts for any ship from the outfitting data (slots, module sizes, hull mass), so every
    /// ship gets the same well known layouts without a hand-written list per hull: the biggest fuel scoop for
    /// exploration, cargo in every free slot for hauling, refinery + limpets for laser mining, and so on.
    /// Engineered versions plan the usual G5 blueprints and experimentals for the role.
    /// </summary>
    public static class BuildTemplates
    {
        public static readonly List<BuildTemplate> All = new List<BuildTemplate>
        {
            new BuildTemplate { Key = "stock", Name = "Stock", Category = "General", CanEngineer = false, Description = "The ship as it comes from the shipyard." },
            new BuildTemplate { Key = "best", Name = "Best modules (stock layout, A-rated)", Category = "General", CanEngineer = false,
                Description = "The stock layout with every module swapped for the biggest class the slot takes, best rating (e.g. 4E fuel scoop → 5A). No engineering." },
            new BuildTemplate { Key = "explore", Name = "Exploration (max jump range)", Category = "Exploration",
                Description = "Biggest A-rated fuel scoop, Guardian FSD booster, AFMU, SRV hangar and a light shield. Lightweight D-rated support modules to save mass. " +
                              "Engineered: FSD Increased Range + Mass Manager, Lightweight armour, life support and sensors, Enhanced Low Power shield." },
            new BuildTemplate { Key = "trade", Name = "Hauler (max cargo)", Category = "Trade",
                Description = "Cargo racks in every free slot, one shield generator just big enough for the hull, shield boosters in the utility mounts. " +
                              "Engineered: FSD Increased Range + Mass Manager, Dirty Drive thrusters + Drag Drives, Reinforced shield + Fast Charge, Heavy Duty boosters + Super Capacitors." },
            new BuildTemplate { Key = "pax", Name = "Passenger liner (economy, max seats)", Category = "Trade",
                Description = "Economy cabins in every free slot, a fuel scoop for long sightseeing trips, shield generator and boosters, docking computer and supercruise assist in class 1 slots." },
            new BuildTemplate { Key = "paxlux", Name = "Passenger liner (luxury / first class)", Category = "Trade",
                Description = "Luxury cabins where the hull takes them (Beluga, Orca, Dolphin), otherwise first class, then business. Fuel scoop, shield, boosters, docking computer." },
            new BuildTemplate { Key = "minelaser", Name = "Mining: laser", Category = "Mining",
                Description = "Mining lasers on every hardpoint, refinery, prospector and collector limpet controllers, cargo racks in the rest. " +
                              "Engineered: Overcharged power plant, Charge Enhanced distributor (keeps the lasers firing), Dirty Drives, Reinforced shield, Heavy Duty boosters." },
            new BuildTemplate { Key = "minecore", Name = "Mining: deep core (seismic charges)", Category = "Mining",
                Description = "Pulse wave analyser, seismic charge launchers and abrasion blasters, prospector and collector limpet controllers, cargo in the rest. " +
                              "Core fragments go straight to cargo, so no refinery is needed." },
            new BuildTemplate { Key = "minesurface", Name = "Mining: surface deposits (abrasion blasters)", Category = "Mining",
                Description = "Abrasion blasters on every hardpoint to knock surface deposits loose, refinery, prospector and collector limpets, cargo in the rest." },
            new BuildTemplate { Key = "minesub", Name = "Mining: sub-surface (displacement missiles)", Category = "Mining",
                Description = "Sub-surface displacement missiles on the medium hardpoints, abrasion blasters on the rest (for surface deposits on the same rock), refinery, prospector and collector limpets, cargo in the rest." },
            new BuildTemplate { Key = "pve", Name = "Combat: PvE (bounty hunting, CZ)", Category = "Combat",
                Description = "Gimballed beam lasers (shields) and multi-cannons (hull), biggest A shield, a shield cell bank, module and hull reinforcements, Military armour. " +
                              "Engineered: beams Efficient + Thermal Vent, multi-cannons Overcharged + Corrosive Shell / Auto Loader, Thermal Resistant shield + Fast Charge, Heavy Duty boosters + Super Capacitors, Heavy Duty armour/HRPs + Deep Plating." },
            new BuildTemplate { Key = "pvp", Name = "Combat: PvP", Category = "Combat",
                Description = "Fixed plasma accelerators on large/huge hardpoints and fixed rail guns on the rest, chaff and heat sink, biggest A shield with two shield cell banks, hull and module reinforcements. " +
                              "Engineered: PAs Efficient + Dispersal Field / Target Lock Breaker, rails Long Range + Super Penetrator / Feedback Cascade, Thermal Resistant shield + Hi-Cap, Boss Cells SCBs, Faster Boot FSD. " +
                              "Swap in a prismatic shield once you have it from Aisling Duval." },
        };

        public static BuildTemplate Get(string key) => All.FirstOrDefault(t => t.Key == key);

        /// <summary>Make the template for a ship. Notes collect what had to be adjusted (power, missing slots).</summary>
        public static Build Create(OutfittingData data, ShipDef ship, string key, bool engineered, List<string> notes = null)
        {
            notes = notes ?? new List<string>();
            var template = Get(key) ?? All[0];
            var gen = new Generator(data, ship, notes);
            Build build;
            switch (template.Key)
            {
                case "stock": build = new Build(data, ship); break;
                case "best": build = gen.BestModules(); break;
                default: build = gen.Role(template.Key, engineered && template.CanEngineer); break;
            }

            build.Name = $"{ship.Name} · {template.Name}" + (engineered && template.CanEngineer ? " (engineered)" : "");
            return build;
        }

        private class Generator
        {
            private readonly OutfittingData data;
            private readonly ShipDef ship;
            private readonly List<string> notes;
            private Build build;
            private bool eng;
            private string role;

            public Generator(OutfittingData data, ShipDef ship, List<string> notes)
            {
                this.data = data;
                this.ship = ship;
                this.notes = notes;
            }

            // ------------------------------------------------------------ module picking

            private static int RatingRank(string r) => string.IsNullOrEmpty(r) ? 99 : "ABCDEFGHI".IndexOf(r[0]) is int i && i >= 0 ? i : 99;

            /// <summary>Plain shipyard modules: no pre-engineered or special editions, but ship-specific modules (e.g. Mk II cabins) are fine.</summary>
            private static bool Plain(ModuleDef m)
            {
                if (m.PreEngineered) return false;
                if (string.IsNullOrEmpty(m.Variant) || m.Ships != null) return true;
                var g = m.GroupDef?.Name;
                return g != null && string.Equals(m.Variant, g, StringComparison.OrdinalIgnoreCase) || m.Variant == "MkII Cargo Rack" || m.Variant == "Advanced Docking Computer" || m.Variant == "Detailed Surface Scanner";
            }

            private IEnumerable<ModuleDef> Candidates(SlotDef slot, params string[] groups) =>
                data.Modules.Where(m => groups.Contains(m.Group) && Plain(m) && data.CanFit(ship, slot, m));

            /// <summary>Biggest class, then the given rating order (default best first).</summary>
            private ModuleDef Best(SlotDef slot, string group, string ratings = null, string mount = null)
            {
                var c = Candidates(slot, group).Where(m => mount == null || m.Mount == null || mount.Contains(m.Mount)).ToList();
                if (c.Count == 0) return null;
                return c.OrderByDescending(m => m.Class)
                        .ThenBy(m => mount == null || m.Mount == null ? 0 : mount.IndexOf(m.Mount, StringComparison.Ordinal))
                        .ThenBy(m => ratings == null ? RatingRank(m.Rating) : (ratings.IndexOf(m.Rating, StringComparison.Ordinal) is int i && i >= 0 ? i : 99))
                        .First();
            }

            private Mount Put(SlotDef slot, ModuleDef module)
            {
                if (slot == null || module == null) return null;
                var mount = new Mount { Module = module };
                build.Mounts[slot.Id] = mount;
                return mount;
            }

            private void Eng(Mount mount, string blueprint, string special = null)
            {
                if (!eng || mount == null) return;
                var group = mount.Module.GroupDef;
                if (blueprint != null && data.Blueprints.TryGetValue(blueprint, out var bp) && (group == null || group.Blueprints.Contains(blueprint)))
                {
                    mount.Blueprint = blueprint;
                    mount.Grade = bp.MaxGrade;
                    mount.Roll = 1;
                }

                if (special != null && data.Specials.ContainsKey(special) && (group == null || group.Specials.Contains(special))) mount.Special = special;
            }

            private SlotDef StandardSlot(string g) => ship.Slots.First(s => s.Category == SlotCategory.Standard && s.StandardGroup == g);
            private Mount StandardMount(string g) => build[StandardSlot(g)];

            // ------------------------------------------------------------ best modules

            public Build BestModules()
            {
                build = new Build(data, ship);
                foreach (var kv in build.Fitted.ToList())
                {
                    var slot = kv.Key;
                    var m = kv.Value.Module;
                    if (slot.Category == SlotCategory.Armour) continue;
                    var c = Candidates(slot, m.Group).Where(x => x.Mount == m.Mount || m.Mount == null);
                    if (m.Group == "cr" || m.Group == "crl") c = Candidates(slot, "cr", "crl").OrderByDescending(x => x["cargo"]);
                    else if (m.Has("passengers")) c = Candidates(slot, m.Group).OrderByDescending(x => x["passengers"]);
                    else c = c.OrderByDescending(x => x.Class).ThenBy(x => RatingRank(x.Rating));
                    var best = c.FirstOrDefault();
                    if (best != null) build.Mounts[slot.Id] = new Mount { Module = best };
                }

                // the stock thrusters / FSD sizes are usually smaller than the slot
                FitStandard(fsdBest: true, light: false);
                FixPower();
                return build;
            }

            // ------------------------------------------------------------ roles

            public Build Role(string key, bool engineered)
            {
                role = key;
                eng = engineered;
                build = new Build(data, ship); // keeps stock bulkheads and the planetary approach suite
                foreach (var s in ship.Slots.Where(s => s.Category != SlotCategory.Armour && s.Name != "PlanetaryApproachSuite")) build.Mounts.Remove(s.Id);

                var light = key == "explore";
                var combat = key == "pve" || key == "pvp";
                Armour(combat ? "Military" : "Lightweight");
                FitStandard(fsdBest: key != "pvp", light: light);
                switch (key)
                {
                    case "explore": Exploration(); break;
                    case "trade": Trade(); break;
                    case "pax": Passengers(false); break;
                    case "paxlux": Passengers(true); break;
                    case "minelaser": Mining("laser"); break;
                    case "minecore": Mining("core"); break;
                    case "minesurface": Mining("surface"); break;
                    case "minesub": Mining("sub"); break;
                    case "pve": Combat(false); break;
                    case "pvp": Combat(true); break;
                }

                EngineerStandard();
                if (key == "explore") Lighten();
                FixPower();
                return build;
            }

            private void Armour(string name)
            {
                var slot = ship.Slots.First(s => s.Category == SlotCategory.Armour);
                var bh = ship.Bulkheads.FirstOrDefault(b => b.Variant != null && b.Variant.StartsWith(name, StringComparison.OrdinalIgnoreCase)) ?? ship.Bulkheads.First();
                var m = Put(slot, bh);
                if (name == "Military") Eng(m, "Armour_HeavyDuty", "special_armour_chunky");
                else Eng(m, "Armour_Advanced");
            }

            /// <summary>Power plant, thrusters, FSD, life support, distributor, sensors and fuel tank.</summary>
            private void FitStandard(bool fsdBest, bool light)
            {
                var combat = role == "pve" || role == "pvp";
                Put(StandardSlot("pp"), Best(StandardSlot("pp"), "pp"));
                var thrusters = light ? Best(StandardSlot("t"), "t", "DECBA") : Best(StandardSlot("t"), "t");
                Put(StandardSlot("t"), thrusters);
                Put(StandardSlot("ls"), Best(StandardSlot("ls"), "ls", combat || role == null ? "ABCDE" : "DECBA"));
                Put(StandardSlot("pd"), Best(StandardSlot("pd"), "pd", light ? "DECBA" : "ABCDE"));
                Put(StandardSlot("s"), Best(StandardSlot("s"), "s", role == "pvp" || role == null ? "ABCDE" : "DECBA"));
                if (build[StandardSlot("ft")] == null) Put(StandardSlot("ft"), Best(StandardSlot("ft"), "ft"));

                // FSD: the regular and SCO drives differ in range per ship, so try both and keep the longer jump
                var fsdSlot = StandardSlot("fsd");
                var options = data.Modules.Where(m => m.Group == "fsd" && !m.PreEngineered && m.Rating == "A" && data.CanFit(ship, fsdSlot, m) &&
                                                      (string.IsNullOrEmpty(m.Variant) || fsdBest && m.Variant.Contains("SCO")))
                                  .OrderByDescending(m => m.Class).ToList();
                var top = options.Where(m => m.Class == (options.FirstOrDefault()?.Class ?? 0)).ToList();
                ModuleDef bestFsd = null;
                double bestRange = -1;
                foreach (var f in top)
                {
                    Put(fsdSlot, f);
                    var range = ShipStats.Compute(build).JumpUnladen;
                    if (range > bestRange + 0.01 || bestFsd != null && string.IsNullOrEmpty(f.Variant) && Math.Abs(range - bestRange) <= 0.01)
                    {
                        bestRange = range;
                        bestFsd = f;
                    }
                }

                Put(fsdSlot, bestFsd ?? Best(fsdSlot, "fsd"));
            }

            private void EngineerStandard()
            {
                if (!eng) return;
                var combat = role == "pve" || role == "pvp";
                var mining = role.StartsWith("mine");
                // FSD
                if (role == "pvp") Eng(StandardMount("fsd"), "FSD_FastBoot", "special_fsd_lightweight");
                else Eng(StandardMount("fsd"), "FSD_LongRange", "special_fsd_heavy");
                // power plant
                if (role == "explore") Eng(StandardMount("pp"), "PowerPlant_Stealth", "special_powerplant_cooled");
                else if (combat || mining) Eng(StandardMount("pp"), "PowerPlant_Boosted", combat ? "special_powerplant_cooled" : "special_powerplant_highcharge");
                // thrusters
                if (role == "explore") Eng(StandardMount("t"), "Engine_Tuned", "special_engine_lightweight");
                else Eng(StandardMount("t"), "Engine_Dirty", "special_engine_overloaded");
                // distributor
                if (combat || mining) Eng(StandardMount("pd"), "PowerDistributor_HighFrequency", "special_powerdistributor_fast");
                else if (role == "explore") Eng(StandardMount("pd"), "PowerDistributor_PriorityEngines", "special_powerdistributor_lightweight");
                // life support, sensors
                Eng(StandardMount("ls"), "LifeSupport_LightWeight");
                Eng(StandardMount("s"), role == "pvp" ? "Sensor_LongRange" : "Sensor_LightWeight");
            }

            // ------------------------------------------------------------ slot helpers

            private List<SlotDef> FreeInternals() => ship.Slots.Where(s => s.Category == SlotCategory.Internal && s.Name != "PlanetaryApproachSuite" && build[s] == null)
                                                         .OrderByDescending(s => s.Size).ThenBy(s => s.Index).ToList();

            /// <summary>Fit the best module of a group in the largest free slot that takes it.</summary>
            private Mount Largest(string group, string ratings = null)
            {
                foreach (var s in FreeInternals())
                {
                    var m = Best(s, group, ratings);
                    if (m != null) return Put(s, m);
                }

                return null;
            }

            /// <summary>Fit a group in the smallest free slot of at least the given size (else the largest that takes it).</summary>
            private Mount AtLeast(string group, int size, string ratings = null, int maxClass = 8)
            {
                var free = FreeInternals();
                foreach (var s in free.Where(s => s.Size >= size).OrderBy(s => s.Size))
                {
                    var m = Best(s, group, ratings);
                    if (m != null && m.Class <= maxClass && m.Class >= Math.Min(size, maxClass)) return Put(s, m);
                }

                foreach (var s in free)
                {
                    var m = Candidates(s, group).Where(x => x.Class <= maxClass).OrderByDescending(x => x.Class).ThenBy(x => ratings == null ? RatingRank(x.Rating) : ratings.IndexOf(x.Rating, StringComparison.Ordinal)).FirstOrDefault();
                    if (m != null) return Put(s, m);
                }

                return null;
            }

            /// <summary>Shield generator just big enough for the hull (optimal mass at or above hull mass).</summary>
            private Mount ShieldFit(string ratings)
            {
                foreach (var s in FreeInternals().OrderBy(s => s.Size))
                {
                    var m = Candidates(s, "sg").Where(x => x["optmass"] >= ship.HullMass)
                                               .OrderBy(x => x.Class).ThenBy(x => ratings.IndexOf(x.Rating, StringComparison.Ordinal)).FirstOrDefault();
                    if (m != null) return Put(s, m);
                }

                return Largest("sg", ratings);
            }

            private void Fill(Func<SlotDef, ModuleDef> pick)
            {
                foreach (var s in FreeInternals()) Put(s, pick(s));
            }

            private ModuleDef MaxCargo(SlotDef s) => Candidates(s, "cr", "crl").OrderByDescending(m => m["cargo"]).ThenBy(m => m["mass"]).FirstOrDefault();

            private List<SlotDef> Utilities() => ship.Slots.Where(s => s.Category == SlotCategory.Utility).ToList();
            private List<SlotDef> Hardpoints() => ship.Slots.Where(s => s.Category == SlotCategory.Hardpoint).OrderByDescending(s => s.Size).ThenBy(s => s.Index).ToList();

            private void Boosters(int skip = 0, bool pvp = false)
            {
                var utils = Utilities().Skip(skip).ToList();
                for (var i = 0; i < utils.Count; i++)
                {
                    var m = Put(utils[i], Best(utils[i], "sb"));
                    if (pvp && i == utils.Count - 1 && utils.Count > 1) Eng(m, "ShieldBooster_Resistive", "special_shieldbooster_kinetic");
                    else Eng(m, "ShieldBooster_HeavyDuty", "special_shieldbooster_chunky");
                }
            }

            private Mount Utility(SlotDef slot, string group) => Put(slot, Candidates(slot, group).OrderBy(m => RatingRank(m.Rating)).FirstOrDefault());

            private void Docking()
            {
                var ones = FreeInternals().Where(s => s.Size == 1).ToList();
                if (ones.Count > 0) Put(ones[0], Candidates(ones[0], "dc").FirstOrDefault(m => m.Variant == "Advanced Docking Computer") ?? Candidates(ones[0], "dc").FirstOrDefault());
                if (ones.Count > 1) Put(ones[1], Candidates(ones[1], "sua").FirstOrDefault());
            }

            // ------------------------------------------------------------ role layouts

            private void Exploration()
            {
                Largest("fs");
                var shield = ShieldFit("DECBA");
                Eng(shield, "ShieldGenerator_Optimised", "special_shield_regenerative");
                AtLeast("gfsb", 5, null, 5);
                AtLeast("am", 3);
                AtLeast("pv", 2);
                var ones = FreeInternals().Where(s => s.Size >= 1).OrderBy(s => s.Size).ToList();
                if (ones.Count > 0) Put(ones[0], Candidates(ones[0], "ss").FirstOrDefault());
                var u = Utilities();
                if (u.Count > 0) Utility(u[0], "hs");
                foreach (var slot in u.Skip(1).Take(ship.Size >= 2 ? 2 : 1)) Put(slot, Best(slot, "sb"));
                notes.Add("Exploration: leave the remaining slots empty, every tonne costs jump range.");
            }

            /// <summary>Exploration: the lightest power plant, thrusters, distributor, life support and sensors that still do the job.</summary>
            private void Lighten()
            {
                ModuleDef Lightest(string g, Func<ModuleDef, bool> ok)
                {
                    var slot = StandardSlot(g);
                    return Candidates(slot, g).Where(ok).OrderBy(m => m["mass"]).ThenBy(m => RatingRank(m.Rating)).FirstOrDefault();
                }

                void Swap(string g, ModuleDef m)
                {
                    if (m == null) return;
                    var cur = StandardMount(g);
                    var mount = Put(StandardSlot(g), m);
                    if (cur == null) return;
                    // keep the planned engineering, so the checks below see the engineered values
                    mount.Blueprint = cur.Blueprint;
                    mount.Grade = cur.Grade;
                    mount.Roll = cur.Roll;
                    mount.Special = cur.Special;
                }

                double EngValue(string g, ModuleDef m, string attr)
                {
                    var cur = StandardMount(g);
                    var probe = new Mount { Module = m, Blueprint = cur?.Blueprint, Grade = cur?.Grade ?? 5, Roll = cur?.Roll ?? 1, Special = cur?.Special };
                    return Engineering.Value(data, probe, attr);
                }

                Swap("ls", Lightest("ls", m => m.Rating == "D"));
                Swap("s", Lightest("s", m => m.Rating == "D"));
                Swap("pd", Lightest("pd", m => EngValue("pd", m, "engcap") >= ship.BoostEnergy));
                var st = ShipStats.Compute(build);
                // thrusters: keep 15% headroom over the ship's full mass so it still flies well
                Swap("t", Lightest("t", m => EngValue("t", m, "maxmass") >= (st.UnladenMass + st.FuelCapacity) * 1.15));
                st = ShipStats.Compute(build);
                // power plant: enough for everything with 10% spare (retracted, nothing is deployed on an explorer)
                var need = st.PowerRetracted * 1.1;
                var pp = Lightest("pp", m => EngValue("pp", m, "pgen") >= need);
                if (pp == null && eng && StandardMount("pp") is Mount cur)
                {
                    // a small power plant slot: Overcharged instead of Low Emissions for the extra power
                    cur.Blueprint = "PowerPlant_Boosted";
                    pp = Lightest("pp", m => EngValue("pp", m, "pgen") >= need);
                }

                Swap("pp", pp ?? Best(StandardSlot("pp"), "pp"));

                StepDown();
            }

            /// <summary>Power plant still short: step the AFMU and fuel scoop down a rating at a time (slower scooping, same slot).</summary>
            private void StepDown()
            {
                foreach (var g in new[] { "am", "fs" })
                {
                    var kv = build.Fitted.FirstOrDefault(x => x.Value.Module.Group == g);
                    if (kv.Value == null) continue;
                    var slot = kv.Key;
                    foreach (var lower in Candidates(slot, g).Where(m => m.Class == kv.Value.Module.Class).OrderBy(m => RatingRank(m.Rating)))
                    {
                        var st = ShipStats.Compute(build);
                        if (st.PowerRetracted <= st.PowerGenerated) return;
                        if (RatingRank(lower.Rating) <= RatingRank(build[slot].Module.Rating)) continue;
                        Put(slot, lower);
                        if (g == "fs") notes.Add($"Fuel scoop rated {lower.Rating} so the power plant can run it.");
                    }
                }
            }

            private void Trade()
            {
                var shield = ShieldFit("ABCDE");
                Eng(shield, "ShieldGenerator_Reinforced", "special_shield_regenerative");
                Fill(MaxCargo);
                Boosters();
            }

            private void Passengers(bool luxury)
            {
                var shield = ShieldFit("ABCDE");
                Eng(shield, "ShieldGenerator_Reinforced", "special_shield_regenerative");
                var free = FreeInternals();
                var scoopSize = Math.Min(free.Count > 0 ? free[0].Size : 0, 4);
                if (scoopSize > 0) AtLeast("fs", scoopSize);
                Docking();
                var order = luxury ? new[] { "pcq", "pcm", "pcimkii", "pci", "pcemkii", "pce" } : new[] { "pcemkii", "pce", "pcimkii", "pci" };
                var usedLuxury = false;
                Fill(s =>
                {
                    foreach (var g in order)
                    {
                        var m = Candidates(s, g).OrderByDescending(x => x["passengers"]).FirstOrDefault();
                        if (m == null) continue;
                        if (g == "pcq") usedLuxury = true;
                        return m;
                    }

                    return null;
                });
                if (luxury && !usedLuxury) notes.Add($"The {ship.Name} can't fit luxury cabins (only the Beluga, Orca and Dolphin can): first class cabins instead.");
                Boosters();
            }

            private void Mining(string type)
            {
                var hps = Hardpoints();
                switch (type)
                {
                    case "laser":
                        foreach (var h in hps) Put(h, Best(h, "ml", null, "FT"));
                        break;
                    case "core":
                    {
                        var seismic = 0;
                        var abrasion = 0;
                        foreach (var h in hps)
                        {
                            ModuleDef m = null;
                            if (seismic < (hps.Count >= 4 ? 2 : 1)) m = Best(h, "scl", null, "FT");
                            if (m != null) seismic++;
                            else if (abrasion < 2 && (m = Best(h, "abl", null, "FT")) != null) abrasion++;
                            Put(h, m);
                        }

                        if (seismic == 0) notes.Add($"The {ship.Name} has no medium hardpoint for a seismic charge launcher: it can't crack cores.");
                        break;
                    }
                    case "surface":
                        foreach (var h in hps) Put(h, Best(h, "abl", null, "FT"));
                        break;
                    case "sub":
                    {
                        var missiles = 0;
                        foreach (var h in hps)
                        {
                            ModuleDef m = null;
                            if (missiles < 2) m = Best(h, "sdm", null, "FT");
                            if (m != null) missiles++;
                            else m = Best(h, "abl", null, "FT");
                            Put(h, m);
                        }

                        break;
                    }
                }

                // the smallest slots that do the job, so the big ones are left for cargo
                if (type != "core") AtLeast("rf", 4, "ABCDE", 4);
                var shield = ShieldFit("ABCDE");
                Eng(shield, "ShieldGenerator_Reinforced", "special_shield_regenerative");
                AtLeast("pc", 3);
                // limpets: Type-11 style dedicated limpet slots take them first
                var limpetSlot = FreeInternals().FirstOrDefault(s => s.Name == "Limpets");
                if (limpetSlot != null) Put(limpetSlot, Best(limpetSlot, "cc"));
                else AtLeast("cc", 5);
                if (FreeInternals().Count >= 6) AtLeast("cc", 5);
                Fill(s => s.Name == "Limpets" ? Best(s, "cc") : MaxCargo(s));

                var u = Utilities();
                if (type == "core" && u.Count > 0)
                {
                    Utility(u[0], "pwa");
                    Boosters(1);
                }
                else Boosters();
            }

            private void Combat(bool pvp)
            {
                var hps = Hardpoints();
                var lasers = 0;
                var pas = 0;
                var rails = 0;
                var mcs = 0;
                for (var i = 0; i < hps.Count; i++)
                {
                    var h = hps[i];
                    Mount m;
                    if (pvp)
                    {
                        if (h.Size >= 3 && (m = Put(h, Best(h, "pa", null, "F"))) != null)
                        {
                            Eng(m, "Weapon_Efficient", pas++ == 1 ? "special_lock_breaker" : "special_dispersal_field");
                            continue;
                        }

                        m = Put(h, Best(h, "rg", null, "F")) ?? Put(h, Best(h, "mc", null, "GF"));
                        if (m?.Module.Group == "rg") Eng(m, "Weapon_LongRange", rails++ == 0 ? "special_feedback_cascade_cooled" : "special_super_penetrator_cooled");
                        else Eng(m, "MC_Overcharged", "special_auto_loader");
                        continue;
                    }

                    // PvE: lasers for shields, multi-cannons for hull, alternating from the biggest hardpoint down
                    if (i % 2 == 0 && (m = Put(h, Best(h, "bl", null, "GTF"))) != null)
                    {
                        Eng(m, "Weapon_Efficient", "special_thermal_vent");
                        lasers++;
                        continue;
                    }

                    m = Put(h, Best(h, "mc", null, "GTF"));
                    Eng(m, "MC_Overcharged", mcs++ == 0 ? "special_corrosive_shell" : "special_auto_loader");
                }

                // utilities
                var u = Utilities();
                var skip = 0;
                if (pvp && u.Count >= 3)
                {
                    Utility(u[0], "ch");
                    skip = 1;
                    if (u.Count >= 4)
                    {
                        Utility(u[1], "hs");
                        skip = 2;
                    }
                }

                Boosters(skip, pvp);

                // internals: biggest shield, cell banks, then reinforcements
                var shield = Largest("sg", "ABCDE");
                if (pvp) Eng(shield, "ShieldGenerator_Thermic", "special_shield_health");
                else Eng(shield, "ShieldGenerator_Thermic", "special_shield_regenerative");
                for (var i = 0; i < (pvp ? 2 : 1); i++)
                {
                    var scb = Largest("scb", "ABCDE");
                    Eng(scb, "ShieldCellBank_Specialised", "special_shieldcell_oversized");
                }

                var mrp = AtLeast("mrp", 3, "ABCDE", 5);
                Fill(s => Best(s, "hr", "DE"));
                foreach (var kv in build.Fitted.Where(kv => kv.Value.Module.Group == "hr")) Eng(kv.Value, "HullReinforcement_HeavyDuty", "special_hullreinforcement_chunky");
                if (!pvp) notes.Add("PvE: swap a hull reinforcement for an FSD interdictor or a kill warrant scanner if you hunt wanted ships.");
            }

            // ------------------------------------------------------------ power

            /// <summary>
            /// Keep the build inside the power plant's output: lighter support modules and shield cell banks off first.
            /// Only the retracted draw has to fit (that's what keeps the ship flying); a deployed overload is left to
            /// module priorities in game, as most builds do.
            /// </summary>
            private void FixPower()
            {
                bool Over(bool deployed)
                {
                    var st = ShipStats.Compute(build);
                    return (deployed ? st.PowerDeployed : st.PowerRetracted) > st.PowerGenerated + 1e-6;
                }

                if (!Over(true)) return;

                foreach (var g in new[] { "s", "ls" })
                {
                    if (!Over(true)) return;
                    var slot = StandardSlot(g);
                    var cur = build[slot];
                    var d = Best(slot, g, "DECBA");
                    if (cur == null || d == null || d == cur.Module) continue;
                    var m = Put(slot, d);
                    m.Blueprint = cur.Blueprint;
                    m.Grade = cur.Grade;
                    m.Roll = cur.Roll;
                    m.Special = cur.Special;
                }

                foreach (var kv in build.Fitted.Where(kv => kv.Value.Module.Group == "scb").Reverse().ToList())
                {
                    if (!Over(true)) break;
                    kv.Value.Enabled = false;
                    notes.Add("Shield cell banks are planned powered off: give them a low priority in game and switch them on when you need them.");
                }

                foreach (var kv in build.Fitted.Where(kv => kv.Value.Module.Group == "sb").Skip(role == "explore" ? 0 : 1).Reverse().ToList())
                {
                    if (!Over(false)) break;
                    build.Mounts.Remove(kv.Key.Id);
                    notes.Add("Removed a shield booster: the power plant can't run them all.");
                }

                if (Over(false)) StepDown();
                if (Over(true))
                {
                    var st = ShipStats.Compute(build);
                    notes.Add($"With hardpoints deployed it draws {st.PowerDeployed:0.0} of {st.PowerGenerated:0.0} MW: set module priorities in game" +
                              (eng ? "." : ", or use the engineered version (Overcharged power plant)."));
                }
            }
        }
    }
}
