using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>What you have done in one system, over your whole journal history.</summary>
    public class SystemRecord
    {
        public string Name { get; set; }
        public long Address { get; set; }
        public DateTime FirstVisit { get; set; }
        public DateTime LastVisit { get; set; }
        public int Visits { get; set; }
        public int? BodyCount { get; set; }
        /// <summary>Galactic coordinates (ly), for the galaxy map.</summary>
        public double[] Pos { get; set; }
        public bool AllFound { get; set; }
        public HashSet<int> Scanned { get; set; } = new HashSet<int>();
        public HashSet<int> Mapped { get; set; } = new HashSet<int>();
        public HashSet<int> FirstDiscovered { get; set; } = new HashSet<int>();
        public HashSet<string> Exo { get; set; } = new HashSet<string>();
        /// <summary>Journal files holding your scans of this system (to rebuild it when you come back).</summary>
        public HashSet<string> Files { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        [JsonIgnore] public bool FullyScanned => AllFound || (BodyCount.HasValue && BodyCount.Value > 0 && Scanned.Count >= BodyCount.Value);

        [JsonIgnore]
        public string Summary
        {
            get
            {
                var parts = new List<string> { $"visited {Visits}×" };
                if (Scanned.Count > 0) parts.Add(BodyCount.HasValue ? $"{Scanned.Count}/{BodyCount} scanned" : $"{Scanned.Count} scanned");
                if (FullyScanned) parts.Add("all found");
                if (Mapped.Count > 0) parts.Add($"{Mapped.Count} mapped");
                if (Exo.Count > 0) parts.Add($"{Exo.Count} exobio");
                return string.Join(" · ", parts);
            }
        }
    }

    /// <summary>
    /// Index of every system you've visited and what you scanned there, built once from ALL your journal files and then
    /// kept up to date incrementally (only new bytes are read). Stored in %APPDATA%\EDEngineer\visited.json.
    /// </summary>
    public class VisitedDb
    {
        private static VisitedDb instance;
        public static VisitedDb Instance => instance ?? (instance = new VisitedDb());

        private class Store
        {
            public Dictionary<string, long> Files { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            public List<SystemRecord> Systems { get; set; } = new List<SystemRecord>();
            public int Version { get; set; }
        }

        private const int StoreVersion = 3; // 2: coordinates, 3: journal files per system

        private readonly object sync = new object();
        private Dictionary<long, SystemRecord> byAddress = new Dictionary<long, SystemRecord>();
        private Dictionary<string, SystemRecord> byName = new Dictionary<string, SystemRecord>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, long> files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private Func<string> folderProvider = () => null;
        private Timer timer;
        private int busy;
        private bool dirty;
        private DateTime lastSave = DateTime.UtcNow;
        private SynchronizationContext ui;
        private long currentAddress;

        public bool Ready { get; private set; }
        public string Progress { get; private set; } = "Indexing your journals…";
        public int Count
        {
            get
            {
                lock (sync) return byAddress.Count;
            }
        }

        public event Action Changed;

        private static string StorePath => Path.Combine(BuildStore.Folder, "visited.json");

        public void Start(Func<string> folder)
        {
            if (folder != null) folderProvider = folder;
            if (timer != null) return;
            ui = SynchronizationContext.Current;
            timer = new Timer(_ => Tick(), null, 500, 5000);
        }

        /// <summary>Reads new journal lines now instead of waiting for the next tick.</summary>
        public void Poke() => ThreadPool.QueueUserWorkItem(_ => Tick());

        public List<SystemRecord> All()
        {
            lock (sync) return byAddress.Values.Concat(byName.Values.Where(r => r.Address == 0)).Distinct().ToList();
        }

        public SystemRecord Get(long address, string name = null)
        {
            lock (sync)
            {
                if (address != 0 && byAddress.TryGetValue(address, out var r)) return r;
                if (!string.IsNullOrEmpty(name) && byName.TryGetValue(name, out r)) return r;
                return null;
            }
        }

        /// <summary>Systems in your history whose name contains the text (prefix matches first).</summary>
        public List<SystemRecord> Search(string text, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<SystemRecord>();
            lock (sync)
            {
                return byAddress.Values.Where(r => r.Name != null && r.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                                .OrderBy(r => r.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                                .ThenByDescending(r => r.LastVisit).Take(max).ToList();
            }
        }

        // ------------------------------------------------------------------ indexing

        private void Tick()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            var changed = false;
            try
            {
                if (!Ready) Load();
                var folder = folderProvider() ?? NavRoute.DefaultJournalFolder;
                if (string.IsNullOrWhiteSpace(folder)) folder = NavRoute.DefaultJournalFolder;
                if (!Directory.Exists(folder))
                {
                    Progress = "Journal folder not found: " + folder;
                    return;
                }

                var all = new DirectoryInfo(folder).GetFiles("Journal.*.log").OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name).ToList();
                var todo = all.Where(f => !files.TryGetValue(f.Name, out var done) || done < f.Length).ToList();
                var i = 0;
                foreach (var f in todo)
                {
                    i++;
                    if (!Ready && (i % 10 == 0)) Progress = $"Indexing your journals… {i}/{todo.Count} files";
                    files.TryGetValue(f.Name, out var offset);
                    if (offset > f.Length) offset = 0;
                    var read = ReadFrom(f.FullName, offset);
                    lock (sync) files[f.Name] = read;
                    changed = true;
                }

                if (!Ready)
                {
                    Ready = true;
                    changed = true;
                }

                Progress = $"{Count:N0} systems in your history";
                if (changed) dirty = true;
                if (dirty && (!Ready || (DateTime.UtcNow - lastSave).TotalSeconds > 60 || todo.Count > 1)) Save();
            }
            catch (Exception ex)
            {
                Progress = "History index error: " + ex.GetBaseException().Message;
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }

            if (changed)
            {
                if (ui != null) ui.Post(_ => Changed?.Invoke(), null);
                else Changed?.Invoke();
            }
        }

        private static readonly string[] Events = { "FSDJump", "CarrierJump", "Location", "Scan", "SAAScanComplete", "ScanOrganic", "FSSAllBodiesFound", "FSSDiscoveryScan" };

        private string currentFile;

        private long ReadFrom(string path, long offset)
        {
            currentFile = Path.GetFileName(path);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                stream.Seek(offset, SeekOrigin.Begin);
                var reader = new StreamReader(stream);
                var consumed = offset;
                string line;
                var text = reader.ReadToEnd();
                var lastNewline = text.LastIndexOf('\n');
                if (lastNewline < 0) return offset;
                // only complete lines; bytes = UTF8 length of the consumed text
                var complete = text.Substring(0, lastNewline + 1);
                consumed += System.Text.Encoding.UTF8.GetByteCount(complete);
                using (var lines = new StringReader(complete))
                {
                    while ((line = lines.ReadLine()) != null)
                    {
                        if (!Interesting(line)) continue;
                        try
                        {
                            Apply(JObject.Parse(line));
                        }
                        catch
                        {
                            // malformed
                        }
                    }
                }

                return consumed;
            }
        }

        private static bool Interesting(string line)
        {
            var i = line.IndexOf("\"event\":\"", StringComparison.Ordinal);
            if (i < 0) return false;
            i += 9;
            var end = line.IndexOf('"', i);
            return end > i && Array.IndexOf(Events, line.Substring(i, end - i)) >= 0;
        }

        private SystemRecord Record(long address, string name, DateTime time)
        {
            if (address == 0 && name == null) return null;
            SystemRecord r = null;
            if (address != 0) byAddress.TryGetValue(address, out r);
            if (r == null && name != null) byName.TryGetValue(name, out r);
            if (r == null)
            {
                r = new SystemRecord { Address = address, Name = name, FirstVisit = time, LastVisit = time };
                if (address != 0) byAddress[address] = r;
                if (name != null) byName[name] = r;
            }

            if (r.Address == 0 && address != 0)
            {
                r.Address = address;
                byAddress[address] = r;
            }

            if (r.Name == null && name != null)
            {
                r.Name = name;
                byName[name] = r;
            }

            return r;
        }

        /// <summary>Applies one journal event (public for tests).</summary>
        public void Apply(JObject e)
        {
            var name = (string)e["event"];
            var time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            var address = (long?)e["SystemAddress"] ?? 0;
            lock (sync)
            {
                switch (name)
                {
                    case "FSDJump":
                    case "CarrierJump":
                    case "Location":
                        {
                            var r = Record(address, (string)e["StarSystem"], time);
                            if (r == null) break;
                            if (name != "Location" || r.Visits == 0 || currentAddress != address)
                            {
                                if (name != "Location" || r.Visits == 0) r.Visits++;
                            }

                            r.LastVisit = time;
                            if (e["StarPos"] is JArray pos && pos.Count == 3) r.Pos = new[] { (double)pos[0], (double)pos[1], (double)pos[2] };
                            currentAddress = address;
                            break;
                        }

                    case "Scan":
                        {
                            var bodyName = (string)e["BodyName"];
                            if (bodyName != null && bodyName.Contains(" Belt Cluster")) break;
                            var r = Record(address, (string)e["StarSystem"], time);
                            var id = (int?)e["BodyID"];
                            if (r == null || id == null) break;
                            r.Scanned.Add(id.Value);
                            if (currentFile != null) r.Files.Add(currentFile);
                            if (e["WasDiscovered"]?.Type == JTokenType.Boolean && !(bool)e["WasDiscovered"] && (string)e["ScanType"] != "NavBeaconDetail") r.FirstDiscovered.Add(id.Value);
                            break;
                        }

                    case "SAAScanComplete":
                        {
                            var r = Record(address, null, time);
                            var id = (int?)e["BodyID"];
                            if (r != null && id != null) r.Mapped.Add(id.Value);
                            if (r != null && currentFile != null) r.Files.Add(currentFile);
                            break;
                        }

                    case "ScanOrganic":
                        {
                            if ((string)e["ScanType"] != "Analyse") break;
                            var r = Record(address, null, time);
                            if (r != null) r.Exo.Add(((int?)e["Body"] ?? -1) + ":" + ((string)e["Species_Localised"] ?? (string)e["Species"]));
                            break;
                        }

                    case "FSSDiscoveryScan":
                        {
                            var r = Record(address, (string)e["SystemName"], time);
                            if (r != null) r.BodyCount = (int?)e["BodyCount"] ?? r.BodyCount;
                            if (r != null && currentFile != null) r.Files.Add(currentFile);
                            break;
                        }

                    case "FSSAllBodiesFound":
                        {
                            var r = Record(address, (string)e["SystemName"], time);
                            if (r == null) break;
                            r.AllFound = true;
                            r.BodyCount = (int?)e["Count"] ?? r.BodyCount;
                            break;
                        }
                }
            }
        }

        // ------------------------------------------------------------------ persistence

        private void Load()
        {
            try
            {
                if (!File.Exists(StorePath)) return;
                var store = JsonConvert.DeserializeObject<Store>(File.ReadAllText(StorePath));
                if (store == null || store.Version < StoreVersion) return; // older index: re-read everything once
                lock (sync)
                {
                    files = new Dictionary<string, long>(store.Files ?? new Dictionary<string, long>(), StringComparer.OrdinalIgnoreCase);
                    byAddress = new Dictionary<long, SystemRecord>();
                    byName = new Dictionary<string, SystemRecord>(StringComparer.OrdinalIgnoreCase);
                    foreach (var r in store.Systems ?? new List<SystemRecord>())
                    {
                        if (r.Address != 0) byAddress[r.Address] = r;
                        if (r.Name != null) byName[r.Name] = r;
                    }
                }

                Ready = byAddress.Count > 0;
            }
            catch
            {
                files.Clear();
            }
        }

        public void Save()
        {
            try
            {
                string json;
                lock (sync)
                {
                    var store = new Store { Version = StoreVersion, Files = files, Systems = byAddress.Values.Concat(byName.Values.Where(r => r.Address == 0)).Distinct().ToList() };
                    json = JsonConvert.SerializeObject(store);
                }

                var tmp = StorePath + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(StorePath)) File.Delete(StorePath);
                File.Move(tmp, StorePath);
                dirty = false;
                lastSave = DateTime.UtcNow;
            }
            catch
            {
                // retry next time
            }
        }

        /// <summary>Forget everything and rebuild from the journals.</summary>
        public void Rebuild()
        {
            lock (sync)
            {
                files.Clear();
                byAddress.Clear();
                byName.Clear();
                Ready = false;
            }

            try
            {
                if (File.Exists(StorePath)) File.Delete(StorePath);
            }
            catch
            {
                // ignore
            }
        }
    }
}
