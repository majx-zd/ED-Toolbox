using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EDToolbox
{
    /// <summary>
    /// A top-down, heading-up radar for parking the Rhino on a surface deposit: the Rhino sits in the middle pointing up,
    /// the deposit is a gold cross-hair that moves as you drive, other spots are small diamonds and the ship is a cyan
    /// marker. The rings zoom by themselves (5 m … 5 km) so the last metres are as easy to read as the first kilometre.
    /// </summary>
    public class DepositRadar : Control
    {
        public enum Kind { Deposit, Other, Ship }

        /// <summary>The Rhino's heading in degrees (Status.json).</summary>
        public double Heading { get; set; }

        /// <summary>What to draw: bearing from the Rhino (degrees from north), distance in metres.</summary>
        public List<(double Bearing, double Metres, Kind Kind)> Marks { get; } = new List<(double, double, Kind)>();

        /// <summary>Inside this many metres the deposit counts as "under you": its ring and the Rhino turn green.</summary>
        public double OnSpot { get; set; } = 2;

        public IBrush Ink { get; set; } = OverlayWindow.Ink;
        public IBrush Dim { get; set; } = OverlayWindow.InkDim;
        public IBrush Gold { get; set; } = OverlayWindow.InkGold;
        public IBrush Good { get; set; } = OverlayWindow.InkGood;
        public IBrush Ship { get; set; } = new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFF));

        private static readonly double[] Ranges = { 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 };

        public DepositRadar()
        {
            Width = 320;
            Height = 220;
        }

        /// <summary>The ring scale: the smallest that fits the deposit (or the ship when there's no deposit) with some room.</summary>
        public double Range
        {
            get
            {
                double want = -1;
                foreach (var m in Marks)
                    if (m.Kind == Kind.Deposit) want = m.Metres;
                if (want < 0)
                    foreach (var m in Marks)
                        if (m.Kind == Kind.Ship) want = m.Metres;
                if (want < 0) return Ranges[0];
                foreach (var r in Ranges)
                    if (r >= want * 1.25) return r;
                return Ranges[Ranges.Length - 1];
            }
        }

        private static string Metres(double m) => m >= 1000 ? $"{m / 1000:0.#} km" : $"{m:0} m";

        public override void Render(DrawingContext ctx)
        {
            var w = Bounds.Width;
            var h = Bounds.Height;
            if (w < 60 || h < 60) return;
            var cx = w / 2;
            var cy = h / 2;
            var radius = Math.Min(w, h) / 2 - 6;
            var range = Range;
            var scale = radius / range;
            var heading = ((Heading % 360) + 360) % 360;

            // backdrop and rings at 1/3, 2/3 and the full range
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), new Pen(Dim, 1.2), new Point(cx, cy), radius, radius);
            var ring = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0x84, 0xA8, 0xB0)), 1, new DashStyle(new double[] { 2, 3 }, 0));
            for (var i = 1; i <= 2; i++) ctx.DrawEllipse(null, ring, new Point(cx, cy), radius * i / 3, radius * i / 3);
            ctx.DrawLine(ring, new Point(cx - radius, cy), new Point(cx + radius, cy));
            ctx.DrawLine(ring, new Point(cx, cy - radius), new Point(cx, cy + radius));
            var lbl = Charts.Text(Metres(range), 10.5, Dim);
            ctx.DrawText(lbl, new Point(cx + radius * 0.71 + 2, cy - radius * 0.71 - lbl.Height));
            var lbl3 = Charts.Text(Metres(range / 3), 10, Dim);
            ctx.DrawText(lbl3, new Point(cx + radius / 3 * 0.71 + 2, cy - radius / 3 * 0.71 - lbl3.Height));

            // north marker on the rim, turning with you
            var nA = (0 - heading) * Math.PI / 180;
            var n = Charts.Text("N", 12, Ink, FontWeight.SemiBold);
            var np = new Point(cx + Math.Sin(nA) * (radius - 9), cy - Math.Cos(nA) * (radius - 9));
            ctx.DrawText(n, new Point(np.X - n.Width / 2, np.Y - n.Height / 2));

            var onSpot = false;
            // other spots and the ship first, the deposit on top
            foreach (var pass in new[] { Kind.Other, Kind.Ship, Kind.Deposit })
                foreach (var m in Marks)
                {
                    if (m.Kind != pass) continue;
                    var a = (m.Bearing - heading) * Math.PI / 180;
                    var r = m.Metres * scale;
                    var outside = r > radius - 4;
                    if (outside) r = radius - 4;
                    var p = new Point(cx + Math.Sin(a) * r, cy - Math.Cos(a) * r);
                    var brush = m.Kind == Kind.Ship ? Ship : Gold;
                    if (outside)
                    {
                        // off the scale: an arrow on the rim pointing at it
                        var tip = new Point(cx + Math.Sin(a) * (radius + 2), cy - Math.Cos(a) * (radius + 2));
                        var side = new Point(Math.Cos(a) * 5, Math.Sin(a) * 5);
                        var back = new Point(cx + Math.Sin(a) * (radius - 9), cy - Math.Cos(a) * (radius - 9));
                        var g = new StreamGeometry();
                        using (var c = g.Open())
                        {
                            c.BeginFigure(tip, true);
                            c.LineTo(new Point(back.X + side.X, back.Y + side.Y));
                            c.LineTo(new Point(back.X - side.X, back.Y - side.Y));
                            c.EndFigure(true);
                        }

                        ctx.DrawGeometry(m.Kind == Kind.Other ? Dim : brush, null, g);
                        continue;
                    }

                    switch (m.Kind)
                    {
                        case Kind.Other:
                            Diamond(ctx, p, 4, null, new Pen(Gold, 1.2));
                            break;
                        case Kind.Ship:
                            {
                                var g = new StreamGeometry();
                                using (var c = g.Open())
                                {
                                    c.BeginFigure(new Point(p.X, p.Y - 7), true);
                                    c.LineTo(new Point(p.X + 7, p.Y + 5));
                                    c.LineTo(new Point(p.X, p.Y + 2));
                                    c.LineTo(new Point(p.X - 7, p.Y + 5));
                                    c.EndFigure(true);
                                }

                                ctx.DrawGeometry(Ship, null, g);
                                var t = Charts.Text("ship", 10, Ship);
                                ctx.DrawText(t, new Point(p.X - t.Width / 2, p.Y + 6));
                                break;
                            }
                        default:
                            {
                                onSpot = m.Metres <= OnSpot;
                                var col = onSpot ? Good : Gold;
                                // the "close enough" circle, to scale once it's bigger than a dot
                                var spot = Math.Max(7, OnSpot * scale);
                                ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xD2, 0x5A)), new Pen(col, 1.6), p, spot, spot);
                                var pen = new Pen(col, 1.6);
                                ctx.DrawLine(pen, new Point(p.X - spot - 5, p.Y), new Point(p.X - 3, p.Y));
                                ctx.DrawLine(pen, new Point(p.X + 3, p.Y), new Point(p.X + spot + 5, p.Y));
                                ctx.DrawLine(pen, new Point(p.X, p.Y - spot - 5), new Point(p.X, p.Y - 3));
                                ctx.DrawLine(pen, new Point(p.X, p.Y + 3), new Point(p.X, p.Y + spot + 5));
                                break;
                            }
                    }
                }

            // the Rhino itself, pointing up (= the way you're driving)
            var rhino = new StreamGeometry();
            using (var c = rhino.Open())
            {
                c.BeginFigure(new Point(cx, cy - 10), true);
                c.LineTo(new Point(cx + 7, cy + 8));
                c.LineTo(new Point(cx, cy + 4));
                c.LineTo(new Point(cx - 7, cy + 8));
                c.EndFigure(true);
            }

            ctx.DrawGeometry(onSpot ? Good : Ink, new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)), 1), rhino);
            var hd = Charts.Text($"{Math.Round(heading) % 360:0}°", 11, Dim);
            ctx.DrawText(hd, new Point(cx - hd.Width / 2, cy + radius - 8 - hd.Height));
        }

        private static void Diamond(DrawingContext ctx, Point p, double s, IBrush fill, IPen pen)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(p.X, p.Y - s), true);
                c.LineTo(new Point(p.X + s, p.Y));
                c.LineTo(new Point(p.X, p.Y + s));
                c.LineTo(new Point(p.X - s, p.Y));
                c.EndFigure(true);
            }

            ctx.DrawGeometry(fill, pen, g);
        }
    }
}
