using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EDEngineer.Models;
using EDEngineer.Models.Loadout;
using EDEngineer.Models.Operations;
using EDEngineer.Models.Utils.Collections;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NodaTime.Text;

namespace EDEngineer.Utils
{
    public class JournalEntryConverter : JsonConverter
    {
        private readonly ItemNameConverter converter;
        private readonly Func<string, string, Entry> getEntry;
        private readonly ILanguage languages;
        private readonly ISimpleDictionary<string, Entry> entries;
        private static readonly HashSet<string> relevantJournalEvents = new HashSet<string>(Enum.GetNames(typeof(JournalEvent)));

        public JournalEntryConverter(ItemNameConverter converter, ISimpleDictionary<string, Entry> entries, ILanguage languages, IEnumerable<Blueprint> blueprints)
        {
            this.converter = converter;
            this.entries = entries;
            this.getEntry = (name, localizedName) =>
            {
                if(!entries.ContainsKey(name))
                {
                    if (string.IsNullOrEmpty(localizedName))
                    {
                        localizedName = name;
                    }

                    entries[name] = new Entry(new EntryData()
                    {
                        FormattedName = name,
                        Name = localizedName,
                        SettlementType = new string[0],
                        BuildingType = new string[0],
                        ContainerType = new string[0],
                        Kind = Kind.Unknown,
                        Rarity = Rarity.None,
                        Group = Group.Item
                    });
                }

                return entries[name];
            };
            this.languages = languages;
        }

        public override bool CanWrite => true;

        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(JournalEntry);
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            reader.DateParseHandling = DateParseHandling.None;
            JObject data;

            try
            {
                data = JObject.Load(reader);
            }
            catch (JsonReaderException)
            {
                // malformed json outputted by the game, nothing we can do here
                return new JournalEntry();
            }

            // OriginalJson used to be set to data.ToString() here for every journal line: a full indented
            // re-serialization of each event, kept in memory forever. Nothing read it for journal lines.
            var entry = new JournalEntry
            {
                Timestamp = InstantPattern.General.Parse((string)data["timestamp"]).Value
            };

            JournalEvent? journalEvent = null;

            try
            {
                var eventString = (string)data["event"];

                if (relevantJournalEvents.Contains(eventString))
                {
                    journalEvent = data["event"]?.ToObject<JournalEvent>(serializer);
                }
            }
            catch (Exception)
            {
                return entry;
            }

            if (!journalEvent.HasValue)
            {
                return entry;
            }

            try
            {
                entry.JournalOperation = ExtractOperation(data, journalEvent.Value);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.WriteLine(languages.Translate("Something went wrong in parsing your logs, open an issue on GitHub with this information : ") +
                                    Environment.NewLine +
                                    $"LogEntry = {data}{Environment.NewLine}" +
                                    $"Error:{e}");
            }

            if (entry.JournalOperation != null)
            {
                entry.JournalOperation.JournalEvent = journalEvent.Value;
            }

            return entry;
        }

