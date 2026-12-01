using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>One entry of the Codex reference (Canonn's codex/ref).</summary>
    public class CodexRefEntry
    {
        public long EntryId;
        public string Name;
        public string Key;
        public string Category;
        public string SubCategory;
        public string HudCategory;
        public string SubClass;
        public string Platform;
        public long? Reward;
        public string ImageUrl;
        public string ImageCmdr;
        public string Dump;

        /// <summary>"Bacterium Aurasus - Teal" → genus "Bacterium", species "Bacterium Aurasus", variant "Teal".</summary>
        public string Group
        {
            get
            {
                if (HudCategory == "Biology" || HudCategory == "Cloud")
                {
                    var first = (Name ?? "").Split(' ')[0];
                    return string.IsNullOrEmpty(first) ? "Other" : first;
                }

                return CodexData.Nice(SubCategory) ?? HudCategory ?? "Other";
            }
        }
    }

    /// <summary>A CodexEntry event from your journals.</summary>
    public class CodexFind
    {
        public DateTime Time;
        public long EntryId;
        public string Name;
        public string Category;
        public string SubCategory;
        public string Region;
        public string System;
        public long SystemAddress;
        public int? BodyId;
        public string Body;
        public double? Lat, Lon;
        public bool IsNew;
        public bool NewTraits;
        public long Voucher;
    }

    /// <summary>
    /// The Codex: the reference of every known entry (Canonn's codex/ref, shipped as a snapshot and refreshed weekly)
    /// and everything you've logged, read from all your journals (CodexEntry events) and kept live.
    /// </summary>
    public class CodexData
    {
        private static CodexData instance;
        public static CodexData Instance => instance ?? (instance = new CodexData());

        public const string RefUrl = "https://us-central1-canonn-api-236217.cloudfunctions.net/query/codex/ref";
        public const string RefMirror = "https://raw.githubusercontent.com/njthomson/SrvSurvey/refs/heads/main/docs/codexRef.json";

        public readonly object Sync = new object();
        public Dictionary<long, CodexRefEntry> Ref { get; private set; } = new Dictionary<long, CodexRefEntry>();
        public List<CodexFind> Finds { get; } = new List<CodexFind>();
        private readonly HashSet<string> seen = new HashSet<string>();
        public bool Ready { get; private set; }
        public string Status { get; private set; } = "Reading the Codex entries in your journals…";
        public DateTime RefDate { get; private set; }
        public event Action Changed;

        private static string RefPath => Path.Combine(BuildStore.Folder, "codexRef.json");
        public static string ImageFolder => Path.Combine(BuildStore.Folder, "codex-images");

        public static string Nice(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            var m = Regex.Match(key, @"^\$Codex_(?:Category|SubCategory)_(.+?);?$");
            var s = m.Success ? m.Groups[1].Value : key.Trim('$', ';');
            return s.Replace('_', ' ');
        }

        public void Start(Func<string> folder)
        {
            LoadRef();
            LiveJournal.Instance.JournalEvent += e =>
            {
                if ((string)e["event"] != "CodexEntry") return;
                if (Add(e)) Changed?.Invoke();
            };
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ScanAll(folder() ?? NavRoute.DefaultJournalFolder);
                    Status = "";
                }
                catch (Exception ex)
                {
                    Status = "Couldn't read the journals: " + ex.Message;
                }

                Ready = true;
                Changed?.Invoke();
                RefreshRefAsync();
            });
        }

        // ------------------------------------------------------------------ reference

        private void LoadRef()
        {
            string json = null;
            try
            {
                if (File.Exists(RefPath))
                {
                    json = File.ReadAllText(RefPath);
                    RefDate = File.GetLastWriteTime(RefPath);
                }
            }
            catch
            {
                json = null;
            }

            if (json == null)
            {
                using (var stream = typeof(CodexData).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.codexRef.json"))
                using (var reader = new StreamReader(stream)) json = reader.ReadToEnd();
                RefDate = DateTime.MinValue;
            }

            try
            {
                var parsed = Parse(json);
                if (parsed.Count > 0) lock (Sync) Ref = parsed;
            }
            catch
            {
                // keep what we have
            }
        }

        public static Dictionary<long, CodexRefEntry> Parse(string json)
        {
            var result = new Dictionary<long, CodexRefEntry>();
            foreach (var p in JObject.Parse(json).Properties())
            {
                var o = p.Value as JObject;
                if (o == null) continue;
                var id = (long?)o["entryid"] ?? (long.TryParse(p.Name, out var x) ? x : 0);
                if (id == 0) continue;
                result[id] = new CodexRefEntry
                {
                    EntryId = id,
                    Name = (string)o["english_name"] ?? Nice((string)o["name"]),
                    Key = (string)o["name"],
                    Category = Nice((string)o["category"]),
                    SubCategory = (string)o["sub_category"],
                    HudCategory = (string)o["hud_category"],
                    SubClass = (string)o["sub_class"],
                    Platform = (string)o["platform"],
                    Reward = (long?)o["reward"],
                    ImageUrl = (string)o["image_url"],
                    ImageCmdr = (string)o["image_cmdr"],
                    Dump = (string)o["dump"]
                };
            }

            return result;
        }

        /// <summary>Weekly refresh of the reference from Canonn (falls back to SrvSurvey's mirror).</summary>
        public async void RefreshRefAsync(bool force = false)
        {
            if (!force && RefDate > DateTime.Now.AddDays(-7)) return;
            foreach (var url in new[] { RefUrl, RefMirror })
            {
                try
                {
                    using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) })
                    {
                        http.DefaultRequestHeaders.UserAgent.ParseAdd(BuildStore.AppName.Replace(" ", "") + "/2.0");
                        var json = await http.GetStringAsync(url);
                        var parsed = Parse(json);
                        if (parsed.Count < 500) continue;
                        Directory.CreateDirectory(BuildStore.Folder);
                        File.WriteAllText(RefPath, json);
                        RefDate = DateTime.Now;
                        lock (Sync) Ref = parsed;
                        Changed?.Invoke();
                        return;
                    }
                }
                catch
                {
                    // try the mirror / next time
                }
            }
        }

        // ------------------------------------------------------------------ your finds

        private void ScanAll(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in new DirectoryInfo(folder).GetFiles("Journal.*.log").OrderBy(f => f.LastWriteTimeUtc))
            {
                try
                {
                    using (var stream = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.IndexOf("\"event\":\"CodexEntry\"", StringComparison.Ordinal) < 0) continue;
                            try
                            {
                                Add(JObject.Parse(line));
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
                    // locked file: skip
                }
            }
        }

        private bool Add(JObject e)
        {
            var find = new CodexFind
            {
                Time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow,
                EntryId = (long?)e["EntryID"] ?? 0,
                Name = (string)e["Name_Localised"] ?? Nice((string)e["Name"]),
                Category = (string)e["Category_Localised"] ?? Nice((string)e["Category"]),
                SubCategory = (string)e["SubCategory_Localised"] ?? Nice((string)e["SubCategory"]),
                Region = (string)e["Region_Localised"] ?? Nice((string)e["Region"]),
                System = (string)e["System"],
                SystemAddress = (long?)e["SystemAddress"] ?? 0,
                BodyId = (int?)e["BodyID"],
                Body = (string)e["NearestDestination_Localised"],
                Lat = (double?)e["Latitude"],
                Lon = (double?)e["Longitude"],
                IsNew = (bool?)e["IsNewEntry"] == true,
                NewTraits = (bool?)e["NewTraitsDiscovered"] == true,
                Voucher = (long?)e["VoucherAmount"] ?? 0
            };
            if (find.EntryId == 0) return false;
            var key = find.Time.ToString("o") + "|" + find.EntryId;
            lock (Sync)
            {
                if (!seen.Add(key)) return false;
                Finds.Add(find);
            }

            return true;
        }

        public bool Found(long entryId)
        {
            lock (Sync) return Finds.Any(f => f.EntryId == entryId);
        }

        // ------------------------------------------------------------------ images (Canonn community screenshots, cached)

        public async Task<string> ImageAsync(CodexRefEntry e, CancellationToken token)
        {
            if (string.IsNullOrEmpty(e?.ImageUrl)) return null;
            var ext = Path.GetExtension(new Uri(e.ImageUrl).AbsolutePath);
            if (string.IsNullOrEmpty(ext) || ext.Length > 5) ext = ".png";
            var path = Path.Combine(ImageFolder, e.EntryId + ext);
            if (File.Exists(path)) return path;
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            {
                var bytes = await http.GetByteArrayAsync(e.ImageUrl, token);
                Directory.CreateDirectory(ImageFolder);
                File.WriteAllBytes(path, bytes);
                return path;
            }
        }
    }
}
