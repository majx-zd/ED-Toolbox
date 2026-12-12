using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class NearBody
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string SubType { get; set; }
        public string Terraforming { get; set; }
        public bool MainStar { get; set; }
        public double? DistanceLs { get; set; }
        public long ScanValue { get; set; }
        public long MappingValue { get; set; }
        public List<KeyValuePair<string, int>> Landmarks { get; set; } = new List<KeyValuePair<string, int>>();
        public long Value => ScanValue + MappingValue;

        public bool Terraformable => !string.IsNullOrEmpty(Terraforming) && Terraforming.IndexOf("Terraform", StringComparison.OrdinalIgnoreCase) >= 0 && Terraforming.IndexOf("Not", StringComparison.OrdinalIgnoreCase) < 0;

        public bool IsValuable =>
            Value >= 500_000 ||
            SubType == "Earth-like world" || SubType == "Water world" || SubType == "Ammonia world" ||
            (Terraformable && Type != "Star");
    }

    public class NearStation
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Body { get; set; }
        public double? DistanceLs { get; set; }
        public int LargePads { get; set; }
        public int MediumPads { get; set; }
        public int SmallPads { get; set; }
        public string Economy { get; set; }
        public string Faction { get; set; }
        public List<string> Services { get; set; } = new List<string>();
        public List<string> Ships { get; set; } = new List<string>();
        public int OutfittingModules { get; set; }
        public long MarketId { get; set; }
        public List<MarketItem> Market { get; set; } = new List<MarketItem>();
        public List<string> Prohibited { get; set; } = new List<string>();
        public DateTime? MarketUpdated { get; set; }

        public bool Has(string service) => Services.Any(s => string.Equals(s, service, StringComparison.OrdinalIgnoreCase));
        public bool IsCarrier => Type != null && Type.IndexOf("Carrier", StringComparison.OrdinalIgnoreCase) >= 0;
        public bool IsSettlement => Type != null && (Type.IndexOf("Settlement", StringComparison.OrdinalIgnoreCase) >= 0 || Type == "Planetary Outpost" || Type == "Planetary Port" || Type == "Dockable Planet Station");

        public string Pads => LargePads > 0 ? "L" : MediumPads > 0 ? "M" : SmallPads > 0 ? "S" : "";

        /// <summary>Material trader type follows the station's economy.</summary>
        public string MaterialTraderType
        {
            get
            {
                switch (Economy)
                {
                    case "Extraction":
                    case "Refinery":
                        return "Raw";
                    case "Industrial":
                        return "Manufactured";
                    case "High Tech":
                    case "Military":
                        return "Encoded";
                    default:
                        return null;
                }
            }
        }
    }

    public class SignalBody
    {
        public string Name { get; set; }
        public string SubType { get; set; }
        public double? DistanceLs { get; set; }
        public bool Landable { get; set; }
        public double? Gravity { get; set; }
        public Dictionary<string, int> Signals { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<string> Genuses { get; set; } = new List<string>();
        public int Count(string signal) => Signals.TryGetValue(signal, out var c) ? c : 0;
    }

    public class RingHotspots
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public Dictionary<string, int> Signals { get; set; } = new Dictionary<string, int>();
    }

    public class NearSystem
    {
        public long Id64 { get; set; }
        public string Name { get; set; }
        public double[] Coords { get; set; }
        public double Distance { get; set; }
        public string ThargoidState { get; set; }
        public long Population { get; set; }
        public string Allegiance { get; set; }
        public string Government { get; set; }
        public string Security { get; set; }
        public string Economy { get; set; }
        public string Faction { get; set; }
        public string FactionState { get; set; }
        public string ControllingPower { get; set; }
        public string PowerState { get; set; }
        public List<string> Powers { get; set; } = new List<string>();
        public int BodyCount { get; set; }
        public long EstimatedScan { get; set; }
        public long EstimatedMapping { get; set; }
        public List<NearBody> Bodies { get; set; } = new List<NearBody>();
        public List<NearStation> Stations { get; set; } = new List<NearStation>();
        public List<SignalBody> SignalBodies { get; set; } = new List<SignalBody>();
        public string Updated { get; set; }
        /// <summary>Spansh "is_colonised": a player colony (claimed through system colonisation). Null when Spansh doesn't say.</summary>
        public bool? IsColonised { get; set; }
        /// <summary>Spansh "is_being_colonised": construction going on in the system right now.</summary>
        public bool IsBeingColonised { get; set; }
        /// <summary>Spansh "nearest_populated_distance" (only given for unpopulated systems).</summary>
        public double? NearestPopulated { get; set; }
        public bool NeedsPermit { get; set; }

        public string MainStar => Bodies.FirstOrDefault(b => b.MainStar)?.SubType ?? Bodies.FirstOrDefault(b => b.Type == "Star")?.SubType;
        public long Value => Math.Max(EstimatedScan + EstimatedMapping, Bodies.Sum(b => b.Value));
        public int BioSignals => SignalBodies.Sum(b => b.Count("Biological"));
        public int BioBodies => SignalBodies.Count(b => b.Count("Biological") > 0);
        public int GeoSignals => SignalBodies.Sum(b => b.Count("Geological"));
        public int ThargoidSignals => SignalBodies.Sum(b => b.Count("Thargoid"));
        public int GuardianSignals => SignalBodies.Sum(b => b.Count("Guardian"));
        public int HumanSignals => SignalBodies.Sum(b => b.Count("Human"));
        public int ValuableBodies => Bodies.Count(b => b.IsValuable);
        public bool Has(string service) => Stations.Any(s => s.Has(service));
        public int Settlements => Stations.Count(s => s.IsSettlement);
        public bool HasPowerplay => !string.IsNullOrEmpty(ControllingPower) || Powers.Count > 0;
    }

    /// <summary>Full system detail from a Spansh dump (fetched on demand when a system is selected).</summary>
    public class MarketItem
    {
        public string Name { get; set; }
        public string Category { get; set; }
        public long BuyPrice { get; set; }    // what you pay (0 = not sold here)
        public long SellPrice { get; set; }   // what you get
        public long MeanPrice { get; set; }
        public int Supply { get; set; }
        public int Demand { get; set; }
        public bool Rare { get; set; }

        private static long L(JToken t) => t == null || t.Type == JTokenType.Null ? 0 : (long)(double)t;

        public static List<MarketItem> ParseList(JArray arr)
        {
            var list = new List<MarketItem>();
            foreach (var c in arr?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var name = (string)(c["name"] ?? c["commodity"] ?? c["Name_Localised"] ?? c["Name"]);
                if (string.IsNullOrEmpty(name)) continue;
                list.Add(new MarketItem
                {
                    Name = name,
                    Category = (string)(c["category"] ?? c["Category_Localised"]),
                    BuyPrice = L(c["buyPrice"] ?? c["buy_price"] ?? c["BuyPrice"]),
                    SellPrice = L(c["sellPrice"] ?? c["sell_price"] ?? c["SellPrice"]),
                    MeanPrice = L(c["meanPrice"] ?? c["MeanPrice"]),
                    Supply = (int)L(c["supply"] ?? c["Stock"]),
                    Demand = (int)L(c["demand"] ?? c["Demand"]),
                    Rare = c["Rare"] != null && c["Rare"].Type == JTokenType.Boolean && (bool)c["Rare"]
                });
            }

            return list;
        }
    }

    public class MarketHit
    {
        public string Station { get; set; }
        public string System { get; set; }
        public long SystemId64 { get; set; }
        public string Type { get; set; }
        public double Distance { get; set; }
        public double? DistanceLs { get; set; }
        public bool LargePad { get; set; }
        public DateTime? Updated { get; set; }
        public MarketItem Item { get; set; }
    }

    public class SystemDetail
    {
        public List<SignalBody> SignalBodies { get; set; } = new List<SignalBody>();
        public List<RingHotspots> Rings { get; set; } = new List<RingHotspots>();
        public List<NearStation> Stations { get; set; } = new List<NearStation>();
        public List<NearBody> Bodies { get; set; } = new List<NearBody>();
        public List<string> Landable { get; set; } = new List<string>();
        public string ControllingPower { get; set; }
        public string PowerState { get; set; }
        public List<string> Powers { get; set; } = new List<string>();
    }

    /// <summary>
    /// Client for the Spansh API (spansh.co.uk), which collects EDDN data from players' journals.
    ///  - POST api/systems/search : systems around a point with bodies (scan/mapping values), stations (services), powerplay
    ///  - POST api/bodies/search  : bodies with signals (biological / geological / human / thargoid / guardian, genuses)
    ///  - GET  api/dump/{id64}    : everything about one system (ring hotspots, settlements, full services)
    /// </summary>
    public static partial class Spansh
    {
        public const string Api = "https://spansh.co.uk/api";
        private static readonly HttpClient http;
        private static readonly Dictionary<long, SystemDetail> dumps = new Dictionary<long, SystemDetail>();

        static Spansh()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
                // older frameworks
            }

            http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EDEngineer-Outfitting/1.0");
        }

        // ------------------------------------------------------------------ requests

        public static JObject SearchBody(string referenceSystem, double[] referenceCoords, double radius, int page, int size, JObject extraFilters = null)
        {
            var filters = new JObject { ["distance"] = new JObject { ["min"] = 0, ["max"] = Math.Round(radius, 2) } };
            if (extraFilters != null)
            {
                foreach (var p in extraFilters.Properties()) filters[p.Name] = p.Value;
            }

            var body = new JObject
            {
                ["filters"] = filters,
                ["sort"] = new JArray(new JObject { ["distance"] = new JObject { ["direction"] = "asc" } }),
                ["size"] = size,
                ["page"] = page
            };
            if (referenceCoords != null && referenceCoords.Length == 3)
            {
                body["reference_coords"] = new JObject { ["x"] = referenceCoords[0], ["y"] = referenceCoords[1], ["z"] = referenceCoords[2] };
            }
            else
            {
                body["reference_system"] = referenceSystem;
            }

            return body;
        }

        private static async Task<JObject> Post(string path, JObject body, CancellationToken token)
        {
            using (var content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), Encoding.UTF8, "application/json"))
            using (var response = await http.PostAsync(Api + path, content, token).ConfigureAwait(false))
            {
                var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                JObject json = null;
                try
                {
                    json = JObject.Parse(text);
                }
                catch
                {
                    // not json
                }

                if (!response.IsSuccessStatusCode || json == null || json["error"] != null)
                {
                    var error = (string)json?["error"] ?? ((int)response.StatusCode + " " + response.ReasonPhrase);
                    throw new InvalidOperationException("Spansh: " + error);
                }

                return json;
            }
        }

        /// <summary>Systems within radius, nearest first, at most maxSystems (pages of 100).</summary>
        public static async Task<(List<NearSystem> systems, int total)> SearchSystemsAsync(string referenceSystem, double[] coords, double radius, int maxSystems, CancellationToken token)
        {
            var result = new List<NearSystem>();
            var seen = new HashSet<long>();
            var total = 0;
            for (var page = 0; result.Count < maxSystems; page++)
            {
                var json = await Post("/systems/search", SearchBody(referenceSystem, coords, radius, page, 100), token).ConfigureAwait(false);
                if (page == 0) total = (int?)json["count"] ?? 0;
                var rows = json["results"] as JArray;
                if (rows == null || rows.Count == 0) break;
                foreach (var s in ParseSystems(rows))
                {
                    if (seen.Add(s.Id64)) result.Add(s);
                }

                if (rows.Count < 100) break;
            }

            return (result, total);
        }

        /// <summary>Systems controlled by any of the given powers around a point, nearest first (pages of 100).</summary>
        public static async Task<List<NearSystem>> SearchPowerSystemsAsync(double[] coords, double radius, IEnumerable<string> powers, int maxSystems, CancellationToken token)
        {
            var extra = new JObject { ["controlling_power"] = new JObject { ["value"] = new JArray(powers.ToArray()) } };
            var result = new List<NearSystem>();
            for (var page = 0; result.Count < maxSystems; page++)
            {
                var json = await Post("/systems/search", SearchBody(null, coords, radius, page, 100, extra), token).ConfigureAwait(false);
                var rows = json["results"] as JArray;
                if (rows == null || rows.Count == 0) break;
                result.AddRange(ParseSystems(rows));
                if (rows.Count < 100) break;
            }

            return result;
        }

        /// <summary>Player-colonised systems around a point (Spansh "is_colonised" filter), nearest first.</summary>
        public static async Task<List<NearSystem>> SearchColonisedSystemsAsync(double[] coords, double radius, int maxSystems, CancellationToken token)
        {
            var extra = new JObject { ["is_colonised"] = new JObject { ["value"] = true } };
            var result = new List<NearSystem>();
            for (var page = 0; result.Count < maxSystems; page++)
            {
                var json = await Post("/systems/search", SearchBody(null, coords, radius, page, 250, extra), token).ConfigureAwait(false);
                var rows = json["results"] as JArray;
                if (rows == null || rows.Count == 0) break;
                result.AddRange(ParseSystems(rows));
                if (rows.Count < 250) break;
            }

            return result;
        }

        /// <summary>One page of player-colonised systems between two distances from a point (for loading the whole galaxy shell by shell).</summary>
        public static async Task<(List<NearSystem> systems, int total)> ColonisedShellPageAsync(double[] centre, double min, double max, int page, int size, CancellationToken token)
        {
            var body = new JObject
            {
                ["filters"] = new JObject
                {
                    ["distance"] = new JObject { ["min"] = Math.Round(min, 2), ["max"] = Math.Round(max, 2) },
                    ["is_colonised"] = new JObject { ["value"] = true }
                },
                ["sort"] = new JArray(new JObject { ["distance"] = new JObject { ["direction"] = "asc" } }),
                ["size"] = size,
                ["page"] = page,
                ["reference_coords"] = new JObject { ["x"] = centre[0], ["y"] = centre[1], ["z"] = centre[2] }
            };
            var json = await Post("/systems/search", body, token).ConfigureAwait(false);
            var rows = json["results"] as JArray;
            return (rows == null ? new List<NearSystem>() : ParseSystems(rows), (int?)json["count"] ?? 0);
        }

        /// <summary>Systems in a Thargoid war state around a point (Spansh "thargoid_war_state" filter).</summary>
        public static async Task<List<NearSystem>> SearchThargoidSystemsAsync(double[] coords, double radius, int maxSystems, CancellationToken token)
        {
            var extra = new JObject { ["thargoid_war_state"] = new JObject { ["value"] = new JArray(ThargoidWar.SpanshValues().ToArray()) } };
            var result = new List<NearSystem>();
            for (var page = 0; result.Count < maxSystems; page++)
            {
                var json = await Post("/systems/search", SearchBody(null, coords, radius, page, 100, extra), token).ConfigureAwait(false);
                var rows = json["results"] as JArray;
                if (rows == null || rows.Count == 0) break;
                var list = ParseSystems(rows);
                var states = rows.OfType<JObject>().Where(r => r["id64"] != null).GroupBy(r => LongOf(r["id64"])).ToDictionary(g => g.Key, g => Str(g.First()["thargoid_war_state"]));
                foreach (var s in list) s.ThargoidState = states.TryGetValue(s.Id64, out var st) ? st : null;
                result.AddRange(list);
                if (rows.Count < 100) break;
            }

            return result;
        }

        /// <summary>
        /// Stations near a point that buy or sell a commodity (Spansh station search). Each result carries the
        /// station's price for that commodity.
        /// </summary>
        public static async Task<List<MarketHit>> SearchMarketAsync(string referenceSystem, double[] coords, string commodity, bool buying, double radius, bool largePad, int max, CancellationToken token)
        {
            var key = buying ? "supply" : "demand";
            var extra = new JObject
            {
                ["market"] = new JArray(new JObject { ["name"] = commodity, [key] = new JObject { ["value"] = new JArray("1", "999999999"), ["comparison"] = "<=>" } })
            };
            if (largePad) extra["has_large_pad"] = new JObject { ["value"] = true };
            var body = SearchBody(referenceSystem, coords, radius, 0, Math.Min(100, max), extra);
            body["sort"] = new JArray(new JObject { [buying ? "market_buy_price" : "market_sell_price"] = new JArray(new JObject { ["name"] = commodity, ["direction"] = buying ? "asc" : "desc" }) });
            var json = await Post("/stations/search", body, token).ConfigureAwait(false);
            var hits = new List<MarketHit>();
            foreach (var row in (json["results"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var items = MarketItem.ParseList(row["market"] as JArray);
                var item = items.FirstOrDefault(i => string.Equals(i.Name, commodity, StringComparison.OrdinalIgnoreCase));
                if (item == null) continue;
                hits.Add(new MarketHit
                {
                    Station = Str(row["name"]),
                    System = Str(row["system_name"]),
                    SystemId64 = (long?)Num(row["system_id64"]) ?? 0,
                    Type = Str(row["type"]),
                    Distance = Num(row["distance"]) ?? 0,
                    DistanceLs = Num(row["distance_to_arrival"]),
                    LargePad = Bool(row["has_large_pad"]) || (IntOf(row["large_pads"]) > 0),
                    Updated = (DateTime?)(row["market_updated_at"] ?? row["updated_at"]),
                    Item = item
                });
            }

            return hits;
        }

        public class ServiceHit
        {
            public string Station { get; set; }
            public string System { get; set; }
            public double Distance { get; set; }
            public double? DistanceLs { get; set; }
            public string Type { get; set; }
            public string Economy { get; set; }
            public string Pads { get; set; }
            public string TraderType { get; set; }
        }

        private static readonly Dictionary<string, List<ServiceHit>> serviceCache = new Dictionary<string, List<ServiceHit>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The nearest stations with a service (e.g. "Interstellar Factors Contact"), nearest first. Cached per system.</summary>
        public static async Task<List<ServiceHit>> NearestServiceAsync(string referenceSystem, double[] coords, string service, int max, CancellationToken token)
        {
            var key = referenceSystem + "|" + service;
            lock (serviceCache)
                if (serviceCache.TryGetValue(key, out var c)) return c;
            var extra = new JObject { ["services"] = new JObject { ["value"] = new JArray(service) } };
            var json = await Post("/stations/search", SearchBody(referenceSystem, coords, 1000, 0, Math.Min(100, max), extra), token).ConfigureAwait(false);
            var hits = new List<ServiceHit>();
            foreach (var row in (json["results"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var type = Str(row["type"]);
                if (type != null && type.IndexOf("Carrier", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var st = new NearStation { Economy = Str(row["primary_economy"] ?? row["economy"]) };
                hits.Add(new ServiceHit
                {
                    Station = Str(row["name"]),
                    System = Str(row["system_name"]),
                    Distance = Num(row["distance"]) ?? 0,
                    DistanceLs = Num(row["distance_to_arrival"]),
                    Type = type,
                    Economy = st.Economy,
                    Pads = Bool(row["has_large_pad"]) || IntOf(row["large_pads"]) > 0 ? "L" : IntOf(row["medium_pads"]) > 0 ? "M" : "S",
                    TraderType = st.MaterialTraderType
                });
            }

            lock (serviceCache) serviceCache[key] = hits;
            return hits;
        }

        /// <summary>Bodies with at least one signal within radius, grouped by system id64.</summary>
        public static async Task<Dictionary<long, List<SignalBody>>> SearchSignalBodiesAsync(string referenceSystem, double[] coords, double radius, int maxBodies, CancellationToken token)
        {
            var result = new Dictionary<long, List<SignalBody>>();
            var extra = new JObject { ["signal_count"] = new JObject { ["comparison"] = "<=>", ["value"] = new JArray(1, 100000) } };
            var count = 0;
            for (var page = 0; count < maxBodies; page++)
            {
                var json = await Post("/bodies/search", SearchBody(referenceSystem, coords, radius, page, 100, extra), token).ConfigureAwait(false);
                var rows = json["results"] as JArray;
                if (rows == null || rows.Count == 0) break;
                foreach (var row in rows.OfType<JObject>())
                {
                    var id = (long?)row["system_id64"];
                    var body = ParseSignalBody(row);
                    if (id == null || body == null || body.Signals.Count == 0) continue;
                    if (!result.TryGetValue(id.Value, out var list)) result[id.Value] = list = new List<SignalBody>();
                    if (list.All(b => b.Name != body.Name)) list.Add(body);
                    count++;
                }

                if (rows.Count < 100) break;
            }

            return result;
        }

        private static readonly Dictionary<long, SystemLayout> layouts = new Dictionary<long, SystemLayout>();
        private static readonly HashSet<long> unknown = new HashSet<long>();

        /// <summary>Thrown when Spansh has no record of a system (often: nobody has explored it yet).</summary>
        public class NotFoundException : Exception
        {
            public NotFoundException(long id64) : base("Spansh has no data for this system (possibly undiscovered)") { Id64 = id64; }
            public long Id64 { get; }
        }

        public static bool IsKnownUnknown(long id64)
        {
            lock (dumps) return unknown.Contains(id64);
        }

        private static readonly Dictionary<string, long> idsByName = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A system's id64 from its name (Spansh search centred on the name, radius ~0). 0 = unknown.</summary>
        public static async Task<long> IdForNameAsync(string name, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;
            lock (idsByName)
                if (idsByName.TryGetValue(name, out var cached)) return cached;
            var (systems, _) = await SearchSystemsAsync(name, null, 0.5, 1, token).ConfigureAwait(false);
            var hit = systems.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) ?? systems.FirstOrDefault(s => s.Distance < 0.01);
            var id = hit?.Id64 ?? 0;
            lock (idsByName) idsByName[name] = id;
            return id;
        }

        public static SystemLayout CachedLayout(long id64)
        {
            lock (dumps) return layouts.TryGetValue(id64, out var l) ? l : null;
        }

        private static async Task Fetch(long id64, CancellationToken token)
        {
            lock (dumps)
            {
                if (dumps.ContainsKey(id64)) return;
                if (unknown.Contains(id64)) throw new NotFoundException(id64);
            }

            using (var response = await http.GetAsync(Api + "/dump/" + id64.ToString(CultureInfo.InvariantCulture), token).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    lock (dumps) unknown.Add(id64);
                    throw new NotFoundException(id64);
                }

                var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Spansh: " + (int)response.StatusCode + " " + response.ReasonPhrase);
                var json = JObject.Parse(text);
                var detail = ParseDump(json);
                var layout = SystemLayoutParser.Parse(json);
                lock (dumps)
                {
                    dumps[id64] = detail;
                    layouts[id64] = layout;
                }
            }
        }

        public static async Task<SystemDetail> DumpAsync(long id64, CancellationToken token)
        {
            await Fetch(id64, token).ConfigureAwait(false);
            lock (dumps) return dumps[id64];
        }

        public static async Task<SystemLayout> LayoutAsync(long id64, CancellationToken token)
        {
            await Fetch(id64, token).ConfigureAwait(false);
            lock (dumps) return layouts[id64];
        }

        // ------------------------------------------------------------------ parsing (public for tests)

        private static double? Num(JToken t) => t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float) ? (double?)null : (double)t;
        private static long LongOf(JToken t) => t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float) ? 0 : (long)(double)t;
        private static int IntOf(JToken t) => (int)LongOf(t);
        private static string Str(JToken t) => t == null || t.Type == JTokenType.Null ? null : t.Type == JTokenType.String ? (string)t : t.ToString();
        private static bool Bool(JToken t) => t != null && t.Type == JTokenType.Boolean && (bool)t;

        private static List<string> Strings(JToken t)
        {
            if (!(t is JArray a)) return new List<string>();
            return a.Select(x => x.Type == JTokenType.Object ? Str(x["name"]) : Str(x)).Where(x => !string.IsNullOrEmpty(x)).ToList();
        }

        public static List<NearSystem> ParseSystems(JArray rows)
        {
            var list = new List<NearSystem>();
            foreach (var r in rows.OfType<JObject>())
            {
                var id = r["id64"];
                if (id == null) continue;
                var s = new NearSystem
                {
                    Id64 = LongOf(id),
                    Name = Str(r["name"]),
                    Coords = Num(r["x"]).HasValue ? new[] { Num(r["x"]).Value, Num(r["y"]) ?? 0, Num(r["z"]) ?? 0 } : null,
                    Distance = Num(r["distance"]) ?? 0,
                    Population = LongOf(r["population"]),
                    Allegiance = Str(r["allegiance"]),
                    Government = Str(r["government"]),
                    Security = Str(r["security"]),
                    Economy = Str(r["primary_economy"]),
                    Faction = Str(r["controlling_minor_faction"]),
                    FactionState = Str(r["controlling_minor_faction_state"]),
                    ControllingPower = Str(r["controlling_power"]),
                    PowerState = Str(r["power_state"]),
                    Powers = Strings(r["power"]),
                    BodyCount = IntOf(r["body_count"]),
                    EstimatedScan = LongOf(r["estimated_scan_value"]),
                    EstimatedMapping = LongOf(r["estimated_mapping_value"]),
                    Updated = Str(r["updated_at"]),
                    IsColonised = r["is_colonised"] != null && r["is_colonised"].Type == JTokenType.Boolean ? (bool?)(bool)r["is_colonised"] : null,
                    IsBeingColonised = Bool(r["is_being_colonised"]),
                    NearestPopulated = Num(r["nearest_populated_distance"]),
                    NeedsPermit = Bool(r["needs_permit"])
                };

                if (r["bodies"] is JArray bodies)
                {
                    foreach (var b in bodies.OfType<JObject>())
                    {
                        var body = new NearBody
                        {
                            Name = Str(b["name"]),
                            Type = Str(b["type"]),
                            SubType = Str(b["subtype"]),
                            Terraforming = Str(b["terraforming_state"]),
                            MainStar = Bool(b["is_main_star"]),
                            DistanceLs = Num(b["distance_to_arrival"]),
                            ScanValue = LongOf(b["estimated_scan_value"]),
                            MappingValue = LongOf(b["estimated_mapping_value"])
                        };
                        if (b["landmarks"] is JArray landmarks)
                        {
                            foreach (var l in landmarks.OfType<JObject>())
                            {
                                var name = Str(l["subtype"]) ?? Str(l["type"]);
                                if (name != null) body.Landmarks.Add(new KeyValuePair<string, int>(name, Math.Max(1, IntOf(l["count"]))));
                            }
                        }

                        s.Bodies.Add(body);
                    }
                }

                if (s.BodyCount == 0) s.BodyCount = s.Bodies.Count;

                if (r["stations"] is JArray stations)
                {
                    foreach (var st in stations.OfType<JObject>())
                    {
                        s.Stations.Add(new NearStation
                        {
                            Name = Str(st["name"]),
                            Type = Str(st["type"]),
                            Body = Str(st["body_name"]),
                            DistanceLs = Num(st["distance_to_arrival"]),
                            LargePads = IntOf(st["large_pads"]) + (Bool(st["has_large_pad"]) && IntOf(st["large_pads"]) == 0 ? 1 : 0),
                            MediumPads = IntOf(st["medium_pads"]),
                            SmallPads = IntOf(st["small_pads"]),
                            Faction = Str(st["controlling_minor_faction"]),
                            Services = Strings(st["services"])
                        });
                    }
                }

                list.Add(s);
            }

            return list;
        }

        public static string CleanSignal(string name)
        {
            if (name == null) return null;
            var n = name;
            if (n.StartsWith("$SAA_SignalType_", StringComparison.OrdinalIgnoreCase)) n = n.Substring("$SAA_SignalType_".Length);
            n = n.TrimStart('$').TrimEnd(';');
            if (n.EndsWith("_Name", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 5);
            return n.Replace('_', ' ');
        }

        private static readonly Dictionary<string, string> genusNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Aleoids"] = "Aleoida", ["Bacterial"] = "Bacterium", ["Brancae"] = "Brain Trees", ["Cactoid"] = "Cactoida", ["Cactoids"] = "Cactoida",
            ["Clypeus"] = "Clypeus", ["Conchas"] = "Concha", ["Cone"] = "Bark Mounds", ["Electricae"] = "Electricae", ["Fonticulus"] = "Fonticulua",
            ["Fumerolas"] = "Fumerola", ["Fungoids"] = "Fungoida", ["Ground Struct Ice"] = "Crystalline Shards", ["Osseus"] = "Osseus",
            ["Recepta"] = "Recepta", ["Shrubs"] = "Frutexa", ["Sphere"] = "Anemone", ["Anemones"] = "Anemone", ["Stratum"] = "Stratum", ["Tubus"] = "Tubus",
            ["Tussocks"] = "Tussock", ["Tube"] = "Sinuous Tubers", ["Tubers"] = "Sinuous Tubers", ["Vents"] = "Amphora Plant", ["Amphora Plants"] = "Amphora Plant"
        };

        public static string CleanGenus(string name)
        {
            if (name == null) return null;
            var n = name.TrimStart('$').TrimEnd(';');
            if (n.StartsWith("Codex_Ent_", StringComparison.OrdinalIgnoreCase)) n = n.Substring("Codex_Ent_".Length);
            if (n.EndsWith("_Genus_Name", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - "_Genus_Name".Length);
            else if (n.EndsWith("_Name", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - "_Name".Length);
            n = n.Replace('_', ' ');
            return genusNames.TryGetValue(n, out var nice) ? nice : n;
        }

        /// <summary>Reads signals either as [{name,count}] (search) or {"$SAA_SignalType_X;":n} (dump).</summary>
        private static Dictionary<string, int> ParseSignalMap(JToken t)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (t is JArray a)
            {
                foreach (var o in a.OfType<JObject>())
                {
                    var n = CleanSignal(Str(o["name"]));
                    if (n != null) map[n] = (map.TryGetValue(n, out var c) ? c : 0) + Math.Max(1, IntOf(o["count"]));
                }
            }
            else if (t is JObject o)
            {
                foreach (var p in o.Properties())
                {
                    var n = CleanSignal(p.Name);
                    if (n != null) map[n] = (map.TryGetValue(n, out var c) ? c : 0) + Math.Max(1, IntOf(p.Value));
                }
            }

            return map;
        }

        public static SignalBody ParseSignalBody(JObject row)
        {
            var body = new SignalBody
            {
                Name = Str(row["name"]),
                SubType = Str(row["subtype"]) ?? Str(row["subType"]),
                DistanceLs = Num(row["distance_to_arrival"]) ?? Num(row["distanceToArrival"]),
                Landable = Bool(row["is_landable"]) || Bool(row["isLandable"]),
                Gravity = Num(row["gravity"])
            };
            var signals = row["signals"];
            JToken genuses = row["genuses"];
            if (signals is JObject so && (so["signals"] != null || so["genuses"] != null))
            {
                genuses = so["genuses"];
                signals = so["signals"];
            }

            body.Signals = ParseSignalMap(signals);
            body.Genuses = Strings(genuses).Select(CleanGenus).Distinct().ToList();
            return body;
        }

        private static NearStation ParseDumpStation(JObject st, string bodyName)
        {
            var station = ParseDumpStationCore(st, bodyName);
            try
            {
                station.MarketId = (long?)Num(st["id"]) ?? 0;
                if (st["market"] is JObject m)
                {
                    station.Market = MarketItem.ParseList(m["commodities"] as JArray);
                    station.Prohibited = Strings(m["prohibitedCommodities"]);
                    station.MarketUpdated = (DateTime?)m["updateTime"];
                }

                if (st["shipyard"] is JObject sy) station.Ships = Strings(sy["ships"]);
                if (st["outfitting"] is JObject of) station.OutfittingModules = (of["modules"] as JArray)?.Count ?? 0;
            }
            catch
            {
                // market is optional
            }

            return station;
        }

        private static NearStation ParseDumpStationCore(JObject st, string bodyName)
        {
            var pads = st["landingPads"] as JObject;
            return new NearStation
            {
                Name = Str(st["name"]),
                Type = Str(st["type"]),
                Body = bodyName,
                DistanceLs = Num(st["distanceToArrival"]),
                LargePads = IntOf(pads?["large"]),
                MediumPads = IntOf(pads?["medium"]),
                SmallPads = IntOf(pads?["small"]),
                Economy = Str(st["primaryEconomy"]) ?? (st["economies"] as JObject)?.Properties().OrderByDescending(p => Num(p.Value) ?? 0).Select(p => p.Name).FirstOrDefault(),
                Faction = Str(st["controllingFaction"]),
                Services = Strings(st["services"])
            };
        }

        public static SystemDetail ParseDump(JObject root)
        {
            var s = root["system"] as JObject ?? root;
            var d = new SystemDetail
            {
                ControllingPower = Str(s["controllingPower"]),
                PowerState = Str(s["powerState"]),
                Powers = Strings(s["powers"])
            };

            if (s["stations"] is JArray stations)
            {
                d.Stations.AddRange(stations.OfType<JObject>().Select(st => ParseDumpStation(st, null)));
            }

            if (s["bodies"] is JArray bodies)
            {
                foreach (var b in bodies.OfType<JObject>())
                {
                    var name = Str(b["name"]);
                    if (b["stations"] is JArray bst) d.Stations.AddRange(bst.OfType<JObject>().Select(st => ParseDumpStation(st, name)));

                    d.Bodies.Add(new NearBody
                    {
                        Name = name,
                        Type = Str(b["type"]),
                        SubType = Str(b["subType"]),
                        Terraforming = Str(b["terraformingState"]),
                        MainStar = Bool(b["mainStar"]),
                        DistanceLs = Num(b["distanceToArrival"])
                    });

                    if (Bool(b["isLandable"])) d.Landable.Add(name);

                    if (b["signals"] is JObject)
                    {
                        var sb = ParseSignalBody(b);
                        if (sb.Signals.Count > 0 || sb.Genuses.Count > 0) d.SignalBodies.Add(sb);
                    }

                    foreach (var ringList in new[] { b["rings"], b["belts"] })
                    {
                        if (!(ringList is JArray rings)) continue;
                        foreach (var r in rings.OfType<JObject>())
                        {
                            var signals = r["signals"] is JObject rs && rs["signals"] != null ? rs["signals"] : r["signals"];
                            var map = ParseSignalMap(signals);
                            if (map.Count > 0) d.Rings.Add(new RingHotspots { Name = Str(r["name"]), Type = Str(r["type"]), Signals = map });
                        }
                    }
                }
            }

            return d;
        }
    }
}
