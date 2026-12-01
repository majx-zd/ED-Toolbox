using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace EDToolbox
{
    /// <summary>Clickable rounded surface with hover / pressed colours (buttons, pills, chips, list rows).</summary>
    public class Tap : Border
    {
        public IBrush Normal { get; set; } = Brushes.Transparent;
        public IBrush Hovered { get; set; }
        public IBrush Pressed { get; set; }
        public event Action Click;
        private bool over, down, active;
        public IBrush ActiveBrush { get; set; }

        public Tap()
        {
            Cursor = new Cursor(StandardCursorType.Hand);
            Hovered = Look.Hover;
            Background = Normal;
            PointerEntered += (s, e) => { over = true; Paint(); };
            PointerExited += (s, e) => { over = false; down = false; Paint(); };
            PointerPressed += (s, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                down = true;
                Paint();
                e.Handled = true;
            };
            PointerReleased += (s, e) =>
            {
                var was = down;
                down = false;
                Paint();
                if (was && over && IsEffectivelyEnabled) Click?.Invoke();
                e.Handled = true;
            };
            AttachedToVisualTree += (s, e) => Paint();
        }

        public bool Active
        {
            get => active;
            set
            {
                active = value;
                Paint();
            }
        }

        public void Paint()
        {
            if (active && ActiveBrush != null) Background = ActiveBrush;
            else if (down && Pressed != null) Background = Pressed;
            else if (over && Hovered != null) Background = Hovered;
            else Background = Normal;
            Opacity = IsEffectivelyEnabled ? 1 : 0.45;
        }

        public void Fire() => Click?.Invoke();
    }

    /// <summary>Slim rounded bar with a diagonal hatch, like the reference charts.</summary>
    public class HatchBar : Control
    {
        public double Value { get; set; }
        public IBrush Fill { get; set; } = Look.Accent;
        public IBrush Track { get; set; } = Look.Surface2;
        public bool Hatched { get; set; } = true;

        public HatchBar()
        {
            Height = 8;
            Look.Changed += InvalidateVisual;
        }

        public void Set(double value, IBrush fill = null)
        {
            Value = value;
            if (fill != null) Fill = fill;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var r = new Rect(Bounds.Size);
            var radius = r.Height / 2;
            context.DrawRectangle(Track, null, new RoundedRect(r, radius));
            var v = double.IsNaN(Value) ? 0 : Math.Max(0, Math.Min(1, Value));
            if (v <= 0) return;
            var fill = new Rect(0, 0, Math.Max(r.Height, r.Width * v), r.Height);
            using (context.PushClip(new RoundedRect(fill, radius)))
            {
                context.DrawRectangle(Fill, null, fill);
                if (Hatched) Charts.DrawHatch(context, fill, new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), 1.6), 6);
            }
        }
    }

    public static class Charts
    {
        public static void DrawHatch(DrawingContext context, Rect r, IPen pen, double spacing)
        {
            for (var x = r.Left - r.Height; x < r.Right; x += spacing)
                context.DrawLine(pen, new Point(x, r.Bottom), new Point(x + r.Height, r.Top));
        }

        public static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
            new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Kit.Font, FontStyle.Normal, weight), size, brush);

        public static string Short(double v)
        {
            var a = Math.Abs(v);
            if (a >= 1e9) return (v / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + "B";
            if (a >= 1e6) return (v / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + "M";
            if (a >= 1e3) return (v / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "k";
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Column chart in the reference style: hatched light bars, one solid highlighted bar (today, or the one under the
    /// mouse) with a value bubble above it, dashed grid lines and soft labels.
    /// </summary>
    public class BarChart : Control
    {
        public double[] Values = new double[0];
        public string[] Labels = new string[0];
        public Func<double, string> Format = v => Charts.Short(v);
        public int Highlight = -1;
        private int hover = -1;

        public BarChart()
        {
            MinHeight = 180;
            Look.Changed += InvalidateVisual;
            PointerMoved += (s, e) =>
            {
                var i = IndexAt(e.GetPosition(this).X);
                if (i != hover)
                {
                    hover = i;
                    InvalidateVisual();
                }
            };
            PointerExited += (s, e) =>
            {
                hover = -1;
                InvalidateVisual();
            };
        }

        public void Set(double[] values, string[] labels, int highlight, Func<double, string> format = null)
        {
            Values = values;
            Labels = labels;
            Highlight = highlight;
            if (format != null) Format = format;
            InvalidateVisual();
        }

        private const double Left = 44, Bottom = 24, Top = 34;

        private int IndexAt(double x)
        {
            if (Values.Length == 0) return -1;
            var slot = (Bounds.Width - Left) / Values.Length;
            var i = (int)((x - Left) / slot);
            return i >= 0 && i < Values.Length ? i : -1;
        }

        private static double Nice(double max)
        {
            if (max <= 0) return 1;
            var exp = Math.Pow(10, Math.Floor(Math.Log10(max)));
            foreach (var m in new[] { 1, 2, 2.5, 5, 10 })
                if (m * exp >= max) return m * exp;
            return 10 * exp;
        }

        public override void Render(DrawingContext context)
        {
            var w = Bounds.Width;
            var h = Bounds.Height;
            if (w < 60 || h < 60) return;
            var max = Nice(Values.Length == 0 ? 1 : Values.Max());
            var plotH = h - Bottom - Top;
            var gridPen = new Pen(Look.Line, 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) };
            for (var g = 0; g <= 4; g++)
            {
                var y = Top + plotH - plotH * g / 4;
                context.DrawLine(gridPen, new Point(Left, y), new Point(w, y));
                var label = Charts.Text(Format(max * g / 4), 11, Look.Faint);
                context.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
            }

            if (Values.Length == 0) return;
            var slot = (w - Left) / Values.Length;
            var barW = Math.Min(46, slot * 0.62);
            var selected = hover >= 0 ? hover : Highlight;
            var hatchPen = new Pen(Look.Hatch, 1.4);
            for (var i = 0; i < Values.Length; i++)
            {
                var v = Math.Max(0, Values[i]);
                var bh = Math.Max(v > 0 ? 6 : 3, plotH * v / max);
                var x = Left + slot * i + (slot - barW) / 2;
                var rect = new Rect(x, Top + plotH - bh, barW, bh);
                var rr = new RoundedRect(rect, Math.Min(10, barW / 3));
                if (i == selected)
                {
                    context.DrawRectangle(Look.Accent, null, rr);
                }
                else
                {
                    context.DrawRectangle(Look.Surface2, new Pen(Look.Line, 1), rr);
                    using (context.PushClip(rr)) Charts.DrawHatch(context, rect, hatchPen, 7);
                }

                if (i < Labels.Length && (Values.Length <= 16 || i % 2 == 0 || i == selected))
                {
                    var t = Charts.Text(Labels[i], 11, i == selected ? Look.Text : Look.Faint, i == selected ? FontWeight.SemiBold : FontWeight.Normal);
                    context.DrawText(t, new Point(x + barW / 2 - t.Width / 2, h - Bottom + 6));
                }
            }

            if (selected >= 0 && selected < Values.Length)
            {
                var v = Math.Max(0, Values[selected]);
                var bh = Math.Max(v > 0 ? 6 : 3, plotH * v / max);
                var cx = Left + slot * selected + slot / 2;
                var t = Charts.Text(Format(Values[selected]), 12, Look.Bg, FontWeight.SemiBold);
                var bw = t.Width + 18;
                var bx = Math.Max(Left, Math.Min(w - bw, cx - bw / 2));
                var by = Math.Max(0, Top + plotH - bh - 30);
                context.DrawRectangle(Look.Text, null, new RoundedRect(new Rect(bx, by, bw, 24), 12));
                context.DrawText(t, new Point(bx + 9, by + 12 - t.Height / 2));
            }
        }
    }

    /// <summary>Ring gauge (fill level) with a big centred value.</summary>
    public class Donut : Control
    {
        public double Value;
        public string Center = "";
        public string Caption = "";
        public IBrush Fill = Look.Accent;

        public Donut()
        {
            Width = Height = 120;
            Look.Changed += InvalidateVisual;
        }

        public void Set(double value, string center, string caption, IBrush fill = null)
        {
            Value = value;
            Center = center;
            Caption = caption;
            if (fill != null) Fill = fill;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var size = Math.Min(Bounds.Width, Bounds.Height);
            var thick = size * 0.11;
            var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
            var radius = size / 2 - thick / 2 - 1;
            context.DrawEllipse(null, new Pen(Look.Surface2, thick), c, radius, radius);
            var v = Math.Max(0, Math.Min(0.9999, Value));
            if (v > 0)
            {
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    var start = new Point(c.X, c.Y - radius);
                    var angle = v * Math.PI * 2 - Math.PI / 2;
                    var end = new Point(c.X + radius * Math.Cos(angle), c.Y + radius * Math.Sin(angle));
                    g.BeginFigure(start, false);
                    g.ArcTo(end, new Size(radius, radius), 0, v > 0.5, SweepDirection.Clockwise);
                    g.EndFigure(false);
                }

                context.DrawGeometry(null, new Pen(Fill, thick, lineCap: PenLineCap.Round), geo);
            }

            var t = Charts.Text(Center, size * 0.2, Look.Text, FontWeight.SemiBold);
            var cap = Charts.Text(Caption, Math.Max(10, size * 0.09), Look.Dim);
            var total = t.Height + (string.IsNullOrEmpty(Caption) ? 0 : cap.Height);
            context.DrawText(t, new Point(c.X - t.Width / 2, c.Y - total / 2));
            if (!string.IsNullOrEmpty(Caption)) context.DrawText(cap, new Point(c.X - cap.Width / 2, c.Y - total / 2 + t.Height));
        }
    }

    /// <summary>Small line chart for trends inside stat tiles.</summary>
    public class Sparkline : Control
    {
        public double[] Values = new double[0];

        public Sparkline()
        {
            Height = 34;
            Look.Changed += InvalidateVisual;
        }

        public void Set(IEnumerable<double> values)
        {
            Values = values.ToArray();
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            if (Values.Length < 2) return;
            var max = Math.Max(1e-9, Values.Max());
            var w = Bounds.Width;
            var h = Bounds.Height - 4;
            var pts = Values.Select((v, i) => new Point(w * i / (Values.Length - 1), 2 + h - h * v / max)).ToList();
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(pts[0], false);
                foreach (var p in pts.Skip(1)) g.LineTo(p);
                g.EndFigure(false);
            }

            context.DrawGeometry(null, new Pen(Look.Accent, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geo);
            var last = pts[pts.Count - 1];
            context.DrawEllipse(Look.Accent, null, last, 3.5, 3.5);
        }
    }
}

namespace EDToolbox
{
    /// <summary>Semicircle gauge with the value written inside the arc.</summary>
    public class Gauge : Avalonia.Controls.Control
    {
        public double Value;
        public string Text = "";
        public Avalonia.Media.IBrush Fill = Look.Accent;
        public Avalonia.Media.IBrush TextBrush = Look.Text;

        public Gauge()
        {
            Height = 66;
            Look.Changed += InvalidateVisual;
        }

        public override void Render(Avalonia.Media.DrawingContext ctx)
        {
            var w = Bounds.Width;
            var h = Bounds.Height;
            var thick = 9.0;
            var r = System.Math.Min(w / 2 - thick, h - thick / 2 - 2);
            if (r < 10) return;
            var c = new Avalonia.Point(w / 2, h - 2);
            Avalonia.Media.StreamGeometry Arc(double from, double to)
            {
                var g = new Avalonia.Media.StreamGeometry();
                using (var gc = g.Open())
                {
                    var a0 = System.Math.PI * (1 - from);
                    var a1 = System.Math.PI * (1 - to);
                    gc.BeginFigure(new Avalonia.Point(c.X + r * System.Math.Cos(a0), c.Y - r * System.Math.Sin(a0)), false);
                    gc.ArcTo(new Avalonia.Point(c.X + r * System.Math.Cos(a1), c.Y - r * System.Math.Sin(a1)), new Avalonia.Size(r, r), 0, false, Avalonia.Media.SweepDirection.Clockwise);
                    gc.EndFigure(false);
                }

                return g;
            }

            ctx.DrawGeometry(null, new Avalonia.Media.Pen(Look.Surface2, thick, lineCap: Avalonia.Media.PenLineCap.Round), Arc(0, 1));
            var v = System.Math.Max(0, System.Math.Min(1, double.IsNaN(Value) ? 0 : Value));
            if (v > 0.005) ctx.DrawGeometry(null, new Avalonia.Media.Pen(Fill, thick, lineCap: Avalonia.Media.PenLineCap.Round), Arc(0, v));
            var t = Charts.Text(Text, System.Math.Min(19, r * 0.42), TextBrush, Avalonia.Media.FontWeight.SemiBold);
            ctx.DrawText(t, new Avalonia.Point(c.X - t.Width / 2, c.Y - t.Height - 1));
        }
    }
}
