using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>Where a commander's ship is: system, and inside it the station, body or spot on the surface.</summary>
    public class ShipPosition
    {
        public string Commander;
        public string System;
        public long Address;
        public double[] StarPos;
        public string Body;
        public string Station;
        public double? Lat, Lon, Alt;
        public string Ship;
        public string ShipName;
        /// <summary>Ship, SRV, On foot.</summary>
        public string Mode;
        public bool Docked, Landed, Supercruise;
        public DateTime Updated;
        /// <summary>You, Live, EDSM, Shared folder.</summary>
        public string Source;
        public bool IsMe;

        public string Where
        {
            get
            {
                if (Docked && !string.IsNullOrEmpty(Station)) return "docked at " + Station;
                if (!string.IsNullOrEmpty(Body) && Lat.HasValue && Lon.HasValue)
                    return (Landed ? "landed on " : Mode == "On foot" ? "on foot on " : Mode == "SRV" ? "in an SRV on " : "over ") + Body + $" ({Lat:0.00}, {Lon:0.00})";
                if (!string.IsNullOrEmpty(Body)) return "near " + Body;
                if (!string.IsNullOrEmpty(Station)) return "at " + Station;
                return Supercruise ? "in supercruise" : "in the system";
            }
        }

        public string Age
        {
            get
            {
                var s = (DateTime.UtcNow - Updated).TotalSeconds;
                if (s < 60) return "just now";
                if (s < 3600) return $"{s / 60:0} min ago";
                if (s < 86400 * 2) return $"{s / 3600:0} h ago";
                return $"{s / 86400:0} days ago";
            }
        }
    }

    /// <summary>
    /// Friends' ships (and yours) for the Galaxy map and the 3D system map. Three sources, newest wins:
    /// <list type="bullet">
    /// <item>Live: friends running ED Toolbox share their journal position in a group, end-to-end encrypted with the
    /// group code, through an ntfy relay (ntfy.sh by default, or your own server). Real time, down to the body and the
    /// spot on the surface.</item>
    /// <item>EDSM: the last position EDSM has for a commander (public profile, or their EDSM API key), every 90 s.</item>
    /// <item>The squadron shared folder (Squadron tab), if you use one.</item>
    /// </list>
    /// </summary>
    public class Friends
    {
        public static readonly Friends Instance = new Friends();
        public event Action Changed;

        public class Friend
        {
            public string Name;
            public string EdsmApiKey;
        }

        public class Settings
        {
            public List<Friend> List = new List<Friend>();
            public bool UseEdsm = true;
            public bool ShareLive;
            public string LiveCode;
            public string LiveServer = DefaultServer;
        }

        public const string DefaultServer = "https://ntfy.sh";
        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly HttpClient stream = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        private readonly Dictionary<string, ShipPosition> positions = new Dictionary<string, ShipPosition>(StringComparer.OrdinalIgnoreCase);
        private readonly object gate = new object();
        private readonly string instanceId = Guid.NewGuid().ToString("N").Substring(0, 10);
        private Settings settings = Read();
        private bool started;
        private CancellationTokenSource liveCts;
        private Timer edsmTimer, publishTimer;
        private string lastPublished;
        private DateTime lastPublish;
        private byte[] key;
        private string topic;

        static Friends()
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EDToolbox/2 (friends)");
            stream.DefaultRequestHeaders.UserAgent.ParseAdd("EDToolbox/2 (friends)");
        }

        // ------------------------------------------------------------------ settings

        private static string SettingsPath => Path.Combine(BuildStore.Folder, "friends.json");

        private static Settings Read()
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

        private void Write()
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

        public List<Friend> List
        {
            get
            {
                lock (gate) return settings.List.Select(f => new Friend { Name = f.Name, EdsmApiKey = f.EdsmApiKey }).ToList();
            }
        }

        public bool UseEdsm => settings.UseEdsm;
        public bool ShareLive => settings.ShareLive;
        public string LiveCode => settings.LiveCode;
        public string LiveServer => string.IsNullOrWhiteSpace(settings.LiveServer) ? DefaultServer : settings.LiveServer.Trim().TrimEnd('/');
        public string LiveStatus { get; private set; } = "off";
        public string EdsmStatus { get; private set; } = "";

        public void AddFriend(string name, string apiKey = null)
        {
            name = (name ?? "").Trim();
            if (name.StartsWith("CMDR ", StringComparison.OrdinalIgnoreCase)) name = name.Substring(5).Trim();
            if (name.Length == 0) return;
            lock (gate)
            {
                settings.List.RemoveAll(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                settings.List.Add(new Friend { Name = name, EdsmApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim() });
            }

            Write();
            Changed?.Invoke();
            _ = PollEdsmAsync();
        }

        public void RemoveFriend(string name)
        {
            lock (gate)
            {
                settings.List.RemoveAll(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                if (positions.TryGetValue(name, out var p) && p.Source == "EDSM") positions.Remove(name);
            }

            Write();
            Changed?.Invoke();
        }

        public void SetUseEdsm(bool on)
        {
            settings.UseEdsm = on;
            Write();
            if (on) _ = PollEdsmAsync();
            Changed?.Invoke();
        }

        /// <summary>Turns live sharing on or off with a group code (friends use the same code) and relay server.</summary>
        public void SetLive(bool on, string code, string server)
        {
            settings.ShareLive = on && !string.IsNullOrWhiteSpace(code);
            settings.LiveCode = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
            settings.LiveServer = string.IsNullOrWhiteSpace(server) ? DefaultServer : server.Trim().TrimEnd('/');
            Write();
            RestartLive();
            Changed?.Invoke();
        }

        /// <summary>A new random group code, easy to read out: 4 groups of 4.</summary>
        public static string NewCode()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var bytes = RandomNumberGenerator.GetBytes(16);
            var sb = new StringBuilder();
            for (var i = 0; i < 16; i++)
            {
                if (i > 0 && i % 4 == 0) sb.Append('-');
                sb.Append(alphabet[bytes[i] % alphabet.Length]);
            }

            return sb.ToString();
        }

        // ------------------------------------------------------------------ positions

        /// <summary>Your own position, from the journal and Status.json.</summary>
        public ShipPosition Me()
        {
            var lj = LiveJournal.Instance;
            var c = CommanderTracker.Instance;
            var me = new ShipPosition { IsMe = true, Source = "You", Updated = DateTime.UtcNow };
            lock (lj.Sync)
            {
                me.Commander = c.Name ?? lj.Commander;
                me.System = lj.System?.Name ?? c.System;
                me.Address = lj.System?.Address ?? 0;
                me.StarPos = lj.System?.StarPos;
                var st = lj.Status ?? new StatusInfo();
                me.Docked = (st.Flags & 0x01) != 0;
                me.Landed = st.Landed;
                me.Supercruise = (st.Flags & 0x10) != 0;
                me.Mode = st.OnFoot ? "On foot" : st.InSrv ? "SRV" : "Ship";
                me.Body = st.BodyName ?? lj.CurrentBody;
                if (st.HasPosition)
                {
                    me.Lat = Math.Round(st.Latitude.Value, 4);
                    me.Lon = Math.Round(st.Longitude.Value, 4);
                    me.Alt = st.Altitude.HasValue ? Math.Round(st.Altitude.Value) : (double?)null;
                }
            }

            me.Station = me.Docked || lj.DockedMarket.HasValue ? c.Station : null;
            if (me.Station != null) me.Docked = true;
            me.Ship = c.Ship;
            me.ShipName = c.ShipName;
            if (me.StarPos == null) me.StarPos = Coordinates(me.System);
            return me;
        }

        /// <summary>Everyone's last known position (not you), newest first.</summary>
        public List<ShipPosition> Positions()
        {
            var list = new Dictionary<string, ShipPosition>(StringComparer.OrdinalIgnoreCase);
            lock (gate)
                foreach (var p in positions.Values)
                    list[p.Commander] = p;
            var myName = CommanderTracker.Instance.Name ?? LiveJournal.Instance.Commander;
            try
            {
                foreach (var m in SharedSync.Instance.Members())
                {
                    if (string.Equals(m.Commander, myName, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(m.System)) continue;
                    if (list.TryGetValue(m.Commander, out var have) && have.Updated >= m.Updated) continue;
                    list[m.Commander] = new ShipPosition
                    {
                        Commander = m.Commander, System = m.System, Station = m.Station, Docked = !string.IsNullOrEmpty(m.Station), Ship = m.Ship, ShipName = m.ShipName,
                        Updated = m.Updated, Source = "Shared folder", StarPos = Coordinates(m.System)
                    };
                }
            }
            catch
            {
                // no shared folder
            }

            foreach (var p in list.Values.Where(p => p.StarPos == null && !string.IsNullOrEmpty(p.System))) p.StarPos = Coordinates(p.System);
            return list.Values.Where(p => !string.Equals(p.Commander, myName, StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.Updated).ToList();
        }

        private readonly HashSet<string> asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Coordinates from your history or the EDSM cache; otherwise fetched once in the background.</summary>
        private double[] Coordinates(string system)
        {
            if (string.IsNullOrWhiteSpace(system)) return null;
            var c = Edsm.CachedCoordinates(system);
            if (c != null) return c;
            try
            {
                c = VisitedDb.Instance.All().FirstOrDefault(r => r.Pos != null && string.Equals(r.Name, system, StringComparison.OrdinalIgnoreCase))?.Pos;
                if (c != null) return c;
            }
            catch
            {
                // index not ready
            }

            lock (asked)
                if (!asked.Add(system)) return null;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (await EdsmDiscovery.CoordinatesAsync(system, CancellationToken.None).ConfigureAwait(false) != null) Changed?.Invoke();
                }
                catch
                {
                    // offline
                }
            });
            return null;
        }

        private void Put(ShipPosition p)
        {
            if (p == null || string.IsNullOrEmpty(p.Commander)) return;
            lock (gate)
            {
                if (positions.TryGetValue(p.Commander, out var have) && have.Updated > p.Updated) return;
                positions[p.Commander] = p;
            }

            Changed?.Invoke();
        }

        // ------------------------------------------------------------------ start

        public void Start()
        {
            if (started) return;
            started = true;
            edsmTimer = new Timer(_ => _ = PollEdsmAsync(), null, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(90));
            publishTimer = new Timer(_ => Publish(false), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(10));
            LiveJournal.Instance.Changed += () => Publish(false);
            RestartLive();
        }

        // ------------------------------------------------------------------ EDSM

        private int polling;

        public async Task PollEdsmAsync()
        {
            if (!settings.UseEdsm || Interlocked.Exchange(ref polling, 1) == 1) return;
            try
            {
                var errors = 0;
                var found = 0;
                foreach (var f in List)
                {
                    lock (gate)
                        if (positions.TryGetValue(f.Name, out var have) && have.Source == "Live" && DateTime.UtcNow - have.Updated < TimeSpan.FromMinutes(3))
                            continue;
                    try
                    {
                        var url = "https://www.edsm.net/api-logs-v1/get-position?showCoordinates=1&commanderName=" + Uri.EscapeDataString(f.Name) +
                                  (string.IsNullOrEmpty(f.EdsmApiKey) ? "" : "&apiKey=" + Uri.EscapeDataString(f.EdsmApiKey));
                        var p = ParseEdsm(f.Name, await http.GetStringAsync(url).ConfigureAwait(false));
                        if (p != null)
                        {
                            found++;
                            Put(p);
                        }
                    }
                    catch
                    {
                        errors++;
                    }
                }

                EdsmStatus = errors > 0 ? $"EDSM: {found} found, {errors} couldn't be reached" : found > 0 ? $"EDSM: {found} found, {DateTime.Now:HH:mm}" : "";
            }
            finally
            {
                polling = 0;
            }
        }

        /// <summary>EDSM api-logs-v1/get-position: msgnum 100 = OK with system, coordinates, isDocked, station, shipType, date (UTC).</summary>
        public static ShipPosition ParseEdsm(string name, string json)
        {
            if (!(JToken.Parse(json) is JObject o)) return null;
            if ((int?)o["msgnum"] != 100 || string.IsNullOrEmpty((string)o["system"])) return null;
            var p = new ShipPosition { Commander = name, System = (string)o["system"], Source = "EDSM", Mode = "Ship" };
            if (o["systemId64"] != null && long.TryParse((string)o["systemId64"], out var id)) p.Address = id;
            if (o["coordinates"] is JObject c && c["x"] != null) p.StarPos = new[] { (double)c["x"], (double)c["y"], (double)c["z"] };
            if (p.StarPos != null) Edsm.Remember(p.System, p.StarPos);
            p.Docked = (bool?)o["isDocked"] == true;
            p.Station = (string)o["station"];
            if (string.IsNullOrEmpty(p.Station)) p.Docked = false;
            p.Ship = (string)o["shipType"];
            var date = (string)o["dateDocked"] != null && p.Docked ? (string)o["dateDocked"] : (string)o["date"];
            p.Updated = DateTime.TryParse(date, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d : DateTime.UtcNow;
            return p;
        }

        // ------------------------------------------------------------------ live (ntfy relay, AES-GCM with the group code)

        private void RestartLive()
        {
            liveCts?.Cancel();
            liveCts = null;
            lastPublished = null;
            if (!settings.ShareLive || string.IsNullOrWhiteSpace(settings.LiveCode))
            {
                LiveStatus = "off";
                return;
            }

            var code = Normalize(settings.LiveCode);
            key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes("ED Toolbox live v1"), 120_000, HashAlgorithmName.SHA256, 32);
            topic = "edtb_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("topic|" + code))).Substring(0, 24).ToLowerInvariant();
            var cts = liveCts = new CancellationTokenSource();
            LiveStatus = "connecting…";
            _ = Task.Run(() => Listen(cts.Token));
            Publish(true);
        }

        private static string Normalize(string code) => new string((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

        public static string Encrypt(byte[] key, string text)
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var plain = Encoding.UTF8.GetBytes(text);
            var cipher = new byte[plain.Length];
            var tag = new byte[16];
            using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag);
            return "edtb1:" + Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
        }

        public static string Decrypt(byte[] key, string message)
        {
            if (message == null || !message.StartsWith("edtb1:")) return null;
            var all = Convert.FromBase64String(message.Substring(6));
            if (all.Length < 28) return null;
            var plain = new byte[all.Length - 28];
            using (var aes = new AesGcm(key, 16)) aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
            return Encoding.UTF8.GetString(plain);
        }

        private class Wire
        {
            public string From;
            public ShipPosition Pos;
        }

        /// <summary>Sends your position when it changed (at most every 15 s), and every 5 minutes so friends know you're online.</summary>
        private void Publish(bool force)
        {
            if (!settings.ShareLive || liveCts == null || key == null) return;
            ShipPosition me;
            try
            {
                me = Me();
            }
            catch
            {
                return;
            }

            if (string.IsNullOrEmpty(me.Commander) || string.IsNullOrEmpty(me.System)) return;
            me.IsMe = false;
            me.Source = "Live";
            var sig = JsonConvert.SerializeObject(new { me.System, me.Body, me.Station, me.Docked, me.Landed, me.Supercruise, me.Mode, me.Ship, Lat = me.Lat.HasValue ? Math.Round(me.Lat.Value, 2) : (double?)null, Lon = me.Lon.HasValue ? Math.Round(me.Lon.Value, 2) : (double?)null });
            var since = DateTime.UtcNow - lastPublish;
            if (!force && sig == lastPublished && since < TimeSpan.FromMinutes(5)) return;
            if (!force && since < TimeSpan.FromSeconds(15)) return;
            lastPublished = sig;
            lastPublish = DateTime.UtcNow;
            var body = Encrypt(key, JsonConvert.SerializeObject(new Wire { From = instanceId, Pos = me }));
            var url = LiveServer + "/" + topic;
            _ = Task.Run(async () =>
            {
                try
                {
                    using (var resp = await http.PostAsync(url, new StringContent(body, Encoding.UTF8, "text/plain")).ConfigureAwait(false))
                        if (!resp.IsSuccessStatusCode) LiveStatus = $"relay said {(int)resp.StatusCode} {resp.ReasonPhrase}";
                }
                catch (Exception ex)
                {
                    LiveStatus = "can't reach the relay: " + ex.GetBaseException().Message;
                }
            });
        }

        private async Task Listen(CancellationToken token)
        {
            var since = "30m";
            var wait = 2;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using (var req = new HttpRequestMessage(HttpMethod.Get, $"{LiveServer}/{topic}/json?since={since}"))
                    using (var resp = await stream.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    {
                        resp.EnsureSuccessStatusCode();
                        LiveStatus = "connected";
                        Changed?.Invoke();
                        wait = 2;
                        using (var s = await resp.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
                        using (var reader = new StreamReader(s))
                        {
                            while (!token.IsCancellationRequested)
                            {
                                var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                                if (line == null) break;
                                if (line.Length == 0) continue;
                                var o = JObject.Parse(line);
                                if ((string)o["event"] != "message") continue;
                                since = (string)o["id"] ?? since;
                                Receive((string)o["message"]);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    LiveStatus = "reconnecting (" + ex.GetBaseException().Message + ")";
                    Changed?.Invoke();
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(wait), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                wait = Math.Min(60, wait * 2);
            }
        }

        private void Receive(string message)
        {
            try
            {
                var text = Decrypt(key, message);
                if (text == null) return;
                var w = JsonConvert.DeserializeObject<Wire>(text);
                if (w?.Pos == null || w.From == instanceId) return;
                w.Pos.Source = "Live";
                w.Pos.IsMe = false;
                if (w.Pos.Updated > DateTime.UtcNow.AddMinutes(1)) w.Pos.Updated = DateTime.UtcNow;
                if (w.Pos.StarPos != null && w.Pos.System != null) Edsm.Remember(w.Pos.System, w.Pos.StarPos);
                Put(w.Pos);
            }
            catch
            {
                // another group's message with a different code, or garbage
            }
        }
    }
}
