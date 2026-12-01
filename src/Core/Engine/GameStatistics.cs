using System;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// The game's own lifetime statistics (the journal's Statistics event, written at every game start): kills,
    /// distance travelled, profits, time played… The newest one from all journals, updated live.
    /// </summary>
    public class GameStatistics
    {
        private static GameStatistics instance;
        public static GameStatistics Instance => instance ?? (instance = new GameStatistics());

        public readonly object Sync = new object();
        public JObject Latest { get; private set; }
        public DateTime? Time { get; private set; }
        public bool Ready { get; private set; }
        public event Action Changed;

        private Func<string> folder;

        public void Start(Func<string> folder)
        {
            this.folder = folder;
            LiveJournal.Instance.JournalEvent += e =>
            {
                if ((string)e["event"] != "Statistics") return;
                if (Take(e)) Changed?.Invoke();
            };

            Scan();
        }

        public void Rescan()
        {
            if (folder == null) return;
            lock (Sync) Time = null;
            Scan();
        }

        private void Scan()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var f = folder() ?? NavRoute.DefaultJournalFolder;
                    if (Directory.Exists(f))
                    {
                        // newest file first; the last Statistics line in it wins
                        foreach (var file in new DirectoryInfo(f).GetFiles("Journal.*.log").OrderByDescending(x => x.LastWriteTimeUtc))
                        {
                            string found = null;
                            try
                            {
                                using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                                using (var reader = new StreamReader(stream))
                                {
                                    string line;
                                    while ((line = reader.ReadLine()) != null)
                                        if (line.IndexOf("\"event\":\"Statistics\"", StringComparison.Ordinal) >= 0) found = line;
                                }
                            }
                            catch
                            {
                                // locked
                            }

                            if (found == null) continue;
                            try
                            {
                                Take(JObject.Parse(found));
                            }
                            catch
                            {
                                // malformed
                            }

                            break;
                        }
                    }
                }
                catch
                {
                    // no journals
                }

                Ready = true;
                Changed?.Invoke();
            });
        }

        private bool Take(JObject e)
        {
            var ts = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            lock (Sync)
            {
                if (Time.HasValue && ts <= Time.Value) return false;
                Latest = e;
                Time = ts;
                return true;
            }
        }

        public long Get(string section, string key)
        {
            lock (Sync)
            {
                var t = Latest?[section]?[key];
                if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float)) return 0;
                return (long)(double)t;
            }
        }
    }
}
