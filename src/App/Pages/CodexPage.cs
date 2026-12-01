using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    public static class CodexPages
    {
        public static Page Group() => new GroupPage("Codex", new List<(string, string, Func<Page>)>
        {
            ("summary", "Summary", () => new CodexSummaryPage()),
            ("reference", "All entries", () => new CodexReferencePage()),
            ("regions", "Regions", () => new CodexRegionsPage()),
            ("stats", "Statistics", () => new StatisticsPage())
        });

        public static readonly string[] Categories = { "Biology", "Geology", "Anomaly", "Thargoid", "Guardian", "Cloud", "Tourist" };

        public static IBrush CategoryBrush(string hud)
        {
            switch (hud)
            {
                case "Biology": return Look.Good;
                case "Geology": return Look.Warn;
                case "Anomaly": return Look.Purple;
                case "Thargoid": return Look.Bad;
                case "Guardian": return Look.Info;
                case "Cloud": return Look.Second;
                default: return Look.Accent;
            }
        }

        public static string CategoryLabel(string hud) => hud == "Cloud" ? "Nebulae / clouds" : hud == "Tourist" ? "Stellar bodies" : hud ?? "Other";

        /// <summary>Details card for an entry: Canonn image, category, value, your finds.</summary>
        public static void FillDetails(StackPanel d, CodexRefEntry e, long entryId, string fallbackName, ref CancellationTokenSource cts)
        {
            d.Children.Clear();
            List<CodexFind> mine;
            lock (CodexData.Instance.Sync) mine = CodexData.Instance.Finds.Where(f => f.EntryId == entryId).OrderByDescending(f => f.Time).ToList();
            var image = new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true, Background = Look.Surface2, Height = 210, IsVisible = !string.IsNullOrEmpty(e?.ImageUrl) };
            d.Children.Add(image);
            d.Children.Add(T(e?.Name ?? fallbackName, 20, Look.Text, FontWeight.SemiBold));
            var chips = new WrapPanel();
            void Add(Border c)
            {
                c.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(c);
            }

            if (e != null)
            {
                Add(Chip(CategoryLabel(e.HudCategory), Look.Surface2, CategoryBrush(e.HudCategory)));
                if (CodexData.Nice(e.SubCategory) != null) Add(Chip(CodexData.Nice(e.SubCategory)));
                if (e.Reward > 0) Add(AccentChip(ShortCr(e.Reward.Value) + " · ×5 first footfall"));
                if (e.Platform == "odyssey") Add(Info("Odyssey"));
            }

            Add(mine.Count > 0 ? Good($"✓ logged {mine.Count}×") : Chip("not logged yet"));
            if (mine.Any(f => f.IsNew)) Add(Info($"first in {mine.Count(f => f.IsNew)} region{(mine.Count(f => f.IsNew) == 1 ? "" : "s")}"));
            d.Children.Add(chips);
            if (mine.Count > 0)
            {
                d.Children.Add(H("Where you logged it", 14));
                foreach (var f in mine.Take(12))
                {
                    var find = f;
                    var row = new Tap
                    {
                        Child = Dock(T("›", 16, Look.Dim, FontWeight.Normal, false), V(1, T(f.System + (string.IsNullOrEmpty(f.Body) ? "" : " · " + f.Body), 13, Look.Text, FontWeight.Medium), Kit.Dim($"{f.Region} · {f.Time.ToLocalTime():d}" + (f.IsNew ? " · new entry" : "") + (f.Voucher > 0 ? $" · {ShortCr(f.Voucher)} voucher" : ""), 11.5))),
                        Padding = new Thickness(10), CornerRadius = new CornerRadius(12), Normal = Look.Surface2
                    };
                    row.Background = Look.Surface2;
                    ToolTip.SetTip(row, "Location, distance, body and who discovered it");
                    var entry = e;
                    row.Click += () => CodexFindWindow.Open(find, entry);
                    d.Children.Add(row);
                }
            }

            if (e != null)
            {
                var links = Hz(8, Btn("Canonn data", () => Open(e.Dump ?? "https://canonn.science/"), BtnKind.Ghost, "Every known location of this entry (Canonn dump, CSV)"),
                    Btn("Search Canonn", () => Open("https://canonn.science/?s=" + Uri.EscapeDataString(e.Name ?? "")), BtnKind.Ghost));
                d.Children.Add(links);
                if (!string.IsNullOrEmpty(e.ImageCmdr)) d.Children.Add(Kit.Dim("Image: CMDR " + e.ImageCmdr + " via Canonn", 11));
            }

            if (e == null || string.IsNullOrEmpty(e.ImageUrl)) return;
            cts?.Cancel();
            var my = cts = new CancellationTokenSource();
            Load(image, e, my);
        }

        private static async void Load(Border host, CodexRefEntry e, CancellationTokenSource cts)
        {
            try
            {
                var path = await CodexData.Instance.ImageAsync(e, cts.Token);
                if (cts.IsCancellationRequested || path == null) return;
                host.Child = new Image { Source = new Bitmap(path), Stretch = Stretch.UniformToFill };
            }
            catch
            {
                host.IsVisible = false;
            }
        }
    }

    // ====================================================================== summary

    public class CodexSummaryPage : Page
    {
        private readonly TextBlock logged = Big("—"), regions = Big("—"), firsts = Big("—"), bio = Big("—");
        private readonly TextBlock loggedNote = Kit.Dim(""), regionsNote = Kit.Dim(""), firstsNote = Kit.Dim(""), bioNote = Kit.Dim("");
        private readonly HatchBar loggedBar = new HatchBar(), bioBar = new HatchBar();
        private readonly StackPanel categories = new StackPanel { Spacing = 14 };
        private readonly StackPanel recent = new StackPanel { Spacing = 8 };
        private readonly BarChart chart = new BarChart { Height = 220 };
        private string subtitle = "";
        public override string Title => "Codex";
        public override string Subtitle => subtitle;

        public CodexSummaryPage()
        {
            Border Tile(string label, TextBlock big, TextBlock note, Control extra = null) => Card(V(6, Kit.Dim(label, 12.5), big, note, extra), 18);
            var tiles = Cols("*,*,*,*", 16, Tile("Entries logged", logged, loggedNote, loggedBar), Tile("Exobiology species", bio, bioNote, bioBar), Tile("Regions explored", regions, regionsNote), Tile("New entries (first in region)", firsts, firstsNote));
            var left = V(18, Card(V(14, CardHeader("By category", "Unique entries you've logged out of everything known"), categories)), Card(V(12, CardHeader("Logged per month", "Codex entries in your journals"), chart)));
            var right = Card(V(10, CardHeader("Latest finds", null, Btn("All entries", () => Shell.Instance.Go("codex", "reference"), BtnKind.Ghost)), recent));
            var grid = Cols("3*,2*", 18, left, right);
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Scroll(V(18, tiles, grid, new Border { Height = 8 }));
            Live(Refresh, f => CodexData.Instance.Changed += f);
        }

        private new void Refresh()
        {
            var cd = CodexData.Instance;
            List<CodexFind> finds;
            Dictionary<long, CodexRefEntry> reference;
            lock (cd.Sync)
            {
                finds = cd.Finds.ToList();
                reference = cd.Ref;
            }

            var unique = finds.Select(f => f.EntryId).Distinct().ToHashSet();
            subtitle = !cd.Ready ? cd.Status : $"{finds.Count:N0} codex scans in your journals   ·   reference: {reference.Count:N0} entries (Canonn)" + (cd.RefDate > DateTime.MinValue ? $", updated {cd.RefDate:d}" : "");
            NotifyHeader();

            logged.Text = $"{unique.Count(reference.ContainsKey):N0} / {reference.Count:N0}";
            loggedBar.Set(reference.Count > 0 ? unique.Count(reference.ContainsKey) / (double)reference.Count : 0);
            loggedNote.Text = $"{finds.Count:N0} scans in total";
            var bioRef = reference.Values.Where(e => e.HudCategory == "Biology").ToList();
            var bioSpecies = bioRef.Select(e => Species(e.Name)).Distinct().Count();
            var bioMine = bioRef.Where(e => unique.Contains(e.EntryId)).Select(e => Species(e.Name)).Distinct().Count();
            bio.Text = $"{bioMine} / {bioSpecies}";
            bioBar.Set(bioSpecies > 0 ? bioMine / (double)bioSpecies : 0, Look.Good);
            bioNote.Text = $"{bioRef.Count(e => unique.Contains(e.EntryId))} of {bioRef.Count} colour variants";
            var regionList = finds.Where(f => !string.IsNullOrEmpty(f.Region)).GroupBy(f => f.Region).ToList();
            regions.Text = $"{regionList.Count} / 42";
            regionsNote.Text = regionList.Count > 0 ? "most in " + regionList.OrderByDescending(g => g.Select(f => f.EntryId).Distinct().Count()).First().Key : "no codex scans yet";
            var news = finds.Where(f => f.IsNew).ToList();
            firsts.Text = news.Count.ToString("N0");
            firstsNote.Text = news.Sum(f => f.Voucher) > 0 ? $"{ShortCr(news.Sum(f => f.Voucher))} in vouchers" : "first time in a region";

            categories.Children.Clear();
            foreach (var cat in CodexPages.Categories)
            {
                var all = reference.Values.Where(e => e.HudCategory == cat).ToList();
                if (all.Count == 0) continue;
                var mine = all.Count(e => unique.Contains(e.EntryId));
                categories.Children.Add(Meter(CodexPages.CategoryLabel(cat), mine / (double)all.Count, $"{mine} / {all.Count}", CodexPages.CategoryBrush(cat)));
            }

            var months = Enumerable.Range(0, 12).Select(i => DateTime.Now.AddMonths(i - 11)).Select(d => new DateTime(d.Year, d.Month, 1)).ToList();
            chart.Set(months.Select(m => (double)finds.Count(f => f.Time.ToLocalTime().Year == m.Year && f.Time.ToLocalTime().Month == m.Month)).ToArray(), months.Select(m => m.ToString("MMM")).ToArray(), 11);

            recent.Children.Clear();
            if (finds.Count == 0) recent.Children.Add(Empty(cd.Ready ? "No codex entries in your journals yet. Scan something new with the composition scanner, FSS or on foot and it appears here." : cd.Status, "◈"));
            foreach (var f in finds.OrderByDescending(f => f.Time).Take(14))
            {
                reference.TryGetValue(f.EntryId, out var e);
                var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = CodexPages.CategoryBrush(e?.HudCategory), VerticalAlignment = VerticalAlignment.Center };
                var right = f.IsNew ? Info("new") : (Control)Kit.Dim(f.Time.ToLocalTime().ToString("d"), 11.5);
                right.VerticalAlignment = VerticalAlignment.Center;
                recent.Children.Add(Inset(Dock(right, Hz(10, dot, V(0, T(e?.Name ?? f.Name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim($"{f.System} · {f.Region}", 11.5)))), 10));
            }
        }

        public static string Species(string name)
        {
            var dash = (name ?? "").IndexOf(" - ", StringComparison.Ordinal);
            return dash > 0 ? name.Substring(0, dash) : name;
        }
    }

    // ====================================================================== all entries

    public class CodexReferencePage : Page, ISearchTarget
    {
        private class Item
        {
            public CodexRefEntry E;
            public int Count;
            public bool New;
        }

        private readonly TextBox search = Input("Search the Codex…", null, 260);
        private readonly Segmented cat = new Segmented(new[] { ("all", "All") }.Concat(CodexPages.Categories.Select(c => (c, CodexPages.CategoryLabel(c)))), "all", 12);
        private readonly Segmented logged = new Segmented(new[] { ("all", "All"), ("mine", "Logged by me"), ("missing", "Not logged yet"), ("new", "New entries (first for me)") }, "all", 12);
        private readonly ItemsControl list = new ItemsControl();
        private readonly StackPanel details = new StackPanel { Spacing = 10 };
        private CancellationTokenSource imageCts;
        private Tap activeTap;
        private long selected;
        private string subtitle = "";
        public override string Title => "Codex entries";
        public override string Subtitle => subtitle;

        public CodexReferencePage()
        {
            search.TextChanged += (s, e) => Refresh();
            cat.Changed += k => Refresh();
            logged.Changed += k => Refresh();
            list.ItemsPanel = new FuncTemplate<Panel>(() => new VirtualizingStackPanel());
            list.ItemTemplate = new FuncDataTemplate<Item>((i, ns) => i == null ? new Border() : Row(i));
            var listScroll = Scroll(list);
            listScroll.Padding = new Thickness(0, 0, 12, 0);
            details.Children.Add(CardHeader("Entry", "Pick an entry for its picture, value and where you logged it"));
            Content = Toolbar(V(10, Hz(12, search, cat), logged), Cols("*,400", 18, listScroll, Card(Scroll(details), 18)));
            Live(Refresh, f => CodexData.Instance.Changed += f);
        }

        public void ShowSearch(string text)
        {
            cat.Select("all", false);
            logged.Select("all", false);
            search.Text = text;
        }

        private new void Refresh()
        {
            var cd = CodexData.Instance;
            Dictionary<long, CodexRefEntry> reference;
            Dictionary<long, (int count, bool isNew)> mine;
            lock (cd.Sync)
            {
                reference = cd.Ref;
                mine = cd.Finds.GroupBy(f => f.EntryId).ToDictionary(g => g.Key, g => (g.Count(), g.Any(f => f.IsNew)));
            }

            var q = (search.Text ?? "").Trim();
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var items = reference.Values
                                 .Where(e => cat.Selected == "all" || e.HudCategory == cat.Selected)
                                 .Where(e => words.All(w => (e.Name + " " + CodexData.Nice(e.SubCategory) + " " + e.HudCategory).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                                 .Where(e => logged.Selected == "all" ||
                                             logged.Selected == "mine" && mine.ContainsKey(e.EntryId) ||
                                             logged.Selected == "missing" && !mine.ContainsKey(e.EntryId) ||
                                             logged.Selected == "new" && mine.TryGetValue(e.EntryId, out var nm) && nm.isNew)
                                 .OrderBy(e => Array.IndexOf(CodexPages.Categories, e.HudCategory) is var i && i < 0 ? 99 : i).ThenBy(e => e.Name)
                                 .Select(e => new Item { E = e, Count = mine.TryGetValue(e.EntryId, out var m) ? m.count : 0, New = mine.TryGetValue(e.EntryId, out var n) && n.isNew })
                                 .ToList();
            list.ItemsSource = items;
            subtitle = $"{items.Count:N0} entries shown   ·   {items.Count(i => i.Count > 0):N0} logged by you   ·   {reference.Count - reference.Keys.Count(mine.ContainsKey):N0} of {reference.Count:N0} still to find";
            NotifyHeader();
        }

        private Control Row(Item i)
        {
            var e = i.E;
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = CodexPages.CategoryBrush(e.HudCategory), VerticalAlignment = VerticalAlignment.Center };
            var right = Hz(6, e.Reward > 0 ? AccentChip(ShortCr(e.Reward.Value)) : null, i.Count > 0 ? Good(i.Count > 1 ? $"✓ {i.Count}×" : "✓") : Chip("—"));
            right.VerticalAlignment = VerticalAlignment.Center;
            var left = Hz(10, dot, V(0, T(e.Name, 13.5, i.Count > 0 ? Look.Text : Look.Dim, FontWeight.Medium, false), Kit.Dim($"{CodexPages.CategoryLabel(e.HudCategory)}{(CodexData.Nice(e.SubCategory) is string sc ? " · " + sc : "")}", 11.5)));
            var tap = new Tap { Child = Dock(right, left), Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(14), Normal = Look.Surface, Margin = new Thickness(0, 0, 0, 6), ActiveBrush = Look.AccentSoft };
            tap.Active = selected == e.EntryId;
            if (tap.Active) activeTap = tap;
            tap.Click += () =>
            {
                if (activeTap != null) activeTap.Active = false;
                activeTap = tap;
                tap.Active = true;
                selected = e.EntryId;
                CodexPages.FillDetails(details, e, e.EntryId, e.Name, ref imageCts);
            };
            tap.Paint();
            return tap;
        }
    }

    // ====================================================================== regions

    public class CodexRegionsPage : Page
    {
        private readonly WrapPanel cards = new WrapPanel();
        private readonly StackPanel details = new StackPanel { Spacing = 10 };
        private CancellationTokenSource imageCts;
        private string selectedRegion, subtitle = "";
        public override string Title => "Codex by region";
        public override string Subtitle => subtitle;

        public CodexRegionsPage()
        {
            details.Children.Add(CardHeader("Region", "Pick a region to see what you've logged there"));
            Content = Cols("*,400", 18, Scroll(cards), Card(Scroll(details), 18));
            Live(Refresh, f => CodexData.Instance.Changed += f);
        }

        private new void Refresh()
        {
            var cd = CodexData.Instance;
            List<CodexFind> finds;
            Dictionary<long, CodexRefEntry> reference;
            lock (cd.Sync)
            {
                finds = cd.Finds.ToList();
                reference = cd.Ref;
            }

            var groups = finds.Where(f => !string.IsNullOrEmpty(f.Region)).GroupBy(f => f.Region).OrderByDescending(g => g.Select(f => f.EntryId).Distinct().Count()).ToList();
            subtitle = $"{groups.Count} of 42 galactic regions with codex entries";
            NotifyHeader();
            cards.Children.Clear();
            if (groups.Count == 0) cards.Children.Add(Card(Empty("No codex entries in your journals yet.", "◈")));
            foreach (var g in groups)
            {
                var unique = g.Select(f => f.EntryId).Distinct().ToList();
                var chips = new WrapPanel();
                foreach (var c in unique.Select(id => reference.TryGetValue(id, out var e) ? e.HudCategory : "Other").GroupBy(c => c).OrderByDescending(c => c.Count()))
                {
                    var chip = Chip($"{c.Count()} {CodexPages.CategoryLabel(c.Key).ToLowerInvariant()}", Look.Surface2, CodexPages.CategoryBrush(c.Key), 11);
                    chip.Margin = new Thickness(0, 4, 6, 0);
                    chips.Children.Add(chip);
                }

                var region = g.Key;
                var tap = new Tap
                {
                    Width = 320, Margin = new Thickness(0, 0, 16, 16), Padding = new Thickness(18, 16), CornerRadius = new CornerRadius(20), Normal = Look.Surface, ActiveBrush = Look.AccentSoft,
                    Child = V(4, T(g.Key, 16, Look.Text, FontWeight.SemiBold, false), Hz(8, Big(unique.Count.ToString(), 26), Kit.Dim($"entries · {g.Count(f => f.IsNew)} new · last {g.Max(f => f.Time).ToLocalTime():d}", 11.5)), chips)
                };
                ((Control)((StackPanel)((StackPanel)tap.Child).Children[1]).Children[1]).VerticalAlignment = VerticalAlignment.Center;
                tap.Active = region == selectedRegion;
                tap.Click += () =>
                {
                    selectedRegion = region;
                    foreach (var t in cards.Children.OfType<Tap>()) t.Active = false;
                    tap.Active = true;
                    ShowRegion(region, finds.Where(f => f.Region == region).ToList(), reference);
                };
                tap.Paint();
                cards.Children.Add(tap);
            }
        }

        private void ShowRegion(string region, List<CodexFind> finds, Dictionary<long, CodexRefEntry> reference)
        {
            details.Children.Clear();
            details.Children.Add(T(region, 20, Look.Text, FontWeight.SemiBold));
            details.Children.Add(Kit.Dim($"{finds.Select(f => f.EntryId).Distinct().Count()} entries · {finds.Count} scans · {finds.Select(f => f.System).Distinct().Count()} systems"));
            foreach (var g in finds.GroupBy(f => f.EntryId).OrderBy(g => reference.TryGetValue(g.Key, out var e) ? e.HudCategory : "zz").ThenBy(g => g.First().Name))
            {
                reference.TryGetValue(g.Key, out var e);
                var first = g.OrderBy(f => f.Time).First();
                var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = CodexPages.CategoryBrush(e?.HudCategory), VerticalAlignment = VerticalAlignment.Center };
                var tap = new Tap { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = Look.Surface2, Child = Hz(10, dot, V(0, T(e?.Name ?? first.Name, 13, Look.Text, FontWeight.Medium, false), Kit.Dim($"{first.System} · {first.Time.ToLocalTime():d}" + (g.Any(f => f.IsNew) ? " · new entry" : ""), 11.5))) };
                var id = g.Key;
                var name = first.Name;
                tap.Click += () => CodexPages.FillDetails(details, e, id, name, ref imageCts);
                tap.Paint();
                details.Children.Add(tap);
            }
        }
    }
}
