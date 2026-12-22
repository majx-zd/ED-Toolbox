using System;
using Avalonia;
using Avalonia.Media;

namespace EDToolbox
{
    /// <summary>
    /// The ruler on the galaxy maps: a start and an end point, each snapped to a system when one was clicked.
    /// Distances are true 3D distances in light years (X / Y / Z from the journals, EDSM or Spansh).
    /// </summary>
    public class MeasureTool
    {
        public static readonly SolidColorBrush Brush = new SolidColorBrush(Color.FromRgb(0xF4, 0x72, 0xB6));

        public bool On;
        public GalaxyMarker A, B;

        /// <summary>True while the start is set and the line still follows the pointer.</summary>
        public bool Live => On && A != null && B == null;

        /// <summary>A click (or a release after a drag) on a system or a point. Returns true when it locked a measurement.</summary>
        public bool Click(GalaxyMarker at)
        {
            if (at == null) return false;
            if (B != null && IsPoint(at))
            {
                // a click on empty space after a measurement clears it
                Clear();
                return false;
            }

            if (A == null || B != null)
            {
                A = at;
                B = null;
                return false;
            }

            if (Same(A, at)) return false;
            B = at;
            return true;
        }

        public void Clear()
        {
            A = null;
            B = null;
        }

        public static bool Same(GalaxyMarker a, GalaxyMarker b) => a == b || (a != null && b != null && a.X == b.X && a.Y == b.Y && a.Z == b.Z);

        public static double Distance(GalaxyMarker a, GalaxyMarker b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

        public static string Ly(double d) => d < 100 ? $"{d:N2} ly" : d < 10000 ? $"{d:N1} ly" : $"{d:N0} ly";

        /// <summary>A marker for "You" so the ruler can start or end at your position.</summary>
        public static GalaxyMarker You(double[] me) => me == null ? null : new GalaxyMarker { Name = "You", Kind = "You", X = me[0], Y = me[1], Z = me[2] };

        /// <summary>A free point (no system under the click): its height is taken from the other end, or the plane.</summary>
        public static GalaxyMarker Point(double x, double y, double z) => new GalaxyMarker { Name = $"point {x:N0} / {y:N0} / {z:N0}", Kind = "MeasurePoint", X = x, Y = y, Z = z };

        public static bool IsPoint(GalaxyMarker m) => m?.Kind == "MeasurePoint";

        /// <summary>Ends that the maps don't already name (visited systems, colonies, territory…) get a label from the ruler.</summary>
        public static bool NeedsLabel(GalaxyMarker m) => m != null && !IsPoint(m) && m.Kind != "You" && m.Kind != "Landmark" && m.Kind != "Place" && m.Kind != "Bookmark" && m.Kind != "Pin" && m.Kind != "Titan" && m.Kind != "Friend";

        /// <summary>Lines for the result card: the distance, the axis deltas and jumps at your range.</summary>
        public static string[] Lines(GalaxyMarker a, GalaxyMarker b, double jumpRange)
        {
            var d = Distance(a, b);
            var flat = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
            var jumps = jumpRange > 0 && d > 0 ? $"   ·   ≈ {Math.Ceiling(d / jumpRange):N0} jumps at {jumpRange:0.#} ly (straight line)" : "";
            return new[]
            {
                $"{a.Name}  →  {b.Name}",
                $"{Ly(d)}",
                $"ΔX {b.X - a.X:+#,0.##;-#,0.##;0}   ΔY {b.Y - a.Y:+#,0.##;-#,0.##;0}   ΔZ {b.Z - a.Z:+#,0.##;-#,0.##;0}   ·   flat {Ly(flat)}{jumps}",
            };
        }

        /// <summary>The result card in the top right corner of a map.</summary>
        public void DrawCard(DrawingContext ctx, Size size, double jumpRange, GalaxyMarker liveEnd)
        {
            if (!On) return;
            string[] lines;
            if (A == null) lines = new[] { "📏 Measure", "Click a system to start", "then click (or drag to) the second system · Esc or right-click clears" };
            else if (B == null && liveEnd == null) lines = new[] { $"📏 From {A.Name}", "Move to a system and click it", "Esc or right-click clears" };
            else lines = Lines(A, B ?? liveEnd, jumpRange);
            var head = Charts.Text(lines[0], 12, Brushes.White, FontWeight.SemiBold);
            var big = Charts.Text(lines[1], B != null || liveEnd != null ? 22 : 14, Brush, FontWeight.Bold);
            var small = Charts.Text(lines[2], 11, new SolidColorBrush(Color.FromRgb(0xC0, 0xC8, 0xD8)));
            var w = Math.Max(head.Width, Math.Max(big.Width, small.Width)) + 24;
            var h = head.Height + big.Height + small.Height + 18;
            var x = size.Width - w - 14;
            var y = 14.0;
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x0E, 0x16)), new Pen(new SolidColorBrush(Color.FromArgb(0x90, Brush.Color.R, Brush.Color.G, Brush.Color.B)), 1.2), new RoundedRect(new Rect(x, y, w, h), 12));
            ctx.DrawText(head, new Point(x + 12, y + 8));
            ctx.DrawText(big, new Point(x + 12, y + 8 + head.Height));
            ctx.DrawText(small, new Point(x + 12, y + 10 + head.Height + big.Height));
        }

        /// <summary>The ruler line between two screen points with the distance in a pill at its middle.</summary>
        public static void DrawLine(DrawingContext ctx, Point a, Point b, double ly, bool locked, bool snapped)
        {
            var pen = new Pen(Brush, locked ? 2.4 : 1.8) { DashStyle = locked ? null : new DashStyle(new double[] { 6, 4 }, 0) };
            ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 4.5), a, b);
            ctx.DrawLine(pen, a, b);
            End(ctx, a);
            if (locked || snapped) End(ctx, b);
            else ctx.DrawEllipse(Brush, null, b, 2.5, 2.5);
            var t = Charts.Text(Ly(ly), 12.5, Brushes.White, FontWeight.Bold);
            var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var len = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            if (len < t.Width + 40) mid = new Point(b.X + 16, b.Y + 10); // short line: put the label beside the end
            var r = new Rect(mid.X - t.Width / 2 - 8, mid.Y - t.Height / 2 - 3, t.Width + 16, t.Height + 6);
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xEE, 0x3B, 0x0A, 0x24)), new Pen(Brush, 1.2), new RoundedRect(r, r.Height / 2));
            ctx.DrawText(t, new Point(r.X + 8, r.Y + 3));
        }

        public static void End(DrawingContext ctx, Point p)
        {
            ctx.DrawEllipse(null, new Pen(Brush, 2), p, 8, 8);
            ctx.DrawEllipse(Brush, null, p, 3, 3);
        }
    }
}
