using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class DockedMarket
    {
        public long MarketId { get; set; }
        public string Station { get; set; }
        public string StationType { get; set; }
        public string System { get; set; }
        public DateTime Time { get; set; }
        public List<MarketItem> Items { get; set; } = new List<MarketItem>();
    }

    /// <summary>Markets: the one you're docked at (Market.json), any station's (Spansh), and where to buy or sell a commodity.</summary>
    public class MarketData
    {
        private static MarketData instance;
        public static MarketData Instance => instance ?? (instance = new MarketData());

        public readonly object Sync = new object();
        public DockedMarket Current { get; private set; }
        public event Action Changed;
        private Func<string> folder;
        private DateTime fileTime;
        private Timer poll;
        private static readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static readonly string[] Common =
        {
            "Tritium", "Steel", "Aluminium", "Titanium", "Copper", "Polymers", "Semiconductors", "Superconductors", "CMM Composite", "Insulating Membrane",
            "Ceramic Composites", "Liquid oxygen", "Water", "Food Cartridges", "Fruit and Vegetables", "Grain", "Power Generators", "Water Purifiers",
            "Building Fabricators", "Structural Regulators", "Emergency Power Cells", "Computer Components", "Surface Stabilisers", "Medical Diagnostic Equipment",
            "Non-Lethal Weapons", "Pesticides", "Evacuation Shelter", "Crop Harvesters", "Thermal Cooling Units", "Micro Controllers", "Land Enrichment Systems",
            "Gold", "Silver", "Platinum", "Palladium", "Osmium", "Painite", "Void Opal", "Low Temperature Diamonds", "Alexandrite", "Benitoite", "Monazite",
            "Musgravite", "Rhodplumsite", "Serendibite", "Grandidierite", "Bromellite", "Bertrandite", "Indite", "Gallite", "Coltan", "Samarium", "Praseodymium",
            "Lepidolite", "Uraninite", "Methane Clathrate", "Lithium Hydroxide", "Beryllium", "Bismuth", "Cobalt", "Gallium", "Germanium", "Indium", "Lanthanum",
            "Lithium", "Tantalum", "Thallium", "Thorium", "Uranium", "Hafnium 178", "Haematite", "Hydrogen Fuel", "Hydrogen Peroxide", "Mineral Oil", "Explosives",
            "Agronomic Treatment", "Bioreducing Lichen", "Advanced Catalysers", "Auto-Fabricators", "Robotics", "Resonating Separators", "Microbial Furnaces",
            "Mineral Extractors", "Heliostatic Furnaces", "Atmospheric Processors", "Marine Equipment", "Geological Equipment", "Animal Monitors", "Aquaponic Systems",
            "Basic Medicines", "Advanced Medicines", "Performance Enhancers", "Progenitor Cells", "Combat Stabilisers", "Military Grade Fabrics", "Battle Weapons",
            "Personal Weapons", "Reactive Armour", "Landmines", "Consumer Technology", "Domestic Appliances", "Clothing", "Beer", "Wine", "Liquor", "Tobacco",
            "Narcotics", "Coffee", "Tea", "Fish", "Animal Meat", "Synthetic Meat", "Algae", "Leather", "Natural Fabrics", "Synthetic Fabrics", "Biowaste",
            "Scrap", "Toxic Waste", "Chemical Waste", "Slaves", "Imperial Slaves", "Occupied Escape Pod", "Damaged Escape Pod", "Thargoid Sensor", "Meta-Alloys",
            "Hardware Diagnostic Sensor", "Power Converter", "Power Transfer Bus", "Radiation Baffle", "Reinforced Mounting Plate", "Skimmer Components",
            "Ion Distributor", "Magnetic Emitter Coil", "Modular Terminals", "Neofabric Insulation", "Nanobreakers", "Telemetry Suite", "Articulation Motors",
            "Energy Grid Assembly", "Exhaust Manifold", "HN Shock Mount", "Heatsink Interlink", "Cryolite", "Goslarite", "Jadeite", "Moissanite", "Pyrophyllite",
            "Taaffeite", "Methanol Monohydrate Crystals", "Rutile", "Bauxite", "Pesticides"
        };

        public static List<string> CommodityNames()
        {
            var all = new HashSet<string>(Common, StringComparer.OrdinalIgnoreCase);
            lock (seen) all.UnionWith(seen);
            lock (LiveJournal.CommodityNames) all.UnionWith(LiveJournal.CommodityNames.Values);
            return all.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void Saw(IEnumerable<string> names)
        {
            lock (seen) foreach (var n in names) if (!string.IsNullOrWhiteSpace(n)) seen.Add(n);
        }

        public void Start(Func<string> journalFolder)
        {
            folder = journalFolder;
            Read();
            poll = new Timer(_ =>
            {
                if (Read()) Changed?.Invoke();
            }, null, 3000, 3000);
        }

        public void Reread()
        {
            fileTime = default;
            if (Read()) Changed?.Invoke();
        }

        /// <summary>Market.json is rewritten by the game when you open a station's commodity market.</summary>
        private bool Read()
        {
            try
            {
                var f = Path.Combine(folder?.Invoke() ?? NavRoute.DefaultJournalFolder, "Market.json");
                if (!File.Exists(f)) return false;
                var write = File.GetLastWriteTimeUtc(f);
                if (write == fileTime) return false;
                string text;
                using (var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text)) return false;
                var j = JObject.Parse(text);
                var m = new DockedMarket
                {
                    MarketId = (long?)j["MarketID"] ?? 0,
                    Station = (string)j["StationName"],
                    StationType = (string)j["StationType"],
                    System = (string)j["StarSystem"],
                    Time = (DateTime?)j["timestamp"] ?? write,
                    Items = MarketItem.ParseList(j["Items"] as JArray)
                };
                Saw(m.Items.Select(i => i.Name));
                CommodityPrices.Learn(j["Items"] as JArray, m.Station, m.System);
                lock (Sync)
                {
                    fileTime = write;
                    Current = m;
                }

                return true;
            }
            catch
            {
                return false;   // being written
            }
        }

        /// <summary>
        /// Where to buy (cheapest with stock) or sell (best price with demand) a commodity near a system.
        /// Spansh's station search first; if that fails, the markets of the nearest populated systems.
        /// </summary>
        public static async Task<(List<MarketHit> Hits, string Source)> FindAsync(string system, double[] coords, string commodity, bool buying, double radius, bool largePad, IProgress<string> progress, CancellationToken token)
        {
            try
            {
                progress?.Report("Searching Spansh…");
                var hits = await Spansh.SearchMarketAsync(system, coords, commodity, buying, radius, largePad, 60, token).ConfigureAwait(false);
                if (hits.Count > 0) return (Order(hits, buying), "Spansh station search");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // fall back to system dumps
            }

            progress?.Report("Reading the markets of nearby systems…");
            var (systems, _) = await Spansh.SearchSystemsAsync(system, coords, Math.Min(radius, 60), 120, token).ConfigureAwait(false);
            var withPorts = systems.Where(s => s.Stations.Count > 0).OrderBy(s => s.Distance).Take(30).ToList();
            var result = new List<MarketHit>();
            var done = 0;
            using (var gate = new SemaphoreSlim(4))
            {
                var tasks = withPorts.Select(async s =>
                {
                    await gate.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        var d = await Spansh.DumpAsync(s.Id64, token).ConfigureAwait(false);
                        foreach (var st in d.Stations)
                        {
                            if (largePad && st.LargePads == 0) continue;
                            var item = st.Market.FirstOrDefault(i => string.Equals(i.Name, commodity, StringComparison.OrdinalIgnoreCase));
                            if (item == null || (buying ? item.Supply <= 0 || item.BuyPrice <= 0 : item.Demand <= 0 || item.SellPrice <= 0)) continue;
                            lock (result)
                                result.Add(new MarketHit { Station = st.Name, System = s.Name, SystemId64 = s.Id64, Type = st.Type, Distance = s.Distance, DistanceLs = st.DistanceLs, LargePad = st.LargePads > 0, Updated = st.MarketUpdated, Item = item });
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        // one system failing is fine
                    }
                    finally
                    {
                        gate.Release();
                        progress?.Report($"Read {Interlocked.Increment(ref done)} of {withPorts.Count} systems…");
                    }
                });
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }

            return (Order(result, buying), $"markets of the {withPorts.Count} nearest systems with stations (Spansh)");
        }

        private static List<MarketHit> Order(List<MarketHit> hits, bool buying) =>
            (buying ? hits.OrderBy(h => h.Item.BuyPrice) : hits.OrderByDescending(h => h.Item.SellPrice)).ThenBy(h => h.Distance).ToList();
    }
}
