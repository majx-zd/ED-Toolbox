using System;
using System.Collections.Generic;
using System.Linq;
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
    /// The galaxy map in 3D, in its own window: the same layers as the Galaxy page (Powerplay, colonies, POI, Guardian,
    /// Titans, bookmarks, friends, you…) at their real heights, with their own layer filters. Markers come from the
    /// Galaxy page and follow it live; layers that need Spansh data are loaded through the page.
    /// </summary>
    public class Galaxy3DWindow : Window
    {
        private static Galaxy3DWindow open;

        private readonly GalaxyPage page;
        private readonly Galaxy3DMap map = new Galaxy3DMap();
        private readonly StackPanel side = new StackPanel { Spacing = 8 };
        private readonly TextBlock status = Kit.Dim("", 11.5);
        private readonly TextBox search = Input("Find on the map…", null, 220);
        private readonly Dictionary<string, (Tap tap, TextBlock label)> pills = new Dictionary<string, (Tap, TextBlock)>();
        private readonly Action onMarkers;

        /// <summary>Opens the window (or brings the open one to the front).</summary>
        public static void Show(GalaxyPage page)
        {
            if (open != null)
            {
                open.Activate();
                return;
            }

            open = new Galaxy3DWindow(page);
            open.Closed += (s, e) => open = null;
            open.Show();
        }

        private Galaxy3DWindow(GalaxyPage page)
        {
            this.page = page;
            Title = "ED Toolbox · 3D galaxy map";
            Width = 1400;
            Height = 880;
            MinWidth = 900;
            MinHeight = 560;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);

            var title = Title("3D galaxy map");
            title.FontSize = 28;
            search.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) Find(search.Text);
            };
            var head = Dock(Hz(8,
                    search,
                    Btn("Find", () => Find(search.Text), BtnKind.Dark),
                    Btn("◎ Me", FlyToMe, BtnKind.Soft, "Fly to your position"),
                    Btn("Sol", () => map.FlyTo(0, 0, 0, 900), BtnKind.Soft, "Fly to Sol and the bubble"),
                    Btn("Whole galaxy", map.FitGalaxy, BtnKind.Soft, "Show the whole galaxy (Home)"),
                    Btn("Top", map.TopView, BtnKind.Ghost, "Look straight down on the galactic plane, like the 2D map"),
                    Btn("Side", map.SideView, BtnKind.Ghost, "Look along the galactic plane to see heights")),
                V(0, title, status));
            head.Margin = new Thickness(0, 0, 0, 10);

            // layer filters: start the same as the 2D map
            var bar = new WrapPanel();
            void Add(Control c)
            {
                c.Margin = new Thickness(0, 0, 6, 6);
                c.VerticalAlignment = VerticalAlignment.Center;
                bar.Children.Add(c);
            }

            foreach (var h in page.MapHidden) map.Hidden.Add(h);
            foreach (var layer in GalaxyPage.LayerKeys) Add(LayerPill(layer));
            Add(Gap());
            Add(Toggle("Stalks", true, "Lines from each marker to the galactic plane, so you can read heights", v => map.Stalks = v));
            Add(Toggle("Grid", true, "Grid on the plane at the height you're looking at", v => map.ShowGrid = v));
            Add(Toggle("📏 Measure", false, "Ruler: click a marker to start (it snaps to it), then click a second one, or drag from one to the other. Shows the 3D distance in ly. Esc clears.", v =>
            {
                map.Measure.On = v;
                if (!v) map.Measure.Clear();
                map.Focus();
            }));
            Add(Toggle("Stars", true, "The stylised Milky Way star cloud (a picture, not real star data)", v => map.ShowGalaxy = v));
            Add(Gap());
            var powers = new ComboBox { MinWidth = 180, ItemsSource = page.PowerFilterItems, SelectedIndex = page.PowerFilterIndex };
            powers.SelectionChanged += (s, e) => page.PowerFilterIndex = powers.SelectedIndex;
            ToolTip.SetTip(powers, "Which power's systems to show on the Powerplay layer (same as on the 2D map)");
            Add(powers);
            Add(Btn("Load around view", LoadHere, BtnKind.Soft, "Fetch Powerplay territory and Thargoid war systems from Spansh around the point you're looking at (for the layers that are on)"));

            map.MarkerClicked += ShowMarker;
            var mapCard = new Border { CornerRadius = new CornerRadius(20), ClipToBounds = true, Child = map, BoxShadow = Look.CardShadow, Background = Brushes.Black };
            var help = Kit.Dim("Left drag = move · right drag (or Shift + drag) = rotate · scroll = zoom at the pointer · double-click a marker to fly to it · 📏 Measure: click two markers for the 3D distance · arrow keys rotate, +/- zoom, Home = whole galaxy. The star cloud is a stylised picture; markers sit at their real X / Y / Z.", 11);
            help.Margin = new Thickness(0, 8, 0, 0);
            var left = new DockPanel();
            DockPanel.SetDock(help, Avalonia.Controls.Dock.Bottom);
            left.Children.Add(help);
            left.Children.Add(mapCard);
            var sideScroll = Scroll(side);
            sideScroll.Padding = new Thickness(0, 0, 10, 0);

            var root = new DockPanel { Margin = new Thickness(24, 16, 24, 18) };
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top);
            root.Children.Add(head);
            root.Children.Add(bar);
            root.Children.Add(Cols("*,340", 16, left, Card(sideScroll, 16)));
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };

            onMarkers = () => Ui(Pull);
            page.MarkersChanged += onMarkers;
            Closed += (s, e) => page.MarkersChanged -= onMarkers;
            Pull();
            ShowLegend();
            Opened += (s, e) =>
            {
                if (map.Me != null) map.FlyTo(map.Me[0], map.Me[1], map.Me[2], 2500);
            };
        }

        /// <summary>Takes the Galaxy page's current markers.</summary>
        private void Pull()
        {
            map.Markers = page.MapMarkers;
            map.Me = page.MapMe;
            map.JumpRange = page.MapJumpRange;
            map.RangeCentre = page.MapRangeCentre;
            if (map.Selected != null) map.Selected = map.Markers.FirstOrDefault(m => m.Kind == map.Selected.Kind && m.Name == map.Selected.Name) ?? map.Selected;
            status.Text = $"{map.Markers.Count(m => !map.Hidden.Contains(m.Kind)):N0} markers shown" +
                          (map.Me != null ? $"   ·   you're at {map.Me[0]:N0} / {map.Me[1]:N0} / {map.Me[2]:N0}" : "");
            foreach (var kv in pills)
            {
                var n = map.Markers.Count(m => m.Kind == kv.Key || (kv.Key == "Colony" && m.Kind == "InRange"));
                kv.Value.label.Text = GalaxyPage.LayerName(kv.Key) + (n > 0 && kv.Key != "Bubble" ? $"  {n:N0}" : "");
            }

            map.InvalidateVisual();
            if (side.Tag as string == "legend") ShowLegend();
        }

        private Tap LayerPill(string layer)
        {
            var active = !map.Hidden.Contains(layer);
            var label = T(GalaxyPage.LayerName(layer), 12.5, active ? Look.OnActivePill : Look.Text, FontWeight.Medium, false);
            var tap = new Tap { Child = label, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Active = active };
            ToolTip.SetTip(tap, GalaxyPage.LayerTip(layer));
            pills[layer] = (tap, label);
            tap.Click += () =>
            {
                if (!map.Hidden.Remove(layer)) map.Hidden.Add(layer);
                if (layer == "Colony")
                {
                    if (map.Hidden.Contains("Colony")) map.Hidden.Add("InRange");
                    else map.Hidden.Remove("InRange");
                }

                tap.Active = !map.Hidden.Contains(layer);
                label.Foreground = tap.Active ? Look.OnActivePill : Look.Text;
                if (tap.Active) page.EnsureLayerData(layer, map.Target.x, map.Target.z, map.ViewRadius);
                Pull();
                ShowLegend();
            };
            return tap;
        }

        private Tap Toggle(string name, bool active, string tip, Action<bool> changed)
        {
            var label = T(name, 12.5, active ? Look.OnActivePill : Look.Text, FontWeight.Medium, false);
            var tap = new Tap { Child = label, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface, ActiveBrush = Look.ActivePill, Active = active };
            ToolTip.SetTip(tap, tip);
            tap.Click += () =>
            {
                tap.Active = !tap.Active;
                label.Foreground = tap.Active ? Look.OnActivePill : Look.Text;
                changed(tap.Active);
                map.InvalidateVisual();
            };
            return tap;
        }

        private static Control Gap() => new Border { Width = 1, Height = 22, Background = Look.Line, Margin = new Thickness(4, 0, 10, 6) };

        private void FlyToMe()
        {
            if (map.Me != null) map.FlyTo(map.Me[0], map.Me[1], map.Me[2], 400);
            else status.Text = "Your position isn't known yet (no location in the journal).";
        }

        private void LoadHere()
        {
            var (x, _, z) = map.Target;
            var any = false;
            foreach (var l in new[] { "Power", "Thargoid" })
            {
                if (map.Hidden.Contains(l)) continue;
                page.EnsureLayerData(l, x, z, map.ViewRadius, true);
                any = true;
            }

            status.Text = any ? $"Loading from Spansh around {x:N0}, {z:N0}…" : "Turn on Powerplay or Thargoid war first.";
        }

        private void Find(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            var hit = map.Markers.FirstOrDefault(m => string.Equals(m.Name, text, StringComparison.OrdinalIgnoreCase)) ??
                      map.Markers.Where(m => m.Name != null && m.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).OrderBy(m => m.Name.Length).FirstOrDefault();
            if (hit == null)
            {
                status.Text = $"\"{text}\" isn't on the map. Search for it on the Galaxy page to add it.";
                return;
            }

            if (map.Hidden.Contains(hit.Kind) && pills.TryGetValue(hit.Kind == "InRange" ? "Colony" : hit.Kind, out var p))
            {
                map.Hidden.Remove(hit.Kind);
                p.tap.Active = true;
                p.label.Foreground = Look.OnActivePill;
            }

            map.Selected = hit;
            map.FlyTo(hit.X, hit.Y, hit.Z, 300);
            ShowMarker(hit);
        }

        // ------------------------------------------------------------------ side panel

        private void ShowLegend()
        {
            side.Tag = "legend";
            side.Children.Clear();
            side.Children.Add(H("Layers", 16));
            side.Children.Add(Kit.Dim("Click a marker for details. The layer buttons above switch what's shown here; they start the same as the 2D map.", 11.5));
            foreach (var layer in GalaxyPage.LayerKeys)
            {
                var on = !map.Hidden.Contains(layer);
                var n = map.Markers.Count(m => m.Kind == layer || (layer == "Colony" && m.Kind == "InRange"));
                var row = Dock(T(layer == "Bubble" ? (on ? "on" : "off") : n.ToString("N0"), 12, on ? Look.Text : Look.Dim, FontWeight.Medium, false),
                    Hz(8, new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = LayerBrush(layer), Opacity = on ? 1 : 0.35, VerticalAlignment = VerticalAlignment.Center },
                        T(GalaxyPage.LayerName(layer), 12.5, on ? Look.Text : Look.Dim, FontWeight.Normal, false)));
                side.Children.Add(row);
            }

            var state = page.LayerStatus();
            if (!string.IsNullOrEmpty(state))
            {
                side.Children.Add(Sep());
                side.Children.Add(Kit.Dim(state, 11.5));
            }
        }

        private static IBrush LayerBrush(string layer) =>
            layer == "Friend" ? Orrery.FriendBrush : layer == "Bookmark" ? Orrery.MarkBrush : layer == "Visited" ? Look.Second : layer == "Route" ? Look.Accent :
            layer == "Place" ? Look.Info : layer == "Guardian" ? Look.Info : layer == "Landmark" ? Look.Second : layer == "Bubble" ? GalaxyMap.BubbleBrush :
            layer == "Colony" ? GalaxyMap.ColonyBrush : layer == "Power" ? Look.Purple : layer == "Titan" || layer == "Thargoid" ? GalaxyMap.TitanBrush : Look.Accent;

        private void ShowMarker(GalaxyMarker m)
        {
            side.Tag = "marker";
            side.Children.Clear();
            var back = Btn("← Layers", ShowLegend, BtnKind.Ghost);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            side.Children.Add(back);
            side.Children.Add(Chip(GalaxyPage.LayerName(m.Kind == "InRange" ? "Colony" : m.Kind), Look.Surface2, m.Brush ?? Look.Accent));
            side.Children.Add(T(m.Name, 22, Look.Text, FontWeight.SemiBold));
            if (!string.IsNullOrEmpty(m.Detail)) side.Children.Add(T(m.Detail, 13, Look.Dim));
            if (map.Me != null)
            {
                var d = Math.Sqrt(Sq(m.X - map.Me[0]) + Sq(m.Y - map.Me[1]) + Sq(m.Z - map.Me[2]));
                side.Children.Add(T($"{d:N1} ly from you", 13, Look.AccentText, FontWeight.Medium));
            }

            side.Children.Add(Kit.Dim($"X {m.X:N2} · Y {m.Y:N2} · Z {m.Z:N2}", 11.5));
            var height = m.Y > 0 ? $"{m.Y:N0} ly above the galactic plane" : $"{-m.Y:N0} ly below the galactic plane";
            side.Children.Add(Kit.Dim(height, 11.5));
            var system = m.Tag is ShipPosition sp ? sp.System : m.Name;
            var copy = Btn("⧉  Copy system name", () => Copy(this, system), BtnKind.Primary);
            copy.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(copy);
            var more = new WrapPanel();
            foreach (var b in new[]
            {
                Btn("Fly here", () => map.FlyTo(m.X, m.Y, m.Z, 120), BtnKind.Soft, "Zoom in on it"),
                m.Tag is ShipPosition friend ? Btn("Their ship ⧉", () => SystemMapWindow.OpenFor(friend), BtnKind.Soft, "Their system's 3D map") :
                    Btn("System map ⧉", () => SystemMapWindow.Open(m.Address, m.Name), BtnKind.Soft, "3D orrery of the system"),
                Btn("On 2D map", () => page.SelectOnMap(m), BtnKind.Ghost, "Select it on the Galaxy page (with system info, 15 ly range, bookmarks…)")
            })
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                more.Children.Add(b);
            }

            side.Children.Add(more);
        }

        private static double Sq(double v) => v * v;
    }
}
