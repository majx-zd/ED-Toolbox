using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// System name suggestions while typing: your own history first, then Spansh's name index, then EDSM
    /// (EDSM also returns coordinates, which are cached for distance and route plotting).
    /// </summary>
    public static class SystemNames
    {
        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        private static readonly Dictionary<string, List<string>> cache = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        static SystemNames()
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EDToolbox/2.0");
        }

        public static async Task<List<string>> SuggestAsync(string prefix, int max, CancellationToken token)
        {
            prefix = (prefix ?? "").Trim();
            var result = new List<string>();
            if (prefix.Length < 2) return result;
            lock (cache)
                if (cache.TryGetValue(prefix, out var cached)) return cached.Take(max).ToList();

            void AddAll(IEnumerable<string> names)
            {
                foreach (var n in names)
                    if (!string.IsNullOrWhiteSpace(n) && !result.Contains(n, StringComparer.OrdinalIgnoreCase)) result.Add(n);
            }

            try
            {
                AddAll(VisitedDb.Instance.All().Where(r => r.Name != null && r.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                                        .OrderByDescending(r => r.LastVisit).Select(r => r.Name).Take(5));
            }
            catch
            {
                // history not ready
            }

            var online = false;
            try
            {
                var text = await http.GetStringAsync(Spansh.Api + "/systems/field_values/system_names?q=" + Uri.EscapeDataString(prefix), token).ConfigureAwait(false);
                var tok = JToken.Parse(text);
                var values = tok is JArray arr ? arr : tok["values"] as JArray ?? tok["results"] as JArray;
                if (values != null)
                {
                    AddAll(values.Select(v => v.Type == JTokenType.Object ? (string)v["name"] ?? (string)v["value"] : (string)v));
                    online = true;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // try EDSM
            }

            if (!online || result.Count < 3)
            {
                try
                {
                    var text = await http.GetStringAsync("https://www.edsm.net/api-v1/systems?showCoordinates=1&systemName=" + Uri.EscapeDataString(prefix), token).ConfigureAwait(false);
                    if (JToken.Parse(text) is JArray arr)
                    {
                        foreach (var s in arr.OfType<JObject>().Take(max * 2))
                        {
                            var name = (string)s["name"];
                            if (s["coords"] is JObject c && name != null)
                                Edsm.Remember(name, new[] { (double)c["x"], (double)c["y"], (double)c["z"] });
                        }

                        AddAll(arr.OfType<JObject>().Select(s => (string)s["name"]));
                        online = true;
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // offline
                }
            }

            // exact match first, then shorter (closer) names
            var ordered = result.OrderByDescending(n => string.Equals(n, prefix, StringComparison.OrdinalIgnoreCase))
                                .ThenByDescending(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                                .ThenBy(n => n.Length).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (online) lock (cache) cache[prefix] = ordered;
            return ordered.Take(max).ToList();
        }
    }
}
