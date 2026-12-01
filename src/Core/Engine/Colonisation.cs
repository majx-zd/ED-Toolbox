using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>System effects of a facility (in-game chevrons). Null when the community hasn't published them.</summary>
    public class SiteEffects
    {
        public int Pop, MaxPop, Security, Tech, Wealth, Living, Development;

        public SiteEffects(int pop, int maxPop, int security, int tech, int wealth, int living, int development)
        {
            Pop = pop;
            MaxPop = maxPop;
            Security = security;
            Tech = tech;
            Wealth = wealth;
            Living = living;
            Development = development;
        }
    }

    /// <summary>A facility you can build: tier, where, construction points, pad, economy and commodity cost.</summary>
    public class SiteType
    {
        public string BuildType, Category, Name, Location;    // location: orbital / surface
        public int Tier;
        public List<string> Layouts = new List<string>();
        public Dictionary<string, int> Cargo = new Dictionary<string, int>();
        public int CostT2, CostT3, RewardT2, RewardT3;
        public string Pad, Economy, Requires;
        public bool IsPort;               // Coriolis / Asteroid / Orbis / Ocellus / Dodec / large surface port / outposts: can be the primary port
        public string PortClass;          // "T2" or "T3" for escalating ports
        public SiteEffects Effects;
        public int Total => Cargo.Values.Sum();
        public bool Surface => Location == "surface";
        public override string ToString() => Name;
    }

    public static class Colonisation
    {
        private static List<SiteType> types;

        public static List<SiteType> Types
        {
            get
            {
                if (types != null) return types;
                using (var s = typeof(Colonisation).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.colonisationCosts.json"))
                using (var r = new StreamReader(s))
                {
                    var arr = JArray.Parse(r.ReadToEnd());
                    types = arr.OfType<JObject>().Select(Make).ToList();
                }

                return types;
            }
        }

        public static SiteType Find(string buildType)
        {
            if (string.IsNullOrEmpty(buildType)) return null;
            var b = buildType.ToLowerInvariant();
            return Types.FirstOrDefault(t => t.BuildType == b) ?? Types.FirstOrDefault(t => t.Layouts.Any(l => l.ToLowerInvariant() == b));
        }

        // construction points, pads and economies (community tables: aetherwave.co colonisation reference, ED wiki, Frontier forums)
        private static SiteType Make(JObject o)
        {
            var t = new SiteType
            {
                BuildType = (string)o["buildType"], Category = (string)o["category"], Name = (string)o["displayName"], Location = (string)o["location"], Tier = (int)o["tier"],
                Layouts = (o["layouts"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>(),
                Cargo = (o["cargo"] as JObject)?.Properties().ToDictionary(p => p.Name, p => (int)p.Value) ?? new Dictionary<string, int>()
            };
            var n = t.Name;
            bool Is(string s) => n.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            if (Is("Coriolis") || Is("Asteroid Base"))
            {
                t.IsPort = true; t.PortClass = "T2"; t.CostT2 = 3; t.RewardT3 = 1; t.Pad = "L";
                t.Economy = Is("Asteroid") ? "Extraction" : "Colony";
            }
            else if (Is("Orbis") || Is("Ocellus") || Is("Dodec") || n == "Port Surface Outpost")
            {
                t.IsPort = true; t.PortClass = "T3"; t.CostT3 = 6; t.Pad = "L"; t.Economy = "Colony";
                if (n == "Port Surface Outpost") t.Name = "Large Surface Port";
            }
            else if (Is("Outpost") && t.Location == "orbital")
            {
                t.IsPort = true; t.RewardT2 = 1; t.Pad = "M";
                t.Economy = Is("Industrial") ? "Industrial" : Is("Scientific") ? "High Tech" : Is("Military") ? "Military" : "Colony";
            }
            else if (t.Location == "surface" && t.Category == "Outpost" && t.Tier == 1)
            {
                t.IsPort = true; t.RewardT2 = 1; t.Pad = "L";
                t.Economy = Is("Industrial") ? "Industrial" : Is("Scientific") ? "High Tech" : "Colony";
            }
            else if (Is("Hub"))
            {
                t.CostT2 = 1; t.RewardT3 = 1;
                t.Economy = Is("Extraction") ? "Extraction" : Is("Exploration") ? "Tourism" : Is("Scientific") || Is("High Tech") ? "High Tech" : Is("Military") ? "Military" : Is("Refinery") ? "Refinery" : Is("Industrial") ? "Industrial" : null;
                t.Requires = Is("Extraction") ? "Extraction Settlement" : Is("Civilian") ? "Agricultural Settlement" : Is("Exploration") ? "Comms Installation" : Is("Outpost Hub") ? "Agricultural Installation (space farm)" : Is("Military") ? "Military Settlement" : Is("Industrial") ? "Industrial Installation (mining outpost)" : null;
            }
            else if (Is("Settlement -"))
            {
                var large = Is("Large");
                var tourism = Is("Tourism");
                t.Pad = Is("Small") ? "S" : Is("Medium") ? "M" : "L";
                if (large) { t.CostT2 = 1; t.RewardT3 = 2; }
                else if (tourism) { t.CostT2 = 1; t.RewardT3 = 1; }
                else t.RewardT2 = 1;
                if (tourism) t.Requires = "Satellite Installation";
                t.Economy = Is("Agricultural") ? "Agriculture" : Is("Extraction") ? "Extraction" : Is("Industrial") ? "Industrial" : Is("Military") ? "Military" : Is("Bio") ? "High Tech" : tourism ? "Tourism" : null;
            }
            else if (t.Location == "orbital" && t.Tier == 1)
            {
                t.RewardT2 = 1;
                t.Economy = Is("Agricultural") ? "Agriculture" : Is("Pirate") ? "Contraband" : Is("Industrial") ? "Extraction" : Is("Relay") ? "High Tech" : null;
                if (Is("Comms")) t.Requires = null;
            }
            else if (t.Location == "orbital" && t.Tier == 2)
            {
                t.CostT2 = 1; t.RewardT3 = 1;
                t.Economy = Is("Military") || Is("Security") ? "Military" : Is("Research") || Is("Medical") ? "High Tech" : Is("Tourist") || Is("Bar") ? "Tourism" : null;
                t.Requires = Is("Military") ? "Military Settlement" : Is("Security") ? "Relay Installation" : Is("Research") ? "Bio Settlement" : Is("Tourist") ? "Tourism Settlement" : Is("Medical") ? "Comms Installation" : Is("Government") ? "Relay Installation" : Is("Bar") ? "Satellite Installation" : null;
            }

            t.Effects = KnownEffects(t.Name);
            return t;
        }

        /// <summary>System effects where a community table publishes numbers (aetherwave.co colonisation reference).</summary>
        private static SiteEffects KnownEffects(string name)
        {
            switch (name)
            {
                case "Coriolis Starport": return new SiteEffects(1, 0, -2, 1, 2, 3, 2);
                case "Asteroid Base": return new SiteEffects(1, 0, -1, 3, 5, -4, 7);
                case "Ocellus Starport":
                case "Orbis Starport":
                    return new SiteEffects(5, 1, -3, 6, 7, 5, 8);
                case "Large Surface Port": return new SiteEffects(10, 10, -3, 5, 5, 6, 10);
                case "Military Hub": return new SiteEffects(0, 0, 10, 0, 0, 0, 0);
                case "Scientific Hub": return new SiteEffects(0, 0, 0, 10, 0, 0, 0);
                case "Extraction Hub": return new SiteEffects(0, 0, 0, 0, 10, -4, 2);
                default: return null;
            }
        }

        /// <summary>Points a port costs given how many of its class are already planned (the primary port is free).</summary>
        public static (int t2, int t3) PortCost(SiteType t, int earlierSameClass)
        {
            if (t.PortClass == "T2") return (earlierSameClass < 2 ? 3 : 3 + 2 * (earlierSameClass - 1), 0);
            if (t.PortClass == "T3") return (0, earlierSameClass < 2 ? 6 : 6 * earlierSameClass);
            return (t.CostT2, t.CostT3);
        }

        public static string CommodityName(string key) => Pretty(key) ?? LiveJournal.CommodityName(key);

        private static string Pretty(string key)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["liquidoxygen"] = "Liquid Oxygen", ["ceramiccomposites"] = "Ceramic Composites", ["cmmcomposite"] = "CMM Composite", ["insulatingmembrane"] = "Insulating Membrane",
                ["computercomponents"] = "Computer Components", ["medicaldiagnosticequipment"] = "Medical Diagnostic Equipment", ["foodcartridges"] = "Food Cartridges",
                ["fruitandvegetables"] = "Fruit and Vegetables", ["nonlethalweapons"] = "Non-Lethal Weapons", ["powergenerators"] = "Power Generators", ["waterpurifiers"] = "Water Purifiers",
                ["heliostaticfurnaces"] = "Microbial Furnaces", ["structuralregulators"] = "Structural Regulators", ["emergencypowercells"] = "Emergency Power Cells",
                ["landenrichmentsystems"] = "Land Enrichment Systems", ["evacuationshelter"] = "Evacuation Shelter", ["surfacestabilisers"] = "Surface Stabilisers",
                ["buildingfabricators"] = "Building Fabricators", ["geologicalequipment"] = "Geological Equipment", ["survivalequipment"] = "Survival Equipment",
                ["agriculturalmedicines"] = "Agri-Medicines", ["basicmedicines"] = "Basic Medicines", ["combatstabilisers"] = "Combat Stabilisers", ["militarygradefabrics"] = "Military Grade Fabrics",
                ["resonatingseparators"] = "Resonating Separators", ["robotics"] = "Robotics", ["thermalcoolingunits"] = "Thermal Cooling Units", ["microcontrollers"] = "Micro Controllers",
                ["hazardousenvironmentsuits"] = "H.E. Suits", ["muonimager"] = "Muon Imager", ["bioreducinglichen"] = "Bioreducing Lichen", ["crop_harvesters"] = "Crop Harvesters", ["cropharvesters"] = "Crop Harvesters",
                ["pesticides"] = "Pesticides", ["semiconductors"] = "Semiconductors", ["superconductors"] = "Superconductors", ["titanium"] = "Titanium", ["aluminium"] = "Aluminium",
                ["steel"] = "Steel", ["copper"] = "Copper", ["polymers"] = "Polymers", ["water"] = "Water", ["grain"] = "Grain", ["tea"] = "Tea", ["coffee"] = "Coffee", ["wine"] = "Wine", ["liquor"] = "Liquor", ["beer"] = "Beer",
                ["advancedcatalysers"] = "Advanced Catalysers", ["reactivearmour"] = "Reactive Armour", ["battleweapons"] = "Battle Weapons", ["animalmeat"] = "Animal Meat", ["fish"] = "Fish",
                ["landmines"] = "Landmines", ["mineralextractors"] = "Mineral Extractors", ["medicaldiagnostic"] = "Medical Diagnostic Equipment"
            };
            return map.TryGetValue(key ?? "", out var v) ? v : null;
        }

        // ------------------------------------------------------------------ plans

        public class PlannedSite
        {
            public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            public string Name;
            public int BodyId = -1;                 // -1 = system (no body known)
            public string Body;
            public string BuildType;
            public string Status = "plan";          // plan / build / complete
            public bool Primary;
            public long? MarketId;
        }

        public class SystemPlan
        {
            public string System;
            public long Address;
            public string Architect;
            public DateTime Saved;
            public List<PlannedSite> Sites = new List<PlannedSite>();
        }

        private static string Folder => Path.Combine(BuildStore.Folder, "colonisation");
        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };

        private static string FileFor(string system) => Path.Combine(Folder, string.Concat((system ?? "system").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".json");

        public static SystemPlan Load(string system)
        {
            try
            {
                var f = FileFor(system);
                return File.Exists(f) ? JsonConvert.DeserializeObject<SystemPlan>(File.ReadAllText(f), Json) : null;
            }
            catch
            {
                return null;
            }
        }

        public static void Save(SystemPlan plan)
        {
            Directory.CreateDirectory(Folder);
            plan.Saved = DateTime.Now;
            File.WriteAllText(FileFor(plan.System), JsonConvert.SerializeObject(plan, Formatting.Indented));
        }

        public static List<string> SavedSystems()
        {
            try
            {
                return Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json").Select(f => Load(Path.GetFileNameWithoutExtension(f))?.System).Where(s => s != null).OrderBy(s => s).ToList() : new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>Systems you claimed (ColonisationSystemClaim) or delivered to, from the journals.</summary>
        public static List<string> ClaimedSystems(string folder)
        {
            var found = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return found;
                foreach (var f in new DirectoryInfo(folder).GetFiles("Journal*.log").OrderByDescending(f => f.LastWriteTimeUtc).Take(400))
                {
                    string text;
                    try
                    {
                        using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var r = new StreamReader(fs);
                        text = r.ReadToEnd();
                    }
                    catch
                    {
                        continue;
                    }

                    if (text.IndexOf("ColonisationSystemClaim", StringComparison.Ordinal) < 0) continue;
                    foreach (var line in text.Split('\n').Where(l => l.Contains("\"ColonisationSystemClaim\"")))
                    {
                        try
                        {
                            var s = (string)JObject.Parse(line)["StarSystem"];
                            if (!string.IsNullOrEmpty(s) && !found.Contains(s)) found.Add(s);
                        }
                        catch
                        {
                            // partial line
                        }
                    }
                }
            }
            catch
            {
                // unreadable
            }

            return found;
        }

        // ------------------------------------------------------------------ Raven Colonial

        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        /// <summary>The system's sites as planned on ravencolonial.com (public read), or null.</summary>
        public static async Task<SystemPlan> FromRavenColonial(string system, CancellationToken token)
        {
            var url = "https://ravencolonial.net/api/v2/system/" + Uri.EscapeDataString(system);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("ED-Toolbox/2");
            using var res = await http.SendAsync(req, token);
            if (!res.IsSuccessStatusCode) return null;
            var o = JObject.Parse(await res.Content.ReadAsStringAsync());
            var bodies = (o["bodies"] as JArray ?? new JArray()).OfType<JObject>().ToDictionary(b => (int?)b["num"] ?? -1, b => (string)b["name"]);
            var plan = new SystemPlan { System = (string)o["name"] ?? system, Address = (long?)o["id64"] ?? 0, Architect = (string)o["architect"] };
            foreach (var s in (o["sites"] as JArray ?? new JArray()).OfType<JObject>())
            {
                var num = (int?)s["bodyNum"] ?? -1;
                plan.Sites.Add(new PlannedSite
                {
                    Id = (string)s["id"] ?? Guid.NewGuid().ToString("N").Substring(0, 8), Name = (string)s["name"], BodyId = num, Body = bodies.TryGetValue(num, out var bn) ? bn : null,
                    BuildType = (string)s["buildType"], Status = (string)s["status"] ?? "plan", MarketId = (long?)s["marketId"]
                });
            }

            return plan;
        }
    }
}
