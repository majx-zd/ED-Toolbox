using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class PowerInfo
    {
        public string Name { get; set; }
        public string Short { get; set; }
        public string Superpower { get; set; }
        public string Hq { get; set; }
        public uint Color { get; set; }
        public string[] Perks { get; set; }
        public string[] Modules { get; set; }
    }

    public class PowerRank
    {
        public int Rank { get; set; }
        public long Merits { get; set; }
        public string Reward { get; set; }
        public string Kind { get; set; } // decal, perk, module, package
    }

    /// <summary>
    /// Powerplay 2.0: the twelve powers with their perks (full values at top rank) and module unlock order, merits per
    /// rank, and the rank reward list. Felicia Winters' list is the published one; for the others the module slots
    /// follow the same ranks and the perk steps in between are shown as "perk upgrade or care package".
    /// </summary>
    public static class PowerplayData
    {
        private const string RebuyOther = "−100% rebuy when killed by a ship pledged to another power, in territory your power doesn't control";
        private const string RebuyOwn = "−100% rebuy when killed in your power's territory";

        public static readonly List<PowerInfo> Powers = new List<PowerInfo>
        {
            new PowerInfo { Name = "Aisling Duval", Short = "Aisling", Superpower = "Empire", Hq = "Cubeo", Color = 0xFF38BDF8,
                Perks = new[] { RebuyOther, RebuyOwn, "+100% minor faction reputation gain in power territory", "+200% Search and Rescue payout in power territory" },
                Modules = new[] { "Prismatic Shield Generator", "Imperial Hammer Rail Gun", "Advanced Plasma Accelerator", "Mining Lance Beam Laser", "Retributor Beam Laser", "Concord Cannon", "Pack-Hound Missile Rack", "Rocket Propelled Containment Missile", "Enforcer Cannon", "Pulse Disruptor Laser", "Pacifier Frag-Cannon", "Cytoscrambler Burst Laser" } },
            new PowerInfo { Name = "Arissa Lavigny-Duval", Short = "ALD", Superpower = "Empire", Hq = "Kamadhenu", Color = 0xFF8B5CF6,
                Perks = new[] { RebuyOther, RebuyOwn, "+100% bounty payout in power territory", "−30% weapon module cost in power territory" },
                Modules = new[] { "Imperial Hammer Rail Gun", "Advanced Plasma Accelerator", "Mining Lance Beam Laser", "Prismatic Shield Generator", "Enforcer Cannon", "Pack-Hound Missile Rack", "Retributor Beam Laser", "Concord Cannon", "Rocket Propelled Containment Missile", "Cytoscrambler Burst Laser", "Pulse Disruptor Laser", "Pacifier Frag-Cannon" } },
            new PowerInfo { Name = "Archon Delaine", Short = "Delaine", Superpower = "Independent", Hq = "Harma", Color = 0xFFEF4444,
                Perks = new[] { RebuyOther, RebuyOwn, "+30% black market profits in power territory", "−100% value of bounties placed on you in power territory" },
                Modules = new[] { "Cytoscrambler Burst Laser", "Rocket Propelled Containment Missile", "Pacifier Frag-Cannon", "Pulse Disruptor Laser", "Advanced Plasma Accelerator", "Pack-Hound Missile Rack", "Mining Lance Beam Laser", "Enforcer Cannon", "Prismatic Shield Generator", "Concord Cannon", "Imperial Hammer Rail Gun", "Retributor Beam Laser" } },
            new PowerInfo { Name = "Denton Patreus", Short = "Patreus", Superpower = "Empire", Hq = "Eotienses", Color = 0xFFF59E0B,
                Perks = new[] { RebuyOther, RebuyOwn, "+80% bounty payout in power territory", "−90% rearm prices in power territory", "−40% weapon module cost in power territory" },
                Modules = new[] { "Advanced Plasma Accelerator", "Mining Lance Beam Laser", "Imperial Hammer Rail Gun", "Prismatic Shield Generator", "Pack-Hound Missile Rack", "Rocket Propelled Containment Missile", "Retributor Beam Laser", "Enforcer Cannon", "Concord Cannon", "Pacifier Frag-Cannon", "Pulse Disruptor Laser", "Cytoscrambler Burst Laser" } },
            new PowerInfo { Name = "Edmund Mahon", Short = "Mahon", Superpower = "Alliance", Hq = "Gateway", Color = 0xFF22C55E,
                Perks = new[] { RebuyOther, RebuyOwn, "+100% minor faction reputation gain in power territory", "+50% trade bonds for rare goods sales in power territory", "+25% trade bonds on sales in power territory" },
                Modules = new[] { "Retributor Beam Laser", "Concord Cannon", "Pack-Hound Missile Rack", "Enforcer Cannon", "Prismatic Shield Generator", "Rocket Propelled Containment Missile", "Pulse Disruptor Laser", "Advanced Plasma Accelerator", "Mining Lance Beam Laser", "Imperial Hammer Rail Gun", "Pacifier Frag-Cannon", "Cytoscrambler Burst Laser" } },
            new PowerInfo { Name = "Felicia Winters", Short = "Winters", Superpower = "Federation", Hq = "Rhea", Color = 0xFFF97316,
                Perks = new[] { RebuyOther, RebuyOwn, "+60% food and medicine profits in power territory", "+100% minor faction reputation gain in power territory", "+100% salvage profits in power territory" },
                Modules = new[] { "Pulse Disruptor Laser", "Pacifier Frag-Cannon", "Retributor Beam Laser", "Concord Cannon", "Prismatic Shield Generator", "Pack-Hound Missile Rack", "Rocket Propelled Containment Missile", "Enforcer Cannon", "Advanced Plasma Accelerator", "Imperial Hammer Rail Gun", "Mining Lance Beam Laser", "Cytoscrambler Burst Laser" } },
            new PowerInfo { Name = "Jerome Archer", Short = "Archer", Superpower = "Federation", Hq = "Nanomam", Color = 0xFFDC2626,
                Perks = new[] { RebuyOther, RebuyOwn, "+100% bounty payout in power territory", "−30% weapon module cost in power territory" },
                Modules = new[] { "Pacifier Frag-Cannon", "Pulse Disruptor Laser", "Rocket Propelled Containment Missile", "Enforcer Cannon", "Pack-Hound Missile Rack", "Concord Cannon", "Advanced Plasma Accelerator", "Cytoscrambler Burst Laser", "Prismatic Shield Generator", "Imperial Hammer Rail Gun", "Retributor Beam Laser", "Mining Lance Beam Laser" } },
            new PowerInfo { Name = "Li Yong-Rui", Short = "LYR", Superpower = "Independent", Hq = "Lembava", Color = 0xFF14B8A6,
                Perks = new[] { RebuyOther, RebuyOwn, "+210% exploration data sales in power territory", "−100% rearm, refuel and repair prices in power territory", "+25% trade bonds on sales in power territory" },
                Modules = new[] { "Pack-Hound Missile Rack", "Enforcer Cannon", "Retributor Beam Laser", "Concord Cannon", "Pulse Disruptor Laser", "Prismatic Shield Generator", "Rocket Propelled Containment Missile", "Imperial Hammer Rail Gun", "Mining Lance Beam Laser", "Cytoscrambler Burst Laser", "Pacifier Frag-Cannon", "Advanced Plasma Accelerator" } },
            new PowerInfo { Name = "Nakato Kaine", Short = "Kaine", Superpower = "Alliance", Hq = "Tionisla", Color = 0xFF84CC16,
                Perks = new[] { RebuyOther, RebuyOwn, "+50% mining commodity profits in power territory", "+150% minor faction reputation gain in power territory", "+120% Search and Rescue payout in power territory" },
                Modules = new[] { "Concord Cannon", "Retributor Beam Laser", "Pack-Hound Missile Rack", "Pulse Disruptor Laser", "Enforcer Cannon", "Rocket Propelled Containment Missile", "Prismatic Shield Generator", "Imperial Hammer Rail Gun", "Advanced Plasma Accelerator", "Pacifier Frag-Cannon", "Cytoscrambler Burst Laser", "Mining Lance Beam Laser" } },
            new PowerInfo { Name = "Pranav Antal", Short = "Antal", Superpower = "Independent", Hq = "Polevnic", Color = 0xFFEAB308,
                Perks = new[] { RebuyOther, RebuyOwn, "+150% minor faction reputation gain in power territory", "+50% organic data sales in power territory", "+50% technology commodity profits in power territory" },
                Modules = new[] { "Enforcer Cannon", "Pack-Hound Missile Rack", "Rocket Propelled Containment Missile", "Pulse Disruptor Laser", "Mining Lance Beam Laser", "Retributor Beam Laser", "Concord Cannon", "Cytoscrambler Burst Laser", "Pacifier Frag-Cannon", "Prismatic Shield Generator", "Imperial Hammer Rail Gun", "Advanced Plasma Accelerator" } },
            new PowerInfo { Name = "Yuri Grom", Short = "Grom", Superpower = "Independent", Hq = "Clayakarma", Color = 0xFFA3A3A3,
                Perks = new[] { RebuyOther, RebuyOwn, "+60% bounty payout in power territory", "+15% exploration data sales in power territory", "+15% trade bonds on sales in power territory", "−30% weapon module cost in power territory" },
                Modules = new[] { "Rocket Propelled Containment Missile", "Pack-Hound Missile Rack", "Advanced Plasma Accelerator", "Enforcer Cannon", "Pulse Disruptor Laser", "Prismatic Shield Generator", "Imperial Hammer Rail Gun", "Retributor Beam Laser", "Concord Cannon", "Mining Lance Beam Laser", "Cytoscrambler Burst Laser" } },
            new PowerInfo { Name = "Zemina Torval", Short = "Torval", Superpower = "Empire", Hq = "Synteini", Color = 0xFF3B82F6,
                Perks = new[] { RebuyOther, RebuyOwn, "+45% mining commodity profits in power territory", "+50% Imperial Slaves profits in power territory", "+20% trade bonds on sales in power territory" },
                Modules = new[] { "Mining Lance Beam Laser", "Advanced Plasma Accelerator", "Imperial Hammer Rail Gun", "Prismatic Shield Generator", "Rocket Propelled Containment Missile", "Pack-Hound Missile Rack", "Enforcer Cannon", "Pacifier Frag-Cannon", "Retributor Beam Laser", "Cytoscrambler Burst Laser", "Pulse Disruptor Laser", "Concord Cannon" } }
        };

        /// <summary>Ranks at which a power's modules unlock (published for Felicia Winters; same slots for every power).</summary>
        public static readonly int[] ModuleRanks = { 34, 39, 44, 50, 57, 63, 70, 76, 83, 88, 91, 97 };

        public const int MaxRank = 100;

        private static string Norm(string s) => new string((s ?? "").ToLowerInvariant().Where(char.IsLetter).ToArray());

        /// <summary>
        /// Finds a power by any spelling the game or the user uses: "Arissa Lavigny-Duval", "A. Lavigny-Duval",
        /// "Lavigny-Duval", "ALD", "Zachary Hudson" (now Jerome Archer)…
        /// </summary>
        public static PowerInfo Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var n = Norm(name);
            if (n == "zacharyhudson" || n == "hudson") n = "jeromearcher";
            var exact = Powers.FirstOrDefault(p => Norm(p.Name) == n || Norm(p.Short) == n);
            if (exact != null) return exact;

            // surname (+ first initial): "A. Lavigny-Duval" → Arissa Lavigny-Duval, never Aisling Duval
            var parts = name.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var last = Norm(parts.Last());
            var initial = parts.Length > 1 ? Norm(parts[0]).FirstOrDefault() : '\0';
            var bySurname = Powers.Where(p => Norm(p.Name.Split(' ').Last()) == last).ToList();
            if (bySurname.Count == 1) return bySurname[0];
            if (bySurname.Count > 1 && initial != '\0') return bySurname.FirstOrDefault(p => char.ToLowerInvariant(p.Name[0]) == initial) ?? bySurname[0];
            return null;
        }

        /// <summary>Merits needed for a rank: 0, 2,000, 5,000, 9,000, then +8,000 per rank.</summary>
        public static long MeritsFor(int rank)
        {
            if (rank <= 1) return 0;
            if (rank == 2) return 2000;
            if (rank == 3) return 5000;
            if (rank == 4) return 9000;
            return 8000L * rank - 25000;
        }

        public static int RankFor(long merits)
        {
            var r = 1;
            while (MeritsFor(r + 1) <= merits && r < 1000) r++;
            return r;
        }

        // Felicia Winters' published reward list (the perk steps differ per power, the shape is the same)
        private static readonly Dictionary<int, string> Winters = new Dictionary<int, string>
        {
            [1] = "Rank decal", [2] = "Rebuy in territory −20%", [5] = "Salvage +10%", [8] = "Rebuy in territory −40%", [11] = "Rebuy vs other powers −33%", [14] = "Salvage +20%",
            [17] = "Rebuy in territory −60%", [22] = "Salvage +33%", [24] = "Minor faction rep +20%", [27] = "Rebuy in territory −80%", [29] = "Rebuy vs other powers −66%", [32] = "Salvage +40%",
            [36] = "Rebuy in territory −100%", [42] = "Minor faction rep +40%", [48] = "Salvage +50%", [52] = "Minor faction rep +60%", [55] = "Salvage +60%", [60] = "Rebuy vs other powers −100%",
            [67] = "Salvage +70%", [73] = "Salvage +80%, food & medicine +20%", [78] = "Minor faction rep +80%", [86] = "Salvage +90%, food & medicine +40%", [94] = "Minor faction rep +100%", [100] = "Food & medicine +60%"
        };

        private static readonly int[] PerkRanks = { 2, 5, 8, 11, 14, 17, 22, 24, 27, 29, 32, 36, 42, 48, 52, 55, 60, 67, 73, 78, 86, 94, 100 };

        /// <summary>The power's top bounty payout perk in % (e.g. 100 for Arissa Lavigny-Duval), 0 when it has none.</summary>
        public static int BountyPerkMax(PowerInfo p)
        {
            foreach (var perk in p?.Perks ?? Array.Empty<string>())
            {
                if (perk.IndexOf("bounty payout", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var digits = new string(perk.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
                if (int.TryParse(digits, out var v)) return v;
            }

            return 0;
        }

        // share of a perk's full value by rank; Felicia Winters' published first perk (salvage) steps, used for every power
        private static readonly (int Rank, double Share)[] PerkSteps =
            { (5, 0.10), (14, 0.20), (22, 0.33), (32, 0.40), (48, 0.50), (55, 0.60), (67, 0.70), (73, 0.80), (86, 0.90), (100, 1.0) };

        /// <summary>
        /// Estimated bounty payout bonus in % at a rank (only in the power's territory). Frontier hasn't published the
        /// bounty perk steps, so this follows the shape of Felicia Winters' salvage perk: a guess, not a game value.
        /// </summary>
        public static int BountyBonusEstimate(PowerInfo p, int rank)
        {
            var max = BountyPerkMax(p);
            if (max == 0) return 0;
            var share = PerkSteps.Where(s => rank >= s.Rank).Select(s => s.Share).DefaultIfEmpty(0).Max();
            return (int)Math.Round(max * share);
        }

        public static List<PowerRank> Ranks(PowerInfo p)
        {
            var list = new List<PowerRank>();
            var winters = p?.Name == "Felicia Winters";
            for (var r = 1; r <= MaxRank; r++)
            {
                var slot = Array.IndexOf(ModuleRanks, r);
                PowerRank pr;
                if (r == 1) pr = new PowerRank { Reward = "Rank decal", Kind = "decal" };
                else if (slot >= 0 && p != null && slot < p.Modules.Length) pr = new PowerRank { Reward = p.Modules[slot], Kind = "module" };
                else if (winters && Winters.TryGetValue(r, out var w)) pr = new PowerRank { Reward = w, Kind = "perk" };
                else if (!winters && PerkRanks.Contains(r)) pr = new PowerRank { Reward = "Perk upgrade (one of the perks below steps up)", Kind = "perk" };
                else pr = new PowerRank { Reward = "Care package (credits and materials)", Kind = "package" };
                pr.Rank = r;
                pr.Merits = MeritsFor(r);
                list.Add(pr);
            }

            list.Add(new PowerRank { Rank = MaxRank + 1, Merits = MeritsFor(MaxRank + 1), Reward = "Full care package every rank after 100", Kind = "package" });
            return list;
        }
    }
}