        public JournalOperation ExtractOperation(JObject data, JournalEvent journalEvent)
        {
            switch (journalEvent)
            {
                case JournalEvent.ManualUserChange:
                    return ExctractManualOperation(data);
                case JournalEvent.MiningRefined:
                    return ExtractMiningRefined(data);
                case JournalEvent.EngineerCraft:
                    return ExtractEngineerOperation(data);
                case JournalEvent.MarketSell:
                    return ExtractMarketSell(data);
                case JournalEvent.MarketBuy:
                    return ExtractMarketBuy(data);
                case JournalEvent.MaterialDiscarded:
                    return ExtractMaterialDiscarded(data);
                case JournalEvent.MaterialCollected:
                    return ExtractMaterialCollected(data);
                case JournalEvent.MissionCompleted:
                    return ExtractMissionCompleted(data);
                case JournalEvent.CollectCargo:
                    return ExtractCollectCargo(data);
                case JournalEvent.EjectCargo:
                    return ExtractEjectCargo(data);
                case JournalEvent.Synthesis:
                    return ExtractSynthesis(data);
                case JournalEvent.EngineerContribution:
                    return ExtractEngineerContribution(data);
                case JournalEvent.ScientificResearch:
                    return ExtractMaterialDiscarded(data);
                case JournalEvent.Materials:
                    return ExtractMaterialsDump(data);
                case JournalEvent.Cargo:
                    return ExtractCargoDump(data);
                case JournalEvent.MaterialTrade:
                    return ExtractMaterialTrade(data);
                case JournalEvent.TechnologyBroker:
                    return ExtractTechnologyBroker(data);
                case JournalEvent.Location:
                case JournalEvent.FSDJump:
                case JournalEvent.CarrierJump:
                    return ExtractSystemUpdated(data);
                case JournalEvent.Loadout:
                    return ExtractLoadout(data);
                case JournalEvent.Died:
                    return ExtractDied(data);
                case JournalEvent.ShipLocker:
                case JournalEvent.ShipLockerMaterials:
                    return ExtractShipLockerMaterials(data);
                case JournalEvent.TradeMicroResources:
                    return ExtractMicroResourcesTrade(data);
                case JournalEvent.SellMicroResources:
                    return ExtractMicroResourcesSold(data);
                case JournalEvent.TransferMicroResources:
                    return ExtractTransferMicroResources(data);
                case JournalEvent.UpgradeSuit:
                case JournalEvent.UpgradeWeapon:
                    return ExtractUpgrade(data, journalEvent);
                case JournalEvent.ApproachSettlement:
                    return ExtractApproachSettlement(data);
                case JournalEvent.CollectItems:
                    return ExtractCollectItems(data);
                case JournalEvent.Docked:
                    return ExtractDocked(data);
                case JournalEvent.Undocked:
                case JournalEvent.SupercruiseEntry:
                    return new LeaveSettlementOperation();
                case JournalEvent.BackpackChange:
                    return ExtractBackpackChange(data);
                case JournalEvent.ApproachBody:
                    return ExtractApproachBody(data);
                case JournalEvent.Touchdown:
                    return ExtractTouchdown(data);
                case JournalEvent.Statistics:
                    return ExtractStatistics(data);
                default:
                    return null;
            }
        }

        /// <summary>
        /// Resolves a journal ingredient name to an EDEngineer entry name.
        /// Order: known internal name, then English localised name, then runtime discovery
        /// (creates a proper entry for materials Frontier added after this build, e.g. Titan/Thargoid war
        /// materials or new Odyssey items), so they are counted in the right tab and never crash a trade.
        /// </summary>
        private string Resolve(Kind searchKind, string key, string localised, Kind newKind, Subkind? subkind, Group? group)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            if (converter.TryGet(searchKind, key, out var name))
            {
                return name;
            }

            if (converter.TryGetByDisplayName(searchKind, localised, out name))
            {
                return name;
            }

            if (key.StartsWith("$") || key.Contains(" "))
            {
                // not an internal name we can safely learn from
                return null;
            }

            var data = converter.Register(newKind, key, localised, subkind, group);
            if (!entries.ContainsKey(data.Name))
            {
                entries[data.Name] = new Entry(data);
            }

