using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>One ring with mining hotspots, from a Spansh body search.</summary>
    public class HotspotRing
    {
        public string System { get; set; }
        public long SystemId64 { get; set; }
        public double[] Coords { get; set; }
        public string Body { get; set; }
        public string Ring { get; set; }
        /// <summary>Metallic, Metal Rich, Rocky or Icy.</summary>
        public string RingType { get; set; }
        /// <summary>Pristine, Major, Common, Low, Depleted (null when nobody reported it).</summary>
        public string Reserve { get; set; }
        public double Distance { get; set; }
        public double? DistanceLs { get; set; }
        public DateTime? Updated { get; set; }
        public Dictionary<string, int> Signals { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public string ControllingPower { get; set; }

        public int Count(string mineral) => mineral != null && Signals.TryGetValue(mineral, out var c) ? c : 0;
        public int Total => Signals.Values.Sum();

        /// <summary>Short ring label: "A Ring" from "TZ Arietis 3 A Ring".</summary>
        public string RingShort => Body != null && Ring != null && Ring.StartsWith(Body + " ", StringComparison.OrdinalIgnoreCase) ? Ring.Substring(Body.Length + 1) : Ring;
    }

    /// <summary>A landable body with surface mining sites ("Planetary Mining Location" signals).</summary>
    public class SurfaceMiningBody
    {
        public string System { get; set; }
        public long SystemId64 { get; set; }
        public string Body { get; set; }
        public string SubType { get; set; }
        public double Distance { get; set; }
        public double? DistanceLs { get; set; }
        public double? Gravity { get; set; }
        public double? Temperature { get; set; }
        public string Atmosphere { get; set; }
        public string Volcanism { get; set; }
        /// <summary>From your own journal scans (Spansh doesn't have this body's mining sites yet).</summary>
        public bool FromJournal { get; set; }
        public int Sites { get; set; }
        public int Geological { get; set; }
        public int Biological { get; set; }
        public string Reserve { get; set; }
        public DateTime? Updated { get; set; }
        /// <summary>Raw material share in %, biggest first.</summary>
        public List<KeyValuePair<string, double>> Materials { get; set; } = new List<KeyValuePair<string, double>>();

        public double Share(string material) => Materials.FirstOrDefault(m => string.Equals(m.Key, material, StringComparison.OrdinalIgnoreCase)).Value;

        /// <summary>Surface ground types this body offers (its type, plus volcanic ground when it has rocky / metallic / silicate volcanism).</summary>
        public List<string> Grounds => SurfaceMinerals.Grounds(SubType, Volcanism);

        /// <summary>What Rhino mining sites on this kind of body tend to hold (community odds), best first.</summary>
        public List<KeyValuePair<string, double>> LikelyMinerals => SurfaceMinerals.Likely(SubType, Volcanism);
    }

    /// <summary>
    /// Which minerals Rhino surface mining sites hold, by the ground they sit on. The journal and Spansh only record how
    /// many "Planetary Mining Location" signals a body has, not what each holds (the game shows that only in orbital cruise),
    /// so this uses community odds: CMDR Grumlop's survey, compiled on the ED Field Manual "Surface Mining Prospecting"
    /// page (September 2026, CC BY-SA 4.0). % = share of sampled sites on that ground that had the mineral.
    /// </summary>
    public static class SurfaceMinerals
    {
        public const string Icy = "Icy", RockyIce = "Rocky ice", Rocky = "Rocky", MetalRich = "Metal rich", Hmc = "High metal content", Magma = "Volcanic (magma)", Silicate = "Volcanic (silicate)";
        public const string Source = "Community odds from CMDR Grumlop's survey (ED Field Manual, Surface Mining Prospecting): the share of sampled mining sites on that ground that had the mineral. Not official rates; the game shows a site's real minerals when you select it in orbital cruise.";

        public static readonly Dictionary<string, Dictionary<string, double>> Table = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Diamond"] = G((MetalRich, 29.8), (Magma, 8.8), (Hmc, 3.8), (Rocky, 1.4), (Silicate, 1.4)),
            ["Ruby"] = G((Magma, 12.3), (MetalRich, 6.1), (Hmc, 3.8), (Silicate, 3.4), (Rocky, 1.4)),
            ["Sapphire"] = G((Magma, 17.5), (MetalRich, 7.9), (Silicate, 6.8), (Hmc, 6.2), (Rocky, 1.4)),
            ["Iridium"] = G((MetalRich, 29.8), (Hmc, 16.2)),
            ["Osmium"] = G((Hmc, 39.4), (MetalRich, 33.3)),
            ["Platinum"] = G((MetalRich, 46.5), (Hmc, 34.4)),
            ["Rhodplumsite"] = G((MetalRich, 10.5), (Hmc, 3.8)),
            ["Alexandrite"] = G((Magma, 35.1), (Silicate, 7.5), (Rocky, 2.8)),
            ["Bastnasite"] = G((Magma, 42.1), (Rocky, 9.1), (Silicate, 8.2)),
            ["Grandidierite"] = G((Rocky, 11.9), (Silicate, 11.6), (Magma, 7.0)),
            ["Helium"] = G((Silicate, 51.0), (Rocky, 10.5), (MetalRich, 5.3), (Magma, 5.3), (Hmc, 5.0)),
            ["Jadeite"] = G((Silicate, 56.5), (Rocky, 21.7), (Magma, 10.5)),
            ["Low Temperature Diamonds"] = G((Icy, 26.6), (RockyIce, 7.1), (Rocky, 4.2), (Silicate, 4.1), (Magma, 3.5)),
            ["Magnesite"] = G((Rocky, 43.4), (Silicate, 30.6), (Magma, 21.1)),
            ["Monazite"] = G((Magma, 45.6), (Silicate, 8.2), (Rocky, 2.1)),
            ["Olivine"] = G((Magma, 56.1), (RockyIce, 14.3), (Silicate, 12.2), (Rocky, 6.3)),
            ["Periclase Dunite"] = G((Rocky, 11.9), (Silicate, 4.1), (Magma, 1.8)),
            ["Quartz Pyroxenite"] = G((Magma, 17.5), (Silicate, 4.1)),
            ["Serendibite"] = G((Magma, 31.6), (Silicate, 5.4), (Rocky, 2.8)),
            ["Thortveitite"] = G((Silicate, 10.2), (Rocky, 9.8), (Magma, 5.3)),
            ["Deuterium"] = G((Icy, 54.0), (RockyIce, 35.7), (Rocky, 6.3), (Silicate, 2.0)),
            ["Helium-3"] = G((Icy, 16.9))
        };

        public static IEnumerable<string> Minerals => Table.Keys.OrderBy(k => k);

        private static Dictionary<string, double> G(params (string ground, double pct)[] g) => g.ToDictionary(x => x.ground, x => x.pct, StringComparer.OrdinalIgnoreCase);

        private static string Norm(string s) => (s ?? "").Replace('-', ' ').ToLowerInvariant();

        public static List<string> Grounds(string subType, string volcanism)
        {
            var list = new List<string>();
            var t = Norm(subType);
            if (t.Contains("rocky ice")) list.Add(RockyIce);
            else if (t.Contains("icy")) list.Add(Icy);
            else if (t.Contains("metal rich")) list.Add(MetalRich);
            else if (t.Contains("high metal")) list.Add(Hmc);
            else if (t.Contains("rocky")) list.Add(Rocky);
            var v = Norm(volcanism);
            if (v.Contains("silicate")) list.Add(Silicate);
            if (v.Contains("magma") && (v.Contains("rocky") || v.Contains("metallic") || v.Contains("silicate"))) list.Add(Magma);
            return list;
        }

        public static List<KeyValuePair<string, double>> Likely(string subType, string volcanism)
        {
            var grounds = Grounds(subType, volcanism);
            return Table.Select(kv => new KeyValuePair<string, double>(kv.Key, grounds.Select(g => kv.Value.TryGetValue(g, out var p) ? p : 0).DefaultIfEmpty(0).Max()))
                .Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ToList();
        }

        public static double Odds(string mineral, string subType, string volcanism) => Likely(subType, volcanism).FirstOrDefault(k => string.Equals(k.Key, mineral, StringComparison.OrdinalIgnoreCase)).Value;

        /// <summary>Spansh body sub types that can carry a mineral's ground (volcanic grounds sit on rocky / metallic bodies).</summary>
        public static List<string> SpanshSubTypes(string mineral)
        {
            var result = new List<string>();
            if (!Table.TryGetValue(mineral, out var grounds)) return result;
            void Add(string s) { if (!result.Contains(s)) result.Add(s); }
            foreach (var g in grounds.Keys)
            {
                if (g == Icy) Add("Icy body");
                else if (g == RockyIce) Add("Rocky Ice world");
                else if (g == Rocky) Add("Rocky body");
                else if (g == MetalRich) Add("Metal-rich body");
                else if (g == Hmc) Add("High metal content world");
                else { Add("Rocky body"); Add("High metal content world"); Add("Metal-rich body"); }
            }

            return result;
        }
    }

    public class HotspotQuery
    {
        public string Reference { get; set; }
        public double Radius { get; set; } = 100;
        /// <summary>Hotspot minerals the ring must carry (all of them, in the same ring). Empty = any hotspot.</summary>
        public List<string> Minerals { get; set; } = new List<string>();
        /// <summary>Minimum hotspots of the (first) mineral in that one ring: 2+ = a double hotspot, the overlap candidates.</summary>
        public int MinCount { get; set; } = 1;
        /// <summary>Ring types to keep (empty = all).</summary>
        public List<string> RingTypes { get; set; } = new List<string>();
        /// <summary>Reserve levels to keep (empty = all).</summary>
        public List<string> Reserves { get; set; } = new List<string>();
        public double? MaxLs { get; set; }
        public int Max { get; set; } = 150;
    }

    public class SurfaceQuery
    {
        public string Reference { get; set; }
        public double Radius { get; set; } = 50;
        public int MinSites { get; set; } = 1;
        /// <summary>Raw material the body should be rich in (null = any) and its minimum share in %.</summary>
        public string Material { get; set; }
        public double MinShare { get; set; }
        /// <summary>Rhino mineral the sites should be likely to hold (null = any), from <see cref="SurfaceMinerals"/>.</summary>
        public string Mineral { get; set; }
        public double? MaxGravity { get; set; }
        public double? MaxLs { get; set; }
        /// <summary>Body sub types to keep, matched by "contains" (empty = all).</summary>
        public List<string> BodyTypes { get; set; } = new List<string>();
        public int Max { get; set; } = 100;
    }

    /// <summary>
    /// Mining hotspot search on Spansh's body search (POST api/bodies/search):
    ///  - rings[].signals carry the ring hotspots players have mapped (DSS), filter "ring_signals" [{name,count:[min,max]}]
    ///  - body "reserve_level" = the ring reserves (Pristine / Major / Common / Low / Depleted)
    ///  - body signals "Planetary Mining Location" = surface mining sites; "materials" [{name,share}] = raw material shares
    /// Spansh filters per body, so ring type, "same ring" and double-hotspot checks run here on each ring.
    /// </summary>
    public static partial class Spansh
    {
        public static readonly string[] HotspotMinerals =
        {
            "Platinum", "Painite", "Low Temperature Diamonds", "Void Opal", "Tritium", "Monazite", "Musgravite", "Alexandrite", "Benitoite",
            "Grandidierite", "Rhodplumsite", "Serendibite", "Bromellite", "Osmium", "Palladium", "Gold", "Silver", "Bertrandite", "Indite",
            "Gallite", "Coltan", "Samarium", "Praseodymium", "Lepidolite", "Uraninite", "Methane Clathrate", "Lithium Hydroxide", "Rutile", "Bauxite", "Water"
        };

        public static readonly string[] RingTypeNames = { "Metallic", "Metal Rich", "Rocky", "Icy" };
        public static readonly string[] ReserveNames = { "Pristine", "Major", "Common", "Low", "Depleted" };

        public static readonly string[] RawMaterials =
        {
            "Antimony", "Arsenic", "Boron", "Cadmium", "Carbon", "Chromium", "Germanium", "Iron", "Lead", "Manganese", "Mercury", "Molybdenum",
            "Nickel", "Niobium", "Phosphorus", "Polonium", "Rhenium", "Ruthenium", "Selenium", "Sulphur", "Technetium", "Tellurium", "Tin",
            "Tungsten", "Vanadium", "Yttrium", "Zinc", "Zirconium"
        };

        public const string SurfaceSignal = "Planetary Mining Location";

        /// <summary>Which ring types each hotspot mineral can appear in (from the game's ring compositions).</summary>
        public static readonly Dictionary<string, string[]> MineralRings = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Platinum"] = new[] { "Metallic", "Metal Rich" }, ["Painite"] = new[] { "Metallic", "Metal Rich" }, ["Osmium"] = new[] { "Metallic", "Metal Rich" },
            ["Palladium"] = new[] { "Metallic", "Metal Rich" }, ["Gold"] = new[] { "Metallic", "Metal Rich" }, ["Silver"] = new[] { "Metallic", "Metal Rich" },
            ["Low Temperature Diamonds"] = new[] { "Icy" }, ["Void Opal"] = new[] { "Icy" }, ["Tritium"] = new[] { "Icy" }, ["Bromellite"] = new[] { "Icy" },
            ["Grandidierite"] = new[] { "Icy" }, ["Alexandrite"] = new[] { "Rocky", "Metal Rich", "Icy" }, ["Monazite"] = new[] { "Rocky", "Metal Rich", "Metallic" },
            ["Musgravite"] = new[] { "Rocky", "Metal Rich" }, ["Benitoite"] = new[] { "Rocky", "Metal Rich" }, ["Rhodplumsite"] = new[] { "Metal Rich", "Metallic" },
            ["Serendibite"] = new[] { "Rocky", "Metal Rich" }
        };

        private static JObject Range(int min, int max) => new JObject { ["comparison"] = "<=>", ["count"] = new JArray(min, max) };

        /// <summary>Rings with hotspots near the reference system, nearest first, filtered per ring.</summary>
        public static async Task<List<HotspotRing>> SearchHotspotRingsAsync(HotspotQuery q, IProgress<string> progress, CancellationToken token)
        {
            var extra = new JObject();
            var signals = new JArray();
            if (q.Minerals.Count == 0) signals.Add(Range(1, 9999));
            for (var i = 0; i < q.Minerals.Count; i++)
            {
                var r = Range(i == 0 ? Math.Max(1, q.MinCount) : 1, 9999);
                r["name"] = q.Minerals[i];
                signals.Add(r);
            }

            extra["ring_signals"] = signals;
            if (q.Reserves.Count > 0) extra["reserve_level"] = new JObject { ["value"] = new JArray(q.Reserves.ToArray()) };
            if (q.MaxLs.HasValue) extra["distance_to_arrival"] = new JObject { ["comparison"] = "<=>", ["value"] = new JArray(0, Math.Round(q.MaxLs.Value)) };

            var result = new List<HotspotRing>();
            for (var page = 0; result.Count < q.Max && page < 10; page++)
            {
                token.ThrowIfCancellationRequested();
                progress?.Report(page == 0 ? "Searching Spansh…" : $"Searching Spansh… {result.Count} rings so far");
                var json = await Post("/bodies/search", SearchBody(q.Reference, null, q.Radius, page, 100, extra), token).ConfigureAwait(false);
                var rows = json["results"] as JArray;
                if (rows == null || rows.Count == 0) break;
                foreach (var row in rows.OfType<JObject>())
                {
                    foreach (var ring in ParseHotspotRings(row))
                    {
                        if (!Matches(ring, q)) continue;
                        result.Add(ring);
                    }
                }

                if (rows.Count < 100) break;
            }

            return result.OrderBy(r => r.Distance).ThenBy(r => r.DistanceLs ?? 0).Take(q.Max).ToList();
        }

        public static bool Matches(HotspotRing ring, HotspotQuery q)
        {
            if (ring.Signals.Count == 0) return false;
            if (q.RingTypes.Count > 0 && !q.RingTypes.Any(t => string.Equals(t, ring.RingType, StringComparison.OrdinalIgnoreCase))) return false;
            for (var i = 0; i < q.Minerals.Count; i++)
            {
                if (ring.Count(q.Minerals[i]) < (i == 0 ? Math.Max(1, q.MinCount) : 1)) return false;
            }

            if (q.Minerals.Count == 0 && ring.Signals.Values.DefaultIfEmpty(0).Max() < Math.Max(1, q.MinCount)) return false;
            return true;
        }

        public static List<HotspotRing> ParseHotspotRings(JObject row)
        {
            var list = new List<HotspotRing>();
            if (!(row["rings"] is JArray rings)) return list;
            double[] coords = null;
            if (Num(row["system_x"]) is double x && Num(row["system_y"]) is double y && Num(row["system_z"]) is double z) coords = new[] { x, y, z };
            foreach (var r in rings.OfType<JObject>())
            {
                var map = ParseSignalMap(r["signals"]);
                if (map.Count == 0) continue;
                list.Add(new HotspotRing
                {
                    System = Str(row["system_name"]),
                    SystemId64 = LongOf(row["system_id64"]),
                    Coords = coords,
                    Body = Str(row["name"]),
                    Ring = Str(r["name"]),
                    RingType = Str(r["type"]),
                    Reserve = Str(row["reserve_level"]),
                    Distance = Num(row["distance"]) ?? 0,
                    DistanceLs = Num(row["distance_to_arrival"]),
                    Updated = (DateTime?)(r["signals_updated_at"] ?? row["updated_at"]),
                    ControllingPower = Str(row["system_controlling_power"]),
                    Signals = map
                });
            }

            return list;
        }

        /// <summary>Landable bodies with surface mining sites near the reference system, nearest first.</summary>
        public static async Task<List<SurfaceMiningBody>> SearchSurfaceMiningAsync(SurfaceQuery q, IProgress<string> progress, CancellationToken token)
        {
            var sig = Range(Math.Max(1, q.MinSites), 9999);
            sig["name"] = SurfaceSignal;
            var extra = new JObject { ["signals"] = new JArray(sig), ["is_landable"] = new JObject { ["value"] = true } };
            if (!string.IsNullOrEmpty(q.Material))
            {
                extra["materials"] = new JArray(new JObject { ["name"] = q.Material, ["comparison"] = "<=>", ["value"] = new JArray(0, 100) });
            }

            if (!string.IsNullOrEmpty(q.Mineral))
            {
                var subs = SurfaceMinerals.SpanshSubTypes(q.Mineral);
                if (subs.Count > 0) extra["subtype"] = new JObject { ["value"] = new JArray(subs.ToArray()) };
            }

            if (q.MaxGravity.HasValue) extra["gravity"] = new JObject { ["comparison"] = "<=>", ["value"] = new JArray(0, q.MaxGravity.Value) };
            if (q.MaxLs.HasValue) extra["distance_to_arrival"] = new JObject { ["comparison"] = "<=>", ["value"] = new JArray(0, Math.Round(q.MaxLs.Value)) };

            var byShare = !string.IsNullOrEmpty(q.Material) && q.MinShare > 0;
            var result = new List<SurfaceMiningBody>();
            for (var page = 0; result.Count < q.Max && page < 10; page++)
            {
                token.ThrowIfCancellationRequested();
                progress?.Report(page == 0 ? "Searching Spansh…" : $"Searching Spansh… {result.Count} bodies so far");
                var body = SearchBody(q.Reference, null, q.Radius, page, 100, extra);
                // Spansh's materials filter only checks that the body has the material (the share range is ignored),
                // so with a material we sort richest first and stop once shares drop under the minimum.
                if (byShare) body["sort"] = new JArray(new JObject { ["materials"] = new JArray(new JObject { ["name"] = q.Material, ["direction"] = "desc" }) });
                var json = await Post("/bodies/search", body, token).ConfigureAwait(false);
                var rows = json["results"] as JArray;
                if (rows == null || rows.Count == 0) break;
                var lowest = double.MaxValue;
                foreach (var row in rows.OfType<JObject>())
                {
                    var b = ParseSurfaceBody(row);
                    if (b != null && byShare) lowest = Math.Min(lowest, b.Share(q.Material));
                    if (!Keep(b, q)) continue;
                    result.Add(b);
                }

                if (rows.Count < 100 || (byShare && lowest < q.MinShare)) break;
            }

            return result.OrderBy(b => b.Distance).ThenBy(b => b.DistanceLs ?? 0).Take(q.Max).ToList();
        }

        public static bool Keep(SurfaceMiningBody b, SurfaceQuery q)
        {
            if (b == null || b.Sites < Math.Max(1, q.MinSites)) return false;
            if (q.BodyTypes.Count > 0 && !q.BodyTypes.Any(t => (b.SubType ?? "").Replace('-', ' ').IndexOf(t.Replace('-', ' '), StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            if (!string.IsNullOrEmpty(q.Material) && b.Share(q.Material) < q.MinShare) return false;
            if (!string.IsNullOrEmpty(q.Mineral) && SurfaceMinerals.Odds(q.Mineral, b.SubType, b.Volcanism) <= 0) return false;
            if (q.MaxGravity.HasValue && b.Gravity > q.MaxGravity) return false;
            if (q.MaxLs.HasValue && b.DistanceLs > q.MaxLs) return false;
            return true;
        }

        /// <summary>
        /// Bodies with mining sites from your own journal scans (FSSBodySignals / SAASignalsFound), for systems Spansh
        /// doesn't have the signals for yet. Distance is from the reference coordinates; systems without a position are skipped
        /// unless they are the reference system itself.
        /// </summary>
        public static List<SurfaceMiningBody> FromJournal(IEnumerable<ExploredSystem> systems, string reference, double[] referenceCoords, SurfaceQuery q)
        {
            var list = new List<SurfaceMiningBody>();
            foreach (var sys in systems)
            {
                if (sys == null) continue;
                double distance;
                if (string.Equals(sys.Name, reference, StringComparison.OrdinalIgnoreCase)) distance = 0;
                else if (referenceCoords != null && sys.StarPos != null && sys.StarPos.Length == 3)
                {
                    distance = Math.Sqrt(Enumerable.Range(0, 3).Sum(i => (sys.StarPos[i] - referenceCoords[i]) * (sys.StarPos[i] - referenceCoords[i])));
                }
                else continue;
                if (distance > q.Radius) continue;
                foreach (var body in sys.Bodies.Values)
                {
                    var sites = body.Signals.Where(kv => IsSurfaceSignal(kv.Key)).Sum(kv => kv.Value);
                    if (sites <= 0) continue;
                    var b = new SurfaceMiningBody
                    {
                        System = sys.Name,
                        SystemId64 = sys.Address,
                        Body = body.Name,
                        SubType = body.SubType,
                        Distance = distance,
                        DistanceLs = body.DistanceLs,
                        Gravity = body.Gravity,
                        Temperature = body.Temperature,
                        Atmosphere = body.Atmosphere,
                        Volcanism = body.Volcanism,
                        Sites = sites,
                        Geological = body.Count("Geological"),
                        Biological = body.Count("Biological"),
                        FromJournal = true,
                        Materials = body.Materials.Select(m => new KeyValuePair<string, double>(m.Key, m.Value)).OrderByDescending(m => m.Value).ToList()
                    };
                    if (Keep(b, q)) list.Add(b);
                }
            }

            return list;
        }

        /// <summary>"Planetary Mining Location" (Spansh, English journal) or the raw $PlanetaryMiningLocation_Name; key.</summary>
        public static bool IsSurfaceSignal(string name) => name != null && name.Replace(" ", "").IndexOf("PlanetaryMiningLocation", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Spansh results plus your own scans, one entry per body (Spansh first), nearest first.</summary>
        public static List<SurfaceMiningBody> Merge(List<SurfaceMiningBody> spansh, List<SurfaceMiningBody> journal, int max)
        {
            var names = new HashSet<string>(spansh.Select(b => b.Body ?? ""), StringComparer.OrdinalIgnoreCase);
            return spansh.Concat(journal.Where(b => !names.Contains(b.Body ?? ""))).OrderBy(b => b.Distance).ThenBy(b => b.DistanceLs ?? 0).Take(max).ToList();
        }

        public static SurfaceMiningBody ParseSurfaceBody(JObject row)
        {
            var signals = ParseSignalMap(row["signals"]);
            if (!signals.TryGetValue(SurfaceSignal, out var sites)) return null;
            var b = new SurfaceMiningBody
            {
                System = Str(row["system_name"]),
                SystemId64 = LongOf(row["system_id64"]),
                Body = Str(row["name"]),
                SubType = Str(row["subtype"]),
                Distance = Num(row["distance"]) ?? 0,
                DistanceLs = Num(row["distance_to_arrival"]),
                Gravity = Num(row["gravity"]),
                Temperature = Num(row["surface_temperature"]),
                Atmosphere = Str(row["atmosphere"]),
                Volcanism = Str(row["volcanism_type"]),
                Reserve = Str(row["reserve_level"]),
                Updated = (DateTime?)(row["signals_updated_at"] ?? row["updated_at"]),
                Sites = sites,
                Geological = signals.TryGetValue("Geological", out var g) ? g : 0,
                Biological = signals.TryGetValue("Biological", out var bio) ? bio : 0
            };
            if (row["materials"] is JArray mats)
            {
                b.Materials = mats.OfType<JObject>().Select(m => new KeyValuePair<string, double>(Str(m["name"]), Num(m["share"]) ?? 0))
                    .Where(m => m.Key != null).OrderByDescending(m => m.Value).ToList();
            }

            return b;
        }
    }
}
