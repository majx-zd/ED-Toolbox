using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>One species that could be (or is) on a body.</summary>
    public class BioGuess
    {
        public string Genus { get; set; }
        public string Species { get; set; }
        public long Reward { get; set; }
        public bool Confirmed { get; set; }   // scanned by you (ScanOrganic)
        public bool Complete { get; set; }
        public List<string> Variants { get; set; } = new List<string>();
    }

    /// <summary>What a body's biological signals are probably worth.</summary>
    public class BioOutlook
    {
        public int Signals { get; set; }
        public List<string> KnownGenuses { get; set; } = new List<string>();
        public List<BioGuess> Species { get; set; } = new List<BioGuess>();
        public long MinValue { get; set; }
        public long MaxValue { get; set; }
        /// <summary>null = unknown, true = nobody has walked there yet (×5 first-logged bonus).</summary>
        public bool? FirstFootfall { get; set; }
        public bool FootfallByMe { get; set; }
        public int Multiplier => FirstFootfall == true ? 5 : 1;
        public long MinPayout => MinValue * Multiplier;
        public long MaxPayout => MaxValue * Multiplier;

        public IEnumerable<IGrouping<string, BioGuess>> ByGenus => Species.GroupBy(s => s.Genus ?? "?");
    }

    /// <summary>
    /// Predicts exobiology species from FSS scan data (gravity, temperature, atmosphere, volcanism, materials, parent star,
    /// galactic region) using the community bio criteria published by SrvSurvey (GPL-3.0).
    /// </summary>
    public static class BioPredict
    {
        private class Clause
        {
            public string Prop;
            public char Op;            // r=range i=is n=not a=all c=composition
            public double? Min, Max;
            public List<string> Values;
            public List<KeyValuePair<string, double>> Comp;
        }

        private class Node
        {
            public string Genus, Species, Variant;
            public List<Clause> Query = new List<Clause>();
            public List<Node> Children, Common;
            public bool UseCommon;
        }

        private static List<Node> roots;
        private static string[] regionNames;
        private static List<int[]> regionRows;
        private static readonly object gate = new object();

        private static readonly Dictionary<string, int[]> arms = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Orion-CygnusArm"] = new[] { 7, 8, 16, 17, 18, 35 },
            ["OuterArm"] = new[] { 5, 6, 13, 14, 27, 29, 31, 41, 37 },
            ["Scutum-CentaurusArm"] = new[] { 9, 10, 11, 12, 24, 25, 26, 42, 28 },
            ["PerseusArm"] = new[] { 15, 30, 32, 33, 34, 36, 38, 39 },
            ["Sagittarius-CarinaArm"] = new[] { 9, 18, 19, 20, 21, 22, 23, 40 },
            ["CentreLeft"] = new[] { 1, 4 },
            ["CentreTop"] = new[] { 1, 3, 7 },
            ["CentreRight"] = new[] { 1, 2 },
            ["AmphoraBatch"] = new[] { 10, 19, 20, 21, 22 },
            ["AnemoneBatch"] = new[] { 7, 8, 9, 13, 14, 15, 16, 17, 18, 27, 31 },
            ["BarkMoundBatch"] = new[] { 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 15, 16, 17, 18, 19, 20, 25, 32, 33, 34 },
            ["BrainTreeBatch"] = new[] { 2, 9, 10, 17, 18, 35 },
            ["TubersBatch"] = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 18, 19 },
            ["ShardBatch"] = new[] { 14, 21, 22, 23, 24, 25, 26, 27, 28, 29, 31, 34, 36, 37, 38, 39, 40, 41, 42 },
        };

        private static readonly (double[] Pos, double Radius)[] guardianBubbles =
        {
            (new[] { 1099.21875, -146.6875, -133.59375 }, 750),
            (new[] { -840.65625, -561.15625, 13361.8125 }, 750),
            (new[] { -9298.6875, -419.40625, 7911.15625 }, 100),
            (new[] { -5479.28125, -574.84375, 10468.96875 }, 100),
            (new[] { 1228.1875, -694.5625, 12341.65625 }, 100),
            (new[] { 4961.1875, 158.09375, 20642.65625 }, 100),
            (new[] { 14602.75, -237.90625, 3561.875 }, 100),
            (new[] { 8649.125, -154.71875, 2686.03125 }, 100),
        };

        private static JObject Resource(string name)
        {
            using (var stream = typeof(BioPredict).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources." + name + ".json"))
            using (var reader = new StreamReader(stream)) return JObject.Parse(reader.ReadToEnd());
        }

        private static void Load()
        {
            if (roots != null) return;
            lock (gate)
            {
                if (roots != null) return;
                var reg = Resource("regions");
                regionNames = reg["names"].Select(t => t.Type == JTokenType.Null ? null : (string)t).ToArray();
                regionRows = reg["rows"].Select(r => r.Select(v => (int)v).ToArray()).ToList();
                roots = Resource("bioCriteria")["genera"].OfType<JObject>().Select(ParseNode).ToList();
            }
        }

        private static Node ParseNode(JObject o)
        {
            var n = new Node
            {
                Genus = (string)o["genus"],
                Species = (string)o["species"],
                Variant = (string)o["variant"],
                UseCommon = (bool?)o["useCommonChildren"] ?? false
            };
            foreach (var q in (o["query"] as JArray)?.Select(x => (string)x) ?? Enumerable.Empty<string>())
            {
                var c = ParseClause(q);
                if (c != null) n.Query.Add(c);
            }

            n.Children = (o["children"] as JArray)?.OfType<JObject>().Select(ParseNode).ToList();
            n.Common = (o["commonChildren"] as JArray)?.OfType<JObject>().Select(ParseNode).ToList();
            return n;
        }

        private static readonly Regex clauseRx = new Regex(@"^\s*(\w+)\s*([!&$]?)\[(.*)\]\s*$");
        private static readonly Regex compRx = new Regex(@"([\w\s]+)>=\s*([\d.]+)");

        private static Clause ParseClause(string txt)
        {
            if (string.IsNullOrWhiteSpace(txt) || txt.TrimStart().StartsWith("#")) return null;
            var m = clauseRx.Match(txt);
            if (!m.Success) return null;
            var c = new Clause { Prop = m.Groups[1].Value.ToLowerInvariant() };
            var body = m.Groups[3].Value;
            if (body.Contains("~"))
            {
                c.Op = 'r';
                var parts = body.Split('~');
                c.Min = Num(parts[0]);
                c.Max = Num(parts[1]);
            }
            else if (body.Contains(">="))
            {
                c.Op = 'c';
                c.Comp = body.Split('|').Select(p => compRx.Match(p)).Where(x => x.Success)
                    .Select(x => new KeyValuePair<string, double>(x.Groups[1].Value.Trim(), Num(x.Groups[2].Value) ?? 0)).ToList();
            }
            else
            {
                var flag = m.Groups[2].Value;
                c.Op = flag == "!" ? 'n' : flag == "&" || flag == "$" ? 'a' : 'i';
                c.Values = body.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
                if (c.Prop == "regions")
                    c.Values = c.Values.SelectMany(v => arms.TryGetValue(v, out var ids) ? ids.Select(i => i.ToString()) : new[] { v }).ToList();
            }

            return c;
        }

        private static double? Num(string s) =>
            double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;

        // ------------------------------------------------------------------ regions

        public static int RegionId(double[] pos)
        {
            if (pos == null || pos.Length < 3) return 0;
            Load();
            var px = (int)((pos[0] + 49985) * 83 / 4096);
            var pz = (int)((pos[2] + 24105) * 83 / 4096);
            if (px < 0 || pz < 0 || pz >= regionRows.Count) return 0;
            var row = regionRows[pz];
            var rx = 0;
            for (var i = 0; i + 1 < row.Length; i += 2)
            {
                if (px < rx + row[i]) return row[i + 1];
                rx += row[i];
            }

            return 0;
        }

        public static string RegionName(double[] pos)
        {
            var id = RegionId(pos);
            return id > 0 && id < regionNames.Length ? regionNames[id] : null;
        }

        // ------------------------------------------------------------------ body facts

        private class Facts
        {
            public string Body;                 // journal style planet class, e.g. "High metal content body"
            public double? Gravity, Temp, Pressure, Dist;
            public string AtmosType;            // e.g. CarbonDioxideRich, None
            public Dictionary<string, double> AtmosComp;
            public string Volcanism;            // "None" or text
            public Dictionary<string, double> Mats;
            public List<string> Stars;          // flattened parent star classes (empty = unknown)
            public string Primary;
            public int Region;
            public bool Guardian;
        }

        private static string Squash(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var words = Regex.Split(s.Replace("-", " ").Trim(), @"\s+").Where(w => w.Length > 0);
            return string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant()));
        }

        private static string AtmosKey(LayoutBody b)
        {
            if (!string.IsNullOrEmpty(b.AtmosphereType)) return b.AtmosphereType;
            var a = (b.Atmosphere ?? "").ToLowerInvariant();
            if (a.Length == 0 || a.StartsWith("no atmosphere") || a == "none") return "None";
            a = Regex.Replace(a, @"\b(thin|thick|hot|atmosphere)\b", " ").Replace("-rich", " rich");
            var k = Squash(a);
            if (k == "SulfurDioxide") k = "SulphurDioxide";
            return k ?? "None";
        }

        private static string BodyClass(LayoutBody b)
        {
            if (!string.IsNullOrEmpty(b.PlanetClassRaw)) return b.PlanetClassRaw;
            var s = (b.SubType ?? "").ToLowerInvariant();
            if (s.StartsWith("icy")) return "Icy body";
            if (s.StartsWith("rocky ice")) return "Rocky ice body";
            if (s.StartsWith("rocky")) return "Rocky body";
            if (s.StartsWith("high metal")) return "High metal content body";
            if (s.StartsWith("metal")) return "Metal rich body";
            return b.SubType;
        }

        public static string StarClass(LayoutBody s)
        {
            if (s == null) return null;
            var raw = s.StarTypeRaw;
            if (!string.IsNullOrEmpty(raw))
            {
                if (raw.StartsWith("AeBe")) return "Ae";
                if (raw[0] == 'D' || raw[0] == 'W' || raw[0] == 'C') return raw[0].ToString();
                if (raw.Length > 1 && raw[1] == '_') return raw[0].ToString();
                return raw;
            }

            var st = s.SubType ?? "";
            if (st.IndexOf("White Dwarf", StringComparison.OrdinalIgnoreCase) >= 0) return "D";
            if (st.IndexOf("Wolf-Rayet", StringComparison.OrdinalIgnoreCase) >= 0) return "W";
            if (st.IndexOf("Neutron", StringComparison.OrdinalIgnoreCase) >= 0) return "N";
            if (st.IndexOf("Black Hole", StringComparison.OrdinalIgnoreCase) >= 0) return "H";
            if (st.IndexOf("T Tauri", StringComparison.OrdinalIgnoreCase) >= 0) return "TTS";
            if (st.IndexOf("Herbig", StringComparison.OrdinalIgnoreCase) >= 0) return "Ae";
            if (st.StartsWith("C", StringComparison.Ordinal) && (st.Length == 1 || !char.IsLetter(st[1]) || st.StartsWith("CN") || st.StartsWith("CJ"))) return "C";
            if (st.StartsWith("MS", StringComparison.Ordinal)) return "MS";
            if (st.StartsWith("S-type", StringComparison.OrdinalIgnoreCase)) return "S";
            var sc = s.SpectralClass;
            if (!string.IsNullOrEmpty(sc) && char.IsLetter(sc[0])) return sc[0].ToString();
            return st.Length > 0 && "OBAFGKMLTY".IndexOf(st[0]) >= 0 ? st[0].ToString() : null;
        }

        private static List<string> ParentStars(LayoutBody b, SystemLayout sys)
        {
            var byId = sys.Bodies.Where(x => x.BodyId >= 0).GroupBy(x => x.BodyId).ToDictionary(g => g.Key, g => g.First());
            foreach (var id in b.ParentIds)
            {
                if (byId.TryGetValue(id, out var p))
                {
                    if (p.IsStar) return new List<string> { StarClass(p) }.Where(x => x != null).ToList();
                    continue;
                }

                // a barycentre: the stars orbiting it directly
                var stars = sys.Bodies.Where(x => x.IsStar && x.ParentIds.Count > 0 && x.ParentIds[0] == id).Select(StarClass).Where(x => x != null).Distinct().ToList();
                if (stars.Count > 0) return stars;
            }

            var main = sys.Bodies.FirstOrDefault(x => x.MainStar) ?? sys.Bodies.FirstOrDefault(x => x.IsStar);
            var mc = StarClass(main);
            return mc != null ? new List<string> { mc } : new List<string>();
        }

        private static Facts FactsFor(LayoutBody b, SystemLayout sys)
        {
            var comp = (b.AtmosphereComposition ?? new Dictionary<string, double>())
                .GroupBy(kv => Squash(kv.Key) ?? kv.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value), StringComparer.OrdinalIgnoreCase);
            if (comp.Count == 1) comp[comp.Keys.First()] = 100;
            var volc = (b.Volcanism ?? "").Trim();
            if (volc.Length == 0 || volc.StartsWith("No volcanism", StringComparison.OrdinalIgnoreCase) || volc.Equals("None", StringComparison.OrdinalIgnoreCase)) volc = "None";
            var main = sys.Bodies.FirstOrDefault(x => x.MainStar) ?? sys.Bodies.FirstOrDefault(x => x.IsStar);
            return new Facts
            {
                Body = BodyClass(b),
                Gravity = b.Gravity * 0.980665,       // criteria use (m/s²)/10
                Temp = b.Temperature,
                Pressure = b.Pressure * 1.01325,      // criteria use bar (Pa/100000)
                Dist = b.DistanceLs,
                AtmosType = AtmosKey(b),
                AtmosComp = comp,
                Volcanism = volc,
                Mats = (b.Materials ?? new Dictionary<string, double>()).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
                Stars = ParentStars(b, sys),
                Primary = StarClass(main),
                Region = RegionId(sys.Coords),
                Guardian = sys.Coords != null && guardianBubbles.Any(g => Dist3(g.Pos, sys.Coords) < g.Radius)
            };
        }

        private static double Dist3(double[] a, double[] b) => Math.Sqrt(Math.Pow(a[0] - b[0], 2) + Math.Pow(a[1] - b[1], 2) + Math.Pow(a[2] - b[2], 2));

        // ------------------------------------------------------------------ evaluation

        private static bool Range(Clause c, double? v) => !v.HasValue || ((!c.Min.HasValue || v.Value >= c.Min.Value) && (!c.Max.HasValue || v.Value <= c.Max.Value));

        private static bool Test(Clause c, Facts f)
        {
            switch (c.Prop)
            {
                case "gravity": return Range(c, f.Gravity);
                case "temp": return Range(c, f.Temp);
                case "pressure": return Range(c, f.Pressure);
                case "dist": return Range(c, f.Dist);
                case "nebulae": return true;                 // no nebula catalogue offline: don't rule anything out
                case "guardian": return f.Guardian;
                case "atmoscomp":
                    if (c.Op != 'c') return true;
                    return c.Comp.Any(x => f.AtmosComp.TryGetValue(x.Key, out var pct) && pct >= x.Value);
                case "mats":
                    {
                        bool Has(string m) => f.Mats.TryGetValue(m, out var pct) && pct > 0.25;
                        if (f.Mats.Count == 0) return true;   // materials unknown (basic scan)
                        return c.Op == 'n' ? !c.Values.Any(Has) : c.Op == 'a' ? c.Values.All(Has) : c.Values.Any(Has);
                    }
                case "regions":
                    {
                        if (f.Region == 0) return true;
                        var hit = c.Values.Contains(f.Region.ToString());
                        return c.Op == 'n' ? !hit : hit;
                    }
                case "star":
                case "parentstar":
                    {
                        if (f.Stars.Count == 0) return true;
                        var hit = c.Values.Any(v => f.Stars.Any(s => string.Equals(s, v, StringComparison.OrdinalIgnoreCase)));
                        return c.Op == 'n' ? !hit : hit;
                    }
                case "primarystar":
                    {
                        if (f.Primary == null) return true;
                        var hit = c.Values.Any(v => string.Equals(v, f.Primary, StringComparison.OrdinalIgnoreCase));
                        return c.Op == 'n' ? !hit : hit;
                    }
                case "body":
                    {
                        if (f.Body == null) return false;
                        bool Hit(string v)
                        {
                            switch (v.ToLowerInvariant())
                            {
                                case "icy": return f.Body.StartsWith("Icy body", StringComparison.OrdinalIgnoreCase);
                                case "rocky": return f.Body.StartsWith("Rocky body", StringComparison.OrdinalIgnoreCase);
                                case "rockyice": return f.Body.StartsWith("Rocky ice", StringComparison.OrdinalIgnoreCase);
                                case "hmc": return f.Body.StartsWith("High metal content", StringComparison.OrdinalIgnoreCase);
                                case "mrb": return f.Body.StartsWith("Metal rich", StringComparison.OrdinalIgnoreCase) || f.Body.StartsWith("Metal-rich", StringComparison.OrdinalIgnoreCase);
                                default: return f.Body.StartsWith(v, StringComparison.OrdinalIgnoreCase);
                            }
                        }

                        return c.Op == 'n' ? !c.Values.Any(Hit) : c.Values.Any(Hit);
                    }
                case "volcanism":
                    {
                        bool Hit(string v)
                        {
                            if (v.Equals("None", StringComparison.OrdinalIgnoreCase)) return f.Volcanism == "None";
                            if (v.Equals("Some", StringComparison.OrdinalIgnoreCase) || v.Equals("Any", StringComparison.OrdinalIgnoreCase)) return f.Volcanism != "None";
                            return f.Volcanism.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0;
                        }

                        return c.Op == 'n' ? !c.Values.Any(Hit) : c.Values.Any(Hit);
                    }
                case "atmostype":
                    {
                        var hit = c.Values.Any(v => string.Equals(v, f.AtmosType, StringComparison.OrdinalIgnoreCase));
                        return c.Op == 'n' ? !hit : hit;
                    }
                default:
                    return true;
            }
        }

        private static void Walk(Node n, Facts f, string genus, string species, string variant, List<Node> common, List<(string G, string S, string V)> hits)
        {
            common = n.Common ?? common;
            genus = n.Genus ?? genus;
            species = n.Species ?? species;
            variant = n.Variant ?? variant;
            if (!n.Query.All(c => Test(c, f))) return;
            if (genus != null && species != null && variant != null) hits.Add((genus, species, variant));
            var kids = n.UseCommon ? common : n.Children;
            if (kids == null) return;
            foreach (var k in kids) Walk(k, f, genus, species, variant, common, hits);
        }

        private static (string Name, string Genus, long Reward) Resolve(string genus, string species)
        {
            var info = BioData.Find(null, $"{genus} {species}") ?? BioData.Find(null, species) ?? BioData.Find(null, genus);
            if (info != null) return (info.Name, info.Genus, info.Reward);
            return ($"{genus} {species}".Trim(), genus, 0);
        }

        private static bool SameGenus(string a, string b)
        {
            if (a == null || b == null) return false;
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            var n = Math.Min(5, Math.Min(a.Length, b.Length));
            return string.Compare(a, 0, b, 0, n, StringComparison.OrdinalIgnoreCase) == 0;
        }

        /// <summary>Raw species list for a body (no signal count needed).</summary>
        public static List<BioGuess> Candidates(LayoutBody b, SystemLayout sys)
        {
            if (b == null || sys == null || b.IsStar || !b.Landable) return new List<BioGuess>();
            Load();
            var facts = FactsFor(b, sys);
            var hits = new List<(string G, string S, string V)>();
            foreach (var r in roots) Walk(r, facts, null, null, null, null, hits);
            var list = new List<BioGuess>();
            foreach (var h in hits)
            {
                var res = Resolve(h.G, h.S);
                var g = list.FirstOrDefault(x => x.Species == res.Name);
                if (g == null) list.Add(g = new BioGuess { Genus = res.Genus ?? h.G, Species = res.Name, Reward = res.Reward });
                if (!string.IsNullOrEmpty(h.V) && !g.Variants.Contains(h.V)) g.Variants.Add(h.V);
            }

            return list;
        }

        /// <summary>Species, value range and first-footfall status for a body with biological signals.</summary>
        public static BioOutlook Outlook(LayoutBody b, SystemLayout sys)
        {
            var count = b?.Count("Biological") ?? 0;
            if (b == null || (count == 0 && (b.Organics?.Count ?? 0) == 0)) return null;
            var o = new BioOutlook
            {
                Signals = Math.Max(count, b.Organics.Count),
                KnownGenuses = b.Genuses.ToList(),
                FirstFootfall = b.WasFootfalled.HasValue ? !b.WasFootfalled.Value : (bool?)null,
                FootfallByMe = b.FootfallByMe
            };

            List<BioGuess> guesses;
            try { guesses = Candidates(b, sys); }
            catch { guesses = new List<BioGuess>(); }

            // once the DSS has named the genuses, only keep those
            if (o.KnownGenuses.Count > 0) guesses = guesses.Where(g => o.KnownGenuses.Any(k => SameGenus(k, g.Genus))).ToList();

            // species you have actually scanned replace the guesses for their genus
            foreach (var org in b.Organics)
            {
                guesses.RemoveAll(g => SameGenus(g.Genus, org.Genus));
                var reward = org.Reward > 0 ? org.Reward : BioData.Find(null, org.Species)?.Reward ?? 0;
                guesses.Add(new BioGuess { Genus = org.Genus, Species = org.Species, Reward = reward, Confirmed = true, Complete = org.Complete });
            }

            // genuses the DSS named but the criteria didn't predict: show the genus with its known value range
            foreach (var k in o.KnownGenuses.Where(k => !guesses.Any(g => SameGenus(g.Genus, k))))
            {
                foreach (var sp in BioData.SpeciesOf(k))
                    guesses.Add(new BioGuess { Genus = sp.Genus, Species = sp.Name, Reward = sp.Reward });
            }

            o.Species = guesses.OrderByDescending(g => g.Confirmed).ThenByDescending(g => g.Reward).ToList();

            // value: one species per genus, as many genuses as there are signals
            var genera = o.Species.GroupBy(g => g.Genus ?? g.Species)
                .Select(gr => new { Min = gr.Min(x => x.Reward), Max = gr.Max(x => x.Reward), Sure = gr.Any(x => x.Confirmed) || o.KnownGenuses.Any(k => SameGenus(k, gr.Key)) })
                .ToList();
            var n = Math.Max(1, o.Signals);
            var sure = genera.Where(g => g.Sure).ToList();
            var rest = genera.Where(g => !g.Sure).ToList();
            var need = Math.Max(0, n - sure.Count);
            o.MinValue = sure.Sum(g => g.Min) + rest.OrderBy(g => g.Min).Take(need).Sum(g => g.Min);
            o.MaxValue = sure.Sum(g => g.Max) + rest.OrderByDescending(g => g.Max).Take(need).Sum(g => g.Max);
            return o;
        }
    }
}
