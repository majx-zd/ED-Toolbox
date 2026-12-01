using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class LayoutRing
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public bool IsBelt { get; set; }
        public Dictionary<string, int> Hotspots { get; set; } = new Dictionary<string, int>();
    }

    /// <summary>A body of a system with everything needed for the layout tree and its details panel.</summary>
    public class LayoutOrganic
    {
        public string Genus { get; set; }
        public string Species { get; set; }
        public long Reward { get; set; }
        public bool Complete { get; set; }
    }

    public class LayoutBody
    {
        public int BodyId { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }          // Star / Planet
        public string SubType { get; set; }
        public double? DistanceLs { get; set; }
        public bool MainStar { get; set; }
        public bool Landable { get; set; }
        public double? Gravity { get; set; }
        public double? Temperature { get; set; }
        public double? Pressure { get; set; }
        public string Atmosphere { get; set; }
        public Dictionary<string, double> AtmosphereComposition { get; set; } = new Dictionary<string, double>();
        public string Volcanism { get; set; }
        public string Terraforming { get; set; }
        public double? EarthMasses { get; set; }
        public double? SolarMasses { get; set; }
        public double? Radius { get; set; }
        public double? SolarRadius { get; set; }
        public double? RotationDays { get; set; }
        public double? OrbitDays { get; set; }
        public bool TidallyLocked { get; set; }
        public long? Age { get; set; }
        public string SpectralClass { get; set; }
        public string Luminosity { get; set; }
        public string Reserve { get; set; }
        public Dictionary<string, double> Materials { get; set; } = new Dictionary<string, double>();
        public Dictionary<string, int> Signals { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<string> Genuses { get; set; } = new List<string>();
        public List<LayoutRing> Rings { get; set; } = new List<LayoutRing>();
        public List<NearStation> Stations { get; set; } = new List<NearStation>();
        public List<int> ParentIds { get; set; } = new List<int>();
        public List<LayoutBody> Children { get; set; } = new List<LayoutBody>();
        public bool? WasFootfalled { get; set; }
        public bool FootfallByMe { get; set; }
        public string PlanetClassRaw { get; set; }
        public string AtmosphereType { get; set; }
        public string StarTypeRaw { get; set; }
        public List<LayoutOrganic> Organics { get; set; } = new List<LayoutOrganic>();

        // Orbit (Keplerian elements relative to the immediate parent, which may be a barycentre) for the 3D system map
        public double? SemiMajorAxisAu { get; set; }
        public double? Eccentricity { get; set; }
        public double? InclinationDeg { get; set; }
        public double? ArgPeriapsisDeg { get; set; }
        public double? AscendingNodeDeg { get; set; }
        public double? MeanAnomalyDeg { get; set; }
        /// <summary>When the mean anomaly was measured (to move bodies along their orbits to "now").</summary>
        public DateTime? MeanAnomalyTime { get; set; }
        public double? AxialTiltRad { get; set; }

        public bool IsStar => Type == "Star";
        public bool IsBarycentre => Type == "Barycentre";
        public int Count(string signal) => Signals.TryGetValue(signal, out var c) ? c : 0;
        public bool Terraformable => !string.IsNullOrEmpty(Terraforming) && Terraforming.IndexOf("Terraform", StringComparison.OrdinalIgnoreCase) >= 0 && Terraforming.IndexOf("Not", StringComparison.OrdinalIgnoreCase) < 0;

        public bool Valuable => SubType == "Earth-like world" || SubType == "Water world" || SubType == "Ammonia world" || (Terraformable && !IsStar) || EstimatedScan >= 300_000;

        public bool Scoopable => IsStar && !string.IsNullOrEmpty(SubType) && "OBAFGKM".IndexOf(SubType[0]) >= 0 && (SubType.Length == 1 || SubType[1] == ' ' || SubType[1] == '(');

        // Exploration value estimate (community formula, base values without first-discovery/first-mapped bonuses).
        public long EstimatedScan
        {
            get
            {
                const double q = 0.56591828;
                if (IsStar)
                {
                    double k = 1200;
                    var st = SubType ?? "";
                    if (st.StartsWith("White Dwarf", StringComparison.OrdinalIgnoreCase)) k = 14057;
                    else if (st.StartsWith("Neutron", StringComparison.OrdinalIgnoreCase) || st.IndexOf("Black Hole", StringComparison.OrdinalIgnoreCase) >= 0) k = 22628;
                    return (long)Math.Round(k + (SolarMasses ?? 1) * k / 66.25);
                }

                double kp = 300;
                var tf = Terraformable;
                switch (SubType)
                {
                    case "Metal-rich body":
                        kp = 21790;
                        break;
                    case "High metal content world":
                    case "High metal content body":
                        kp = 9654 + (tf ? 100677 : 0);
                        break;
                    case "Earth-like world":
                        kp = 64831 + 116295;
                        break;
                    case "Water world":
                        kp = 64831 + (tf ? 116295 : 0);
                        break;
                    case "Ammonia world":
                        kp = 96932;
                        break;
                    case "Class I gas giant":
                    case "Sudarsky class I gas giant":
                        kp = 1656;
                        break;
                    case "Class II gas giant":
                    case "Sudarsky class II gas giant":
                        kp = 9654 + (tf ? 100677 : 0);
                        break;
                    default:
                        kp = 300 + (tf ? 93328 : 0);
                        break;
                }

                var mass = EarthMasses ?? 1;
                return (long)Math.Round(Math.Max(500, kp + kp * q * Math.Pow(Math.Max(mass, 0.0001), 0.2)));
            }
        }

        /// <summary>Approximate extra value of a detailed surface scan (efficient mapping, no first-mapped bonus).</summary>
        public long EstimatedMapped => IsStar ? 0 : Math.Max(0, Payout(true, false, false) - EstimatedScan);

        /// <summary>
        /// What the body pays at Universal Cartographics (community formula used by EDDiscovery / EDMC):
        /// mapping ×3.33 (×8.0956 first mapped, ×3.6996 first discovered and mapped), +30% Odyssey bonus (min 555),
        /// ×1.25 efficient mapping, minimum 500 cr, then ×2.6 for the first discovery.
        /// </summary>
        public long Payout(bool mapped, bool firstDiscovery, bool firstMapped, bool efficient = true)
        {
            double v = EstimatedScan;
            if (mapped && !IsStar)
            {
                var mult = firstDiscovery && firstMapped ? 3.699622554 : firstMapped ? 8.0956 : 3.3333333333;
                v *= mult;
                v += Math.Max(v * 0.3, 555);
                if (efficient) v *= 1.25;
            }

            v = Math.Max(500, v);
            if (firstDiscovery) v *= 2.6;
            return (long)Math.Round(v);
        }
    }

    public class SystemLayout
    {
        public long Id64 { get; set; }
        public string Name { get; set; }
        public double[] Coords { get; set; }
        public long Population { get; set; }
        public string Allegiance { get; set; }
        public string Government { get; set; }
        public string Security { get; set; }
        public string Economy { get; set; }
        public string Faction { get; set; }
        public string ControllingPower { get; set; }
        public string PowerState { get; set; }
        public List<string> Powers { get; set; } = new List<string>();
        public int BodyCount { get; set; }
        public List<LayoutBody> Bodies { get; set; } = new List<LayoutBody>();
        public List<LayoutBody> Roots { get; set; } = new List<LayoutBody>();
        public List<NearStation> UnassignedStations { get; set; } = new List<NearStation>();
        /// <summary>Barycentres (not in <see cref="Bodies"/>): only needed to place bodies on their real orbits.</summary>
        public List<LayoutBody> Barycentres { get; set; } = new List<LayoutBody>();
        public string Updated { get; set; }

        public IEnumerable<NearStation> AllStations => UnassignedStations.Concat(Bodies.SelectMany(b => b.Stations));
        public LayoutBody MainStar => Bodies.FirstOrDefault(b => b.MainStar) ?? Bodies.FirstOrDefault(b => b.IsStar);
        public int BioSignals => Bodies.Sum(b => b.Count("Biological"));
        public int BioBodies => Bodies.Count(b => b.Count("Biological") > 0);
        public int GeoSignals => Bodies.Sum(b => b.Count("Geological"));
        public int Landable => Bodies.Count(b => b.Landable);
        public int ValuableBodies => Bodies.Count(b => b.Valuable);
        public long EstimatedValue => Bodies.Sum(b => b.Payout(!b.IsStar && b.Valuable, false, false));
        public bool Has(string service) => AllStations.Any(s => s.Has(service));
        public int Settlements => AllStations.Count(s => s.IsSettlement && !s.IsCarrier);
        public int Ports => AllStations.Count(s => !s.IsSettlement && !s.IsCarrier);
        public int Hotspots => Bodies.Sum(b => b.Rings.Sum(r => r.Hotspots.Count));
    }

    public static class SystemLayoutParser
    {
        private static double? Num(JToken t) => t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float) ? (double?)null : (double)t;
        private static string Str(JToken t) => t == null || t.Type == JTokenType.Null ? null : t.Type == JTokenType.String ? (string)t : t.ToString();
        private static bool Bool(JToken t) => t != null && t.Type == JTokenType.Boolean && (bool)t;

        private static Dictionary<string, double> Map(JToken t)
        {
            var map = new Dictionary<string, double>();
            if (t is JObject o)
            {
                foreach (var p in o.Properties())
                {
                    var v = Num(p.Value);
                    if (v.HasValue) map[p.Name] = v.Value;
                }
            }

            return map;
        }

        private static Dictionary<string, int> Signals(JToken t)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (t is JObject o)
            {
                foreach (var p in o.Properties())
                {
                    var n = Spansh.CleanSignal(p.Name);
                    var v = Num(p.Value);
                    if (n != null) map[n] = (int)(v ?? 1);
                }
            }

            return map;
        }

        private static void Orbit(LayoutBody body, JObject b)
        {
            body.SemiMajorAxisAu = Num(b["semiMajorAxis"]);
            body.Eccentricity = Num(b["orbitalEccentricity"]);
            body.InclinationDeg = Num(b["orbitalInclination"]);
            body.ArgPeriapsisDeg = Num(b["argOfPeriapsis"]);
            body.AscendingNodeDeg = Num(b["ascendingNode"]);
            body.MeanAnomalyDeg = Num(b["meanAnomaly"]);
            body.AxialTiltRad = Num(b["axialTilt"]);
            body.OrbitDays = body.OrbitDays ?? Num(b["orbitalPeriod"]);
            var stamp = Str((b["timestamps"] as JObject)?["meanAnomaly"]) ?? Str(b["updateTime"]);
            if (stamp != null && DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) body.MeanAnomalyTime = t;
            if (b["parents"] is JArray parents && body.ParentIds.Count == 0)
            {
                foreach (var p in parents.OfType<JObject>())
                {
                    var id = Num(p.Properties().FirstOrDefault()?.Value);
                    if (id.HasValue) body.ParentIds.Add((int)id.Value);
                }
            }
        }

        public static SystemLayout Parse(JObject root)
        {
            var s = root["system"] as JObject ?? root;
            var coords = s["coords"] as JObject;
            var layout = new SystemLayout
            {
                Id64 = (long?)Num(s["id64"]) ?? 0,
                Name = Str(s["name"]),
                Coords = coords != null ? new[] { Num(coords["x"]) ?? 0, Num(coords["y"]) ?? 0, Num(coords["z"]) ?? 0 } : null,
                Population = (long)(Num(s["population"]) ?? 0),
                Allegiance = Str(s["allegiance"]),
                Government = Str(s["government"]),
                Security = Str(s["security"]),
                Economy = Str(s["primaryEconomy"]),
                Faction = Str((s["controllingFaction"] as JObject)?["name"]) ?? Str(s["controllingFaction"] as JValue),
                ControllingPower = Str(s["controllingPower"]),
                PowerState = Str(s["powerState"]),
                Powers = (s["powers"] as JArray)?.Select(Str).Where(p => p != null).ToList() ?? new List<string>(),
                BodyCount = (int)(Num(s["bodyCount"]) ?? 0),
                Updated = Str(s["date"])
            };

            // Reuse the station parser of the Spansh client for identical semantics
            var detail = Spansh.ParseDump(root);

            if (s["stations"] is JArray topStations)
            {
                var names = new HashSet<string>(topStations.OfType<JObject>().Select(x => Str(x["name"])).Where(n => n != null));
                layout.UnassignedStations = detail.Stations.Where(st => st.Body == null && names.Contains(st.Name)).ToList();
            }

            if (s["bodies"] is JArray bodies)
            {
                foreach (var b in bodies.OfType<JObject>())
                {
                    var name = Str(b["name"]);
                    var type = Str(b["type"]);
                    if (type == "Null") continue;
                    if (type == "Barycentre")
                    {
                        // skipped in the hierarchy, kept for the orbits of the 3D system map
                        var bc = new LayoutBody { BodyId = (int)(Num(b["bodyId"]) ?? -1), Name = name, Type = "Barycentre" };
                        Orbit(bc, b);
                        layout.Barycentres.Add(bc);
                        continue;
                    }
                    var body = new LayoutBody
                    {
                        BodyId = (int)(Num(b["bodyId"]) ?? -1),
                        Name = name,
                        Type = Str(b["type"]),
                        SubType = Str(b["subType"]),
                        DistanceLs = Num(b["distanceToArrival"]),
                        MainStar = Bool(b["mainStar"]),
                        Landable = Bool(b["isLandable"]),
                        Gravity = Num(b["gravity"]),
                        Temperature = Num(b["surfaceTemperature"]),
                        Pressure = Num(b["surfacePressure"]),
                        Atmosphere = Str(b["atmosphereType"]),
                        AtmosphereComposition = Map(b["atmosphereComposition"]),
                        Volcanism = Str(b["volcanismType"]),
                        Terraforming = Str(b["terraformingState"]),
                        EarthMasses = Num(b["earthMasses"]),
                        SolarMasses = Num(b["solarMasses"]),
                        Radius = Num(b["radius"]),
                        SolarRadius = Num(b["solarRadius"]),
                        RotationDays = Num(b["rotationalPeriod"]),
                        OrbitDays = Num(b["orbitalPeriod"]),
                        TidallyLocked = Bool(b["rotationalPeriodTidallyLocked"]),
                        Age = (long?)Num(b["age"]),
                        SpectralClass = Str(b["spectralClass"]),
                        Luminosity = Str(b["luminosity"]),
                        Reserve = Str(b["reserveLevel"]),
                        Materials = Map(b["materials"])
                    };

                    Orbit(body, b);
                    if (b["signals"] is JObject sig)
                    {
                        body.Signals = Signals(sig["signals"]);
                        body.Genuses = (sig["genuses"] as JArray)?.Select(g => Spansh.CleanGenus(Str(g))).Where(g => g != null).Distinct().ToList() ?? new List<string>();
                    }

                    foreach (var pair in new[] { (b["rings"], false), (b["belts"], true) })
                    {
                        if (!(pair.Item1 is JArray rings)) continue;
                        foreach (var r in rings.OfType<JObject>())
                        {
                            var rs = r["signals"] as JObject;
                            body.Rings.Add(new LayoutRing
                            {
                                Name = Str(r["name"]),
                                Type = Str(r["type"]),
                                IsBelt = pair.Item2,
                                Hotspots = Signals(rs?["signals"] ?? rs)
                            });
                        }
                    }

                    body.Stations = detail.Stations.Where(st => st.Body == name).ToList();

                    if (b["parents"] is JArray parents && body.ParentIds.Count == 0)
                    {
                        foreach (var p in parents.OfType<JObject>())
                        {
                            var prop = p.Properties().FirstOrDefault();
                            var id = Num(prop?.Value);
                            if (id.HasValue) body.ParentIds.Add((int)id.Value);
                        }
                    }

                    layout.Bodies.Add(body);
                }
            }

            if (layout.BodyCount == 0) layout.BodyCount = layout.Bodies.Count;

            // Build the hierarchy: nearest ancestor that is a known body (barycentres are skipped)
            var byId = new Dictionary<int, LayoutBody>();
            foreach (var b in layout.Bodies.Where(b => b.BodyId >= 0)) byId[b.BodyId] = b;
            foreach (var b in layout.Bodies)
            {
                LayoutBody parent = null;
                foreach (var id in b.ParentIds)
                {
                    if (id != b.BodyId && byId.TryGetValue(id, out parent)) break;
                    parent = null;
                }

                if (parent != null) parent.Children.Add(b);
                else layout.Roots.Add(b);
            }

            int Order(LayoutBody b) => b.BodyId < 0 ? int.MaxValue : b.BodyId;
            foreach (var b in layout.Bodies) b.Children = b.Children.OrderBy(Order).ToList();
            layout.Roots = layout.Roots.OrderBy(b => b.MainStar ? 0 : 1).ThenBy(Order).ToList();
            return layout;
        }

        public static string ShortName(string body, string system)
        {
            if (body == null) return "";
            return system != null && body.StartsWith(system + " ", StringComparison.OrdinalIgnoreCase) ? body.Substring(system.Length + 1) : body;
        }
    }

    public class RouteHop
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public long Address { get; set; }
        public double[] StarPos { get; set; }
        public string StarClass { get; set; }
        public double JumpLy { get; set; }
        public bool Scoopable => !string.IsNullOrEmpty(StarClass) && "KGBFOAM".IndexOf(StarClass[0]) >= 0 && StarClass.Length == 1;
        public bool Neutron => StarClass == "N";
        public bool WhiteDwarf => !string.IsNullOrEmpty(StarClass) && StarClass.StartsWith("D");
    }

    public static class NavRoute
    {
        public static string DefaultJournalFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "Frontier Developments", "Elite Dangerous");

        public static List<RouteHop> Parse(string json)
        {
            var hops = new List<RouteHop>();
            var root = JObject.Parse(json);
            if (!(root["Route"] is JArray route)) return hops;
            double[] previous = null;
            foreach (var item in route.OfType<JObject>())
            {
                var pos = (item["StarPos"] as JArray)?.Select(v => (double)v).ToArray();
                var hop = new RouteHop
                {
                    Index = hops.Count,
                    Name = (string)item["StarSystem"],
                    Address = (long?)item["SystemAddress"] ?? 0,
                    StarPos = pos != null && pos.Length == 3 ? pos : null,
                    StarClass = (string)item["StarClass"]
                };
                if (previous != null && hop.StarPos != null) hop.JumpLy = LocationsData.Distance(previous, hop.StarPos) ?? 0;
                previous = hop.StarPos ?? previous;
                hops.Add(hop);
            }

            return hops;
        }

        public static List<RouteHop> Load(string folder, out DateTime modified)
        {
            modified = DateTime.MinValue;
            var path = Path.Combine(folder ?? DefaultJournalFolder, "NavRoute.json");
            if (!File.Exists(path)) return new List<RouteHop>();
            modified = File.GetLastWriteTimeUtc(path);
            // the game may be writing it: read shared
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                var text = reader.ReadToEnd();
                return string.IsNullOrWhiteSpace(text) ? new List<RouteHop>() : Parse(text);
            }
        }

        public static string StarColorKey(string starClassOrSubType)
        {
            return starClassOrSubType ?? "";
        }

        public static string Format(double v) => v.ToString("N2", CultureInfo.CurrentCulture);
    }
}
