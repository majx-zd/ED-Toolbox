using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class LocationDef
    {
        public string Category { get; set; }
        public string Name { get; set; }
        public string System { get; set; }
        public string Body { get; set; }
        public List<string> Materials { get; set; } = new List<string>();
        public List<string> Tags { get; set; } = new List<string>();
        public string Notes { get; set; }
        public string Surface { get; set; }
        public string Source { get; set; }

        /// <summary>Engineer name for engineer entries ("Name - Base").</summary>
        public string EngineerName => Category != null && Category.StartsWith("Engineer") ? Name.Split(new[] { " - " }, StringSplitOptions.None)[0] : null;

        public IEnumerable<string> AllMaterials => Materials.Concat(Tags);
    }

    public static class LocationsData
    {
        private static List<LocationDef> all;

        public static List<LocationDef> All
        {
            get
            {
                if (all == null)
                {
                    using (var stream = typeof(LocationsData).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.locations.json"))
                    using (var reader = new StreamReader(stream))
                    {
                        all = Parse(reader.ReadToEnd());
                    }
                }

                return all;
            }
        }

        public static List<LocationDef> Parse(string json)
        {
            var root = JObject.Parse(json);
            return root["locations"].ToObject<List<LocationDef>>();
        }

        public static double? Distance(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length != 3 || b.Length != 3) return null;
            var dx = a[0] - b[0];
            var dy = a[1] - b[1];
            var dz = a[2] - b[2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }

    public class EdsmStation
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public double? DistanceToArrival { get; set; }
        public string Economy { get; set; }
        public string Allegiance { get; set; }
        public string Faction { get; set; }
        public bool HaveMarket { get; set; }
        public bool HaveShipyard { get; set; }
        public bool HaveOutfitting { get; set; }
        public List<string> OtherServices { get; set; } = new List<string>();

        public string Services
        {
            get
            {
                var list = new List<string>();
                if (HaveMarket) list.Add("Market");
                if (HaveOutfitting) list.Add("Outfitting");
                if (HaveShipyard) list.Add("Shipyard");
                list.AddRange(OtherServices);
                return string.Join(", ", list);
            }
        }
    }

    /// <summary>
    /// Minimal client for EDSM (www.edsm.net) public API: system coordinates and stations.
    /// Coordinates are cached on disk (%APPDATA%\EDEngineer\edsm-coordinates.json) since they never change.
    /// </summary>
    public static class Edsm
    {
        private static readonly HttpClient http;
        private static Dictionary<string, double[]> cache;
        private static readonly object cacheLock = new object();

        static Edsm()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
                // older frameworks
            }

            http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EDEngineer-Outfitting/1.0");
        }

        private static string CachePath => Path.Combine(BuildStore.Folder, "edsm-coordinates.json");

        private static Dictionary<string, double[]> Cache
        {
            get
            {
                lock (cacheLock)
                {
                    if (cache == null)
                    {
                        try
                        {
                            cache = File.Exists(CachePath)
                                ? JsonConvert.DeserializeObject<Dictionary<string, double[]>>(File.ReadAllText(CachePath))
                                : null;
                        }
                        catch
                        {
                            cache = null;
                        }

                        cache = new Dictionary<string, double[]>(cache ?? new Dictionary<string, double[]>(), StringComparer.OrdinalIgnoreCase);
                    }

                    return cache;
                }
            }
        }

        public static double[] CachedCoordinates(string system)
        {
            if (string.IsNullOrWhiteSpace(system)) return null;
            lock (cacheLock)
            {
                return Cache.TryGetValue(system.Trim(), out var c) ? c : null;
            }
        }

        public static void Remember(string system, double[] coords)
        {
            if (string.IsNullOrWhiteSpace(system) || coords == null || coords.Length != 3) return;
            lock (cacheLock)
            {
                Cache[system.Trim()] = coords;
            }
        }

        private static void SaveCache()
        {
            try
            {
                lock (cacheLock)
                {
                    File.WriteAllText(CachePath, JsonConvert.SerializeObject(Cache));
                }
            }
            catch
            {
                // cache only
            }
        }

        public static string SystemsUrl(IEnumerable<string> systems)
        {
            return "https://www.edsm.net/api-v1/systems?showCoordinates=1&" +
                   string.Join("&", systems.Select(s => "systemName[]=" + Uri.EscapeDataString(s)));
        }

        public static string StationsUrl(string system)
        {
            return "https://www.edsm.net/api-system-v1/stations?systemName=" + Uri.EscapeDataString(system);
        }

        /// <summary>Parses an api-v1/systems response into name -> coordinates (systems without known coordinates are skipped).</summary>
        public static Dictionary<string, double[]> ParseSystems(string json)
        {
            var result = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            var token = JToken.Parse(json);
            if (!(token is JArray array)) return result;
            foreach (var item in array.OfType<JObject>())
            {
                var name = (string)item["name"];
                var coords = item["coords"] as JObject;
                if (name == null || coords == null) continue;
                result[name] = new[] { (double)coords["x"], (double)coords["y"], (double)coords["z"] };
            }

            return result;
        }

        public static List<EdsmStation> ParseStations(string json, out string systemName)
        {
            systemName = null;
            var result = new List<EdsmStation>();
            var token = JToken.Parse(json);
            if (!(token is JObject root)) return result;
            systemName = (string)root["name"];
            if (!(root["stations"] is JArray stations)) return result;
            foreach (var s in stations.OfType<JObject>())
            {
                var station = new EdsmStation
                {
                    Name = (string)s["name"],
                    Type = (string)s["type"],
                    DistanceToArrival = s["distanceToArrival"]?.Type == JTokenType.Integer || s["distanceToArrival"]?.Type == JTokenType.Float ? (double?)s["distanceToArrival"] : null,
                    Economy = (string)s["economy"],
                    Allegiance = (string)s["allegiance"],
                    Faction = (string)s["controllingFaction"]?["name"],
                    HaveMarket = s["haveMarket"]?.Type == JTokenType.Boolean && (bool)s["haveMarket"],
                    HaveShipyard = s["haveShipyard"]?.Type == JTokenType.Boolean && (bool)s["haveShipyard"],
                    HaveOutfitting = s["haveOutfitting"]?.Type == JTokenType.Boolean && (bool)s["haveOutfitting"]
                };
                if (s["otherServices"] is JArray other) station.OtherServices = other.Select(o => (string)o).Where(o => o != null).ToList();
                result.Add(station);
            }

            return result;
        }

        /// <summary>Fetches (and caches) coordinates for the given systems; unknown systems are simply missing.</summary>
        public static async Task<int> FetchCoordinatesAsync(IEnumerable<string> systems)
        {
            var missing = systems.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())
                                 .Distinct(StringComparer.OrdinalIgnoreCase)
                                 .Where(s => CachedCoordinates(s) == null).ToList();
            var found = 0;
            for (var i = 0; i < missing.Count; i += 25)
            {
                var json = await http.GetStringAsync(SystemsUrl(missing.Skip(i).Take(25))).ConfigureAwait(false);
                foreach (var kv in ParseSystems(json))
                {
                    Remember(kv.Key, kv.Value);
                    found++;
                }
            }

            if (found > 0) SaveCache();
            return found;
        }

        public static async Task<List<EdsmStation>> FetchStationsAsync(string system)
        {
            var json = await http.GetStringAsync(StationsUrl(system)).ConfigureAwait(false);
            return ParseStations(json, out _);
        }
    }
}

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>Who first reported bodies to EDSM (the closest public record of "discovered by").</summary>
    public static class EdsmDiscovery
    {
        public class Discovery
        {
            public string Body;
            public int? BodyId;
            public string Commander;
            public DateTime? Date;
            public double? DistanceLs;
            public bool MainStar;
        }

        private static readonly System.Net.Http.HttpClient http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly Dictionary<string, List<Discovery>> cache = new Dictionary<string, List<Discovery>>(StringComparer.OrdinalIgnoreCase);

        public static async System.Threading.Tasks.Task<List<Discovery>> BodiesAsync(string system, System.Threading.CancellationToken token)
        {
            lock (cache)
                if (cache.TryGetValue(system, out var c)) return c;
            var json = await http.GetStringAsync("https://www.edsm.net/api-system-v1/bodies?systemName=" + Uri.EscapeDataString(system), token).ConfigureAwait(false);
            var list = new List<Discovery>();
            if (Newtonsoft.Json.Linq.JToken.Parse(json) is Newtonsoft.Json.Linq.JObject o)
                foreach (var b in o["bodies"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray())
                    list.Add(new Discovery
                    {
                        Body = (string)b["name"], BodyId = (int?)b["bodyId"], Commander = (string)b["discovery"]?["commander"],
                        Date = DateTime.TryParse((string)b["discovery"]?["date"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : (DateTime?)null,
                        DistanceLs = (double?)b["distanceToArrival"], MainStar = (bool?)b["isMainStar"] == true
                    });
            lock (cache) cache[system] = list;
            return list;
        }

        public static async System.Threading.Tasks.Task<double[]> CoordinatesAsync(string system, System.Threading.CancellationToken token)
        {
            var c = Edsm.CachedCoordinates(system);
            if (c != null) return c;
            var json = await http.GetStringAsync(Edsm.SystemsUrl(new[] { system }), token).ConfigureAwait(false);
            var found = Edsm.ParseSystems(json);
            foreach (var kv in found) Edsm.Remember(kv.Key, kv.Value);
            return found.FirstOrDefault(kv => string.Equals(kv.Key, system, StringComparison.OrdinalIgnoreCase)).Value;
        }
    }
}
