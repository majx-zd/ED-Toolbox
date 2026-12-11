using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>A module fitted in a slot, with its planned engineering.</summary>
    public class Mount
    {
        public ModuleDef Module;
        public string Blueprint;   // blueprint key, null = none
        public int Grade = 5;
        public double Roll = 1.0;  // 0 = worst roll of the grade, 1 = best
        public string Special;     // experimental key, null = none
        public bool Enabled = true;

        public Mount Clone() => (Mount)MemberwiseClone();
    }

    public class Build
    {
        public OutfittingData Data { get; }
        public ShipDef Ship { get; }
        public string Name { get; set; }
        public Dictionary<string, Mount> Mounts { get; } = new Dictionary<string, Mount>(); // slot id -> mount

        /// <summary>Fuel and cargo actually carried, for the "current" figures (null = full).</summary>
        public double? FuelCarried { get; set; }
        public double? CargoCarried { get; set; }

        public event Action Changed;

        public Build(OutfittingData data, ShipDef ship, bool stock = true)
        {
            Data = data;
            Ship = ship;
            Name = ship.Name;
            if (stock) LoadStock();
        }

        public void RaiseChanged() => Changed?.Invoke();

        public Mount this[SlotDef slot] => Mounts.TryGetValue(slot.Id, out var m) ? m : null;

        public void LoadStock()
        {
            Mounts.Clear();
            var armour = Ship.Slots.First(s => s.Category == SlotCategory.Armour);
            Mounts[armour.Id] = new Mount { Module = Ship.Bulkheads.First() };

            foreach (var kv in Ship.Defaults)
            {
                var slot = Ship.Slots.FirstOrDefault(s => s.Id == kv.Key);
                if (slot == null) continue;
                var module = Resolve(slot, kv.Value);
                if (module != null && Data.CanFit(Ship, slot, module))
                {
                    Mounts[slot.Id] = new Mount { Module = module };
                }
            }
        }

        private ModuleDef Resolve(SlotDef slot, string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            var m = Regex.Match(value, "^([0-8])([A-I])$");
            if (slot.Category == SlotCategory.Standard && m.Success)
            {
                var cls = int.Parse(m.Groups[1].Value);
                var rating = m.Groups[2].Value;
                return Data.Modules.FirstOrDefault(x => x.Group == slot.StandardGroup && x.Class == cls && x.Rating == rating && !x.PreEngineered && string.IsNullOrEmpty(x.Variant))
                       ?? Data.Modules.FirstOrDefault(x => x.Group == slot.StandardGroup && x.Class == cls && x.Rating == rating);
            }

            if (Data.ModulesById.TryGetValue(value, out var module)) return module;
            // stock loadouts use coriolis ids, which are only unique within a module group
            return Data.Modules.FirstOrDefault(x => x.RawId == value && Data.CanFit(Ship, slot, x));
        }

        public bool Fit(SlotDef slot, ModuleDef module)
        {
            if (module == null)
            {
                if (slot.Category == SlotCategory.Armour) return false;
                Mounts.Remove(slot.Id);
                RaiseChanged();
                return true;
            }

            if (!Data.CanFit(Ship, slot, module)) return false;

            var previous = this[slot];
            var mount = new Mount { Module = module };
            // keep the planned engineering when swapping for a module of the same type
            if (previous != null && previous.Module.Group == module.Group)
            {
                mount.Blueprint = previous.Blueprint;
                mount.Grade = previous.Grade;
                mount.Roll = previous.Roll;
                mount.Special = previous.Special;
                mount.Enabled = previous.Enabled;
            }

            Mounts[slot.Id] = mount;
            RaiseChanged();
            return true;
        }

        /// <summary>Value of an attribute of a fitted module after engineering.</summary>
        public double Value(Mount mount, string attr)
        {
            if (mount == null) return 0;
            return Engineering.Value(Data, mount, attr);
        }

        public IEnumerable<KeyValuePair<SlotDef, Mount>> Fitted =>
            Ship.Slots.Where(s => Mounts.ContainsKey(s.Id)).Select(s => new KeyValuePair<SlotDef, Mount>(s, Mounts[s.Id]));

        public Mount Standard(string group) => Fitted.FirstOrDefault(kv => kv.Key.Category == SlotCategory.Standard && kv.Key.StandardGroup == group).Value;

        public Build Clone(string name = null)
        {
            var b = new Build(Data, Ship, false) { Name = name ?? Name, FuelCarried = FuelCarried, CargoCarried = CargoCarried };
            foreach (var kv in Mounts) b.Mounts[kv.Key] = kv.Value.Clone();
            return b;
        }
    }

    public static class Engineering
    {
        // attributes whose whole curve moves with the engineered optimal value
        private static readonly Dictionary<string, string> follows = new Dictionary<string, string>
        {
            ["minmul"] = "optmul", ["maxmul"] = "optmul",
            ["minmulspeed"] = "optmul", ["optmulspeed"] = "optmul", ["maxmulspeed"] = "optmul",
            ["minmass"] = "optmass", ["maxmass"] = "optmass",
            ["fireint"] = "rof" // rate-of-fire modifiers act on the fire interval (negative = faster)
        };

        public static BlueprintGrade Grade(OutfittingData data, Mount mount)
        {
            if (mount?.Blueprint == null || !data.Blueprints.TryGetValue(mount.Blueprint, out var bp)) return null;
            if (bp.Grades.TryGetValue(mount.Grade, out var g)) return g;
            return bp.Grades.Count > 0 ? bp.Grades[bp.MaxGrade] : null;
        }

        /// <summary>Blueprint modifier for an attribute at the mount's grade and roll (e.g. 0.55 = +55%).</summary>
        public static double? BlueprintModifier(OutfittingData data, Mount mount, string attr)
        {
            var grade = Grade(data, mount);
            if (grade == null || !grade.Features.TryGetValue(attr, out var range)) return null;
            var roll = Math.Max(0, Math.Min(1, mount.Roll));
            return range[0] + (range[1] - range[0]) * roll;
        }

        public static double? SpecialModifier(OutfittingData data, Mount mount, string attr)
        {
            if (mount?.Special == null || !data.Specials.TryGetValue(mount.Special, out var sp)) return null;
            if (!sp.Actions.TryGetValue(attr, out var v)) return null;
            // experimentals list resistance changes in percent ("explres": 8 = +8 %), blueprints as fractions
            return attr.EndsWith("res") ? v / 100 : v;
        }

        public static double Value(OutfittingData data, Mount mount, string attr)
        {
            var baseValue = mount.Module[attr];
            if (mount.Blueprint == null && mount.Special == null) return baseValue;

            var modAttr = follows.TryGetValue(attr, out var driver) ? driver : attr;
            var bp = BlueprintModifier(data, mount, modAttr);
            var sp = SpecialModifier(data, mount, modAttr);
            if (bp == null && sp == null) return baseValue;

            data.Attributes.TryGetValue(modAttr, out var def);
            var method = def?.Method ?? "multiplicative";
            var type = def?.Type ?? "percentage";

            if (method == "overwrite")
            {
                return sp ?? bp ?? baseValue;
            }

            if (method == "additive")
            {
                if (type == "percentage")
                {
                    // resistances: modifiers act on the damage taken, i.e. (1 - res)
                    var res = baseValue;
                    if (bp != null) res = 1 - (1 - res) * (1 - bp.Value);
                    if (sp != null) res = 1 - (1 - res) * (1 - sp.Value);
                    return res;
                }

                return baseValue + (bp ?? 0) + (sp ?? 0);
            }

            // multiplicative percentage: blueprint and experimental compound
            var value = baseValue;
            if (bp != null) value *= 1 + bp.Value;
            if (sp != null) value *= 1 + sp.Value;
            return value;
        }

        /// <summary>All attributes affected by the mount's blueprint/experimental.</summary>
        public static IEnumerable<string> ModifiedAttributes(OutfittingData data, Mount mount)
        {
            var set = new HashSet<string>();
            var g = Grade(data, mount);
            if (g != null) set.UnionWith(g.Features.Keys);
            if (mount.Special != null && data.Specials.TryGetValue(mount.Special, out var sp)) set.UnionWith(sp.Actions.Keys);
            return set;
        }

        public static IEnumerable<BlueprintDef> BlueprintsFor(OutfittingData data, ModuleDef module)
        {
            if (module?.GroupDef == null) return Enumerable.Empty<BlueprintDef>();
            return module.GroupDef.Blueprints.Where(data.Blueprints.ContainsKey).Select(k => data.Blueprints[k]).OrderBy(b => b.Name);
        }

        public static IEnumerable<SpecialDef> SpecialsFor(OutfittingData data, ModuleDef module)
        {
            if (module?.GroupDef == null) return Enumerable.Empty<SpecialDef>();
            return module.GroupDef.Specials.Where(data.Specials.ContainsKey).Select(k => data.Specials[k]).OrderBy(s => s.Name);
        }
    }
}
