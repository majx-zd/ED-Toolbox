using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace EDEngineer.Outfitting.Engine
{
    public class ColonyEntry
    {
        public string Name { get; set; }
        public long Id64 { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public long Population { get; set; }
        /// <summary>Construction going on there now (Spansh is_being_colonised).</summary>
        public bool Building { get; set; }
        public string Faction { get; set; }
        public string Updated { get; set; }
        /// <summary>Claimed but no population yet (first station not finished).</summary>
        [JsonIgnore] public bool Claimed => Population <= 0;
    }

    /// <summary>
    /// Every player-colonised system in the galaxy (Spansh "is_colonised"), kept on disk (colony-atlas.json) and
    /// refreshed once a day. Spansh returns at most 10,000 hits per search, so the galaxy is read in distance shells
    /// around Sol, and a shell with too many colonies is split in two until each fits.
    /// </summary>
    public class ColonyAtlas
    {
        public static readonly ColonyAtlas Instance = new ColonyAtlas();
        private const int PageSize = 500;
        private const int SpanshWindow = 10_000;
        private static readonly double[] Sol = { 0, 0, 0 };
        private readonly object gate = new object();
        private List<ColonyEntry> list = new List<ColonyEntry>();
        private bool loadedFromDisk;
        private Task running;

        public event Action Changed;
        public DateTime? FetchedUtc { get; private set; }
        public bool Loading => running != null && !running.IsCompleted;
        public string Status { get; private set; } = "";
        public int Version { get; private set; }

        private static string FilePath => Path.Combine(BuildStore.Folder, "colony-atlas.json");

        private class Saved
        {
            public DateTime FetchedUtc { get; set; }
            public List<ColonyEntry> Systems { get; set; }
        }

        public List<ColonyEntry> All()
        {
            LoadFromDisk();
            lock (gate) return list;
        }

        public bool IsStale => FetchedUtc == null || DateTime.UtcNow - FetchedUtc.Value > TimeSpan.FromHours(24);

        private void LoadFromDisk()
        {
            if (loadedFromDisk) return;
            loadedFromDisk = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                var saved = JsonConvert.DeserializeObject<Saved>(File.ReadAllText(FilePath));
                if (saved?.Systems == null) return;
                lock (gate) list = saved.Systems;
                FetchedUtc = saved.FetchedUtc;
                Version++;
                Status = $"{saved.Systems.Count:N0} player colonies, from Spansh {Age(saved.FetchedUtc)}";
            }
            catch
            {
                // corrupt cache: fetch again
            }
        }

        public static string Age(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            if (d.TotalMinutes < 2) return "just now";
            if (d.TotalHours < 1) return $"{d.TotalMinutes:0} minutes ago";
            if (d.TotalHours < 36) return $"{d.TotalHours:0} hours ago";
            return $"{d.TotalDays:0} days ago";
        }

        /// <summary>Fetches every colony again unless a fetch is running (or the copy on disk is fresh and force is false).</summary>
        public Task RefreshAsync(bool force)
        {
            LoadFromDisk();
            if (Loading) return running;
            if (!force && !IsStale && list.Count > 0) return Task.CompletedTask;
            running = Task.Run(FetchAll);
            return running;
        }

        private async Task FetchAll()
        {
            var found = new Dictionary<long, ColonyEntry>();
            var requests = 0;
            var published = 0;
            void Report()
            {
                if (found.Count - published >= 2000)
                {
                    // show what's in so far while the rest loads
                    published = found.Count;
                    var partial = found.Values.ToList();
                    lock (gate) list = partial;
                    Version++;
                }

                Status = $"Loading every player colony from Spansh… {found.Count:N0} so far";
                Changed?.Invoke();
            }

            async Task Shell(double min, double max, int depth)
            {
                var (first, total) = await Spansh.ColonisedShellPageAsync(Sol, min, max, 0, PageSize, CancellationToken.None).ConfigureAwait(false);
                requests++;
                if (total >= SpanshWindow && max - min > 1 && depth < 16)
                {
                    var mid = (min + max) / 2;
                    await Shell(min, mid, depth + 1).ConfigureAwait(false);
                    await Shell(mid, max, depth + 1).ConfigureAwait(false);
                    return;
                }

                Add(first);
                Report();
                var got = first.Count;
                for (var page = 1; got < Math.Min(total, SpanshWindow) && first.Count == PageSize; page++)
                {
                    var (rows, _) = await Spansh.ColonisedShellPageAsync(Sol, min, max, page, PageSize, CancellationToken.None).ConfigureAwait(false);
                    requests++;
                    if (rows.Count == 0) break;
                    Add(rows);
                    got += rows.Count;
                    Report();
                    if (rows.Count < PageSize) break;
                }
            }

            void Add(IEnumerable<NearSystem> rows)
            {
                foreach (var s in rows.Where(s => s.Coords != null))
                    found[s.Id64] = new ColonyEntry { Name = s.Name, Id64 = s.Id64, X = s.Coords[0], Y = s.Coords[1], Z = s.Coords[2], Population = s.Population, Building = s.IsBeingColonised, Faction = s.Faction, Updated = s.Updated };
            }

            try
            {
                Report();
                // the bubble is dense, the rest thin: start with a few shells and let Shell split the crowded ones
                foreach (var (min, max) in new[] { (0.0, 150.0), (150.0, 300.0), (300.0, 600.0), (600.0, 1500.0), (1500.0, 70000.0) })
                    await Shell(min, max, 0).ConfigureAwait(false);
                var systems = found.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
                lock (gate) list = systems;
                FetchedUtc = DateTime.UtcNow;
                Version++;
                Status = $"{systems.Count:N0} player colonies, from Spansh just now";
                try
                {
                    File.WriteAllText(FilePath, JsonConvert.SerializeObject(new Saved { FetchedUtc = FetchedUtc.Value, Systems = systems }));
                }
                catch
                {
                    // read-only folder: keep in memory
                }
            }
            catch (Exception ex)
            {
                Status = (list.Count > 0 ? $"{list.Count:N0} player colonies from the last load. " : "") + "Couldn't reach Spansh: " + ex.GetBaseException().Message;
            }

            Changed?.Invoke();
        }
    }
}
