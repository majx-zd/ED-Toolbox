using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// The system planner's calculations: body types and features, facility slots, tier points in build order,
    /// system effects, unlocks and an estimate of each port's economy.
    ///
    /// The rules follow Raven Colonial's community research (ravencolonial.com, njthomson/RavenColonialWeb:
    /// economy-model2.ts, system-model2.ts, slot-prediction.ts; GPL-3.0). The game doesn't publish these numbers, so
    /// the economies are an estimate: the System Architect screen in game shows the real values.
    /// </summary>
    public static class ColonyModel
    {
        // ------------------------------------------------------------------ bodies

        /// <summary>Body kind code: bh ns wd st (stars), elw ww aw gg wg hmc mrb rb ri ib (planets), un (unknown).</summary>
        public static string Kind(LayoutBody b)
        {
            if (b == null) return "un";
            var st = (b.SubType ?? "").ToLowerInvariant();
            if (b.IsStar)
            {
                if (st.Contains("black hole")) return "bh";
                if (st.Contains("neutron")) return "ns";
                if (st.Contains("white dwarf")) return "wd";
                return "st";
            }

            if (st.StartsWith("earth")) return "elw";
            if (st == "water world") return "ww";
            if (st.StartsWith("ammonia world")) return "aw";
            if (st.StartsWith("water giant")) return "wg";
            if (st.Contains("gas giant")) return "gg";
            if (st.StartsWith("high metal")) return "hmc";
            if (st.StartsWith("metal")) return "mrb";
            if (st.StartsWith("rocky ice")) return "ri";
            if (st.StartsWith("rocky") || st.StartsWith("rock")) return "rb";
            if (st.StartsWith("icy")) return "ib";
            return "un";
        }

        public static bool IsStarKind(string k) => k == "st" || k == "bh" || k == "ns" || k == "wd";

        /// <summary>Feature codes like Raven Colonial's: landable, atmosphere, bio, geo, volcanism, rings, terraformable, tidal.</summary>
        public static HashSet<string> Features(LayoutBody b)
        {
            var f = new HashSet<string>();
            if (b == null) return f;
            if (b.Landable) f.Add("landable");
            if (!string.IsNullOrEmpty(b.Atmosphere) && b.Atmosphere.IndexOf("No atmosphere", StringComparison.OrdinalIgnoreCase) < 0 && !b.IsStar) f.Add("atmosphere");
            if (b.Count("Biological") > 0) f.Add("bio");
            if (b.Count("Geological") > 0) f.Add("geo");
            if (!string.IsNullOrEmpty(b.Volcanism) && b.Volcanism.IndexOf("No volcanism", StringComparison.OrdinalIgnoreCase) < 0) f.Add("volcanism");
            if (b.Rings.Any(r => !r.IsBelt)) f.Add("rings");
            if (b.Terraformable && !b.IsStar) f.Add("terraformable");
            if (b.TidallyLocked) f.Add("tidal");
            return f;
        }

        /// <summary>Predicted surface slots (Raven Colonial's formula, from players' reports); -1 when the body isn't scanned enough.</summary>
        public static int PredictSurfaceSlots(LayoutBody b)
        {
            if (b == null || b.IsStar) return 0;
            var f = Features(b);
            if (!f.Contains("landable") || (b.Temperature ?? 0) > 700 || (b.Gravity ?? 0) > 2.7) return 0;
            if (!b.Radius.HasValue) return -1;
            var r = b.Radius.Value;
            var n = r < 1500 ? 1 : r < 3750 ? 2 : r < 6000 ? 3 : 4;
            if (string.Equals(b.SubType, "High metal content world", StringComparison.OrdinalIgnoreCase) || string.Equals(b.SubType, "High metal content body", StringComparison.OrdinalIgnoreCase)) n++;
            if (f.Contains("terraformable")) n++;
            if (f.Contains("volcanism") || f.Contains("geo")) n++;
            if (f.Contains("atmosphere")) n += 2;
            return Math.Min(n, 7);
        }

        /// <summary>A body tree built from Raven Colonial's bodies (when Spansh doesn't know the system).</summary>
        public static SystemLayout FromRaven(Colonisation.SystemPlan plan)
        {
            if (plan?.Bodies == null || plan.Bodies.Count == 0) return null;
            var l = new SystemLayout { Name = plan.System, Id64 = plan.Address };
            foreach (var r in plan.Bodies.Where(r => r.Type != "ac"))
            {
                var f = new HashSet<string>(r.Features ?? new List<string>());
                var star = r.Type == "st" || r.Type == "bh" || r.Type == "ns" || r.Type == "wd";
                var b = new LayoutBody
                {
                    BodyId = r.Num, Name = r.Name, Type = star ? "Star" : "Planet", SubType = r.SubType, DistanceLs = r.DistLs, MainStar = star && r.Num == 0,
                    Landable = f.Contains("landable"), Radius = r.Radius > 0 ? r.Radius : (double?)null, Gravity = r.Gravity >= 0 ? r.Gravity : (double?)null,
                    Temperature = r.Temp >= 0 ? r.Temp : (double?)null, TidallyLocked = f.Contains("tidal"), Terraforming = f.Contains("terraformable") ? "Terraformable" : null,
                    Volcanism = f.Contains("volcanism") ? "Volcanism" : null, Atmosphere = f.Contains("atmosphere") ? "Atmosphere" : null, ParentIds = r.Parents.ToList()
                };
                if (f.Contains("bio")) b.Signals["Biological"] = 1;
                if (f.Contains("geo")) b.Signals["Geological"] = 1;
                if (f.Contains("rings")) b.Rings.Add(new LayoutRing { Name = r.Name + " A Ring", Type = "Ring" });
                l.Bodies.Add(b);
            }

            foreach (var belt in plan.Bodies.Where(r => r.Type == "ac"))
            {
                var parent = l.Bodies.FirstOrDefault(b => belt.Parents.Count > 0 && b.BodyId == belt.Parents[0]);
                parent?.Rings.Add(new LayoutRing { Name = belt.Name, Type = "Asteroid", IsBelt = true });
            }

            l.BodyCount = l.Bodies.Count;
            var byId = l.Bodies.Where(b => b.BodyId >= 0).GroupBy(b => b.BodyId).ToDictionary(g => g.Key, g => g.First());
            foreach (var b in l.Bodies)
            {
                var parent = b.ParentIds.Where(id => id != b.BodyId && byId.ContainsKey(id)).Select(id => byId[id]).FirstOrDefault();
                if (parent != null) parent.Children.Add(b);
                else l.Roots.Add(b);
            }

            foreach (var b in l.Bodies) b.Children = b.Children.OrderBy(x => x.BodyId).ToList();
            l.Roots = l.Roots.OrderBy(b => b.MainStar ? 0 : 1).ThenBy(b => b.BodyId).ToList();
            return l;
        }

        // ------------------------------------------------------------------ the whole plan

        public class AuditLine
        {
            public string Economy;
            public double Delta;
            public string Reason;
        }

        public class SiteCalc
        {
            public Colonisation.PlannedSite Site;
            public SiteType Type;
            public LayoutBody Body;
            public string Kind;
            public HashSet<string> Feat;
            public bool InCalc;
            public int Index;

            // tier points
            public int NeedT2, NeedT3, GiveT2, GiveT3;
            public int RunT2, RunT3;              // balance after this site, in build order
            public bool Short;                    // not enough points when this one is reached
            public bool MissingPreReq;

            // economy
            public SiteCalc ParentLink;
            public List<SiteCalc> Strong, Weak;
            public Dictionary<string, double> Economies;
            public List<string> Intrinsic = new List<string>();
            public List<AuditLine> Audit = new List<AuditLine>();
            public string PrimaryEconomy;
            public bool BodyPrimary;
            internal bool busy;

            public string Name => string.IsNullOrEmpty(Site.Name) ? Type?.Name ?? "Unknown facility" : Site.Name;
            public bool IsPrimaryPort => Index == 0 && Type?.IsPort == true;
        }

        public class Unlock
        {
            public string Title, Needs;
            public string[] Types;
            public bool Done;
        }

        public class Result
        {
            public List<SiteCalc> Sites = new List<SiteCalc>();
            public int T2, T3;                    // balance after the whole plan
            public int T2Now, T3Now;              // with only what's complete (and what's being built already paid)
            public int[] Effects = new int[7];
            public Dictionary<string, int> Economies = new Dictionary<string, int>();
            public List<Unlock> Unlocks = new List<Unlock>();
            public string ReserveLevel;
            public SiteCalc For(Colonisation.PlannedSite s) => Sites.FirstOrDefault(x => x.Site == s);
        }

        private static readonly (string title, string needs, string[] types)[] UnlockTable =
        {
            ("Tourist settlements", "a satellite installation", new[] { "hermes", "angelia", "eirene" }),
            ("Tourist installations", "a tourist settlement", new[] { "aergia", "comus", "gelos", "fufluns" }),
            ("Research installations", "a bio settlement", new[] { "pheobe", "asteria", "caerus", "chronos" }),
            ("Military installations", "a military settlement", new[] { "ioke", "bellona", "enyo", "polemos", "minerva" }),
            ("Military hub", "a military installation", new[] { "vacuna", "alastor" }),
            ("Civilian hub", "an agriculture settlement", new[] { "consus", "picumnus", "annona", "ceres", "fornax" }),
            ("Exploration hub", "a communication installation", new[] { "pistis", "soter", "aletheia" }),
            ("Outpost hub", "a space farm", new[] { "demeter" }),
            ("Industrial hub", "a mining/industrial installation", new[] { "euthenia", "phorcys" }),
            ("Extraction hub", "a mining settlement", new[] { "ourea", "mantus", "orcus", "aerecura", "erebus" }),
            ("Shipyard at T1 surface ports", "an industrial hub or military installation", new[] { "eunostus", "molae", "tellus_i", "vacuna", "alastor" }),
            ("Outfitting at non-military outposts", "a high tech hub or military installation", new[] { "janus", "vacuna", "alastor" }),
            ("Vista Genomics at T1 surface / T2 orbital ports", "a scientific hub or medical installation", new[] { "asclepius", "eupraxia", "athena", "caelus" }),
            ("Universal Cartographics at T1 surface / T2 orbital ports", "an exploration hub or research installation", new[] { "astraeus", "coeus", "dione", "dodona", "tellus_e" }),
            ("Commodities at pirate, scientific or military outposts", "an outpost hub, tourist installation or space bar", new[] { "bacchus", "dionysus", "hedone", "opora", "pasithea", "io" }),
            ("Crew lounge at non-civilian T1 ports", "a space bar", new[] { "bacchus", "dionysus" }),
        };

        /// <summary>Everything the planner shows for a plan. includePlanned: count planned sites as if built (else only complete ones).</summary>
        public static Result Calculate(Colonisation.SystemPlan plan, SystemLayout layout, bool includePlanned)
        {
            var res = new Result();
            if (plan == null) return res;
            res.ReserveLevel = (plan.ReserveLevel ?? layout?.Bodies.Select(b => b.Reserve).FirstOrDefault(r => !string.IsNullOrEmpty(r)) ?? "pristine").ToLowerInvariant();
            var bodies = layout?.Bodies.Where(b => b.BodyId >= 0).GroupBy(b => b.BodyId).ToDictionary(g => g.Key, g => g.First()) ?? new Dictionary<int, LayoutBody>();
            var i = 0;
            foreach (var s in plan.Sites)
            {
                var b = bodies.TryGetValue(s.BodyId, out var bb) ? bb : null;
                res.Sites.Add(new SiteCalc { Site = s, Type = Colonisation.Find(s.BuildType), Body = b, Kind = Kind(b), Feat = Features(b), Index = i++, InCalc = includePlanned || s.Status == "complete" });
            }

            Ledger(res);
            Links(res, layout);
            foreach (var c in res.Sites.Where(c => c.InCalc && c.Type != null))
            {
                if (c.Type.Class == "settlement" || c.Type.Class == "outpost" || c.Type.Class == "starport") Economy(c, res, layout);
                var inf = c.PrimaryEconomy ?? (c.Type.Inf == "colony" || c.Type.Inf == "none" ? null : c.Type.Inf);
                if (inf != null) res.Economies[inf] = (res.Economies.TryGetValue(inf, out var n) ? n : 0) + 1;
                var e = c.Type.Effects;
                if (e == null) continue;
                var a = new[] { e.Pop, e.MaxPop, e.Security, e.Tech, e.Wealth, e.Living, e.Development };
                for (var k = 0; k < 7; k++) res.Effects[k] += a[k];
            }

            foreach (var (title, needs, types) in UnlockTable)
                res.Unlocks.Add(new Unlock { Title = title, Needs = needs, Types = types, Done = res.Sites.Any(c => c.InCalc && c.Type != null && types.Any(t => c.Type.Is(t))) });
            return res;
        }

        /// <summary>Tier points in build order: the first site is the primary port and costs nothing.</summary>
        private static void Ledger(Result res)
        {
            int t2 = 0, t3 = 0, now2 = 0, now3 = 0, extra = -2;
            foreach (var c in res.Sites)
            {
                var t = c.Type;
                if (t == null)
                {
                    c.RunT2 = t2;
                    c.RunT3 = t3;
                    continue;
                }

                if (c.Index > 0)
                {
                    var need2 = t.CostT2;
                    var need3 = t.CostT3;
                    if (t.Class == "starport" && t.Tier > 1)
                    {
                        extra++;
                        if (t.Tier == 3) need3 = Colonisation.StarportCost(3, t.CostT3, extra);
                        else need2 = Colonisation.StarportCost(2, t.CostT2, extra);
                    }

                    c.NeedT2 = need2;
                    c.NeedT3 = need3;
                }

                c.GiveT2 = t.RewardT2;
                c.GiveT3 = t.RewardT3;
                t2 += c.GiveT2 - c.NeedT2;
                t3 += c.GiveT3 - c.NeedT3;
                // started or finished projects have already paid; only finished ones give points
                if (c.Site.Status != "plan")
                {
                    now2 -= c.NeedT2;
                    now3 -= c.NeedT3;
                }

                if (c.Site.Status == "complete")
                {
                    now2 += c.GiveT2;
                    now3 += c.GiveT3;
                }

                c.RunT2 = t2;
                c.RunT3 = t3;
                c.MissingPreReq = t.PreReq != null && !res.Sites.Take(c.Index).Any(x => Colonisation.Satisfies(x.Type, t.PreReq));
            }

            // a site is short of points if the balance *before* it gives, minus its cost, is negative
            int b2 = 0, b3 = 0;
            foreach (var c in res.Sites)
            {
                c.Short = (c.NeedT2 > 0 && b2 - c.NeedT2 < 0) || (c.NeedT3 > 0 && b3 - c.NeedT3 < 0);
                b2 += c.GiveT2 - c.NeedT2;
                b3 += c.GiveT3 - c.NeedT3;
            }

            res.T2 = t2;
            res.T3 = t3;
            res.T2Now = now2;
            res.T3Now = now3;
        }

        // ------------------------------------------------------------------ links between facilities

        private static int PortRank(SiteCalc c) => c.Type == null || !c.Type.ReceivesLinks ? 0 : c.Type.Tier;

        private static SiteCalc BestPort(IEnumerable<SiteCalc> sites) => sites.Where(c => c.InCalc && PortRank(c) > 0).OrderByDescending(PortRank).ThenBy(c => c.Index).FirstOrDefault();

        private static void Links(Result res, SystemLayout layout)
        {
            var byBody = res.Sites.Where(c => c.Type != null).GroupBy(c => c.Site.BodyId).ToDictionary(g => g.Key, g => g.ToList());
            var primaries = new HashSet<SiteCalc>();
            var pairs = new List<(SiteCalc primary, List<SiteCalc> siblings, bool hasOrbitalPrimary)>();
            foreach (var kv in byBody)
            {
                var sites = kv.Value;
                var surface = BestPort(sites.Where(c => !c.Type.Orbital));
                var orbital = BestPort(sites.Where(c => c.Type.Orbital));
                if (surface != null) primaries.Add(surface);
                if (orbital != null) primaries.Add(orbital);
                if (surface != null) pairs.Add((surface, sites, orbital != null));
                if (orbital != null) pairs.Add((orbital, sites, orbital != null));
            }

            foreach (var p in primaries) p.BodyPrimary = true;
            foreach (var (primary, siblings, hasOrbitalPrimary) in pairs)
            {
                var strong = siblings.Where(s =>
                {
                    if (s.ParentLink != null || s.Type.Inf == "none" || s == primary || !s.InCalc) return false;
                    if (!primary.Type.Orbital && s.Type.Orbital && (s.Type.Class == "outpost" || s.Type.Class == "starport")) return false;   // surface ports can't claim orbital ports
                    if (s.Type.Orbital && !primary.Type.Orbital && hasOrbitalPrimary) return false;                                         // … nor orbital facilities when there's an orbital port
                    return true;
                }).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var s in strong) s.ParentLink = primary;
                var weak = res.Sites.Where(s => s.Type != null && s.Site.BodyId != primary.Site.BodyId && s.Type.Inf != "none" && !primaries.Contains(s) && s.InCalc).ToList();
                if (primary.Strong == null && (strong.Count > 0 || weak.Count > 0))
                {
                    primary.Strong = strong;
                    primary.Weak = weak;
                }
            }
        }

        // ------------------------------------------------------------------ economy of one port or settlement

        private static void Adjust(SiteCalc c, Dictionary<string, double> map, string inf, double delta, string reason)
        {
            if (!map.ContainsKey(inf)) return;
            var v = map[inf] + delta;
            if (v <= 0) v = 0.1;
            map[inf] = Math.Round(v * 100) / 100;
            c.Audit.Add(new AuditLine { Economy = inf, Delta = delta, Reason = reason });
        }

        private static string Economy(SiteCalc c, Result res, SystemLayout layout)
        {
            if (c.Economies != null) return c.PrimaryEconomy;
            if (c.busy) return null;
            c.busy = true;
            var map = Colonisation.Economies.ToDictionary(e => e, e => 0.0);
            c.Audit.Clear();
            var t = c.Type;
            if (t.Class == "settlement")
            {
                Adjust(c, map, t.Inf, c.Site.BuildType?.StartsWith("annona", StringComparison.OrdinalIgnoreCase) == true ? 0.6 : 1.0, "Settlement's own economy");
                Buffs(c, map, res, layout, true);
                return Finish(c, map);
            }

            if (!string.IsNullOrEmpty(t.Fixed) && t.Fixed != "colony" && t.Fixed != "none")
            {
                Adjust(c, map, t.Fixed, t.Orbital ? 1.0 : 0.5, t.Orbital ? "Specialised orbital port" : "Specialised surface port");
                Buffs(c, map, res, layout, false);
            }
            else
            {
                BodyType(c, map, layout);
                Buffs(c, map, res, layout, false);
            }

            if (c.Strong != null)
            {
                StrongLinks(c, map, c.Strong, res, layout, null);
                foreach (var w in c.Weak ?? new List<SiteCalc>())
                {
                    if (w.Type.Inf == "none") continue;
                    if (w.Type.Inf == "colony")
                    {
                        Economy(w, res, layout);
                        foreach (var e in w.Intrinsic) Adjust(c, map, e, 0.05, "Weak link: " + w.Name);
                    }
                    else Adjust(c, map, w.Type.Inf, 0.05, "Weak link: " + w.Name);
                }
            }

            return Finish(c, map);
        }

        private static string Finish(SiteCalc c, Dictionary<string, double> map)
        {
            c.Economies = map;
            var top = map.OrderByDescending(kv => kv.Value).First();
            c.PrimaryEconomy = top.Value > 0 ? top.Key : null;
            c.busy = false;
            return c.PrimaryEconomy;
        }

        private static void BodyType(SiteCalc c, Dictionary<string, double> map, SystemLayout layout)
        {
            var intrinsic = new HashSet<string>();
            void Add(string inf, double v, string why)
            {
                Adjust(c, map, inf, v, why);
                intrinsic.Add(inf);
            }

            switch (c.Kind)
            {
                case "bh":
                case "ns":
                case "wd":
                    Add("hightech", 1, "Body: black hole / neutron star / white dwarf");
                    Add("tourism", 1, "Body: black hole / neutron star / white dwarf");
                    break;
                case "st":
                    Add("military", 1, "Body: star");
                    break;
                case "elw":
                    Add("agriculture", 1.8, "Body: Earth-like world");
                    Add("hightech", 1, "Body: Earth-like world");
                    Add("military", 1, "Body: Earth-like world");
                    Add("tourism", 1, "Body: Earth-like world");
                    break;
                case "ww":
                    Add("agriculture", 1.4, "Body: water world");
                    Add("tourism", 1, "Body: water world");
                    break;
                case "aw":
                    Add("hightech", 1, "Body: ammonia world");
                    Add("tourism", 1, "Body: ammonia world");
                    break;
                case "gg":
                case "wg":
                    Add("hightech", 1, "Body: gas giant");
                    Add("industrial", 1, "Body: gas giant");
                    break;
                case "hmc":
                case "mrb":
                    Add("extraction", 1, "Body: high metal content / metal-rich");
                    break;
                case "ri":
                    Add("industrial", 1, "Body: rocky ice");
                    Add("refinery", 1, "Body: rocky ice");
                    break;
                case "rb":
                    Add("refinery", 1, "Body: rocky");
                    break;
                case "ib":
                    Add("industrial", 1, "Body: icy");
                    break;
            }

            if (IsStarKind(c.Kind) && c.Body?.Rings.Any(r => r.IsBelt) == true) Add("extraction", 1, "Star has an asteroid belt");
            if (c.Feat.Contains("rings") && c.Kind != "hmc" && c.Kind != "mrb") Add("extraction", 1, "Body has rings");
            if (c.Feat.Contains("bio"))
            {
                if (c.Kind != "elw" && c.Kind != "ww") Add("agriculture", 1, "Body has biological signals");
                Add("terraforming", 1, "Body has biological signals");
            }

            if (c.Feat.Contains("geo"))
            {
                if (c.Kind != "hmc" && c.Kind != "mrb") Add("extraction", 1, "Body has geological signals");
                if (c.Kind != "gg" && c.Kind != "wg" && c.Kind != "ri" && c.Kind != "ib") Add("industrial", 1, "Body has geological signals");
            }

            c.Intrinsic = intrinsic.ToList();
        }

        /// <summary>Economies a colony port on or around this body starts with (before links and buffs).</summary>
        public static List<string> BodyEconomies(LayoutBody b)
        {
            var c = new SiteCalc { Site = new Colonisation.PlannedSite(), Body = b, Kind = Kind(b), Feat = Features(b) };
            var map = Colonisation.Economies.ToDictionary(e => e, e => 0.0);
            BodyType(c, map, null);
            return map.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
        }

        private static bool SystemHas(SystemLayout layout, string kind) => layout?.Bodies.Any(b => Kind(b) == kind) == true;

        private static bool TidalToStar(SiteCalc c, SystemLayout layout)
        {
            if (c.Body == null || !c.Feat.Contains("tidal")) return false;
            var parent = c.Body.ParentIds.Select(id => layout?.Bodies.FirstOrDefault(b => b.BodyId == id)).FirstOrDefault(b => b != null && b != c.Body);
            return parent?.IsStar == true;
        }

        private static bool Rich(string reserve) => reserve == "major" || reserve == "pristine";
        private static bool Poor(string reserve) => reserve == "low" || reserve == "depleted";

        private static void Buffs(SiteCalc c, Dictionary<string, double> map, Result res, SystemLayout layout, bool settlement)
        {
            foreach (var key in new[] { "industrial", "extraction", "refinery" })
            {
                if (map[key] <= 0) continue;
                if (Rich(res.ReserveLevel)) Adjust(c, map, key, 0.4, "System reserves are major or pristine");
                else if (Poor(res.ReserveLevel) && !settlement) Adjust(c, map, key, -0.4, "System reserves are low or depleted");
            }

            if (map["agriculture"] > 0)
            {
                var buffed = false;
                if (c.Feat.Contains("bio"))
                {
                    Adjust(c, map, "agriculture", 0.4, "Body has biological signals");
                    buffed = true;
                }

                if (c.Feat.Contains("terraformable"))
                {
                    Adjust(c, map, "agriculture", 0.4, "Body is terraformable");
                    buffed = true;
                }

                if ((c.Kind == "ib" || TidalToStar(c, layout)) && (!settlement || buffed)) Adjust(c, map, "agriculture", -0.4, "Body is icy or tidally locked to its star");
            }

            if (map["hightech"] > 0)
            {
                if (settlement)
                {
                    if (c.Feat.Contains("bio")) Adjust(c, map, "hightech", 0.4, "Body has biological signals");
                    if (c.Feat.Contains("geo")) Adjust(c, map, "hightech", 0.4, "Body has geological signals");
                    if (c.Kind == "elw" || c.Kind == "aw") Adjust(c, map, "hightech", 0.4, "Body is Earth-like or ammonia");
                }
                else if (c.Feat.Contains("bio") || c.Feat.Contains("geo")) Adjust(c, map, "hightech", 0.4, "Body has biological or geological signals");
                else if (c.Kind == "elw" || c.Kind == "aw") Adjust(c, map, "hightech", 0.4, "Body is Earth-like or ammonia");
            }

            if (map["extraction"] > 0 && c.Feat.Contains("volcanism")) Adjust(c, map, "extraction", 0.4, "Body has volcanism");

            if (map["tourism"] > 0)
            {
                if (SystemHas(layout, "bh")) Adjust(c, map, "tourism", 0.4, "System has a black hole");
                if (SystemHas(layout, "ns")) Adjust(c, map, "tourism", 0.4, "System has a neutron star");
                if (SystemHas(layout, "wd")) Adjust(c, map, "tourism", 0.4, "System has a white dwarf");
                if (c.Feat.Contains("bio") || c.Feat.Contains("geo")) Adjust(c, map, "tourism", 0.4, "Body has biological or geological signals");
                else if (c.Kind == "elw" || c.Kind == "ww" || c.Kind == "aw") Adjust(c, map, "tourism", 0.4, "Body is Earth-like, water or ammonia");
            }
        }

        private static void StrongLinks(SiteCalc c, Dictionary<string, double> map, List<SiteCalc> strong, Result res, SystemLayout layout, string sub)
        {
            var label = sub != null ? "Sub strong link" : "Strong link";
            foreach (var s in strong)
            {
                if (s.Type.Inf == "none" || !s.InCalc) continue;
                var size = s.Type.Tier == 1 ? 0.4 : s.Type.Tier == 2 ? 0.8 : 1.2;
                if (s.Type.Inf != "colony")
                {
                    Adjust(c, map, s.Type.Inf, size, $"{label}: {s.Name} (T{s.Type.Tier})");
                    StrongBoost(c, map, s.Type.Inf, res, layout, label);
                    if (s.Strong != null && sub == null) StrongLinks(c, map, s.Strong, res, layout, s.Type.Inf);
                    continue;
                }

                Economy(s, res, layout);
                if (s.Economies == null) continue;
                foreach (var e in s.Economies.Keys.ToList())
                {
                    if (!s.Intrinsic.Contains(e)) continue;
                    Adjust(c, map, e, size, $"{label} (colony): {s.Name} (T{s.Type.Tier})");
                    StrongBoost(c, map, e, res, layout, label);
                }

                if (s.Strong != null && sub == null) StrongLinks(c, map, s.Strong, res, layout, "*");
            }
        }

        private static void StrongBoost(SiteCalc c, Dictionary<string, double> map, string inf, Result res, SystemLayout layout, string label)
        {
            switch (inf)
            {
                case "agriculture":
                    if (c.Feat.Contains("bio")) Adjust(c, map, inf, 0.4, label + " boost: body has biological signals");
                    if (c.Kind == "elw") Adjust(c, map, inf, 0.8, label + " boost: Earth-like world");
                    if (c.Kind == "ww") Adjust(c, map, inf, 0.4, label + " boost: water world");
                    if (c.Feat.Contains("terraformable")) Adjust(c, map, inf, 0.4, label + " boost: terraformable");
                    if (c.Kind == "ib" || TidalToStar(c, layout)) Adjust(c, map, inf, -0.4, label + ": body is icy or tidally locked to its star");
                    break;
                case "extraction":
                    if (Rich(res.ReserveLevel)) Adjust(c, map, inf, 0.4, label + " boost: major or pristine reserves");
                    else if (Poor(res.ReserveLevel)) Adjust(c, map, inf, -0.4, label + ": low or depleted reserves");
                    if (c.Feat.Contains("volcanism")) Adjust(c, map, inf, 0.4, label + " boost: volcanism");
                    break;
                case "hightech":
                    if (c.Kind == "aw" || c.Kind == "elw" || c.Kind == "ww") Adjust(c, map, inf, 0.4, label + " boost: Earth-like, water or ammonia");
                    if (c.Feat.Contains("bio")) Adjust(c, map, inf, 0.4, label + " boost: biological signals");
                    if (c.Feat.Contains("geo")) Adjust(c, map, inf, 0.4, label + " boost: geological signals");
                    break;
                case "industrial":
                case "refinery":
                    if (Rich(res.ReserveLevel)) Adjust(c, map, inf, 0.4, label + " boost: major or pristine reserves");
                    else if (Poor(res.ReserveLevel)) Adjust(c, map, inf, -0.4, label + ": low or depleted reserves");
                    break;
                case "tourism":
                    if (c.Kind == "aw" || c.Kind == "elw" || c.Kind == "ww") Adjust(c, map, inf, 0.4, label + " boost: Earth-like, water or ammonia");
                    if (c.Feat.Contains("bio")) Adjust(c, map, inf, 0.4, label + " boost: biological signals");
                    if (c.Feat.Contains("geo")) Adjust(c, map, inf, 0.4, label + " boost: geological signals");
                    if (SystemHas(layout, "ns")) Adjust(c, map, inf, 0.4, label + " boost: neutron star");
                    if (SystemHas(layout, "bh")) Adjust(c, map, inf, 0.4, label + " boost: black hole");
                    if (SystemHas(layout, "wd")) Adjust(c, map, inf, 0.4, label + " boost: white dwarf");
                    break;
            }
        }
    }
}
