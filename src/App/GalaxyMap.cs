using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace EDToolbox
{
    public class GalaxyMarker
    {
        public string Name;
        public double X, Y, Z;
        public string Kind;      // Visited, Route, Place, Guardian, Landmark, You, Found, Pin, Bookmark, Colony, InRange
        public string Detail;
        public long Address;
        public IBrush Brush;
        public int Order;        // route index
        public object Tag;       // e.g. a friend's ShipPosition
    }

    /// <summary>
    /// Top-down galaxy map (X right, Z up towards Sagittarius A*). A stylised Milky Way in the background (not to
    /// scale in detail), your markers on top. Wheel = zoom at the cursor, drag = pan, click = select.
    /// </summary>
    public class GalaxyMap : Control
    {
        public static readonly SolidColorBrush ColonyBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xD3, 0xEE));
        public static readonly double[] SagA = { 25.21875, -20.90625, 25899.96875 };
        private const double GalaxyRadius = 46000;
        private static WriteableBitmap galaxy;

        public List<GalaxyMarker> Markers = new List<GalaxyMarker>();
        public HashSet<string> Hidden = new HashSet<string>();
        public double[] Me;
        public double JumpRange;
        public GalaxyMarker Selected;
        /// <summary>Colonisation range circle (centre x, y, z and radius in ly), drawn dashed; null = none.</summary>
        public double[] RangeCentre;
        public double RangeRadius = 15;
        /// <summary>The human bubble: populated space is roughly a sphere of this radius (ly) around Sol.</summary>
        public const double BubbleRadius = 200;
        public static readonly SolidColorBrush BubbleBrush = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));

        /// <summary>Distance from you to the bubble edge in ly: negative = inside (that far to go), positive = outside. Null if unknown.</summary>
        public static double? BubbleEdgeDistance(double[] me) => me == null ? (double?)null : Math.Sqrt(me[0] * me[0] + me[1] * me[1] + me[2] * me[2]) - BubbleRadius;
        public (double x, double z)? Clicked;
        public event Action<GalaxyMarker> MarkerClicked;
        public event Action<double, double> EmptyClicked;
        /// <summary>The marker under the mouse changed (null = none), with its screen position.</summary>
        public event Action<GalaxyMarker, Point> HoverChanged;

        /// <summary>The ruler: when on, clicks set its start and end instead of selecting.</summary>
        public readonly MeasureTool Measure = new MeasureTool();
        public event Action MeasureChanged;
        private bool measureDrag;

        private double cx = SagA[0], cz = SagA[2] - 8000, scale = 0.008;
        private Point? dragFrom;
        private Point last;
        private bool dragged;
        private GalaxyMarker hover;
        private Point mouse = new Point(-1, -1);
        private readonly List<Rect> labelRects = new List<Rect>();
        private bool fitted;

        public GalaxyMap()
        {
            ClipToBounds = true;
            Focusable = true;
            Cursor = new Cursor(StandardCursorType.Cross);
            Look.Changed += InvalidateVisual;
        }

        // ------------------------------------------------------------------ view

        public void FitGalaxy()
        {
            var size = Math.Min(Bounds.Width, Bounds.Height);
            if (size <= 0) return;
            scale = size / (GalaxyRadius * 1.75);
            cx = SagA[0];
            cz = SagA[2];
            InvalidateVisual();
        }

        public void CenterOn(double x, double z, double? pixelsPerLy = null)
        {
            cx = x;
            cz = z;
            if (pixelsPerLy.HasValue) scale = pixelsPerLy.Value;
            InvalidateVisual();
        }

        /// <summary>Centre of the view and the distance (ly) from the centre to the nearest edge.</summary>
        public (double x, double z, double radius) View => (cx, cz, Math.Max(10, Math.Min(Bounds.Width, Bounds.Height) / 2 / Math.Max(scale, 1e-6)));

        private Point ToScreen(double x, double z) => new Point(Bounds.Width / 2 + (x - cx) * scale, Bounds.Height / 2 - (z - cz) * scale);
        private (double x, double z) ToWorld(Point p) => (cx + (p.X - Bounds.Width / 2) / scale, cz - (p.Y - Bounds.Height / 2) / scale);

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            if (!fitted && e.NewSize.Width > 0)
            {
                fitted = true;
                FitGalaxy();
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            var p = e.GetPosition(this);
            var (wx, wz) = ToWorld(p);
            var factor = Math.Pow(1.25, e.Delta.Y);
            scale = Math.Max(0.002, Math.Min(60, scale * factor));
            cx = wx - (p.X - Bounds.Width / 2) / scale;
            cz = wz + (p.Y - Bounds.Height / 2) / scale;
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var props = e.GetCurrentPoint(this).Properties;
            if (Measure.On && props.IsRightButtonPressed)
            {
                Measure.Clear();
                MeasureChanged?.Invoke();
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            if (!props.IsLeftButtonPressed) return;
            dragFrom = last = e.GetPosition(this);
            dragged = false;
            measureDrag = false;
            e.Pointer.Capture(this);
            Focus();
            if (Measure.On && !Measure.Live)
            {
                // pressing on a system starts the ruler there; dragging to another system and letting go measures it
                var hit = MeasureHit(dragFrom.Value);
                if (hit != null)
                {
                    Measure.A = hit;
                    Measure.B = null;
                    measureDrag = true;
                    MeasureChanged?.Invoke();
                    InvalidateVisual();
                }
            }
        }

        /// <summary>The system (or you) under a screen point, for the ruler to snap to.</summary>
        private GalaxyMarker MeasureHit(Point p)
        {
            var hit = HitTest(p);
            if (Me != null)
            {
                var s = ToScreen(Me[0], Me[2]);
                var d = (s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y);
                if (d < 10 * 10 && (hit == null || d < Dist2(ToScreen(hit.X, hit.Z), p))) return MeasureTool.You(Me);
            }

            return hit;
        }

        private static double Dist2(Point a, Point b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

        /// <summary>Where the ruler's loose end is: the system under the pointer, or a free point at the start's height.</summary>
        private GalaxyMarker MeasureEndAt(Point p)
        {
            var hit = MeasureHit(p);
            if (hit != null) return hit;
            var (x, z) = ToWorld(p);
            return MeasureTool.Point(x, Measure.A?.Y ?? Me?[1] ?? 0, z);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            mouse = e.GetPosition(this);
            if (dragFrom.HasValue)
            {
                var d = mouse - last;
                if (Math.Abs(mouse.X - dragFrom.Value.X) + Math.Abs(mouse.Y - dragFrom.Value.Y) > 4) dragged = true;
                if (dragged && !measureDrag)
                {
                    cx -= d.X / scale;
                    cz += d.Y / scale;
                }

                last = mouse;
            }

            var h = dragFrom.HasValue && dragged && !measureDrag ? null : HitTest(mouse);
            if (h != hover)
            {
                hover = h;
                HoverChanged?.Invoke(h, h == null ? mouse : ToScreen(h.X, h.Z));
            }
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            var wasDrag = dragged;
            var wasMeasureDrag = measureDrag;
            var released = dragFrom.HasValue;
            dragFrom = null;
            measureDrag = false;
            e.Pointer.Capture(null);
            var p = e.GetPosition(this);
            if (Measure.On)
            {
                if (wasMeasureDrag)
                {
                    // a drag from a system: lock in where it was let go; a plain click leaves the line following the pointer
                    if (wasDrag) Measure.Click(MeasureEndAt(p));
                }
                else if (released && !wasDrag) Measure.Click(MeasureEndAt(p));

                MeasureChanged?.Invoke();
                InvalidateVisual();
                return;
            }

            if (wasDrag) return;
            var hit = HitTest(p);
            if (hit != null)
            {
                Selected = hit;
                Clicked = null;
                MarkerClicked?.Invoke(hit);
            }
            else
            {
                var (x, z) = ToWorld(p);
                Selected = null;
                Clicked = (x, z);
                EmptyClicked?.Invoke(x, z);
            }

            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            if (hover != null) HoverChanged?.Invoke(null, mouse);
            hover = null;
            mouse = new Point(-1, -1);
            InvalidateVisual();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            const double step = 80;
            switch (e.Key)
            {
                case Key.Escape when Measure.On:
                    Measure.Clear();
                    MeasureChanged?.Invoke();
                    break;
                case Key.Left: cx -= step / scale; break;
                case Key.Right: cx += step / scale; break;
                case Key.Up: cz += step / scale; break;
                case Key.Down: cz -= step / scale; break;
                case Key.OemPlus:
                case Key.Add: scale = Math.Min(60, scale * 1.25); break;
                case Key.OemMinus:
                case Key.Subtract: scale = Math.Max(0.002, scale / 1.25); break;
                default: return;
            }

            InvalidateVisual();
            e.Handled = true;
        }

        /// <summary>When above 0, only markers within this many ly of you (in 3D) are shown.</summary>
        public double NearOnly;

        private IEnumerable<GalaxyMarker> Visible()
        {
            var me = Me;
            var r2 = NearOnly * NearOnly;
            if (NearOnly <= 0 || me == null) return Markers.Where(m => !Hidden.Contains(m.Kind));
            return Markers.Where(m => !Hidden.Contains(m.Kind) && (m.X - me[0]) * (m.X - me[0]) + (m.Y - me[1]) * (m.Y - me[1]) + (m.Z - me[2]) * (m.Z - me[2]) <= r2 + 0.001);
        }

        private GalaxyMarker HitTest(Point p)
        {
            GalaxyMarker best = null;
            var bestD = 9.0 * 9.0;
            foreach (var m in Visible())
            {
                var s = ToScreen(m.X, m.Z);
                var d = (s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y);
                var bias = m.Kind == "Visited" ? 4 : 0; // prefer named things over the crowd of visited systems
                if (d + bias < bestD)
                {
                    bestD = d + bias;
                    best = m;
                }
            }

            return best;
        }

        // ------------------------------------------------------------------ the stylised galaxy

        private static WriteableBitmap Galaxy()
        {
            if (galaxy != null) return galaxy;
            const int n = 900;
            var px = new int[n * n];
            var rnd = new Random(42);
            var noise = new double[64 * 64];
            for (var i = 0; i < noise.Length; i++) noise[i] = rnd.NextDouble();
            double Noise(double u, double v)
            {
                u = (u % 64 + 64) % 64;
                v = (v % 64 + 64) % 64;
                int x0 = (int)u, y0 = (int)v, x1 = (x0 + 1) % 64, y1 = (y0 + 1) % 64;
                double fx = u - x0, fy = v - y0;
                double a = noise[y0 * 64 + x0], b = noise[y0 * 64 + x1], c = noise[y1 * 64 + x0], d = noise[y1 * 64 + x1];
                return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy;
            }

            var pitch = Math.Tan(12.5 * Math.PI / 180);
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var gx = (x / (double)n - 0.5) * 2 * GalaxyRadius;
                var gz = (0.5 - y / (double)n) * 2 * GalaxyRadius;
                var r = Math.Sqrt(gx * gx + gz * gz);
                var theta = Math.Atan2(gz, gx);
                var arms = 0.0;
                if (r > 2500)
                {
                    var phase = Math.Log(r / 2500) / pitch;
                    for (var k = 0; k < 4; k++)
                    {
                        var d = theta - (phase + k * Math.PI / 2 + 0.6);
                        d = Math.Atan2(Math.Sin(d), Math.Cos(d));
                        var w = k % 2 == 0 ? 0.30 : 0.22;
                        arms = Math.Max(arms, Math.Exp(-d * d / (2 * w * w)) * (k % 2 == 0 ? 1 : 0.7));
                    }
                }

                var grain = 0.55 * Noise(gx / 1400, gz / 1400) + 0.3 * Noise(gx / 520 + 13, gz / 520 + 7) + 0.15 * Noise(gx / 190 + 3, gz / 190 + 11);
                var bulge = Math.Exp(-r / 2400) * 1.2 + Math.Exp(-(r * r) / (2 * 5200 * 5200)) * 0.5;
                var disk = Math.Exp(-r / 21000) * (0.22 + 0.95 * arms) * (0.5 + 0.7 * grain) * 0.95;
                var edge = r > GalaxyRadius ? Math.Max(0, 1 - (r - GalaxyRadius) / 3000) : 1;
                var dust = arms > 0.25 && r > 4000 ? (1 - 0.45 * Math.Max(0, Noise(gx / 300 + 40, gz / 300) - 0.45) * 2) : 1;
                var v = Math.Min(1.4, Math.Pow((bulge + disk) * edge * dust, 0.8));
                var warm = Math.Min(1, Math.Exp(-r / 7000) * 1.3);
                var red = Math.Min(255, 255 * v * (0.62 + 0.38 * warm));
                var green = Math.Min(255, 255 * v * (0.66 + 0.22 * warm));
                var blue = Math.Min(255, 255 * v * (0.82 - 0.25 * warm));
                var alpha = Math.Min(255, 255 * Math.Min(1, v * 1.15));
                // premultiplied BGRA
                px[y * n + x] = ((int)alpha << 24) | ((int)(red * alpha / 255) << 16) | ((int)(green * alpha / 255) << 8) | (int)(blue * alpha / 255);
            }

            var bmp = new WriteableBitmap(new PixelSize(n, n), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var fb = bmp.Lock())
            {
                for (var row = 0; row < n; row++) Marshal.Copy(px, row * n, fb.Address + row * fb.RowBytes, n);
            }

            return galaxy = bmp;
        }

        // ------------------------------------------------------------------ drawing

        private static double GridStep(double scale)
        {
            var target = 90 / scale; // ~90 px between lines
            foreach (var s in new[] { 10.0, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000 }) if (s >= target) return s;
            return 20000;
        }

        public override void Render(DrawingContext ctx)
        {
            var w = Bounds.Width;
            var h = Bounds.Height;
            ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(0x05, 0x06, 0x0B)), new Rect(Bounds.Size));
            var tl = ToScreen(SagA[0] - GalaxyRadius, SagA[2] + GalaxyRadius);
            var br = ToScreen(SagA[0] + GalaxyRadius, SagA[2] - GalaxyRadius);
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
                ctx.DrawImage(Galaxy(), new Rect(0, 0, 900, 900), new Rect(tl, br));

            // grid
            var step = GridStep(scale);
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)), 1);
            var (x0, z1) = ToWorld(new Point(0, 0));
            var (x1, z0) = ToWorld(new Point(w, h));
            for (var gx = Math.Floor(x0 / step) * step; gx <= x1; gx += step)
            {
                var sx = ToScreen(gx, 0).X;
                ctx.DrawLine(gridPen, new Point(sx, 0), new Point(sx, h));
            }

            for (var gz = Math.Floor(z0 / step) * step; gz <= z1; gz += step)
            {
                var sy = ToScreen(0, gz).Y;
                ctx.DrawLine(gridPen, new Point(0, sy), new Point(w, sy));
            }

            var visible = Visible().ToList();
            labelRects.Clear();
            var showBubble = !Hidden.Contains("Bubble");
            if (showBubble) DrawBubble(ctx);
            if (Me != null)
            {
                var mp = ToScreen(Me[0], Me[2]);
                labelRects.Add(new Rect(mp.X - 12, mp.Y - 12, 70, 26)); // keep room for "You"
            }
            bool OnScreen(Point p) => p.X > -40 && p.Y > -40 && p.X < w + 40 && p.Y < h + 40;

            // visited systems: a soft crowd
            var visitedBrush = new SolidColorBrush(Color.FromArgb(0xB0, Look.Second.Color.R, Look.Second.Color.G, Look.Second.Color.B));
            var dot = scale > 0.5 ? 2.6 : 1.6;
            foreach (var m in visited(visible))
            {
                var p = ToScreen(m.X, m.Z);
                if (OnScreen(p)) ctx.FillRectangle(visitedBrush, new Rect(p.X - dot / 2, p.Y - dot / 2, dot, dot));
            }

            // route
            var route = visible.Where(m => m.Kind == "Route").OrderBy(m => m.Order).ToList();
            if (route.Count > 1)
            {
                var pen = new Pen(Look.Accent, 2) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
                for (var i = 1; i < route.Count; i++) ctx.DrawLine(pen, ToScreen(route[i - 1].X, route[i - 1].Z), ToScreen(route[i].X, route[i].Z));
            }

            // jump range around you
            if (Me != null && JumpRange > 0 && JumpRange * scale > 6)
            {
                var c = ToScreen(Me[0], Me[2]);
                ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x14, Look.Accent.Color.R, Look.Accent.Color.G, Look.Accent.Color.B)), new Pen(Look.Accent, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, c, JumpRange * scale, JumpRange * scale);
            }

            // powerplay territory: soft squares under everything else
            var square = Math.Max(3, Math.Min(9, scale * 6));
            foreach (var m in visible.Where(m => m.Kind == "Power"))
            {
                var p = ToScreen(m.X, m.Z);
                if (!OnScreen(p)) continue;
                var b = m.Brush as ISolidColorBrush;
                var fill = b != null ? new SolidColorBrush(Color.FromArgb(0xC0, b.Color.R, b.Color.G, b.Color.B)) : (IBrush)Look.Purple;
                ctx.FillRectangle(fill, new Rect(p.X - square / 2, p.Y - square / 2, square, square), 1.5f);
                if (scale > 2.2) TryLabel(ctx, m.Name, new Point(p.X + square / 2 + 3, p.Y - 7), 10.5, m.Brush ?? Look.Purple);
            }

            // colonisation range around the selected system
            if (RangeCentre != null && RangeRadius * scale > 3)
            {
                var c = ToScreen(RangeCentre[0], RangeCentre[2]);
                var col = ColonyBrush.Color;
                ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x12, col.R, col.G, col.B)), new Pen(ColonyBrush, 1.4) { DashStyle = new DashStyle(new double[] { 5, 4 }, 0) }, c, RangeRadius * scale, RangeRadius * scale);
                if (RangeRadius * scale > 40) TryLabel(ctx, $"{RangeRadius:0} ly", new Point(c.X + RangeRadius * scale * 0.71 + 4, c.Y - RangeRadius * scale * 0.71 - 8), 10.5, ColonyBrush);
            }

            // player colonies (and the systems in a colonisation range list): rings, filled when populated
            var ring = Math.Max(2.6, Math.Min(6, scale * 3.5));
            var far = scale < 0.6; // zoomed out over thousands of colonies: plain dots, drawn fast
            var colonyDot = scale < 0.05 ? 1.6 : 2.4;
            foreach (var m in visible.Where(m => m.Kind == "Colony" || m.Kind == "InRange"))
            {
                var p = ToScreen(m.X, m.Z);
                if (!OnScreen(p)) continue;
                if (far && m.Kind == "Colony")
                {
                    ctx.FillRectangle(m.Brush ?? ColonyBrush, new Rect(p.X - colonyDot / 2, p.Y - colonyDot / 2, colonyDot, colonyDot));
                    continue;
                }

                var b = m.Brush ?? ColonyBrush;
                var filled = m.Order == 1;
                var r = m.Kind == "InRange" ? Math.Max(ring, 4.5) : ring;
                ctx.DrawEllipse(filled ? b : Look.Bg, new Pen(b, filled ? 1 : 1.6), p, r, r);
                if (m.Kind == "InRange" ? scale > 3 : scale > 2.2) TryLabel(ctx, m.Name, new Point(p.X + r + 3, p.Y - 7), 10.5, b);
            }

            // Thargoid war states: hexagons under the named markers
            var hex = Math.Max(3.5, Math.Min(9, scale * 6));
            foreach (var m in visible.Where(m => m.Kind == "Thargoid"))
            {
                var p = ToScreen(m.X, m.Z);
                if (!OnScreen(p)) continue;
                var b = m.Brush as ISolidColorBrush;
                var fill = b != null ? new SolidColorBrush(Color.FromArgb(0xD0, b.Color.R, b.Color.G, b.Color.B)) : (IBrush)Look.Good;
                ctx.DrawGeometry(fill, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 0.8), Polygon(p, hex * 0.62, 6, Math.PI / 6));
                if (scale > 2.2) TryLabel(ctx, m.Name, new Point(p.X + hex / 2 + 3, p.Y - 7), 10.5, m.Brush ?? Look.Good);
            }

            // Titans: an eight-finned mark, labelled
            foreach (var m in visible.Where(m => m.Kind == "Titan"))
            {
                var p = ToScreen(m.X, m.Z);
                if (!OnScreen(p)) continue;
                DrawTitan(ctx, p, m.Brush ?? TitanBrush, 7.5);
                TryLabel(ctx, m.Detail?.Split('·')[0].Trim() ?? m.Name, new Point(p.X + 11, p.Y - 7), 11.5, m.Brush ?? TitanBrush);
            }

            // named markers
            foreach (var m in visible.Where(m => m.Kind != "Visited" && m.Kind != "Power" && m.Kind != "Thargoid" && m.Kind != "Titan" && m.Kind != "Friend" && m.Kind != "Colony" && m.Kind != "InRange"))
            {
                var p = ToScreen(m.X, m.Z);
                if (!OnScreen(p)) continue;
                var brush = m.Brush ?? Look.Accent;
                switch (m.Kind)
                {
                    case "Guardian":
                        var g = new StreamGeometry();
                        using (var gc = g.Open())
                        {
                            gc.BeginFigure(new Point(p.X, p.Y - 5), true);
                            gc.LineTo(new Point(p.X + 5, p.Y));
                            gc.LineTo(new Point(p.X, p.Y + 5));
                            gc.LineTo(new Point(p.X - 5, p.Y));
                            gc.EndFigure(true);
                        }

                        ctx.DrawGeometry(brush, null, g);
                        break;
                    case "Place":
                        ctx.FillRectangle(brush, new Rect(p.X - 3.5, p.Y - 3.5, 7, 7), 2);
                        break;
                    case "Landmark":
                        ctx.DrawEllipse(null, new Pen(brush, 1.6), p, 6, 6);
                        ctx.DrawEllipse(brush, null, p, 2.2, 2.2);
                        break;
                    case "Route":
                        ctx.DrawEllipse(Look.Bg, new Pen(brush, 2), p, 4, 4);
                        break;
                    case "Bookmark":
                        // a small flag on a pole
                        var f = new StreamGeometry();
                        using (var fc = f.Open())
                        {
                            fc.BeginFigure(new Point(p.X - 1, p.Y - 13), true);
                            fc.LineTo(new Point(p.X + 8, p.Y - 10));
                            fc.LineTo(new Point(p.X - 1, p.Y - 6));
                            fc.EndFigure(true);
                        }

                        ctx.DrawLine(new Pen(brush, 1.6), new Point(p.X - 1, p.Y), new Point(p.X - 1, p.Y - 13));
                        ctx.DrawGeometry(brush, null, f);
                        ctx.DrawEllipse(brush, null, p, 2.6, 2.6);
                        break;
                    default:
                        ctx.DrawEllipse(brush, null, p, 4, 4);
                        break;
                }

                var showLabel = m.Kind == "Landmark" || (m.Kind == "Bookmark" && scale > 0.04) || (m.Kind == "Place" && scale > 0.25) || (m.Kind == "Found" && scale > 0.4) || (m.Kind == "Route" && scale > 0.6 && (m.Order == 0 || m.Order == route.Count - 1)) || (m.Kind == "Guardian" && scale > 0.6) || m.Kind == "Pin";
                if (showLabel) TryLabel(ctx, m.Name, new Point(p.X + (m.Kind == "Bookmark" ? 10 : 8), p.Y - (m.Kind == "Bookmark" ? 14 : 7)), m.Kind == "Landmark" ? 12 : 11, brush);
            }

            // friends' ships: an arrowhead with their name, above everything but you
            foreach (var m in visible.Where(m => m.Kind == "Friend"))
            {
                var p = ToScreen(m.X, m.Z);
                if (!OnScreen(p)) continue;
                var brush = m.Brush ?? Look.Good;
                var g = new StreamGeometry();
                using (var gc = g.Open())
                {
                    gc.BeginFigure(new Point(p.X, p.Y - 8), true);
                    gc.LineTo(new Point(p.X + 6, p.Y + 6));
                    gc.LineTo(new Point(p.X, p.Y + 3));
                    gc.LineTo(new Point(p.X - 6, p.Y + 6));
                    gc.EndFigure(true);
                }

                ctx.DrawEllipse(null, new Pen(brush, 1.4), p, 11, 11);
                ctx.DrawGeometry(brush, new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), 1), g);
                Label(ctx, m.Name, new Point(p.X + 14, p.Y - 8), 12, brush, true);
            }

            // you
            if (Me != null)
            {
                var p = ToScreen(Me[0], Me[2]);
                ctx.DrawEllipse(null, new Pen(Brushes.White, 2), p, 9, 9);
                ctx.DrawEllipse(Look.Accent, new Pen(Brushes.White, 1.5), p, 5, 5);
                Label(ctx, "You", new Point(p.X + 12, p.Y - 8), 12, Brushes.White, true);
            }

            // selection
            if (Selected != null)
            {
                var p = ToScreen(Selected.X, Selected.Z);
                ctx.DrawEllipse(null, new Pen(Brushes.White, 2), p, 11, 11);
                Label(ctx, Selected.Name, new Point(p.X + 14, p.Y - 8), 12.5, Brushes.White, true);
            }
            else if (Clicked.HasValue)
            {
                var p = ToScreen(Clicked.Value.x, Clicked.Value.z);
                var pen = new Pen(Brushes.White, 1.5);
                ctx.DrawLine(pen, new Point(p.X - 8, p.Y), new Point(p.X + 8, p.Y));
                ctx.DrawLine(pen, new Point(p.X, p.Y - 8), new Point(p.X, p.Y + 8));
            }

            // hover
            if (hover != null && hover != Selected)
            {
                var p = ToScreen(hover.X, hover.Z);
                ctx.DrawEllipse(null, new Pen(Brushes.White, 1.5), p, 9, 9);
            }

            if (showBubble) DrawBubbleStatus(ctx);
            DrawMeasure(ctx);

            // scale bar + cursor readout
            var bar = step;
            var barPx = bar * scale;
            var b0 = new Point(16, h - 20);
            var light = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF));
            ctx.DrawLine(new Pen(light, 2), b0, new Point(b0.X + barPx, b0.Y));
            ctx.DrawText(Charts.Text(bar >= 1000 ? $"{bar / 1000:0.#}k ly" : $"{bar:0} ly", 11, light), new Point(b0.X, b0.Y - 18));
            if (mouse.X >= 0 && mouse.Y >= 0)
            {
                var (mx, mz) = ToWorld(mouse);
                var text = $"X {mx:N0}   Z {mz:N0}" + (Me != null ? $"   ·   {Math.Sqrt((mx - Me[0]) * (mx - Me[0]) + (mz - Me[2]) * (mz - Me[2])):N0} ly from you" : "");
                var t = Charts.Text(text, 11, light);
                ctx.DrawText(t, new Point(w - t.Width - 16, h - 28));
            }
        }

        /// <summary>The ruler: start, end (or the pointer while it is live), the distance on the line and a result card.</summary>
        private void DrawMeasure(DrawingContext ctx)
        {
            if (!Measure.On) return;
            GalaxyMarker live = null;
            if (Measure.A != null)
            {
                var end = Measure.B ?? (mouse.X >= 0 && mouse.Y >= 0 ? live = MeasureEndAt(mouse) : null);
                var a = ToScreen(Measure.A.X, Measure.A.Z);
                if (end != null)
                {
                    var b = ToScreen(end.X, end.Z);
                    MeasureTool.DrawLine(ctx, a, b, MeasureTool.Distance(Measure.A, end), Measure.B != null, !MeasureTool.IsPoint(end));
                    if (MeasureTool.NeedsLabel(end)) Label(ctx, end.Name, new Point(b.X + 12, b.Y + 8), 12, MeasureTool.Brush, true);
                }
                else MeasureTool.End(ctx, a);

                if (MeasureTool.NeedsLabel(Measure.A)) Label(ctx, Measure.A.Name, new Point(a.X + 12, a.Y + 8), 12, MeasureTool.Brush, true);
            }

            Measure.DrawCard(ctx, Bounds.Size, JumpRange, live);
        }

        /// <summary>
        /// The bubble edge: a sphere around Sol. Seen from above, its outline is a circle of <see cref="BubbleRadius"/>.
        /// When you are well above or below the galactic plane, the edge at your height is smaller, so that slice gets a
        /// thinner ring of its own.
        /// </summary>
        private void DrawBubble(DrawingContext ctx)
        {
            var r = BubbleRadius * scale;
            if (r < 2) return;
            var c = ToScreen(0, 0);
            var col = BubbleBrush.Color;
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x10, col.R, col.G, col.B)), new Pen(BubbleBrush, 1.6) { DashStyle = new DashStyle(new double[] { 6, 4 }, 0) }, c, r, r);
            if (r > 30) Label(ctx, $"Bubble edge · {BubbleRadius:0} ly from Sol", new Point(c.X - 70, c.Y - r - 20), 11, BubbleBrush, true);
            if (Me != null && Math.Abs(Me[1]) > 15 && Math.Abs(Me[1]) < BubbleRadius)
            {
                var slice = Math.Sqrt(BubbleRadius * BubbleRadius - Me[1] * Me[1]) * scale;
                if (slice > 6)
                {
                    ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, col.R, col.G, col.B)), 1) { DashStyle = new DashStyle(new double[] { 2, 3 }, 0) }, c, slice, slice);
                    if (slice > 40) TryLabel(ctx, $"edge at your height ({Me[1]:+0;-0} ly)", new Point(c.X - 60, c.Y + slice + 4), 10.5, BubbleBrush);
                }
            }
        }

        /// <summary>A small badge at the top left: inside or outside the bubble, and how far from its edge.</summary>
        private void DrawBubbleStatus(DrawingContext ctx)
        {
            var d = BubbleEdgeDistance(Me);
            if (d == null) return;
            var inside = d.Value <= 0;
            var text = inside ? $"◉ Inside the bubble · {-d.Value:N0} ly to the edge" : $"◌ Outside the bubble · {d.Value:N0} ly past the edge";
            Label(ctx, text, new Point(16, 14), 12, inside ? BubbleBrush : (IBrush)Brushes.White, true);
        }

        public static readonly SolidColorBrush TitanBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xE0, 0x8A));

        private static StreamGeometry Polygon(Point c, double r, int n, double phase)
        {
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                for (var i = 0; i < n; i++)
                {
                    var a = phase + i * 2 * Math.PI / n;
                    var pt = new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
                    if (i == 0) gc.BeginFigure(pt, true);
                    else gc.LineTo(pt);
                }

                gc.EndFigure(true);
            }

            return g;
        }

        /// <summary>Small Titan glyph for lists.</summary>
        public class TitanIconControl : Control
        {
            public override void Render(DrawingContext ctx) => DrawTitan(ctx, new Point(Bounds.Width / 2, Bounds.Height / 2), TitanBrush, Math.Min(Bounds.Width, Bounds.Height) / 2);
        }

        /// <summary>A Titan: a dark core with eight fins (they had eight heat vents), in Thargoid green.</summary>
        public static void DrawTitan(DrawingContext ctx, Point p, IBrush brush, double r)
        {
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                for (var i = 0; i < 16; i++)
                {
                    var a = -Math.PI / 2 + i * Math.PI / 8;
                    var rr = i % 2 == 0 ? r : r * 0.48;
                    var pt = new Point(p.X + rr * Math.Cos(a), p.Y + rr * Math.Sin(a));
                    if (i == 0) gc.BeginFigure(pt, true);
                    else gc.LineTo(pt);
                }

                gc.EndFigure(true);
            }

            ctx.DrawGeometry(brush, new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), 1), g);
            ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x0B, 0x14, 0x10)), null, p, r * 0.3, r * 0.3);
        }

        private static IEnumerable<GalaxyMarker> visited(List<GalaxyMarker> all) => all.Where(m => m.Kind == "Visited");

        /// <summary>Draws a marker label only where it doesn't overlap another one.</summary>
        private void TryLabel(DrawingContext ctx, string text, Point at, double size, IBrush brush)
        {
            var t = Charts.Text(text, size, brush, FontWeight.SemiBold);
            var rect = new Rect(at.X - 2, at.Y - 1, t.Width + 4, t.Height + 2);
            if (labelRects.Any(r => r.Intersects(rect))) return;
            labelRects.Add(rect);
            Label(ctx, text, at, size, brush);
        }

        private static void Label(DrawingContext ctx, string text, Point at, double size, IBrush brush, bool backed = false)
        {
            var t = Charts.Text(text, size, brush, FontWeight.SemiBold);
            if (backed) ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xA8, 0x05, 0x06, 0x0B)), null, new RoundedRect(new Rect(at.X - 5, at.Y - 2, t.Width + 10, t.Height + 4), 6));
            else
            {
                var shadow = Charts.Text(text, size, new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), FontWeight.SemiBold);
                ctx.DrawText(shadow, new Point(at.X + 1, at.Y + 1));
            }

            ctx.DrawText(t, at);
        }
    }
}
