using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Engineers, material farm sites and points of interest with distances, "where to farm", EDSM station lookup.</summary>
    public class PlacesPage : Page, ISearchTarget
    {
        private class Item
        {
            public LocationDef D;
            public double? Distance;
        }

        private const string AnyMaterial = "Any material", Missing = "★ Missing for my shopping list", AnyCategory = "All categories";
        private readonly TextBox search = Input("Search places, systems, materials…", null, 280);
        private readonly ComboBox category = new ComboBox { MinWidth = 200, VerticalAlignment = VerticalAlignment.Center };
        private readonly ComboBox material = new ComboBox { MinWidth = 240, VerticalAlignment = VerticalAlignment.Center };
        private readonly ItemsControl list = new ItemsControl();
        private readonly StackPanel details = new StackPanel { Spacing = 8 };
        private readonly TextBox lookup = Input("Any system name");
        private readonly StackPanel lookupResults = new StackPanel { Spacing = 8 };
        private List<Item> items;
        private Item selected;
        private Tap activeTap;
        private bool coordsRequested;
        private string subtitle = "";

        public override string Title => "Places";
        public override string Subtitle => subtitle;

        public PlacesPage()
        {
            category.ItemsSource = new[] { AnyCategory }.Concat(LocationsData.All.Select(l => l.Category).Distinct().OrderBy(c => c)).ToList();
            category.SelectedIndex = 0;
            material.ItemsSource = new[] { AnyMaterial, Missing }.Concat(LocationsData.All.SelectMany(l => l.AllMaterials).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m)).ToList();
            material.SelectedIndex = 0;
            search.TextChanged += (s, e) => Apply();
            category.SelectionChanged += (s, e) => Apply();
            material.SelectionChanged += (s, e) => Apply();
            items = LocationsData.All.Select(d => new Item { D = d }).ToList();

            list.ItemsPanel = new FuncTemplate<Panel>(() => new VirtualizingStackPanel());
            list.ItemTemplate = new FuncDataTemplate<Item>((item, ns) => item == null ? new Border() : Row(item));
            var listScroll = Scroll(list);
            listScroll.Padding = new Thickness(0, 0, 12, 0);

            lookup.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter) await Lookup(lookup.Text);
            };
            var right = Scroll(V(18, Card(details), Card(V(10, CardHeader("System lookup", "Stations and settlements of any system, colonies included (EDSM)"), Dock(Btn("Look up", async () => await Lookup(lookup.Text), BtnKind.Dark), lookup), lookupResults))));
            var bar = Hz(10, search, category, material);
            Content = Toolbar(bar, Cols("*,420", 18, listScroll, right));
            ShowDetails(null);
            Live(Refresh, f => LiveJournal.Instance.Changed += f);
        }

        public void ShowSearch(string text)
        {
            category.SelectedIndex = 0;
            var asMaterial = ((List<string>)material.ItemsSource).FirstOrDefault(m => string.Equals(m, text, StringComparison.OrdinalIgnoreCase));
            if (asMaterial != null)
            {
                material.SelectedItem = asMaterial;
                search.Text = "";
            }
            else
            {
                material.SelectedIndex = 0;
                search.Text = text ?? "";
            }

            Apply();
        }

        private static double[] Here() => LiveJournal.Instance.System.StarPos ?? Edsm.CachedCoordinates(CommanderTracker.Instance.System);

        private new void Refresh()
        {
            var here = Here();
            foreach (var i in items) i.Distance = LocationsData.Distance(here, Edsm.CachedCoordinates(i.D.System));
            Apply();
            if (!coordsRequested)
            {
                coordsRequested = true;
                FetchCoordinates();
            }
        }

        private async void FetchCoordinates()
        {
            try
            {
                var systems = items.Select(r => r.D.System).ToList();
                var here = CommanderTracker.Instance.System;
                if (LiveJournal.Instance.System.StarPos == null && !string.IsNullOrEmpty(here)) systems.Add(here);
                if (systems.All(s => Edsm.CachedCoordinates(s) != null)) return;
                await Edsm.FetchCoordinatesAsync(systems);
                Refresh();
            }
            catch
            {
                coordsRequested = false;
            }
        }

        private void Apply()
        {
            var cat = category.SelectedIndex > 0 ? category.SelectedItem as string : null;
            var mat = material.SelectedItem as string;
            var text = search.Text?.Trim();
            HashSet<string> wanted = null;
            if (mat == Missing) wanted = new HashSet<string>(Inventory.Instance.ShoppingNeeds().Where(n => n.Missing > 0).Select(n => n.Entry.Data.Name), StringComparer.OrdinalIgnoreCase);
            else if (mat != null && mat != AnyMaterial) wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mat };
            var shown = items.Where(r =>
            {
                if (cat != null && r.D.Category != cat) return false;
                if (wanted != null && !r.D.AllMaterials.Any(wanted.Contains)) return false;
                if (!string.IsNullOrEmpty(text))
                {
                    var hay = string.Join(" ", r.D.Name, r.D.System, r.D.Body, r.D.Category, string.Join(" ", r.D.AllMaterials), r.D.Notes);
                    if (!text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(w => hay.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) return false;
                }

                return true;
            }).OrderBy(r => r.Distance ?? double.MaxValue).ThenBy(r => r.D.Name).ToList();
            list.ItemsSource = shown;
            subtitle = $"{shown.Count} of {items.Count} places" + (CommanderTracker.Instance.System != null ? "   ·   distances from " + CommanderTracker.Instance.System : "") +
                       (mat == Missing ? (wanted.Count == 0 ? "   ·   nothing missing for your shopping list" : "   ·   missing: " + string.Join(", ", wanted.Take(6))) : "");
            NotifyHeader();
        }

        private Control Row(Item r)
        {
            var mats = new WrapPanel();
            foreach (var m in r.D.AllMaterials.Take(6))
            {
                var c = Chip(m, null, null, 11);
                c.Margin = new Thickness(0, 4, 6, 0);
                mats.Children.Add(c);
            }

            var right = T(r.Distance.HasValue ? $"{r.Distance.Value:N1} ly" : "", 14, Look.Text, FontWeight.SemiBold, false);
            var left = V(1, T(r.D.Name, 14, Look.Text, FontWeight.SemiBold, false), Kit.Dim($"{r.D.Category} · {r.D.System}{(string.IsNullOrEmpty(r.D.Body) ? "" : " " + r.D.Body)}", 11.5), mats);
            var tap = new Tap { Child = Dock(right, left), Padding = new Thickness(16, 12), CornerRadius = new CornerRadius(16), Normal = Look.Surface, Margin = new Thickness(0, 0, 0, 8), ActiveBrush = Look.AccentSoft };
            tap.Active = selected == r;
            if (tap.Active) activeTap = tap;
            tap.Click += () =>
            {
                if (activeTap != null) activeTap.Active = false;
                activeTap = tap;
                tap.Active = true;
                ShowDetails(r);
            };
            tap.Paint();
            return tap;
        }

        private void ShowDetails(Item r)
        {
            selected = r;
            details.Children.Clear();
            if (r == null)
            {
                details.Children.Add(CardHeader("Place", "Pick a place for details, engineer offers and the materials there"));
                return;
            }

            var d = r.D;
            details.Children.Add(AccentChip(d.Category));
            details.Children.Add(T(d.Name, 20, Look.Text, FontWeight.SemiBold));
            details.Children.Add(Kit.Dim($"{d.System}{(string.IsNullOrEmpty(d.Body) ? "" : " · " + d.Body)}{(r.Distance.HasValue ? $" · {r.Distance.Value:N1} ly from you" : "")}", 12.5));
            if (!string.IsNullOrEmpty(d.Surface)) details.Children.Add(T("Surface coordinates: " + d.Surface, 12.5));
            var buttons = new WrapPanel();
            foreach (var b in new[]
            {
                Btn("Copy system", () => Copy(this, d.System), BtnKind.Dark),
                Btn("Stations", async () =>
                {
                    lookup.Text = d.System;
                    await Lookup(d.System);
                }, BtnKind.Soft),
                Btn("EDSM", () => Open("https://www.edsm.net/en/search/systems/index/name/" + Uri.EscapeDataString(d.System)), BtnKind.Ghost),
                Btn("Inara", () => Open("https://inara.cz/elite/starsystem/?search=" + Uri.EscapeDataString(d.System)), BtnKind.Ghost)
            })
            {
                b.Margin = new Thickness(0, 0, 6, 6);
                buttons.Children.Add(b);
            }

            details.Children.Add(buttons);
            if (!string.IsNullOrEmpty(d.Notes)) details.Children.Add(T(d.Notes, 12.5, Look.Text));
            var engineer = d.EngineerName;
            if (engineer != null && OutfittingData.Instance.Engineers.TryGetValue(engineer, out var offers))
            {
                details.Children.Add(H("Offers (max grade)", 14));
                foreach (var o in offers.OrderByDescending(o => o.Value).ThenBy(o => o.Key)) details.Children.Add(Meter(o.Key, o.Value / 5.0, "G" + o.Value, o.Value >= 5 ? (IBrush)Look.Good : Look.Accent));
            }

            var mats = d.AllMaterials.ToList();
            if (mats.Count > 0)
            {
                details.Children.Add(H("Materials here", 14));
                foreach (var m in mats)
                {
                    var e = Inventory.Instance.Entries().FirstOrDefault(x => string.Equals(x.Data.Name, m, StringComparison.OrdinalIgnoreCase));
                    if (e != null) details.Children.Add(Meter(m, e.Count / (double)Math.Max(1, e.Data.MaximumCapacity), $"you have {e.Count}", e.Count == 0 ? (IBrush)Look.Bad : Look.Accent));
                    else details.Children.Add(T(m, 12.5));
                }
            }

            if (!string.IsNullOrEmpty(d.Source)) details.Children.Add(Kit.Dim("Source: " + d.Source, 11));
        }

        private async Task Lookup(string system)
        {
            system = system?.Trim();
            if (string.IsNullOrEmpty(system)) return;
            lookupResults.Children.Clear();
            lookupResults.Children.Add(Kit.Dim("Looking up " + system + "…"));
            try
            {
                var coordsTask = Edsm.FetchCoordinatesAsync(new[] { system });
                var stations = await Edsm.FetchStationsAsync(system);
                try
                {
                    await coordsTask;
                }
                catch
                {
                    // distance is optional
                }

                lookupResults.Children.Clear();
                var dist = LocationsData.Distance(Here(), Edsm.CachedCoordinates(system));
                lookupResults.Children.Add(T(system + (dist.HasValue ? $"  ·  {dist.Value:N1} ly" : ""), 15, Look.Text, FontWeight.SemiBold));
                if (stations.Count == 0)
                {
                    lookupResults.Children.Add(Kit.Dim("EDSM knows no stations or settlements there (or the name isn't known)."));
                    return;
                }

                foreach (var st in stations.OrderBy(x => x.DistanceToArrival ?? double.MaxValue))
                    lookupResults.Children.Add(Inset(V(2, T(st.Name, 13, Look.Text, FontWeight.SemiBold), Kit.Dim($"{st.Type}{(st.DistanceToArrival.HasValue ? $" · {st.DistanceToArrival.Value:N0} ls" : "")}{(string.IsNullOrEmpty(st.Faction) ? "" : " · " + st.Faction)}", 11.5), string.IsNullOrEmpty(st.Services) ? null : T(st.Services, 11.5, Look.Info)), 10));
            }
            catch (Exception ex)
            {
                lookupResults.Children.Clear();
                lookupResults.Children.Add(T("Couldn't reach EDSM: " + ex.GetBaseException().Message, 12.5, Look.Bad));
            }
        }
    }
}
