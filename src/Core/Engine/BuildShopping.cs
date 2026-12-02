using System;
using System.Collections.Generic;
using System.Linq;
using EDEngineer.Models;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// Maps the engineering planned on an outfitting build (coriolis blueprint / experimental keys) to the
    /// engineering blueprints of the Engineering page, so a build can be put on the shopping list.
    /// </summary>
    public static class BuildShopping
    {
        private static readonly Dictionary<string, string> types = new Dictionary<string, string>
        {
            ["pp"] = "Power Plant", ["t"] = "Thrusters", ["fsd"] = "Frame Shift Drive", ["ls"] = "Life Support", ["pd"] = "Power Distributor",
            ["s"] = "Sensors", ["bh"] = "Armour", ["pl"] = "Pulse Laser", ["ul"] = "Burst Laser", ["bl"] = "Beam Laser", ["mc"] = "Multi-cannon",
            ["advmc"] = "Multi-cannon", ["c"] = "Cannon", ["fc"] = "Fragment Cannon", ["rg"] = "Rail Gun", ["pa"] = "Plasma Accelerator",
            ["mr"] = "Missile Rack", ["amr"] = "Missile Rack", ["tp"] = "Torpedo Pylon", ["nl"] = "Mine Launcher", ["sb"] = "Shield Booster",
            ["ch"] = "Chaff Launcher", ["hs"] = "Heat Sink Launcher", ["ec"] = "Electronic Countermeasure", ["po"] = "Point Defence",
            ["cs"] = "Manifest Scanner", ["ws"] = "Wake Scanner", ["kw"] = "Kill Warrant Scanner", ["sg"] = "Shield Generator",
            ["bsg"] = "Shield Generator", ["psg"] = "Shield Generator", ["scb"] = "Shield Cell Bank", ["hr"] = "Hull Reinforcement Package",
            ["am"] = "Auto Field-Maintenance Unit", ["fi"] = "Frame Shift Drive Interdictor", ["fs"] = "Fuel Scoop", ["rf"] = "Refinery",
            ["pc"] = "Prospector Limpet Controller", ["cc"] = "Collector Limpet Controller", ["fx"] = "Fuel Transfer Limpet Controller",
            ["hb"] = "Hatch Breaker Limpet Controller", ["ss"] = "Surface Scanner"
        };

        private static string Norm(string s)
        {
            var n = new string((s ?? "").ToLowerInvariant().Where(char.IsLetter).ToArray());
            return n.EndsWith("s") ? n.Substring(0, n.Length - 1) : n;
        }

        private static IEnumerable<string> Words(string s) =>
            (s ?? "").ToLowerInvariant().Split(new[] { ' ', ',', '-', '(', ')' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimEnd('s'));

        /// <summary>The Engineering page blueprint for a module type + blueprint / experimental name (grade null = experimental).</summary>
        public static Blueprint Find(IEnumerable<Blueprint> all, string group, string name, int? grade)
        {
            if (!types.TryGetValue(group, out var type)) return null;
            var candidates = all.Where(b => b.Type == type && b.Grade == grade).ToList();
            var n = Norm(name);
            var hit = candidates.FirstOrDefault(b => Norm(b.BlueprintName) == n)
                      ?? candidates.Where(b => Norm(b.BlueprintName).Contains(n)).OrderBy(b => b.BlueprintName.Length).FirstOrDefault();
            if (hit != null) return hit;
            var words = Words(name).ToList();
            return candidates.Where(b => words.All(w => Words(b.BlueprintName).Contains(w))).OrderBy(b => b.BlueprintName.Length).FirstOrDefault();
        }

        /// <summary>Blueprints for the build's planned engineering: one roll of each grade up to the planned grade, plus experimentals.</summary>
        public static List<Blueprint> Blueprints(Build build, IEnumerable<Blueprint> all, List<string> missing = null)
        {
            var list = all.ToList();
            var result = new List<Blueprint>();
            foreach (var kv in build.Fitted)
            {
                var m = kv.Value;
                var group = m.Module.Group;
                if (m.Blueprint != null && build.Data.Blueprints.TryGetValue(m.Blueprint, out var bp))
                {
                    foreach (var g in bp.Grades.Keys.Where(g => g <= m.Grade))
                    {
                        var b = Find(list, group, bp.Name, g);
                        if (b != null) result.Add(b);
                        else missing?.Add($"{m.Module.GroupDef?.Name ?? group} {bp.Name} G{g}");
                    }
                }

                if (m.Special != null && build.Data.Specials.TryGetValue(m.Special, out var sp))
                {
                    var b = Find(list, group, sp.Name.Replace("(Legacy)", "").Trim(), null);
                    if (b != null) result.Add(b);
                    else missing?.Add($"{m.Module.GroupDef?.Name ?? group} {sp.Name}");
                }
            }

            return result;
        }
    }
}
