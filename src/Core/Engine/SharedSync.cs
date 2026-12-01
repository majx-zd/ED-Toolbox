using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// Sharing between squadron members through a shared folder (OneDrive, Google Drive, Dropbox, a NAS share…):
    /// colonisation haul lists everyone can edit at the same time (merged item by item, newest change wins) and each
    /// member's status (location, ship, carrier) for the Squadron tab. Without a shared folder everything stays local.
    /// </summary>
    public class SharedSync
    {
        public static readonly SharedSync Instance = new SharedSync();
        public event Action Changed;

        public class Settings
        {
            public string Folder;
            public bool ShareStatus = true;
        }

        private Settings settings = ReadSettings();
        private FileSystemWatcher watcher;
        private Timer poll;
        private DateTime lastPresence;
        private string lastPresenceText;
        private readonly object gate = new object();

        public string Folder => settings.Folder;
        public bool Shared => !string.IsNullOrWhiteSpace(settings.Folder) && Directory.Exists(settings.Folder);

        public bool ShareStatus
        {
            get => settings.ShareStatus;
            set
            {
                settings.ShareStatus = value;
                WriteSettings();
                if (value) WritePresence(true);
                else RemovePresence();
                Changed?.Invoke();
            }
        }

        private static string SettingsPath => Path.Combine(BuildStore.Folder, "shared.json");

        private static Settings ReadSettings()
        {
            try
            {
                return File.Exists(SettingsPath) ? JsonConvert.DeserializeObject<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings() : new Settings();
            }
            catch
            {
                return new Settings();
            }
        }

        private void WriteSettings()
        {
            try
            {
                File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(settings, Formatting.Indented));
            }
            catch
            {
                // read-only
            }
        }

        public void SetFolder(string folder)
        {
            settings.Folder = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
            WriteSettings();
            Watch();
            WritePresence(true);
            Changed?.Invoke();
        }

        public void Start()
        {
            Watch();
            LiveJournal.Instance.Changed += () => WritePresence(false);
            CommanderTracker.Instance.Changed += () => WritePresence(false);
            poll = new Timer(_ => Changed?.Invoke(), null, 15000, 15000);   // cloud sync doesn't always raise file events
        }

        private void Watch()
        {
            try
            {
                watcher?.Dispose();
                watcher = null;
                if (!Shared) return;
                watcher = new FileSystemWatcher(settings.Folder) { IncludeSubdirectories = true, EnableRaisingEvents = true };
                watcher.Changed += (s, e) => Changed?.Invoke();
                watcher.Created += (s, e) => Changed?.Invoke();
                watcher.Deleted += (s, e) => Changed?.Invoke();
            }
            catch
            {
                watcher = null;
            }
        }

        private string Sub(string name)
        {
            var root = Shared ? Path.Combine(settings.Folder, "ED Toolbox") : BuildStore.Folder;
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        private static string Safe(string name) => string.Concat((name ?? "list").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

        // ------------------------------------------------------------------ haul lists

        public class HaulItem
        {
            public string Key;              // commodity key (journal name)
            public string Name;
            public int Need;
            public int Delivered;
            public string Assignee;         // who's hauling it
            public string UpdatedBy;
            public DateTime Updated = DateTime.UtcNow;
            public bool Removed;
        }

        public class HaulList
        {
            public string Name;
            public string System;
            public string CreatedBy;
            public DateTime Created = DateTime.UtcNow;
            public List<HaulItem> Items = new List<HaulItem>();
            public int Need => Items.Where(i => !i.Removed).Sum(i => i.Need);
            public int Delivered => Items.Where(i => !i.Removed).Sum(i => Math.Min(i.Need, i.Delivered));
        }

        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };

        public List<HaulList> Lists()
        {
            var all = new List<HaulList>();
            try
            {
                foreach (var f in Directory.GetFiles(Sub("haul-lists"), "*.json"))
                {
                    try
                    {
                        var l = JsonConvert.DeserializeObject<HaulList>(File.ReadAllText(f), Json);
                        if (l?.Name != null) all.Add(l);
                    }
                    catch
                    {
                        // being written by someone else: next time
                    }
                }
            }
            catch
            {
                // no folder
            }

            return all.OrderBy(l => l.Name).ToList();
        }

        public HaulList Load(string name) => Lists().FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Saves a list, merging item by item with whatever is on disk (someone else may have changed it).</summary>
        public HaulList Save(HaulList mine)
        {
            lock (gate)
            {
                var path = Path.Combine(Sub("haul-lists"), Safe(mine.Name) + ".json");
                HaulList disk = null;
                try
                {
                    if (File.Exists(path)) disk = JsonConvert.DeserializeObject<HaulList>(File.ReadAllText(path), Json);
                }
                catch
                {
                    // unreadable: ours wins
                }

                var merged = new HaulList { Name = mine.Name, System = mine.System ?? disk?.System, CreatedBy = disk?.CreatedBy ?? mine.CreatedBy, Created = disk?.Created ?? mine.Created };
                var keys = mine.Items.Select(i => i.Key).Concat(disk?.Items.Select(i => i.Key) ?? Enumerable.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var k in keys)
                {
                    var a = mine.Items.FirstOrDefault(i => string.Equals(i.Key, k, StringComparison.OrdinalIgnoreCase));
                    var b = disk?.Items.FirstOrDefault(i => string.Equals(i.Key, k, StringComparison.OrdinalIgnoreCase));
                    merged.Items.Add(a == null ? b : b == null ? a : a.Updated >= b.Updated ? a : b);
                }

                var tmp = path + "." + Environment.MachineName + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(merged, Formatting.Indented));
                File.Copy(tmp, path, true);
                File.Delete(tmp);
                return merged;
            }
        }

        public void Delete(string name)
        {
            try
            {
                File.Delete(Path.Combine(Sub("haul-lists"), Safe(name) + ".json"));
            }
            catch
            {
                // gone already
            }
        }

        // ------------------------------------------------------------------ squadron presence

        public class MemberStatus
        {
            public string Commander;
            public string Squadron;
            public string Rank;
            public string System;
            public string Station;
            public long? MarketId;
            public string Ship;
            public string ShipName;
            public string Carrier;
            public string CarrierCallsign;
            public string CarrierSystem;
            public DateTime Updated;
        }

        private MemberStatus Me()
        {
            var c = CommanderTracker.Instance;
            var sq = FleetData.Instance.Squadron;
            var own = CarrierData.Instance.Own;
            lock (c.Sync)
                return new MemberStatus
                {
                    Commander = c.Name ?? LiveJournal.Instance.Commander, Squadron = sq?.Name, Rank = sq?.RankName, System = c.System, Station = c.Station,
                    MarketId = LiveJournal.Instance.DockedMarket, Ship = c.Ship, ShipName = c.ShipName, Carrier = own?.Name, CarrierCallsign = own?.Callsign, CarrierSystem = own?.System,
                    Updated = DateTime.UtcNow
                };
        }

        private void WritePresence(bool force)
        {
            try
            {
                if (!Shared || !settings.ShareStatus) return;
                if (!force && DateTime.UtcNow - lastPresence < TimeSpan.FromSeconds(20)) return;
                var me = Me();
                if (string.IsNullOrEmpty(me.Commander)) return;
                var text = JsonConvert.SerializeObject(NoTime(me));
                if (!force && text == lastPresenceText && DateTime.UtcNow - lastPresence < TimeSpan.FromMinutes(5)) return;
                lastPresenceText = text;
                lastPresence = DateTime.UtcNow;
                File.WriteAllText(Path.Combine(Sub("squadron"), Safe(me.Commander) + ".json"), JsonConvert.SerializeObject(me, Formatting.Indented));
            }
            catch
            {
                // offline share
            }
        }

        private static MemberStatus NoTime(MemberStatus m) => new MemberStatus
        {
            Commander = m.Commander, Squadron = m.Squadron, Rank = m.Rank, System = m.System, Station = m.Station, MarketId = m.MarketId, Ship = m.Ship,
            ShipName = m.ShipName, Carrier = m.Carrier, CarrierCallsign = m.CarrierCallsign, CarrierSystem = m.CarrierSystem
        };

        private void RemovePresence()
        {
            try
            {
                var me = Me();
                if (Shared && me.Commander != null) File.Delete(Path.Combine(Sub("squadron"), Safe(me.Commander) + ".json"));
            }
            catch
            {
                // already gone
            }
        }

        public List<MemberStatus> Members()
        {
            var list = new List<MemberStatus>();
            if (!Shared) return list;
            try
            {
                foreach (var f in Directory.GetFiles(Sub("squadron"), "*.json"))
                {
                    try
                    {
                        var m = JsonConvert.DeserializeObject<MemberStatus>(File.ReadAllText(f));
                        if (m?.Commander != null) list.Add(m);
                    }
                    catch
                    {
                        // being written
                    }
                }
            }
            catch
            {
                // offline
            }

            return list.OrderByDescending(m => m.Updated).ToList();
        }
    }
}