            return data.Name;
        }

        private string ResolveShipMaterial(string key, string localised, string category)
        {
            switch ((category ?? string.Empty).ToLowerInvariant())
            {
                case "encoded":
                case "$microresource_category_encoded;":
                    return Resolve(Kind.Data | Kind.Material, key, localised, Kind.Data, null, null);
                case "raw":
                case "$microresource_category_elements;":
                    return Resolve(Kind.Data | Kind.Material, key, localised, Kind.Material, Subkind.Raw, null);
                case "manufactured":
                case "$microresource_category_manufactured;":
                    return Resolve(Kind.Data | Kind.Material, key, localised, Kind.Material, Subkind.Manufactured, null);
                default:
                    return Resolve(Kind.Data | Kind.Material, key, localised, Kind.Material, null, null);
            }
        }

        private string ResolveOdyssey(string key, string localised, string type = null)
        {
            Group? group = null;
            switch ((type ?? string.Empty).ToLowerInvariant())
            {
                case "item":
                case "items":
                    group = Group.Item;
                    break;
                case "data":
                    group = Group.Data;
                    break;
                case "consumable":
                case "consumables":
                    group = Group.Consumable;
                    break;
            }

            return Resolve(Kind.OdysseyIngredient, key, localised, Kind.OdysseyIngredient, null, group);
        }

        private JournalOperation ExtractStatistics(JObject data)
        {
            // Merc Coin (Operations update 4.4, June 2026). The fields were first written at the root of the
            // event and moved to Bank_Account two days later, so check both.
            var token = data["Bank_Account"]?["MercCoins_Current"] ?? data["MercCoins_Current"];
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            return new MercCoinsOperation { Balance = token.ToObject<int>() };
        }

        private JournalOperation ExtractBackpackChange(JObject data)
        {
            if (data.ContainsKey("Added"))
            {
                foreach (var item in data["Added"])
                {
                    if (((string)item["Type"]) == "Data")// No way to detect data download
                    {
                        var collect = new CollectItemOperation();
                        var ingredient = ResolveOdyssey((string)item["Name"], (string)item["Name_Localised"], "Data");
                        if (ingredient == null)
                        {
                            return null;
                        }

                        var quantity = (int)item["Count"];
                        collect.MaterialName = ingredient;
                        collect.Size = quantity;
                        return collect;
                    }
                }
            }

            return null;
        }

        private JournalOperation ExtractUpgrade(JObject data, JournalEvent journalEvent)
        {
            var name = (string)data["Name"];
            var equipment = converter.GetEquipment(journalEvent, name);

            if (equipment == null)
            {
                return null;
            }

            var upgrade = new UpgradeOperation()
            {
                EquipmentName = equipment.Name,
                Class = (int)data["Class"]
            };

            return upgrade;
        }

        private JournalOperation ExtractTransferMicroResources(JObject data)
        {
            var operation = new MaterialTradeOperation();
            var transferts = data["Transfers"];
            foreach (var item in transferts)
            {
                var materialName = ResolveOdyssey((string)item["Name"], (string)item["Name_Localised"], (string)item["Type"]);
                if (materialName != null)
                {
                    if (item["LockerOldCount"] != null && item["LockerNewCount"] != null)
                    {
                        var oldCount = (int)item["LockerOldCount"];
                        var newCount = (int)item["LockerNewCount"];
                        operation.AddIngredient(materialName, newCount - oldCount);
                    }
                    else if ((string)item["Direction"] == "ToShipLocker")// old logs
                    {
                        var count = (int)item["Count"];
                        operation.AddIngredient(materialName, count);
                    }
                    else if ((string)item["Direction"] == "ToBackpack")// old logs
                    {
                        var count = (int)item["Count"];
                        operation.RemoveIngredient(materialName, count);
                    }
                }
            }

            return operation;
        }

        private JournalOperation ExtractMicroResourcesSold(JObject data)
        {
            var trade = new MaterialTradeOperation();
            var sold = data["MicroResources"];
            foreach (var item in sold)
            {
                var ingredientRemoved = ResolveOdyssey((string)item["Name"], (string)item["Name_Localised"], (string)item["Category"]);
                if (ingredientRemoved == null)
                {
                    continue;
                }

                var removedQuantity = (int)item["Count"];
                trade.RemoveIngredient(ingredientRemoved, removedQuantity);
            }

            return trade;
        }

        private JournalOperation ExtractMicroResourcesTrade(JObject data)
        {
            var trade = new MaterialTradeOperation();
            var offered = data["Offered"];
            foreach (var item in offered)
            {
                var ingredientRemoved = ResolveOdyssey((string)item["Name"], (string)item["Name_Localised"], (string)item["Category"]);
                if (ingredientRemoved == null)
                {
                    continue;
                }

                var removedQuantity = (int)item["Count"];
                trade.RemoveIngredient(ingredientRemoved, removedQuantity);
            }

            var ingredientAdded = ResolveOdyssey((string)data["Received"], (string)data["Received_Localised"], (string)data["Category"]);
            if (ingredientAdded != null)
            {
                var addedQuantity = (int)data["Count"];
                trade.AddIngredient(ingredientAdded, addedQuantity);
            }

            return trade;
        }

        private JournalOperation ExtractShipLockerMaterials(JObject data)
        {

            Dictionary<string, MaterialOperation> operations = new Dictionary<string, MaterialOperation>();
            foreach (var kind in new string[] { "Items", "Data", "Components", "Consumables" })
            {
                if (data.ContainsKey(kind))
                {
                    foreach (var jToken in data[kind])
                    {
                        var materialName = ResolveOdyssey((string)jToken["Name"], (string)jToken["Name_Localised"], kind);
                        if (materialName == null)
                        {
                            continue;
                        }

                        var count = (int?)jToken["Count"] ?? (int?)jToken["Value"];
                        if (!operations.ContainsKey(materialName))
                        {
                            operations.Add(materialName, new MaterialOperation
                            {
                                MaterialName = materialName,
                                Size = 0
                            });
                        }
                        operations[materialName].Size += count ?? 1;
                    }
                }
            }

            if (operations.Values.Any())
            {
                var dump = new DumpOperation
                {
                    ResetFilter = new HashSet<Kind>
                    {
                        Kind.OdysseyIngredient
                    },
                    DumpOperations = new List<MaterialOperation>()
                };

                dump.DumpOperations.AddRange(operations.Values);
                return dump;
            }
             
            return null;
        }

        private JournalOperation ExtractDied(JObject _)
        {
            return new DumpOperation
            {
                ResetFilter = new HashSet<Kind> { Kind.Commodity },
                DumpOperations = new List<MaterialOperation>()
            };
        }

        private JournalOperation ExtractLoadout(JObject data)
        {
            var l = ParseLoadout(data);
            return l == null ? null : new ShipLoadoutOperation(l);
        }

        /// <summary>A Loadout journal event as a ShipLoadout (null for fighters).</summary>
        public static ShipLoadout ParseLoadout(JObject data)
        {
            var ship = (string)data["Ship"];
            if (ship == null || ship.ToLowerInvariant().Contains("fighter"))
            {
                return null;
            }

            var shipName = (string)data["ShipName"];
            var shipIdent = (string)data["ShipIdent"];
            var shipValue = (int?)data["HullValue"];
            var modulesValue = (int?)data["ModulesValue"];
            var rebuy = (int?)data["Rebuy"];

            var modules = new List<ShipModule>();
            foreach (var module in data["Modules"])
            {
                var type = (string)module["Item"];
                var slot = (string)module["Slot"];

                string experimentalEffect = null;
                int? grade = null;
                string blueprintName = null;
                string engineer = null;

                var engineering = module["Engineering"];
                var modifiers = new List<ModuleModifier>();
                if (engineering != null && engineering.Count() > 0)
                {
                    engineer = (string)engineering["Engineer"];
                    experimentalEffect = (string)engineering["ExperimentalEffect_Localised"];
                    grade = (int)engineering["Level"];
                    blueprintName = (string)engineering["BlueprintName"];
                    var modifierSource = engineering["Modifiers"];
                    modifiers.AddRange(ExtractModifiers(modifierSource));
                }

                modules.Add(new ShipModule(type, slot, blueprintName, grade, engineer, experimentalEffect, modifiers));
            }


            return new ShipLoadout(ship, shipName, shipIdent, shipValue, modulesValue, rebuy, modules.OrderBy(m => m.Category).ToList());
        }

        private static IEnumerable<ModuleModifier> ExtractModifiers(JToken modifierSource)
        {
            if (modifierSource == null)
            {
                return Enumerable.Empty<ModuleModifier>();
            }

            return from modifier
                       in modifierSource
                   where modifier["Value"]?.Type == JTokenType.Float
                   let label = (string)modifier["Label"]
                   let value = (float)modifier["Value"]
                   let originalValue = (float?)modifier["OriginalValue"]
                   let lessIsGood = (int)modifier["LessIsGood"]
                   select new ModuleModifier(label, value, originalValue, lessIsGood == 1);
        }

        private JournalOperation ExtractSystemUpdated(JObject data)
        {
            double[] starPos = null;
            if (data["StarPos"] is JArray pos && pos.Count == 3)
            {
                starPos = new[] { (double)pos[0], (double)pos[1], (double)pos[2] };
            }

            return new SystemUpdatedOperation((string)data["StarSystem"], starPos);
        }

        private JournalOperation ExtractApproachSettlement(JObject data)
        {
            return new ApproachSettlementOperation((string)data["Name"]);
        }

        private JournalOperation ExtractApproachBody(JObject data)
        {
            return new ApproachSettlementOperation((string)data["Body"]);
        }

        private JournalOperation ExtractTouchdown(JObject data)
        {
            if (data.ContainsKey("NearestDestination_Localised"))
            {
                return new ApproachSettlementOperation((string)data["NearestDestination_Localised"]);
            }

            return new ApproachSettlementOperation((string)data["NearestDestination"]);
        }

        private JournalOperation ExtractDocked(JObject data)
        {
            return new ApproachSettlementOperation((string)data["StationName"]);
        }

        private JournalOperation ExtractCollectItems(JObject data)
        {
            var ingredient = ResolveOdyssey((string)data["Name"], (string)data["Name_Localised"], (string)data["Type"]);
            if (ingredient != null)
            {
                return new CollectItemOperation
                {
                    MaterialName = ingredient,
                    Size = (int)data["Count"],
                };
            }
            else
            {
                return null;
            }
        }

        private JournalOperation ExtractTechnologyBroker(JObject data)
        {
            var operation = new EngineerOperation(BlueprintCategory.Technology, null, null, null, null, null, null)
            {
                IngredientsConsumed = (data["Ingredients"]?.Select(c =>
                    {
                        dynamic cc = c;
                        return Tuple.Create(converter.TryGet(Kind.Data | Kind.Material | Kind.Commodity, (string)cc.Name, out var ingredient), ingredient, (int)cc.Count, (string)cc.Name_Localised);
                    }) ?? Enumerable.Empty<Tuple<bool, string, int, string>>())
                    .Union(data["Materials"]?.Select(c =>
                    {
                        dynamic cc = c;
                        var filter = cc.Category == "Encoded" ? Kind.Data : Kind.Material;
                        return Tuple.Create(converter.TryGet(filter, (string)cc.Name, out var ingredient), ingredient, (int)cc.Count, (string)cc.Name_Localised);
                    }) ?? Enumerable.Empty<Tuple<bool, string, int, string>>())
                    .Union(data["Commodities"]?.Select(c =>
                    {
                        dynamic cc = c;
                        return Tuple.Create(converter.TryGet(Kind.Commodity, (string)cc.Name, out var ingredient), ingredient, (int)cc.Count, (string)cc.Name_Localised);
                    }) ?? Enumerable.Empty<Tuple<bool, string, int, string>>())
                    .Where(c => c.Item1)
                    .Select(c => new BlueprintIngredient(getEntry(c.Item2, c.Item4), c.Item3)).ToList()
            };

            return operation.IngredientsConsumed.Any() ? operation : null;
        }

        private JournalOperation ExtractMaterialTrade(JObject data)
        {
            var received = data["Received"];
            var paid = data["Paid"];
            var ingredientAdded = ResolveShipMaterial((string)received["Material"], (string)received["Material_Localised"], (string)received["Category"]);
            var ingredientRemoved = ResolveShipMaterial((string)paid["Material"], (string)paid["Material_Localised"], (string)paid["Category"]);

            var trade = new MaterialTradeOperation();
            if (ingredientAdded != null)
            {
                trade.AddIngredient(ingredientAdded, (int)received["Quantity"]);
            }

            if (ingredientRemoved != null)
            {
                trade.RemoveIngredient(ingredientRemoved, (int)paid["Quantity"]);
            }

            return trade;
        }

        private JournalOperation ExtractMaterialsDump(JObject data)
        {
            var dump = new DumpOperation
            {
                ResetFilter = new HashSet<Kind>
                {
                    Kind.Data,
                    Kind.Material
                },
                DumpOperations = new List<MaterialOperation>()
            };

            foreach (var category in new[] { "Raw", "Manufactured", "Encoded" })
            {
                var items = data[category];
                if (items == null)
                {
                    continue;
                }

                foreach (var jToken in items)
                {
                    var materialName = ResolveShipMaterial((string)jToken["Name"], (string)jToken["Name_Localised"], category);
                    if (materialName == null)
                    {
                        continue;
                    }

                    var count = (int?)jToken["Count"] ?? (int?)jToken["Value"];

                    dump.DumpOperations.Add(new MaterialOperation
                    {
                        MaterialName = materialName,
                        Size = count ?? 1
                    });
                }
            }

            return dump;
        }

        private JournalOperation ExtractCargoDump(JObject data)
        {
            // ED version 3.3 (December 11th 2018) made some breaking changes:
            //  - Cargo event was added after buying/selling/scooping/ejecting commodities/limpets
            //  - But unfortunately this Cargo event is different to normal Cargo event and does not contain the Inventory key (so it needs to be ignored)
            //  - Note that when cmdr is loaded/game is started, Cargo event DOES contain the Inventory field
            if (data["Inventory"] == null)
            {
                return null;
            }

            var dump = new DumpOperation
            {
                ResetFilter = new HashSet<Kind>
                {
                    Kind.Commodity
                },
                DumpOperations = new List<MaterialOperation>()
            };

            var inventoryData = data["Inventory"];

            if (inventoryData != null)
                foreach (var jToken in inventoryData)
                {
                    dynamic cc = jToken;
                    if (!converter.TryGet(Kind.Commodity, (string)cc.Name, out var commodityName))
                    {
                        continue;
                    }

                    int? count = cc.Value ?? cc.Count;

                    var operation = new MaterialOperation
                    {
                        MaterialName = commodityName,
                        Size = count ?? 1
                    };

                    dump.DumpOperations.Add(operation);
                }

            return dump;
        }

        private JournalOperation ExtractEngineerContribution(JObject data)
        {
            if (!converter.TryGet(Kind.Commodity, (string)data["Commodity"], out var name) &&
                !converter.TryGet(Kind.Material, (string)data["Material"], out name) &&
                !converter.TryGet(Kind.Data, (string)data["Encoded"], out name) &&
                !converter.TryGet(Kind.Material, (string)data["Raw"], out name) &&
                !converter.TryGet(Kind.Material, (string)data["Manufactured"], out name) &&
                !converter.TryGet(Kind.Data, (string)data["Data"], out name) &&
                !converter.TryGet(Kind.Data | Kind.Material | Kind.Commodity, (string)data["Name"], out name))
            {
                return null;
            }

            var type = ((string)data["Type"]).ToLowerInvariant();
            switch (type)
            {
                case "encoded":
                case "data":
                    return new DataOperation
                    {
                        DataName = name,
                        Size = -1 * data["Quantity"]?.ToObject<int>() ?? 1
                    };
                case "commodity":
                    return new CargoOperation
                    {
                        CommodityName = name,
                        Size = -1 * data["Quantity"]?.ToObject<int>() ?? 1
                    };
                default: // materials
                    return new MaterialOperation
                    {
                        MaterialName = name,
                        Size = -1 * data["Quantity"]?.ToObject<int>() ?? 1
                    };
            }
        }

        private JournalOperation ExtractMarketSell(JObject data)
        {
            if (!converter.TryGet(Kind.Commodity, (string)data["Type"], out var marketSellName))
            {
                return null;
            }

            return new CargoOperation
            {
                CommodityName = marketSellName,
                Size = -1 * data["Count"]?.ToObject<int>() ?? -1
            };
        }

        private JournalOperation ExtractMiningRefined(JObject data)
        {
            var type = (string)data["Type"];

            type = type.Replace("$", "").Replace("_name;", ""); // "Type":"$samarium_name;" 

            if (!converter.TryGet(Kind.Material | Kind.Commodity, type, out var miningRefinedName))
            {
                return null;
            }

            return new CargoOperation
            {
                CommodityName = miningRefinedName,
                Size = 1
            };
        }

        private JournalOperation ExtractMarketBuy(JObject data)
        {
            if (!converter.TryGet(Kind.Commodity, (string)data["Type"], out var marketBuyName))
            {
                return null;
            }

            return new CargoOperation
            {
                CommodityName = marketBuyName,
                Size = data["Count"]?.ToObject<int>() ?? 1
            };
        }

        private JournalOperation ExtractEjectCargo(JObject data)
        {
            if (!converter.TryGet(Kind.Commodity, (string)data["Type"], out var ejectCargoName))
            {
                return null;
            }

            return new CargoOperation
            {
                CommodityName = ejectCargoName,
                Size = -1 * data["Count"]?.ToObject<int>() ?? -1
            };
        }

        private JournalOperation ExtractCollectCargo(JObject data)
        {
            if (!converter.TryGet(Kind.Commodity, (string)data["Type"], out var collectCargoName))
            {
                return null;
            }

            return new CargoOperation
            {
                CommodityName = collectCargoName,
                Size = 1
            };
        }

        private JournalOperation ExtractMissionCompleted(JObject data)
        {
            var missionCompleted = new MissionCompletedOperation
            {
                CommodityRewards = (data["MaterialsReward"]
                    ?.Select(c =>
                    {
                        var rewardName = converter.TryGet(Kind.Data | Kind.Material | Kind.OdysseyIngredient, (string)c["Name"], out var known)
                            ? known
                            : ResolveShipMaterial((string)c["Name"], (string)c["Name_Localised"], (string)c["Category"]);
                        return Tuple.Create(c, rewardName != null, rewardName);
                    }) ?? Enumerable.Empty<Tuple<JToken, bool, string>>())
                    .Union(data["CommodityReward"]?.Select(c => Tuple.Create(c,
                                    converter.TryGet(Kind.Commodity, (string)c["Name"], out var rewardName),
                                    rewardName)) ?? Enumerable.Empty<Tuple<JToken, bool, string>>())
                    .Where(c => c.Item2)
                    .Select(c =>
                    {
                        var r = new CargoOperation
                        {
                            CommodityName = c.Item3,
                            Size = c.Item1["Count"]?.ToObject<int>() ?? 1,
                            JournalEvent = JournalEvent.MissionCompleted,
                            IsReward = true
                        };
                        return r;
                    }).ToList()
            };

            return missionCompleted.CommodityRewards.Any() ? missionCompleted : null;
        }

        private JournalOperation ExtractMaterialDiscarded(JObject data)
        {
            var materialDiscardedName = ResolveShipMaterial((string)data["Name"], (string)data["Name_Localised"], (string)data["Category"]);
            if (materialDiscardedName == null)
            {
                return null;
            }

            if (((string)data["Category"] ?? string.Empty).ToLowerInvariant() == "encoded")
            {
                return new DataOperation
                {
                    DataName = materialDiscardedName,
                    Size = -1 * data["Count"]?.ToObject<int>() ?? -1
                };
            }
            else // Manufactured & Raw
            {
                return new MaterialOperation
                {
                    MaterialName = materialDiscardedName,
                    Size = -1 * data["Count"]?.ToObject<int>() ?? -1
                };
            }
        }

        private JournalOperation ExtractSynthesis(JObject data)
        {
            var synthesisOperation = new EngineerOperation(BlueprintCategory.Synthesis, null, null, null, null, null, null)
            {
                IngredientsConsumed = new List<BlueprintIngredient>()
            };

            foreach (var jToken in data["Materials"])
            {
                dynamic cc = jToken;
                var synthesisIngredientName = converter.GetOrCreate(Kind.Material, (string)cc.Name);
                int? count = cc.Value ?? cc.Count;

                synthesisOperation.IngredientsConsumed.Add(new BlueprintIngredient(getEntry(synthesisIngredientName, (string)cc.Name_Localised),
                    count ?? 1));
            }

            return synthesisOperation.IngredientsConsumed.Any() ? synthesisOperation : null;
        }

        private JournalOperation ExtractMaterialCollected(JObject data)
        {
            var materialCollectedName = ResolveShipMaterial((string)data["Name"], (string)data["Name_Localised"], (string)data["Category"]);
            if (materialCollectedName == null)
            {
                return null;
            }

            if (((string)data["Category"] ?? string.Empty).ToLowerInvariant() == "encoded")
            {
                return new DataOperation
                {
                    DataName = materialCollectedName,
                    Size = data["Count"]?.ToObject<int>() ?? 1
                };
            }
            else // Manufactured & Raw
            {
                return new MaterialOperation
                {
                    MaterialName = materialCollectedName,
                    Size = data["Count"]?.ToObject<int>() ?? 1
                };
            }
        }

        private JournalOperation ExtractEngineerOperation(JObject data)
        {
            var operation = new EngineerOperation(BlueprintCategory.Module, (string)data["BlueprintName"],
                (string)data["Module"], (string)data["Slot"], (string)data["Engineer"], (int?)data["Level"], (string)data["ApplyExperimentalEffect"])
            {
                IngredientsConsumed = data["Ingredients"].Select(c =>
                {
                    dynamic cc = c;
                    return Tuple.Create(converter.TryGet(Kind.Data | Kind.Material | Kind.Commodity, (string)cc.Name, out var rewardName), rewardName, (int)(cc.Value ?? cc.Count), (string)cc.Name_Localised);
                }).Where(c => c.Item1).Select(c => new BlueprintIngredient(getEntry(c.Item2, c.Item4), c.Item3)).ToList(),
                Modifiers = ExtractModifiers(data["Modifiers"]).ToList()
            };

            return operation.IngredientsConsumed.Any() ? operation : null;
        }

        private static JournalOperation ExctractManualOperation(JObject data)
        {
            return new ManualChangeOperation
            {
                Name = (string)data["Name"],
                Count = (int)data["Count"]
            };
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            var entry = (JournalEntry)value;
            var operation = (ManualChangeOperation)entry.JournalOperation;
            writer.WriteStartObject();
            writer.WritePropertyName("timestamp");
            writer.WriteValue(entry.Timestamp.ToString(InstantPattern.General.PatternText, CultureInfo.InvariantCulture));
            writer.WritePropertyName("event");
            writer.WriteValue(operation.JournalEvent.ToString());
            writer.WritePropertyName("Name");
            writer.WriteValue(operation.Name);
            writer.WritePropertyName("Count");
            writer.WriteValue(operation.Count);
            writer.WriteEndObject();
        }
    }
}