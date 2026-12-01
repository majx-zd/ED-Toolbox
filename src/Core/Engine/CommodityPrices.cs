using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// What commodities cost, for colonisation hauling estimates. The galactic average ("MeanPrice") is learnt from every
    /// market you open in game (Market.json) and kept in %APPDATA%\ED Toolbox\prices.json, along with the cheapest buy
    /// price seen and where. Until a commodity has been seen, a rough built-in average is used.
    /// </summary>
    public static class CommodityPrices
    {
        public class Price
        {
            public long Mean;
            public long BestBuy;
            public string BestStation;
            public string BestSystem;
            public DateTime Seen;
        }

        private static readonly object sync = new object();
        private static Dictionary<string, Price> prices;

        private static string File => Path.Combine(BuildStore.Folder, "prices.json");

        /// <summary>Lower-case letters only, from a journal name ("$cmmcomposite_name;") or a display name.</summary>
        public static string Key(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var n = name.Trim();
            if (n.StartsWith("$")) n = n.Substring(1);
            if (n.EndsWith("_name;", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 6);
            return new string(n.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        }

        // Rough galactic averages (credits per tonne) for construction goods, used only until the game tells us better.
        private static readonly Dictionary<string, long> Builtin = new Dictionary<string, long>
        {
            ["advancedcatalysers"] = 2950, ["agriculturalmedicines"] = 1040, ["aluminium"] = 380, ["animalmeat"] = 1290, ["autofabricators"] = 3700, ["basicmedicines"] = 280,
            ["battleweapons"] = 7300, ["beer"] = 190, ["bioreducinglichen"] = 1000, ["biowaste"] = 60, ["buildingfabricators"] = 3400, ["ceramiccomposites"] = 420,
            ["cmmcomposite"] = 3200, ["coffee"] = 1280, ["combatstabilisers"] = 3500, ["computercomponents"] = 640, ["copper"] = 690, ["cropharvesters"] = 2020,
            ["emergencypowercells"] = 1050, ["evacuationshelter"] = 350, ["fish"] = 410, ["foodcartridges"] = 260, ["fruitandvegetables"] = 420, ["geologicalequipment"] = 1660,
            ["grain"] = 220, ["hazardousenvironmentsuits"] = 340, ["heliostaticfurnaces"] = 240, ["insulatingmembrane"] = 7800, ["liquidoxygen"] = 720, ["liquor"] = 590,
            ["medicaldiagnosticequipment"] = 2850, ["microcontrollers"] = 3270, ["militarygradefabrics"] = 710, ["mineralextractors"] = 440, ["mutomimager"] = 6140,
            ["nonlethalweapons"] = 1900, ["pesticides"] = 240, ["polymers"] = 180, ["powergenerators"] = 570, ["reactivearmour"] = 2110, ["resonatingseparators"] = 6000,
            ["robotics"] = 1860, ["semiconductors"] = 960, ["steel"] = 430, ["structuralregulators"] = 2200, ["superconductors"] = 6600, ["surfacestabilisers"] = 470,
            ["survivalequipment"] = 490, ["tea"] = 1470, ["terrainenrichmentsystems"] = 4900, ["thermalcoolingunits"] = 260, ["titanium"] = 1100, ["water"] = 300,
            ["waterpurifiers"] = 280, ["wine"] = 260
        };

        private static Dictionary<string, Price> Load()
        {
            if (prices != null) return prices;
            try
            {
                prices = System.IO.File.Exists(File) ? JsonConvert.DeserializeObject<Dictionary<string, Price>>(System.IO.File.ReadAllText(File)) : null;
            }
            catch
            {
                prices = null;
            }

            return prices ??= new Dictionary<string, Price>();
        }

        /// <summary>Learn from a market (Market.json "Items"): its galactic averages and its buy prices.</summary>
        public static void Learn(JArray items, string station, string system)
        {
            if (items == null) return;
            lock (sync)
            {
                var all = Load();
                var changed = false;
                foreach (var c in items.OfType<JObject>())
                {
                    var key = Key((string)c["Name"] ?? (string)c["name"]);
                    if (key.Length == 0) continue;
                    var mean = (long?)(double?)c["MeanPrice"] ?? 0;
                    var buy = (long?)(double?)c["BuyPrice"] ?? 0;
                    var stock = (long?)(double?)c["Stock"] ?? 0;
                    if (mean <= 0 && (buy <= 0 || stock <= 0)) continue;
                    if (!all.TryGetValue(key, out var p)) all[key] = p = new Price();
                    if (mean > 0) p.Mean = mean;
                    if (buy > 0 && stock > 0 && (p.BestBuy <= 0 || buy <= p.BestBuy || (p.BestStation == station && p.BestSystem == system)))
                    {
                        p.BestBuy = buy;
                        p.BestStation = station;
                        p.BestSystem = system;
                    }

                    p.Seen = DateTime.UtcNow;
                    changed = true;
                }

                if (!changed) return;
                try
                {
                    Directory.CreateDirectory(BuildStore.Folder);
                    System.IO.File.WriteAllText(File, JsonConvert.SerializeObject(all, Formatting.Indented));
                }
                catch
                {
                    // not saved this time
                }
            }
        }

        /// <summary>Price per tonne to plan with, and whether it came from the game (false = built-in estimate).</summary>
        public static (long price, bool fromGame) Get(string nameOrKey)
        {
            var key = Key(nameOrKey);
            lock (sync)
            {
                if (Load().TryGetValue(key, out var p) && p.Mean > 0) return (p.Mean, true);
            }

            return Builtin.TryGetValue(key, out var v) ? (v, false) : (0, false);
        }

        /// <summary>Cheapest buy price seen in game, and where.</summary>
        public static Price Best(string nameOrKey)
        {
            lock (sync) return Load().TryGetValue(Key(nameOrKey), out var p) && p.BestBuy > 0 ? p : null;
        }

        /// <summary>Estimated cost of a cargo list (key → tonnes) at galactic average prices.</summary>
        public static (long total, int estimated) Cost(IEnumerable<KeyValuePair<string, int>> cargo)
        {
            long total = 0;
            var estimated = 0;
            foreach (var kv in cargo)
            {
                var (price, game) = Get(kv.Key);
                total += price * kv.Value;
                if (!game) estimated++;
            }

            return (total, estimated);
        }
    }
}
