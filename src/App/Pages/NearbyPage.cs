using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Systems around you (default radius: your ship's jump range) with exobiology, valuable bodies, signals,
    /// settlements, powerplay and services (material traders, tech brokers, interstellar factors…). Spansh / EDDN data.
    /// </summary>
    public class NearbyPage : Page, ISearchTarget
    {
        private class Item
        {
            public NearSystem S;
        }

        private static readonly string[] FilterNames = { "Exobiology", "Valuable bodies", "Geological", "Material trader", "Tech broker", "Interstellar factors", "Settlements", "Large pad", "Powerplay", "Thargoid / Guardian", "Not visited" };
        private readonly TextBox centre = Input("System to search around", null, 280);
        private readonly TextBox radius = Input("ly", null, 90);
        private readonly CheckBox follow = new CheckBox { Content = "Follow me", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBox filterText = Input("Filter by name, power, faction, genus…", null, 260);
        private readonly HashSet<string> active = new HashSet<string>();
        private readonly ItemsControl list = new ItemsControl();
        private readonly SystemTree tree = new SystemTree(false);
        private readonly TextBlock treeTitle = H("Pick a system");
        private readonly TextBlock treeStatus = Kit.Dim("", 11.5);
        private List<NearSystem> systems = new List<NearSystem>();
        private CancellationTokenSource cts;
        private string lastFrom, subtitle = "";
        private NearSystem selected;
        private Tap activeTap;
        private readonly DispatcherTimer followTimer;

        public override string Title => "Nearby";
        public override string Subtitle => subtitle;

        public NearbyPage()
        {
            var search = Btn("Search", RunSearch, BtnKind.Primary);
            centre.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) RunSearch();
            };
            radius.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) RunSearch();
            };
            var bar = new WrapPanel();
            foreach (var c in new Control[] { centre, radius, Btn("1 jump", () => SetRadius(1), BtnKind.Ghost), Btn("2 jumps", () => SetRadius(2), BtnKind.Ghost), search, follow })
            {
                c.Margin = new Thickness(0, 0, 8, 8);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            var chips = new WrapPanel();
            foreach (var name in FilterNames)
            {
                var label = T(name, 12.5, Look.Text, FontWeight.Medium, false);
                var tap = new Tap { Child = label, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Margin = new Thickness(0, 0, 6, 6) };
                var n = name;
                tap.Click += () =>
                {
                    if (!active.Remove(n)) active.Add(n);
                    tap.Active = active.Contains(n);
                    label.Foreground = tap.Active ? Look.OnActivePill : Look.Text;
                    Apply();
                };
                tap.Paint();
                chips.Children.Add(tap);
            }

            filterText.Margin = new Thickness(0, 0, 0, 6);
            filterText.TextChanged += (s, e) => Apply();
            chips.Children.Add(filterText);

            list.ItemsPanel = new FuncTemplate<Panel>(() => new VirtualizingStackPanel());
            list.ItemTemplate = new FuncDataTemplate<Item>((item, ns) => item == null ? new Border() : Row(item.S));
            var listScroll = Scroll(list);
            listScroll.Padding = new Thickness(0, 0, 12, 0);
            tree.StatusChanged += s => treeStatus.Text = s;
            tree.Clear("Select a system on the left to see its bodies, stations, settlements and signals.");
            var treeCard = Card(V(10, Dock(Btn("Copy name", () => { if (selected != null) Copy(this, selected.Name); }, BtnKind.Ghost), V(2, treeTitle, treeStatus)), tree), 18);
            var body = Cols("*,*", 18, listScroll, treeCard);
            Content = Toolbar(V(4, bar, chips), body);

            followTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            followTimer.Tick += (s, e) => FollowTick();
        }

        protected override void OnShown()
        {
            followTimer.Start();
            if (string.IsNullOrWhiteSpace(centre.Text)) centre.Text = CommanderTracker.Instance.System ?? LiveJournal.Instance.System.Name ?? "";
            if (string.IsNullOrWhiteSpace(radius.Text)) SetRadius(1);
            if (systems.Count == 0 && !string.IsNullOrWhiteSpace(centre.Text)) RunSearch();
        }

        protected override void OnHidden() => followTimer.Stop();

        public void ShowSearch(string system)
        {
            if (string.IsNullOrWhiteSpace(system)) return;
            centre.Text = system.Trim();
            if (string.IsNullOrWhiteSpace(radius.Text)) SetRadius(1);
            RunSearch();
        }

        private void SetRadius(int jumps)
        {
            var range = CommanderTracker.Instance.JumpRange;
            if (range <= 0) range = 20;
            radius.Text = Math.Min(100, Math.Round(range * jumps, 1)).ToString(CultureInfo.InvariantCulture);
        }

        private void FollowTick()
        {
            if (follow.IsChecked != true || cts != null) return;
            var here = CommanderTracker.Instance.System;
            if (string.IsNullOrEmpty(here) || string.Equals(here, lastFrom, StringComparison.OrdinalIgnoreCase)) return;
            if (lastFrom != null && !string.Equals(centre.Text?.Trim(), lastFrom, StringComparison.OrdinalIgnoreCase)) return;
            centre.Text = here;
            RunSearch();
        }

        private async void RunSearch()
        {
            var from = centre.Text?.Trim();
            if (string.IsNullOrEmpty(from)) from = CommanderTracker.Instance.System;
            if (string.IsNullOrEmpty(from))
            {
                subtitle = "Type a system name to search around";
                NotifyHeader();
                return;
            }

            if (!double.TryParse(radius.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) || r <= 0) r = 20;
            r = Math.Min(100, r);
            cts?.Cancel();
            var my = cts = new CancellationTokenSource();
            lastFrom = from;
            centre.Text = from;
            double[] coords = null;
            if (string.Equals(from, LiveJournal.Instance.System.Name, StringComparison.OrdinalIgnoreCase)) coords = LiveJournal.Instance.System.StarPos;
            coords ??= Edsm.CachedCoordinates(from);
            subtitle = $"Searching within {r:0.#} ly of {from}…";
            NotifyHeader();
            try
            {
                var systemsTask = Spansh.SearchSystemsAsync(from, coords, r, 500, my.Token);
                var signalsTask = Spansh.SearchSignalBodiesAsync(from, coords, r, 1500, my.Token);
                var (found, total) = await systemsTask;
                Dictionary<long, List<SignalBody>> signals = null;
                try
                {
                    signals = await signalsTask;
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    // systems still useful without signals
                }

                if (my.IsCancellationRequested) return;
                if (signals != null)
                    foreach (var s in found)
                        if (signals.TryGetValue(s.Id64, out var bodies)) s.SignalBodies = bodies;
                systems = found.OrderBy(s => s.Distance).ToList();
                Apply();
                subtitle = $"{systems.Count}{(total > systems.Count ? " of " + total : "")} systems within {r:0.#} ly of {from}   ·   {systems.Count(s => s.BioSignals > 0)} with exobiology   ·   {systems.Count(s => s.ValuableBodies > 0)} with valuable bodies";
                NotifyHeader();
            }
            catch (OperationCanceledException)
            {
                // superseded
            }
            catch (Exception ex)
            {
                if (!my.IsCancellationRequested)
                {
                    subtitle = "Search failed: " + ex.GetBaseException().Message + (coords == null ? " (check the spelling)" : "");
                    NotifyHeader();
                }
            }
            finally
            {
                if (ReferenceEquals(cts, my)) cts = null;
            }
        }

        private bool On(string name) => active.Contains(name);

        private void Apply()
        {
            var text = filterText.Text?.Trim();
            list.ItemsSource = systems.Where(s =>
            {
                if (On("Exobiology") && s.BioSignals == 0) return false;
                if (On("Valuable bodies") && s.ValuableBodies == 0) return false;
                if (On("Geological") && s.GeoSignals == 0) return false;
                if (On("Material trader") && !s.Has("Material Trader")) return false;
                if (On("Tech broker") && !s.Has("Technology Broker")) return false;
                if (On("Interstellar factors") && !s.Has("Interstellar Factors Contact")) return false;
                if (On("Settlements") && s.Settlements == 0) return false;
                if (On("Large pad") && !s.Stations.Any(st => st.LargePads > 0 && !st.IsCarrier)) return false;
                if (On("Powerplay") && !s.HasPowerplay) return false;
                if (On("Thargoid / Guardian") && s.ThargoidSignals + s.GuardianSignals == 0) return false;
                if (On("Not visited") && VisitedDb.Instance.Get(s.Id64, s.Name) != null) return false;
                if (!string.IsNullOrEmpty(text))
                {
                    var hay = string.Join(" ", s.Name, s.ControllingPower, string.Join(" ", s.Powers), s.Faction, s.Allegiance, s.MainStar, string.Join(" ", s.SignalBodies.SelectMany(b => b.Genuses)), string.Join(" ", s.Stations.Select(st => st.Name)));
                    if (hay.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) return false;
                }

                return true;
            }).Select(s => new Item { S = s }).ToList();
        }

        private static bool Scoopable(string subType) => !string.IsNullOrEmpty(subType) && "OBAFGKM".IndexOf(subType[0]) >= 0 && (subType.Length == 1 || subType[1] == ' ' || subType[1] == '(');

        private Control Row(NearSystem s)
        {
            var chips = new WrapPanel();
            void Add(Border c)
            {
                c.Margin = new Thickness(0, 4, 6, 0);
                chips.Children.Add(c);
            }

            if (Scoopable(s.MainStar)) Add(Info("scoop"));
            if (s.BioSignals > 0) Add(Good($"{s.BioSignals} bio on {s.BioBodies}"));
            if (s.GeoSignals > 0) Add(Warn($"{s.GeoSignals} geo"));
            if (s.ValuableBodies > 0) Add(AccentChip($"★ {s.ValuableBodies} valuable"));
            if (s.Has("Material Trader")) Add(AccentChip("Mat trader"));
            if (s.Has("Technology Broker")) Add(AccentChip("Tech broker"));
            if (s.Has("Interstellar Factors Contact")) Add(AccentChip("IF"));
            if (s.Settlements > 0) Add(Chip($"{s.Settlements} settlements"));
            if (s.ThargoidSignals + s.GuardianSignals > 0) Add(Warn("Thargoid / Guardian"));
            if (!string.IsNullOrEmpty(s.ControllingPower)) Add(Chip(s.ControllingPower));
            var visited = VisitedDb.Instance.Get(s.Id64, s.Name);
            if (visited != null) Add(Info(visited.FullyScanned ? "✓ scanned" : "visited"));

            var right = V(0, T($"{s.Distance:N1} ly", 15, Look.Text, FontWeight.SemiBold, false), Kit.Dim(s.Value > 0 ? ShortCr(s.Value) : "", 11.5));
            right.HorizontalAlignment = HorizontalAlignment.Right;
            ((Control)right.Children[0]).HorizontalAlignment = HorizontalAlignment.Right;
            ((Control)right.Children[1]).HorizontalAlignment = HorizontalAlignment.Right;
            var left = V(0, T(s.Name, 14, Look.Text, FontWeight.SemiBold, false), Kit.Dim($"{s.MainStar ?? "unknown star"} · {s.BodyCount} bodies" + (s.Population > 0 ? " · populated" : ""), 11.5), chips);
            var tap = new Tap { Child = Dock(right, left), Padding = new Thickness(16, 12), CornerRadius = new CornerRadius(16), Normal = Look.Surface, Margin = new Thickness(0, 0, 0, 8), ActiveBrush = Look.AccentSoft };
            tap.Active = selected == s;
            tap.Click += async () =>
            {
                selected = s;
                if (activeTap != null) activeTap.Active = false;
                activeTap = tap;
                tap.Active = true;
                treeTitle.Text = s.Name;
                await tree.LoadAsync(s.Id64, s.Name);
            };
            tap.DoubleTapped += (o, e) => Copy(this, s.Name);
            ToolTip.SetTip(tap, "Click for the system layout · double-click copies the name");
            tap.Paint();
            return tap;
        }
    }
}
