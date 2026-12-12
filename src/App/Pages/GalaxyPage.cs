using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Galaxy map: where you are, your route, every system you've visited, Places, Guardian sites and landmarks.
    /// Click anything to copy its name for the in-game galaxy map; click empty space to find real systems there.
    /// </summary>
    public class GalaxyPage : Page, ISearchTarget
    {
        internal static readonly (string name, double x, double y, double z, string note)[] Landmarks =
        {
            ("Sol", 0, 0, 0, "Home of humanity"),
            ("Sagittarius A*", 25.21875, -20.90625, 25899.96875, "Supermassive black hole at the galactic centre"),
            ("Colonia", -9530.5, -910.28125, 19808.125, "Colonia region, Jaques Station"),
            ("Beagle Point", -1111.5625, -134.21875, 65269.75, "Far side of the galaxy"),
            ("Shinrarta Dezhra", 55.71875, 17.59375, 27.15625, "Founders World, Jameson Memorial"),
            ("Merope", -78.59375, -149.625, -340.53125, "Pleiades Nebula"),
            ("Achenar", 67.5, -119.46875, 24.84375, "Empire capital"),
            ("Alioth", -33.65625, 72.46875, -20.65625, "Alliance capital"),
            ("Alpha Centauri", 3.03125, -0.09375, 3.15625, "Hutton Orbital")
        };

        private static readonly string[] Layers = { "Friend", "Bookmark", "Visited", "Route", "Place", "Guardian", "Landmark", "Found", "Bubble", "Colony", "Power", "Titan", "Thargoid" };
        private readonly TextBlock colonyStatus = Kit.Dim("", 11.5);
        private Tap colonyTap;
        private TextBlock colonyLabel;
        private CancellationTokenSource colonyCts, rangeCts;
        private readonly List<GalaxyMarker> rangeMarkers = new List<GalaxyMarker>();
        private List<NearSystem> rangeSystems;
        private (string name, long address, double[] pos) rangeOrigin;
        private string rangeFilter = "All";
        private string rangeState = "";
        private HashSet<string> myClaims;
        private readonly Dictionary<string, NearSystem> thargoidLoaded = new Dictionary<string, NearSystem>(StringComparer.OrdinalIgnoreCase);
        private readonly TextBlock thargoidStatus = Kit.Dim("", 11.5);
        private Tap thargoidTap;
        private TextBlock thargoidLabel;
        private CancellationTokenSource thargoidCts;
        private readonly ComboBox powerFilter = new ComboBox { MinWidth = 200 };
        private readonly List<GalaxyMarker> powerMarkers = new List<GalaxyMarker>();
        private readonly Dictionary<string, NearSystem> powerLoaded = new Dictionary<string, NearSystem>(StringComparer.OrdinalIgnoreCase);
        private readonly TextBlock powerStatus = Kit.Dim("", 11.5);
        private Tap powerTap;
        private TextBlock powerLabel;
        private CancellationTokenSource powerCts;
        private readonly GalaxyMap map = new GalaxyMap();
        private readonly TextBox search = Input("Find a system…", null, 260);
        private readonly StackPanel side = new StackPanel { Spacing = 10 };
        private readonly List<GalaxyMarker> found = new List<GalaxyMarker>();
        private CancellationTokenSource cts, hoverCts, sideCts;
        private readonly Canvas overlay = new Canvas { IsHitTestVisible = false };
        private readonly Border hoverCard = new Border { Width = 340, IsVisible = false, CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 14), BorderThickness = new Thickness(1) };
        private readonly Avalonia.Threading.DispatcherTimer hoverTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        private GalaxyMarker hovered;
        private Point hoverAt;
        private bool coordsRequested;
        private string subtitle = "";

        public override string Title => "Galaxy map";
        public override string Subtitle => subtitle;

        public GalaxyPage()
        {
            search.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) Find(search.Text);
            };
            var bar = new WrapPanel();
            void Add(Control c)
            {
                c.Margin = new Thickness(0, 0, 8, 8);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            Add(search);
            Add(Btn("Find", () => Find(search.Text), BtnKind.Dark));
            Add(Btn("◎ Me", CenterOnMe, BtnKind.Soft, "Centre on your position"));
            Add(Btn("Whole galaxy", map.FitGalaxy, BtnKind.Soft));
            var measureLabel = T("📏 Measure", 12.5, Look.Text, FontWeight.Medium, false);
            var measureTap = new Tap { Child = measureLabel, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Active = false };
            ToolTip.SetTip(measureTap, "Ruler: click a system to start (it snaps to it), move to another system and click it, or drag from one to the other. Shows the 3D distance in ly. Esc or right-click clears.");
            measureTap.Click += () =>
            {
                map.Measure.On = !map.Measure.On;
                if (!map.Measure.On) map.Measure.Clear();
                measureTap.Active = map.Measure.On;
                measureLabel.Foreground = measureTap.Active ? Look.OnActivePill : Look.Text;
                if (map.Measure.On) HideHover();
                map.Focus();
                map.InvalidateVisual();
            };
            Add(measureTap);
            Add(Btn("◈ 3D galaxy map ⧉", () => Galaxy3DWindow.Show(this), BtnKind.Soft, "The galaxy in 3D in its own window: the same layers as this map (Powerplay, colonies, places, Guardian, Titans, bookmarks, friends…) at their real heights, with their own filters"));
            Add(Btn("◉ System map ⧉", () => SystemMapWindow.OpenCurrent(), BtnKind.Soft, "3D map of the system you are in, in its own window: stars, planets, moons, stations and settlements"));
            Add(Btn("👥 Friends", ShowFriends, BtnKind.Soft, "Friends' ships on the map: add friends (EDSM) and share positions live with your group"));
            Add(Btn("⌂ 15 ly range", RangeForSelection, BtnKind.Soft, "Every system within 15 ly of the selected system (or where you are), with colonised / claimable status, to plan colonisation"));
            nearLabel = T("◎ Only 15 ly around me", 12.5, Look.Text, FontWeight.Medium, false);
            nearTap = new Tap { Child = nearLabel, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Active = false };
            ToolTip.SetTip(nearTap, "Hide everything further than 15 ly from you and list every system in your colonisation range. Follows you as you jump.");
            nearTap.Click += () => SetNearOnly(!nearOnly);
            Add(nearTap);
            map.Hidden.Add("Power");
            map.Hidden.Add("Thargoid");
            map.Hidden.Add("Colony");
            map.Hidden.Add("Bubble");
            foreach (var layer in Layers)
            {
                var on = layer != "Power" && layer != "Thargoid" && layer != "Colony" && layer != "Bubble";
                var label = T(LayerName(layer), 12.5, on ? Look.OnActivePill : Look.Text, FontWeight.Medium, false);
                var tap = new Tap { Child = label, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Active = on };
                if (layer == "Power")
                {
                    powerTap = tap;
                    powerLabel = label;
                }

                if (layer == "Colony")
                {
                    colonyTap = tap;
                    colonyLabel = label;
                    ToolTip.SetTip(tap, "Systems colonised by players (Spansh). Turn on to load them around the map centre");
                }

                if (layer == "Bubble") ToolTip.SetTip(tap, $"Outline of the human bubble ({GalaxyMap.BubbleRadius:0} ly around Sol) and whether you are inside or outside it");

                if (layer == "Thargoid")
                {
                    thargoidTap = tap;
                    thargoidLabel = label;
                }

                var l = layer;
                tap.Click += () =>
                {
                    if (!map.Hidden.Remove(l)) map.Hidden.Add(l);
                    tap.Active = !map.Hidden.Contains(l);
                    label.Foreground = tap.Active ? Look.OnActivePill : Look.Text;
                    map.InvalidateVisual();
                    if (l == "Power" && tap.Active)
                    {
                        if (powerLoaded.Count == 0) LoadPowers();
                        ShowPowerLegend();
                    }

                    if ((l == "Thargoid" || l == "Titan") && tap.Active) ShowThargoidLegend();
                    if (l == "Bubble") Refresh();
                    if (l == "Colony" && tap.Active)
                    {
                        LoadColonies();
                        ShowColonyLegend();
                    }
                };
                Add(tap);
            }

            powerFilter.Items.Add("All powers");
            powerFilter.Items.Add("My power");
            foreach (var p in PowerplayData.Powers) powerFilter.Items.Add(p.Name);
            powerFilter.SelectedIndex = 0;
            powerFilter.SelectionChanged += (s, e) =>
            {
                Refresh();
                if (!map.Hidden.Contains("Power")) ShowPowerLegend();
            };
            ToolTip.SetTip(powerFilter, "Which power's systems to show on the Powerplay layer");
            Add(powerFilter);
            Add(Btn("Load territory here", () =>
            {
                EnablePowerLayer();
                LoadPowers();
            }, BtnKind.Soft, "Fetch controlled systems around the centre of the map from Spansh"));

            map.MarkerClicked += m =>
            {
                HideHover();
                ShowMarker(m);
            };
            map.HoverChanged += OnHover;
            hoverTimer.Tick += (s, e) =>
            {
                hoverTimer.Stop();
                ShowHover();
            };
            overlay.Children.Add(hoverCard);
            map.EmptyClicked += ShowPoint;
            var mapCard = new Border { CornerRadius = new CornerRadius(22), ClipToBounds = true, Child = new Panel { Children = { map, overlay } }, BoxShadow = Look.CardShadow }.Track();
            var help = Kit.Dim("Scroll to zoom · drag to move · click a system to copy its name · click empty space to find systems there · 📏 Measure: click two systems for the distance (Find a system first if it isn't on the map) · arrow keys and +/- work too", 11.5);
            help.Margin = new Thickness(0, 8, 0, 0);
            var left = new DockPanel();
            DockPanel.SetDock(help, Avalonia.Controls.Dock.Bottom);
            left.Children.Add(help);
            left.Children.Add(mapCard);
            ShowHint();
            var sideScroll = Scroll(side);
            sideScroll.Padding = new Thickness(0, 0, 12, 0);
            Content = Toolbar(bar, Cols("*,370", 18, left, Card(sideScroll, 18)));
            Live(OnAtlasChanged, f => ColonyAtlas.Instance.Changed += f);
            Live(FollowMe, f => LiveJournal.Instance.Changed += f);
            Live(Refresh, f => LiveJournal.Instance.Changed += f, f => VisitedDb.Instance.Changed += f, f => CommanderTracker.Instance.Changed += f, f => Friends.Instance.Changed += f, f => SystemBookmarks.Instance.Changed += f);
        }

        internal static string[] LayerKeys => Layers;

        internal static string LayerTip(string layer) =>
            layer == "Colony" ? "Systems colonised by players (Spansh). Turning it on loads them galaxy-wide (cached for a day)" :
            layer == "Bubble" ? $"Outline of the human bubble ({GalaxyMap.BubbleRadius:0} ly around Sol) and whether you are inside or outside it" :
            layer == "Power" ? "Powerplay territory: systems from your journals plus what Spansh returns (press \"Load around view\" for more)" :
            layer == "Thargoid" ? "Systems in a Thargoid war state (Spansh + your journals)" :
            layer == "Titan" ? "The Thargoid Titans and where they were destroyed" :
            layer == "Visited" ? "Every system in your journals" :
            layer == "Friend" ? "Friends' ships (Galaxy page → Friends)" :
            layer == "Bookmark" ? "Systems and bodies you bookmarked" :
            layer == "Place" ? "Engineers and other places of interest" :
            layer == "Guardian" ? "Guardian ruins and structures" :
            layer == "Landmark" ? "Sol, Sagittarius A*, Colonia, Beagle Point and other landmarks" :
            layer == "Found" ? "Results of searches on the Galaxy page" : "Your plotted route";

        // ------------------------------------------------------------------ for the 3D galaxy window

        /// <summary>Raised after the markers are rebuilt.</summary>
        public event Action MarkersChanged;
        internal IEnumerable<string> MapHidden => map.Hidden.ToList();
        internal List<GalaxyMarker> MapMarkers => map.Markers;
        internal double[] MapMe => map.Me;
        internal double MapJumpRange => map.JumpRange;
        internal double[] MapRangeCentre => map.RangeCentre;
        internal List<string> PowerFilterItems => powerFilter.Items.Cast<object>().Select(o => o.ToString()).ToList();
        internal int PowerFilterIndex
        {
            get => powerFilter.SelectedIndex;
            set => powerFilter.SelectedIndex = value;
        }

        /// <summary>Loads a layer's Spansh data if it isn't there yet (or again, around another point, when forced).</summary>
        internal void EnsureLayerData(string layer, double x, double z, double radius, bool force = false)
        {
            if (layer == "Power" && (force || powerLoaded.Count == 0)) LoadPowers((x, z, radius));
            if (layer == "Thargoid" && (force || thargoidLoaded.Count == 0)) LoadThargoid((x, z, radius));
            if (layer == "Colony") LoadColonies();
        }

        internal string LayerStatus() => string.Join("\n\n", new[] { powerStatus.Text, colonyStatus.Text, thargoidStatus.Text }.Where(t => !string.IsNullOrWhiteSpace(t)));

        /// <summary>Selects a marker from the 3D window on this map and shows its details.</summary>
        internal void SelectOnMap(GalaxyMarker m)
        {
            var mk = map.Markers.FirstOrDefault(x => x.Kind == m.Kind && x.Name == m.Name) ?? m;
            if (map.Hidden.Contains(mk.Kind)) map.Hidden.Remove(mk.Kind);
            map.Selected = mk;
            map.Clicked = null;
            map.CenterOn(mk.X, mk.Z, Math.Max(0.6, 0));
            ShowMarker(mk);
            (VisualRoot as Window)?.Activate();
        }

        internal static string LayerName(string layer) => layer == "Friend" ? "Friends" : layer == "Bookmark" ? "🔖 Bookmarks" : layer == "Titan" ? "Titans" : layer == "Thargoid" ? "Thargoid war" : layer == "Power" ? "Powerplay" : layer == "Colony" ? "⌂ Colonised" : layer == "Bubble" ? "◯ Bubble edge" : layer == "Place" ? "Places" : layer == "Landmark" ? "Landmarks" : layer == "Found" ? "Search results" : layer == "Visited" ? "Visited" : layer == "Guardian" ? "Guardian" : "Route";

        public void ShowSearch(string text)
        {
            search.Text = text;
            Find(text);
        }

        protected override void OnShown()
        {
            BookmarkDialog.FetchMissingPositions();
            if (coordsRequested) return;
            coordsRequested = true;
            FetchPlaceCoords();
        }

        private async void FetchPlaceCoords()
        {
            try
            {
                var systems = LocationsData.All.Select(l => l.System).Distinct().Where(s => Edsm.CachedCoordinates(s) == null).ToList();
                if (systems.Count > 0 && await Edsm.FetchCoordinatesAsync(systems) > 0) Refresh();
            }
            catch
            {
                coordsRequested = false;
            }
        }

        private double[] Me() => LiveJournal.Instance.System.StarPos ?? Edsm.CachedCoordinates(CommanderTracker.Instance.System);

        private void CenterOnMe()
        {
            var me = Me();
            if (me != null) map.CenterOn(me[0], me[2], Math.Max(0.6, CommanderTracker.Instance.JumpRange > 0 ? 220 / (CommanderTracker.Instance.JumpRange * 6) : 0.6));
        }

        private new void Refresh()
        {
            var markers = new List<GalaxyMarker>();
            var visited = VisitedDb.Instance.All().Where(r => r.Pos != null).ToList();
            foreach (var r in visited) markers.Add(new GalaxyMarker { Name = r.Name, X = r.Pos[0], Y = r.Pos[1], Z = r.Pos[2], Kind = "Visited", Address = r.Address, Detail = r.Summary });

            try
            {
                foreach (var h in NavRoute.Load(App.JournalFolder, out _).Where(h => h.StarPos != null))
                    markers.Add(new GalaxyMarker { Name = h.Name, X = h.StarPos[0], Y = h.StarPos[1], Z = h.StarPos[2], Kind = "Route", Order = h.Index, Address = h.Address, Detail = $"jump {h.Index} · {h.StarClass}" + (h.Scoopable ? " · scoopable" : ""), Brush = Look.Accent });
            }
            catch
            {
                // no route
            }

            foreach (var g in LocationsData.All.GroupBy(l => l.System))
            {
                var c = Edsm.CachedCoordinates(g.Key);
                if (c == null) continue;
                var first = g.First();
                markers.Add(new GalaxyMarker { Name = g.Key, X = c[0], Y = c[1], Z = c[2], Kind = "Place", Detail = string.Join(", ", g.Select(l => l.Name).Take(3)), Brush = first.Category != null && first.Category.StartsWith("Engineer") ? Look.Warn : Look.Info });
            }

            foreach (var g in GuardianData.All.Where(s => s.Pos != null && s.Pos.Length == 3).GroupBy(s => s.System))
            {
                var p = g.First().Pos;
                markers.Add(new GalaxyMarker { Name = g.Key, X = p[0], Y = p[1], Z = p[2], Kind = "Guardian", Detail = $"{g.Count()} Guardian site{(g.Count() == 1 ? "" : "s")}", Brush = Look.Info });
            }

            markers.AddRange(PowerMarkers());
            var inRange = new HashSet<long>(rangeMarkers.Select(m => m.Address));
            markers.AddRange(ColonyMarkers().Where(m => !inRange.Contains(m.Address)));
            markers.AddRange(rangeMarkers);
            markers.AddRange(ThargoidMarkers());
            foreach (var t in ThargoidWar.Titans)
                markers.Add(new GalaxyMarker { Name = t.System, X = t.Pos[0], Y = t.Pos[1], Z = t.Pos[2], Kind = "Titan", Brush = GalaxyMap.TitanBrush,
                    Detail = $"Titan {t.Name} · arrived {t.Arrived} · destroyed {t.Destroyed}" + (t.Note != null ? " · " + t.Note : "") });
            foreach (var f in Friends.Instance.Positions().Where(f => f.StarPos != null && f.StarPos.Length == 3))
                markers.Add(new GalaxyMarker { Name = "CMDR " + f.Commander, X = f.StarPos[0], Y = f.StarPos[1], Z = f.StarPos[2], Kind = "Friend", Brush = Orrery.FriendBrush, Tag = f,
                    Detail = $"{f.System} · {f.Where} · {f.Age} · {f.Source}" });
            foreach (var l in Landmarks) markers.Add(new GalaxyMarker { Name = l.name, X = l.x, Y = l.y, Z = l.z, Kind = "Landmark", Detail = l.note, Brush = Look.Second });
            foreach (var g in SystemBookmarks.Instance.All().Where(b => b.Pos != null && b.Pos.Length == 3).GroupBy(b => b.System, StringComparer.OrdinalIgnoreCase))
            {
                var p = g.First().Pos;
                var reasons = g.Select(b => b.Reason).Where(r => r != null).Distinct().ToList();
                var note = g.Select(b => b.Note).FirstOrDefault(n => !string.IsNullOrEmpty(n));
                markers.Add(new GalaxyMarker { Name = g.First().System, X = p[0], Y = p[1], Z = p[2], Kind = "Bookmark", Address = g.First().Address, Brush = Orrery.MarkBrush,
                    Detail = (reasons.Count > 0 ? string.Join(", ", reasons) : "bookmarked") + (g.Count(b => b.IsBody) > 0 ? $" · {g.Count(b => b.IsBody)} bod{(g.Count(b => b.IsBody) == 1 ? "y" : "ies")}" : "") + (note != null ? " · " + note : "") });
            }

            markers.AddRange(found);
            map.Markers = markers;
            map.Me = Me();
            map.RangeCentre = rangeOrigin.pos;
            if (nearOnly && map.Me != null) map.RangeCentre = map.Me;
            map.JumpRange = CommanderTracker.Instance.JumpRange;
            map.InvalidateVisual();
            subtitle = $"{visited.Count:N0} visited systems on the map" + (map.Me != null ? $"   ·   you're {Math.Sqrt(Sq(map.Me[0] - GalaxyMap.SagA[0]) + Sq(map.Me[2] - GalaxyMap.SagA[2])):N0} ly from Sagittarius A*" : "") +
                       (!map.Hidden.Contains("Bubble") && GalaxyMap.BubbleEdgeDistance(map.Me) is double edge ? (edge <= 0 ? $"   ·   inside the bubble, {-edge:N0} ly to the edge" : $"   ·   {edge:N0} ly outside the bubble") : "") +
                       (VisitedDb.Instance.Ready ? "" : "   ·   indexing your journals…");
            NotifyHeader();
            MarkersChanged?.Invoke();
        }

        private string PowerFilterName()
        {
            var sel = powerFilter.SelectedItem as string;
            if (sel == null || sel == "All powers") return null;
            if (sel == "My power") return PowerplayData.Find(LocalSystem.Instance.PledgedPower)?.Name ?? "-";
            return sel;
        }

        private IEnumerable<GalaxyMarker> PowerMarkers()
        {
            var filter = PowerFilterName();
            var all = new Dictionary<string, (string name, double[] pos, string power, string state, string src)>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in powerLoaded.Values.Where(s => s.Coords != null && !string.IsNullOrEmpty(s.ControllingPower)))
                all[s.Name] = (s.Name, s.Coords, s.ControllingPower, s.PowerState, "Spansh");
            foreach (var s in LocalSystem.Instance.PowerSystemsSeen().Where(s => !string.IsNullOrEmpty(s.Power)))
                all[s.Name] = (s.Name, s.Pos, s.Power, s.State, "your journal, " + s.Time.ToLocalTime().ToString("d MMM yyyy"));
            foreach (var v in all.Values)
            {
                var p = PowerplayData.Find(v.power);
                if (filter != null && p?.Name != filter) continue;
                yield return new GalaxyMarker { Name = v.name, X = v.pos[0], Y = v.pos[1], Z = v.pos[2], Kind = "Power", Brush = PowerplayPage.PowerBrush(v.power),
                    Detail = $"{p?.Name ?? v.power} · {LocalSystemWindow.Pretty(v.state) ?? "controlled"} · from {v.src}" };
            }
        }

        private void EnablePowerLayer()
        {
            if (!map.Hidden.Remove("Power")) return;
            powerTap.Active = true;
            powerLabel.Foreground = Look.OnActivePill;
            ShowPowerLegend();
            map.InvalidateVisual();
        }

        /// <summary>Opens the Powerplay layer filtered to one power (from the Powerplay page).</summary>
        public void ShowPower(string power)
        {
            powerFilter.SelectedItem = power;
            EnablePowerLayer();
            CenterOnMe();
            LoadPowers();
        }

        private async void LoadPowers((double x, double z, double r)? around = null)
        {
            powerCts?.Cancel();
            powerCts = new CancellationTokenSource();
            var token = powerCts.Token;
            var (x, z, r) = around ?? map.View;
            var me = Me();
            var radius = Math.Min(Math.Max(r, 50), 500);
            var filter = PowerFilterName();
            var powers = filter != null && filter != "-" ? new[] { filter } : PowerplayData.Powers.Select(p => p.Name).ToArray();
            powerStatus.Text = $"Loading controlled systems within {radius:N0} ly of the map centre…";
            ShowPowerLegend();
            try
            {
                var y = me != null ? me[1] : 0;
                var list = await Spansh.SearchPowerSystemsAsync(new[] { x, y, z }, radius, powers, 1500, token);
                if (token.IsCancellationRequested) return;
                foreach (var s in list) powerLoaded[s.Name] = s;
                powerStatus.Text = $"{list.Count:N0} controlled systems loaded around {x:N0}, {z:N0} (Spansh). Move the map and load again for more.";
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                powerStatus.Text = "Couldn't reach Spansh right now. Showing the systems from your journals.";
            }

            Refresh();
            ShowPowerLegend();
        }

        private void ShowPowerLegend()
        {
            side.Children.Clear();
            side.Children.Add(CardHeader("Powerplay territory", "Who controls which systems"));
            side.Children.Add(powerStatus);
            var counts = PowerMarkers().GroupBy(m => m.Detail.Split('·')[0].Trim()).ToDictionary(g => g.Key, g => g.Count());
            var filter = PowerFilterName();
            foreach (var p in PowerplayData.Powers)
            {
                if (filter != null && p.Name != filter) continue;
                var name = p.Name;
                var dot = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = PowerplayPage.PowerBrush(p.Name), VerticalAlignment = VerticalAlignment.Center };
                var row = Dock(Kit.Dim(counts.TryGetValue(p.Name, out var c) ? c.ToString("N0") : "0", 12), Hz(8, dot, T(p.Name, 13, Look.Text, FontWeight.Medium, false), p.Name == PowerplayData.Find(LocalSystem.Instance.PledgedPower)?.Name ? AccentChip("you") : null));
                var tap = new Tap { Child = row, Padding = new Thickness(8, 5), CornerRadius = new CornerRadius(8) };
                ToolTip.SetTip(tap, "Show only " + p.Name);
                tap.Click += () => powerFilter.SelectedItem = name;
                side.Children.Add(tap);
            }

            if (filter != null) side.Children.Add(Btn("Show all powers", () => powerFilter.SelectedIndex = 0, BtnKind.Ghost));
            side.Children.Add(Kit.Dim("Systems you've jumped to are always shown (from your journals). \"Load territory here\" adds everything Spansh knows around the map centre.", 11.5));
        }

        // ------------------------------------------------------------------ colonisation

        public static IBrush ColonyStatusBrush(ColonyStatus st)
        {
            switch (st)
            {
                case ColonyStatus.Claimable: return Look.Good;
                case ColonyStatus.Colonised: return GalaxyMap.ColonyBrush;
                case ColonyStatus.Building: return Look.Warn;
                case ColonyStatus.Permit: return Look.Bad;
                case ColonyStatus.OutOfRange: return Look.Dim;
                default: return Look.Faint;
            }
        }

        private bool IsMine(string system) => myClaims != null && system != null && myClaims.Contains(system);

        private async void LoadMyClaims()
        {
            if (myClaims != null) return;
            myClaims = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var folder = App.JournalFolder;
                var list = await System.Threading.Tasks.Task.Run(() => Colonisation.ClaimedSystems(folder));
                foreach (var s in list) myClaims.Add(s);
                if (list.Count > 0)
                {
                    Refresh();
                    if (side.Children.Count > 0 && rangeSystems != null && rangeState == "list") ShowRangeList();
                }
            }
            catch
            {
                // no journals
            }
        }

        private List<GalaxyMarker> colonyCache = new List<GalaxyMarker>();
        private int colonyCacheVersion = -1;
        private int colonyCacheClaims = -1;

        /// <summary>Every player colony in the galaxy (from the colony atlas), built once per atlas load.</summary>
        private List<GalaxyMarker> ColonyMarkers()
        {
            var atlas = ColonyAtlas.Instance;
            var all = atlas.All();
            if (colonyCacheVersion == atlas.Version && colonyCacheClaims == (myClaims?.Count ?? 0)) return colonyCache;
            var list = new List<GalaxyMarker>(all.Count);
            foreach (var s in all)
            {
                var claimed = s.Population <= 0;
                list.Add(new GalaxyMarker { Name = s.Name, X = s.X, Y = s.Y, Z = s.Z, Kind = "Colony", Address = s.Id64,
                    Brush = claimed ? Look.Warn : GalaxyMap.ColonyBrush, Order = claimed ? 0 : 1,
                    Detail = (claimed ? "Claimed, building" : "Colonised") + (s.Population > 0 ? $" · pop {s.Population:N0}" : "") + (s.Building && !claimed ? " · building more" : "") +
                             (!string.IsNullOrEmpty(s.Faction) ? " · " + s.Faction : "") + (IsMine(s.Name) ? " · yours" : "") });
            }

            colonyCache = list;
            colonyCacheVersion = atlas.Version;
            colonyCacheClaims = myClaims?.Count ?? 0;
            return list;
        }

        private void EnableColonyLayer()
        {
            if (!map.Hidden.Remove("Colony")) return;
            colonyTap.Active = true;
            colonyLabel.Foreground = Look.OnActivePill;
            map.InvalidateVisual();
        }

        private void LoadColonies(bool force = false)
        {
            LoadMyClaims();
            _ = ColonyAtlas.Instance.RefreshAsync(force);
            colonyStatus.Text = ColonyAtlas.Instance.Status;
        }

        private void OnAtlasChanged()
        {
            colonyStatus.Text = ColonyAtlas.Instance.Status;
            Refresh();
            if (side.Children.Contains(colonyStatus) && !ColonyAtlas.Instance.Loading) ShowColonyLegend();
        }

        private void ShowColonyLegend()
        {
            side.Children.Clear();
            side.Children.Add(CardHeader("Colonised systems", "Every system players have colonised"));
            var all = ColonyAtlas.Instance.All();
            foreach (var (claimed, filled) in new[] { (false, true), (true, false) })
            {
                var st = claimed ? ColonyStatus.Building : ColonyStatus.Colonised;
                var b = claimed ? (IBrush)Look.Warn : GalaxyMap.ColonyBrush;
                var dot = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = filled ? b : Look.Bg, BorderBrush = b, BorderThickness = new Thickness(filled ? 0 : 2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                var text = new DockPanel();
                DockPanel.SetDock(dot, Avalonia.Controls.Dock.Left);
                text.Children.Add(dot);
                text.Children.Add(V(0, T(ColonisationRange.Name(st), 13, Look.Text, FontWeight.Medium, false), Kit.Dim(ColonisationRange.Meaning(st), 11)));
                var count = all.Count(s => (s.Population <= 0) == claimed);
                var row = Dock(Kit.Dim(count.ToString("N0"), 12), text);
                row.Margin = new Thickness(8, 3);
                side.Children.Add(row);
            }

            colonyStatus.Text = ColonyAtlas.Instance.Status;
            if (!string.IsNullOrEmpty(colonyStatus.Text)) side.Children.Add(colonyStatus);
            var reload = Btn(ColonyAtlas.Instance.Loading ? "Loading…" : "Reload all colonies", () =>
            {
                EnableColonyLayer();
                LoadColonies(true);
                ShowColonyLegend();
            }, BtnKind.Soft, "Fetch every player colony from Spansh again (done by itself once a day)");
            reload.IsEnabled = !ColonyAtlas.Instance.Loading;
            reload.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(reload);
            var near = Btn(nearOnly ? "Show the whole galaxy again" : "◎ Only what's within 15 ly of me", () => SetNearOnly(!nearOnly), BtnKind.Primary,
                "Hide everything further than 15 ly from you, and list every system in your colonisation range");
            near.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(near);

            if (myClaims != null && myClaims.Count > 0)
            {
                var markers = ColonyMarkers();
                side.Children.Add(Sep());
                side.Children.Add(H("Your claims", 14));
                foreach (var name in myClaims.OrderBy(n => n))
                {
                    var mk = markers.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
                    var row = new Tap { Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(12), Normal = Look.Surface2,
                        Child = V(0, T(name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(mk?.Detail ?? "not in Spansh's colony list yet", 11)) };
                    row.Click += () =>
                    {
                        if (mk == null) return;
                        map.Selected = mk;
                        map.CenterOn(mk.X, mk.Z, 6);
                        ShowMarker(mk);
                    };
                    row.Paint();
                    side.Children.Add(row);
                }
            }

            side.Children.Add(Kit.Dim("Zoom out to see how far players have spread; zoom in for names. Click a colony, then \"Systems within 15 ly\" to see what's still free to claim around it. Data comes from Spansh (players' journals via EDDN) and is kept for a day, so a very recent claim may not show yet.", 11.5));
        }

        // ------------------------------------------------------------------ only within 15 ly of me

        private bool nearOnly;
        private Tap nearTap;
        private TextBlock nearLabel;

        private void SetNearOnly(bool on)
        {
            nearOnly = on;
            if (nearTap != null)
            {
                nearTap.Active = on;
                nearLabel.Foreground = on ? Look.OnActivePill : Look.Text;
            }

            map.NearOnly = on ? ColonisationRange.ClaimRange : 0;
            if (on)
            {
                var pos = Me();
                var here = LiveJournal.Instance.System;
                var name = !string.IsNullOrEmpty(here?.Name) ? here.Name : CommanderTracker.Instance.System;
                if (pos == null || string.IsNullOrEmpty(name))
                {
                    side.Children.Clear();
                    side.Children.Add(CardHeader("Within 15 ly of you", "Your colonisation range"));
                    side.Children.Add(Kit.Dim("ED Toolbox doesn't know where you are yet: jump once (or start the game) and this fills in.", 12.5));
                    map.InvalidateVisual();
                    return;
                }

                ShowColonyRange(name, here?.Address ?? 0, pos);
            }
            else
            {
                Refresh();
                if (rangeSystems != null) ShowRangeList();
            }
        }

        /// <summary>With "only near me" on, follow your jumps: a new system means a new 15 ly list.</summary>
        private void FollowMe()
        {
            if (!nearOnly || rangeState == "loading") return;
            var here = LiveJournal.Instance.System;
            var pos = Me();
            if (pos == null || string.IsNullOrEmpty(here?.Name) || string.Equals(here.Name, rangeOrigin.name, StringComparison.OrdinalIgnoreCase)) return;
            ShowColonyRange(here.Name, here.Address, pos);
        }

        private void RangeForSelection()
        {
            var sel = map.Selected;
            if (sel != null && sel.Kind != "Friend" && sel.Kind != "Titan")
            {
                ShowColonyRange(sel.Name, sel.Address, new[] { sel.X, sel.Y, sel.Z });
                return;
            }

            var here = LiveJournal.Instance.System;
            var pos = Me();
            var name = !string.IsNullOrEmpty(here?.Name) ? here.Name : CommanderTracker.Instance.System;
            if (string.IsNullOrEmpty(name) || pos == null)
            {
                side.Children.Clear();
                side.Children.Add(CardHeader("Colonisation range", "Systems within 15 ly"));
                side.Children.Add(Kit.Dim("Click a system on the map first (or jump somewhere so ED Toolbox knows where you are), then press \"⌂ 15 ly range\".", 12.5));
                return;
            }

            ShowColonyRange(name, here?.Address ?? 0, pos);
        }

        private async void ShowColonyRange(string name, long address, double[] pos)
        {
            LoadMyClaims();
            rangeCts?.Cancel();
            var my = rangeCts = new CancellationTokenSource();
            rangeOrigin = (name, address, pos);
            rangeSystems = null;
            rangeMarkers.Clear();
            rangeFilter = "All";
            rangeState = "loading";
            map.RangeCentre = pos;
            map.CenterOn(pos[0], pos[2], 12);
            Refresh();
            side.Children.Clear();
            side.Children.Add(CardHeader("Colonisation range", $"Systems within 15 ly of {name}"));
            side.Children.Add(Kit.Dim("Loading from Spansh…", 11.5));
            try
            {
                var list = await ColonisationRange.AroundAsync(name, pos, my.Token);
                if (my.IsCancellationRequested) return;
                ApplyRange(list);
            }
            catch (OperationCanceledException)
            {
                // another system
            }
            catch (Exception ex)
            {
                if (my.IsCancellationRequested) return;
                rangeState = "error";
                side.Children.Clear();
                side.Children.Add(CardHeader("Colonisation range", $"Systems within 15 ly of {name}"));
                side.Children.Add(Kit.Dim("Couldn't reach Spansh: " + ex.GetBaseException().Message, 11.5));
                side.Children.Add(Btn("Try again", () => ShowColonyRange(name, address, pos), BtnKind.Soft));
            }
        }

        private void ApplyRange(List<NearSystem> list)
        {
            var name = rangeOrigin.name;
            rangeSystems = list;
            rangeMarkers.Clear();
            foreach (var s in list.Where(s => s.Coords != null))
            {
                var st = ColonisationRange.StatusOf(s);
                rangeMarkers.Add(new GalaxyMarker { Name = s.Name, X = s.Coords[0], Y = s.Coords[1], Z = s.Coords[2], Kind = "InRange", Address = s.Id64, Tag = s,
                    Brush = ColonyStatusBrush(st), Order = st == ColonyStatus.Colonised || st == ColonyStatus.Populated ? 1 : 0,
                    Detail = $"{ColonisationRange.Name(st)} · {s.Distance:N1} ly from {name}" + (s.Population > 0 ? $" · pop {s.Population:N0}" : "") + (IsMine(s.Name) ? " · yours" : "") });
            }

            rangeState = "list";
            Refresh();
            ShowRangeList();
        }

        private void ClearRange()
        {
            rangeCts?.Cancel();
            rangeSystems = null;
            rangeMarkers.Clear();
            rangeOrigin = default;
            rangeState = "";
            Refresh();
            ShowHint();
        }

        private void ShowRangeList()
        {
            var list = rangeSystems;
            if (list == null) return;
            var name = rangeOrigin.name;
            side.Children.Clear();
            side.Children.Add(CardHeader("Colonisation range", $"{list.Count} known systems within 15 ly of {name}", Btn("✕", ClearRange, BtnKind.Ghost, "Close the list and remove the range from the map")));

            var origin = list.FirstOrDefault(s => s.Distance < 0.01 || string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (origin != null)
            {
                var ost = ColonisationRange.StatusOf(origin);
                var anchor = ost == ColonyStatus.Populated || ost == ColonyStatus.Colonised
                    ? $"{name} is populated ({ColonisationRange.Name(ost).ToLowerInvariant()}), so it can be the base for claims here if one of its stations has a colonisation contact."
                    : ost == ColonyStatus.Building
                        ? $"{name} is claimed and still being built: it can't be a base for new claims until it has population and a colonisation contact."
                        : $"{name} itself is {ColonisationRange.Name(ost).ToLowerInvariant()}.";
                side.Children.Add(Kit.Dim(anchor, 11.5));
            }

            var counts = list.GroupBy(ColonisationRange.StatusOf).ToDictionary(g => g.Key, g => g.Count());
            int C(ColonyStatus st) => counts.TryGetValue(st, out var c) ? c : 0;
            var chips = new WrapPanel();
            foreach (var (key, label) in new[]
            {
                ("All", $"All {list.Count}"),
                ("Claimable", $"Claimable {C(ColonyStatus.Claimable)}"),
                ("Colonised", $"Colonised {C(ColonyStatus.Colonised) + C(ColonyStatus.Building)}"),
                ("Populated", $"Populated {C(ColonyStatus.Populated)}"),
                ("Other", $"Other {C(ColonyStatus.OutOfRange) + C(ColonyStatus.Permit)}")
            })
            {
                var k = key;
                var on = rangeFilter == k;
                var tap = new Tap { Child = T(label, 12, on ? Look.OnActivePill : Look.Text, FontWeight.Medium, false), CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 5), Normal = Look.Surface2, ActiveBrush = Look.ActivePill, Active = on, Margin = new Thickness(0, 0, 6, 6) };
                tap.Click += () =>
                {
                    rangeFilter = k;
                    ShowRangeList();
                };
                chips.Children.Add(tap);
            }

            side.Children.Add(chips);

            bool Match(ColonyStatus st)
            {
                switch (rangeFilter)
                {
                    case "Claimable": return st == ColonyStatus.Claimable;
                    case "Colonised": return st == ColonyStatus.Colonised || st == ColonyStatus.Building;
                    case "Populated": return st == ColonyStatus.Populated;
                    case "Other": return st == ColonyStatus.OutOfRange || st == ColonyStatus.Permit;
                    default: return true;
                }
            }

            var shown = list.Where(s => Match(ColonisationRange.StatusOf(s))).ToList();
            if (shown.Count == 0) side.Children.Add(Kit.Dim("None in this group.", 12));
            foreach (var s in shown)
            {
                var sys = s;
                var st = ColonisationRange.StatusOf(s);
                var brush = ColonyStatusBrush(st);
                var mk = rangeMarkers.FirstOrDefault(m => m.Address == s.Id64);
                var title = Hz(6, T(s.Name, 13, Look.Text, FontWeight.Medium, false), IsMine(s.Name) ? AccentChip("yours") : null, s.Distance < 0.01 ? Kit.Dim("this system", 10.5) : null);
                var status = T(ColonisationRange.Name(st) + (s.Population > 0 ? $" · pop {Short(s.Population)}" : "") + (s.IsBeingColonised && st == ColonyStatus.Colonised ? " · building more" : ""), 11.5, brush, FontWeight.Medium, false);
                var lines = V(1, title, status);
                var hl = ColonisationRange.Highlights(s);
                if (!string.IsNullOrEmpty(hl)) lines.Children.Add(Kit.Dim(hl, 11));
                if (!string.IsNullOrEmpty(s.Faction) && s.Population > 0) lines.Children.Add(Kit.Dim(s.Faction, 10.5));
                var right = V(4, T($"{s.Distance:N1} ly", 12.5, Look.Dim, FontWeight.Medium, false), Btn("⧉", () => CopyName(sys.Name), BtnKind.Ghost, "Copy the system name"));
                right.HorizontalAlignment = HorizontalAlignment.Right;
                var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = brush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 8, 0) };
                var left = new DockPanel();
                DockPanel.SetDock(dot, Avalonia.Controls.Dock.Left);
                left.Children.Add(dot);
                left.Children.Add(lines);
                var row = new Tap { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = Look.Surface2, Child = Dock(right, left) };
                ToolTip.SetTip(row, ColonisationRange.Meaning(st) + ". Click to show it on the map and see its details.");
                row.Click += () =>
                {
                    if (mk == null) return;
                    map.Selected = mk;
                    map.Clicked = null;
                    map.InvalidateVisual();
                    ShowMarker(mk);
                };
                row.Paint();
                side.Children.Add(row);
            }

            side.Children.Add(Kit.Dim("Claimable = unpopulated, no permit, nobody's claim that Spansh has seen, and a populated system within 15 ly. Spansh only lists systems someone has visited, so undiscovered systems in range don't show, and a very recent claim may be missing. To claim, buy a claim from a colonisation contact in a populated system within 15 ly.", 11));
        }

        private static string Short(long n) => n >= 1_000_000_000 ? $"{n / 1e9:0.#}B" : n >= 1_000_000 ? $"{n / 1e6:0.#}M" : n >= 1_000 ? $"{n / 1e3:0.#}k" : n.ToString();


        // ------------------------------------------------------------------ Thargoid war

        public static IBrush ThargoidBrush(string state)
        {
            switch (ThargoidWar.Key(state))
            {
                case "Thargoid_Probing": return new SolidColorBrush(Color.FromRgb(0xF5, 0xC5, 0x42));
                case "Thargoid_Harvest": return new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x3D));
                case "Thargoid_Controlled": return new SolidColorBrush(Color.FromRgb(0x3B, 0xD1, 0x6F));
                case "Thargoid_Stronghold": return new SolidColorBrush(Color.FromRgb(0x1F, 0xA3, 0x9A));
                case "Thargoid_Recovery": return new SolidColorBrush(Color.FromRgb(0x5A, 0xA9, 0xFF));
                default: return Look.Good;
            }
        }

        private IEnumerable<GalaxyMarker> ThargoidMarkers()
        {
            var all = new Dictionary<string, (string name, double[] pos, string state, string src)>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in thargoidLoaded.Values.Where(s => s.Coords != null && ThargoidWar.IsWarState(s.ThargoidState)))
                all[s.Name] = (s.Name, s.Coords, s.ThargoidState, "Spansh");
            foreach (var s in LocalSystem.Instance.ThargoidSystemsSeen().Where(s => s.Pos != null))
                all[s.Name] = (s.Name, s.Pos, s.State, "your journal, " + s.Time.ToLocalTime().ToString("d MMM yyyy"));
            foreach (var v in all.Values)
                yield return new GalaxyMarker { Name = v.name, X = v.pos[0], Y = v.pos[1], Z = v.pos[2], Kind = "Thargoid", Brush = ThargoidBrush(v.state), Detail = $"Thargoid war: {ThargoidWar.Pretty(v.state)} · from {v.src}" };
        }

        private void EnableThargoidLayer()
        {
            if (!map.Hidden.Remove("Thargoid")) return;
            thargoidTap.Active = true;
            thargoidLabel.Foreground = Look.OnActivePill;
            map.InvalidateVisual();
        }

        private async void LoadThargoid((double x, double z, double r)? around = null)
        {
            thargoidCts?.Cancel();
            thargoidCts = new CancellationTokenSource();
            var token = thargoidCts.Token;
            var (x, z, r) = around ?? map.View;
            var me = Me();
            var radius = Math.Min(Math.Max(r, 100), 1000);
            thargoidStatus.Text = $"Asking Spansh for war systems within {radius:N0} ly of the map centre…";
            try
            {
                var list = await Spansh.SearchThargoidSystemsAsync(new[] { x, me != null ? me[1] : 0, z }, radius, 1500, token);
                if (token.IsCancellationRequested) return;
                foreach (var s in list) thargoidLoaded[s.Name] = s;
                var war = list.Count(s => ThargoidWar.IsWarState(s.ThargoidState));
                thargoidStatus.Text = war == 0
                    ? "Spansh lists no systems in a Thargoid war state there right now. The war ended when Titan Cocijo was destroyed over Earth (18 Dec 3310); if the Thargoids come back, this fills in again."
                    : $"{war:N0} systems in a war state around {x:N0}, {z:N0} (Spansh).";
            }
            catch (Exception)
            {
                if (token.IsCancellationRequested) return;
                thargoidStatus.Text = "Couldn't reach Spansh right now. Showing what your journals recorded.";
            }

            Refresh();
            ShowThargoidLegend();
        }

        private void ShowThargoidLegend()
        {
            side.Children.Clear();
            side.Children.Add(CardHeader("Thargoid war", "Titans and war states"));
            var counts = ThargoidMarkers().GroupBy(m => ThargoidWar.Key(m.Detail.Split('·')[0].Replace("Thargoid war:", "").Trim())).ToDictionary(g => g.Key ?? "", g => g.Count());
            foreach (var st in ThargoidWar.States)
            {
                var dot = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = ThargoidBrush(st.Key), VerticalAlignment = VerticalAlignment.Center };
                dot.Margin = new Thickness(0, 0, 8, 0);
                var text = new DockPanel();
                DockPanel.SetDock(dot, Avalonia.Controls.Dock.Left);
                text.Children.Add(dot);
                text.Children.Add(V(0, T(st.Name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(st.Meaning, 11)));
                var row = Dock(Kit.Dim(counts.TryGetValue(st.Key, out var c) ? c.ToString("N0") : "0", 12), text);
                row.Margin = new Thickness(8, 3);
                side.Children.Add(row);
            }

            var load = Btn("Load war states here", () =>
            {
                EnableThargoidLayer();
                LoadThargoid();
            }, BtnKind.Primary, "Ask Spansh for systems in a Thargoid war state around the map centre");
            load.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(load);
            if (!string.IsNullOrEmpty(thargoidStatus.Text)) side.Children.Add(thargoidStatus);
            side.Children.Add(Kit.Dim("Systems where your journals recorded a war state (the last time you jumped there) are always shown.", 11.5));
            side.Children.Add(Sep());
            side.Children.Add(H("Titans", 14));
            foreach (var t in ThargoidWar.Titans)
            {
                var titan = t;
                var icon = new Border { Width = 16, Height = 16, Child = new GalaxyMap.TitanIconControl(), VerticalAlignment = VerticalAlignment.Center };
                var row = new Tap { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = Look.Surface2,
                    Child = Dock(Kit.Dim(t.Destroyed, 11), Hz(8, icon, V(0, T(t.Name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(t.System, 11)))) };
                ToolTip.SetTip(row, $"Arrived {t.Arrived}, destroyed {t.Destroyed}." + (t.Note != null ? " " + t.Note : "") + " Click to show it on the map.");
                row.Click += () =>
                {
                    var m = map.Markers.FirstOrDefault(x => x.Kind == "Titan" && x.Detail != null && x.Detail.StartsWith("Titan " + titan.Name + " "));
                    if (m == null) return;
                    map.Selected = m;
                    map.Clicked = null;
                    map.CenterOn(m.X, m.Z, Math.Max(1.2, 0));
                    ShowMarker(m);
                };
                row.Paint();
                side.Children.Add(row);
            }

            side.Children.Add(Kit.Dim($"All eight Titans were destroyed in 3310. Cocijo first arrived in {ThargoidWar.CocijoOrigin.System}. Their systems keep the wreck sites (Titan graveyards).", 11.5));
        }

        private static double Sq(double v) => v * v;

        private double? DistanceFromMe(double x, double y, double z)
        {
            var me = map.Me;
            return me == null ? (double?)null : Math.Sqrt(Sq(x - me[0]) + Sq(y - me[1]) + Sq(z - me[2]));
        }

        private string DistanceText(double x, double y, double z)
        {
            var d = DistanceFromMe(x, y, z);
            if (d == null) return "your position is unknown until you jump";
            var range = CommanderTracker.Instance.JumpRange;
            return $"{d.Value:N1} ly from you" + (range > 0 ? $" · ≈ {Math.Ceiling(d.Value / range):N0} jumps at {range:0.0} ly" : "");
        }

        // ------------------------------------------------------------------ side panel

        private void ShowHint()
        {
            side.Children.Clear();
            side.Children.Add(CardHeader("Plan where to go", "Click a system on the map"));
            side.Children.Add(Kit.Dim("Systems you've visited are the small dots, your plotted route is the dashed line. Places, Guardian sites and landmarks have their own markers, your bookmarks are gold flags, and the circle around you is one jump.", 12.5));
            side.Children.Add(Kit.Dim("Copy a name, then paste it into the in-game galaxy map search to plot the route.", 12.5));
        }

        private void ShowMarker(GalaxyMarker m)
        {
            side.Children.Clear();
            side.Children.Add(Chip(m.Kind == "Place" ? "Place" : m.Kind == "Found" ? "Search result" : m.Kind == "Bookmark" ? "🔖 Bookmark" : m.Kind, Look.Surface2, m.Brush ?? Look.Accent));
            if (m.Tag is ShipPosition friend)
            {
                side.Children.Add(T(m.Name, 22, Look.Text, FontWeight.SemiBold));
                side.Children.Add(T(friend.System, 15, Look.Text, FontWeight.Medium));
                side.Children.Add(T(char.ToUpper(friend.Where[0]) + friend.Where.Substring(1), 13, Look.AccentText, FontWeight.Medium));
                if (!string.IsNullOrEmpty(friend.Ship)) side.Children.Add(KeyValue("Ship", (friend.ShipName != null ? friend.ShipName + " · " : "") + friend.Ship));
                side.Children.Add(KeyValue("Updated", friend.Age + " · from " + friend.Source));
                side.Children.Add(T(DistanceText(m.X, m.Y, m.Z), 13, Look.AccentText, FontWeight.Medium));
                var fly = Btn("Their ship in 3D ⧉", () => SystemMapWindow.OpenFor(friend), BtnKind.Primary, "Open their system's 3D map and fly to their ship");
                fly.HorizontalAlignment = HorizontalAlignment.Stretch;
                side.Children.Add(fly);
                var row = new WrapPanel();
                foreach (var b in new[] { Btn("⧉ Copy system name", () => CopyName(friend.System), BtnKind.Soft), Btn("All friends", ShowFriends, BtnKind.Ghost) })
                {
                    b.Margin = new Thickness(0, 0, 6, 6);
                    row.Children.Add(b);
                }

                side.Children.Add(row);
                return;
            }

            if (rangeSystems != null && m.Kind == "InRange")
            {
                var back = Btn("← Back to the 15 ly list", ShowRangeList, BtnKind.Ghost);
                back.HorizontalAlignment = HorizontalAlignment.Left;
                side.Children.Add(back);
            }

            side.Children.Add(T(m.Name, 22, Look.Text, FontWeight.SemiBold));
            if (!string.IsNullOrEmpty(m.Detail)) side.Children.Add(T(m.Detail, 13, Look.Dim));
            side.Children.Add(T(DistanceText(m.X, m.Y, m.Z), 13, Look.AccentText, FontWeight.Medium));
            side.Children.Add(Kit.Dim($"X {m.X:N2} · Y {m.Y:N2} · Z {m.Z:N2}", 11.5));
            var copy = Btn("⧉  Copy system name", () => CopyName(m.Name), BtnKind.Primary);
            copy.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(copy);
            var marker = m;
            var range = Btn("⌂  Systems within 15 ly (colonisation)", () => ShowColonyRange(marker.Name, marker.Address, new[] { marker.X, marker.Y, marker.Z }), BtnKind.Soft,
                "List every system within 15 ly of this one with colonised / claimable status, and show the range on the map");
            range.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(range);
            var more = new WrapPanel();
            foreach (var b in new[]
            {
                Btn("Nearby", () => Shell.Instance.Open<NearbyPage>("exploration", "nearby")?.ShowSearch(m.Name), BtnKind.Soft, "Systems around it with bio, valuable bodies, stations…"),
                m.Address > 0 ? Btn("Layout ⧉", () => LayoutWindow.Open(m.Address, m.Name), BtnKind.Soft, "Bodies and stations in their own window") : null,
                Btn("3D map ⧉", () => SystemMapWindow.Open(m.Address, m.Name), BtnKind.Soft, "3D orrery of the system: stars, planets, moons, stations, settlements"),
                Btn("EDSM", () => Open("https://www.edsm.net/en/search/systems/index/name/" + Uri.EscapeDataString(m.Name)), BtnKind.Ghost),
                Btn("Inara", () => Open("https://inara.cz/elite/starsystem/?search=" + Uri.EscapeDataString(m.Name)), BtnKind.Ghost)
            }.Where(b => b != null))
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                more.Children.Add(b);
            }

            side.Children.Add(more);
            var visited = m.Kind != "Visited" ? VisitedDb.Instance.Get(m.Address, m.Name) : null;
            if (visited != null) side.Children.Add(Info("you've been here: " + visited.Summary));
            var marked = SystemBookmarks.Instance.SystemOnly(m.Address, m.Name);
            var markBtn = Btn(marked != null ? "🔖 Edit bookmark" : "☆ Bookmark", () => _ = BookmarkDialog.Open(this, m.Name, m.Address, SystemInfoCard.Cached(m.Name), null, new[] { m.X, m.Y, m.Z }),
                marked != null ? BtnKind.Soft : BtnKind.Ghost, "Mark this system to come back to, with a note on why (saved in ED Toolbox; shows on this map)");
            markBtn.HorizontalAlignment = HorizontalAlignment.Left;
            side.Children.Add(markBtn);
            var notes = BookmarkDialog.NotesFor(m.Name, m.Address, SystemInfoCard.Cached(m.Name), this);
            if (notes != null) side.Children.Add(notes);
            var info = new StackPanel { Spacing = 6 };
            side.Children.Add(Sep());
            side.Children.Add(H("System info", 14));
            side.Children.Add(info);
            LoadSide(m, info);
            var discovery = new StackPanel { Spacing = 4 };
            side.Children.Add(discovery);
            DiscoveryInfo.FillSystem(discovery, m.Name, m.Address, () => side.Children.Contains(discovery));
            NearbyKnown(m.X, m.Y, m.Z, m);
        }

        private async void LoadSide(GalaxyMarker m, StackPanel info)
        {
            sideCts?.Cancel();
            var my = sideCts = new CancellationTokenSource();
            var cached = SystemInfoCard.Cached(m.Name);
            if (cached != null)
            {
                SystemInfoCard.Fill(info, cached, false);
                return;
            }

            info.Children.Add(Kit.Dim("Loading from Spansh…", 11.5));
            try
            {
                var l = await SystemInfoCard.LoadAsync(m.Name, m.Address, my.Token);
                if (my.IsCancellationRequested) return;
                info.Children.Clear();
                if (l == null)
                {
                    SystemInfoCard.PointsOfInterest(info, m.Name);
                    info.Children.Add(Kit.Dim("Spansh has no data for this system: possibly undiscovered.", 11.5));
                }
                else SystemInfoCard.Fill(info, l, false);
            }
            catch (OperationCanceledException)
            {
                // another system
            }
            catch (Exception ex)
            {
                if (my.IsCancellationRequested) return;
                info.Children.Clear();
                SystemInfoCard.PointsOfInterest(info, m.Name);
                info.Children.Add(Kit.Dim("Couldn't load: " + ex.GetBaseException().Message, 11.5));
            }
        }

        // ------------------------------------------------------------------ friends

        private void ShowFriends()
        {
            if (map.Hidden.Remove("Friend")) Refresh();
            side.Children.Clear();
            var fr = Friends.Instance;
            side.Children.Add(CardHeader("Friends", "Their ships on the Galaxy map and in the 3D system map"));

            // you
            var me = fr.Me();
            if (!string.IsNullOrEmpty(me.System))
            {
                var you = new Tap { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = Look.Surface2,
                    Child = Dock(Btn("3D ⧉", () => SystemMapWindow.OpenCurrent(), BtnKind.Ghost, "Your system in 3D, with your ship"),
                        V(0, T("You · " + me.System, 13, Orrery.MeBrush, FontWeight.SemiBold, false), Kit.Dim(me.Where, 11))) };
                you.Click += CenterOnMe;
                you.Paint();
                side.Children.Add(you);
            }

            // everyone we know about
            var positions = fr.Positions();
            foreach (var p in positions)
            {
                var pos = p;
                var row = new Tap { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = Look.Surface2,
                    Child = Dock(Hz(4, Btn("3D ⧉", () => SystemMapWindow.OpenFor(pos), BtnKind.Ghost, "Their system in 3D, flying to their ship")),
                        V(0, T("CMDR " + p.Commander, 13, Orrery.FriendBrush, FontWeight.SemiBold, false), Kit.Dim($"{p.System} · {p.Where}", 11), Kit.Dim($"{p.Age} · {p.Source}", 10.5))) };
                row.Click += () =>
                {
                    if (pos.StarPos == null) return;
                    var mk = map.Markers.FirstOrDefault(x => x.Tag is ShipPosition sp && sp.Commander == pos.Commander);
                    map.CenterOn(pos.StarPos[0], pos.StarPos[2], 2);
                    if (mk != null)
                    {
                        map.Selected = mk;
                        map.InvalidateVisual();
                        ShowMarker(mk);
                    }
                };
                row.Paint();
                side.Children.Add(row);
            }

            var waiting = fr.List.Where(f => !positions.Any(p => string.Equals(p.Commander, f.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var f in waiting) side.Children.Add(Kit.Dim("CMDR " + f.Name + ": no position yet" + (fr.UseEdsm ? " (EDSM has none, or their profile is private)" : ""), 11.5));
            if (positions.Count == 0 && waiting.Count == 0 && string.IsNullOrEmpty(me.System)) side.Children.Add(Kit.Dim("No friends yet. Add them below.", 12));

            // EDSM friends list
            side.Children.Add(Sep());
            side.Children.Add(H("Friends on EDSM", 14));
            side.Children.Add(Kit.Dim("For friends who send their flights to EDSM (EDMC, EDDiscovery…). Their EDSM profile must be public, or they give you their EDSM API key. Checked every 90 seconds; EDSM knows the system and station, not where they are inside the system.", 11.5));
            foreach (var f in fr.List)
            {
                var name = f.Name;
                side.Children.Add(Dock(Btn("✕", () =>
                {
                    Friends.Instance.RemoveFriend(name);
                    ShowFriends();
                }, BtnKind.Ghost, "Remove"), T("CMDR " + f.Name + (string.IsNullOrEmpty(f.EdsmApiKey) ? "" : "  ·  API key set"), 12.5, Look.Text, FontWeight.Medium, false)));
            }

            var nameBox = Input("Commander name");
            var keyBox = Input("EDSM API key (optional)");
            var add = Btn("Add friend", () =>
            {
                Friends.Instance.AddFriend(nameBox.Text, keyBox.Text);
                ShowFriends();
            }, BtnKind.Primary);
            nameBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) add.Fire();
            };
            side.Children.Add(nameBox);
            side.Children.Add(keyBox);
            side.Children.Add(add);
            var edsm = new CheckBox { Content = "Look my friends up on EDSM", IsChecked = fr.UseEdsm };
            edsm.IsCheckedChanged += (s, e) => Friends.Instance.SetUseEdsm(edsm.IsChecked == true);
            side.Children.Add(edsm);
            if (!string.IsNullOrEmpty(fr.EdsmStatus)) side.Children.Add(Kit.Dim(fr.EdsmStatus, 11));

            // live sharing
            side.Children.Add(Sep());
            side.Children.Add(H("Live with ED Toolbox friends", 14));
            side.Children.Add(Kit.Dim("Everyone in the group uses the same group code. ED Toolbox then shares your system, station, the body you're at and your spot on the surface as you play, and shows theirs. Positions are encrypted with the code before they leave your PC, so the relay (ntfy.sh, free) only passes on unreadable data.", 11.5));
            var code = Input("Group code", fr.LiveCode);
            var server = Input("Relay server", fr.LiveServer);
            ToolTip.SetTip(server, "An ntfy server. ntfy.sh is free; your group can also run its own and put its address here.");
            var share = new CheckBox { Content = "Share my position live with this group", IsChecked = fr.ShareLive };
            var liveStatus = Kit.Dim("Live: " + fr.LiveStatus, 11);
            void Apply()
            {
                if (share.IsChecked == true && string.IsNullOrWhiteSpace(code.Text)) code.Text = Friends.NewCode();
                Friends.Instance.SetLive(share.IsChecked == true, code.Text, server.Text);
                liveStatus.Text = "Live: " + Friends.Instance.LiveStatus;
            }

            share.IsCheckedChanged += (s, e) => Apply();
            var codeRow = new WrapPanel();
            foreach (var b in new[]
            {
                Btn("New code", () =>
                {
                    code.Text = Friends.NewCode();
                    if (share.IsChecked == true) Apply();
                }, BtnKind.Soft, "Make a new random group code and send it to your friends"),
                Btn("⧉ Copy code", () => Copy(this, code.Text ?? ""), BtnKind.Ghost),
                Btn("Use this code", Apply, BtnKind.Ghost, "Join the group with the code you typed or pasted")
            })
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                codeRow.Children.Add(b);
            }

            side.Children.Add(code);
            side.Children.Add(codeRow);
            side.Children.Add(share);
            side.Children.Add(server);
            side.Children.Add(liveStatus);
        }

        private void ShowPoint(double x, double z)
        {
            side.Children.Clear();
            var y = map.Me?[1] ?? 0;
            side.Children.Add(CardHeader("Empty space", $"X {x:N0} · Z {z:N0}"));
            side.Children.Add(T(DistanceText(x, y, z), 13, Look.AccentText, FontWeight.Medium));
            var radius = Math.Max(10, Math.Min(100, 40 / Math.Max(0.4, map.Bounds.Width > 0 ? 1 : 1)));
            var find = Btn("Find systems here", () => FindAround(x, y, z, 50), BtnKind.Primary, "Look up real systems within 50 ly of this point (Spansh)");
            find.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(find);
            side.Children.Add(Kit.Dim("Uses your current height in the galaxy (Y). Results appear on the map, ready to copy.", 11.5));
            NearbyKnown(x, y, z, null);
        }

        private void NearbyKnown(double x, double y, double z, GalaxyMarker except)
        {
            var near = map.Markers.Where(m => m != except && m.Kind != "Visited" || (m != except && m.Kind == "Visited"))
                          .Select(m => (m, d: Math.Sqrt(Sq(m.X - x) + Sq(m.Y - y) + Sq(m.Z - z))))
                          .Where(t => t.m != except).OrderBy(t => t.d).Take(8).ToList();
            if (near.Count == 0) return;
            side.Children.Add(Sep());
            side.Children.Add(H("Closest on the map", 14));
            foreach (var (m, d) in near)
            {
                var row = new Tap { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = Look.Surface2, Child = Dock(T($"{d:N1} ly", 12.5, Look.Dim, FontWeight.Medium, false), V(0, T(m.Name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(m.Kind == "Visited" ? "visited" : m.Detail ?? m.Kind, 11))) };
                var marker = m;
                row.Click += () =>
                {
                    map.Selected = marker;
                    map.Clicked = null;
                    map.InvalidateVisual();
                    ShowMarker(marker);
                };
                row.Paint();
                side.Children.Add(row);
            }
        }

        // ------------------------------------------------------------------ hover card

        private void OnHover(GalaxyMarker m, Point at)
        {
            hovered = m;
            hoverAt = at;
            hoverTimer.Stop();
            if (m == null || map.Measure.On)
            {
                HideHover();
                return;
            }

            hoverTimer.Start();
        }

        private void HideHover()
        {
            hoverCts?.Cancel();
            hoverCard.IsVisible = false;
        }

        private void ShowHover()
        {
            var m = hovered;
            if (m == null) return;
            hoverCts?.Cancel();
            var my = hoverCts = new CancellationTokenSource();
            var body = new StackPanel { Spacing = 6 };
            hoverCard.Background = Look.Surface;
            hoverCard.BorderBrush = Look.Line;
            hoverCard.BoxShadow = Look.CardShadow;
            hoverCard.Child = body;
            Header(body, m);
            var cached = SystemInfoCard.Cached(m.Name);
            if (cached != null) SystemInfoCard.Fill(body, cached, true);
            else body.Children.Add(Kit.Dim("Loading system info…", 11.5));
            hoverCard.IsVisible = true;
            Place();
            if (cached == null) LoadHover(m, body, my);
        }

        private void Header(StackPanel body, GalaxyMarker m)
        {
            body.Children.Add(Dock(Chip(m.Kind == "Place" ? "Place" : m.Kind == "Found" ? "Search result" : m.Kind, Look.Surface2, m.Brush ?? Look.Accent, 10.5), T(m.Name, 16, Look.Text, FontWeight.SemiBold)));
            body.Children.Add(T(DistanceText(m.X, m.Y, m.Z), 12, Look.AccentText, FontWeight.Medium));
            if (!string.IsNullOrEmpty(m.Detail) && m.Kind != "Visited") body.Children.Add(Kit.Dim(m.Detail, 11.5));
            var visited = VisitedDb.Instance.Get(m.Address, m.Name);
            if (visited != null) body.Children.Add(Kit.Dim("You: " + visited.Summary, 11.5));
            if (m.Kind != "Bookmark")
                foreach (var bm in SystemBookmarks.Instance.ForSystem(m.Address, m.Name).Take(3))
                    body.Children.Add(T("🔖 " + (bm.IsBody ? bm.ShortBody + ": " : "") + (bm.Reason ?? "") + (bm.Reason != null && !string.IsNullOrEmpty(bm.Note) ? " · " : "") + (bm.Note ?? ""), 11.5, Look.Warn));
            var who = DiscoveryInfo.ShortLine(DiscoveryInfo.Cached(m.Name));
            if (who != null) body.Children.Add(Kit.Dim("⚑ " + who + " (EDSM)", 11.5));
        }

        private async void LoadHover(GalaxyMarker m, StackPanel body, CancellationTokenSource my)
        {
            try
            {
                var l = await SystemInfoCard.LoadAsync(m.Name, m.Address, my.Token);
                if (my.IsCancellationRequested || hovered != m) return;
                body.Children.RemoveAt(body.Children.Count - 1);
                if (l == null) body.Children.Add(Kit.Dim("Spansh has no data: possibly undiscovered.", 11.5));
                else SystemInfoCard.Fill(body, l, true);
                Place();
            }
            catch (OperationCanceledException)
            {
                // moved on
            }
            catch (Exception ex)
            {
                if (my.IsCancellationRequested || body.Children.Count == 0) return;
                body.Children.RemoveAt(body.Children.Count - 1);
                body.Children.Add(Kit.Dim("Couldn't load system info: " + ex.GetBaseException().Message, 11.5));
                Place();
            }
        }

        /// <summary>Next to the marker, flipped / clamped to stay inside the map.</summary>
        private void Place()
        {
            hoverCard.Measure(new Size(hoverCard.Width, double.PositiveInfinity));
            var w = hoverCard.Width;
            var h = hoverCard.DesiredSize.Height;
            var areaW = map.Bounds.Width;
            var areaH = map.Bounds.Height;
            var x = hoverAt.X + 18;
            if (x + w > areaW - 8) x = hoverAt.X - 18 - w;
            var y = hoverAt.Y - 24;
            y = Math.Max(8, Math.Min(y, areaH - h - 8));
            Canvas.SetLeft(hoverCard, Math.Max(8, x));
            Canvas.SetTop(hoverCard, y);
        }

        private void CopyName(string name)
        {
            Copy(this, name);
            subtitle = $"\"{name}\" copied: paste it into the galaxy map search in game";
            NotifyHeader();
        }

        // ------------------------------------------------------------------ search

        private async void Find(string text)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text)) return;
            var hit = map.Markers.FirstOrDefault(m => string.Equals(m.Name, text, StringComparison.OrdinalIgnoreCase)) ??
                      map.Markers.Where(m => m.Name != null && m.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(m => m.Name.Length).FirstOrDefault();
            if (hit == null)
            {
                subtitle = $"Looking up \"{text}\"…";
                NotifyHeader();
                try
                {
                    await Edsm.FetchCoordinatesAsync(new[] { text });
                }
                catch
                {
                    // shown below
                }

                var c = Edsm.CachedCoordinates(text);
                if (c == null)
                {
                    subtitle = $"\"{text}\" isn't known (check the spelling, or the system may be undiscovered)";
                    NotifyHeader();
                    return;
                }

                hit = new GalaxyMarker { Name = text, X = c[0], Y = c[1], Z = c[2], Kind = "Found", Detail = "search result", Brush = Look.Purple };
                found.Add(hit);
                Refresh();
            }

            map.Selected = hit;
            map.Clicked = null;
            map.CenterOn(hit.X, hit.Z, Math.Max(0.5, 0.0));
            ShowMarker(hit);
        }

        private async void FindAround(double x, double y, double z, double radius)
        {
            cts?.Cancel();
            var my = cts = new CancellationTokenSource();
            subtitle = $"Finding systems within {radius:0} ly of that point…";
            NotifyHeader();
            try
            {
                var (systems, _) = await Spansh.SearchSystemsAsync(null, new[] { x, y, z }, radius, 60, my.Token);
                if (my.IsCancellationRequested) return;
                found.RemoveAll(f => f.Detail != "search result");
                foreach (var s in systems.Where(s => s.Coords != null))
                    found.Add(new GalaxyMarker { Name = s.Name, X = s.Coords[0], Y = s.Coords[1], Z = s.Coords[2], Kind = "Found", Address = s.Id64, Brush = Look.Purple,
                        Detail = $"{s.MainStar ?? "?"} · {s.BodyCount} bodies" + (s.BioSignals > 0 ? $" · {s.BioSignals} bio" : "") + (s.ValuableBodies > 0 ? $" · {s.ValuableBodies} valuable" : "") + (s.Population > 0 ? " · populated" : "") });
                Refresh();
                subtitle = systems.Count == 0 ? "No known systems there: try somewhere closer to stars or a bigger zoom" : $"{systems.Count} systems found near that point: click one to copy its name";
                NotifyHeader();
                if (systems.Count > 0) NearbyKnown(x, y, z, null);
            }
            catch (OperationCanceledException)
            {
                // newer search
            }
            catch (Exception ex)
            {
                subtitle = "Search failed: " + ex.GetBaseException().Message;
                NotifyHeader();
            }
        }
    }
}
