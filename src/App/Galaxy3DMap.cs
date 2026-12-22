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
    /// <summary>
    /// The galaxy in 3D: a point cloud of the Milky Way (stylised, not real star data) with the same markers as the
    /// 2D galaxy map placed at their real X / Y / Z. Left drag = move, right drag (or Shift + left) = rotate,
    /// wheel = zoom towards the pointer, click = select, double-click = fly to a marker.
    /// </summary>
    public class Galaxy3DMap : Control
    {
        private const double GalaxyRadius = 46000;
        private static readonly double[] SagA = GalaxyMap.SagA;

        public List<GalaxyMarker> Markers = new List<GalaxyMarker>();
        public HashSet<string> Hidden = new HashSet<string>();
        public double[] Me;
        public double JumpRange;
        public double[] RangeCentre;
        public double RangeRadius = 15;
        public GalaxyMarker Selected;
        public event Action<GalaxyMarker> MarkerClicked;
        public event Action ViewChanged;

        /// <summary>The ruler: when on, left clicks set its start and end instead of selecting.</summary>
        public readonly MeasureTool Measure = new MeasureTool();
        private bool measureDrag;
        /// <summary>Vertical lines from markers down (or up) to the galactic plane, ED-style.</summary>
        public bool Stalks = true;
        public bool ShowGalaxy = true;
        public bool ShowGrid = true;

        // camera: negative pitch = looking down from above the galactic plane
        private double yaw = 0, pitch = -0.62, dist = 95000;
        private Vec3 target = new Vec3(SagA[0], 0, SagA[2] - 4000);
        private Mat3 camRot;
        private double focal, cx0, cy0;
        private const double Fov = 50 * Math.PI / 180;

        // fly-to animation
        private readonly Avalonia.Threading.DispatcherTimer timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        private Vec3 flyFrom, flyTo;
        private double distFrom, distTo, pitchFrom, pitchTo, flyT = 1;

        // pixel buffer for the star cloud and the crowds of small dots
        private WriteableBitmap bmp;
        private float[] acc, haze, haze2;
        private int hw, hh;
        private uint[] px;
        private int bw, bh;

        private Point? dragFrom;
        private Point last;
        private bool dragged, rotating;
        private GalaxyMarker hover;
        private Point mouse = new Point(-1, -1);
        private readonly List<(GalaxyMarker m, Point p)> hits = new List<(GalaxyMarker, Point)>();
        private readonly List<Rect> labelRects = new List<Rect>();

        private struct Star
        {
            public float X, Y, Z, R, G, B;
        }

        private static Star[] stars;

        public Galaxy3DMap()
        {
            ClipToBounds = true;
            Focusable = true;
            timer.Tick += (s, e) => Step();
            Look.Changed += InvalidateVisual;
        }

        // ------------------------------------------------------------------ view

        public (double x, double y, double z) Target => (target.X, target.Y, target.Z);
        /// <summary>Roughly how many ly the view spans around the target.</summary>
        public double ViewRadius => dist * Math.Tan(Fov / 2);

        public void FitGalaxy() => FlyTo(new Vec3(SagA[0], 0, SagA[2] - 4000), 95000, -0.62);

        public void FlyTo(double x, double y, double z, double? distance = null) => FlyTo(new Vec3(x, y, z), distance ?? Math.Min(dist, 600), null);

        public void TopView() => FlyTo(target, dist, -Math.PI / 2 + 0.001);

        public void SideView() => FlyTo(target, dist, -0.05);

        private void FlyTo(Vec3 to, double d, double? p)
        {
            flyFrom = target;
            flyTo = to;
            distFrom = dist;
            distTo = Math.Max(4, Math.Min(250000, d));
            pitchFrom = pitch;
            pitchTo = p ?? pitch;
            flyT = 0;
            timer.Start();
        }

        private void Step()
        {
            flyT = Math.Min(1, flyT + 0.045);
            var k = flyT < 0.5 ? 4 * flyT * flyT * flyT : 1 - Math.Pow(-2 * flyT + 2, 3) / 2;
            target = flyFrom + (flyTo - flyFrom) * k;
            // zoom on a log scale so long flights don't rush the close-up
            dist = Math.Exp(Math.Log(distFrom) + (Math.Log(distTo) - Math.Log(distFrom)) * k);
            pitch = pitchFrom + (pitchTo - pitchFrom) * k;
            if (flyT >= 1) timer.Stop();
            InvalidateVisual();
            ViewChanged?.Invoke();
        }

        private Vec3 ToCam(Vec3 w)
        {
            var v = camRot.Apply(w - target);
            return new Vec3(v.X, -v.Y, v.Z + dist);
        }

        private Point Project(Vec3 c) => new Point(cx0 + focal * c.X / c.Z, cy0 + focal * c.Y / c.Z);

        private bool TryScreen(double x, double y, double z, out Point p, out double depth)
        {
            var c = ToCam(new Vec3(x, y, z));
            depth = c.Z;
            if (c.Z < dist * 0.002 + 0.5)
            {
                p = default;
                return false;
            }

            p = Project(c);
            return true;
        }

        /// <summary>The point on the horizontal plane through the target that is under a screen position.</summary>
        private Vec3? PlanePoint(Point s)
        {
            var inv = camRot.T;
            var ray = inv.Apply(new Vec3((s.X - cx0) / focal, -(s.Y - cy0) / focal, 1)).Norm();
            var eye = target + inv.Apply(new Vec3(0, 0, -dist));
            if (Math.Abs(ray.Y) < 1e-4) return null;
            var t = (target.Y - eye.Y) / ray.Y;
            if (t <= 0) return null;
            return eye + ray * t;
        }

        // ------------------------------------------------------------------ input

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var pt = e.GetCurrentPoint(this);
            dragFrom = last = pt.Position;
            dragged = false;
            rotating = !pt.Properties.IsLeftButtonPressed || (e.KeyModifiers & KeyModifiers.Shift) != 0;
            measureDrag = false;
            e.Pointer.Capture(this);
            Focus();
            if (Measure.On && !rotating && !Measure.Live && e.ClickCount == 1)
            {
                var hit = MeasureHit(pt.Position);
                if (hit != null)
                {
                    Measure.A = hit;
                    Measure.B = null;
                    measureDrag = true;
                    InvalidateVisual();
                }
            }
            if (e.ClickCount == 2 && pt.Properties.IsLeftButtonPressed)
            {
                var hit = HitTest(pt.Position);
                if (hit != null) FlyTo(hit.X, hit.Y, hit.Z, Math.Min(dist, 250));
                dragFrom = null;
            }

            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            mouse = e.GetPosition(this);
            if (dragFrom.HasValue)
            {
                var d = mouse - last;
                if (Math.Abs(mouse.X - dragFrom.Value.X) + Math.Abs(mouse.Y - dragFrom.Value.Y) > 3) dragged = true;
                if (dragged && !measureDrag)
                {
                    timer.Stop();
                    if (rotating)
                    {
                        yaw += d.X * 0.007;
                        pitch = Math.Max(-Math.PI / 2 + 0.001, Math.Min(Math.PI / 2 - 0.001, pitch - d.Y * 0.007));
                    }
                    else
                    {
                        // drag the ground: the point under the pointer stays under it
                        var a = PlanePoint(last);
                        var b = PlanePoint(mouse);
                        if (a.HasValue && b.HasValue && (a.Value - b.Value).Length < dist * 4)
                            target = target + (a.Value - b.Value);
                        else
                        {
                            var k = dist / focal;
                            var inv = camRot.T;
                            target = target - inv.Apply(new Vec3(1, 0, 0)) * (d.X * k) + inv.Apply(new Vec3(0, 1, 0)) * (d.Y * k);
                        }
                    }

                    ViewChanged?.Invoke();
                }

                last = mouse;
                InvalidateVisual();
                return;
            }

            var h = HitTest(mouse);
            if (h != hover)
            {
                hover = h;
                Cursor = h != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            }

            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (Measure.On && dragFrom.HasValue)
            {
                var p = e.GetPosition(this);
                if (rotating && !dragged && e.InitialPressMouseButton == MouseButton.Right) Measure.Clear();
                else if (measureDrag) { if (dragged) Measure.Click(MeasureEndAt(p)); }
                else if (!rotating && !dragged) Measure.Click(MeasureEndAt(p));
                dragFrom = null;
                measureDrag = false;
                e.Pointer.Capture(null);
                InvalidateVisual();
                return;
            }

            if (dragFrom.HasValue && !dragged && !rotating)
            {
                var hit = HitTest(e.GetPosition(this));
                Selected = hit;
                if (hit != null) MarkerClicked?.Invoke(hit);
            }

            dragFrom = null;
            e.Pointer.Capture(null);
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            hover = null;
            mouse = new Point(-1, -1);
            InvalidateVisual();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            timer.Stop();
            var p = e.GetPosition(this);
            var f = Math.Pow(1.2, -e.Delta.Y);
            var newDist = Math.Max(4, Math.Min(250000, dist * f));
            f = newDist / dist;
            var hit = HitTest(p);
            var under = hit != null ? new Vec3(hit.X, hit.Y, hit.Z) : PlanePoint(p);
            if (under.HasValue && (under.Value - target).Length < dist * 6) target = under.Value + (target - under.Value) * f;
            dist = newDist;
            InvalidateVisual();
            ViewChanged?.Invoke();
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Left: yaw -= 0.08; break;
                case Key.Right: yaw += 0.08; break;
                case Key.Up: pitch = Math.Max(-Math.PI / 2 + 0.001, pitch - 0.06); break;
                case Key.Down: pitch = Math.Min(Math.PI / 2 - 0.001, pitch + 0.06); break;
                case Key.Add:
                case Key.OemPlus: dist = Math.Max(4, dist / 1.25); break;
                case Key.Subtract:
                case Key.OemMinus: dist = Math.Min(250000, dist * 1.25); break;
                case Key.Home: FitGalaxy(); break;
                case Key.Escape when Measure.On: Measure.Clear(); break;
                default: return;
            }

            InvalidateVisual();
            ViewChanged?.Invoke();
            e.Handled = true;
        }

        /// <summary>The marker (or you) under a screen point, for the ruler to snap to.</summary>
        private GalaxyMarker MeasureHit(Point p)
        {
            var hit = HitTest(p);
            if (Me != null && TryScreen(Me[0], Me[1], Me[2], out var s, out _))
            {
                var d = (s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y);
                if (d < 10 * 10 && (hit == null || !TryScreen(hit.X, hit.Y, hit.Z, out var hs, out _) || d < (hs.X - p.X) * (hs.X - p.X) + (hs.Y - p.Y) * (hs.Y - p.Y)))
                    return MeasureTool.You(Me);
            }

            return hit;
        }

        /// <summary>The ruler's loose end: the marker under the pointer, or the point on the grid plane under it.</summary>
        private GalaxyMarker MeasureEndAt(Point p)
        {
            var hit = MeasureHit(p);
            if (hit != null) return hit;
            var g = PlanePoint(p);
            return g.HasValue ? MeasureTool.Point(g.Value.X, g.Value.Y, g.Value.Z) : null;
        }

        private void DrawMeasure(DrawingContext ctx, double w, double h)
        {
            if (!Measure.On) return;
            GalaxyMarker live = null;
            if (Measure.A != null && TryScreen(Measure.A.X, Measure.A.Y, Measure.A.Z, out var a, out _))
            {
                var end = Measure.B ?? (mouse.X >= 0 && mouse.Y >= 0 ? live = MeasureEndAt(mouse) : null);
                if (end != null && TryScreen(end.X, end.Y, end.Z, out var b, out _))
                {
                    MeasureTool.DrawLine(ctx, a, b, MeasureTool.Distance(Measure.A, end), Measure.B != null, !MeasureTool.IsPoint(end));
                    if (MeasureTool.NeedsLabel(end)) Label(ctx, end.Name, new Point(b.X + 12, b.Y + 8), 12, MeasureTool.Brush, true);
                }
                else MeasureTool.End(ctx, a);

                if (MeasureTool.NeedsLabel(Measure.A)) Label(ctx, Measure.A.Name, new Point(a.X + 12, a.Y + 8), 12, MeasureTool.Brush, true);
            }

            Measure.DrawCard(ctx, new Size(w, h), JumpRange, live);
        }

        private GalaxyMarker HitTest(Point p)
        {
            GalaxyMarker best = null;
            var bestD = 10.0 * 10.0;
            foreach (var (m, s) in hits)
            {
                var d = (s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y) + (m.Kind == "Visited" || m.Kind == "Colony" || m.Kind == "Power" ? 6 : 0);
                if (d < bestD)
                {
                    bestD = d;
                    best = m;
                }
            }

            return best;
        }

        // ------------------------------------------------------------------ the star cloud

        /// <summary>
        /// A stylised Milky Way as points: a bulge around Sagittarius A*, four logarithmic spiral arms in a thin disc.
        /// Same shape as the 2D map's picture, given thickness.
        /// </summary>
        private static Star[] Stars()
        {
            if (stars != null) return stars;
            var rnd = new Random(7);
            var list = new List<Star>(170000);
            var pitchTan = Math.Tan(12.5 * Math.PI / 180);
            double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
            while (list.Count < 160000)
            {
                double r, theta, y;
                var kind = rnd.NextDouble();
                if (kind < 0.16)
                {
                    // bulge: a squashed ball
                    r = Math.Abs(Gauss()) * 2600;
                    theta = rnd.NextDouble() * Math.PI * 2;
                    y = Gauss() * 1100 * Math.Exp(-r / 6000);
                }
                else
                {
                    r = -Math.Log(1 - rnd.NextDouble() * 0.985) * 13000 + 600;
                    if (r > GalaxyRadius * 1.05) continue;
                    theta = rnd.NextDouble() * Math.PI * 2;
                    var arms = 0.0;
                    if (r > 2500)
                    {
                        var phase = Math.Log(r / 2500) / pitchTan;
                        for (var k = 0; k < 4; k++)
                        {
                            var d = theta - (phase + k * Math.PI / 2 + 0.6);
                            d = Math.Atan2(Math.Sin(d), Math.Cos(d));
                            var w = k % 2 == 0 ? 0.30 : 0.22;
                            arms = Math.Max(arms, Math.Exp(-d * d / (2 * w * w)) * (k % 2 == 0 ? 1 : 0.7));
                        }
                    }

                    // keep most stars in the arms, some between them
                    if (rnd.NextDouble() > 0.2 + 0.8 * arms) continue;
                    y = Gauss() * (260 + r * 0.004);
                }

                var x = SagA[0] + r * Math.Cos(theta);
                var z = SagA[2] + r * Math.Sin(theta);
                var warm = Math.Min(1, Math.Exp(-r / 7000) * 1.3);
                var tint = rnd.NextDouble() * 0.25;
                list.Add(new Star
                {
                    X = (float)x, Y = (float)(SagA[1] + y), Z = (float)z,
                    R = (float)(0.62 + 0.38 * warm - tint * 0.2), G = (float)(0.66 + 0.22 * warm), B = (float)(0.85 - 0.3 * warm + tint * 0.15)
                });
            }

            return stars = list.ToArray();
        }

        private void EnsureBuffers()
        {
            var w = Math.Max(1, (int)Bounds.Width);
            var h = Math.Max(1, (int)Bounds.Height);
            if (bmp != null && w == bw && h == bh) return;
            bmp?.Dispose();
            bw = w;
            bh = h;
            bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            acc = new float[w * h * 3];
            hw = w / 4 + 1;
            hh = h / 4 + 1;
            haze = new float[hw * hh * 3];
            haze2 = new float[hw * hh * 3];
            px = new uint[w * h];
        }

        private void Splat(int x, int y, float r, float g, float b)
        {
            if (x < 0 || y < 0 || x >= bw || y >= bh) return;
            var i = (y * bw + x) * 3;
            acc[i] += r;
            acc[i + 1] += g;
            acc[i + 2] += b;
        }

        private void Dot(double sx, double sy, Color c, int size)
        {
            var x0 = (int)(sx - size / 2.0);
            var y0 = (int)(sy - size / 2.0);
            var v = 0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            for (var y = y0; y < y0 + size; y++)
            {
                if (y < 0 || y >= bh) continue;
                for (var x = x0; x < x0 + size; x++)
                    if (x >= 0 && x < bw) px[y * bw + x] = v;
            }
        }

        private void DrawCloud()
        {
            Array.Clear(acc, 0, acc.Length);
            Array.Clear(haze, 0, haze.Length);
            if (ShowGalaxy)
            {
                // brightness per star: fewer, brighter stars when zoomed in
                var gain = (float)Math.Min(0.45, 0.14 * Math.Pow(95000 / dist, 0.5));
                // the soft glow: same stars on a quarter-size buffer, blurred, so the disc reads as light and not grain
                var hazeGain = (float)(0.022 * Math.Pow(Math.Min(1, dist / 95000), 0.35));
                var near = dist * 0.002 + 0.5;
                var m = camRot;
                double tx = target.X, ty = target.Y, tz = target.Z;
                foreach (var s in Stars())
                {
                    double dx = s.X - tx, dy = s.Y - ty, dz = s.Z - tz;
                    var cz = m.G * dx + m.H * dy + m.I * dz + dist;
                    if (cz < near) continue;
                    var cx = m.A * dx + m.B * dy + m.C * dz;
                    var cy = -(m.D * dx + m.E * dy + m.F * dz);
                    var x = cx0 + focal * cx / cz;
                    var y = cy0 + focal * cy / cz;
                    if (x < -2 || y < -2 || x >= bw + 2 || y >= bh + 2) continue;
                    // near stars a little brighter, so depth reads
                    var k = gain * (float)Math.Min(1.6, Math.Max(0.5, dist / cz));
                    var ix = (int)x;
                    var iy = (int)y;
                    if (ix >= 0 && iy >= 0 && ix < bw && iy < bh)
                    {
                        var hi = ((iy >> 2) * hw + (ix >> 2)) * 3;
                        haze[hi] += s.R * hazeGain;
                        haze[hi + 1] += s.G * hazeGain;
                        haze[hi + 2] += s.B * hazeGain;
                    }

                    Splat(ix, iy, s.R * k, s.G * k, s.B * k);
                    if (cz < dist * 0.6)
                    {
                        Splat(ix + 1, iy, s.R * k * 0.5f, s.G * k * 0.5f, s.B * k * 0.5f);
                        Splat(ix, iy + 1, s.R * k * 0.5f, s.G * k * 0.5f, s.B * k * 0.5f);
                    }
                }
            }

            if (ShowGalaxy)
            {
                Blur(haze, haze2, 3);
                Blur(haze, haze2, 3);
            }

            // tone map into the pixel buffer over the background
            const float bgR = 0x05 / 255f, bgG = 0x06 / 255f, bgB = 0x0B / 255f;
            for (int i = 0, j = 0; i < px.Length; i++, j += 3)
            {
                var y = i / bw;
                var x = i - y * bw;
                var hi = ((y >> 2) * hw + (x >> 2)) * 3;
                var r = bgR + 1 - (float)Math.Exp(-acc[j] - haze[hi]);
                var g = bgG + 1 - (float)Math.Exp(-acc[j + 1] - haze[hi + 1]);
                var b = bgB + 1 - (float)Math.Exp(-acc[j + 2] - haze[hi + 2]);
                px[i] = 0xFF000000u | ((uint)(Math.Min(1, r) * 255) << 16) | ((uint)(Math.Min(1, g) * 255) << 8) | (uint)(Math.Min(1, b) * 255);
            }
        }

        /// <summary>Box blur (horizontal then vertical) of an RGB float buffer of hw × hh.</summary>
        private void Blur(float[] a, float[] tmp, int r)
        {
            var n = 2 * r + 1;
            for (var y = 0; y < hh; y++)
            for (var c = 0; c < 3; c++)
            {
                double sum = 0;
                for (var x = -r; x <= r; x++) sum += a[(y * hw + Math.Max(0, Math.Min(hw - 1, x))) * 3 + c];
                for (var x = 0; x < hw; x++)
                {
                    tmp[(y * hw + x) * 3 + c] = (float)Math.Max(0, sum / n);
                    sum += a[(y * hw + Math.Min(hw - 1, x + r + 1)) * 3 + c] - a[(y * hw + Math.Max(0, x - r)) * 3 + c];
                }
            }

            for (var x = 0; x < hw; x++)
            for (var c = 0; c < 3; c++)
            {
                double sum = 0;
                for (var y = -r; y <= r; y++) sum += tmp[(Math.Max(0, Math.Min(hh - 1, y)) * hw + x) * 3 + c];
                for (var y = 0; y < hh; y++)
                {
                    a[(y * hw + x) * 3 + c] = (float)Math.Max(0, sum / n);
                    sum += tmp[(Math.Min(hh - 1, y + r + 1) * hw + x) * 3 + c] - tmp[(Math.Max(0, y - r) * hw + x) * 3 + c];
                }
            }
        }

        // ------------------------------------------------------------------ drawing

        private IEnumerable<GalaxyMarker> Visible() => Markers.Where(m => !Hidden.Contains(m.Kind));

        private static double GridStep(double viewRadius)
        {
            foreach (var s in new[] { 10.0, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000 }) if (s >= viewRadius / 6) return s;
            return 20000;
        }

        /// <summary>A line in world space, clipped against the near plane.</summary>
        private void Line3(DrawingContext ctx, IPen pen, Vec3 a, Vec3 b)
        {
            var ca = ToCam(a);
            var cb = ToCam(b);
            var near = dist * 0.002 + 0.5;
            if (ca.Z < near && cb.Z < near) return;
            if (ca.Z < near) ca = ca + (cb - ca) * ((near - ca.Z) / (cb.Z - ca.Z));
            else if (cb.Z < near) cb = cb + (ca - cb) * ((near - cb.Z) / (ca.Z - cb.Z));
            ctx.DrawLine(pen, Project(ca), Project(cb));
        }

        private void Circle3(DrawingContext ctx, IPen pen, Vec3 c, double r, int axis = 1, int n = 72)
        {
            Vec3 P(double t)
            {
                double u = r * Math.Cos(t), v = r * Math.Sin(t);
                return axis == 1 ? new Vec3(c.X + u, c.Y, c.Z + v) : axis == 0 ? new Vec3(c.X, c.Y + u, c.Z + v) : new Vec3(c.X + u, c.Y + v, c.Z);
            }

            var prev = P(0);
            for (var i = 1; i <= n; i++)
            {
                var cur = P(i * 2 * Math.PI / n);
                Line3(ctx, pen, prev, cur);
                prev = cur;
            }
        }

        public override void Render(DrawingContext ctx)
        {
            if (Bounds.Width < 2 || Bounds.Height < 2) return;
            EnsureBuffers();
            camRot = Mat3.RotX(pitch) * Mat3.RotY(yaw);
            focal = bh / 2.0 / Math.Tan(Fov / 2);
            cx0 = bw / 2.0;
            cy0 = bh / 2.0;
            var w = Bounds.Width;
            var h = Bounds.Height;
            bool OnScreen(Point p) => p.X > -40 && p.Y > -40 && p.X < w + 40 && p.Y < h + 40;

            var visible = Visible().ToList();
            hits.Clear();
            labelRects.Clear();

            // 1. star cloud + crowds of dots, in one bitmap
            DrawCloud();
            var crowdVisited = Look.Second.Color;
            var vdot = dist < 3000 ? 3 : 2;
            foreach (var m in visible)
            {
                var crowd = m.Kind == "Visited" || (m.Kind == "Colony" && dist > 2500) || (m.Kind == "Power" && dist > 2500);
                if (!crowd) continue;
                if (!TryScreen(m.X, m.Y, m.Z, out var p, out _)) continue;
                if (p.X < 0 || p.Y < 0 || p.X >= w || p.Y >= h) continue;
                var col = m.Kind == "Visited" ? crowdVisited : (m.Brush as ISolidColorBrush)?.Color ?? GalaxyMap.ColonyBrush.Color;
                Dot(p.X, p.Y, col, m.Kind == "Visited" ? vdot : 2);
                hits.Add((m, p));
            }

            using (var fb = bmp.Lock())
            {
                for (var row = 0; row < bh; row++) Marshal.Copy((int[])(object)px, row * bw, fb.Address + row * fb.RowBytes, bw);
            }

            ctx.DrawImage(bmp, new Rect(0, 0, bw, bh), new Rect(0, 0, bw, bh));

            // 2. the grid on the galactic plane at the target's height
            if (ShowGrid)
            {
                var step = GridStep(ViewRadius);
                var span = step * 8;
                var gx0 = Math.Floor((target.X - span) / step) * step;
                var gz0 = Math.Floor((target.Z - span) / step) * step;
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x22, 0x9F, 0xC8, 0xFF)), 1);
                for (var gx = gx0; gx <= target.X + span; gx += step) Line3(ctx, pen, new Vec3(gx, target.Y, target.Z - span), new Vec3(gx, target.Y, target.Z + span));
                for (var gz = gz0; gz <= target.Z + span; gz += step) Line3(ctx, pen, new Vec3(target.X - span, target.Y, gz), new Vec3(target.X + span, target.Y, gz));
            }

            // 3. bubble edge: a wire sphere around Sol
            if (!Hidden.Contains("Bubble"))
            {
                var r = GalaxyMap.BubbleRadius;
                var col = GalaxyMap.BubbleBrush.Color;
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x70, col.R, col.G, col.B)), 1.2);
                var faint = new Pen(new SolidColorBrush(Color.FromArgb(0x38, col.R, col.G, col.B)), 1);
                var o = new Vec3(0, 0, 0);
                Circle3(ctx, pen, o, r, 1);
                foreach (var lat in new[] { -0.75, -0.4, 0.4, 0.75 }) Circle3(ctx, faint, new Vec3(0, r * lat, 0), r * Math.Sqrt(1 - lat * lat), 1, 48);
                for (var i = 0; i < 6; i++)
                {
                    var a = i * Math.PI / 6;
                    Vec3 prev = default;
                    for (var j = 0; j <= 48; j++)
                    {
                        var t = j * 2 * Math.PI / 48;
                        var cur = new Vec3(r * Math.Cos(t) * Math.Cos(a), r * Math.Sin(t), r * Math.Cos(t) * Math.Sin(a));
                        if (j > 0) Line3(ctx, faint, prev, cur);
                        prev = cur;
                    }
                }

                if (TryScreen(0, r, 0, out var top, out _) && ViewRadius < 4000)
                    Label(ctx, $"Bubble edge · {r:0} ly from Sol", new Point(top.X - 70, top.Y - 22), 11, GalaxyMap.BubbleBrush, true);
            }

            // 4. jump range and colonisation range rings
            if (Me != null && JumpRange > 0 && ViewRadius < JumpRange * 40)
                Circle3(ctx, new Pen(Look.Accent, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, new Vec3(Me[0], Me[1], Me[2]), JumpRange);
            if (RangeCentre != null && ViewRadius < RangeRadius * 60)
            {
                var pen = new Pen(GalaxyMap.ColonyBrush, 1.3) { DashStyle = new DashStyle(new double[] { 5, 4 }, 0) };
                var c = new Vec3(RangeCentre[0], RangeCentre[1], RangeCentre[2]);
                Circle3(ctx, pen, c, RangeRadius, 1);
                Circle3(ctx, new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0x22, 0xD3, 0xEE)), 1), c, RangeRadius, 0);
                Circle3(ctx, new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0x22, 0xD3, 0xEE)), 1), c, RangeRadius, 2);
            }

            // 5. route line
            var route = visible.Where(m => m.Kind == "Route").OrderBy(m => m.Order).ToList();
            if (route.Count > 1)
            {
                var pen = new Pen(Look.Accent, 2) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
                for (var i = 1; i < route.Count; i++) Line3(ctx, pen, new Vec3(route[i - 1].X, route[i - 1].Y, route[i - 1].Z), new Vec3(route[i].X, route[i].Y, route[i].Z));
            }

            // 6. named markers, far to near
            var named = new List<(GalaxyMarker m, Point p, double depth)>();
            foreach (var m in visible)
            {
                if (m.Kind == "Visited" || (m.Kind == "Colony" && dist > 2500) || (m.Kind == "Power" && dist > 2500)) continue;
                if (!TryScreen(m.X, m.Y, m.Z, out var p, out var depth) || !OnScreen(p)) continue;
                named.Add((m, p, depth));
            }

            var stalkPen = new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), 1);
            var crowded = named.Count > 400;
            foreach (var (m, p, depth) in named.OrderByDescending(n => n.depth))
            {
                hits.Add((m, p));
                var brush = m.Brush ?? Look.Accent;
                var big = m.Kind != "Colony" && m.Kind != "Power" && m.Kind != "InRange" && m.Kind != "Thargoid";
                if (Stalks && (big || !crowded) && Math.Abs(m.Y - target.Y) > ViewRadius * 0.004 && TryScreen(m.X, target.Y, m.Z, out var foot, out _))
                {
                    ctx.DrawLine(stalkPen, p, foot);
                    ctx.DrawEllipse(null, stalkPen, foot, 2.5, 1.2);
                }

                DrawGlyph(ctx, m, p, brush);
                var label = m.Kind == "Landmark" || m.Kind == "Pin" || m.Kind == "Titan" ||
                            (m.Kind == "Bookmark" && ViewRadius < 30000) || (m.Kind == "Place" && ViewRadius < 3000) || (m.Kind == "Found" && ViewRadius < 2000) ||
                            (m.Kind == "Guardian" && ViewRadius < 2000) || ((m.Kind == "Colony" || m.Kind == "Power" || m.Kind == "Thargoid") && ViewRadius < 120) ||
                            (m.Kind == "InRange" && ViewRadius < 60) || (m.Kind == "Route" && ViewRadius < 1500 && (m.Order == 0 || m.Order == route.Count - 1));
                if (label)
                {
                    var text = m.Kind == "Titan" ? m.Detail?.Split('·')[0].Trim() ?? m.Name : m.Name;
                    TryLabel(ctx, text, new Point(p.X + 9, p.Y - 8), m.Kind == "Landmark" ? 12 : 11, brush);
                }
            }

            // 7. friends, you, selection, hover
            foreach (var m in visible.Where(m => m.Kind == "Friend"))
            {
                if (!TryScreen(m.X, m.Y, m.Z, out var p, out _) || !OnScreen(p)) continue;
                Label(ctx, m.Name, new Point(p.X + 14, p.Y - 8), 12, m.Brush ?? Look.Good, true);
            }

            if (Me != null && TryScreen(Me[0], Me[1], Me[2], out var mp, out _))
            {
                if (Stalks && TryScreen(Me[0], target.Y, Me[2], out var foot, out _) && Math.Abs(Me[1] - target.Y) > ViewRadius * 0.004)
                    ctx.DrawLine(new Pen(Brushes.White, 1) { DashStyle = new DashStyle(new double[] { 2, 2 }, 0) }, mp, foot);
                ctx.DrawEllipse(null, new Pen(Brushes.White, 2), mp, 9, 9);
                ctx.DrawEllipse(Look.Accent, new Pen(Brushes.White, 1.5), mp, 5, 5);
                Label(ctx, "You", new Point(mp.X + 12, mp.Y - 8), 12, Brushes.White, true);
            }

            if (Selected != null && TryScreen(Selected.X, Selected.Y, Selected.Z, out var sp, out _))
            {
                ctx.DrawEllipse(null, new Pen(Brushes.White, 2), sp, 11, 11);
                Label(ctx, Selected.Name, new Point(sp.X + 14, sp.Y - 8), 12.5, Brushes.White, true);
            }

            if (hover != null && hover != Selected && TryScreen(hover.X, hover.Y, hover.Z, out var hp, out _))
            {
                ctx.DrawEllipse(null, new Pen(Brushes.White, 1.5), hp, 9, 9);
                var t1 = hover.Name ?? "";
                var t2 = string.IsNullOrEmpty(hover.Detail) ? null : (hover.Detail.Length > 70 ? hover.Detail.Substring(0, 68) + "…" : hover.Detail);
                var at = new Point(Math.Min(hp.X + 14, w - 300), hp.Y + 10);
                var a = Charts.Text(t1, 12.5, Brushes.White, FontWeight.SemiBold);
                var b = t2 != null ? Charts.Text(t2, 11, new SolidColorBrush(Color.FromRgb(0xC0, 0xC8, 0xD8))) : null;
                var bw2 = Math.Max(a.Width, b?.Width ?? 0) + 16;
                var bh2 = a.Height + (b?.Height ?? 0) + 10;
                ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0x0B, 0x0E, 0x16)), new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), 1), new RoundedRect(new Rect(at.X, at.Y, bw2, bh2), 8));
                ctx.DrawText(a, new Point(at.X + 8, at.Y + 5));
                if (b != null) ctx.DrawText(b, new Point(at.X + 8, at.Y + 5 + a.Height));
            }

            DrawMeasure(ctx, w, h);

            // 8. readouts
            var light = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF));
            var gs = GridStep(ViewRadius);
            if (ShowGrid) ctx.DrawText(Charts.Text($"grid {(gs >= 1000 ? $"{gs / 1000:0.#}k" : $"{gs:0}")} ly", 11, light), new Point(16, h - 26));
            var view = $"looking at X {target.X:N0}  Y {target.Y:N0}  Z {target.Z:N0}" + (Me != null ? $"   ·   {(target - new Vec3(Me[0], Me[1], Me[2])).Length:N0} ly from you" : "");
            var vt = Charts.Text(view, 11, light);
            ctx.DrawText(vt, new Point(w - vt.Width - 16, h - 26));
            if (!Hidden.Contains("Bubble") && GalaxyMap.BubbleEdgeDistance(Me) is double edge)
                Label(ctx, edge <= 0 ? $"◉ Inside the bubble · {-edge:N0} ly to the edge" : $"◌ Outside the bubble · {edge:N0} ly past the edge", new Point(16, 14), 12, edge <= 0 ? GalaxyMap.BubbleBrush : (IBrush)Brushes.White, true);
        }

        private void DrawGlyph(DrawingContext ctx, GalaxyMarker m, Point p, IBrush brush)
        {
            switch (m.Kind)
            {
                case "Power":
                {
                    var b = m.Brush as ISolidColorBrush;
                    var fill = b != null ? new SolidColorBrush(Color.FromArgb(0xC0, b.Color.R, b.Color.G, b.Color.B)) : (IBrush)Look.Purple;
                    ctx.FillRectangle(fill, new Rect(p.X - 3.5, p.Y - 3.5, 7, 7), 1.5f);
                    break;
                }
                case "Colony":
                case "InRange":
                {
                    var filled = m.Order == 1;
                    var r = m.Kind == "InRange" ? 4.5 : 3.5;
                    ctx.DrawEllipse(filled ? brush : Look.Bg, new Pen(brush, filled ? 1 : 1.6), p, r, r);
                    break;
                }
                case "Thargoid":
                {
                    var b = m.Brush as ISolidColorBrush;
                    var fill = b != null ? new SolidColorBrush(Color.FromArgb(0xD0, b.Color.R, b.Color.G, b.Color.B)) : (IBrush)Look.Good;
                    ctx.DrawGeometry(fill, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 0.8), Polygon(p, 5, 6, Math.PI / 6));
                    break;
                }
                case "Titan":
                    GalaxyMap.DrawTitan(ctx, p, m.Brush ?? GalaxyMap.TitanBrush, 7.5);
                    break;
                case "Guardian":
                    ctx.DrawGeometry(brush, null, Polygon(p, 5, 4, -Math.PI / 2));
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
                {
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
                }
                case "Friend":
                {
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
                    break;
                }
                default:
                    ctx.DrawEllipse(brush, null, p, 4, 4);
                    break;
            }
        }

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

        private void TryLabel(DrawingContext ctx, string text, Point at, double size, IBrush brush)
        {
            if (string.IsNullOrEmpty(text)) return;
            var t = Charts.Text(text, size, brush, FontWeight.SemiBold);
            var rect = new Rect(at.X - 2, at.Y - 1, t.Width + 4, t.Height + 2);
            if (labelRects.Any(r => r.Intersects(rect))) return;
            labelRects.Add(rect);
            ctx.DrawText(Charts.Text(text, size, new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), FontWeight.SemiBold), new Point(at.X + 1, at.Y + 1));
            ctx.DrawText(t, at);
        }

        private void Label(DrawingContext ctx, string text, Point at, double size, IBrush brush, bool backed)
        {
            var t = Charts.Text(text, size, brush, FontWeight.SemiBold);
            labelRects.Add(new Rect(at.X - 5, at.Y - 2, t.Width + 10, t.Height + 4));
            if (backed) ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xA8, 0x05, 0x06, 0x0B)), null, new RoundedRect(new Rect(at.X - 5, at.Y - 2, t.Width + 10, t.Height + 4), 6));
            ctx.DrawText(t, at);
        }
    }
}
