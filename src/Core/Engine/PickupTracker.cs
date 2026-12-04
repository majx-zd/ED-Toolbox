using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>One kind of thing you picked up: a material, data, a commodity or an Odyssey item.</summary>
    public class Pickup
    {
        /// <summary>Journal name, lower case (e.g. "iron", "painite", "graphene").</summary>
        public string Key { get; set; }
        public string Name { get; set; }

        /// <summary>Raw, Manufactured, Encoded, Commodities or Odyssey.</summary>
        public string Category { get; set; }
        public int Count { get; set; }
        public DateTime First { get; set; }
        public DateTime Last { get; set; }
    }

    /// <summary>
    /// Materials, data, commodities and Odyssey items you collect, from the journal (MaterialCollected, MiningRefined,
    /// CollectCargo, CollectItems): totals for this game session (since the last LoadGame) and the latest pickups as
    /// they happen, for the pickup toast overlay. UI-free: subscribe to <see cref="Changed"/> (background thread).
    /// </summary>
    public class PickupTracker
    {
        private static PickupTracker instance;
        public static PickupTracker Instance => instance ?? (instance = new PickupTracker());

        public static readonly string[] Events = { "MaterialCollected", "MiningRefined", "CollectCargo", "CollectItems" };
        public static readonly string[] Categories = { "Raw", "Manufactured", "Encoded", "Commodities", "Odyssey" };

        public readonly object Sync = new object();
        private readonly Dictionary<string, Pickup> session = new Dictionary<string, Pickup>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Pickup> recent = new List<Pickup>();

        /// <summary>When the current game session started (the last LoadGame), or null before one was seen.</summary>
        public DateTime? SessionStart { get; private set; }

        /// <summary>How long a toast stays: a second pickup of the same thing inside this time adds to the same toast.</summary>
        public double ToastSeconds { get; set; } = 5;

        public event Action Changed;

        public void Start() => LiveJournal.Instance.JournalEvent += Apply;

        /// <summary>Applies one journal event (public for tests).</summary>
        public void Apply(JObject e)
        {
            var name = (string)e["event"];
            var time = ((DateTime?)e["timestamp"])?.ToUniversalTime() ?? DateTime.UtcNow;
            switch (name)
            {
                case "LoadGame":
                    lock (Sync)
                    {
                        session.Clear();
                        recent.Clear();
                        SessionStart = time;
                    }

                    Changed?.Invoke();
                    return;

                case "MaterialCollected":
                    {
                        var cat = (string)e["Category"];
                        cat = string.Equals(cat, "Encoded", StringComparison.OrdinalIgnoreCase) ? "Encoded" : string.Equals(cat, "Manufactured", StringComparison.OrdinalIgnoreCase) ? "Manufactured" : "Raw";
                        Add(Key((string)e["Name"]), (string)e["Name_Localised"], cat, (int?)e["Count"] ?? 1, time);
                        return;
                    }

                case "MiningRefined":
                case "CollectCargo":
                    Add(Key((string)e["Type"]), (string)e["Type_Localised"], "Commodities", 1, time);
                    return;

                case "CollectItems":
                    Add(Key((string)e["Name"]), (string)e["Name_Localised"], "Odyssey", (int?)e["Count"] ?? 1, time);
                    return;
            }
        }

        public static string Key(string name) => LiveJournal.CommodityKey(name);

        private void Add(string key, string localised, string category, int count, DateTime time)
        {
            if (key == null || count <= 0) return;
            if (!string.IsNullOrEmpty(localised) && category == "Commodities") lock (LiveJournal.CommodityNames) LiveJournal.CommodityNames[key] = localised;
            var name = string.IsNullOrWhiteSpace(localised) ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key) : localised.Trim();
            // toasts only for pickups happening now, not for the history read at startup
            var live = LiveJournal.Instance.Loaded && Math.Abs((DateTime.UtcNow - time).TotalSeconds) < 120;
            lock (Sync)
            {
                var id = category + "|" + key;
                if (!session.TryGetValue(id, out var s)) session[id] = s = new Pickup { Key = key, Name = name, Category = category, First = time };
                s.Count += count;
                s.Last = time;
                if (live) AddRecent(key, name, category, count);
            }

            Changed?.Invoke();
        }

        private void AddRecent(string key, string name, string category, int count)
        {
            var now = DateTime.UtcNow;
            recent.RemoveAll(r => (now - r.Last).TotalSeconds > 60);
            var same = recent.FirstOrDefault(r => r.Key == key && r.Category == category && (now - r.Last).TotalSeconds < ToastSeconds);
            if (same != null)
            {
                same.Count += count;
                same.Last = now;
                recent.Remove(same);
                recent.Add(same);
                return;
            }

            recent.Add(new Pickup { Key = key, Name = name, Category = category, Count = count, First = now, Last = now });
        }

        /// <summary>Pickups of the last <paramref name="seconds"/>, newest first.</summary>
        public List<Pickup> Recent(double seconds)
        {
            var now = DateTime.UtcNow;
            lock (Sync) return recent.Where(r => (now - r.Last).TotalSeconds < seconds).OrderByDescending(r => r.Last).Select(Copy).ToList();
        }

        public bool HasRecent
        {
            get
            {
                lock (Sync) return recent.Count > 0 && (DateTime.UtcNow - recent.Max(r => r.Last)).TotalSeconds < 65;
            }
        }

        /// <summary>Everything collected this game session, newest first.</summary>
        public List<Pickup> Session()
        {
            lock (Sync) return session.Values.OrderByDescending(s => s.Last).Select(Copy).ToList();
        }

        /// <summary>A pretend pickup, to see where the toast shows up and how it looks.</summary>
        public void Test()
        {
            lock (Sync)
            {
                var samples = new[] { ("iron", "Iron", "Raw"), ("chemicalstorageunits", "Chemical Storage Units", "Manufactured"), ("painite", "Painite", "Commodities"), ("graphene", "Graphene", "Odyssey") };
                var (key, name, cat) = samples[recent.Count % samples.Length];
                AddRecent(key, name, cat, 3);
            }

            Changed?.Invoke();
        }

        private static Pickup Copy(Pickup p) => new Pickup { Key = p.Key, Name = p.Name, Category = p.Category, Count = p.Count, First = p.First, Last = p.Last };
    }
}
