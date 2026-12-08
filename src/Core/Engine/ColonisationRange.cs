using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EDEngineer.Outfitting.Engine
{
    public enum ColonyStatus
    {
        /// <summary>Unpopulated, no permit, and Spansh says a populated system is within the claim range.</summary>
        Claimable,
        /// <summary>Unpopulated but further than the claim range from any populated system (as far as Spansh knows).</summary>
        OutOfRange,
        /// <summary>Permit-locked: can't be claimed.</summary>
        Permit,
        /// <summary>A player colony that has no population yet: claimed, first station still being built.</summary>
        Building,
        /// <summary>A player colony with population.</summary>
        Colonised,
        /// <summary>Populated before colonisation (or Spansh doesn't flag it as a colony).</summary>
        Populated
    }

    /// <summary>
    /// Colonisation planning: what's around a system within the claim range, and which of it is colonised or free.
    /// Data: Spansh systems search (is_colonised / is_being_colonised / population / nearest_populated_distance).
    /// </summary>
    public static class ColonisationRange
    {
        /// <summary>Claim range: a new system must be within 15 ly of a populated system with a colonisation contact.</summary>
        public const double ClaimRange = 15;

        public static ColonyStatus StatusOf(NearSystem s)
        {
            if (s.IsColonised == true) return s.Population > 0 ? ColonyStatus.Colonised : ColonyStatus.Building;
            if (s.Population > 0) return ColonyStatus.Populated;
            if (s.NeedsPermit) return ColonyStatus.Permit;
            if (s.NearestPopulated.HasValue && s.NearestPopulated.Value > ClaimRange) return ColonyStatus.OutOfRange;
            return ColonyStatus.Claimable;
        }

        public static string Name(ColonyStatus st)
        {
            switch (st)
            {
                case ColonyStatus.Claimable: return "Claimable";
                case ColonyStatus.OutOfRange: return "Out of range";
                case ColonyStatus.Permit: return "Permit locked";
                case ColonyStatus.Building: return "Claimed, building";
                case ColonyStatus.Colonised: return "Colonised";
                default: return "Populated";
            }
        }

        public static string Meaning(ColonyStatus st)
        {
            switch (st)
            {
                case ColonyStatus.Claimable: return "Unpopulated and unclaimed, within 15 ly of a populated system";
                case ColonyStatus.OutOfRange: return "Unpopulated, but no populated system within 15 ly yet";
                case ColonyStatus.Permit: return "Needs a permit, can't be claimed";
                case ColonyStatus.Building: return "Claimed by a player, first station not finished";
                case ColonyStatus.Colonised: return "Player colony with population";
                default: return "Populated system (not a player colony)";
            }
        }

        /// <summary>Notable bodies for a colony: Earth-likes, water worlds, ammonia, terraformables, and how many bodies in all.</summary>
        public static string Highlights(NearSystem s)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(s.MainStar)) parts.Add(s.MainStar);
            if (s.BodyCount > 0) parts.Add($"{s.BodyCount} bodies");
            var elw = s.Bodies.Count(b => b.SubType == "Earth-like world");
            var ww = s.Bodies.Count(b => b.SubType == "Water world");
            var aw = s.Bodies.Count(b => b.SubType == "Ammonia world");
            var tf = s.Bodies.Count(b => b.Terraformable && b.Type != "Star" && b.SubType != "Earth-like world");
            var gg = s.Bodies.Count(b => b.SubType != null && b.SubType.IndexOf("giant", StringComparison.OrdinalIgnoreCase) >= 0 && b.Type != "Star");
            if (elw > 0) parts.Add($"{elw} ELW");
            if (ww > 0) parts.Add($"{ww} water");
            if (aw > 0) parts.Add($"{aw} ammonia");
            if (tf > 0) parts.Add($"{tf} terraformable");
            if (gg > 0) parts.Add($"{gg} gas giant{(gg == 1 ? "" : "s")}");
            var stations = s.Stations.Count(st => !st.IsCarrier);
            if (stations > 0) parts.Add($"{stations} station{(stations == 1 ? "" : "s")}");
            return string.Join(" · ", parts);
        }

        /// <summary>Every system Spansh knows within the claim range of a system (or a point), nearest first.</summary>
        public static async Task<List<NearSystem>> AroundAsync(string system, double[] coords, CancellationToken token, double range = ClaimRange)
        {
            var (list, _) = await Spansh.SearchSystemsAsync(system, coords, range, 600, token).ConfigureAwait(false);
            return list.Where(s => s.Distance <= range + 0.001).ToList();
        }
    }
}
