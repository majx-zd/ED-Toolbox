using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using EDEngineer.Models;
using EDEngineer.Models.State;
using EDEngineer.Models.Utils;
using EDEngineer.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NodaTime;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>English-only language (ED Toolbox has no translations).</summary>
    public class EnglishLanguage : ILanguage
    {
        public static readonly EnglishLanguage Instance = new EnglishLanguage();
        private static readonly LanguageInfo En = new LanguageInfo { Name = "English", TwoLetterISOLanguageName = "en", Ready = true, Progress = 1 };
        public IDictionary<string, LanguageInfo> LanguageInfos { get; } = new Dictionary<string, LanguageInfo> { ["en"] = En };
        public LanguageInfo DefaultLanguage => En;
        public string Translate(string text) => text;
        public string Translate(string text, LanguageInfo langInfo) => text;

        public bool TryGetLangInfo(string lang, out LanguageInfo langInfo)
        {
            langInfo = En;
            return true;
        }

        public event PropertyChangedEventHandler PropertyChanged { add { } remove { } }
    }

    public class ShoppingItem
    {
        public string Key { get; set; }
        public int Count { get; set; }
    }

    public class ShoppingNeed
    {
        public Entry Entry;
        public int Need;
        public int Have => Entry.Count;
        public int Missing => Math.Max(0, Need - Have);
        public double Progress => Need == 0 ? 1 : Math.Min(1, Have / (double)Need);
    }

    /// <summary>
    /// The commander's materials, data, Odyssey items and blueprints, replayed from the journals with EDEngineer's
    /// models and kept live. UI-free: subscribe to <see cref="Changed"/> (background thread).
    /// </summary>
    public class Inventory
    {
        private static Inventory instance;
        public static Inventory Instance => instance ?? (instance = new Inventory());

        public readonly object Sync = new object();
        public string Commander { get; private set; }
        public State State { get; private set; }
        public List<Blueprint> Blueprints { get; private set; } = new List<Blueprint>();
        public bool Loaded { get; private set; }
        public string Status { get; private set; } = "Reading your journals…";
        public List<ShoppingItem> Shopping { get; private set; } = new List<ShoppingItem>();
        public event Action Changed;

        private JsonSerializerSettings settings;
        private Instant lastUpdate = Instant.MinValue;
        private LogWatcher watcher;
        private List<EntryData> entryDatas;
        private List<Equipment> equipments;
        private Timer debounce;

        private static string Resource(string name)
        {
            using (var stream = typeof(Inventory).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources." + name))
            using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
        }

        public static string Key(Blueprint b) => $"{b.Type}|{b.BlueprintName}|{b.Grade}";

        public void Start(string journalFolder)
        {
            if (watcher != null) return;
            LoadShopping();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    entryDatas = JsonConvert.DeserializeObject<List<EntryData>>(Resource("entryData.json"));
                    equipments = JsonConvert.DeserializeObject<List<Equipment>>(Resource("equipment.json"));
                    watcher = new LogWatcher(journalFolder);
                    var logs = watcher.RetrieveAllLogs();
                    // the commander who played most recently
                    var commander = LiveJournal.Instance.Commander;
                    if (commander == null || !logs.ContainsKey(commander)) commander = logs.Keys.LastOrDefault() ?? LogWatcher.DEFAULT_COMMANDER_NAME;
                    lock (Sync)
                    {
                        Build(commander);
                        if (logs.TryGetValue(commander, out var lines)) lastUpdate = JournalReplay.Apply(State, lines, settings, lastUpdate);
                        Loaded = true;
                        Status = logs.Count == 0 ? "No journals found in " + journalFolder : "";
                    }

                    watcher.InitiateWatch(update =>
                    {
                        if (update.Item1 != Commander) return;
                        lock (Sync) lastUpdate = JournalReplay.Apply(State, update.Item2, settings, lastUpdate);
                        Raise();
                    });
                }
                catch (Exception e)
                {
                    Status = "Could not read the journals: " + e;
                    Loaded = true; // don't keep the start screen waiting
                }

                Raise();
            });
        }

        private void Build(string commander)
        {
            Commander = commander;
            var converter = new ItemNameConverter(entryDatas, equipments.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase));
            State = new State(new StateCargo(entryDatas, equipments, EnglishLanguage.Instance, StateCargo.NAME_COMPARER));
            var blueprints = JArray.Parse(Resource("blueprints.json")).Select(ParseBlueprint).Where(b => b != null && b.Ingredients.Any()).ToList();
            State.Blueprints = blueprints;
            Blueprints = blueprints;
            var journal = new JournalEntryConverter(converter, State.Cargo.Ingredients, EnglishLanguage.Instance, blueprints);
            settings = new JsonSerializerSettings { Converters = new List<JsonConverter> { journal }, Error = (o, e) => e.ErrorContext.Handled = true };
            State.BlueprintCrafted += (o, e) => State.ApplyCraft(e);
            var used = new HashSet<string>(blueprints.SelectMany(b => b.Ingredients).Select(i => i.Entry.Data.Name));
            foreach (var kv in State.Cargo.Ingredients) kv.Value.Data.Unused = !used.Contains(kv.Value.Data.Name);
        }

        private Blueprint ParseBlueprint(JToken data)
        {
            var entries = State.Cargo.Ingredients;
            var type = (string)data["Type"];
            var engineers = data["Engineers"].Select(e => (string)e).ToList();
            var ingredients = new List<BlueprintIngredient>();
            foreach (var i in data["Ingredients"])
            {
                var name = (string)i["Name"];
                if (!entries.ContainsKey(name)) return null;
                var entry = entries[name];
                if (entry.Data.Kind != Kind.Commodity || engineers.FirstOrDefault() == "@Technology" || type == "Unlock") ingredients.Add(new BlueprintIngredient(entry, (int)i["Size"]));
            }

            var effects = data["Effects"] == null ? new List<BlueprintEffect>() : data["Effects"].Select(j => new BlueprintEffect((string)j["Property"], (string)j["Effect"], (bool)j["IsGood"])).ToList();
            var guid = (string)data["CoriolisGuid"];
            return new Blueprint(EnglishLanguage.Instance, type, (string)data["Name"], (int?)data["Grade"], ingredients, engineers, effects, guid == null ? (Guid?)null : Guid.Parse(guid));
        }

        private void Raise()
        {
            if (debounce == null) debounce = new Timer(_ => Changed?.Invoke(), null, Timeout.Infinite, Timeout.Infinite);
            debounce.Change(250, Timeout.Infinite);
        }

        public List<Entry> Entries()
        {
            lock (Sync) return State == null ? new List<Entry>() : State.Cargo.Ingredients.Select(kv => kv.Value).ToList();
        }

        // ------------------------------------------------------------------ shopping list

        private static string ShoppingPath => Path.Combine(BuildStore.Folder, "shopping.json");

        private void LoadShopping()
        {
            try
            {
                if (File.Exists(ShoppingPath)) Shopping = JsonConvert.DeserializeObject<List<ShoppingItem>>(File.ReadAllText(ShoppingPath)) ?? new List<ShoppingItem>();
            }
            catch
            {
                Shopping = new List<ShoppingItem>();
            }
        }

        private void SaveShopping()
        {
            try
            {
                Directory.CreateDirectory(BuildStore.Folder);
                File.WriteAllText(ShoppingPath, JsonConvert.SerializeObject(Shopping, Formatting.Indented));
            }
            catch
            {
                // read-only
            }
        }

        public int ShoppingCount(Blueprint b) => Shopping.FirstOrDefault(s => s.Key == Key(b))?.Count ?? 0;

        public void AddToShopping(Blueprint b, int delta)
        {
            lock (Sync)
            {
                var key = Key(b);
                var item = Shopping.FirstOrDefault(s => s.Key == key);
                if (item == null && delta > 0) Shopping.Add(item = new ShoppingItem { Key = key });
                if (item == null) return;
                item.Count = Math.Max(0, item.Count + delta);
                if (item.Count == 0) Shopping.Remove(item);
                SaveShopping();
            }

            Raise();
        }

        public void ClearShopping()
        {
            lock (Sync)
            {
                Shopping.Clear();
                SaveShopping();
            }

            Raise();
        }

        public List<(Blueprint blueprint, int count)> ShoppingBlueprints()
        {
            lock (Sync)
            {
                var byKey = Blueprints.GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
                return Shopping.Where(s => byKey.ContainsKey(s.Key)).Select(s => (byKey[s.Key], s.Count)).ToList();
            }
        }

        public List<ShoppingNeed> ShoppingNeeds() => Needs(ShoppingBlueprints());

        /// <summary>The materials these crafts take together, the shortest first.</summary>
        public static List<ShoppingNeed> Needs(IEnumerable<(Blueprint blueprint, int count)> crafts)
        {
            var needs = new Dictionary<Entry, ShoppingNeed>();
            foreach (var (b, count) in crafts)
            foreach (var i in b.Ingredients)
            {
                if (!needs.TryGetValue(i.Entry, out var n)) needs[i.Entry] = n = new ShoppingNeed { Entry = i.Entry };
                n.Need += i.Size * count;
            }

            return needs.Values.OrderBy(n => n.Progress).ThenBy(n => n.Entry.Data.Name).ToList();
        }
    }
}
