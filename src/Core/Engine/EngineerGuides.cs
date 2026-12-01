using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>How to get an unlock item or meet a requirement (community knowledge).</summary>
    public class Guide
    {
        public string Title;
        public string How;
        public string System;          // a place to go, opens on the galaxy map
        public string Station;
        public bool Market;            // sold on markets: the Market tab can find the nearest seller
        public bool Material;          // an engineering material: Places / material traders apply
    }

    public static class EngineerGuides
    {
        private static readonly Dictionary<string, Guide> Items = new Dictionary<string, Guide>(StringComparer.OrdinalIgnoreCase)
        {
            ["Lavian Brandy"] = new Guide { How = "Rare commodity sold only at Lave Station in Lave. Buy up to the station's allocation (it refills over time), so a few visits may be needed. Keep it in your hold until you hand it in.", System = "Lave", Station = "Lave Station" },
            ["Fujin Tea"] = new Guide { How = "Rare commodity sold at Futen Spaceport in Fujin. Allocation is limited per visit: wait or relog for it to refill.", System = "Fujin", Station = "Futen Spaceport" },
            ["Kamitra Cigars"] = new Guide { How = "Rare commodity sold at Hammel Terminal in Kamitra (Empire space). Allocation is limited per visit.", System = "Kamitra", Station = "Hammel Terminal" },
            ["Kongga Ale"] = new Guide { How = "Rare commodity sold at Laplace Ring in Kongga.", System = "Kongga", Station = "Laplace Ring" },
            ["Xihe Companions"] = new Guide { How = "Rare commodity sold at Zhen Dock in Xihe.", System = "Xihe", Station = "Zhen Dock" },
            ["Meta-Alloys"] = new Guide { How = "Sold at Darnielle's Progress in Maia, and in some other stations near the Pleiades. You can also collect them from Thargoid barnacle sites with an SRV.", System = "Maia", Station = "Darnielle's Progress", Market = true },
            ["Soontill Relics"] = new Guide { How = "Not sold on markets. They turn up in signal sources and as mission rewards; check Inara or the community for current spots. They don't decay, so you can collect them over several sessions." },
            ["Landmines"] = new Guide { How = "Weapons commodity sold at military and industrial stations. Use Market → Buy / sell commodity to find the nearest seller.", Market = true },
            ["Gold"] = new Guide { How = "Sold at most industrial and refinery stations, or mine it. Use Market → Buy / sell commodity for the nearest seller.", Market = true },
            ["Painite"] = new Guide { How = "Mine it in metallic rings (laser mining, best at pristine hotspots), or buy it at a fleet carrier selling it.", Market = true },
            ["Modular Terminals"] = new Guide { How = "Not sold on station markets. They come as mission rewards: passenger missions and Sirius Corporation missions often pay in Modular Terminals. Fleet carriers sometimes sell them, so check the Market finder." , Market = true },
            ["Classified Scan Databanks"] = new Guide { How = "Encoded data. Scan data points at abandoned and installation settlements, or trade for it at an encoded material trader (Places → Material traders).", Material = true },
            ["Decoded Emission Data"] = new Guide { How = "Encoded data. Scan Notable Stellar Phenomena or tourist/emission sources, or trade at an encoded material trader.", Material = true },
            ["Aberrant Shield Pattern Analysis"] = new Guide { How = "Encoded data. Scan ships' data while fighting them, or trade at an encoded material trader.", Material = true },
            ["Sensor Fragments"] = new Guide { How = "Manufactured material, formerly \"Unknown Fragments\". Shoot Thargoid sensors at Thargoid surface or crash sites and scoop the fragments (relog to respawn). A well-known spot is HIP 17403 A 4 a.", System = "HIP 17403", Material = true },
            ["Bromellite"] = new Guide { How = "Mine it in icy rings (core mining / laser), or buy it.", Market = true },
            ["Occupied Escape Pod"] = new Guide { How = "Collect escape pods from signal sources, distress calls and wreck sites, or from rescue missions.", Market = false },
            ["Osmium"] = new Guide { How = "Mine it (laser mining in metallic rings), or buy it where sold.", Market = true },
            ["Progenitor Cells"] = new Guide { How = "Medicine commodity sold at many high-tech stations. Use the Market finder.", Market = true },
            ["Push"] = new Guide { How = "Odyssey good. Found at irregular marker sites and crashed ships in lower security systems, or bought from bartenders." },
            ["Settlement Defence Plans"] = new Guide { How = "Odyssey data. Download from data ports in security and command buildings at settlements." },
            ["Genetic Repair Meds"] = new Guide { How = "Odyssey good. Found in locked lockers in the medical rooms of settlements." },
            ["Surveillance Equipment"] = new Guide { How = "Odyssey good. Common in the security rooms of settlements." },
            ["Financial Projections"] = new Guide { How = "Odyssey data from data ports in settlements, often in administrative and command buildings." },
            ["Insight Entertainment Suite"] = new Guide { How = "Odyssey good. Very common in settlement storage and habitation rooms." },
            ["Faction Associates"] = new Guide { How = "Odyssey data from data ports in settlements." },
            ["Manufacturing Instructions"] = new Guide { How = "Odyssey data from data ports in industrial and production settlement buildings." },
        };

        private static readonly Dictionary<string, Guide> Meetings = new Dictionary<string, Guide>(StringComparer.OrdinalIgnoreCase)
        {
            ["Exploration rank"] = new Guide { How = "Sell exploration data (Universal Cartographics) to raise your exploration rank. Scanning and mapping planets (DSS) pays most." },
            ["Combat rank"] = new Guide { How = "Kill ships: bounty hunting at Resource Extraction Sites or Nav beacons, or conflict zones. Ranks rise with the kills of higher-ranked ships." },
            ["Trade rank"] = new Guide { How = "Make trade profit (buy low, sell high) or mine and sell. Profit counts, not volume." },
            ["Empire rank"] = new Guide { How = "Pledge to the Empire's navy: complete Imperial missions, especially for Empire-aligned factions, until you're offered the next promotion." },
            ["Federal Navy rank"] = new Guide { How = "Complete Federal missions, especially for Federation-aligned factions, until you're offered the next promotion mission." },
            ["Travel"] = new Guide { How = "Distance is measured in a straight line from where your career started. Plot a long trip and come back; this tool's Galaxy tab shows your furthest point." },
            ["black markets"] = new Guide { How = "Sell anything (even a ton of legal cargo) at 5 different black markets: they're in stations of anarchy and low-security systems." },
            ["Unfriendly"] = new Guide { How = "Lower your standing with that faction (fail or abandon their missions, or work against them) to Unfriendly." },
            ["Sirius permit"] = new Guide { How = "Reach Allied with the Sirius Corporation minor faction to get the Sirius permit, then take the invitation mission to Marco Qwent's workshop from Sirius Corporation at a port in Sirius (it may take a few relogs to appear).", System = "Sirius" },
            ["the Federation"] = new Guide { How = "Raise your reputation with the Federation (missions for Federation-aligned factions). Sol is permit-locked: the permit comes with Federal Navy rank." },
            ["the Empire"] = new Guide { How = "Raise your reputation with the Empire (missions for Empire-aligned factions). Achenar is permit-locked: the permit comes with Imperial Navy rank." },
            ["the Alliance"] = new Guide { How = "Raise your reputation with the Alliance (missions for Alliance-aligned factions). Alioth is permit-locked: the permit comes from Alliance faction missions." },
            ["Friendly"] = new Guide { How = "Run missions for that faction (donations and data deliveries are quick) until you're Friendly. The invitation mission then appears on their mission board." },
            ["bounty vouchers"] = new Guide { How = "Kill wanted ships (Resource Extraction Sites, Nav beacons) and hand in the bounties at that system's authority contacts." },
            ["combat bonds"] = new Guide { How = "Fight for a side in a conflict zone (war or civil war) and hand in the bonds at that faction's stations." },
            ["Mine"] = new Guide { How = "Mine and refine ore: any refined tons count, laser mining in rings is simplest." },
            ["markets"] = new Guide { How = "Buy or sell anything (one unit is enough) at that many different station markets." },
            ["Invitation from"] = new Guide { How = "Work for that faction (missions) until Friendly or Allied; the invitation mission then appears on their board." },
            ["conflict zones"] = new Guide { How = "Fight in on-foot conflict zones at settlements (select one in the station's Frontline Solutions) until the count is reached." },
            ["restore or reactivation"] = new Guide { How = "Take on-foot Restore or Reactivate missions (power down settlements needing their power restored) from mission boards." },
            ["shuttles"] = new Guide { How = "Book Apex Interstellar shuttle rides at stations until the total reaches 100 ly." },
            ["Sell"] = new Guide { How = "Sell the named Odyssey goods or data to bartenders in stations' concourses." },
            ["covert"] = new Guide { How = "Take covert theft or covert heist on-foot missions and complete them without being seen." },
            ["referrals"] = new Guide { How = "Hand each of the other Colonia on-foot engineers their referral items." },
            ["Donate"] = new Guide { How = "Credits are paid at the workshop when you're invited." },
            ["Hand in"] = new Guide { How = "Turn in the vouchers or bonds at the engineer's workshop once invited." },
        };

        public static Guide ForItem(string item)
        {
            if (string.IsNullOrEmpty(item)) return null;
            if (Items.TryGetValue(item, out var g)) return Named(g, item);
            var key = Items.Keys.FirstOrDefault(k => Simple(k) == Simple(item) || Simple(k).TrimEnd('s') == Simple(item).TrimEnd('s'));
            return key != null ? Named(Items[key], key) : null;
        }

        public static Guide ForText(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var key = Meetings.Keys.FirstOrDefault(k => text.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
            return key != null ? Named(Meetings[key], text) : null;
        }

        private static Guide Named(Guide g, string title) => new Guide { Title = title, How = g.How, System = g.System, Station = g.Station, Market = g.Market, Material = g.Material };

        private static string Simple(string n) => new string((n ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();

        /// <summary>Who introduces this engineer ("From X" in the discovery text), or null for public knowledge.</summary>
        public static string ReferredBy(EngineerInfo e)
        {
            var d = e.Discover ?? "";
            if (!d.StartsWith("From ", StringComparison.OrdinalIgnoreCase)) return null;
            var name = d.Substring(5).Trim();
            return EngineerInfo.All.FirstOrDefault(x => x.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf(x.Name.Split(' ').Last(), StringComparison.OrdinalIgnoreCase) >= 0 && x.OnFoot == e.OnFoot)?.Name;
        }

        /// <summary>The engineers whose referral leads to this one (Yi Shen has several).</summary>
        public static List<string> Parents(EngineerInfo e)
        {
            if (e.Name == "Yi Shen") return new List<string> { "Baltanos", "Eleanor Bresa", "Rosa Dayette" };
            var p = ReferredBy(e);
            return p != null ? new List<string> { p } : new List<string>();
        }
    }
}
