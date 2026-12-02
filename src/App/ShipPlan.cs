using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    /// <summary>
    /// "Blueprint plan" of a ship for the Outfitting board: a schematic top-down hull (original generic shapes, not
    /// Frontier artwork) with every slot placed where it would sit on the ship. Hardpoints go on the wings (odd ones on
    /// the nose), core internals run down the spine from sensors at the nose to thrusters at the tail, optional
    /// internals fill the side bays and utility mounts sit on the wings behind the guns.
    /// The layout is generated from the ship's slot list, so every hull works without hand-made drawings.
    /// </summary>
    public sealed class ShipPlan
    {
        public enum Family { Dart, Delta, Wide, Heavy, Freighter }

        public const double PadW = 130, HpW = 120, PadH = 44, UtilD = 30;
        private const double Step = 52, ColGap = 8, WingGap = 14;

        public double Width, Height;
        public Family Shape;
        public Geometry Body, Wings, Canopy;
        public readonly List<Rect> Engines = new List<Rect>();
        public readonly List<(Point a, Point b)> PanelLines = new List<(Point, Point)>();
        public Point SpineTop, SpineBottom;
        public readonly Dictionary<string, Rect> Pads = new Dictionary<string, Rect>();
        public Rect Armour;

        public static Family FamilyOf(ShipDef ship)
        {
            var name = (ship.Name ?? "").ToLowerInvariant();
            if (name.Contains("type") || name.Contains("hauler") || name.Contains("beluga") || name.Contains("keelback") ||
                name.Contains("t-") || name.Contains("panther") || name.Contains("dolphin") || name.Contains("orca") || name.Contains("lynx"))
                return Family.Freighter;
            if (ship.Size >= 3) return Family.Heavy;
            if (name.Contains("diamondback") || name.Contains("asp") || name.Contains("krait") || name.Contains("python") ||
                name.Contains("mandalay") || name.Contains("chieftain") || name.Contains("crusader") || name.Contains("challenger"))
                return Family.Wide;
            return ship.Size == 1 ? Family.Dart : Family.Delta;
        }

        /// <summary>Nose-to-tail order of the core slots down the spine.</summary>
        private static int CoreOrder(SlotDef s)
        {
            var order = new[] { "s", "ls", "pd", "pp", "ft", "fsd", "t" };
            var i = Array.IndexOf(order, s.StandardGroup);
            return i < 0 ? order.Length : i;
        }

        public static ShipPlan For(ShipDef ship)
        {
            var p = new ShipPlan { Shape = FamilyOf(ship) };
            var core = ship.Slots.Where(s => s.Category == SlotCategory.Standard).OrderBy(CoreOrder).ToList();
            var armour = ship.Slots.FirstOrDefault(s => s.Category == SlotCategory.Armour);
            var internals = ship.Slots.Where(s => s.Category == SlotCategory.Internal).ToList();
            var hardpoints = ship.Slots.Where(s => s.Category == SlotCategory.Hardpoint).ToList();
            var utilities = ship.Slots.Where(s => s.Category == SlotCategory.Utility).ToList();

            // hardpoints: equal sizes pair up on the wings (biggest forward), the rest go on the nose
            var pairs = new List<(SlotDef l, SlotDef r)>();
            var singles = new List<SlotDef>();
            foreach (var g in hardpoints.GroupBy(h => (h.Size, h.Name, h.Mvr)).OrderByDescending(g => g.Key.Size))
            {
                var list = g.ToList();
                for (var i = 0; i + 1 < list.Count; i += 2) pairs.Add((list[i], list[i + 1]));
                if (list.Count % 2 == 1) singles.Add(list[list.Count - 1]);
            }

            pairs = pairs.OrderByDescending(x => x.l.Size).ToList();
            singles = singles.OrderByDescending(s => s.Size).ToList();

            // geometry, x measured from the centre line
            var optPerSide = (internals.Count + 1) / 2;
            var rows = Math.Max(Math.Max(core.Count, optPerSide), pairs.Count + 2);
            var bodyHalf = PadW / 2 + ColGap + PadW + 8;
            var wingCol = bodyHalf + WingGap + HpW / 2;
            var tipX = bodyHalf + WingGap + HpW + 12;
            var noseLen = singles.Count > 0 ? 120.0 : 84.0;
            if (p.Shape == Family.Dart) noseLen += 24;
            if (p.Shape == Family.Freighter) noseLen -= 20;
            var top = 16.0;                       // room above the nose tip
            var rowsTop = top + noseLen;
            var bodyBottom = rowsTop + rows * Step + 36;
            p.Width = 2 * (tipX + 8);
            p.Height = bodyBottom + 48;
            var cx = p.Width / 2;

            Rect At(double x, double y, double w, double h) => new Rect(cx + x - w / 2, y - h / 2, w, h);
            double RowY(double r) => rowsTop + Step / 2 + r * Step;

            // spine: core slots spread over the rows
            for (var i = 0; i < core.Count; i++)
            {
                var r = core.Count == 1 || rows <= core.Count ? i : Math.Round(i * (rows - 1.0) / (core.Count - 1));
                p.Pads[core[i].Id] = At(0, RowY(r), PadW, PadH);
            }

            if (armour != null) p.Armour = At(0, bodyBottom - 14, 96, 20);

            // side bays: alternate left / right in slot order (big bays forward)
            for (var i = 0; i < internals.Count; i++)
            {
                var side = i % 2 == 0 ? -1 : 1;
                var r = i / 2;
                p.Pads[internals[i].Id] = At(side * (PadW + ColGap), RowY(r + (rows - optPerSide) / 2.0), PadW, PadH);
            }

            // wing hardpoints, swept back a little per row
            var firstHpRow = 0.4;
            for (var i = 0; i < pairs.Count; i++)
            {
                var y = RowY(firstHpRow + i);
                p.Pads[pairs[i].l.Id] = At(-wingCol, y, HpW, PadH);
                p.Pads[pairs[i].r.Id] = At(wingCol, y, HpW, PadH);
            }

            // nose hardpoints side by side on the chin
            var noseW = singles.Count >= 3 ? 110 : HpW;
            for (var i = 0; i < singles.Count; i++)
            {
                var x = (i - (singles.Count - 1) / 2.0) * (noseW + 10);
                p.Pads[singles[i].Id] = At(x, top + noseLen - PadH / 2 - 14, noseW, PadH);
            }

            // utilities: a row on each wing behind the guns
            var utilY = RowY(firstHpRow + pairs.Count) + 4;
            for (var i = 0; i < utilities.Count; i++)
            {
                var side = i % 2 == 0 ? -1 : 1;
                var k = i / 2;
                p.Pads[utilities[i].Id] = At(side * (bodyHalf + WingGap + UtilD / 2 + 2 + k * (UtilD + 6)), utilY, UtilD, UtilD);
            }

            // ---- hull outline
            var sweep = p.Shape == Family.Dart ? 70 : p.Shape == Family.Delta ? 54 : p.Shape == Family.Wide ? 30 : p.Shape == Family.Heavy ? 40 : 8;
            var noseTipHalf = p.Shape == Family.Freighter ? bodyHalf * 0.42 : p.Shape == Family.Heavy ? bodyHalf * 0.12 : p.Shape == Family.Wide ? bodyHalf * 0.16 : 8;
            var shoulder = p.Shape == Family.Freighter ? 0.92 : p.Shape == Family.Wide ? 0.86 : 0.72;
            var chinHalf = singles.Count == 0 ? 0 : singles.Count * (noseW + 10) / 2 + 8;
            var shoulderHalf = Math.Max(bodyHalf * shoulder, chinHalf);
            var tailHalf = p.Shape == Family.Freighter ? bodyHalf : bodyHalf * 0.86;
            var right = new List<Point>
            {
                new Point(noseTipHalf, top),
                new Point(Math.Max(noseTipHalf, shoulderHalf * 0.55), top + noseLen * 0.38),
                new Point(shoulderHalf, top + noseLen * 0.86),
                new Point(bodyHalf, rowsTop + 26),
                new Point(bodyHalf, bodyBottom - 46),
                new Point(tailHalf, bodyBottom)
            };
            p.Body = Mirror(right, cx, true);

            var hpTop = pairs.Count > 0 ? RowY(firstHpRow) - PadH / 2 : utilY - UtilD / 2;
            var wingBack = utilities.Count > 0 ? utilY + UtilD / 2 + 14 : RowY(firstHpRow + Math.Max(0, pairs.Count - 1)) + PadH / 2 + 12;
            var wingTop = hpTop - 10 - sweep;
            var wing = new List<Point>
            {
                new Point(bodyHalf - 12, wingTop),
                new Point(tipX, wingTop + sweep),
                new Point(tipX, wingBack - (p.Shape == Family.Freighter ? 0 : 12)),
                new Point(bodyHalf - 12, wingBack + (p.Shape == Family.Freighter ? 0 : 30))
            };
            var wg = new StreamGeometry();
            using (var c = wg.Open())
            {
                foreach (var side in new[] { 1, -1 })
                {
                    c.BeginFigure(new Point(cx + side * wing[0].X, wing[0].Y), true);
                    foreach (var q in wing.Skip(1)) c.LineTo(new Point(cx + side * q.X, q.Y));
                    c.EndFigure(true);
                }
            }

            p.Wings = wg;

            // canopy over the life support end of the spine
            var canopy = new StreamGeometry();
            using (var c = canopy.Open())
            {
                var y0 = top + noseLen * 0.30;
                var y1 = rowsTop + 6;
                c.BeginFigure(new Point(cx - 14, y0), true);
                c.LineTo(new Point(cx + 14, y0));
                c.LineTo(new Point(cx + 30, y1));
                c.LineTo(new Point(cx - 30, y1));
                c.EndFigure(true);
            }

            p.Canopy = canopy;

            var engines = ship.Size >= 3 ? 3 : 2;
            var ew = Math.Min(90, tailHalf * 2 / engines - 16);
            for (var i = 0; i < engines; i++)
            {
                var x = (i - (engines - 1) / 2.0) * (tailHalf * 2 / engines);
                p.Engines.Add(new Rect(cx + x - ew / 2, bodyBottom, ew, 22));
            }

            for (var r = 2; r < rows; r += 2) p.PanelLines.Add((new Point(cx - bodyHalf, rowsTop + r * Step), new Point(cx + bodyHalf, rowsTop + r * Step)));
            p.SpineTop = new Point(cx, top + 6);
            p.SpineBottom = new Point(cx, bodyBottom);
            return p;
        }

        private static Geometry Mirror(List<Point> right, double cx, bool closed)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(cx + right[0].X, right[0].Y), closed);
                foreach (var q in right.Skip(1)) c.LineTo(new Point(cx + q.X, q.Y));
                for (var i = right.Count - 1; i >= 0; i--) c.LineTo(new Point(cx - right[i].X, right[i].Y));
                c.EndFigure(closed);
            }

            return g;
        }
    }

    /// <summary>Draws a <see cref="ShipPlan"/>'s hull and blueprint grid; the slot tiles sit on top of it.</summary>
    public sealed class ShipPlanHull : Control
    {
        private readonly ShipPlan plan;

        public ShipPlanHull(ShipPlan plan)
        {
            this.plan = plan;
            Width = plan.Width;
            Height = plan.Height;
            IsHitTestVisible = false;
        }

        private static IBrush Alpha(IBrush b, byte a)
        {
            var c = (b as ISolidColorBrush)?.Color ?? Colors.Gray;
            return new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        }

        public override void Render(DrawingContext ctx)
        {
            var line = Alpha(Look.Info, (byte)(Look.Dark ? 0x12 : 0x18));
            for (double x = plan.Width / 2 % 24; x < plan.Width; x += 24) ctx.DrawLine(new Pen(line, 1), new Point(x, 0), new Point(x, plan.Height));
            for (double y = 0; y < plan.Height; y += 24) ctx.DrawLine(new Pen(line, 1), new Point(0, y), new Point(plan.Width, y));

            var edge = new Pen(Alpha(Look.Info, 0xD0), 2);
            var soft = new Pen(Alpha(Look.Info, 0x80), 1.5);
            ctx.DrawGeometry(Alpha(Look.Info, (byte)(Look.Dark ? 0x12 : 0x10)), soft, plan.Wings);
            ctx.DrawGeometry(Alpha(Look.Info, (byte)(Look.Dark ? 0x1C : 0x16)), edge, plan.Body);
            ctx.DrawGeometry(null, new Pen(Alpha(Look.Info, 0x60), 1), plan.Canopy);
            var panel = new Pen(Alpha(Look.Info, 0x30), 1);
            foreach (var (a, b) in plan.PanelLines) ctx.DrawLine(panel, a, b);
            ctx.DrawLine(new Pen(Alpha(Look.Info, 0x40), 1, new DashStyle(new double[] { 4, 4 }, 0)), plan.SpineTop, plan.SpineBottom);
            foreach (var e in plan.Engines) ctx.DrawRectangle(Alpha(Look.Info, 0x50), new Pen(Alpha(Look.Info, 0x90), 1), e, 4, 4);

            // armour chip at the tail
            if (plan.Armour.Width > 0)
            {
                ctx.DrawRectangle(Alpha(Look.Purple, 0x30), null, plan.Armour, 10, 10);
                var t = new FormattedText("ARMOUR", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 10, Look.Purple);
                ctx.DrawText(t, new Point(plan.Armour.Center.X - t.Width / 2, plan.Armour.Center.Y - t.Height / 2));
            }

        }
    }
}
