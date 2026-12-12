using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>A surface mining spot: where the Rhino stood while it refined (or where you marked it).</summary>
    public class DepositSpot
    {
        public string System { get; set; }
        public string Body { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public DateTime Time { get; set; }
        public DateTime LastUsed { get; set; }
        /// <summary>True when you marked it yourself (button / hotkey), false when it was marked by refining there.</summary>
        public bool Manual { get; set; }
        /// <summary>Tons refined here, per commodity.</summary>
        public Dictionary<string, int> Refined { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>How many refine positions went into Lat/Lon (they are averaged).</summary>
        public int Samples { get; set; }

        [JsonIgnore] public int RefinedTotal => Refined?.Values.Sum() ?? 0;

        [JsonIgnore]
        public string Summary => Refined == null || Refined.Count == 0 ? (Manual ? "marked by you" : "")
            : string.Join(", ", Refined.OrderByDescending(k => k.Value).Select(k => $"{k.Value} t {k.Key}"));
    }

    /// <summary>
    /// Rhino surface mining spots and where your ship is parked, per body.
    ///
    /// The game never writes where a deposit is (not in the journal, not in Status.json), so a spot is known only once
    /// you refined something there in the SRV (the Rhino's position from Status.json at that moment is saved) or you
    /// marked it yourself. Saved in deposits.json next to the other ED Toolbox data.
    /// </summary>
    public class SurfaceDeposits
    {
        public static SurfaceDeposits Instance { get; } = new SurfaceDeposits();

        /// <summary>Refining within this many metres of a known spot counts as the same deposit.</summary>
        public const double MergeMetres = 20;

        private readonly object sync = new object();
        private List<DepositSpot> spots;
        private DepositSpot ship;

        public event Action Changed;

        private static string FilePath => Path.Combine(BuildStore.Folder, "deposits.json");

        private class Saved
        {
            public List<DepositSpot> Spots { get; set; }
            public DepositSpot Ship { get; set; }
        }

        private void Load()
        {
            if (spots != null) return;
            spots = new List<DepositSpot>();
            try
            {
                if (!File.Exists(FilePath)) return;
                var s = JsonConvert.DeserializeObject<Saved>(File.ReadAllText(FilePath));
                spots = s?.Spots ?? new List<DepositSpot>();
                ship = s?.Ship;
            }
            catch
            {
                spots = new List<DepositSpot>();
            }
        }

        private void Save()
        {
            string json;
            lock (sync) json = JsonConvert.SerializeObject(new Saved { Spots = spots, Ship = ship }, Formatting.Indented);
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllText(FilePath, json);
                }
                catch
                {
                    // best effort
                }
            });
            try
            {
                Changed?.Invoke();
            }
            catch
            {
                // listeners must not break the journal reader
            }
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Spots on a body, newest first.</summary>
        public List<DepositSpot> On(string body)
        {
            lock (sync)
            {
                Load();
                return body == null ? new List<DepositSpot>() : spots.Where(s => Same(s.Body, body)).OrderByDescending(s => s.LastUsed).ToList();
            }
        }

        public List<DepositSpot> All()
        {
            lock (sync)
            {
                Load();
                return spots.OrderByDescending(s => s.LastUsed).ToList();
            }
        }

        /// <summary>Where the ship was when you launched the SRV (or touched down), if it's on this body.</summary>
        public DepositSpot ShipOn(string body)
        {
            lock (sync)
            {
                Load();
                return ship != null && body != null && Same(ship.Body, body) ? ship : null;
            }
        }

        public void SetShip(string system, string body, double lat, double lon)
        {
            if (body == null) return;
            lock (sync)
            {
                Load();
                ship = new DepositSpot { System = system, Body = body, Lat = lat, Lon = lon, Time = DateTime.Now, LastUsed = DateTime.Now, Manual = true };
            }

            Save();
        }

        private DepositSpot Nearest(string body, double lat, double lon, double radius, out double metres)
        {
            metres = double.MaxValue;
            DepositSpot best = null;
            foreach (var s in spots.Where(s => Same(s.Body, body)))
            {
                var d = LiveJournal.Distance(lat, lon, s.Lat, s.Lon, radius);
                if (d < metres)
                {
                    metres = d;
                    best = s;
                }
            }

            return best;
        }

        /// <summary>One ton refined in the SRV at this position: add it to the spot it belongs to, or start a new spot.</summary>
        public void Refined(string system, string body, double lat, double lon, double radius, string commodity)
        {
            if (body == null || radius <= 0) return;
            lock (sync)
            {
                Load();
                var s = Nearest(body, lat, lon, radius, out var d);
                if (s == null || d > MergeMetres)
                {
                    s = new DepositSpot { System = system, Body = body, Lat = lat, Lon = lon, Time = DateTime.Now };
                    spots.Add(s);
                }
                else if (!s.Manual || s.Samples > 0)
                {
                    // the centre of where you actually refined: running average of the positions
                    var n = s.Samples + 1;
                    var dLon = lon - s.Lon;
                    if (dLon > 180) dLon -= 360;
                    if (dLon < -180) dLon += 360;
                    s.Lat += (lat - s.Lat) / n;
                    s.Lon += dLon / n;
                }
                else
                {
                    // a spot you marked yourself: the first refine there sets it to where the Rhino really mined
                    s.Lat = lat;
                    s.Lon = lon;
                }

                s.Samples++;
                s.LastUsed = DateTime.Now;
                if (!string.IsNullOrEmpty(commodity)) s.Refined[commodity] = (s.Refined.TryGetValue(commodity, out var c) ? c : 0) + 1;
            }

            Save();
        }

        /// <summary>Marks the deposit under you now. A spot already within a few metres is reused instead.</summary>
        public DepositSpot Mark(string system, string body, double lat, double lon, double radius)
        {
            if (body == null) return null;
            DepositSpot s;
            lock (sync)
            {
                Load();
                var d = double.MaxValue;
                s = radius > 0 ? Nearest(body, lat, lon, radius, out d) : null;
                if (s == null || d > 5)
                {
                    s = new DepositSpot { System = system, Body = body, Lat = lat, Lon = lon, Time = DateTime.Now, Manual = true };
                    spots.Add(s);
                }

                s.LastUsed = DateTime.Now;
            }

            Save();
            return s;
        }

        public void Remove(DepositSpot s)
        {
            lock (sync)
            {
                Load();
                spots.Remove(s);
            }

            Save();
        }

        public void ClearBody(string body)
        {
            lock (sync)
            {
                Load();
                spots.RemoveAll(s => Same(s.Body, body));
            }

            Save();
        }
    }
}
