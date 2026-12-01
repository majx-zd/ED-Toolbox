using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>A Thargoid Titan (Maelstrom) of the second Thargoid war.</summary>
    public class Titan
    {
        public string Name { get; set; }
        public string System { get; set; }
        public double[] Pos { get; set; }
        public string Arrived { get; set; }
        public string Destroyed { get; set; }
        public string Note { get; set; }
    }

    /// <summary>
    /// Thargoid war states (journal FSDJump / Location "ThargoidWar.CurrentState") and the eight Titans.
    /// Titan systems and dates: Elite Dangerous wiki (Thargoid Titan / Maelstrom articles); coordinates: Spansh.
    /// </summary>
    public static class ThargoidWar
    {
        public static readonly Titan[] Titans =
        {
            new Titan { Name = "Taranis", System = "Hyades Sector FB-N b7-6", Pos = new[] { 88.4375, -74.90625, -122.0 }, Arrived = "29 Nov 3308", Destroyed = "2 Mar 3310", Note = "The first Titan to arrive and the first destroyed. Its wreck's drive parts led to the SCO frame shift drive." },
            new Titan { Name = "Indra", System = "HIP 20567", Pos = new[] { -2.8125, -63.8125, -162.4375 }, Arrived = "1 Dec 3308", Destroyed = "9 Jul 3310" },
            new Titan { Name = "Leigong", System = "HIP 8887", Pos = new[] { -66.4375, -144.40625, -106.28125 }, Arrived = "1 Dec 3308", Destroyed = "17 Mar 3310" },
            new Titan { Name = "Cocijo", System = "Sol", Pos = new[] { 0.0, 0.0, 0.0 }, Arrived = "8 Dec 3308", Destroyed = "18 Dec 3310", Note = "Arrived in Col 285 Sector BA-P c6-18, then jumped to Sol on 5 Dec 3310 and was destroyed over Earth: the end of the war." },
            new Titan { Name = "Oya", System = "Cephei Sector BV-Y b4", Pos = new[] { -97.8125, 44.3125, -83.84375 }, Arrived = "8 Dec 3308", Destroyed = "21 Mar 3310" },
            new Titan { Name = "Thor", System = "Col 285 Sector IG-O c6-5", Pos = new[] { 125.5, -169.75, -97.125 }, Arrived = "15 Dec 3308", Destroyed = "18 Aug 3310" },
            new Titan { Name = "Raijin", System = "Pegasi Sector IH-U b3-3", Pos = new[] { -147.5625, -61.78125, -27.5 }, Arrived = "15 Dec 3308", Destroyed = "24 Oct 3310" },
            new Titan { Name = "Hadad", System = "HIP 30377", Pos = new[] { 178.78125, -81.71875, -47.9375 }, Arrived = "15 Dec 3308", Destroyed = "26 May 3310" }
        };

        /// <summary>Cocijo's first home before it jumped to Sol.</summary>
        public static readonly (string System, double[] Pos) CocijoOrigin = ("Col 285 Sector BA-P c6-18", new[] { 157.28125, 14.96875, -103.875 });

        /// <summary>The war states in the order of the legend: journal key and display name.</summary>
        public static readonly (string Key, string Name, string Meaning)[] States =
        {
            ("Thargoid_Probing", "Alert", "Thargoids are scouting the system: an invasion may follow"),
            ("Thargoid_Harvest", "Invasion", "Under attack: stations damaged or under siege"),
            ("Thargoid_Controlled", "Controlled", "Held by the Thargoids"),
            ("Thargoid_Stronghold", "Titan / Maelstrom", "A Titan's own system"),
            ("Thargoid_Recovery", "Recovery", "Liberated, rebuilding")
        };

        public static bool IsWarState(string state) => !string.IsNullOrWhiteSpace(state) && Key(state) != null;

        /// <summary>Normalises "Thargoid_Probing", "Thargoid Probing", "Probing", "Alert"… to the journal key.</summary>
        public static string Key(string state)
        {
            if (string.IsNullOrWhiteSpace(state)) return null;
            var s = state.Replace(" ", "_").Trim();
            foreach (var st in States)
            {
                if (string.Equals(st.Key, s, StringComparison.OrdinalIgnoreCase) || string.Equals(st.Key.Substring(9), s, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(st.Name, state.Trim(), StringComparison.OrdinalIgnoreCase)) return st.Key;
            }

            if (s.IndexOf("Titan", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Maelstrom", StringComparison.OrdinalIgnoreCase) >= 0) return "Thargoid_Stronghold";
            return null;
        }

        public static string Pretty(string state)
        {
            var k = Key(state);
            return k == null ? state : States.First(s => s.Key == k).Name;
        }

        /// <summary>Values to send to Spansh's thargoid_war_state filter (both spellings, since its format isn't documented).</summary>
        public static IEnumerable<string> SpanshValues() => States.SelectMany(s => new[] { s.Key, s.Key.Replace("_", " ") }).Concat(new[] { "Thargoid_Titan", "Thargoid Titan" });
    }
}
