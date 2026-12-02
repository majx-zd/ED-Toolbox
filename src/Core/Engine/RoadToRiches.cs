using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>Settings for a Road to Riches route (same knobs as spansh.co.uk/riches).</summary>
    public class RichesRequest
    {
        public string From { get; set; }
        public string To { get; set; }
        public double Range { get; set; } = 30;
        public double Radius { get; set; } = 25;
        public int MaxSystems { get; set; } = 25;
        public int MaxDistanceLs { get; set; } = 50000;
        public long MinValue { get; set; } = 300000;
        public bool UseMapping { get; set; } = true;
        public bool Loop { get; set; }
        public bool AvoidThargoids { get; set; } = true;
    }

    public class RichesBody
    {
        public string Name { get; set; }
        public string SubType { get; set; }
        public bool Terraformable { get; set; }
        public double DistanceLs { get; set; }
        public long ScanValue { get; set; }
        public long MappingValue { get; set; }
        public bool Scanned { get; set; }
        public bool Mapped { get; set; }

        [JsonIgnore] public long Value => ScanValue + MappingValue;

        /// <summary>Done: detail-scanned, and also DSS-mapped when the route counts mapping value.</summary>
        public bool Done(bool mapping) => mapping ? Mapped : Scanned || Mapped;

        [JsonIgnore]
        public string Short
        {
            get
            {
                var s = SubType ?? "Body";
                if (s.IndexOf("Earth", StringComparison.OrdinalIgnoreCase) >= 0) return "Earth-like";
                if (s.IndexOf("Ammonia", StringComparison.OrdinalIgnoreCase) >= 0) return "Ammonia world";
                if (s.IndexOf("Water world", StringComparison.OrdinalIgnoreCase) >= 0) return Terraformable ? "Terraformable water world" : "Water world";
                if (s.IndexOf("High metal", StringComparison.OrdinalIgnoreCase) >= 0) return Terraformable ? "Terraformable HMC" : "High metal content";
                return Terraformable ? "Terraformable " + s.ToLowerInvariant() : s;
            }
        }
    }

    public class RichesSystem
    {
        public string Name { get; set; }
        public long Id64 { get; set; }
        public int Jumps { get; set; }
        public double[] Coords { get; set; }
        public bool Visited { get; set; }
        public List<RichesBody> Bodies { get; set; } = new List<RichesBody>();

        [JsonIgnore] public long Value => Bodies.Sum(b => b.Value);
    }

    /// <summary>A planned route plus your progress on it (saved between runs).</summary>
    public class RichesRoute
    {
        public RichesRequest Request { get; set; } = new RichesRequest();
        public DateTime Created { get; set; }
        public List<RichesSystem> Systems { get; set; } = new List<RichesSystem>();

        [JsonIgnore] public IEnumerable<RichesBody> Bodies => Systems.SelectMany(s => s.Bodies);
        [JsonIgnore] public long Value => Systems.Sum(s => s.Value);
        [JsonIgnore] public int Jumps => Systems.Skip(1).Sum(s => s.Jumps);

        public bool SystemDone(RichesSystem s) => s.Bodies.Count == 0 ? s.Visited : s.Bodies.All(b => b.Done(Request.UseMapping));

        /// <summary>The first system on the route that still has work (skipping the start when it has no targets).</summary>
        [JsonIgnore]
        public RichesSystem Next => Systems.FirstOrDefault(s => s.Bodies.Count > 0 && !SystemDone(s)) ?? Systems.Skip(1).FirstOrDefault(s => !s.Visited);

        [JsonIgnore]
        public long Earned => Bodies.Sum(b => b.Done(Request.UseMapping) ? b.Value : b.Scanned ? b.ScanValue : 0);
    }

    /// <summary>
    /// Road to Riches: Spansh plans a route through nearby systems with high-value bodies to scan and map
    /// (terraformables, water, ammonia and earth-like worlds). POST api/riches/route returns a job id;
    /// GET api/results/{job} returns the route when it's done.
    /// </summary>
    public static class RoadToRiches
    {
        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        private static string FilePath => Path.Combine(BuildStore.Folder, "road-to-riches.json");

        static RoadToRiches()
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EDToolbox/2");
        }

        private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        public static async Task<RichesRoute> PlanAsync(RichesRequest r, IProgress<string> progress, CancellationToken token)
        {
            var form = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("from", r.From),
                new KeyValuePair<string, string>("range", N(r.Range)),
                new KeyValuePair<string, string>("radius", N(r.Radius)),
                new KeyValuePair<string, string>("max_results", r.MaxSystems.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("max_distance", r.MaxDistanceLs.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("min_value", r.MinValue.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("use_mapping_value", r.UseMapping ? "1" : "0"),
                new KeyValuePair<string, string>("avoid_thargoids", r.AvoidThargoids ? "1" : "0"),
                new KeyValuePair<string, string>("loop", r.Loop ? "1" : "0")
            };
            if (!string.IsNullOrWhiteSpace(r.To) && !r.Loop) form.Add(new KeyValuePair<string, string>("to", r.To.Trim()));

            JObject json;
            using (var content = new FormUrlEncodedContent(form))
            using (var response = await http.PostAsync(Spansh.Api + "/riches/route", content, token).ConfigureAwait(false))
                json = Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false), response);
            var job = (string)json["job"];
            if (string.IsNullOrEmpty(job)) throw new InvalidOperationException("Spansh: no job id returned");

            for (var i = 0; i < 90; i++)
            {
                await Task.Delay(i == 0 ? 1000 : 2000, token).ConfigureAwait(false);
                using (var response = await http.GetAsync(Spansh.Api + "/results/" + job, token).ConfigureAwait(false))
                    json = Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false), response);
                var status = (string)json["status"];
                if (status == "ok") return FromResult(r, json);
                progress?.Report(status == "queued" ? "Spansh is planning the route (queued)…" : "Spansh is planning the route…");
            }

            throw new TimeoutException("Spansh took too long to plan the route; try fewer systems or a smaller radius");
        }

        private static JObject Parse(string text, HttpResponseMessage response)
        {
            JObject json = null;
            try
            {
                json = JObject.Parse(text);
            }
            catch
            {
                // not json
            }

            if (json?["error"] != null) throw new InvalidOperationException("Spansh: " + (string)json["error"]);
            if (json == null || (!response.IsSuccessStatusCode && (int)response.StatusCode != 202))
                throw new InvalidOperationException("Spansh: " + (int)response.StatusCode + " " + response.ReasonPhrase);
            return json;
        }

        private static double D(JToken t) => t == null || t.Type == JTokenType.Null ? 0 : (double)t;

        /// <summary>Builds a route from Spansh's result (public for tests).</summary>
        public static RichesRoute FromResult(RichesRequest r, JObject json)
        {
            var route = new RichesRoute { Request = r, Created = DateTime.UtcNow };
            foreach (var s in (json["result"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                long.TryParse((string)s["id64"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id);
                var sys = new RichesSystem
                {
                    Name = (string)s["name"],
                    Id64 = id,
                    Jumps = (int?)s["jumps"] ?? 0,
                    Coords = new[] { D(s["x"]), D(s["y"]), D(s["z"]) }
                };
                foreach (var b in (s["bodies"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                {
                    sys.Bodies.Add(new RichesBody
                    {
                        Name = (string)b["name"],
                        SubType = (string)b["subtype"],
                        Terraformable = b["is_terraformable"]?.Type == JTokenType.Boolean && (bool)b["is_terraformable"],
                        DistanceLs = D(b["distance_to_arrival"]),
                        ScanValue = (long)D(b["estimated_scan_value"]),
                        MappingValue = r.UseMapping ? (long)D(b["estimated_mapping_value"]) : 0
                    });
                }

                sys.Bodies = sys.Bodies.OrderBy(b => b.DistanceLs).ToList();
                // with "loop" Spansh repeats the start at the end: keep it (it's the way home) but only once in a row
                if (route.Systems.Count > 0 && route.Systems[route.Systems.Count - 1].Id64 == sys.Id64 && sys.Bodies.Count == 0) continue;
                route.Systems.Add(sys);
            }

            return route;
        }

        // ------------------------------------------------------------------ the active route

        public static readonly object Sync = new object();
        private static RichesRoute current;
        private static bool started;

        /// <summary>Raised (on the journal thread) when the route or its progress changes.</summary>
        public static event Action Changed;

        /// <summary>Raised with the system just completed (all its targets scanned / mapped).</summary>
        public static event Action<RichesSystem> SystemCompleted;

        public static RichesRoute Current
        {
            get
            {
                lock (Sync) return current;
            }
            set
            {
                lock (Sync) current = value;
                Save(value);
                Changed?.Invoke();
            }
        }

        /// <summary>Loads the saved route and follows the live journal (called once at startup).</summary>
        public static void Start()
        {
            if (started) return;
            started = true;
            lock (Sync) current = Load();
            LiveJournal.Instance.JournalEvent += e =>
            {
                RichesSystem completed = null;
                lock (Sync)
                {
                    if (current == null) return;
                    var before = current.Systems.Where(s => s.Bodies.Count > 0 && current.SystemDone(s)).ToList();
                    if (!Apply(current, e)) return;
                    completed = current.Systems.FirstOrDefault(s => s.Bodies.Count > 0 && current.SystemDone(s) && !before.Contains(s));
                    Save(current);
                }

                Changed?.Invoke();
                if (completed != null) SystemCompleted?.Invoke(completed);
            };
        }

        // ------------------------------------------------------------------ progress from the journal

        /// <summary>Marks systems and bodies done from a live journal event. Returns true when something changed.</summary>
        public static bool Apply(RichesRoute route, JObject e)
        {
            if (route == null) return false;
            var name = (string)e["event"];
            switch (name)
            {
                case "FSDJump":
                case "CarrierJump":
                case "Location":
                {
                    var sys = (string)e["StarSystem"];
                    var addr = (long?)e["SystemAddress"] ?? 0;
                    var changed = false;
                    foreach (var s in route.Systems.Where(s => !s.Visited && ((addr != 0 && s.Id64 == addr) || string.Equals(s.Name, sys, StringComparison.OrdinalIgnoreCase))))
                    {
                        s.Visited = true;
                        changed = true;
                    }

                    return changed;
                }
                case "Scan":
                case "SAAScanComplete":
                {
                    var body = (string)e["BodyName"];
                    if (string.IsNullOrEmpty(body)) return false;
                    var changed = false;
                    foreach (var b in route.Bodies.Where(b => string.Equals(b.Name, body, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (name == "Scan")
                        {
                            // an FSS / nav-beacon scan is a detailed scan; the honk's AutoScan only counts when the body is already known
                            var type = (string)e["ScanType"];
                            if (type == "Basic") continue;
                            if (!b.Scanned) changed = true;
                            b.Scanned = true;
                        }
                        else
                        {
                            if (!b.Mapped || !b.Scanned) changed = true;
                            b.Mapped = true;
                            b.Scanned = true;
                        }
                    }

                    if (changed)
                        foreach (var s in route.Systems.Where(s => s.Bodies.Any(b => string.Equals(b.Name, body, StringComparison.OrdinalIgnoreCase))))
                            s.Visited = true;
                    return changed;
                }
            }

            return false;
        }

        // ------------------------------------------------------------------ storage

        public static RichesRoute Load()
        {
            try
            {
                if (File.Exists(FilePath)) return JsonConvert.DeserializeObject<RichesRoute>(File.ReadAllText(FilePath));
            }
            catch
            {
                // damaged file: start fresh
            }

            return null;
        }

        public static void Save(RichesRoute route)
        {
            try
            {
                Directory.CreateDirectory(BuildStore.Folder);
                if (route == null)
                {
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    return;
                }

                File.WriteAllText(FilePath, JsonConvert.SerializeObject(route, Formatting.Indented));
            }
            catch
            {
                // read-only folder
            }
        }
    }
}
