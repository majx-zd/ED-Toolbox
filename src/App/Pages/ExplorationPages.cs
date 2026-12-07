using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    public static class ExplorationPages
    {
        public static Page Group() => new GroupPage("Exploration", new List<(string, string, Func<Page>)>
        {
            ("system", "This system", () => new SystemPage()),
            ("survey", "Route survey", () => new SurveyPage()),
            ("nearby", "Nearby", () => new NearbyPage()),
            ("bookmarks", "Bookmarks", () => new BookmarksPage()),
            ("places", "Places", () => new PlacesPage()),
            ("riches", "Road to Riches", () => new RichesPage())
        });
    }

    /// <summary>The system you're in: scan progress, values, discoveries, history and the body tree from your own scans.</summary>
    public class SystemPage : Page
    {
        private readonly TextBlock fss = Big("—"), value = Big("—"), firsts = Big("—"), bio = Big("—");
        private readonly TextBlock fssNote = Kit.Dim(""), valueNote = Kit.Dim(""), firstsNote = Kit.Dim(""), bioNote = Kit.Dim("");
        private readonly HatchBar fssBar = new HatchBar { Height = 14, Margin = new Thickness(0, 4, 0, 0) };
        private readonly StackPanel history = new StackPanel { Spacing = 8 };
        private readonly StackPanel unsold = new StackPanel { Spacing = 8 };
        private readonly StackPanel marks = new StackPanel { Spacing = 8 };
        private string marksShown;
        private readonly SystemTree tree = new SystemTree();
        private readonly TextBlock treeStatus = Kit.Dim("", 11.5);
        private long shownAddress = -1;
        private int shownVersion;
        private bool spanshShown;
        private long autoSpanshFor, spanshFor;
        private bool spanshAuto;
        private string subtitle = "";

        public override string Title => "This system";
        public override string Subtitle => subtitle;

        public override Control Tools => Hz(8,
            Btn("Copy name", () => Copy(this, LiveJournal.Instance.System.Name ?? ""), BtnKind.Ghost),
            Btn("☆ Bookmark", BookmarkHere, BtnKind.Soft, "Mark this system (or one of its bodies) to come back to, with a note"),
            Btn("Spansh data", ShowSpansh, BtnKind.Soft, "Load what other players have scanned here (stations, settlements, all bodies)"),
            Btn("My scans", () =>
            {
                spanshShown = false;
                shownVersion = -1;
                Refresh();
            }, BtnKind.Soft));

        public SystemPage()
        {
            Border Tile(string label, TextBlock big, TextBlock note, Control extra = null) => Card(V(6, Kit.Dim(label, 12.5), big, note, extra), 18);
            var tiles = Cols("*,*,*,*", 16, Tile("Bodies discovered", fss, fssNote, fssBar), Tile("Estimated value", value, valueNote), Tile("First discoveries", firsts, firstsNote), Tile("Exobiology", bio, bioNote));
            tree.StatusChanged += s => treeStatus.Text = s;
            var treeCard = Card(V(12, Dock(treeStatus, H("Bodies")), tree));
            tree.Height = 560;
            var side = V(18, Card(V(10, CardHeader("History", "From all your journals"), history)), Card(V(10, CardHeader("Unsold data", "Sell at Universal Cartographics / Vista Genomics"), unsold)), Card(V(10, CardHeader("Bookmarks & discovery", "Your notes, and who was here first"), marks)));
            var grid = Cols("3*,*", 18, treeCard, side);
            grid.VerticalAlignment = VerticalAlignment.Top;
            ((Control)side).MinWidth = 300;
            Content = Scroll(V(18, OverlayManager.Controls(OverlayContent.ExploreId, "the next jump target (visited or new) and this system's scan status"), tiles, grid, new Border { Height = 8 }));
            Live(Refresh, f => LiveJournal.Instance.Changed += f, f => VisitedDb.Instance.Changed += f, f => SystemBookmarks.Instance.Changed += f);
        }

        private void BookmarkHere()
        {
            var lj = LiveJournal.Instance;
            string name;
            long id;
            SystemLayout l;
            lock (lj.Sync)
            {
                name = lj.System?.Name;
                id = lj.System?.Address ?? 0;
                l = lj.System?.ToLayout();
            }

            if (string.IsNullOrEmpty(name)) return;
            // the Spansh tree knows bodies you haven't scanned yet
            var spansh = tree.Layout;
            if (spansh != null && spansh.Id64 == id && spansh.Bodies.Count > (l?.Bodies.Count ?? 0)) l = spansh;
            _ = BookmarkDialog.Open(this, name, id, l);
        }

        /// <summary>Your bookmarks here and the discovery block; rebuilt only when the system or the bookmarks change.</summary>
        private void Marks(ExploredSystem sys)
        {
            var list = SystemBookmarks.Instance.ForSystem(sys.Address, sys.Name);
            var sig = sys.Address + "|" + string.Join(",", list.Select(b => b.Id + b.Updated.Ticks)) + "|" + sys.Bodies.Count;
            if (sig == marksShown) return;
            marksShown = sig;
            marks.Children.Clear();
            if (string.IsNullOrEmpty(sys.Name))
            {
                marks.Children.Add(Kit.Dim("Waiting for the game.", 12));
                return;
            }

            var notes = BookmarkDialog.NotesFor(sys.Name, sys.Address, tree.Layout, this);
            if (notes != null) marks.Children.Add(notes);
            else marks.Children.Add(Kit.Dim("Not bookmarked. \"☆ Bookmark\" marks it (or one body) with a note on why to come back.", 11.5));
            var addr = sys.Address;
            DiscoveryInfo.FillSystem(marks, sys.Name, sys.Address, () => LiveJournal.Instance.System?.Address == addr);
        }

        private async void ShowSpansh()
        {
            var s = LiveJournal.Instance.System;
            if (s.Address == 0) return;
            spanshShown = true;
            spanshAuto = false;
            spanshFor = s.Address;
            await tree.LoadAsync(s.Address, s.Name);
        }

        private new void Refresh()
        {
            var lj = LiveJournal.Instance;
            ExploredSystem sys;
            List<ExploredBody> bodies;
            List<UnsoldOrganic> organics;
            List<NearStation> settlements;
            lock (lj.Sync)
            {
                sys = lj.System;
                bodies = sys.Bodies.Values.ToList();
                organics = lj.UnsoldOrganics.ToList();
                settlements = lj.Settlements.ToList();
            }

            subtitle = string.IsNullOrEmpty(sys.Name) ? "Waiting for the game: start Elite or jump somewhere" : sys.Name + (sys.FromEarlierVisit ? "   ·   scans restored from your earlier visit" : "");
            NotifyHeader();
            var scanned = bodies.Count(b => b.SubType != null);
            // nothing of yours here (yet): after a moment, show what other players uploaded instead of an empty system
            if (sys.Address != 0 && sys.Address != autoSpanshFor)
            {
                autoSpanshFor = sys.Address;
                var addr = sys.Address;
                Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                {
                    var now = LiveJournal.Instance.System;
                    int mine;
                    lock (LiveJournal.Instance.Sync) mine = now.Bodies.Values.Count(b => b.SubType != null);
                    if (now.Address == addr && mine == 0 && !spanshShown)
                    {
                        ShowSpansh();
                        spanshAuto = true;
                        treeStatus.Text = "No scans of yours here yet: showing Spansh (other players' uploads)";
                    }
                }, TimeSpan.FromSeconds(4));
            }
            int discovered;
            lock (lj.Sync) discovered = sys.DiscoveredCount;
            fss.Text = sys.BodyCount.HasValue ? $"{discovered} / {sys.BodyCount}" : scanned.ToString();
            // as the game's FSS shows it: discovered by the honk / FSS; detailed scans and DSS mapping below
            var total = sys.BodyCount ?? 0;
            var done = total > 0 ? Math.Min(1, discovered / (double)total) : 0;
            var planets = bodies.Where(b => !b.IsStar && b.SubType != null).ToList();
            var mapped = planets.Count(b => b.MappedByMe);
            fssNote.Text = total > 0
                ? $"System {done * 100:0}% discovered · {scanned} of {total} scanned by you" + (planets.Count > 0 ? $"\nDSS: {mapped} of {planets.Count} planets mapped" : "")
                : "Honk (discovery scan) to see how many bodies the system has";
            fssBar.Set(done, done >= 1 ? (IBrush)Look.Good : Look.Accent);
            value.Text = ShortCr(sys.TotalPayout);
            var toMap = bodies.Count(b => b.Valuable && !b.MappedByMe);
            valueNote.Text = $"{bodies.Count(b => b.Valuable)} valuable · {toMap} worth mapping";
            firsts.Text = bodies.Count(b => b.FirstDiscovery).ToString();
            firstsNote.Text = bodies.Any(b => b.WasMapped == false && !b.IsStar) ? $"{bodies.Count(b => b.WasMapped == false && !b.IsStar)} never mapped" : "first discovery pays ×2.6";
            var bioTotal = bodies.Sum(b => b.Count("Biological"));
            bio.Text = bioTotal > 0 ? $"{bodies.Sum(b => b.BioDone)} / {bioTotal}" : "0";
            long bioMin = 0, bioMax = 0;
            var firstFeet = 0;
            if (bioTotal > 0)
            {
                var lay = sys.ToLayout();
                foreach (var lb in lay.Bodies.Where(x => x.Count("Biological") > 0))
                {
                    var o = BioPredict.Outlook(lb, lay);
                    if (o == null) continue;
                    bioMin += o.MinPayout;
                    bioMax += o.MaxPayout;
                    if (o.FirstFootfall == true) firstFeet++;
                }
            }

            bioNote.Text = bioTotal > 0
                ? $"{bodies.Count(b => b.Count("Biological") > 0)} bodies with life" + (bioMax > 0 ? $" · {(bioMin == bioMax ? ShortCr(bioMax) : Charts.Short(bioMin) + " – " + ShortCr(bioMax))}" : "") + (firstFeet > 0 ? $"\n{firstFeet} first footfall{(firstFeet == 1 ? "" : "s")} available (×5)" : "")
                : "no biological signals";

            history.Children.Clear();
            var db = VisitedDb.Instance;
            if (!db.Ready) history.Children.Add(Kit.Dim(db.Progress));
            else if (sys.Address != 0)
            {
                var rec = db.Get(sys.Address, sys.Name);
                var before = rec != null && rec.Visits > 1;
                history.Children.Add(before ? Info("Visited before") : Good("First visit"));
                if (before) history.Children.Add(Kit.Dim($"{rec.Summary} · first visit {rec.FirstVisit.ToLocalTime():d}"));
                if (lj.TargetName != null && lj.TargetAddress != sys.Address)
                {
                    var target = db.Get(lj.TargetAddress, lj.TargetName);
                    history.Children.Add(Sep());
                    history.Children.Add(Kit.Dim("Next jump", 11.5));
                    history.Children.Add(T(lj.TargetName, 14, Look.Text, FontWeight.SemiBold));
                    history.Children.Add(target == null ? Good("New: never visited") : target.FullyScanned ? Info("✓ already scanned") : Info("visited: " + target.Summary));
                }

                history.Children.Add(Kit.Dim($"{db.Count:N0} systems in your history", 11.5));
            }

            Marks(sys);
            unsold.Children.Clear();
            var carto = lj.UnsoldExplorationValue;
            unsold.Children.Add(KeyValue("Cartographics", carto > 0 ? $"{ShortCr(carto)} · {lj.UnsoldSystemCount} systems" : "nothing"));
            var exo = organics.Sum(u => u.Value * (u.LikelyBonus ? 5 : 1));
            unsold.Children.Add(KeyValue("Exobiology", organics.Count > 0 ? $"{ShortCr(exo)} · {organics.Count} species" : "nothing"));
            unsold.Children.Add(Kit.Dim($"History: {lj.HistoryFiles} journal files / {lj.Settings.HistoryDays} days. Values are estimates (first discovery ×2.6, first mapping ×1.1, first footfall ×5).", 11));

            // a new system, or your own scans arriving, replace the automatic Spansh view
            if (spanshShown && (sys.Address != spanshFor || (spanshAuto && scanned > 0)))
            {
                spanshShown = false;
                shownVersion = -1;
            }

            if (spanshShown) return;
            var version = bodies.Count * 1000 + bodies.Sum(b => b.Signals.Count + b.Genuses.Count + b.Organics.Count + (b.MappedByMe ? 1 : 0) + (b.SubType != null ? 1 : 0) + b.Rings.Sum(r => r.Hotspots.Count));
            if (sys.Address == shownAddress && version == shownVersion) return;
            shownAddress = sys.Address;
            shownVersion = version;
            if (bodies.Count == 0) tree.Clear("No bodies scanned yet in " + (sys.Name ?? "this system") + ". Honk and use the FSS.");
            else
            {
                tree.SetLayout(sys.ToLayout(settlements));
                treeStatus.Text = "From your own scans · press \"Spansh data\" for stations and other players' scans";
            }
        }
    }
}
