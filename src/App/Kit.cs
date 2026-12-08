using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace EDToolbox
{
    public enum BtnKind { Primary, Soft, Ghost, Dark }

    /// <summary>Builders for the code-built UI: one place for the dashboard look.</summary>
    public static class Kit
    {
        public static readonly FontFamily Font = new FontFamily("fonts:Inter#Inter, Segoe UI, Arial");

        public static void Ui(Action a)
        {
            if (Dispatcher.UIThread.CheckAccess()) a();
            else Dispatcher.UIThread.Post(a);
        }

        // ------------------------------------------------------------------ text

        public static TextBlock T(string text, double size = 13, IBrush brush = null, FontWeight weight = FontWeight.Normal, bool wrap = true) =>
            new TextBlock { Text = text, FontSize = size, Foreground = brush ?? Look.Text, FontWeight = weight, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis };

        public static TextBlock Dim(string text, double size = 12) => T(text, size, Look.Dim);

        public static TextBlock Title(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.NoWrap, FontSize = 40, FontWeight = FontWeight.Light, Foreground = Look.Text, LetterSpacing = -0.6 };

        public static TextBlock H(string text, double size = 16) => new TextBlock { Text = text, FontSize = size, FontWeight = FontWeight.SemiBold, Foreground = Look.Text, Margin = new Thickness(0, 0, 0, 2) };

        public static TextBlock Big(string text, double size = 30) => new TextBlock { Text = text, FontSize = size, FontWeight = FontWeight.SemiBold, Foreground = Look.Text, LetterSpacing = -0.5 };

        // ------------------------------------------------------------------ layout

        public static StackPanel V(double spacing, params Control[] children)
        {
            var p = new StackPanel { Spacing = spacing };
            foreach (var c in children.Where(c => c != null)) p.Children.Add(c);
            return p;
        }

        public static StackPanel Hz(double spacing, params Control[] children)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
            foreach (var c in children.Where(c => c != null)) p.Children.Add(c);
            return p;
        }

        public static Grid Cols(string columns, double gap, params Control[] children)
        {
            var defs = new ColumnDefinitions(columns);
            var g = new Grid();
            for (var i = 0; i < defs.Count; i++)
            {
                g.ColumnDefinitions.Add(defs[i]);
                if (i < defs.Count - 1 && gap > 0) g.ColumnDefinitions.Add(new ColumnDefinition(gap, GridUnitType.Pixel));
            }

            for (var i = 0; i < children.Length; i++)
            {
                if (children[i] == null) continue;
                Grid.SetColumn(children[i], gap > 0 ? i * 2 : i);
                g.Children.Add(children[i]);
            }

            return g;
        }

        public static DockPanel Dock(Control right, Control fill)
        {
            var d = new DockPanel();
            if (right != null)
            {
                DockPanel.SetDock(right, Avalonia.Controls.Dock.Right);
                d.Children.Add(right);
            }

            d.Children.Add(fill);
            return d;
        }

        public static Border Card(Control child, double padding = 20) => new Border
        {
            Background = Look.Surface,
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(padding),
            BoxShadow = Look.CardShadow,
            Child = child
        }.Track();

        /// <summary>Keeps a card's shadow in step with dark / light.</summary>
        public static Border Track(this Border b)
        {
            Look.Changed += () => b.BoxShadow = Look.CardShadow;
            return b;
        }

        public static Border Inset(Control child, double padding = 12) => new Border { Background = Look.Surface2, CornerRadius = new CornerRadius(14), Padding = new Thickness(padding), Child = child };

        public static Control CardHeader(string title, string subtitle = null, Control right = null)
        {
            var left = V(2, H(title), subtitle == null ? null : Dim(subtitle));
            return Dock(right, left);
        }

        /// <summary>Page body with a filter / action row on top.</summary>
        /// <summary>Toolbar hosts and their bars: the shell lifts a page's bars into the header, under the tab selector.</summary>
        public static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Control> ToolbarBars = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, Control>();

        /// <summary>The filter bars of a page's content (nested toolbars stack), detached from it.</summary>
        public static Control TakeFilters(Control content)
        {
            var bars = new List<Control>();
            var c = content;
            while (c != null && ToolbarBars.TryGetValue(c, out var bar))
            {
                bars.Add(bar);
                c = (c as DockPanel)?.Children.OfType<Control>().LastOrDefault();
            }

            if (bars.Count == 0) return null;
            foreach (var b in bars)
            {
                Detach(b);
                b.Margin = new Thickness(0);
            }

            return bars.Count == 1 ? bars[0] : V(10, bars.ToArray());
        }

        public static DockPanel Toolbar(Control bar, Control body)
        {
            var d = new DockPanel();
            if (bar != null)
            {
                ToolbarBars.AddOrUpdate(d, bar);
                Detach(bar);
                bar.Margin = new Thickness(0, 0, 0, 16);
                bar.HorizontalAlignment = HorizontalAlignment.Left;
                DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top);
                d.Children.Add(bar);
            }

            d.Children.Add(body);
            return d;
        }

        public static Border Sep() => new Border { Height = 1, Background = Look.Line, Margin = new Thickness(0, 6, 0, 6) };

        // ------------------------------------------------------------------ buttons

        public static Tap Btn(string text, Action click, BtnKind kind = BtnKind.Soft, string tip = null)
        {
            var label = T(text, 13, null, FontWeight.Medium, false);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new Tap { Child = label, CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 8), MinHeight = 36 };
            switch (kind)
            {
                case BtnKind.Primary:
                    b.Normal = Look.Accent;
                    b.Hovered = Look.Second;
                    label.Foreground = Look.OnAccent;
                    break;
                case BtnKind.Dark:
                    b.Normal = Look.ActivePill;
                    b.Hovered = Look.Accent;
                    label.Foreground = Look.OnActivePill;
                    break;
                case BtnKind.Ghost:
                    b.Normal = Brushes.Transparent;
                    b.BorderBrush = Look.Line;
                    b.BorderThickness = new Thickness(1);
                    break;
                default:
                    b.Normal = Look.Surface2;
                    break;
            }

            b.Hovered = kind == BtnKind.Soft || kind == BtnKind.Ghost ? Look.Hover : b.Hovered;
            if (click != null) b.Click += click;
            if (tip != null) ToolTip.SetTip(b, tip);
            b.Paint();
            return b;
        }

        public static Tap Icon(string glyph, string tip, Action click, double size = 40)
        {
            var t = T(glyph, size * 0.42, null, FontWeight.Normal, false);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            var b = new Tap { Child = t, Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Normal = Look.Surface, Hovered = Look.Hover };
            if (tip != null) ToolTip.SetTip(b, tip);
            if (click != null) b.Click += click;
            b.Paint();
            return b;
        }

        public static Border Chip(string text, IBrush back = null, IBrush fore = null, double size = 11.5) => new Border
        {
            Background = back ?? Look.Surface2,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = T(text, size, fore ?? Look.Dim, FontWeight.Medium, false)
        };

        public static Border Good(string text) => Chip(text, Look.GoodSoft, Look.Good);
        public static Border Bad(string text) => Chip(text, Look.BadSoft, Look.Bad);
        public static Border Warn(string text) => Chip(text, Look.WarnSoft, Look.Warn);
        public static Border Info(string text) => Chip(text, Look.InfoSoft, Look.Info);
        public static Border AccentChip(string text) => Chip(text, Look.AccentSoft, Look.AccentText);

        /// <summary>Pill segmented control ("Materials | Data | Odyssey"), like the reference's navigation.</summary>
        public class Segmented : Border
        {
            private readonly List<(string key, Tap tap, TextBlock label)> items = new List<(string, Tap, TextBlock)>();
            public string Selected { get; private set; }
            public event Action<string> Changed;

            public Segmented(IEnumerable<(string key, string label)> options, string selected, double size = 13)
            {
                Background = Look.Surface;
                CornerRadius = new CornerRadius(22);
                Padding = new Thickness(4);
                BoxShadow = Look.CardShadow;
                this.Track();
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
                foreach (var (key, text) in options)
                {
                    var label = T(text, size, Look.Text, FontWeight.Medium, false);
                    label.VerticalAlignment = VerticalAlignment.Center;
                    var tap = new Tap { Child = label, CornerRadius = new CornerRadius(18), Padding = new Thickness(15, 7), ActiveBrush = Look.ActivePill };
                    var k = key;
                    tap.Click += () => Select(k, true);
                    items.Add((key, tap, label));
                    row.Children.Add(tap);
                }

                Child = row;
                Select(selected ?? items.FirstOrDefault().key, false);
            }

            public void Select(string key, bool raise)
            {
                Selected = key;
                foreach (var (k, tap, label) in items)
                {
                    tap.Active = k == key;
                    label.Foreground = k == key ? Look.OnActivePill : Look.Text;
                }

                if (raise) Changed?.Invoke(key);
            }
        }

        // ------------------------------------------------------------------ data display

        /// <summary>Stat tile: label, big value, optional delta chip and sparkline.</summary>
        public static Border Stat(string label, out TextBlock value, out Border delta, out TextBlock note, Sparkline spark = null)
        {
            value = Big("—");
            delta = Chip("", Look.GoodSoft, Look.Good);
            delta.IsVisible = false;
            note = Dim("", 12);
            var top = Dock(null, T(label, 13, Look.Dim, FontWeight.Medium));
            var content = V(6, top, Hz(10, value, delta), note);
            if (spark != null) content.Children.Add(spark);
            return Card(content, 20);
        }

        public static void SetDelta(Border chip, double change, string text = null)
        {
            chip.IsVisible = !double.IsNaN(change);
            if (!chip.IsVisible) return;
            var up = change >= 0;
            chip.Background = up ? Look.GoodSoft : Look.BadSoft;
            ((TextBlock)chip.Child).Foreground = up ? Look.Good : Look.Bad;
            ((TextBlock)chip.Child).Text = text ?? (up ? "↑ " : "↓ ") + Math.Abs(change).ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        public static Control KeyValue(string key, string value, IBrush brush = null) =>
            Dock(T(value, 13, brush ?? Look.Text, FontWeight.Medium, false), T(key, 13, Look.Dim, FontWeight.Normal, false));

        public static Control Meter(string label, double value, string right, IBrush fill = null)
        {
            var bar = new HatchBar { Value = value, Fill = fill ?? Look.Accent, Margin = new Thickness(0, 6, 0, 0) };
            return V(0, Dock(T(right, 12, Look.Dim, FontWeight.Normal, false), T(label, 13, Look.Text, FontWeight.Medium, false)), bar);
        }

        public static Control Empty(string text, string glyph = "◌")
        {
            var g = T(glyph, 28, Look.Faint);
            g.HorizontalAlignment = HorizontalAlignment.Center;
            var t = T(text, 13, Look.Dim);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.TextAlignment = TextAlignment.Center;
            t.MaxWidth = 420;
            return new Border { Padding = new Thickness(16, 26), Child = V(8, g, t) };
        }

        public static Border Avatar(string name, double size = 40)
        {
            var initials = string.Concat((name ?? "?").Split(new[] { ' ', '_', '-' }, StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
            var t = T(initials.Length == 0 ? "?" : initials, size * 0.38, Look.OnAccent, FontWeight.SemiBold, false);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Look.Accent, Child = t };
        }

        // ------------------------------------------------------------------ inputs

        public static TextBox Input(string watermark, string text = null, double width = double.NaN) => new TextBox
        {
            Watermark = watermark,
            Text = text,
            Width = width,
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(14, 8),
            MinHeight = 38,
            VerticalContentAlignment = VerticalAlignment.Center
        };

        /// <summary>A text box that suggests system names from your history, Spansh and EDSM while you type.</summary>
        public static AutoCompleteBox SystemBox(string watermark, string text = null) => FillOnPick(new AutoCompleteBox
        {
            Watermark = watermark,
            Text = text,
            CornerRadius = new CornerRadius(18),
            MinHeight = 38,
            MinimumPrefixLength = 2,
            MinimumPopulateDelay = TimeSpan.FromMilliseconds(250),
            FilterMode = AutoCompleteFilterMode.None,
            MaxDropDownHeight = 340,
            AsyncPopulator = async (t, ct) => (await EDEngineer.Outfitting.Engine.SystemNames.SuggestAsync(t, 12, ct)).Cast<object>()
        });

        /// <summary>
        /// Makes a click on a suggestion always put that suggestion in the box. AutoCompleteBox's own click commit can be
        /// lost (e.g. when the list is refreshed as focus moves into the drop-down), so the clicked item is applied here too.
        /// </summary>
        public static AutoCompleteBox FillOnPick(AutoCompleteBox box)
        {
            box.AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent, (s, e) =>
            {
                if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left) return;
                var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true);
                var text = item?.Content?.ToString() ?? item?.DataContext?.ToString();
                if (string.IsNullOrEmpty(text)) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (box.Text != text) box.Text = text;
                    box.IsDropDownOpen = false;
                    box.CaretIndex = text.Length;
                    box.Focus();
                });
            }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
            return box;
        }

        /// <summary>
        /// Keeps a table's column header in view while the page scrolls: once the header would scroll off the top of the
        /// enclosing ScrollViewer it is shifted down to stay pinned there, until the end of <paramref name="table"/> is reached.
        /// </summary>
        public static void StickyHeader(Border header, Control table)
        {
            header.ZIndex = 10;
            header.Background ??= Look.Surface;
            var shift = new TranslateTransform();
            header.RenderTransform = shift;
            ScrollViewer sv = null;
            void Update()
            {
                if (sv == null || !table.IsAttachedToVisualTree()) return;
                var top = table.TranslatePoint(new Point(0, 0), sv);
                if (top == null) return;
                var max = Math.Max(0, table.Bounds.Height - header.Bounds.Height * 2);
                var y = Math.Min(Math.Max(0, -top.Value.Y), max);
                if (Math.Abs(shift.Y - y) > 0.1) shift.Y = y;
            }

            void Changed(object s, ScrollChangedEventArgs e) => Update();
            header.AttachedToVisualTree += (s, e) =>
            {
                sv = header.FindAncestorOfType<ScrollViewer>();
                if (sv == null) return;
                sv.ScrollChanged += Changed;
                Dispatcher.UIThread.Post(Update, DispatcherPriority.Loaded);
            };
            header.DetachedFromVisualTree += (s, e) =>
            {
                if (sv != null) sv.ScrollChanged -= Changed;
                sv = null;
            };
        }

        public static ScrollViewer Scroll(Control content) => new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        // ------------------------------------------------------------------ misc

        /// <summary>Removes a control from wherever it currently sits, so it can be placed elsewhere.</summary>
        public static void Detach(Control c)
        {
            switch (c?.Parent)
            {
                case Panel p:
                    p.Children.Remove(c);
                    break;
                case ContentControl cc:
                    cc.Content = null;
                    break;
                case Decorator d:
                    d.Child = null;
                    break;
                case ContentPresenter cp:
                    cp.Content = null;
                    break;
            }
        }

        public static string Credits(long v) => v.ToString("N0", CultureInfo.InvariantCulture) + " cr";

        public static string ShortCr(double v) => Charts.Short(v) + " cr";

        public static string Ago(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            if (d.TotalMinutes < 1) return "just now";
            if (d.TotalHours < 1) return $"{d.TotalMinutes:0} min ago";
            if (d.TotalDays < 1) return $"{d.TotalHours:0} h ago";
            return $"{d.TotalDays:0} d ago";
        }

        public static void Open(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // no browser
            }
        }

        public static async void Copy(Visual from, string text)
        {
            try
            {
                var clip = TopLevel.GetTopLevel(from)?.Clipboard;
                if (clip != null) await clip.SetTextAsync(text);
            }
            catch
            {
                // clipboard busy
            }
        }

        public static string Arrow(double relative)
        {
            relative = (relative % 360 + 360) % 360;
            string[] arrows = { "↑", "↗", "→", "↘", "↓", "↙", "←", "↖" };
            return arrows[(int)Math.Round(relative / 45) % 8];
        }
    }
}
