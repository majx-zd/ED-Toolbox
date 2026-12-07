using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Add / edit a system or body bookmark: which body, why, and a note.</summary>
    public static class BookmarkDialog
    {
        /// <summary>Best known galactic coordinates of a system.</summary>
        public static double[] PositionOf(string system, long address, SystemLayout layout = null)
        {
            var p = VisitedDb.Instance.Get(address, system)?.Pos ?? layout?.Coords ?? Edsm.CachedCoordinates(system);
            if (p != null) return p;
            var lj = LiveJournal.Instance;
            lock (lj.Sync)
                if (lj.System != null && (address != 0 && lj.System.Address == address || string.Equals(lj.System.Name, system, StringComparison.OrdinalIgnoreCase)))
                    return lj.System.StarPos;
            return null;
        }

        /// <summary>Looks up coordinates (EDSM) for bookmarks saved without them, so they show on the galaxy map.</summary>
        public static async void FetchMissingPositions()
        {
            foreach (var name in SystemBookmarks.Instance.All().Where(b => b.Pos == null).Select(b => b.System).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList())
            {
                try
                {
                    var c = PositionOf(name, 0) ?? await EdsmDiscovery.CoordinatesAsync(name, CancellationToken.None);
                    if (c != null) SystemBookmarks.Instance.SetPosition(name, c);
                }
                catch
                {
                    return; // offline: next time
                }
            }
        }

        /// <summary>
        /// Opens the editor for a system, or for one of its bodies (<paramref name="body"/>). Edits the existing bookmark
        /// when there is one. <paramref name="layout"/> fills the body list.
        /// </summary>
        public static Task<bool> Open(Visual from, string system, long address, SystemLayout layout = null, LayoutBody body = null, double[] pos = null)
        {
            if (string.IsNullOrWhiteSpace(system)) return Task.FromResult(false);
            var store = SystemBookmarks.Instance;
            var existing = body != null ? store.ForBody(address, system, body) : store.SystemOnly(address, system);
            var b = existing ?? new SystemBookmark { System = system, Address = address, Body = body?.Name, BodyId = body?.BodyId };
            if (b.Pos == null) b.Pos = pos ?? PositionOf(system, address, layout);
            if (b.Address == 0) b.Address = address;
            return Edit(from, b, layout, existing != null);
        }

        public static async Task<bool> Edit(Visual from, SystemBookmark b, SystemLayout layout = null, bool exists = true)
        {
            var owner = TopLevel.GetTopLevel(from) as Window;
            var store = SystemBookmarks.Instance;
            var saved = false;
            var w = new Window
            {
                Width = 520,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                SystemDecorations = SystemDecorations.None,
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                Background = Brushes.Transparent,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                FontFamily = Font,
                ShowInTaskbar = false
            };

            // which body: the whole system, or one body (from the layout, plus the one already bookmarked)
            var targets = new List<(string label, string name, int? id)> { ("Whole system", null, null) };
            if (layout != null)
                foreach (var lb in layout.Bodies.Where(x => !x.IsBarycentre).OrderBy(x => x.DistanceLs ?? 0).ThenBy(x => x.Name))
                    targets.Add((SystemLayoutParser.ShortName(lb.Name, layout.Name) is string s && s.Length > 0 ? s + "  ·  " + (lb.SubType ?? lb.Type) : lb.Name, lb.Name, lb.BodyId));
            if (b.IsBody && !targets.Any(t => string.Equals(t.name, b.Body, StringComparison.OrdinalIgnoreCase))) targets.Add((b.ShortBody, b.Body, b.BodyId));
            var bodyBox = new ComboBox { ItemsSource = targets.Select(t => t.label).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 360 };
            bodyBox.SelectedIndex = Math.Max(0, targets.FindIndex(t => string.Equals(t.name, b.Body, StringComparison.OrdinalIgnoreCase)));
            ToolTip.SetTip(bodyBox, "Mark the whole system, or one body in it (it shows marked in the 3D system map)");

            var reason = b.Reason;
            var reasons = new WrapPanel();
            var pills = new List<(Tap tap, TextBlock label, string name)>();
            void Paint()
            {
                foreach (var p in pills)
                {
                    p.tap.Active = p.name == reason;
                    p.label.Foreground = p.tap.Active ? Look.OnActivePill : Look.Text;
                }
            }

            foreach (var r in SystemBookmarks.Reasons)
            {
                var label = T(r, 12.5, Look.Text, FontWeight.Medium, false);
                var tap = new Tap { Child = label, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 6), Normal = Look.Surface2, ActiveBrush = Look.ActivePill, Margin = new Thickness(0, 0, 6, 6) };
                var name = r;
                tap.Click += () =>
                {
                    reason = reason == name ? null : name;
                    Paint();
                };
                pills.Add((tap, label, r));
                reasons.Children.Add(tap);
            }

            Paint();
            var note = new TextBox { Text = b.Note ?? "", Watermark = "Why you want to come back: e.g. \"Stratum Tectonicas on 3 a, ran out of time\"", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110, FontSize = 13 };

            var save = Btn(exists ? "Save" : "☆ Bookmark", () =>
            {
                var t = targets[Math.Max(0, bodyBox.SelectedIndex)];
                // one bookmark per target: editing towards a body that already has one updates that one
                var lb = t.name == null ? null : new LayoutBody { Name = t.name, BodyId = t.id ?? -1 };
                var other = lb != null ? store.ForBody(b.Address, b.System, lb) : store.SystemOnly(b.Address, b.System);
                if (other != null && other.Id != b.Id)
                {
                    if (exists) store.Remove(b);
                    b.Id = other.Id;
                    b.Created = other.Created;
                }

                b.Body = t.name;
                b.BodyId = t.id;
                b.Reason = reason;
                b.Note = string.IsNullOrWhiteSpace(note.Text) ? null : note.Text.Trim();
                store.Save(b);
                saved = true;
                w.Close();
                if (b.Pos == null) FetchMissingPositions();
            }, BtnKind.Primary);
            var cancel = Btn("Cancel", () => w.Close(), BtnKind.Ghost);
            var remove = exists ? Btn("Remove", () =>
            {
                store.Remove(b);
                saved = true;
                w.Close();
            }, BtnKind.Ghost, "Delete this bookmark") : null;
            if (remove != null) remove.HorizontalAlignment = HorizontalAlignment.Left;
            var buttons = Hz(8, cancel, save);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            var foot = remove != null ? Dock(buttons, remove) : (Control)buttons;

            var body = V(12,
                T(exists ? "Edit bookmark" : "Bookmark", 18, Look.Text, FontWeight.SemiBold),
                T(b.System, 15, Look.AccentText, FontWeight.Medium),
                Kit.Dim("Saved in ED Toolbox only (the game has no way for apps to add galaxy map bookmarks). It shows on the Galaxy map, in Exploration → Bookmarks and in the 3D system map.", 11.5),
                Kit.Dim("Body", 12), bodyBox,
                Kit.Dim("Why", 12), reasons,
                Kit.Dim("Note", 12), note,
                foot);
            w.Content = new Border { Background = Look.Surface, CornerRadius = new CornerRadius(22), Padding = new Thickness(24), Margin = new Thickness(16), BoxShadow = Look.CardShadow, BorderBrush = Look.Line, BorderThickness = new Thickness(1), Child = body };
            w.Opened += (s, e) => note.Focus();
            if (owner != null) await w.ShowDialog(owner);
            else
            {
                var closed = new TaskCompletionSource<bool>();
                w.Closed += (s, e) => closed.TrySetResult(true);
                w.Show();
                await closed.Task;
            }

            return saved;
        }

        /// <summary>A card showing a system's bookmarks (notes), with edit buttons. Empty when there are none.</summary>
        public static Control NotesFor(string system, long address, SystemLayout layout, Visual from)
        {
            var list = SystemBookmarks.Instance.ForSystem(address, system);
            if (list.Count == 0) return null;
            var p = new StackPanel { Spacing = 6 };
            foreach (var bm in list)
            {
                var mark = bm;
                var head = Dock(Btn("Edit", () => _ = Edit(from, mark, layout), BtnKind.Ghost),
                    V(2, T("🔖 " + (bm.IsBody ? bm.ShortBody : "Whole system"), 13, Look.Warn, FontWeight.SemiBold, false),
                        bm.Reason != null ? (Control)Kit.Dim(bm.Reason + " · " + bm.Updated.ToLocalTime().ToString("d MMM yyyy"), 11) : Kit.Dim(bm.Updated.ToLocalTime().ToString("d MMM yyyy"), 11)));
                var item = V(4, head);
                if (!string.IsNullOrEmpty(bm.Note)) item.Children.Add(T(bm.Note, 12.5, Look.Text));
                p.Children.Add(new Border { Background = Look.WarnSoft, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8), Child = item });
            }

            return p;
        }
    }
}
