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
        public int Sites { get; set; }
        public int Geological { get; set; }
        public int Biological { get; set; }
        public string Reserve { get; set; }
        public DateTime? Updated { get; set; }
        /// <summary>Raw material share in %, biggest first.</summary>
        public List<KeyValuePair<string, double>> Materials { get; set; } = new List<KeyValuePair<string, double>>();

        public double Share(string material) => Materials.FirstOrDefault(m => string.Equals(m.Key, material, StringComparison.OrdinalIgnoreCase)).Value;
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
                    if (b == null || b.Sites < Math.Max(1, q.MinSites)) continue;
                    if (q.BodyTypes.Count > 0 && !q.BodyTypes.Any(t => (b.SubType ?? "").IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    if (!string.IsNullOrEmpty(q.Material) && b.Share(q.Material) < q.MinShare) continue;
                    result.Add(b);
                }

                if (rows.Count < 100 || (byShare && lowest < q.MinShare)) break;
            }

            return result.OrderBy(b => b.Distance).ThenBy(b => b.DistanceLs ?? 0).Take(q.Max).ToList();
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
