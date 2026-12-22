using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    // ====================================================================== static game data

    public class SpeciesInfo
    {
        public string Name { get; set; }
        public string Genus { get; set; }
        public long Reward { get; set; }
        public List<string> Keys { get; set; } = new List<string>();
    }

    public static class BioData
    {
        private static Dictionary<string, SpeciesInfo> byName, byKey;
        private static Dictionary<string, int> ranges;
        private static int defaultRange = 100;

        private static void Load()
        {
            if (byName != null) return;
            using (var stream = typeof(BioData).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.bio.json"))
            using (var reader = new StreamReader(stream))
            {
                var root = JObject.Parse(reader.ReadToEnd());
                byName = new Dictionary<string, SpeciesInfo>(StringComparer.OrdinalIgnoreCase);
                byKey = new Dictionary<string, SpeciesInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in ((JObject)root["species"]).Properties())
                {
                    var info = new SpeciesInfo
                    {
                        Name = p.Name,
                        Genus = (string)p.Value["genus"],
                        Reward = (long?)p.Value["reward"] ?? 0,
                        Keys = p.Value["keys"]?.Select(k => (string)k).ToList() ?? new List<string>()
                    };
                    byName[info.Name] = info;
                    foreach (var k in info.Keys) byKey[k] = info;
                }

                ranges = ((JObject)root["ranges"]).Properties().ToDictionary(p => p.Name, p => (int)p.Value, StringComparer.OrdinalIgnoreCase);
                defaultRange = (int?)root["defaultRange"] ?? 100;
            }
        }

        public static SpeciesInfo Find(string speciesKey, string speciesName)
        {
            Load();
            if (speciesKey != null && byKey.TryGetValue(speciesKey, out var a)) return a;
            if (speciesName != null && byName.TryGetValue(speciesName.Trim(), out var b)) return b;
            return null;
        }

        public static List<SpeciesInfo> Search(string text, int max)
        {
            Load();
            return byName.Values.Where(s => s.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 || (s.Genus ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                         .OrderBy(s => s.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenByDescending(s => s.Reward).Take(max).ToList();
        }

        public static int ColonyRange(string genus)
        {
            Load();
            if (genus == null) return defaultRange;
            if (ranges.TryGetValue(genus, out var r)) return r;
            var first = genus.Split(' ')[0];
            return ranges.TryGetValue(first, out r) ? r : defaultRange;
        }

        /// <summary>Species known for a genus with their values (for "what could it be" hints).</summary>
        public static List<SpeciesInfo> SpeciesOf(string genus)
        {
            Load();
            if (genus == null) return new List<SpeciesInfo>();
            return byName.Values.Where(s => string.Equals(s.Genus, genus, StringComparison.OrdinalIgnoreCase) ||
                                            (genus.Length > 4 && s.Genus != null && s.Genus.StartsWith(genus.Substring(0, genus.Length - 1), StringComparison.OrdinalIgnoreCase)))
                                .OrderByDescending(s => s.Reward).ToList();
        }
    }

    public class GuardianSite
    {
        public string System { get; set; }
        public long? Address { get; set; }
        public string Body { get; set; }
        public int? BodyId { get; set; }
        public string Kind { get; set; }
        public string Type { get; set; }
        public int? Idx { get; set; }
        public double? Lat { get; set; }
        public double? Lon { get; set; }
        public double? Heading { get; set; }
        public double? Ls { get; set; }
        public double[] Pos { get; set; }
        public string Related { get; set; }
        public string Title => Kind == "Ruins" ? $"Guardian ruins #{Idx} ({Type})" : Kind == "Beacon" ? "Guardian beacon" : $"Guardian structure ({Type})";
    }

    public static class GuardianData
    {
        private static List<GuardianSite> sites;

        public static List<GuardianSite> All
        {
            get
            {
                if (sites != null) return sites;
                using (var stream = typeof(GuardianData).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.guardian.json"))
                using (var reader = new StreamReader(stream))
                {
                    sites = JObject.Parse(reader.ReadToEnd())["sites"].ToObject<List<GuardianSite>>();
                }

                return sites;
            }
        }

        public static IEnumerable<GuardianSite> InSystem(long address, string name) =>
            All.Where(s => (s.Address.HasValue && s.Address.Value == address) || string.Equals(s.System, name, StringComparison.OrdinalIgnoreCase));
    }

    // ====================================================================== live state

    public class ExoSpecies
    {
        public string Genus { get; set; }
        public string Species { get; set; }
        public string Variant { get; set; }
        public int Stage { get; set; }
        public List<double[]> Samples { get; set; } = new List<double[]>();
        public long Reward { get; set; }
        public int Range { get; set; }
        public bool Complete => Stage >= 3;
    }

    public class SurfacePoi
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public string Note { get; set; }
    }

    public class ExploredBody
    {
        public int BodyId { get; set; }
        public string Name { get; set; }
        public bool IsStar { get; set; }
        public string SubType { get; set; }
        public string Terraform { get; set; }
        public double? MassEM { get; set; }
        public double? StellarMass { get; set; }
        public double? Gravity { get; set; }
        public double? Temperature { get; set; }
        public double? RadiusKm { get; set; }
        public double? PressureAtm { get; set; }
        public string Atmosphere { get; set; }
        public string Volcanism { get; set; }
        public bool Landable { get; set; }
        public Dictionary<string, double> Materials { get; set; } = new Dictionary<string, double>();
        public bool? WasDiscovered { get; set; }
        public bool? WasMapped { get; set; }
        public bool? WasFootfalled { get; set; }
        public bool FootfallByMe { get; set; }
        public string PlanetClassRaw { get; set; }
        public string AtmosphereType { get; set; }
        public string StarTypeRaw { get; set; }
        public Dictionary<string, double> AtmosphereComposition { get; set; } = new Dictionary<string, double>();
        public bool Scanned { get; set; }
        public bool MappedByMe { get; set; }
        public bool MappedEfficiently { get; set; }
        public double? DistanceLs { get; set; }
        public bool MainStar { get; set; }
        public Dictionary<string, int> Signals { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<string> Genuses { get; set; } = new List<string>();
        public Dictionary<string, ExoSpecies> Organics { get; set; } = new Dictionary<string, ExoSpecies>(StringComparer.OrdinalIgnoreCase);
        public List<int> ParentIds { get; set; } = new List<int>();
        public List<LayoutRing> Rings { get; set; } = new List<LayoutRing>();
        public List<SurfacePoi> Pois { get; set; } = new List<SurfacePoi>();
        public double? SemiMajorAxisAu { get; set; }
        public double? Eccentricity { get; set; }
        public double? InclinationDeg { get; set; }
        public double? ArgPeriapsisDeg { get; set; }
        public double? AscendingNodeDeg { get; set; }
        public double? MeanAnomalyDeg { get; set; }
        public DateTime? MeanAnomalyTime { get; set; }
        public double? OrbitDays { get; set; }
        public double? RotationDays { get; set; }
        public double? AxialTiltRad { get; set; }
        public bool TidallyLocked { get; set; }

        public int Count(string signal) => Signals.TryGetValue(signal, out var c) ? c : 0;
        public int BioDone => Organics.Values.Count(o => o.Complete);

        private LayoutBody layoutCache;

        public LayoutBody ToLayout()
        {
            var l = layoutCache ?? new LayoutBody();
            l.BodyId = BodyId;
            l.Name = Name;
            l.Type = IsStar ? "Star" : "Planet";
            l.SubType = SubType;
            l.Terraforming = Terraform;
            l.EarthMasses = MassEM;
            l.SolarMasses = StellarMass;
            l.Gravity = Gravity;
            l.Temperature = Temperature;
            l.Radius = RadiusKm;
            l.Pressure = PressureAtm;
            l.Atmosphere = Atmosphere;
            l.Volcanism = Volcanism;
            l.Landable = Landable;
            l.Materials = Materials;
            l.Signals = Signals;
            l.Genuses = Genuses;
            l.Rings = Rings;
            l.DistanceLs = DistanceLs;
            l.MainStar = MainStar;
            l.ParentIds = ParentIds;
            l.WasFootfalled = WasFootfalled;
            l.FootfallByMe = FootfallByMe;
            l.PlanetClassRaw = PlanetClassRaw;
            l.AtmosphereType = AtmosphereType;
            l.StarTypeRaw = StarTypeRaw;
            l.AtmosphereComposition = AtmosphereComposition;
            l.SemiMajorAxisAu = SemiMajorAxisAu;
            l.Eccentricity = Eccentricity;
            l.InclinationDeg = InclinationDeg;
            l.ArgPeriapsisDeg = ArgPeriapsisDeg;
            l.AscendingNodeDeg = AscendingNodeDeg;
            l.MeanAnomalyDeg = MeanAnomalyDeg;
            l.MeanAnomalyTime = MeanAnomalyTime;
            l.OrbitDays = OrbitDays;
            l.RotationDays = RotationDays;
            l.AxialTiltRad = AxialTiltRad;
            l.TidallyLocked = TidallyLocked;
            l.Organics = Organics.Values.Select(o => new LayoutOrganic { Genus = o.Genus, Species = o.Species, Reward = o.Reward, Complete = o.Complete }).ToList();
            l.Children = new List<LayoutBody>();
            l.Stations = l.Stations ?? new List<NearStation>();
            layoutCache = l;
            return l;
        }

        public bool FirstDiscovery => WasDiscovered == false;
        public long ScanValue => ToLayout().EstimatedScan;
        public long MapValue => IsStar ? 0 : ToLayout().EstimatedScan + ToLayout().EstimatedMapped;

        /// <summary>What this body pays you now: scanned or mapped, with first discovery (×2.6) and first mapped bonuses.</summary>
        public long EstimatedPayout => ToLayout().Payout(MappedByMe, FirstDiscovery, MappedByMe && WasMapped == false, !MappedByMe || MappedEfficiently);

        /// <summary>What it would pay if you map it too (efficiently), with the bonuses that still apply.</summary>
        public long PotentialPayout => IsStar ? EstimatedPayout : ToLayout().Payout(true, FirstDiscovery, WasMapped == false, MappedByMe ? MappedEfficiently : true);

        /// <summary>Exobiology here: known species' value (×5 when nobody has walked here), or the predicted range.</summary>
        public (long done, long max) BioPayout(SystemLayout system)
        {
            var mult = WasFootfalled == false || FootfallByMe && WasFootfalled != true ? 5 : 1;
            var done = Organics.Values.Where(o => o.Complete).Sum(o => o.Reward) * mult;
            var known = Organics.Values.Sum(o => o.Reward) * mult;
            var total = Math.Max(Count("Biological"), Organics.Count);
            if (Organics.Count >= total && total > 0) return (done, known);
            var o2 = system != null ? BioPredict.Outlook(ToLayout(), system) : null;
            var predicted = o2 != null ? o2.MaxValue * mult : 0;
            return (done, Math.Max(known, predicted));
        }

        /// <summary>True for a stand-in built from Spansh data (no Scan event of yours).</summary>
        public bool FromKnown { get; set; }

        /// <summary>A stand-in for a body only Spansh knows, carrying what the journal did record for it.</summary>
        public static ExploredBody FromLayout(LayoutBody l, ExploredBody mine)
        {
            var b = new ExploredBody
            {
                FromKnown = true,
                BodyId = l.BodyId,
                Name = l.Name,
                IsStar = l.IsStar,
                SubType = l.SubType,
                Terraform = l.Terraforming,
                MassEM = l.EarthMasses,
                StellarMass = l.SolarMasses,
                Gravity = l.Gravity,
                Temperature = l.Temperature,
                RadiusKm = l.Radius,
                PressureAtm = l.Pressure,
                Atmosphere = l.Atmosphere,
                Volcanism = l.Volcanism,
                Landable = l.Landable,
                Materials = l.Materials ?? new Dictionary<string, double>(),
                WasDiscovered = true,          // Spansh knows it, so someone got there first
                WasMapped = mine?.WasMapped,
                WasFootfalled = mine?.WasFootfalled ?? l.WasFootfalled,
                FootfallByMe = mine?.FootfallByMe ?? false,
                PlanetClassRaw = l.PlanetClassRaw,
                AtmosphereType = l.AtmosphereType,
                StarTypeRaw = l.StarTypeRaw,
                AtmosphereComposition = l.AtmosphereComposition ?? new Dictionary<string, double>(),
                Scanned = false,
                MappedByMe = mine?.MappedByMe ?? false,
                MappedEfficiently = mine?.MappedEfficiently ?? false,
                DistanceLs = l.DistanceLs ?? mine?.DistanceLs,
                MainStar = l.MainStar,
                Genuses = mine != null && mine.Genuses.Count > 0 ? mine.Genuses : (l.Genuses ?? new List<string>()),
                Organics = mine?.Organics ?? new Dictionary<string, ExoSpecies>(StringComparer.OrdinalIgnoreCase),
                ParentIds = l.ParentIds ?? new List<int>(),
                Rings = l.Rings ?? new List<LayoutRing>(),
                Pois = mine?.Pois ?? new List<SurfacePoi>(),
                SemiMajorAxisAu = l.SemiMajorAxisAu,
                Eccentricity = l.Eccentricity,
                InclinationDeg = l.InclinationDeg,
                ArgPeriapsisDeg = l.ArgPeriapsisDeg,
                AscendingNodeDeg = l.AscendingNodeDeg,
                MeanAnomalyDeg = l.MeanAnomalyDeg,
                MeanAnomalyTime = l.MeanAnomalyTime,
                OrbitDays = l.OrbitDays,
                RotationDays = l.RotationDays,
                AxialTiltRad = l.AxialTiltRad,
                TidallyLocked = l.TidallyLocked,
            };
            foreach (var kv in l.Signals ?? new Dictionary<string, int>()) b.Signals[kv.Key] = kv.Value;
            if (mine != null) foreach (var kv in mine.Signals) b.Signals[kv.Key] = kv.Value;
            return b;
        }

        public bool Valuable => !IsStar && (SubType == "Earth-like world" || SubType == "Water world" || SubType == "Ammonia world" || ToLayout().Terraformable || ScanValue >= 300_000);
    }

    public class ExploredSystem
    {
        public string Name { get; set; }
        public long Address { get; set; }
        public double[] StarPos { get; set; }
        public int? BodyCount { get; set; }
        public int? NonBodyCount { get; set; }
        public double? HonkProgress { get; set; }
        public bool AllFound { get; set; }
        /// <summary>Bodies you have scanned in detail (FSS / scan events).</summary>
        public int ScannedCount => Bodies.Values.Count(b => b.SubType != null);

        /// <summary>
        /// Bodies discovered, as the game's FSS shows it ("100% system bodies discovered"): in populated or
        /// already-known systems the honk reveals every body without writing scan events.
        /// </summary>
        public int DiscoveredCount
        {
            get
            {
                var s = ScannedCount;
                var total = BodyCount ?? 0;
                if (total <= 0) return s;
                if (AllFound || (HonkProgress ?? 0) >= 0.999) return Math.Max(s, total);
                return Math.Max(s, (int)Math.Round((HonkProgress ?? 0) * total));
            }
        }

        /// <summary>Scans were restored from an earlier visit's journal files.</summary>
        public bool FromEarlierVisit { get; set; }
        public Dictionary<int, ExploredBody> Bodies { get; set; } = new Dictionary<int, ExploredBody>();
        /// <summary>Barycentres from ScanBaryCentre events (orbits only, for the 3D system map).</summary>
        public Dictionary<int, LayoutBody> Barycentres { get; set; } = new Dictionary<int, LayoutBody>();

        public ExploredBody Body(int id, string name)
        {
            if (!Bodies.TryGetValue(id, out var b))
            {
                b = new ExploredBody { BodyId = id, Name = name };
                Bodies[id] = b;
            }

            if (!string.IsNullOrEmpty(name)) b.Name = name;
            return b;
        }

        public ExploredBody ByName(string name) => Bodies.Values.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Builds a layout tree (same model as Spansh data) from what the journal recorded.</summary>
        public SystemLayout ToLayout(IEnumerable<NearStation> settlements = null)
        {
            var layout = new SystemLayout { Name = Name, Id64 = Address, Coords = StarPos, BodyCount = BodyCount ?? Bodies.Count };
            foreach (var b in Bodies.Values) layout.Bodies.Add(b.ToLayout());
            layout.Barycentres = Barycentres.Values.ToList();
            if (settlements != null)
            {
                foreach (var st in settlements)
                {
                    var body = layout.Bodies.FirstOrDefault(b => b.Name == st.Body);
                    if (body != null && body.Stations.All(x => x.Name != st.Name)) body.Stations.Add(st);
                }
            }

            var byId = layout.Bodies.ToDictionary(b => b.BodyId);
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

            foreach (var b in layout.Bodies) b.Children = b.Children.OrderBy(c => c.BodyId).ToList();
            layout.Roots = layout.Roots.OrderBy(b => b.MainStar ? 0 : 1).ThenBy(b => b.BodyId).ToList();
            return layout;
        }

        public long TotalPayout => Bodies.Values.Sum(b => b.EstimatedPayout);

        /// <summary>
        /// The game writes no Scan event for bodies the honk reveals in an already-known system (FSS shows 100%
        /// but the journal holds nothing to price). Fills those gaps from a Spansh layout: your own scans always
        /// win; bodies only Spansh knows become stand-ins that keep what the journal did record for them (signals,
        /// DSS mapping, organics). The stand-ins are new objects, never stored in <see cref="Bodies"/>.
        /// </summary>
        public List<ExploredBody> WithKnown(SystemLayout known, out int fromKnown)
        {
            fromKnown = 0;
            var list = Bodies.Values.Where(b => b.SubType != null).ToList();
            if (known == null) return Bodies.Values.ToList();
            var have = new HashSet<int>(list.Select(b => b.BodyId));
            foreach (var l in known.Bodies)
            {
                if (l.IsBarycentre || string.IsNullOrEmpty(l.SubType) || have.Contains(l.BodyId)) continue;
                Bodies.TryGetValue(l.BodyId, out var mine);
                mine = mine ?? ByName(l.Name);
                list.Add(ExploredBody.FromLayout(l, mine));
                have.Add(l.BodyId);
                fromKnown++;
            }

            // signal-only journal entries Spansh did not know about
            list.AddRange(Bodies.Values.Where(b => b.SubType == null && !have.Contains(b.BodyId)));
            return list;
        }
    }

    public class StatusInfo
    {
        public long Flags { get; set; }
        public long Flags2 { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public double? Heading { get; set; }
        public double? Altitude { get; set; }
        public string BodyName { get; set; }
        public double? PlanetRadius { get; set; }
        public long? Balance { get; set; }
        public double? FuelMain { get; set; }
        public double? FuelReservoir { get; set; }
        public double? Cargo { get; set; }
        public string LegalState { get; set; }
        public string Destination { get; set; }
        public long? DestinationSystem { get; set; }
        public int? DestinationBody { get; set; }

        /// <summary>
        /// What the game has on screen: 0 none, 1 right panel, 2 left panel, 3 comms, 4 role panel, 5 station services,
        /// 6 galaxy map, 7 system map, 8 orrery, 9 FSS, 10 SAA, 11 codex.
        /// </summary>
        public int GuiFocus { get; set; }
        public DateTime Time { get; set; }

        public bool HasPosition => Latitude.HasValue && Longitude.HasValue;
        public bool InSrv => (Flags & 0x04000000) != 0;
        public bool InShip => (Flags & 0x01000000) != 0;
        public bool Landed => (Flags & 0x02) != 0;
        public bool OnFoot => (Flags2 & 0x01) != 0;
        public bool Supercruise => (Flags & 0x10) != 0;
        public bool FsdJump => (Flags & 0x40000000) != 0;

        /// <summary>Flying (or driving / walking) in normal space: not in supercruise or a hyperspace jump.</summary>
        public bool NormalSpace => !Supercruise && !FsdJump;
        public bool HardpointsDeployed => (Flags & 0x40) != 0;
        public bool CargoScoopDeployed => (Flags & 0x200) != 0;
        public string Mode => OnFoot ? "On foot" : InSrv ? "SRV" : InShip ? (Landed ? "Ship (landed)" : "Ship") : "";
    }

    public class CommodityNeed
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public int Required { get; set; }
        public int Provided { get; set; }
        public int Remaining => Math.Max(0, Required - Provided);
    }

    public class ConstructionDepot
    {
        public long MarketId { get; set; }
        public string Station { get; set; }
        public string System { get; set; }
        public double Progress { get; set; }
        public bool Complete { get; set; }
        public bool Failed { get; set; }
        public DateTime Updated { get; set; }
        public List<CommodityNeed> Needs { get; set; } = new List<CommodityNeed>();
        public int Remaining => Needs.Sum(n => n.Remaining);
        public string Title => (string.IsNullOrEmpty(Station) ? "Depot " + MarketId : Station) + (string.IsNullOrEmpty(System) ? "" : "  ·  " + System);
    }

    public class Bookmark
    {
        public string System { get; set; }
        public string Body { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public string Note { get; set; }
        public DateTime Time { get; set; }
    }

    public class UnsoldOrganic
    {
        public string Species { get; set; }
        public string Body { get; set; }
        public long Value { get; set; }
        public bool LikelyBonus { get; set; }

        /// <summary>What Vista Genomics should pay: ×5 when nobody had set foot on the body before.</summary>
        public long Payout => Value * (LikelyBonus ? 5 : 1);
    }

    public class LiveSettings
    {
        public int HistoryDays { get; set; } = 14;
        public Dictionary<string, double> MiningTargets { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["Platinum"] = 25, ["Painite"] = 25, ["Osmium"] = 25, ["Low Temperature Diamonds"] = 25, ["Tritium"] = 25
        };
    }

    public class Asteroid
    {
        public int Index { get; set; }
        public string Key { get; set; }
        public List<KeyValuePair<string, double>> Materials { get; set; } = new List<KeyValuePair<string, double>>();
        public string Content { get; set; }
        public string Motherlode { get; set; }
        public double Remaining { get; set; } = 100;
        public int Prospects { get; set; }
        public DateTime First { get; set; }
        public DateTime Last { get; set; }
        public Dictionary<string, int> Refined { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public bool Cracked { get; set; }
        public int RefinedTotal => Refined.Values.Sum();
        public bool Depleted => Remaining <= 0.01;
        public string Top => Materials.Count == 0 ? "?" : $"{Materials[0].Key} {Materials[0].Value:0.#}%";
        public string Summary => string.Join(", ", Materials.Select(m => $"{m.Key} {m.Value:0.#}%"));
    }

    public class RefineEvent
    {
        public DateTime Time { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
    }

    public class MiningSession
    {
        public string Location { get; set; }
        public DateTime Start { get; set; }
        public DateTime LastActivity { get; set; }
        public List<Asteroid> Asteroids { get; } = new List<Asteroid>();
        public Asteroid Last { get; set; }
        public bool LastWasRepeat { get; set; }
        public Dictionary<string, int> Refined { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public int Prospectors { get; set; }
        public int Collectors { get; set; }
        public int Cracked { get; set; }
        public int RefinedTotal => Refined.Values.Sum();

        /// <summary>
        /// Every ton the refinery finished, in order (one MiningRefined event each). The game doesn't write the refinery
        /// bins' fill levels anywhere, so this log is all we know about what the refinery is doing.
        /// </summary>
        public List<RefineEvent> RefineLog { get; } = new List<RefineEvent>();

        /// <summary>Tons refined since <paramref name="since"/>.</summary>
        public int RefinedSince(DateTime since) => RefineLog.Count(r => r.Time >= since);

        /// <summary>Recent refining speed in tons per hour, over the last <paramref name="window"/> (or since the first refine in it).</summary>
        public double RecentTonsPerHour(DateTime now, TimeSpan window) => RateOf(RefineLog, now, window);

        public static double RateOf(IEnumerable<RefineEvent> log, DateTime now, TimeSpan window)
        {
            var recent = log.Where(r => r.Time >= now - window).ToList();
            if (recent.Count < 2) return 0;
            var hours = (now - recent[0].Time).TotalHours;
            return hours > 0.005 ? recent.Count / hours : 0;
        }

        public double TonsPerHour
        {
            get
            {
                var hours = (LastActivity - Start).TotalHours;
                return hours > 0.02 ? RefinedTotal / hours : 0;
            }
        }
    }

    /// <summary>
    /// Reads the game's journal (latest Journal.*.log, live tail), Status.json and Cargo.json itself, so the Exploration
    /// and SRV tabs work independently of EDEngineer's own journal pipeline. Events are applied on a background thread
    /// under a lock; <see cref="Changed"/> / <see cref="StatusChanged"/> are raised on the UI thread.
    /// </summary>
    public class LiveJournal
    {
        private static LiveJournal instance;
        public static LiveJournal Instance => instance ?? (instance = new LiveJournal());

        public readonly object Sync = new object();
        private Timer timer;
        private SynchronizationContext ui;
        private Func<string> folderProvider = () => null;
        private string currentFile;
        private long position;
        private string partial = "";
        private DateTime lastStatusWrite;
        private bool dirty, statusDirty;
        private int busy;

        public string Folder { get; private set; }
        public string Commander { get; private set; }
        public ExploredSystem System { get; private set; } = new ExploredSystem();
        private readonly Dictionary<long, ExploredSystem> systems = new Dictionary<long, ExploredSystem>();

        /// <summary>A system from your journal history (what you scanned there), or null.</summary>
        public ExploredSystem Explored(long address, string name = null)
        {
            lock (Sync)
            {
                if (address != 0 && systems.TryGetValue(address, out var s)) return s;
                if (name != null && string.Equals(System?.Name, name, StringComparison.OrdinalIgnoreCase)) return System;
                return name == null ? null : systems.Values.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            }
        }
        /// <summary>Every system in your journal history plus the current one (a snapshot list).</summary>
        public List<ExploredSystem> AllExplored()
        {
            lock (Sync)
            {
                var list = systems.Values.ToList();
                if (System != null && !list.Contains(System)) list.Add(System);
                return list;
            }
        }

        public StatusInfo Status { get; private set; } = new StatusInfo();
        public string CurrentBody { get; private set; }
        public int? CurrentBodyId { get; private set; }
        public ExoSpecies ActiveScan { get; private set; }
        public ExploredBody ActiveScanBody { get; private set; }
        public List<UnsoldOrganic> UnsoldOrganics { get; } = new List<UnsoldOrganic>();
        public Dictionary<string, int> Cargo { get; private set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public int CargoCapacity { get; private set; }
        public Dictionary<long, ConstructionDepot> Depots { get; private set; } = new Dictionary<long, ConstructionDepot>();
        public List<Bookmark> Bookmarks { get; private set; } = new List<Bookmark>();
        public List<NearStation> Settlements { get; } = new List<NearStation>();
        private readonly Dictionary<long, (string station, string system)> marketNames = new Dictionary<long, (string, string)>();
        public long? DockedMarket { get; private set; }
        public string LastError { get; private set; }
        public DateTime LastEvent { get; private set; }

        public event Action Changed;
        public event Action StatusChanged;

        /// <summary>Every handled journal event, raw (background thread; used by the Inara uploader).</summary>
        public event Action<JObject> JournalEvent;

        public LiveSettings Settings { get; private set; } = new LiveSettings();
        public string TargetName { get; private set; }
        public long TargetAddress { get; private set; }
        public string TargetStarClass { get; private set; }
        public int? TargetJumpsLeft { get; private set; }
        public MiningSession Mining { get; private set; }
        public MiningSession PreviousMining { get; private set; }
        private string pendingRing;
        private bool backfilled;
        private readonly HashSet<long> unsoldSystems = new HashSet<long>();
        private Dictionary<string, List<double[]>> savedSamples = new Dictionary<string, List<double[]>>();
        public int HistoryFiles { get; private set; }

        public int UnsoldSystemCount
        {
            get
            {
                lock (Sync) return unsoldSystems.Count;
            }
        }

        public long UnsoldExplorationValue
        {
            get
            {
                lock (Sync) return unsoldSystems.Select(a => systems.TryGetValue(a, out var s) ? s.TotalPayout : 0).Sum();
            }
        }

        /// <summary>Unsold exobiology (analysed samples since the last sale or death), with the likely first-footfall bonus.</summary>
        public long UnsoldOrganicValue
        {
            get
            {
                lock (Sync) return UnsoldOrganics.Sum(u => u.Payout);
            }
        }

        private static readonly string[] HandledEvents =
        {
            "Commander", "LoadGame", "Loadout", "Location", "FSDJump", "CarrierJump", "FSSDiscoveryScan", "FSSAllBodiesFound", "Scan", "ScanBaryCentre",
            "FSSBodySignals", "SAASignalsFound", "SAAScanComplete", "ApproachBody", "Touchdown", "LaunchSRV", "Disembark", "Liftoff", "LeaveBody", "ScanOrganic",
            "SellOrganicData", "Died", "Resurrect", "CodexEntry", "ApproachSettlement", "Docked", "Undocked", "Cargo",
            "ColonisationConstructionDepot", "ColonisationContribution", "SellExplorationData", "MultiSellExplorationData",
            "ProspectedAsteroid", "MiningRefined", "AsteroidCracked", "LaunchDrone", "SupercruiseEntry", "SupercruiseExit", "Shutdown", "FSDTarget", "NavRoute", "NavRouteClear", "ShipTargeted",
            "Rank", "Progress", "Promotion", "Reputation", "EngineerProgress", "Statistics", "Fileheader", "MarketSell", "RedeemVoucher", "MissionCompleted", "EngineerCraft",
            "CarrierStats", "CarrierLocation", "CarrierJumpRequest", "CarrierJumpCancelled", "CarrierFinance", "CarrierBankTransfer", "CarrierDepositFuel",
            "CarrierCrewServices", "CarrierTradeOrder", "CarrierNameChange", "CarrierDockingPermission", "CarrierBuy", "CarrierDecommission", "CarrierCancelDecommission",
            "CargoTransfer", "MarketBuy", "SellMicroResources", "BuyMicroResources", "FCMaterials",
            "StoredShips", "StoredModules", "ModuleStore", "ShipyardSwap", "ShipyardTransfer", "ShipyardSell", "SellShipOnRebuy", "ShipyardNew", "SetUserShipName",
            "SquadronStartup", "JoinedSquadron", "LeftSquadron", "SquadronCreated", "DisbandedSquadron", "SquadronPromotion", "SquadronDemotion", "KickedFromSquadron"
        };

        private static bool Interesting(string line)
        {
            var i = line.IndexOf("\"event\":\"", StringComparison.Ordinal);
            if (i < 0) return false;
            i += 9;
            var end = line.IndexOf('"', i);
            if (end < 0) return false;
            var name = line.Substring(i, end - i);
            return Array.IndexOf(HandledEvents, name) >= 0 || Array.IndexOf(CommanderTracker.CreditEvents, name) >= 0 || Array.IndexOf(LocalSystem.Events, name) >= 0 || Array.IndexOf(MissionTracker.Events, name) >= 0 || Array.IndexOf(ContactsTracker.Events, name) >= 0 || Array.IndexOf(PickupTracker.Events, name) >= 0;
        }

        /// <summary>Re-reads the journals from scratch (e.g. after changing the number of history days).</summary>
        public void Reload(int historyDays)
        {
            lock (Sync)
            {
                Settings.HistoryDays = Math.Max(0, Math.Min(365, historyDays));
                systems.Clear();
                System = new ExploredSystem();
                UnsoldOrganics.Clear();
                unsoldSystems.Clear();
                Settlements.Clear();
                Mining = null;
                PreviousMining = null;
                ActiveScan = null;
                ActiveScanBody = null;
                backfilled = false;
                restored.Clear();
                currentFile = null;
                position = 0;
                partial = "";
            }

            SaveSettings();
        }

        /// <summary>Startup loading: 0..1 through the journal history, and whether the first full read is done.</summary>
        public double LoadProgress { get; private set; }
        public string LoadingFile { get; private set; }
        public int LoadFilesDone { get; private set; }
        public int LoadFilesTotal { get; private set; }
        public bool Loaded { get; private set; }

        private void Backfill(string folder)
        {
            backfilled = true;
            var since = DateTime.UtcNow.AddDays(-Settings.HistoryDays);
            var files = new DirectoryInfo(folder).GetFiles("Journal.*.log")
                                                 .OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name).ToList();
            if (files.Count == 0) return;
            var latest = files[files.Count - 1];
            var older = files.Take(files.Count - 1).Where(f => f.LastWriteTimeUtc >= since).ToList();
            HistoryFiles = older.Count + 1;
            var totalBytes = Math.Max(1, older.Sum(f => f.Length) + latest.Length);
            long doneBytes = 0;
            LoadFilesTotal = older.Count + 1;
            LoadFilesDone = 0;
            foreach (var f in older)
            {
                LoadingFile = f.Name;
                LoadProgress = (double)doneBytes / totalBytes;
                try
                {
                    using (var stream = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (!Interesting(line)) continue;
                            try
                            {
                                Apply(JObject.Parse(line));
                            }
                            catch
                            {
                                // malformed line
                            }
                        }
                    }
                }
                catch
                {
                    // locked / unreadable: skip
                }

                doneBytes += f.Length;
                LoadFilesDone++;
            }

            LoadingFile = latest.Name;
            LoadProgress = (double)doneBytes / totalBytes;
            currentFile = latest.FullName;
            position = 0;
            partial = "";
        }

        private static string DataFolder => BuildStore.Folder;

        public void Start(Func<string> folder)
        {
            if (folder != null) folderProvider = folder;
            if (timer != null) return;
            ui = SynchronizationContext.Current;
            LoadPersisted();
            timer = new Timer(_ => Tick(), null, 0, 1000);
        }

        // ------------------------------------------------------------------ polling

        private void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                var folder = folderProvider() ?? NavRoute.DefaultJournalFolder;
                if (string.IsNullOrWhiteSpace(folder)) folder = NavRoute.DefaultJournalFolder;
                Folder = folder;
                if (!Directory.Exists(folder))
                {
                    LastError = "Journal folder not found: " + folder;
                    Loaded = true;
                    return;
                }

                ReadStatus(folder);
                if (!backfilled) Backfill(folder);
                ReadJournal(folder);
                LastError = null;
                if (!Loaded)
                {
                    LoadFilesDone = LoadFilesTotal;
                    LoadProgress = 1;
                    Loaded = true;
                }
            }
            catch (Exception ex)
            {
                LastError = ex.GetBaseException().Message;
                Loaded = true;
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
                Flush();
            }
        }

        private void Flush()
        {
            var changed = dirty;
            var status = statusDirty;
            dirty = statusDirty = false;
            if (!changed && !status) return;
            void Raise(object _)
            {
                if (changed) Changed?.Invoke();
                if (status) StatusChanged?.Invoke();
            }

            if (ui != null) ui.Post(Raise, null);
            else Raise(null);
        }

        private void ReadJournal(string folder)
        {
            // Windows often doesn't update LastWriteTime while the game keeps the file open: use the later of
            // creation and last-write time so a new session's journal always wins
            var latest = new DirectoryInfo(folder).GetFiles("Journal.*.log")
                .OrderByDescending(f => f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc).ThenByDescending(f => f.Name).FirstOrDefault();
            if (latest == null) return;
            if (!string.Equals(latest.FullName, currentFile, StringComparison.OrdinalIgnoreCase))
            {
                currentFile = latest.FullName;
                position = 0;
                partial = "";
            }

            using (var stream = new FileStream(currentFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length < position)
                {
                    position = 0;
                    partial = "";
                }

                if (stream.Length == position) return;
                stream.Seek(position, SeekOrigin.Begin);
                using (var reader = new StreamReader(stream))
                {
                    var text = partial + reader.ReadToEnd();
                    position = stream.Length;
                    var lastNewline = text.LastIndexOf('\n');
                    if (lastNewline < 0)
                    {
                        partial = text;
                        return;
                    }

                    partial = text.Substring(lastNewline + 1);
                    foreach (var line in text.Substring(0, lastNewline).Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.Length == 0 || !Interesting(trimmed)) continue;
                        try
                        {
                            Apply(JObject.Parse(trimmed));
                        }
                        catch
                        {
                            // malformed line
                        }
                    }
                }
            }
        }

        private void ReadStatus(string folder)
        {
            var path = Path.Combine(folder, "Status.json");
            if (!File.Exists(path)) return;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (stamp == lastStatusWrite) return;
            lastStatusWrite = stamp;
            string text;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                text = reader.ReadToEnd();
            }

            if (string.IsNullOrWhiteSpace(text)) return;
            var j = JObject.Parse(text);
            lock (Sync)
            {
                Status = ParseStatus(j);
            }

            statusDirty = true;
        }

        public static StatusInfo ParseStatus(JObject j)
        {
            return new StatusInfo
            {
                Flags = (long?)j["Flags"] ?? 0,
                Flags2 = (long?)j["Flags2"] ?? 0,
                Latitude = (double?)j["Latitude"],
                Longitude = (double?)j["Longitude"],
                Heading = (double?)j["Heading"],
                Altitude = (double?)j["Altitude"],
                BodyName = (string)j["BodyName"],
                PlanetRadius = (double?)j["PlanetRadius"],
                Balance = (long?)j["Balance"],
                FuelMain = (double?)j["Fuel"]?["FuelMain"],
                FuelReservoir = (double?)j["Fuel"]?["FuelReservoir"],
                Cargo = (double?)j["Cargo"],
                LegalState = (string)j["LegalState"],
                Destination = (string)j["Destination"]?["Name_Localised"] ?? (string)j["Destination"]?["Name"],
                DestinationSystem = (long?)j["Destination"]?["System"],
                DestinationBody = (int?)j["Destination"]?["Body"],
                GuiFocus = (int?)j["GuiFocus"] ?? 0,
                Time = DateTime.UtcNow
            };
        }

        private void ReadCargoFile()
        {
            try
            {
                var path = Path.Combine(Folder ?? NavRoute.DefaultJournalFolder, "Cargo.json");
                if (!File.Exists(path)) return;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    var j = JObject.Parse(reader.ReadToEnd());
                    if ((string)j["Vessel"] == "Ship" && j["Inventory"] is JArray inv) SetCargo(inv);
                }
            }
            catch
            {
                // file being written
            }
        }

        private void SetCargo(JArray inventory)
        {
            var cargo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in inventory.OfType<JObject>())
            {
                var key = CommodityKey((string)item["Name"]);
                if (key == null) continue;
                var loc = (string)item["Name_Localised"];
                if (!string.IsNullOrEmpty(loc)) lock (CommodityNames) CommodityNames[key] = loc;
                cargo[key] = (cargo.TryGetValue(key, out var c) ? c : 0) + ((int?)item["Count"] ?? 0);
            }

            Cargo = cargo;
        }

        /// <summary>Display names of commodities seen in the journal (key = CommodityKey).</summary>
        public static readonly Dictionary<string, string> CommodityNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string CommodityName(string key)
        {
            if (key == null) return null;
            lock (CommodityNames) if (CommodityNames.TryGetValue(key, out var n)) return n;
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key);
        }

        public static string CommodityKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var n = name.Trim().TrimStart('$').TrimEnd(';').ToLowerInvariant();
            if (n.EndsWith("_name")) n = n.Substring(0, n.Length - 5);
            return n;
        }

        // ------------------------------------------------------------------ events

        private static string Str(JToken t) => t == null || t.Type == JTokenType.Null ? null : (string)t;
        private static double? Dbl(JToken t) => t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float) ? (double?)null : (double)t;
        private static bool? BoolOf(JToken t) => t == null || t.Type != JTokenType.Boolean ? (bool?)null : (bool)t;

        // ------------------------------------------------------------------ revisits

        private Timer restoreTimer;
        private readonly HashSet<long> restored = new HashSet<long>();
        private bool restoreHooked;

        /// <summary>
        /// Coming back to a system you scanned before (outside the journal history the app reads, or where the
        /// discovery scan finds everything at once) writes no new Scan events, so the system would look empty. Its old
        /// scans are read back from the journal files the history index says hold them.
        /// </summary>
        private void ScheduleRestore()
        {
            if (!restoreHooked)
            {
                restoreHooked = true;
                VisitedDb.Instance.Changed += ScheduleRestore;
            }

            if (restoreTimer == null) restoreTimer = new Timer(_ => RestoreEarlierVisit(), null, Timeout.Infinite, Timeout.Infinite);
            restoreTimer.Change(1500, Timeout.Infinite);
        }

        private void RestoreEarlierVisit()
        {
            ExploredSystem sys;
            lock (Sync)
            {
                sys = System;
                if (sys == null || sys.Address == 0 || restored.Contains(sys.Address)) return;
            }

            var db = VisitedDb.Instance;
            if (!db.Ready) return;   // retried when the index is ready (Changed)
            var rec = db.Get(sys.Address, sys.Name);
            lock (Sync) restored.Add(sys.Address);
            if (rec == null || rec.Files == null || rec.Files.Count == 0) return;
            var folder = Folder;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) folder = NavRoute.DefaultJournalFolder;
            var marker = "\"SystemAddress\":" + sys.Address.ToString(CultureInfo.InvariantCulture);
            var wanted = new[] { "Scan", "FSSDiscoveryScan", "FSSAllBodiesFound", "FSSBodySignals", "SAASignalsFound", "SAAScanComplete" };
            var lines = new List<JObject>();
            foreach (var file in rec.Files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var path = Path.Combine(folder, file);
                    if (!File.Exists(path)) continue;
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.IndexOf(marker, StringComparison.Ordinal) < 0) continue;
                            try
                            {
                                var j = JObject.Parse(line);
                                if (Array.IndexOf(wanted, (string)j["event"]) >= 0 && ((long?)j["SystemAddress"] ?? 0) == sys.Address) lines.Add(j);
                            }
                            catch
                            {
                                // malformed
                            }
                        }
                    }
                }
                catch
                {
                    // locked
                }
            }

            if (lines.Count == 0) return;
            lock (Sync)
            {
                var keepHonk = sys.HonkProgress;
                var keepCount = sys.BodyCount;
                foreach (var j in lines)
                {
                    // never overwrite what this visit already recorded
                    if ((string)j["event"] == "Scan" && j["BodyID"] != null && sys.Bodies.TryGetValue((int)j["BodyID"], out var b) && b.Scanned) continue;
                    try
                    {
                        Apply(j, true);
                    }
                    catch
                    {
                        // skip
                    }
                }

                if (keepHonk.HasValue) sys.HonkProgress = keepHonk;
                if (keepCount.HasValue) sys.BodyCount = keepCount;
                sys.FromEarlierVisit = true;
                backfilling = false;
            }

            if (ui != null) ui.Post(_ => Changed?.Invoke(), null);
            else Changed?.Invoke();
        }

        /// <summary>Vista Genomics lets you sell samples one by one: drop only the species in this sale.</summary>
        private void SellOrganics(JObject e)
        {
            var sold = (e["BioData"] as JArray)?.OfType<JObject>().ToList();
            if (sold == null || sold.Count == 0)
            {
                UnsoldOrganics.Clear();
                return;
            }

            var matched = 0;
            foreach (var b in sold)
            {
                var names = new[] { Str(b["Species_Localised"]), Str(b["Species"]) }.Where(n => !string.IsNullOrEmpty(n)).ToList();
                var hit = UnsoldOrganics.FirstOrDefault(u => u.Species != null && names.Any(n => string.Equals(n, u.Species, StringComparison.OrdinalIgnoreCase)));
                if (hit == null) continue;
                UnsoldOrganics.Remove(hit);
                matched++;
            }

            // names we couldn't match (older journals, other languages): assume everything was sold, as before
            if (matched == 0) UnsoldOrganics.Clear();
        }

        private ExploredSystem SystemFor(long address, string name)
        {
            if (address != 0 && address == System.Address) return System;
            if (address != 0 && systems.TryGetValue(address, out var s)) return s;
            if (address == 0 && name != null && string.Equals(name, System.Name, StringComparison.OrdinalIgnoreCase)) return System;
            s = new ExploredSystem { Name = name, Address = address };
            if (address != 0) systems[address] = s;
            return s;
        }

        /// <summary>Applies one journal event (public for tests).</summary>
        public void Apply(JObject e) => Apply(e, false);

        private bool backfilling;

        private void Apply(JObject e, bool backfill)
        {
            var name = (string)e["event"];
            if (name == null) return;
            if (!backfill)
            {
                try
                {
                    JournalEvent?.Invoke(e);
                }
                catch
                {
                    // listeners must not break the journal reader
                }
            }

            lock (Sync)
            {
                backfilling = backfill;
                if (!backfill) LastEvent = (DateTime?)e["timestamp"] ?? LastEvent;
                switch (name)
                {
                    case "Commander":
                    case "LoadGame":
                        if (name == "LoadGame") EndMining();
                        Commander = Str(e["Commander"]) ?? Str(e["Name"]) ?? Commander;
                        if (name == "LoadGame") CargoCapacity = (int?)e["CargoCapacity"] ?? CargoCapacity;
                        break;
                    case "Loadout":
                        CargoCapacity = (int?)e["CargoCapacity"] ?? CargoCapacity;
                        break;
                    case "Location":
                    case "FSDJump":
                    case "CarrierJump":
                        {
                            if (name != "CarrierJump") EndMining();
                            if (TargetAddress != 0 && TargetAddress == ((long?)e["SystemAddress"] ?? 0))
                            {
                                TargetName = null;
                                TargetAddress = 0;
                            }
                            var address = (long?)e["SystemAddress"] ?? 0;
                            var sys = SystemFor(address, Str(e["StarSystem"]));
                            sys.Name = Str(e["StarSystem"]) ?? sys.Name;
                            if (e["StarPos"] is JArray pos && pos.Count == 3) sys.StarPos = pos.Select(v => (double)v).ToArray();
                            System = sys;
                            var bodyType = Str(e["BodyType"]);
                            CurrentBody = name == "Location" && (bodyType == "Planet" || bodyType == "PlanetaryRing") ? Str(e["Body"]) : null;
                            CurrentBodyId = CurrentBody != null ? (int?)e["BodyID"] : null;
                            if (name == "FSDJump") ActiveScan = null;
                            if (name == "Location" && (bool?)e["Docked"] == true) DockedMarket = (long?)e["MarketID"];
                            ScheduleRestore();
                            break;
                        }

                    case "FSSDiscoveryScan":
                        {
                            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, Str(e["SystemName"]));
                            sys.BodyCount = (int?)e["BodyCount"];
                            sys.NonBodyCount = (int?)e["NonBodyCount"];
                            sys.HonkProgress = Dbl(e["Progress"]);
                            break;
                        }

                    case "FSSAllBodiesFound":
                        {
                            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, Str(e["SystemName"]));
                            sys.AllFound = true;
                            sys.BodyCount = (int?)e["Count"] ?? sys.BodyCount;
                            break;
                        }

                    case "ScanBaryCentre":
                        {
                            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, Str(e["StarSystem"]));
                            var id = (int?)e["BodyID"] ?? -1;
                            if (id < 0) break;
                            var bc = new LayoutBody { BodyId = id, Type = "Barycentre", Name = "Barycentre " + id };
                            ApplyOrbit(e, (a, ecc, inc, peri, node, mean, time) =>
                            {
                                bc.SemiMajorAxisAu = a;
                                bc.Eccentricity = ecc;
                                bc.InclinationDeg = inc;
                                bc.ArgPeriapsisDeg = peri;
                                bc.AscendingNodeDeg = node;
                                bc.MeanAnomalyDeg = mean;
                                bc.MeanAnomalyTime = time;
                            });
                            bc.OrbitDays = Dbl(e["OrbitalPeriod"]) / 86400.0;
                            sys.Barycentres[id] = bc;
                            break;
                        }

                    case "Scan":
                        ApplyScan(e);
                        {
                            var address = (long?)e["SystemAddress"] ?? 0;
                            if (address != 0 && !backfilling) unsoldSystems.Add(address);
                        }

                        break;

                    case "FSSBodySignals":
                    case "SAASignalsFound":
                        {
                            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, null);
                            var bodyName = Str(e["BodyName"]);
                            var signals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                            if (e["Signals"] is JArray arr)
                            {
                                foreach (var s in arr.OfType<JObject>())
                                {
                                    var raw = Str(s["Type"]);
                                    if (raw == null) continue;
                                    var type = raw.StartsWith("$SAA_SignalType_", StringComparison.OrdinalIgnoreCase) ? Spansh.CleanSignal(raw) : Str(s["Type_Localised"]) ?? raw;
                                    signals[type] = (int?)s["Count"] ?? 1;
                                }
                            }

                            if (bodyName != null && bodyName.EndsWith(" Ring", StringComparison.OrdinalIgnoreCase))
                            {
                                var ring = sys.Bodies.Values.SelectMany(b => b.Rings).FirstOrDefault(r => string.Equals(r.Name, bodyName, StringComparison.OrdinalIgnoreCase));
                                if (ring != null) ring.Hotspots = signals;
                                break;
                            }

                            var body = sys.Body((int?)e["BodyID"] ?? -1, bodyName);
                            foreach (var kv in signals) body.Signals[kv.Key] = kv.Value;
                            if (e["Genuses"] is JArray genuses)
                            {
                                body.Genuses = genuses.OfType<JObject>().Select(g => Str(g["Genus_Localised"]) ?? Spansh.CleanGenus(Str(g["Genus"]))).Where(g => g != null).Distinct().ToList();
                            }

                            break;
                        }

                    case "SAAScanComplete":
                        {
                            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, null);
                            var body = sys.Body((int?)e["BodyID"] ?? -1, Str(e["BodyName"]));
                            body.MappedByMe = true;
                            var probes = (int?)e["ProbesUsed"];
                            var target = (int?)e["EfficiencyTarget"];
                            body.MappedEfficiently = probes.HasValue && target.HasValue && probes.Value <= target.Value;
                            break;
                        }

                    case "ApproachBody":
                    case "Touchdown":
                    case "Liftoff":
                        CurrentBody = Str(e["Body"]) ?? CurrentBody;
                        CurrentBodyId = (int?)e["BodyID"] ?? CurrentBodyId;
                        // where the ship is parked, for the Rhino deposit radar's "back to the ship"
                        if (name == "Touchdown" && BoolOf(e["PlayerControlled"]) != false && Dbl(e["Latitude"]) is double tlat && Dbl(e["Longitude"]) is double tlon && IsLive(e))
                            SurfaceDeposits.Instance.SetShip(Str(e["StarSystem"]) ?? System?.Name, Str(e["Body"]), tlat, tlon);
                        break;
                    case "LaunchSRV":
                        // Status.json still holds the ship's position when the SRV drops out of it
                        if (IsLive(e) && Status.HasPosition && Status.BodyName != null)
                            SurfaceDeposits.Instance.SetShip(System?.Name, Status.BodyName, Status.Latitude.Value, Status.Longitude.Value);
                        break;
                    case "Disembark":
                        if (BoolOf(e["OnPlanet"]) == true && (int?)e["BodyID"] is int dbid)
                        {
                            var dsys = SystemFor((long?)e["SystemAddress"] ?? 0, Str(e["StarSystem"]));
                            dsys.Body(dbid, Str(e["Body"])).FootfallByMe = true;
                        }

                        break;
                    case "LeaveBody":
                        CurrentBody = null;
                        CurrentBodyId = null;
                        break;

                    case "ScanOrganic":
                        ApplyOrganic(e);
                        break;

                    case "SellOrganicData":
                        SellOrganics(e);
                        break;
                    case "Died":
                    case "Resurrect":
                        if (name == "Died")
                        {
                            UnsoldOrganics.Clear();
                            unsoldSystems.Clear();
                        }

                        break;

                    case "SellExplorationData":
                    case "MultiSellExplorationData":
                        {
                            var names = new List<string>();
                            if (e["Systems"] is JArray sold) names.AddRange(sold.Select(x => (string)x));
                            if (e["Discovered"] is JArray disc) names.AddRange(disc.OfType<JObject>().Select(x => (string)x["SystemName"]));
                            foreach (var n in names.Where(n => n != null))
                            {
                                foreach (var a in unsoldSystems.Where(a => systems.TryGetValue(a, out var ss) && string.Equals(ss.Name, n, StringComparison.OrdinalIgnoreCase)).ToList()) unsoldSystems.Remove(a);
                            }

                            break;
                        }

                    case "SupercruiseExit":
                        {
                            var bt = Str(e["BodyType"]);
                            pendingRing = bt == "PlanetaryRing" || (Str(e["Body"]) ?? "").EndsWith(" Ring") ? Str(e["Body"]) : null;
                            break;
                        }

                    case "SupercruiseEntry":
                    case "Shutdown":
                        EndMining();
                        break;

                    case "ProspectedAsteroid":
                        ApplyProspect(e);
                        break;

                    case "FSDTarget":
                        TargetName = Str(e["Name"]);
                        TargetAddress = (long?)e["SystemAddress"] ?? 0;
                        TargetStarClass = Str(e["StarClass"]);
                        TargetJumpsLeft = (int?)e["RemainingJumpsInRoute"];
                        break;

                    case "NavRouteClear":
                        TargetJumpsLeft = null;
                        break;

                    case "MiningRefined":
                        {
                            var m = StartMining(e);
                            var type = Str(e["Type_Localised"]) ?? CommodityKey(Str(e["Type"]));
                            if (type == null) break;
                            m.Refined[type] = (m.Refined.TryGetValue(type, out var c) ? c : 0) + 1;
                            // Rhino surface mining: remember where the SRV stood while it refined (the game never logs deposit positions)
                            if (IsLive(e) && Status.InSrv && Status.HasPosition && (Status.PlanetRadius ?? 0) > 0)
                                SurfaceDeposits.Instance.Refined(System?.Name, Status.BodyName ?? CurrentBody, Status.Latitude.Value, Status.Longitude.Value, Status.PlanetRadius.Value, type);
                            m.RefineLog.Add(new RefineEvent { Time = ((DateTime?)e["timestamp"] ?? DateTime.UtcNow).ToUniversalTime(), Key = CommodityKey(Str(e["Type"])), Name = type });
                            if (m.Last != null && (m.LastActivity - m.Last.Last).TotalMinutes < 15) m.Last.Refined[type] = (m.Last.Refined.TryGetValue(type, out var c2) ? c2 : 0) + 1;
                            break;
                        }

                    case "AsteroidCracked":
                        {
                            var m = StartMining(e);
                            m.Cracked++;
                            var core = m.Asteroids.LastOrDefault(a => !string.IsNullOrEmpty(a.Motherlode) && !a.Cracked);
                            if (core != null) core.Cracked = true;
                            break;
                        }

                    case "LaunchDrone":
                        {
                            var type = Str(e["Type"]);
                            if (type != "Prospector" && type != "Collection") break;
                            var m = StartMining(e);
                            if (type == "Prospector") m.Prospectors++;
                            else m.Collectors++;
                            break;
                        }

                    case "CodexEntry":
                        {
                            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, Str(e["System"]));
                            var bodyId = (int?)e["BodyID"];
                            var lat = Dbl(e["Latitude"]);
                            var lon = Dbl(e["Longitude"]);
                            if (bodyId == null || lat == null || lon == null) break;
                            var body = sys.Body(bodyId.Value, null);
                            var poiName = Str(e["Name_Localised"]) ?? Str(e["Name"]);
                            if (body.Pois.Any(p => p.Name == poiName && Math.Abs(p.Lat - lat.Value) < 0.0005 && Math.Abs(p.Lon - lon.Value) < 0.0005)) break;
                            body.Pois.Add(new SurfacePoi { Name = poiName, Kind = Str(e["SubCategory_Localised"]) ?? Str(e["Category_Localised"]) ?? "Codex", Lat = lat.Value, Lon = lon.Value });
                            break;
                        }

                    case "ApproachSettlement":
                        {
                            var settlement = new NearStation
                            {
                                Name = Str(e["Name_Localised"]) ?? Str(e["Name"]),
                                Type = "Settlement",
                                Body = Str(e["BodyName"]),
                                Faction = Str(e["StationFaction"]?["Name"]),
                                Economy = Str(e["StationEconomy_Localised"]),
                                Services = (e["StationServices"] as JArray)?.Select(s => (string)s).ToList() ?? new List<string>()
                            };
                            var lat = Dbl(e["Latitude"]);
                            var lon = Dbl(e["Longitude"]);
                            Settlements.RemoveAll(s => s.Name == settlement.Name && s.Body == settlement.Body);
                            Settlements.Add(settlement);
                            if (lat.HasValue && lon.HasValue && e["BodyID"] != null)
                            {
                                var sys = SystemFor((long?)e["SystemAddress"] ?? 0, null);
                                var body = sys.Body((int)e["BodyID"], settlement.Body);
                                body.Pois.RemoveAll(p => p.Kind == "Settlement" && p.Name == settlement.Name);
                                body.Pois.Add(new SurfacePoi { Name = settlement.Name, Kind = "Settlement", Lat = lat.Value, Lon = lon.Value, Note = settlement.Economy });
                            }

                            break;
                        }

                    case "Docked":
                        {
                            var market = (long?)e["MarketID"];
                            if (market.HasValue)
                            {
                                marketNames[market.Value] = (Str(e["StationName_Localised"]) ?? Str(e["StationName"]), Str(e["StarSystem"]));
                                DockedMarket = market;
                                if (Depots.TryGetValue(market.Value, out var depot))
                                {
                                    depot.Station = marketNames[market.Value].station ?? depot.Station;
                                    depot.System = marketNames[market.Value].system ?? depot.System;
                                }
                            }

                            break;
                        }

                    case "Undocked":
                        DockedMarket = null;
                        break;

                    case "Cargo":
                        if (Str(e["Vessel"]) == "Ship" || e["Vessel"] == null)
                        {
                            if (e["Inventory"] is JArray inv) SetCargo(inv);
                            else ReadCargoFile();
                        }

                        break;

                    case "ColonisationConstructionDepot":
                        {
                            var market = (long?)e["MarketID"];
                            if (market == null) break;
                            if (!Depots.TryGetValue(market.Value, out var depot)) Depots[market.Value] = depot = new ConstructionDepot { MarketId = market.Value };
                            if (marketNames.TryGetValue(market.Value, out var names))
                            {
                                depot.Station = names.station ?? depot.Station;
                                depot.System = names.system ?? depot.System;
                            }

                            if (depot.System == null) depot.System = System.Name;
                            depot.Progress = Dbl(e["ConstructionProgress"]) ?? depot.Progress;
                            depot.Complete = BoolOf(e["ConstructionComplete"]) ?? depot.Complete;
                            depot.Failed = BoolOf(e["ConstructionFailed"]) ?? depot.Failed;
                            depot.Updated = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
                            if (e["ResourcesRequired"] is JArray req)
                            {
                                depot.Needs = req.OfType<JObject>().Select(r => new CommodityNeed
                                {
                                    Key = CommodityKey(Str(r["Name"])),
                                    Name = Str(r["Name_Localised"]) ?? CommodityKey(Str(r["Name"])),
                                    Required = (int?)r["RequiredAmount"] ?? 0,
                                    Provided = (int?)r["ProvidedAmount"] ?? 0
                                }).ToList();
                            }

                            persistDirty = true;
                            break;
                        }

                    case "ColonisationContribution":
                        {
                            var market = (long?)e["MarketID"];
                            if (market == null || !Depots.TryGetValue(market.Value, out var depot)) break;
                            if (e["Contributions"] is JArray contributions)
                            {
                                foreach (var c in contributions.OfType<JObject>())
                                {
                                    var key = CommodityKey(Str(c["Name"]));
                                    var need = depot.Needs.FirstOrDefault(n => n.Key == key);
                                    if (need != null) need.Provided += (int?)c["Amount"] ?? 0;
                                }
                            }

                            persistDirty = true;
                            break;
                        }

                    default:
                        return; // nothing changed
                }

                dirty = true;
            }

            if (persistDirty) SaveDepots();
            if (samplesDirty) SaveSamples();
        }

        private bool persistDirty;

        private static string NiceStar(string starType, string luminosity)
        {
            if (string.IsNullOrEmpty(starType)) return null;
            if (starType == "N") return "Neutron Star";
            if (starType == "H" || starType == "SupermassiveBlackHole") return "Black Hole";
            if (starType.StartsWith("D")) return "White Dwarf (" + starType + ") Star";
            if (starType == "TTS") return "T Tauri Star";
            if (starType == "AeBe") return "Herbig Ae/Be Star";
            if (starType.StartsWith("W")) return "Wolf-Rayet (" + starType + ") Star";
            if (starType.StartsWith("C") || starType == "MS" || starType == "S") return "Carbon (" + starType + ") Star";
            var giant = starType.Contains("SuperGiant") || starType.Contains("Giant");
            var cls = starType.Replace("_RedGiant", "").Replace("_OrangeGiant", "").Replace("_BlueWhiteSuperGiant", "").Replace("_WhiteSuperGiant", "").Replace("_RedSuperGiant", "").Replace("_BlueSuperGiant", "").Replace("_AFGKMSuperGiant", "");
            return cls + (giant ? " (giant) Star" : " Star") + (string.IsNullOrEmpty(luminosity) ? "" : " " + luminosity);
        }

        private static readonly Dictionary<string, string> planetNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Earthlike body"] = "Earth-like world",
            ["Metal rich body"] = "Metal-rich body",
            ["High metal content body"] = "High metal content world",
            ["Rocky ice body"] = "Rocky Ice world",
            ["Sudarsky class I gas giant"] = "Class I gas giant",
            ["Sudarsky class II gas giant"] = "Class II gas giant",
            ["Sudarsky class III gas giant"] = "Class III gas giant",
            ["Sudarsky class IV gas giant"] = "Class IV gas giant",
            ["Sudarsky class V gas giant"] = "Class V gas giant",
            ["Gas giant with water based life"] = "Gas giant with water-based life",
            ["Gas giant with ammonia based life"] = "Gas giant with ammonia-based life",
            ["Helium rich gas giant"] = "Helium-rich gas giant",
            ["Water giant"] = "Water giant",
        };

        private void ApplyScan(JObject e)
        {
            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, Str(e["StarSystem"]));
            var bodyName = Str(e["BodyName"]);
            if (bodyName != null && (bodyName.EndsWith(" Belt Cluster", StringComparison.OrdinalIgnoreCase) || bodyName.Contains(" Belt Cluster "))) return;
            var body = sys.Body((int?)e["BodyID"] ?? -1, bodyName);
            body.Scanned = true;
            body.DistanceLs = Dbl(e["DistanceFromArrivalLS"]) ?? body.DistanceLs;
            body.WasDiscovered = BoolOf(e["WasDiscovered"]) ?? body.WasDiscovered;
            body.WasMapped = BoolOf(e["WasMapped"]) ?? body.WasMapped;
            body.WasFootfalled = BoolOf(e["WasFootfalled"]) ?? body.WasFootfalled;
            if (e["StarType"] != null)
            {
                body.IsStar = true;
                body.SubType = NiceStar(Str(e["StarType"]), Str(e["Luminosity"]));
                body.StarTypeRaw = Str(e["StarType"]);
                body.StellarMass = Dbl(e["StellarMass"]);
                body.Temperature = Dbl(e["SurfaceTemperature"]);
                body.MainStar = body.DistanceLs.HasValue && body.DistanceLs.Value < 0.001;
                body.RadiusKm = Dbl(e["Radius"]) / 1000;
            }
            else
            {
                var cls = Str(e["PlanetClass"]);
                body.SubType = cls != null && planetNames.TryGetValue(cls, out var nice) ? nice : cls;
                body.PlanetClassRaw = cls;
                body.AtmosphereType = Str(e["AtmosphereType"]) ?? body.AtmosphereType;
                if (e["AtmosphereComposition"] is JArray comp)
                    body.AtmosphereComposition = comp.OfType<JObject>().Where(c => c["Name"] != null).GroupBy(c => Str(c["Name"])).ToDictionary(g => g.Key, g => Dbl(g.First()["Percent"]) ?? 0);
                body.Terraform = Str(e["TerraformState"]);
                body.MassEM = Dbl(e["MassEM"]);
                body.Gravity = Dbl(e["SurfaceGravity"]) / 9.80665;
                body.Temperature = Dbl(e["SurfaceTemperature"]);
                body.RadiusKm = Dbl(e["Radius"]) / 1000;
                body.PressureAtm = Dbl(e["SurfacePressure"]) / 101325;
                var atmo = Str(e["Atmosphere"]);
                body.Atmosphere = string.IsNullOrEmpty(atmo) ? null : char.ToUpper(atmo[0]) + atmo.Substring(1);
                var volc = Str(e["Volcanism"]);
                body.Volcanism = string.IsNullOrEmpty(volc) ? null : char.ToUpper(volc[0]) + volc.Substring(1);
                body.Landable = BoolOf(e["Landable"]) ?? false;
                if (e["Materials"] is JArray mats)
                {
                    body.Materials = mats.OfType<JObject>().Where(m => m["Name"] != null).ToDictionary(
                        m => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Str(m["Name_Localised"]) ?? Str(m["Name"])), m => Dbl(m["Percent"]) ?? 0);
                }
            }

            ApplyOrbit(e, (a, ecc, inc, peri, node, mean, time) =>
            {
                body.SemiMajorAxisAu = a;
                body.Eccentricity = ecc;
                body.InclinationDeg = inc;
                body.ArgPeriapsisDeg = peri;
                body.AscendingNodeDeg = node;
                body.MeanAnomalyDeg = mean;
                body.MeanAnomalyTime = time;
            });
            body.OrbitDays = Dbl(e["OrbitalPeriod"]) / 86400.0 ?? body.OrbitDays;
            body.RotationDays = Dbl(e["RotationPeriod"]) / 86400.0 ?? body.RotationDays;
            body.AxialTiltRad = Dbl(e["AxialTilt"]) ?? body.AxialTiltRad;
            body.TidallyLocked = BoolOf(e["TidalLock"]) ?? body.TidallyLocked;
            if (e["Parents"] is JArray parents)
            {
                body.ParentIds = parents.OfType<JObject>().Select(p => p.Properties().FirstOrDefault()).Where(p => p != null).Select(p => (int)p.Value).ToList();
            }

            if (e["Rings"] is JArray rings)
            {
                foreach (var r in rings.OfType<JObject>())
                {
                    var ringName = Str(r["Name"]);
                    if (ringName == null || body.Rings.Any(x => x.Name == ringName)) continue;
                    var cls = (Str(r["RingClass"]) ?? "").Replace("eRingClass_", "").Replace("MetalRich", "Metal Rich");
                    body.Rings.Add(new LayoutRing { Name = ringName, Type = cls, IsBelt = ringName.IndexOf("Belt", StringComparison.OrdinalIgnoreCase) >= 0 });
                }
            }
        }

        /// <summary>Orbital elements of a Scan / ScanBaryCentre event (semi-major axis in metres → AU).</summary>
        private static void ApplyOrbit(JObject e, Action<double?, double?, double?, double?, double?, double?, DateTime?> set)
        {
            var a = Dbl(e["SemiMajorAxis"]);
            if (!a.HasValue) return;
            set(a / 149_597_870_700.0, Dbl(e["Eccentricity"]), Dbl(e["OrbitalInclination"]), Dbl(e["Periapsis"]), Dbl(e["AscendingNode"]), Dbl(e["MeanAnomaly"]), (DateTime?)e["timestamp"]);
        }

        /// <summary>An event happening now (not history being read back), so Status.json describes the same moment.</summary>
        private bool IsLive(JObject e)
        {
            if (backfilling) return false;
            var t = (DateTime?)e["timestamp"];
            return t.HasValue && Math.Abs((DateTime.UtcNow - t.Value.ToUniversalTime()).TotalSeconds) < 120;
        }

        private void ApplyOrganic(JObject e)
        {
            var sys = SystemFor((long?)e["SystemAddress"] ?? 0, null);
            var bodyId = (int?)e["Body"] ?? -1;
            var body = sys.Body(bodyId, null);
            var speciesKey = Str(e["Species"]);
            var speciesName = Str(e["Species_Localised"]) ?? speciesKey;
            var genus = Str(e["Genus_Localised"]) ?? Spansh.CleanGenus(Str(e["Genus"]));
            var info = BioData.Find(speciesKey, speciesName);
            if (!body.Organics.TryGetValue(speciesName ?? "?", out var exo))
            {
                exo = new ExoSpecies { Species = info?.Name ?? speciesName, Genus = info?.Genus ?? genus, Reward = info?.Reward ?? 0 };
                body.Organics[speciesName ?? "?"] = exo;
            }

            exo.Variant = Str(e["Variant_Localised"]) ?? exo.Variant;
            exo.Range = BioData.ColonyRange(exo.Genus ?? genus);
            if (!string.IsNullOrEmpty(exo.Genus) && !body.Genuses.Any(g => g.StartsWith(exo.Genus.Substring(0, Math.Min(5, exo.Genus.Length)), StringComparison.OrdinalIgnoreCase))) body.Genuses.Add(exo.Genus);

            // sample positions only make sense for events happening now (Status.json reflects the present)
            var timestamp = (DateTime?)e["timestamp"];
            var isLive = timestamp.HasValue && (DateTime.UtcNow - timestamp.Value.ToUniversalTime()).TotalSeconds < 120;
            double[] here = isLive && Status.HasPosition ? new[] { Status.Latitude.Value, Status.Longitude.Value } : null;

            var sampleKey = $"{sys.Address}|{bodyId}|{exo.Species}";
            savedSamples.TryGetValue(sampleKey, out var saved);
            switch (Str(e["ScanType"]))
            {
                case "Log":
                    exo.Stage = 1;
                    exo.Samples = here != null ? new List<double[]> { here } : saved != null && saved.Count > 0 ? new List<double[]> { saved[0] } : new List<double[]>();
                    if (here != null) RememberSamples(sampleKey, exo.Samples);
                    break;
                case "Sample":
                    exo.Stage = Math.Min(3, Math.Max(exo.Stage, 1) + 1);
                    if (here != null)
                    {
                        exo.Samples.Add(here);
                        RememberSamples(sampleKey, exo.Samples);
                    }
                    else if (saved != null && saved.Count > exo.Samples.Count)
                    {
                        exo.Samples = saved.Take(Math.Min(saved.Count, exo.Stage)).ToList();
                    }

                    break;
                case "Analyse":
                    exo.Stage = 3;
                    UnsoldOrganics.Add(new UnsoldOrganic { Species = exo.Species, Body = body.Name, Value = exo.Reward, LikelyBonus = body.WasFootfalled == false });
                    if (saved != null) RememberSamples(sampleKey, null);
                    break;
            }

            ActiveScan = exo.Complete ? null : exo;
            ActiveScanBody = exo.Complete ? null : body;
        }

        private void RememberSamples(string key, List<double[]> samples)
        {
            if (samples == null) savedSamples.Remove(key);
            else savedSamples[key] = samples.ToList();
            samplesDirty = true;
        }

        private bool samplesDirty;

        // ------------------------------------------------------------------ mining

        private MiningSession StartMining(JObject e)
        {
            var time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            if (Mining == null)
            {
                Mining = new MiningSession { Start = time, Location = pendingRing ?? CurrentBody ?? System.Name };
            }

            Mining.LastActivity = time;
            return Mining;
        }

        private void EndMining()
        {
            if (Mining == null) return;
            PreviousMining = Mining;
            Mining = null;
        }

        public static string AsteroidKey(IEnumerable<KeyValuePair<string, double>> materials, string content, string motherlode) =>
            (content ?? "") + "|" + (motherlode ?? "") + "|" + string.Join(",", materials.OrderBy(m => m.Key).Select(m => m.Key + ":" + m.Value.ToString("0.00", CultureInfo.InvariantCulture)));

        private void ApplyProspect(JObject e)
        {
            var m = StartMining(e);
            var materials = (e["Materials"] as JArray)?.OfType<JObject>()
                                                       .Select(x => new KeyValuePair<string, double>(Str(x["Name_Localised"]) ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(CommodityKey(Str(x["Name"])) ?? "?"), Dbl(x["Proportion"]) ?? 0))
                                                       .OrderByDescending(x => x.Value).ToList() ?? new List<KeyValuePair<string, double>>();
            var content = (Str(e["Content_Localised"]) ?? Str(e["Content"]) ?? "").Replace("Material Content:", "").Replace("$AsteroidMaterialContent_", "").TrimEnd(';').Trim();
            var motherlode = Str(e["MotherlodeMaterial_Localised"]) ?? Str(e["MotherlodeMaterial"]);
            var key = AsteroidKey(materials, content, motherlode);
            var time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            var existing = m.Asteroids.FirstOrDefault(a => a.Key == key);
            m.LastWasRepeat = existing != null;
            if (existing == null)
            {
                existing = new Asteroid { Index = m.Asteroids.Count + 1, Key = key, Materials = materials, Content = content, Motherlode = motherlode, First = time };
                m.Asteroids.Add(existing);
            }

            existing.Prospects++;
            existing.Last = time;
            existing.Remaining = Dbl(e["Remaining"]) ?? existing.Remaining;
            m.Last = existing;
        }

        /// <summary>Mine / skip advice for an asteroid against the configured targets.</summary>
        public (string verdict, bool good) Verdict(Asteroid a)
        {
            if (a == null) return ("", false);
            if (a.Depleted) return ("DEPLETED", false);
            var targets = Settings.MiningTargets;
            if (!string.IsNullOrEmpty(a.Motherlode) && !a.Cracked)
            {
                return ($"CORE: {a.Motherlode}" + (targets.ContainsKey(a.Motherlode) ? "  ✓ target" : ""), targets.Count == 0 || targets.ContainsKey(a.Motherlode));
            }

            var best = a.Materials.Where(x => targets.TryGetValue(x.Key, out var min) && x.Value >= min).OrderByDescending(x => x.Value).FirstOrDefault();
            if (best.Key != null) return ($"MINE: {best.Key} {best.Value:0.#}%", true);
            var any = a.Materials.FirstOrDefault(x => targets.ContainsKey(x.Key));
            if (any.Key != null) return ($"LOW: {any.Key} {any.Value:0.#}%", false);
            return (targets.Count == 0 ? $"{a.Top}" : "SKIP: no target material", targets.Count == 0);
        }

        // ------------------------------------------------------------------ queries

        public ExploredBody CurrentExploredBody
        {
            get
            {
                lock (Sync)
                {
                    var name = Status.BodyName ?? CurrentBody;
                    if (name == null) return null;
                    return System.ByName(name) ?? (CurrentBodyId.HasValue && System.Bodies.TryGetValue(CurrentBodyId.Value, out var b) ? b : null);
                }
            }
        }

        // ------------------------------------------------------------------ persistence (depots, bookmarks)

        private void SaveSettings()
        {
            try
            {
                File.WriteAllText(Path.Combine(DataFolder, "live-settings.json"), JsonConvert.SerializeObject(Settings, Formatting.Indented));
            }
            catch
            {
                // best effort
            }
        }

        public void SetMiningTargets(Dictionary<string, double> targets)
        {
            lock (Sync) Settings.MiningTargets = new Dictionary<string, double>(targets, StringComparer.OrdinalIgnoreCase);
            SaveSettings();
            dirty = true;
            Flush();
        }

        private void SaveSamples()
        {
            samplesDirty = false;
            try
            {
                Dictionary<string, List<double[]>> copy;
                lock (Sync) copy = savedSamples.ToDictionary(k => k.Key, k => k.Value);
                File.WriteAllText(Path.Combine(DataFolder, "exobio-samples.json"), JsonConvert.SerializeObject(copy));
            }
            catch
            {
                // best effort
            }
        }

        private void LoadPersisted()
        {
            try
            {
                var p = Path.Combine(DataFolder, "live-settings.json");
                if (File.Exists(p)) Settings = JsonConvert.DeserializeObject<LiveSettings>(File.ReadAllText(p), new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace }) ?? new LiveSettings();
                Settings.MiningTargets = new Dictionary<string, double>(Settings.MiningTargets ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                Settings = new LiveSettings();
            }

            try
            {
                var p = Path.Combine(DataFolder, "exobio-samples.json");
                if (File.Exists(p)) savedSamples = JsonConvert.DeserializeObject<Dictionary<string, List<double[]>>>(File.ReadAllText(p)) ?? new Dictionary<string, List<double[]>>();
            }
            catch
            {
                savedSamples = new Dictionary<string, List<double[]>>();
            }

            try
            {
                var p = Path.Combine(DataFolder, "colonisation.json");
                if (File.Exists(p)) Depots = JsonConvert.DeserializeObject<List<ConstructionDepot>>(File.ReadAllText(p)).ToDictionary(d => d.MarketId);
            }
            catch
            {
                Depots = new Dictionary<long, ConstructionDepot>();
            }

            try
            {
                var p = Path.Combine(DataFolder, "bookmarks.json");
                if (File.Exists(p)) Bookmarks = JsonConvert.DeserializeObject<List<Bookmark>>(File.ReadAllText(p)) ?? new List<Bookmark>();
            }
            catch
            {
                Bookmarks = new List<Bookmark>();
            }
        }

        private void SaveDepots()
        {
            persistDirty = false;
            try
            {
                List<ConstructionDepot> list;
                lock (Sync) list = Depots.Values.ToList();
                File.WriteAllText(Path.Combine(DataFolder, "colonisation.json"), JsonConvert.SerializeObject(list, Formatting.Indented));
            }
            catch
            {
                // best effort
            }
        }

        public void RemoveDepot(long marketId)
        {
            lock (Sync) Depots.Remove(marketId);
            SaveDepots();
            dirty = true;
            Flush();
        }

        public void AddBookmark(string note)
        {
            lock (Sync)
            {
                if (!Status.HasPosition) return;
                Bookmarks.Add(new Bookmark { System = System.Name, Body = Status.BodyName ?? CurrentBody, Lat = Status.Latitude.Value, Lon = Status.Longitude.Value, Note = note, Time = DateTime.Now });
            }

            SaveBookmarks();
        }

        public void RemoveBookmark(Bookmark b)
        {
            lock (Sync) Bookmarks.Remove(b);
            SaveBookmarks();
        }

        private void SaveBookmarks()
        {
            try
            {
                List<Bookmark> list;
                lock (Sync) list = Bookmarks.ToList();
                File.WriteAllText(Path.Combine(DataFolder, "bookmarks.json"), JsonConvert.SerializeObject(list, Formatting.Indented));
            }
            catch
            {
                // best effort
            }

            dirty = true;
            Flush();
        }

        // ------------------------------------------------------------------ geometry

        /// <summary>Great-circle distance in metres between two lat/long points on a body of the given radius (metres).</summary>
        public static double Distance(double lat1, double lon1, double lat2, double lon2, double radius)
        {
            const double d2r = Math.PI / 180;
            var dLat = (lat2 - lat1) * d2r;
            var dLon = (lon2 - lon1) * d2r;
            var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * d2r) * Math.Cos(lat2 * d2r) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return radius * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0, 1 - a)));
        }

        /// <summary>Initial bearing in degrees (0 = north) from point 1 to point 2.</summary>
        public static double Bearing(double lat1, double lon1, double lat2, double lon2)
        {
            const double d2r = Math.PI / 180;
            var y = Math.Sin((lon2 - lon1) * d2r) * Math.Cos(lat2 * d2r);
            var x = Math.Cos(lat1 * d2r) * Math.Sin(lat2 * d2r) - Math.Sin(lat1 * d2r) * Math.Cos(lat2 * d2r) * Math.Cos((lon2 - lon1) * d2r);
            return (Math.Atan2(y, x) / d2r + 360) % 360;
        }

        public static string FormatDistance(double metres) => metres >= 10_000 ? (metres / 1000).ToString("N1", CultureInfo.CurrentCulture) + " km" : metres.ToString("N0", CultureInfo.CurrentCulture) + " m";
    }
}
