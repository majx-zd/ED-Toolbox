using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class InaraRank
    {
        public string Name { get; set; }
        public int Value { get; set; }
        public double Progress { get; set; }
    }

    public class InaraProfile
    {
        public string UserName { get; set; }
        public string CommanderName { get; set; }
        public List<InaraRank> Ranks { get; set; } = new List<InaraRank>();
        public string Allegiance { get; set; }
        public string Power { get; set; }
        public string Role { get; set; }
        public string ShipType { get; set; }
        public string ShipName { get; set; }
        public string ShipIdent { get; set; }
        public string Squadron { get; set; }
        public string SquadronRank { get; set; }
        public int? SquadronMembers { get; set; }
        public string SquadronUrl { get; set; }
        public string AvatarUrl { get; set; }
        public string InaraUrl { get; set; }
        public List<string> OtherNames { get; set; } = new List<string>();
        public DateTime Fetched { get; set; }
    }

    /// <summary>
    /// Inara API (inara.cz/inapi/v1): commander profile lookups and keeping your Inara profile updated from the journal.
    /// Polite by design: at most one request every 31 s (Inara asks for max 2 per minute), events are batched and sent
    /// on jumps / docking / session start or every 5 minutes, unchanged data isn't resent, only live game data is sent,
    /// and uploads pause after authorisation errors. The API key is stored encrypted for your Windows user (DPAPI).
    /// Note: Inara must white-list the app name ("ED Toolbox") before it accepts requests.
    /// </summary>
    public class InaraClient
    {
        public const string Endpoint = "https://inara.cz/inapi/v1/";
        public const string AppName = BuildStore.AppName;
        public static readonly string AppVersion = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version is System.Version v ? $"{v.Major}.{v.Minor}.{v.Build}" : "2";
        private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(31);

        private static InaraClient instance;
        public static InaraClient Instance => instance ?? (instance = new InaraClient());

        private class Settings
        {
            public string ApiKeyProtected { get; set; }
            public bool Upload { get; set; }
        }

        private class Pending
        {
            public JObject Request;
            public TaskCompletionSource<JObject> Done;
        }

        private readonly HttpClient http;
        private readonly object sync = new object();
        private readonly List<JObject> queue = new List<JObject>();
        private readonly Queue<Pending> lookups = new Queue<Pending>();
        private readonly Dictionary<string, string> lastSent = new Dictionary<string, string>();
        private Settings settings = new Settings();
        private Timer timer;
        private DateTime lastRequest = DateTime.MinValue;
        private DateTime pausedUntil = DateTime.MinValue;
        private bool urgent;
        private DateTime oldestQueued = DateTime.MaxValue;
        private readonly DateTime started = DateTime.UtcNow;
        private bool liveGame = true;
        private string shipType;
        private long? shipId;
        private bool started2;
        private SynchronizationContext ui;
        private readonly Dictionary<string, JObject> snapshot = new Dictionary<string, JObject>();
        private Dictionary<string, (int value, double progress)> ranks = new Dictionary<string, (int, double)>();
        private DateTime lastMaterials = DateTime.MinValue;

        public Func<List<KeyValuePair<string, int>>> MaterialsProvider { get; set; }
        public string CommanderName { get; private set; }
        public string FrontierId { get; private set; }
        public string Status { get; private set; } = "Not connected: add your Inara API key.";
        public bool StatusIsError { get; private set; }
        public string InaraUser { get; private set; }
        public DateTime? LastSent { get; private set; }
        public int SentEvents { get; private set; }
        public int QueueCount
        {
            get
            {
                lock (sync) return queue.Count;
            }
        }

        public event Action Changed;

        private static string SettingsPath => Path.Combine(BuildStore.Folder, "inara.json");

        private InaraClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
                // older frameworks
            }

            http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(AppName.Replace(" ", "") + "/" + AppVersion);
        }

        // ------------------------------------------------------------------ settings

        public bool HasKey => !string.IsNullOrEmpty(ApiKey);

        public bool UploadEnabled
        {
            get => settings.Upload;
            set
            {
                settings.Upload = value;
                SaveSettings();
                Raise();
            }
        }

        private string ApiKey
        {
            get
            {
                if (string.IsNullOrEmpty(settings.ApiKeyProtected)) return null;
                try
                {
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(settings.ApiKeyProtected), null, DataProtectionScope.CurrentUser));
                }
                catch
                {
                    return null;
                }
            }
        }

        public void SetApiKey(string key)
        {
            key = key?.Trim();
            settings.ApiKeyProtected = string.IsNullOrEmpty(key) ? null : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
            pausedUntil = DateTime.MinValue;
            InaraUser = null;
            SetStatus(string.IsNullOrEmpty(key) ? "Not connected: add your Inara API key." : "API key saved. It will be checked with the next request.", false);
            SaveSettings();
        }

        private void LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath)) settings = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings();
            }
            catch
            {
                settings = new Settings();
            }

            if (HasKey) SetStatus(settings.Upload ? "Ready: journal upload is on." : "Ready: journal upload is off.", false);
        }

        private void SaveSettings()
        {
            try
            {
                File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(settings, Formatting.Indented));
            }
            catch
            {
                // best effort
            }
        }

        private void SetStatus(string text, bool error)
        {
            Status = text;
            StatusIsError = error;
            Raise();
        }

        private void Raise()
        {
            if (ui != null) ui.Post(_ => Changed?.Invoke(), null);
            else Changed?.Invoke();
        }

        // ------------------------------------------------------------------ lifecycle

        public void Start()
        {
            if (started2) return;
            started2 = true;
            ui = SynchronizationContext.Current;
            LoadSettings();
            LiveJournal.Instance.JournalEvent += OnJournal;
            timer = new Timer(_ => Tick(), null, 5000, 5000);
        }

        /// <summary>Sends what's queued now if allowed (used on exit).</summary>
        public void Flush()
        {
            try
            {
                urgent = true;
                if (DateTime.UtcNow - lastRequest >= MinInterval) Tick(true);
            }
            catch
            {
                // exiting
            }
        }

        // ------------------------------------------------------------------ journal -> Inara events

        private static string Str(JToken t) => t == null || t.Type == JTokenType.Null ? null : (string)t;

        private void Add(string name, JToken data, DateTime time, bool sendSoon = false, bool dedupe = true)
        {
            if (dedupe)
            {
                var json = data.ToString(Formatting.None);
                if (lastSent.TryGetValue(name, out var previous) && previous == json) return;
                lastSent[name] = json;
            }

            lock (sync)
            {
                // newer state replaces queued state of the same kind
                if (name.StartsWith("set")) queue.RemoveAll(e => (string)e["eventName"] == name && name != "setCommanderRankEngineer" && name != "setCommanderRankPilot");
                queue.Add(new JObject
                {
                    ["eventName"] = name,
                    ["eventTimestamp"] = time.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    ["eventData"] = data
                });
                if (oldestQueued == DateTime.MaxValue) oldestQueued = DateTime.UtcNow;
                if (sendSoon) urgent = true;
            }
        }

        private void OnJournal(JObject e)
        {
            var name = Str(e["event"]);
            if (name == null) return;
            var time = ((DateTime?)e["timestamp"] ?? DateTime.UtcNow).ToUniversalTime();

            // always keep the latest state for "Sync now" and the header
            switch (name)
            {
                case "Commander":
                    CommanderName = Str(e["Name"]) ?? CommanderName;
                    FrontierId = Str(e["FID"]) ?? FrontierId;
                    break;
                case "LoadGame":
                    CommanderName = Str(e["Commander"]) ?? CommanderName;
                    FrontierId = Str(e["FID"]) ?? FrontierId;
                    shipType = Str(e["Ship"]) ?? shipType;
                    shipId = (long?)e["ShipID"] ?? shipId;
                    var version = Str(e["gameversion"]) ?? "";
                    liveGame = !version.StartsWith("3.") && version.IndexOf("beta", StringComparison.OrdinalIgnoreCase) < 0;
                    break;
                case "Fileheader":
                    {
                        var v = Str(e["gameversion"]) ?? "";
                        var build = Str(e["build"]) ?? "";
                        liveGame = !v.StartsWith("3.") && v.IndexOf("beta", StringComparison.OrdinalIgnoreCase) < 0 && build.IndexOf("beta", StringComparison.OrdinalIgnoreCase) < 0;
                        break;
                    }
                case "Loadout":
                    shipType = Str(e["Ship"]) ?? shipType;
                    shipId = (long?)e["ShipID"] ?? shipId;
                    break;
            }

            if (name == "LoadGame" || name == "Rank" || name == "Progress" || name == "Reputation" || name == "EngineerProgress" ||
                name == "Statistics" || name == "Loadout" || name == "Location" || name == "FSDJump" || name == "CarrierJump" || name == "Docked")
            {
                lock (sync) snapshot[name == "FSDJump" || name == "CarrierJump" ? "Location" : name] = e;
            }

            if (name == "Rank")
            {
                ranks = e.Properties().Where(p => p.Value.Type == JTokenType.Integer).ToDictionary(p => p.Name.ToLowerInvariant(), p => ((int)p.Value, 0.0));
            }

            // only live, current-game events are uploaded
            var isLive = time >= started.AddMinutes(-2);
            if (!isLive || !settings.Upload || !HasKey || !liveGame) return;
            Translate(e, name, time);
        }

        private void Translate(JObject e, string name, DateTime time)
        {
            switch (name)
            {
                case "LoadGame":
                    Add("setCommanderCredits", new JObject { ["commanderCredits"] = e["Credits"], ["commanderLoan"] = e["Loan"] ?? 0 }, time, true);
                    break;

                case "Progress":
                    {
                        var data = new JArray();
                        foreach (var p in e.Properties().Where(p => p.Value.Type == JTokenType.Integer))
                        {
                            var key = p.Name.ToLowerInvariant();
                            if (!ranks.TryGetValue(key, out var r)) continue;
                            data.Add(new JObject { ["rankName"] = key, ["rankValue"] = r.value, ["rankProgress"] = (int)p.Value / 100.0 });
                        }

                        if (data.Count > 0) Add("setCommanderRankPilot", data, time);
                        break;
                    }

                case "Promotion":
                    foreach (var p in e.Properties().Where(p => p.Value.Type == JTokenType.Integer))
                    {
                        Add("setCommanderRankPilot", new JObject { ["rankName"] = p.Name.ToLowerInvariant(), ["rankValue"] = (int)p.Value, ["rankProgress"] = 0 }, time, false, false);
                    }

                    break;

                case "Reputation":
                    {
                        var data = new JArray();
                        foreach (var faction in new[] { "Empire", "Federation", "Independent", "Alliance" })
                        {
                            if (e[faction] == null) continue;
                            data.Add(new JObject { ["majorfactionName"] = faction.ToLowerInvariant(), ["majorfactionReputation"] = (double)e[faction] / 100.0 });
                        }

                        if (data.Count > 0) Add("setCommanderReputationMajorFaction", data, time);
                        break;
                    }

                case "EngineerProgress":
                    {
                        var data = new JArray();
                        var list = e["Engineers"] as JArray ?? new JArray(e);
                        foreach (var eng in list.OfType<JObject>())
                        {
                            if (eng["Engineer"] == null) continue;
                            var o = new JObject { ["engineerName"] = eng["Engineer"] };
                            if (eng["Rank"] != null) o["rankValue"] = eng["Rank"];
                            if (eng["Progress"] != null) o["rankStage"] = eng["Progress"];
                            data.Add(o);
                        }

                        if (data.Count > 0) Add("setCommanderRankEngineer", data, time);
                        break;
                    }

                case "Statistics":
                    {
                        var stats = (JObject)e.DeepClone();
                        stats.Remove("timestamp");
                        stats.Remove("event");
                        Add("setCommanderGameStatistics", stats, time);
                        break;
                    }

                case "Loadout":
                    {
                        var ship = new JObject
                        {
                            ["shipType"] = e["Ship"], ["shipGameID"] = e["ShipID"], ["shipName"] = e["ShipName"], ["shipIdent"] = e["ShipIdent"],
                            ["isCurrentShip"] = true, ["shipRebuyCost"] = e["Rebuy"]
                        };
                        if (e["HullValue"] != null) ship["shipHullValue"] = e["HullValue"];
                        if (e["ModulesValue"] != null) ship["shipModulesValue"] = e["ModulesValue"];
                        if (e["MaxJumpRange"] != null) ship["shipMaxJumpRange"] = e["MaxJumpRange"];
                        if (e["CargoCapacity"] != null) ship["shipCargoCapacity"] = e["CargoCapacity"];
                        Add("setCommanderShip", ship, time);
                        break;
                    }

                case "Location":
                    {
                        var data = new JObject { ["starsystemName"] = e["StarSystem"], ["starsystemCoords"] = e["StarPos"] };
                        if ((bool?)e["Docked"] == true)
                        {
                            data["stationName"] = e["StationName"];
                            data["marketID"] = e["MarketID"];
                        }
                        else if (Str(e["BodyType"]) == "Planet" && e["Latitude"] != null)
                        {
                            data["starsystemBodyName"] = e["Body"];
                            data["starsystemBodyCoords"] = new JArray(e["Latitude"], e["Longitude"]);
                        }

                        Add("setCommanderTravelLocation", data, time, true);
                        break;
                    }

                case "FSDJump":
                    {
                        var data = new JObject
                        {
                            ["starsystemName"] = e["StarSystem"], ["starsystemCoords"] = e["StarPos"], ["jumpDistance"] = e["JumpDist"]
                        };
                        if ((bool?)e["Taxi"] == true) data["isTaxiDropship"] = true;
                        else if (shipType != null)
                        {
                            data["shipType"] = shipType;
                            data["shipGameID"] = shipId;
                        }

                        Add("addCommanderTravelFSDJump", data, time, true, false);
                        break;
                    }

                case "CarrierJump":
                    if ((bool?)e["Docked"] != true) break;
                    Add("addCommanderTravelCarrierJump", new JObject
                    {
                        ["starsystemName"] = e["StarSystem"], ["starsystemCoords"] = e["StarPos"], ["stationName"] = e["StationName"], ["marketID"] = e["MarketID"],
                        ["shipType"] = shipType, ["shipGameID"] = shipId
                    }, time, true, false);
                    break;

                case "Docked":
                    {
                        var data = new JObject { ["starsystemName"] = e["StarSystem"], ["stationName"] = e["StationName"], ["marketID"] = e["MarketID"] };
                        if ((bool?)e["Taxi"] == true) data["isTaxiShuttle"] = true;
                        else if (shipType != null)
                        {
                            data["shipType"] = shipType;
                            data["shipGameID"] = shipId;
                        }

                        Add("addCommanderTravelDock", data, time, true, false);
                        QueueMaterials(time, false);
                        break;
                    }

                case "Touchdown":
                    if ((bool?)e["PlayerControlled"] == false || (bool?)e["OnPlanet"] == false || e["Body"] == null) break;
                    Add("addCommanderTravelLand", new JObject
                    {
                        ["starsystemName"] = e["StarSystem"], ["starsystemBodyName"] = e["Body"],
                        ["starsystemBodyCoords"] = new JArray(e["Latitude"], e["Longitude"]), ["shipType"] = shipType, ["shipGameID"] = shipId
                    }, time, false, false);
                    break;

                case "Shutdown":
                    QueueMaterials(time, true);
                    urgent = true;
                    break;
            }
        }

        private void QueueMaterials(DateTime time, bool force)
        {
            if (!force && (DateTime.UtcNow - lastMaterials).TotalMinutes < 10) return;
            var list = MaterialsProvider?.Invoke();
            if (list == null || list.Count == 0) return;
            lastMaterials = DateTime.UtcNow;
            Add("setCommanderInventoryMaterials", new JArray(list.OrderBy(m => m.Key).Select(m => new JObject { ["itemName"] = m.Key, ["itemCount"] = m.Value })), time);
        }

        /// <summary>Queues the latest known state (credits, ranks, reputation, engineers, ship, location, materials, statistics).</summary>
        public string SyncNow()
        {
            if (!HasKey) return "Add your Inara API key first.";
            if (!liveGame) return "Your latest journal is from Legacy or a beta: Inara only accepts live game data.";
            var before = QueueCount;
            foreach (var key in new[] { "LoadGame", "Rank", "Progress", "Reputation", "EngineerProgress", "Loadout", "Location", "Statistics" })
            {
                JObject e;
                lock (sync)
                {
                    if (!snapshot.TryGetValue(key, out e)) continue;
                }

                var name = Str(e["event"]);
                if (name == "FSDJump" || name == "CarrierJump") name = "Location"; // a state update, not a new jump
                Translate(e, name, DateTime.UtcNow);
            }

            QueueMaterials(DateTime.UtcNow, true);
            urgent = true;
            Raise();
            var added = QueueCount - before;
            return added > 0 ? $"{added} updates queued: they go out within a minute." : "Nothing new to send: Inara already has your latest data from this session.";
        }

        // ------------------------------------------------------------------ requests

        private JObject Header()
        {
            var header = new JObject
            {
                ["appName"] = AppName,
                ["appVersion"] = AppVersion,
                ["isBeingDeveloped"] = false,
                ["APIkey"] = ApiKey
            };
            if (!string.IsNullOrEmpty(CommanderName)) header["commanderName"] = CommanderName;
            if (!string.IsNullOrEmpty(FrontierId)) header["commanderFrontierID"] = FrontierId;
            return header;
        }

        /// <summary>Looks up a commander profile (your own when name is null). Waits for the next free request slot.</summary>
        public Task<JObject> LookupAsync(string name)
        {
            var tcs = new TaskCompletionSource<JObject>();
            if (!HasKey)
            {
                tcs.SetException(new InvalidOperationException("Add your Inara API key first."));
                return tcs.Task;
            }

            var request = new JObject
            {
                ["eventName"] = "getCommanderProfile",
                ["eventTimestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                ["eventData"] = new JObject { ["searchName"] = string.IsNullOrWhiteSpace(name) ? CommanderName ?? "" : name.Trim() }
            };
            lock (sync) lookups.Enqueue(new Pending { Request = request, Done = tcs });
            ThreadPool.QueueUserWorkItem(_ => Tick());
            return tcs.Task;
        }

        public TimeSpan NextSlot
        {
            get
            {
                var wait = lastRequest + MinInterval - DateTime.UtcNow;
                if (pausedUntil > DateTime.UtcNow) wait = pausedUntil - DateTime.UtcNow;
                return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
            }
        }

        private int busy;

        private void Tick(bool synchronous = false)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                if (!HasKey) return;
                if (DateTime.UtcNow - lastRequest < MinInterval) return;

                List<Pending> pendingLookups;
                List<JObject> events;
                lock (sync)
                {
                    pendingLookups = lookups.ToList();
                    lookups.Clear();
                    var sendEvents = queue.Count > 0 && settings.Upload && DateTime.UtcNow >= pausedUntil &&
                                     (urgent || (DateTime.UtcNow - oldestQueued).TotalMinutes >= 5);
                    events = sendEvents ? queue.Take(200).ToList() : new List<JObject>();
                }

                if (pendingLookups.Count == 0 && events.Count == 0) return;

                var batch = new JArray();
                foreach (var l in pendingLookups) batch.Add(l.Request);
                foreach (var e in events) batch.Add(e);
                var body = new JObject { ["header"] = Header(), ["events"] = batch };
                lastRequest = DateTime.UtcNow;

                JObject response;
                try
                {
                    using (var content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json"))
                    {
                        var task = http.PostAsync(Endpoint, content);
                        var r = task.GetAwaiter().GetResult();
                        response = JObject.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    }
                }
                catch (Exception ex)
                {
                    SetStatus("Couldn't reach Inara: " + ex.GetBaseException().Message + " (will retry)", true);
                    foreach (var l in pendingLookups) l.Done.TrySetException(new InvalidOperationException("Couldn't reach Inara: " + ex.GetBaseException().Message));
                    return;
                }

                var header = response["header"] as JObject;
                var status = (int?)header?["eventStatus"] ?? 0;
                if (status == 400 || status >= 500 || header == null)
                {
                    var text = Str(header?["eventStatusText"]) ?? "unknown error";
                    var hint = text.IndexOf("no access", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("application", StringComparison.OrdinalIgnoreCase) >= 0
                        ? $" Inara has not white-listed the app name \"{AppName}\" yet (see the Commander tab for how to request it)."
                        : text.IndexOf("key", StringComparison.OrdinalIgnoreCase) >= 0 ? " Check your API key." : "";
                    SetStatus("Inara refused the request: " + text + "." + hint + " Uploads paused for an hour.", true);
                    pausedUntil = DateTime.UtcNow.AddHours(1);
                    foreach (var l in pendingLookups) l.Done.TrySetException(new InvalidOperationException(text + "." + hint));
                    return;
                }

                InaraUser = Str(header["eventData"]?["userName"]) ?? InaraUser;
                var results = response["events"] as JArray ?? new JArray();
                for (var i = 0; i < pendingLookups.Count; i++) pendingLookups[i].Done.TrySetResult(i < results.Count ? (JObject)results[i] : new JObject());

                if (events.Count > 0)
                {
                    var errors = 0;
                    var firstError = "";
                    for (var i = 0; i < events.Count; i++)
                    {
                        var r = pendingLookups.Count + i < results.Count ? results[pendingLookups.Count + i] as JObject : null;
                        var s = (int?)r?["eventStatus"] ?? 200;
                        if (s == 400)
                        {
                            errors++;
                            if (firstError.Length == 0) firstError = (string)events[i]["eventName"] + ": " + Str(r["eventStatusText"]);
                        }
                    }

                    lock (sync)
                    {
                        foreach (var e in events) queue.Remove(e);
                        oldestQueued = queue.Count > 0 ? DateTime.UtcNow : DateTime.MaxValue;
                        urgent = false;
                    }

                    SentEvents += events.Count - errors;
                    LastSent = DateTime.Now;
                    SetStatus($"Connected{(InaraUser != null ? " as " + InaraUser : "")}: {events.Count - errors} updates sent at {DateTime.Now:t}" + (errors > 0 ? $", {errors} rejected ({firstError})" : "") + ".", errors > 0);
                }
                else
                {
                    SetStatus($"Connected{(InaraUser != null ? " as " + InaraUser : "")}." + (settings.Upload ? " Journal upload is on." : " Journal upload is off."), false);
                }
            }
            catch (Exception ex)
            {
                SetStatus("Inara error: " + ex.GetBaseException().Message, true);
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }
        }

        // ------------------------------------------------------------------ parsing

        public static InaraProfile ParseProfile(JObject result)
        {
            var status = (int?)result?["eventStatus"] ?? 0;
            var d = result?["eventData"] as JObject;
            if (d == null)
            {
                if (status == 204) return null;
                throw new InvalidOperationException(Str(result?["eventStatusText"]) ?? "No profile returned.");
            }

            var p = new InaraProfile
            {
                UserName = Str(d["userName"]),
                CommanderName = Str(d["commanderName"]) ?? Str(d["userName"]),
                Allegiance = Str(d["preferredAllegianceName"]),
                Power = Str(d["preferredPowerName"]),
                Role = Str(d["preferredGameRole"]),
                AvatarUrl = Str(d["avatarImageURL"]),
                InaraUrl = Str(d["inaraURL"]),
                Fetched = DateTime.Now
            };
            if (d["commanderRanksPilot"] is JArray ranksArray)
            {
                p.Ranks = ranksArray.OfType<JObject>().Select(r => new InaraRank { Name = Str(r["rankName"]), Value = (int?)r["rankValue"] ?? 0, Progress = (double?)r["rankProgress"] ?? 0 }).ToList();
            }

            if (d["commanderMainShip"] is JObject ship)
            {
                p.ShipType = Str(ship["shipType"]);
                p.ShipName = Str(ship["shipName"]);
                p.ShipIdent = Str(ship["shipIdent"]);
            }

            var squadron = d["commanderSquadron"] as JObject ?? d["commanderWing"] as JObject;
            if (squadron != null)
            {
                p.Squadron = Str(squadron["SquadronName"]) ?? Str(squadron["wingName"]);
                p.SquadronRank = Str(squadron["SquadronMemberRank"]) ?? Str(squadron["wingMemberRank"]);
                p.SquadronMembers = (int?)squadron["SquadronMembersCount"] ?? (int?)squadron["wingMembersCount"];
                p.SquadronUrl = Str(squadron["inaraURL"]);
            }

            if (d["otherNamesFound"] is JArray others) p.OtherNames = others.Select(o => Str(o)).Where(o => o != null).ToList();
            return p;
        }

        private static readonly Dictionary<string, string[]> RankNames = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["combat"] = new[] { "Harmless", "Mostly Harmless", "Novice", "Competent", "Expert", "Master", "Dangerous", "Deadly", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["trade"] = new[] { "Penniless", "Mostly Penniless", "Peddler", "Dealer", "Merchant", "Broker", "Entrepreneur", "Tycoon", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["exploration"] = new[] { "Aimless", "Mostly Aimless", "Scout", "Surveyor", "Trailblazer", "Pathfinder", "Ranger", "Pioneer", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["explore"] = new[] { "Aimless", "Mostly Aimless", "Scout", "Surveyor", "Trailblazer", "Pathfinder", "Ranger", "Pioneer", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["soldier"] = new[] { "Defenceless", "Mostly Defenceless", "Rookie", "Soldier", "Gunslinger", "Warrior", "Gladiator", "Deadeye", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["exobiologist"] = new[] { "Directionless", "Mostly Directionless", "Compiler", "Collector", "Cataloguer", "Taxonomist", "Ecologist", "Geneticist", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["cqc"] = new[] { "Helpless", "Mostly Helpless", "Amateur", "Semi Professional", "Professional", "Champion", "Hero", "Legend", "Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V" },
            ["federation"] = new[] { "None", "Recruit", "Cadet", "Midshipman", "Petty Officer", "Chief Petty Officer", "Warrant Officer", "Ensign", "Lieutenant", "Lieutenant Commander", "Post Commander", "Post Captain", "Rear Admiral", "Vice Admiral", "Admiral" },
            ["empire"] = new[] { "None", "Outsider", "Serf", "Master", "Squire", "Knight", "Lord", "Baron", "Viscount", "Count", "Earl", "Marquis", "Duke", "Prince", "King" }
        };

        public static string RankTitle(string category, int value) =>
            RankNames.TryGetValue(category ?? "", out var names) && value >= 0 && value < names.Length ? names[value] : "Rank " + value;
    }
}
