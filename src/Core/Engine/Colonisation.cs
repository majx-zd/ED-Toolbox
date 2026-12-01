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
        public string Class;              // starport / outpost / installation / settlement / hub (Raven Colonial's build classes)
        public bool Orbital = true;
        public string Inf;                // economy it gives the system: agriculture, extraction, hightech, industrial, military, refinery, tourism, service, colony, none
        public string Fixed;              // specialised port economy (e.g. asteroid base: extraction)
        public string PreReq;             // satellite, comms, settlementAgr, … (see Colonisation.PreReqName)
        public List<string> SubTypes = new List<string>();
        public int Total => Cargo.Values.Sum();
        /// <summary>Can be the strongest port of a body (and take strong links): starports and outposts.</summary>
        public bool ReceivesLinks => Class == "starport" || Class == "outpost";
        public bool Is(string subType) => !string.IsNullOrEmpty(subType) && SubTypes.Any(x => subType.StartsWith(x, StringComparison.OrdinalIgnoreCase));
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
            var b = buildType.Replace(" (primary)", "").Trim().ToLowerInvariant();
            return Types.FirstOrDefault(t => t.BuildType == b) ?? Types.FirstOrDefault(t => t.Layouts.Any(l => l.ToLowerInvariant() == b))
                ?? Types.FirstOrDefault(t => t.SubTypes.Contains(b)) ?? (b.Length > 1 ? Types.FirstOrDefault(t => t.SubTypes.Contains(b.Substring(0, b.Length - 1))) : null);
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
            ApplyReference(t);
            return t;
        }

        // ------------------------------------------------------------------ reference table (Raven Colonial, GPL-3.0)

        private static List<JObject> reference;

        private static List<JObject> Reference
        {
            get
            {
                if (reference != null) return reference;
                try
                {
                    using var s = typeof(Colonisation).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.colonisationSites.json");
                    using var r = new StreamReader(s);
                    reference = JArray.Parse(r.ReadToEnd()).OfType<JObject>().ToList();
                }
                catch
                {
                    reference = new List<JObject>();
                }

                return reference;
            }
        }

        /// <summary>
        /// Tier points, system effects, economy, pad and prerequisite for every facility, from Raven Colonial's site table
        /// (njthomson/RavenColonialWeb, src/site-data.ts). Replaces the partial guesses above wherever it has the facility.
        /// </summary>
        private static void ApplyReference(SiteType t)
        {
            var keys = new[] { t.BuildType }.Concat(t.Layouts).Where(k => !string.IsNullOrEmpty(k)).Select(k => k.ToLowerInvariant()).ToList();
            var o = Reference.FirstOrDefault(x => (x["subTypes"] as JArray)?.Any(st => keys.Contains(((string)st).ToLowerInvariant())) == true);
            if (o == null) return;
            t.SubTypes = (o["subTypes"] as JArray).Select(x => (string)x).ToList();
            foreach (var k in keys.Where(k => !t.SubTypes.Contains(k))) t.SubTypes.Add(k);
            t.Class = (string)o["cls"];
            t.Tier = (int?)o["tier"] ?? t.Tier;
            t.Orbital = (bool?)o["orbital"] ?? true;
            t.Inf = (string)o["inf"];
            t.Fixed = (string)o["fixed"];
            t.PreReq = (string)o["preReq"];
            t.Requires = t.PreReq != null ? PreReqName(t.PreReq) : null;
            var pad = (string)o["pad"];
            t.Pad = pad == "large" ? "L" : pad == "medium" ? "M" : pad == "small" ? "S" : null;
            t.CostT2 = t.CostT3 = t.RewardT2 = t.RewardT3 = 0;
            int needTier = (int?)o["needs"]?["tier"] ?? 0, need = (int?)o["needs"]?["count"] ?? 0, giveTier = (int?)o["gives"]?["tier"] ?? 0, give = (int?)o["gives"]?["count"] ?? 0;
            if (needTier == 2) t.CostT2 = need;
            if (needTier == 3) t.CostT3 = need;
            if (giveTier == 2) t.RewardT2 = give;
            if (giveTier == 3) t.RewardT3 = give;
            t.IsPort = t.ReceivesLinks;
            t.PortClass = t.Class == "starport" ? (t.Tier == 3 ? "T3" : "T2") : null;
            t.Economy = EconomyName(t.Fixed ?? t.Inf);
            if (o["effects"] is JObject e)
                t.Effects = new SiteEffects((int?)e["pop"] ?? 0, (int?)e["mpop"] ?? 0, (int?)e["sec"] ?? 0, (int?)e["tech"] ?? 0, (int?)e["wealth"] ?? 0, (int?)e["sol"] ?? 0, (int?)e["dev"] ?? 0);
        }

        public static readonly string[] Economies = { "agriculture", "extraction", "hightech", "industrial", "military", "refinery", "terraforming", "tourism", "service" };

        public static string EconomyName(string key)
        {
            switch (key)
            {
                case "agriculture": return "Agriculture";
                case "extraction": return "Extraction";
                case "hightech": return "High Tech";
                case "industrial": return "Industrial";
                case "military": return "Military";
                case "refinery": return "Refinery";
                case "terraforming": return "Terraforming";
                case "tourism": return "Tourism";
                case "service": return "Service";
                case "colony": return "Colony";
                default: return null;
            }
        }

        public static string PreReqName(string key)
        {
            switch (key)
            {
                case "satellite": return "Satellite Installation";
                case "comms": return "Communication Installation";
                case "settlementAgr": return "Agriculture Settlement";
                case "installationAgr": return "Space Farm";
                case "installationMil": return "Military Installation";
                case "outpostMining": return "Mining/Industrial Installation";
                case "relay": return "Relay Installation";
                case "settlementBio": return "Bio Settlement";
                case "settlementTourist": return "Tourist Settlement";
                case "settlementMilitary": return "Military Settlement";
                case "settlementExtraction": return "Mining Settlement";
                default: return key;
            }
        }

        /// <summary>Does this facility satisfy a prerequisite (e.g. a satellite for tourist settlements)?</summary>
        public static bool Satisfies(SiteType t, string preReq)
        {
            if (t == null || preReq == null) return false;
            var n = t.Name ?? "";
            switch (preReq)
            {
                case "satellite": return t.Is("hermes");
                case "comms": return t.Is("pistis");
                case "settlementAgr": return t.Class == "settlement" && t.Inf == "agriculture";
                case "installationAgr": return t.Is("demeter");
                case "installationMil": return t.Is("vacuna");
                case "outpostMining": return t.Is("euthenia");
                case "relay": return t.Is("enodia");
                case "settlementBio": return t.Class == "settlement" && t.Inf == "hightech";
                case "settlementTourist": return t.Class == "settlement" && t.Inf == "tourism";
                case "settlementMilitary": return t.Class == "settlement" && t.Inf == "military";
                case "settlementExtraction": return t.Class == "settlement" && t.Inf == "extraction";
                default: return false;
            }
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

        /// <summary>
        /// Points a starport costs. Tier 2 and tier 3 starports share one counter (Raven Colonial's model): after the
        /// primary port, the first two cost their base (T2: 3, T3: 6); from the third on a T3 costs base × (n+1) and a
        /// T2 costs base + ⌊base × 0.75 × n⌋, where n counts the extra starports.
        /// </summary>
        public static int StarportCost(int tier, int baseCost, int extra)
        {
            if (extra <= 0) return baseCost;
            return tier == 3 ? baseCost + baseCost * extra : baseCost + (int)Math.Truncate(baseCost * 0.75 * extra);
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
                ["landmines"] = "Landmines", ["mutomimager"] = "Muon Imager", ["terrainenrichmentsystems"] = "Land Enrichment Systems", ["autofabricators"] = "Auto-Fabricators", ["biowaste"] = "Biowaste", ["mineralextractors"] = "Mineral Extractors", ["medicaldiagnostic"] = "Medical Diagnostic Equipment"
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

        public class RavenBody
        {
            public int Num;
            public string Name;
            public string Type;          // bh ns wd st aw elw gg hmc ib mrb rb ri wg ww ac bc un
            public string SubType;
            public double DistLs;
            public double Radius, Gravity, Temp;
            public List<int> Parents = new List<int>();
            public List<string> Features = new List<string>();
        }

        public class SystemPlan
        {
            public string System;
            public long Address;
            public string Architect;
            public DateTime Saved;
            public List<PlannedSite> Sites = new List<PlannedSite>();
            /// <summary>Known facility slots per body id: [orbital, surface], -1 = unknown.</summary>
            public Dictionary<int, int[]> Slots = new Dictionary<int, int[]>();
            /// <summary>System reserve level (pristine / major / common / low / depleted): affects extraction, industry and refinery.</summary>
            public string ReserveLevel;
            /// <summary>Bodies from Raven Colonial, used for the tree when Spansh doesn't know the system.</summary>
            public List<RavenBody> Bodies = new List<RavenBody>();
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
            var bodyArr = (o["bodies"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            var bodies = new Dictionary<int, string>();
            var plan = new SystemPlan { System = (string)o["name"] ?? system, Address = (long?)o["id64"] ?? 0, Architect = (string)o["architect"], ReserveLevel = (string)o["reserveLevel"] };
            foreach (var b in bodyArr)
            {
                var rb = new RavenBody
                {
                    Num = (int?)b["num"] ?? -1, Name = (string)b["name"], Type = (string)b["type"], SubType = (string)b["subType"], DistLs = (double?)b["distLS"] ?? 0,
                    Radius = (double?)b["radius"] ?? -1, Gravity = (double?)b["gravity"] ?? -1, Temp = (double?)b["temp"] ?? -1,
                    Parents = (b["parents"] as JArray)?.Select(x => (int?)x ?? -1).ToList() ?? new List<int>(),
                    Features = (b["features"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>()
                };
                bodies[rb.Num] = rb.Name;
                if (rb.Type != "bc") plan.Bodies.Add(rb);
            }

            if (o["slots"] is JObject slots)
                foreach (var p in slots.Properties())
                    if (int.TryParse(p.Name, out var num) && p.Value is JArray a && a.Count >= 2)
                        plan.Slots[num] = new[] { (int?)a[0] ?? -1, (int?)a[1] ?? -1 };

            // Raven Colonial keeps the sites in build order: the first one is the primary port
            foreach (var s in (o["sites"] as JArray ?? new JArray()).OfType<JObject>())
            {
                var num = (int?)s["bodyNum"] ?? -1;
                var status = (string)s["status"] ?? "plan";
                if (status == "demolish") continue;
                plan.Sites.Add(new PlannedSite
                {
                    Id = (string)s["id"] ?? Guid.NewGuid().ToString("N").Substring(0, 8), Name = (string)s["name"], BodyId = num, Body = bodies.TryGetValue(num, out var bn) ? bn : null,
                    BuildType = (string)s["buildType"], Status = status, MarketId = (long?)s["marketId"]
                });
            }

            var primaryId = (string)o["primaryPortId"];
            var primary = plan.Sites.FirstOrDefault(x => x.Id == primaryId) ?? plan.Sites.FirstOrDefault();
            if (primary != null && Find(primary.BuildType)?.IsPort == true)
            {
                primary.Primary = true;
                plan.Sites.Remove(primary);
                plan.Sites.Insert(0, primary);
            }

            return plan;
        }
    }
}
