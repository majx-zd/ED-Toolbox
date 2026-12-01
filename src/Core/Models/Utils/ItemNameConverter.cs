using System;
using System.Collections.Generic;
using System.Linq;
using EDEngineer.Models;

namespace EDEngineer.Utils
{
    public class ItemNameConverter
    {
        private readonly List<EntryData> entryDatas;
        private readonly IReadOnlyDictionary<string, Equipment> equipments;

        public ItemNameConverter(List<EntryData> entryDatas, IReadOnlyDictionary<string, Equipment> equipments)
        {
            this.entryDatas = entryDatas;
            this.equipments = equipments;
        }

        public EntryData this[string key] => entryDatas.First(e => e.Name == key);

        /// <summary>
        /// Finds an ingredient by its display name (journal "Name_Localised"), case-insensitive.
        /// Used as a first resort when the game gives an English localised name, which makes matching
        /// robust to Frontier internal names we don't know about yet.
        /// </summary>
        public bool TryGetByDisplayName(Kind kind, string displayName, out string name)
        {
            name = null;
            if (string.IsNullOrWhiteSpace(displayName))
            {
                return false;
            }

            var entry = entryDatas.FirstOrDefault(e => (e.Kind & kind) == e.Kind &&
                                                       string.Equals(e.Name, displayName, StringComparison.OrdinalIgnoreCase));
            name = entry?.Name;
            return entry != null;
        }

        /// <summary>
        /// Registers an ingredient discovered in the journal that isn't in entryData.json yet
        /// (new material/item added by Frontier). It is added to the shared entry list so every
        /// commander and later lookups resolve it, with its proper kind (tab) instead of "Unknown".
        /// </summary>
        public EntryData Register(Kind kind, string formattedName, string displayName, Subkind? subkind, Group? group, Rarity rarity = Rarity.None)
        {
            var key = formattedName.ToLowerInvariant();
            var existing = entryDatas.FirstOrDefault(e => e.FormattedName == key && e.Kind == kind);
            if (existing != null)
            {
                return existing;
            }

            var name = string.IsNullOrWhiteSpace(displayName) ? Prettify(key) : displayName.Trim();

            // never create two entries with the same display name (entries are keyed by name)
            if (entryDatas.Any(e => e.Name == name))
            {
                name = $"{name} ({kind})";
            }

            var data = new EntryData
            {
                Name = name,
                FormattedName = key,
                Kind = kind,
                Subkind = subkind,
                Group = group,
                Rarity = rarity,
                SettlementType = new string[0],
                BuildingType = new string[0],
                ContainerType = new string[0],
                OriginDetails = new List<string>(),
                Discovered = true,
                Unused = true
            };

            entryDatas.Add(data);
            localCache.Clear(); // a previous miss for this key may be cached
            return data;
        }

        private static string Prettify(string key)
        {
            var text = key.StartsWith("tg_") ? key.Substring(3) : key;
            text = text.Replace('_', ' ');
            return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text);
        }

        private readonly Dictionary<Tuple<Kind, string>, string> localCache = new Dictionary<Tuple<Kind, string>, string>();

        private HashSet<string> IgnoreList { get; } = new HashSet<string>
        {
            "polymers",
            "scrap",
            "wreckagecomponents"
        };

        public string GetOrCreate(Kind kind, string key)
        {
            if (!TryGet(kind, key, out var value))
            {
                value = key;
            }

            return value;
        }

        public Equipment GetEquipment(JournalEvent @event, string name)
        {
            string key;
            if (@event == JournalEvent.UpgradeWeapon)
            {
                key = name;
            }
            else
            {
                key = name.Split("_".ToCharArray())[0];
            }

            if (!equipments.TryGetValue(key, out var equipment))
            {
                System.Diagnostics.Trace.WriteLine($"Unknown equipment {name}. Ctrl+C while this messagebox is on focus then kindly report this on github");
            }

            return equipment;
        }

        public bool TryGet(Kind kind, string key, out string name)
        {
            if (key == null)
            {
                name = null;
                return false;
            }

            var cacheKey = Tuple.Create(kind, key);
            if (localCache.TryGetValue(cacheKey, out name))
            {
                return name != null;
            }

            if (IgnoreList.Contains(key))
            {
                return false;
            }

            var formattedKey = key.ToLowerInvariant();

            var entry = entryDatas.FirstOrDefault(e => e.FormattedName == formattedKey && (e.Kind & kind) == e.Kind) ??
                        entryDatas.FirstOrDefault(e => e.FormattedName.Contains(formattedKey) && (e.Kind & kind) == e.Kind);

            localCache[cacheKey] = name = entry?.Name;

            return entry != null;
        }
    }
}