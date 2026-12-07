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
    /// <summary>Systems and bodies you marked to come back to, with why and your notes.</summary>
    public class BookmarksPage : Page, ISearchTarget
    {
        private const string AnyReason = "All reasons";
        private readonly TextBox search = Input("Search bookmarks and notes…", null, 260);
        private readonly ComboBox reasonBox = new ComboBox { MinWidth = 180, VerticalAlignment = VerticalAlignment.Center };
        private readonly ComboBox sortBox = new ComboBox { MinWidth = 170, VerticalAlignment = VerticalAlignment.Center, ItemsSource = new[] { "Newest first", "Nearest first", "By name" }, SelectedIndex = 0 };
        private readonly StackPanel listPanel = new StackPanel { Spacing = 8 };
        private readonly StackPanel side = new StackPanel { Spacing = 10 };
        private string selectedId, subtitle = "";
        private CancellationTokenHolder sideToken = new CancellationTokenHolder();

        private class CancellationTokenHolder
        {
            public bool Live = true;
        }

        public override string Title => "Bookmarks";
        public override string Subtitle => subtitle;

        public override Control Tools => Hz(8,
            Btn("☆ Bookmark this system", () =>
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

                if (!string.IsNullOrEmpty(name)) _ = BookmarkDialog.Open(this, name, id, l);
            }, BtnKind.Soft, "Bookmark the system you're in"),
            Btn("☆ Add by name", AddByName, BtnKind.Ghost, "Bookmark any system: type its name in the search box first"));

        public BookmarksPage()
        {
            reasonBox.ItemsSource = new[] { AnyReason }.Concat(SystemBookmarks.Reasons).ToList();
            reasonBox.SelectedIndex = 0;
            search.TextChanged += (s, e) => Refresh();
            reasonBox.SelectionChanged += (s, e) => Refresh();
            sortBox.SelectionChanged += (s, e) => Refresh();
            var bar = Hz(8, search, reasonBox, sortBox);
            var listScroll = Scroll(listPanel);
            listScroll.Padding = new Thickness(0, 0, 12, 0);
            var sideScroll = Scroll(side);
            sideScroll.Padding = new Thickness(0, 0, 10, 0);
            Content = Toolbar(bar, Cols("*,400", 18, listScroll, Card(sideScroll, 18)));
            ShowHint();
            Live(Refresh, f => SystemBookmarks.Instance.Changed += f, f => VisitedDb.Instance.Changed += f);
        }

        public void ShowSearch(string text)
        {
            search.Text = text;
            Refresh();
        }

        protected override void OnShown() => BookmarkDialog.FetchMissingPositions();

        private double[] Me() => LiveJournal.Instance.System?.StarPos ?? Edsm.CachedCoordinates(CommanderTracker.Instance.System);

        private static double? Distance(double[] a, double[] b) => LocationsData.Distance(a, b);

        private async void AddByName()
        {
            var name = search.Text?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                subtitle = "Type a system name in the search box, then press \"Add by name\"";
                NotifyHeader();
                return;
            }

            var rec = VisitedDb.Instance.Search(name, 20).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            await BookmarkDialog.Open(this, rec?.Name ?? name, rec?.Address ?? 0, SystemInfoCard.Cached(name));
            search.Text = "";
        }

        private new void Refresh()
        {
            var all = SystemBookmarks.Instance.All();
            var text = search.Text?.Trim() ?? "";
            var reason = reasonBox.SelectedItem as string;
            var me = Me();
            var items = all.Where(b => text.Length == 0 || (b.Title + " " + b.Note + " " + b.Reason).IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                           .Where(b => reason == null || reason == AnyReason || b.Reason == reason).ToList();
            switch (sortBox.SelectedIndex)
            {
                case 1:
                    items = items.OrderBy(b => Distance(me, b.Pos) ?? double.MaxValue).ToList();
                    break;
                case 2:
                    items = items.OrderBy(b => b.System, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Body).ToList();
                    break;
            }

            subtitle = all.Count == 0 ? "Mark systems and bodies you want to come back to" : $"{all.Count} bookmark{(all.Count == 1 ? "" : "s")} in {all.Select(b => b.System).Distinct(StringComparer.OrdinalIgnoreCase).Count()} systems" + (items.Count != all.Count ? $"   ·   {items.Count} shown" : "");
            NotifyHeader();
            listPanel.Children.Clear();
            if (all.Count == 0)
            {
                listPanel.Children.Add(Card(Empty("No bookmarks yet. Use \"☆ Bookmark\" in This system, Route survey, a system's layout, the Galaxy map or the 3D system map, and add a note on why you want to come back.", "🔖")));
                return;
            }

            if (items.Count == 0) listPanel.Children.Add(Kit.Dim("Nothing matches.", 12.5));
            foreach (var b in items)
            {
                var bm = b;
                var dist = Distance(me, b.Pos);
                var right = V(2, T(dist.HasValue ? $"{dist.Value:N0} ly" : "", 13, Look.Dim, FontWeight.Medium, false), Kit.Dim(b.Updated.ToLocalTime().ToString("d MMM yyyy"), 11));
                right.HorizontalAlignment = HorizontalAlignment.Right;
                var chips = new WrapPanel();
                void Add(Border c)
                {
                    c.Margin = new Thickness(0, 4, 6, 0);
                    chips.Children.Add(c);
                }

                if (b.Reason != null) Add(Warn(b.Reason));
                if (b.IsBody) Add(Chip("body " + b.ShortBody));
                var visited = VisitedDb.Instance.Get(b.Address, b.System);
                if (visited != null) Add(Info(visited.FullyScanned ? "✓ scanned by you" : "visited"));
                var left = V(2, T("🔖 " + b.System, 14, Look.Text, FontWeight.SemiBold, false), chips);
                if (!string.IsNullOrEmpty(b.Note))
                {
                    var n = T(b.Note, 12, Look.Dim);
                    n.MaxHeight = 36;
                    n.TextTrimming = TextTrimming.CharacterEllipsis;
                    left.Children.Add(n);
                }

                var tap = new Tap { Child = Dock(right, left), Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(16), Normal = Look.Surface, ActiveBrush = Look.AccentSoft, Active = b.Id == selectedId };
                tap.Click += () =>
                {
                    selectedId = bm.Id;
                    Refresh();
                    ShowBookmark(bm);
                };
                tap.Paint();
                listPanel.Children.Add(tap);
            }

            var sel = all.FirstOrDefault(b => b.Id == selectedId);
            if (selectedId != null && sel == null)
            {
                selectedId = null;
                ShowHint();
            }
        }

        private void ShowHint()
        {
            side.Children.Clear();
            side.Children.Add(CardHeader("Your bookmarks", "Click one for its note"));
            side.Children.Add(Kit.Dim("Bookmarks live in ED Toolbox only: Elite has no way for apps to add in-game galaxy map bookmarks. Copy the name and paste it into the in-game galaxy map search to plot a route.", 12.5));
            side.Children.Add(Kit.Dim("They show as gold markers on the Galaxy map (\"Bookmarks\" layer), and bookmarked bodies are marked in the 3D system map.", 12.5));
        }

        private void ShowBookmark(SystemBookmark b)
        {
            sideToken.Live = false;
            var token = sideToken = new CancellationTokenHolder();
            side.Children.Clear();
            side.Children.Add(Chip(b.Reason ?? "Bookmark", Look.WarnSoft, Look.Warn));
            side.Children.Add(T(b.System, 22, Look.Text, FontWeight.SemiBold));
            if (b.IsBody) side.Children.Add(T("Body " + b.ShortBody, 15, Look.AccentText, FontWeight.Medium));
            var dist = Distance(Me(), b.Pos);
            side.Children.Add(Kit.Dim((dist.HasValue ? $"{dist.Value:N0} ly from you · " : "") + "saved " + b.Created.ToLocalTime().ToString("d MMM yyyy") + (b.Updated - b.Created > TimeSpan.FromMinutes(1) ? " · edited " + b.Updated.ToLocalTime().ToString("d MMM yyyy") : ""), 11.5));
            side.Children.Add(Inset(string.IsNullOrEmpty(b.Note) ? (Control)Kit.Dim("No note. Press Edit to add why you want to come back.", 12.5) : T(b.Note, 13.5, Look.Text), 14));
            var copy = Btn("⧉  Copy system name", () => Copy(this, b.System), BtnKind.Primary);
            copy.HorizontalAlignment = HorizontalAlignment.Stretch;
            side.Children.Add(copy);
            var more = new WrapPanel();
            foreach (var btn in new[]
            {
                Btn("Edit", () => _ = BookmarkDialog.Edit(this, b, SystemInfoCard.Cached(b.System)), BtnKind.Soft),
                Btn("Galaxy map", () => Shell.Instance?.Open<GalaxyPage>("galaxy")?.ShowSearch(b.System), BtnKind.Soft, "Show it on the Galaxy map"),
                Btn("3D map ⧉", () => SystemMapWindow.Open(b.Address, b.System, b.Body), BtnKind.Soft, b.IsBody ? "The system in 3D, with this body selected" : "The system in 3D"),
                b.Address > 0 ? Btn("Layout ⧉", () => LayoutWindow.Open(b.Address, b.System), BtnKind.Soft) : Btn("Layout ⧉", () => LayoutWindow.OpenByName(b.System), BtnKind.Soft),
                Btn("Remove", async () =>
                {
                    if (await Dialogs.Confirm(this, "Remove bookmark?", b.Title + (string.IsNullOrEmpty(b.Note) ? "" : "\n\n" + b.Note), "Remove", true)) SystemBookmarks.Instance.Remove(b);
                }, BtnKind.Ghost)
            })
            {
                btn.Margin = new Thickness(0, 0, 6, 6);
                more.Children.Add(btn);
            }

            side.Children.Add(more);
            var visited = VisitedDb.Instance.Get(b.Address, b.System);
            if (visited != null) side.Children.Add(Info("you've been here: " + visited.Summary));
            side.Children.Add(Sep());
            DiscoveryInfo.FillSystem(side, b.System, b.Address, () => token.Live);
        }
    }
}
