using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EDToolbox
{
    /// <summary>
    /// A heading tape like a fighter HUD: the degrees scroll under a fixed centre mark, with N / NE / E … letters,
    /// the exact heading in a box above, and optional gold marks for places on the planet (bearing in degrees).
    /// </summary>
    public class CompassStrip : Control
    {
        public double Heading { get; set; }

        /// <summary>How many degrees the strip shows from edge to edge.</summary>
        public double Span { get; set; } = 120;

        /// <summary>Places to mark on the tape: bearing (degrees from north) and a short label.</summary>
        public List<(double Bearing, string Label)> Marks { get; } = new List<(double, string)>();

        public IBrush Ink { get; set; } = OverlayWindow.Ink;
        public IBrush Dim { get; set; } = OverlayWindow.InkDim;
        public IBrush Mark { get; set; } = OverlayWindow.InkGold;
        public IBrush Accent { get; set; } = OverlayWindow.InkGood;

        private static readonly string[] Cardinal = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        public CompassStrip()
        {
            Width = 480;
            Height = 64;
        }

        /// <summary>-180..180: how far a bearing is to the right of the heading.</summary>
        public static double Relative(double bearing, double heading)
        {
            var d = (bearing - heading) % 360;
            if (d > 180) d -= 360;
            if (d < -180) d += 360;
            return d;
        }

        public override void Render(DrawingContext ctx)
        {
            var w = Bounds.Width;
            var h = Bounds.Height;
            if (w < 40 || h < 30) return;
            var heading = ((Heading % 360) + 360) % 360;
            var cx = w / 2;
            var pxPerDeg = w / Span;
            const double top = 22; // room for the heading box above the tape
            var baseline = h - 4;
            var thin = new Pen(Dim, 1);
            var thick = new Pen(Ink, 1.6);

            // baseline of the tape, fading out at both ends
            var fade = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(((ISolidColorBrush)Dim).Color, 0.15), new GradientStop(((ISolidColorBrush)Dim).Color, 0.85), new GradientStop(Colors.Transparent, 1) }
            };
            ctx.DrawLine(new Pen(fade, 1), new Point(0, baseline), new Point(w, baseline));

            // ticks every 5°, longer every 15°, labels every 15° (letters on the eight compass points)
            var first = (int)Math.Floor((heading - Span / 2) / 5) * 5;
            for (var deg = first; deg <= heading + Span / 2 + 5; deg += 5)
            {
                var x = cx + (deg - heading) * pxPerDeg;
                if (x < 2 || x > w - 2) continue;
                var norm = ((deg % 360) + 360) % 360;
                var edge = Math.Min(x, w - x) / (w * 0.18); // fade near the ends
                var alpha = Math.Max(0.15, Math.Min(1, edge));
                using (ctx.PushOpacity(alpha))
                {
                    var major = norm % 15 == 0;
                    var len = norm % 45 == 0 ? 14 : major ? 10 : 5;
                    ctx.DrawLine(major ? thick : thin, new Point(x, baseline), new Point(x, baseline - len));
                    if (!major) continue;
                    var isPoint = norm % 45 == 0;
                    var text = isPoint ? Cardinal[norm / 45] : norm.ToString("000");
                    var ft = Charts.Text(text, isPoint ? 14 : 11, isPoint ? (norm == 0 ? Accent : Ink) : Dim, isPoint ? FontWeight.SemiBold : FontWeight.Normal);
                    ctx.DrawText(ft, new Point(x - ft.Width / 2, baseline - len - ft.Height - 1));
                }
            }

            // places: a small gold triangle on the tape, or an arrow at the edge when they're behind you
            foreach (var m in Marks)
            {
                var rel = Relative(m.Bearing, heading);
                var off = Math.Abs(rel) > Span / 2 - 4;
                var x = off ? (rel < 0 ? 8 : w - 8) : cx + rel * pxPerDeg;
                var y = baseline + 1;
                var tri = new StreamGeometry();
                using (var g = tri.Open())
                {
                    if (off)
                    {
                        var dir = rel < 0 ? -1 : 1;
                        g.BeginFigure(new Point(x + dir * 6, y - 8), true);
                        g.LineTo(new Point(x - dir * 4, y - 14));
                        g.LineTo(new Point(x - dir * 4, y - 2));
                    }
                    else
                    {
                        g.BeginFigure(new Point(x, y - 7), true);
                        g.LineTo(new Point(x - 6, y + 2));
                        g.LineTo(new Point(x + 6, y + 2));
                    }

                    g.EndFigure(true);
                }

                ctx.DrawGeometry(Mark, null, tri);
            }

            // the fixed centre mark and the heading readout
            var box = Charts.Text(Math.Round(heading) % 360 + "°", 15, Ink, FontWeight.SemiBold);
            var bw = Math.Max(48, box.Width + 16);
            var rect = new Rect(cx - bw / 2, 0, bw, top - 2);
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), new Pen(Accent, 1.4), rect, 3, 3);
            ctx.DrawText(box, new Point(cx - box.Width / 2, (top - 2 - box.Height) / 2));
            var caret = new StreamGeometry();
            using (var g = caret.Open())
            {
                g.BeginFigure(new Point(cx - 6, top), true);
                g.LineTo(new Point(cx + 6, top));
                g.LineTo(new Point(cx, top + 7));
                g.EndFigure(true);
            }

            ctx.DrawGeometry(Accent, null, caret);
            ctx.DrawLine(new Pen(Accent, 2), new Point(cx, baseline - 16), new Point(cx, baseline));
        }
    }
}
