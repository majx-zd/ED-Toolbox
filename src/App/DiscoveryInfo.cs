using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// "Who was here first": the commander EDSM has as the first to report the system / a body, plus what your own
    /// journals say (bodies you discovered, and for the system you're in, which bodies were never mapped or walked on).
    /// Frontier doesn't publish who first mapped a body or first set foot on it; the journal only says whether
    /// somebody did, so those show as yes / no.
    /// </summary>
    public static class DiscoveryInfo
    {
        private static readonly Dictionary<string, Task<List<EdsmDiscovery.Discovery>>> pending = new Dictionary<string, Task<List<EdsmDiscovery.Discovery>>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, List<EdsmDiscovery.Discovery>> done = new Dictionary<string, List<EdsmDiscovery.Discovery>>(StringComparer.OrdinalIgnoreCase);

        public static List<EdsmDiscovery.Discovery> Cached(string system)
        {
            if (string.IsNullOrEmpty(system)) return null;
            lock (done) return done.TryGetValue(system, out var l) ? l : null;
        }

        /// <summary>One EDSM request per system per run, shared by everyone asking at the same time.</summary>
        public static Task<List<EdsmDiscovery.Discovery>> GetAsync(string system)
        {
            lock (pending)
            {
                if (pending.TryGetValue(system, out var t) && !t.IsFaulted && !t.IsCanceled) return t;
                t = Fetch(system);
                pending[system] = t;
                return t;
            }
        }

        private static async Task<List<EdsmDiscovery.Discovery>> Fetch(string system)
        {
            var list = await EdsmDiscovery.BodiesAsync(system, CancellationToken.None).ConfigureAwait(false);
            lock (done) done[system] = list;
            return list;
        }

        /// <summary>The system's discoverer: whoever reported the main star (or else the earliest report).</summary>
        public static EdsmDiscovery.Discovery SystemDiscoverer(List<EdsmDiscovery.Discovery> list)
        {
            if (list == null || list.Count == 0) return null;
            return list.FirstOrDefault(d => d.MainStar && !string.IsNullOrEmpty(d.Commander)) ??
                   list.Where(d => !string.IsNullOrEmpty(d.Commander)).OrderBy(d => d.Date ?? DateTime.MaxValue).FirstOrDefault();
        }

        public static EdsmDiscovery.Discovery ForBody(List<EdsmDiscovery.Discovery> list, LayoutBody b) =>
            list?.FirstOrDefault(d => b.BodyId >= 0 && d.BodyId == b.BodyId && d.BodyId.HasValue) ??
            list?.FirstOrDefault(d => string.Equals(d.Body, b.Name, StringComparison.OrdinalIgnoreCase));

        private static string When(DateTime? d) => d.HasValue ? d.Value.ToLocalTime().ToString("d MMM yyyy") : null;

        /// <summary>Short text for a list row: "discovered by CMDR X (2019)".</summary>
        public static string ShortLine(List<EdsmDiscovery.Discovery> list)
        {
            if (list == null) return null;
            var d = SystemDiscoverer(list);
            if (d == null) return list.Count == 0 ? "not on EDSM" : null;
            return "discovered by CMDR " + d.Commander + (d.Date.HasValue ? $" ({d.Date.Value.Year})" : "");
        }

        private static Control Row(string key, string value, IBrush brush = null) =>
            string.IsNullOrEmpty(value) ? null : Cols("120,*", 8, T(key, 12, Look.Dim, FontWeight.Normal, false), T(value, 12, brush ?? Look.Text, FontWeight.Medium));

        private static void Add(StackPanel p, Control c)
        {
            if (c != null) p.Children.Add(c);
        }

        /// <summary>
        /// Adds a "Discovery" block for a system to <paramref name="p"/>: journal facts right away, EDSM's names when they
        /// arrive. <paramref name="stillShown"/> stops a late answer landing in a panel that shows something else now.
        /// </summary>
        public static void FillSystem(StackPanel p, string system, long address, Func<bool> stillShown = null)
        {
            if (string.IsNullOrEmpty(system)) return;
            var box = new StackPanel { Spacing = 4 };
            p.Children.Add(new Border { Margin = new Thickness(0, 6, 0, 0), Child = H("Discovery", 13) });
            p.Children.Add(box);
            Journal(box, system, address);
            var edsm = new StackPanel { Spacing = 4 };
            box.Children.Insert(0, edsm);
            var cached = Cached(system);
            if (cached != null)
            {
                Edsm(edsm, cached);
                return;
            }

            edsm.Children.Add(Kit.Dim("Asking EDSM who discovered it…", 11.5));
            Load(edsm, system, stillShown);
        }

        private static async void Load(StackPanel edsm, string system, Func<bool> stillShown)
        {
            try
            {
                var list = await GetAsync(system);
                if (stillShown != null && !stillShown()) return;
                edsm.Children.Clear();
                Edsm(edsm, list);
            }
            catch (Exception ex)
            {
                if (stillShown != null && !stillShown()) return;
                edsm.Children.Clear();
                edsm.Children.Add(Kit.Dim("EDSM couldn't be reached: " + ex.GetBaseException().Message, 11.5));
            }
        }

        private static void Edsm(StackPanel p, List<EdsmDiscovery.Discovery> list)
        {
            var first = SystemDiscoverer(list);
            if (first == null)
            {
                p.Children.Add(list.Count == 0
                    ? Good("Not on EDSM: possibly undiscovered")
                    : (Control)Kit.Dim($"EDSM knows {list.Count} bodies but no discoverer names.", 11.5));
                return;
            }

            Add(p, Row("First discovered", "CMDR " + first.Commander + (first.Date.HasValue ? " · " + When(first.Date) : ""), Look.AccentText));
            var named = list.Where(d => !string.IsNullOrEmpty(d.Commander)).ToList();
            var others = named.GroupBy(d => d.Commander, StringComparer.OrdinalIgnoreCase).Where(g => !string.Equals(g.Key, first.Commander, StringComparison.OrdinalIgnoreCase))
                              .OrderByDescending(g => g.Count()).Take(3).Select(g => $"CMDR {g.Key} ({g.Count()})").ToList();
            Add(p, Row("Bodies reported", $"{named.Count} of {list.Count} with a name" + (others.Count > 0 ? " · also " + string.Join(", ", others) : "")));
            p.Children.Add(Kit.Dim("Names come from EDSM: the first commander who uploaded it there (usually the discoverer).", 10.5));
        }

        /// <summary>What your own journals know about firsts here.</summary>
        private static void Journal(StackPanel p, string system, long address)
        {
            var rec = VisitedDb.Instance.Get(address, system);
            if (rec != null && rec.FirstDiscovered.Count > 0)
                Add(p, Row("You", $"first discovered {rec.FirstDiscovered.Count} bod{(rec.FirstDiscovered.Count == 1 ? "y" : "ies")} here", Look.Good));

            var lj = LiveJournal.Instance;
            List<ExploredBody> bodies = null;
            lock (lj.Sync)
            {
                var s = lj.System;
                if (s != null && (address != 0 && s.Address == address || string.Equals(s.Name, system, StringComparison.OrdinalIgnoreCase)))
                    bodies = s.Bodies.Values.Where(b => b.SubType != null).ToList();
            }

            if (bodies == null || bodies.Count == 0) return;
            var planets = bodies.Where(b => !b.IsStar).ToList();
            var undiscovered = bodies.Count(b => b.WasDiscovered == false);
            var unmapped = planets.Count(b => b.WasMapped == false);
            var landable = planets.Where(b => b.Landable).ToList();
            var noFeet = landable.Count(b => b.WasFootfalled == false);
            var feet = landable.Count(b => b.WasFootfalled == true);
            Add(p, Row("Discovered", undiscovered > 0 ? $"{undiscovered} of {bodies.Count} scanned bodies were undiscovered" : $"all {bodies.Count} scanned bodies were already discovered", undiscovered > 0 ? Look.Good : null));
            if (planets.Count > 0) Add(p, Row("Mapped", unmapped > 0 ? $"{unmapped} of {planets.Count} planets never mapped (first mapping)" : $"all {planets.Count} scanned planets already mapped", unmapped > 0 ? Look.Good : null));
            if (landable.Count > 0)
                Add(p, Row("Footfall", noFeet > 0 ? $"{noFeet} of {landable.Count} landable bodies never walked on (first footfall ×5)" : feet > 0 ? $"someone has already walked on all {feet} known" : "not known yet (scan them)", noFeet > 0 ? Look.Good : null));
            p.Children.Add(Kit.Dim("From your scans here. Frontier doesn't publish who mapped or walked on a body first, only whether someone did.", 10.5));
        }

        /// <summary>One line under a body's details: who reported it to EDSM, and the journal's firsts for it.</summary>
        public static void FillBody(StackPanel p, string system, LayoutBody b, Func<bool> stillShown = null)
        {
            if (string.IsNullOrEmpty(system) || b == null) return;
            var line = new StackPanel { Spacing = 3 };
            p.Children.Add(line);
            ExploredBody mine = null;
            var lj = LiveJournal.Instance;
            lock (lj.Sync)
            {
                if (string.Equals(lj.System?.Name, system, StringComparison.OrdinalIgnoreCase))
                    mine = lj.System.Bodies.Values.FirstOrDefault(x => x.BodyId == b.BodyId || string.Equals(x.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }

            if (mine != null)
            {
                var firsts = new List<string>();
                if (mine.WasDiscovered == false) firsts.Add("first discovery");
                if (!mine.IsStar && mine.WasMapped == false) firsts.Add("first mapping");
                if (mine.WasFootfalled == false) firsts.Add("first footfall");
                var taken = new List<string>();
                if (mine.WasDiscovered == true) taken.Add("discovered");
                if (!mine.IsStar && mine.WasMapped == true) taken.Add("mapped");
                if (mine.WasFootfalled == true) taken.Add("walked on");
                if (firsts.Count > 0) line.Children.Add(Good("Available: " + string.Join(", ", firsts)));
                if (taken.Count > 0) line.Children.Add(Kit.Dim("Already " + string.Join(", ", taken) + " by someone", 11.5));
            }

            void Show(List<EdsmDiscovery.Discovery> list)
            {
                var d = ForBody(list, b);
                if (d != null && !string.IsNullOrEmpty(d.Commander))
                    line.Children.Insert(0, Row("Discovered by", "CMDR " + d.Commander + (d.Date.HasValue ? " · " + When(d.Date) : "") + " (EDSM)", Look.AccentText));
                else if (list.Count == 0 && mine == null) line.Children.Insert(0, Kit.Dim("Not on EDSM", 11.5));
            }

            var cached = Cached(system);
            if (cached != null)
            {
                Show(cached);
                return;
            }

            _ = BodyLater(system, stillShown, Show);
        }

        private static async Task BodyLater(string system, Func<bool> stillShown, Action<List<EdsmDiscovery.Discovery>> show)
        {
            try
            {
                var list = await GetAsync(system);
                if (stillShown == null || stillShown()) show(list);
            }
            catch
            {
                // EDSM offline: the journal part is already shown
            }
        }
    }
}
