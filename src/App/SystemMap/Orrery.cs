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
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, double k) => new Vec3(a.X * k, a.Y * k, a.Z * k);
        public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public Vec3 Norm()
        {
            var l = Length;
            return l < 1e-12 ? new Vec3(0, 0, 0) : this * (1 / l);
        }
    }

    /// <summary>Row-major 3×3 rotation.</summary>
    public struct Mat3
    {
        public double A, B, C, D, E, F, G, H, I;

        public static Mat3 Identity => new Mat3 { A = 1, E = 1, I = 1 };
        public static Mat3 RotX(double t) => new Mat3 { A = 1, E = Math.Cos(t), F = -Math.Sin(t), H = Math.Sin(t), I = Math.Cos(t) };
        public static Mat3 RotY(double t) => new Mat3 { A = Math.Cos(t), C = Math.Sin(t), E = 1, G = -Math.Sin(t), I = Math.Cos(t) };
        public static Mat3 RotZ(double t) => new Mat3 { A = Math.Cos(t), B = -Math.Sin(t), D = Math.Sin(t), E = Math.Cos(t), I = 1 };

        public static Mat3 operator *(Mat3 m, Mat3 n) => new Mat3
        {
            A = m.A * n.A + m.B * n.D + m.C * n.G, B = m.A * n.B + m.B * n.E + m.C * n.H, C = m.A * n.C + m.B * n.F + m.C * n.I,
            D = m.D * n.A + m.E * n.D + m.F * n.G, E = m.D * n.B + m.E * n.E + m.F * n.H, F = m.D * n.C + m.E * n.F + m.F * n.I,
            G = m.G * n.A + m.H * n.D + m.I * n.G, H = m.G * n.B + m.H * n.E + m.I * n.H, I = m.G * n.C + m.H * n.F + m.I * n.I
        };

        public Vec3 Apply(Vec3 v) => new Vec3(A * v.X + B * v.Y + C * v.Z, D * v.X + E * v.Y + F * v.Z, G * v.X + H * v.Y + I * v.Z);
        public Mat3 T => new Mat3 { A = A, B = D, C = G, D = B, E = E, F = H, G = C, H = F, I = I };
    }

    public enum OrreryKind
    {
        Star,
        Planet,
        Moon,
        Barycentre,
        Station,
        Settlement,
        Carrier,
        Ship
    }

    /// <summary>One thing on the system map: a body (star / planet / moon), a barycentre, or a station.</summary>
    public class OrreryItem
    {
        public OrreryKind Kind;
        public LayoutBody Body;
        public NearStation Station;
        /// <summary>A commander's ship (you or a friend).</summary>
        public ShipPosition Ship;
        public OrreryItem Parent;
        public List<OrreryItem> Children = new List<OrreryItem>();
        public double Radius;            // display units
        public Vec3 Pos;                 // display space
        public Vec3 Cam;                 // camera space
        public Point Screen;
        public double ScreenRadius;
        public bool OnScreen;
        public bool Visible = true;
        public int Index;                // station slot around its body
        /// <summary>Station placed by its distance from arrival (Spansh didn't say which body it orbits).</summary>
        public bool NearBody;

        public string Name => Body?.Name ?? Station?.Name ?? (Ship != null ? (Ship.IsMe ? "You" : "CMDR " + Ship.Commander) : "");
        /// <summary>Distance from the arrival star; a station without its own uses its body's, a carrier never guesses.</summary>
        public double? DistanceLs => Body?.DistanceLs ?? Station?.DistanceLs ?? (Kind == OrreryKind.Carrier || Parent?.Kind == OrreryKind.Star && !NearBody ? null : Parent?.DistanceLs);
        /// <summary>The station was drawn as a 3D model this frame (no flat icon needed).</summary>
        public bool MeshDrawn;
        public bool IsBody => Kind == OrreryKind.Star || Kind == OrreryKind.Planet || Kind == OrreryKind.Moon;
        public bool IsStation => Kind == OrreryKind.Station || Kind == OrreryKind.Settlement || Kind == OrreryKind.Carrier;
        /// <summary>Stations, carriers and ships: small things drawn as models with stacked labels.</summary>
        public bool IsSmall => IsStation || Kind == OrreryKind.Ship;
    }

    /// <summary>
    /// 3D orrery of one system, drawn in software: textured, lit spheres, rings, orbits from the real orbital elements
    /// (Spansh or your journal) moved to the current time, with distances compressed so moons and far companions fit
    /// on one screen. Left drag = rotate, right drag = pan, wheel = zoom, click = select, double click = focus.
    /// </summary>
    public class Orrery : Control
    {
        private const double AuPerLs = 1 / 499.004784;
        private const double OrbitScale = 120;      // display units for 1 AU (before compression)
        private const double Compression = 0.4;     // distance exponent

        public SystemLayout Layout { get; private set; }
        public List<OrreryItem> Items { get; } = new List<OrreryItem>();
        public OrreryItem Selected { get; private set; }
        public OrreryItem Focused { get; private set; }
        public event Action<OrreryItem> SelectionChanged;

        // view options
        public bool ShowOrbits = true;
        /// <summary>Zoomed in on a body: hide everything that doesn't orbit it.</summary>
        public bool Isolate = true;
        /// <summary>The body (or binary-planet barycentre) the view is isolated to this frame; null = whole system.</summary>
        public OrreryItem IsolatedTo { get; private set; }
        public int LabelMode = 1;   // 0 none, 1 main, 2 all
        public Func<OrreryItem, bool> Filter = _ => true;
        /// <summary>Bodies you bookmarked: drawn with a gold ring and a flag.</summary>
        public Func<OrreryItem, bool> Marked;
        public static readonly IBrush MarkBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x4A));

        // time
        public DateTime SimTime = DateTime.UtcNow;
        public double DaysPerSecond;
        public event Action TimeChanged;

        // camera
        private double yaw = 0.6, pitch = 0.45, dist = 600, fov = 50 * Math.PI / 180;
        private Vec3 target;
        private double tweenFrom, tweenTo = -1, tweenT;
        private Vec3 tweenTargetFrom;
        private Mat3 camRot;
        private double focal, cx0, cy0;

        // buffers
        private WriteableBitmap bmp;
        private uint[] px;
        private float[] zb;
        private int bw, bh;
        private double renderScale = 1;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        private DateTime lastTick = DateTime.UtcNow;
        private static readonly Vec3[] starfield = MakeStarfield();

        private Point? dragFrom;
        private Point last;
        private bool dragged, panning;
        private OrreryItem hover;
        private readonly List<Rect> labelRects = new List<Rect>();

        public Orrery()
        {
            ClipToBounds = true;
            Focusable = true;
            timer.Tick += (s, e) => Tick();
            DetachedFromVisualTree += (s, e) => timer.Stop();
        }

        // ------------------------------------------------------------------ model

        public void SetLayout(SystemLayout layout)
        {
            Layout = layout;
            Items.Clear();
            Selected = Focused = null;
            if (layout == null)
            {
                InvalidateVisual();
                return;
            }

            var byId = new Dictionary<int, OrreryItem>();
            foreach (var b in layout.Barycentres.Where(b => b.BodyId >= 0))
                byId[b.BodyId] = new OrreryItem { Kind = OrreryKind.Barycentre, Body = b };
            var bodies = new List<OrreryItem>();
            foreach (var b in layout.Bodies)
            {
                var it = new OrreryItem { Kind = b.IsStar ? OrreryKind.Star : OrreryKind.Planet, Body = b };
                bodies.Add(it);
                if (b.BodyId >= 0) byId[b.BodyId] = it;
            }

            var all = byId.Values.Concat(bodies.Where(b => b.Body.BodyId < 0)).ToList();
            foreach (var it in all)
            {
                foreach (var id in it.Body.ParentIds)
                {
                    if (id != it.Body.BodyId && byId.TryGetValue(id, out var p))
                    {
                        it.Parent = p;
                        p.Children.Add(it);
                        break;
                    }
                }
            }

            // planets orbiting planets are moons
            foreach (var it in bodies.Where(b => b.Kind == OrreryKind.Planet))
            {
                var p = it.Parent;
                while (p != null && p.Kind == OrreryKind.Barycentre) p = p.Parent;
                if (p != null && p.Kind == OrreryKind.Planet) it.Kind = OrreryKind.Moon;
            }

            foreach (var it in all) it.Radius = DisplayRadius(it);
            Items.AddRange(all);

            // stations: around / on their body; carriers and unassigned ones around the main star at their distance
            var main = bodies.FirstOrDefault(b => b.Body.MainStar) ?? bodies.FirstOrDefault(b => b.Kind == OrreryKind.Star);
            foreach (var b in bodies)
            {
                var i = 0;
                foreach (var st in b.Body.Stations)
                {
                    var s = new OrreryItem { Kind = StationKind(st), Station = st, Parent = b, Index = i++, Radius = StationRadius(st) };
                    b.Children.Add(s);
                    Items.Add(s);
                }
            }

            // Spansh lists many orbital stations at system level without their body: put each next to the body at
            // (nearly) the same distance from arrival; carriers and the rest go around the main star
            var j = 0;
            var slots = new Dictionary<OrreryItem, int>();
            foreach (var st in layout.UnassignedStations)
            {
                OrreryItem near = null;
                if (!st.IsCarrier && st.DistanceLs.HasValue)
                {
                    near = bodies.Where(b => b.Body.DistanceLs.HasValue && b.Kind != OrreryKind.Star)
                                 .OrderBy(b => Math.Abs(b.Body.DistanceLs.Value - st.DistanceLs.Value)).FirstOrDefault();
                    if (near != null && Math.Abs(near.Body.DistanceLs.Value - st.DistanceLs.Value) > Math.Max(3, st.DistanceLs.Value * 0.004)) near = null;
                }

                OrreryItem s;
                if (near != null)
                {
                    slots.TryGetValue(near, out var n);
                    slots[near] = n + 1;
                    s = new OrreryItem { Kind = StationKind(st), Station = st, Parent = near, Index = near.Body.Stations.Count + n, Radius = StationRadius(st), NearBody = true };
                    near.Children.Add(s);
                }
                else s = new OrreryItem { Kind = StationKind(st), Station = st, Parent = main, Index = j++, Radius = StationRadius(st) };

                Items.Add(s);
            }

            Recompute();
            FitAll();
        }

        // ------------------------------------------------------------------ ships (you and friends)

        /// <summary>
        /// Puts these ships on the map (yours and friends' in this system): docked at their station, at their spot on a
        /// body's surface, near the body they are at, or near the arrival star when nothing more is known.
        /// </summary>
        public void SetShips(IEnumerable<ShipPosition> ships)
        {
            var sel = Selected?.Ship?.Commander;
            var foc = Focused?.Ship?.Commander;
            Items.RemoveAll(i => i.Kind == OrreryKind.Ship);
            foreach (var p in Items) p.Children.RemoveAll(c => c.Kind == OrreryKind.Ship);
            if (Layout == null)
            {
                InvalidateVisual();
                return;
            }

            var main = Items.FirstOrDefault(b => b.Kind == OrreryKind.Star && b.Body.MainStar) ?? Items.FirstOrDefault(b => b.Kind == OrreryKind.Star);
            var i = 0;
            foreach (var sp in ships.Where(x => x != null))
            {
                OrreryItem parent = null;
                if (!string.IsNullOrEmpty(sp.Station) && sp.Docked)
                    parent = Items.FirstOrDefault(x => x.IsStation && string.Equals(x.Station.Name, sp.Station, StringComparison.OrdinalIgnoreCase));
                if (parent == null && !string.IsNullOrEmpty(sp.Body))
                    parent = Items.FirstOrDefault(x => x.IsBody && (string.Equals(x.Name, sp.Body, StringComparison.OrdinalIgnoreCase) ||
                                                                       string.Equals(SystemLayoutParser.ShortName(x.Name, Layout.Name), SystemLayoutParser.ShortName(sp.Body, Layout.Name), StringComparison.OrdinalIgnoreCase)));
                if (parent == null && !string.IsNullOrEmpty(sp.Station))
                    parent = Items.FirstOrDefault(x => x.IsStation && string.Equals(x.Station.Name, sp.Station, StringComparison.OrdinalIgnoreCase));
                parent = parent ?? main;
                var it = new OrreryItem { Kind = OrreryKind.Ship, Ship = sp, Parent = parent, Index = i++, Radius = 0.3 };
                parent?.Children.Add(it);
                Items.Add(it);
            }

            Recompute();
            Selected = Items.FirstOrDefault(x => x.Ship != null && x.Ship.Commander == sel && sel != null) ?? (Selected?.Kind == OrreryKind.Ship ? null : Selected);
            if (foc != null) Focused = Items.FirstOrDefault(x => x.Ship != null && x.Ship.Commander == foc) ?? Focused;
            InvalidateVisual();
        }

        private Vec3 ShipPos(OrreryItem it, Vec3 parentPos)
        {
            var p = it.Parent;
            var sp = it.Ship;
            if (p == null) return parentPos;
            var h = BodyTextures.StableHash(sp.Commander ?? "");
            var ang = (h % 6283) / 1000.0;
            if (p.IsStation)
            {
                // docked: just off the station (a settlement: just above it, away from its body)
                if (p.Kind == OrreryKind.Settlement && p.Parent != null)
                    return parentPos + (parentPos - p.Parent.Pos).Norm() * (0.45 + it.Index * 0.25);
                return parentPos + new Vec3(Math.Cos(ang) * p.Radius * 0.9, p.Radius * 1.05 + it.Index * 0.3, Math.Sin(ang) * p.Radius * 0.9);
            }

            if (p.IsBody && p.Kind != OrreryKind.Star && sp.Lat.HasValue && sp.Lon.HasValue)
            {
                // at their spot on the surface (or above it)
                var lat = sp.Lat.Value * Math.PI / 180;
                var lon = sp.Lon.Value * Math.PI / 180;
                var km = p.Body?.Radius ?? 3000;
                var up = Math.Max(0.035, Math.Min(0.6, (sp.Alt ?? 0) / 1000 / km));
                var r = p.Radius * (1 + up);
                var local = new Vec3(Math.Cos(lat) * Math.Cos(lon) * r, Math.Sin(lat) * r, Math.Cos(lat) * Math.Sin(lon) * r);
                return parentPos + BodyFrame(p.Body).Apply(local);
            }

            // near the body (approach, orbit, supercruise) or the arrival star
            var rr = p.Kind == OrreryKind.Star ? p.Radius * 1.7 + 2 : Clearance(p) * 1.08 + p.Radius * 0.25 + 0.8;
            return parentPos + new Vec3(Math.Cos(ang) * rr, p.Radius * 0.35 + it.Index * 0.4, Math.Sin(ang) * rr);
        }

        private static double StationRadius(NearStation st) => st.IsCarrier ? 0.55 : st.IsSettlement ? 0.6 : 0.8;

        private static OrreryKind StationKind(NearStation st) => st.IsCarrier ? OrreryKind.Carrier : st.IsSettlement ? OrreryKind.Settlement : OrreryKind.Station;

        private static double DisplayRadius(OrreryItem it)
        {
            var b = it.Body;
            switch (it.Kind)
            {
                case OrreryKind.Barycentre:
                    return 0;
                case OrreryKind.Star:
                    var st = b.SubType ?? "";
                    if (st.IndexOf("Black Hole", StringComparison.OrdinalIgnoreCase) >= 0) return 9;
                    if (st.StartsWith("Neutron") || st.StartsWith("White Dwarf")) return 7;
                    return 8 + 7 * Math.Pow(Math.Max(0.05, b.SolarRadius ?? (b.Radius.HasValue ? b.Radius.Value / 695_700 : 1)), 0.35);
                default:
                    var km = b.Radius ?? (it.Kind == OrreryKind.Moon ? 1500 : 6000);
                    return 1.6 + 3.2 * Math.Sqrt(Math.Max(0.01, km / 6371));
            }
        }

        // ------------------------------------------------------------------ orbits

        private static double Deg(double? d) => (d ?? 0) * Math.PI / 180;

        /// <summary>Position on the orbit (AU, true scale) for a mean anomaly offset; y is "up" (orbital normal).</summary>
        private static Vec3 Kepler(LayoutBody b, double meanAnomaly)
        {
            var a = b.SemiMajorAxisAu ?? 0;
            var e = Math.Max(0, Math.Min(0.97, b.Eccentricity ?? 0));
            var E = meanAnomaly;
            for (var k = 0; k < 12; k++)
            {
                var dE = (E - e * Math.Sin(E) - meanAnomaly) / (1 - e * Math.Cos(E));
                E -= dE;
                if (Math.Abs(dE) < 1e-9) break;
            }

            var xp = a * (Math.Cos(E) - e);
            var yp = a * Math.Sqrt(1 - e * e) * Math.Sin(E);
            var m = Mat3.RotZ(Deg(b.AscendingNodeDeg)) * Mat3.RotX(Deg(b.InclinationDeg)) * Mat3.RotZ(Deg(b.ArgPeriapsisDeg));
            var v = m.Apply(new Vec3(xp, yp, 0));
            return new Vec3(v.X, v.Z, v.Y);
        }

        private double MeanAnomalyNow(LayoutBody b)
        {
            var m0 = b.MeanAnomalyDeg.HasValue ? Deg(b.MeanAnomalyDeg) : (BodyTextures.StableHash(b.Name ?? "") % 6283) / 1000.0;
            var p = b.OrbitDays ?? 0;
            if (p <= 0) return m0;
            var dt = (SimTime - (b.MeanAnomalyTime ?? SimTime)).TotalDays;
            return m0 + 2 * Math.PI * (dt / p % 1.0);
        }

        /// <summary>True offset (AU) → display offset: direction kept, distance compressed, clear of the parent's sphere.</summary>
        private static Vec3 Compress(Vec3 au, double parentRadius)
        {
            var d = au.Length;
            if (d < 1e-12) return new Vec3(0, 0, 0);
            return au * ((parentRadius * 1.25 + OrbitScale * Math.Pow(d, Compression)) / d);
        }

        /// <summary>How far children start from a body's centre: past its sphere and its rings.</summary>
        private static double Clearance(OrreryItem p)
        {
            if (p == null) return 0;
            // a barycentre has no sphere: keep its bodies (binary stars, Pluto and Charon…) from overlapping
            if (p.Kind == OrreryKind.Barycentre) return p.Children.Where(c => c.IsBody).Select(c => c.Radius).DefaultIfEmpty(0).Max() * 0.85;
            return p.Radius * (p.Body != null && p.Body.Rings.Any(r => !r.IsBelt) ? 1.75 : 1);
        }

        private Vec3 DisplayOffset(OrreryItem it, double meanAnomaly)
        {
            var b = it.Body;
            if (b?.SemiMajorAxisAu > 0) return Compress(Kepler(b, meanAnomaly), Clearance(it.Parent));
            if (it.Parent == null) return new Vec3(0, 0, 0);
            // no orbit data (e.g. not scanned in detail): use the distance from arrival difference, on a stable bearing
            var ls = Math.Abs((b?.DistanceLs ?? 0) - (it.Parent.DistanceLs ?? 0));
            var au = Math.Max(ls * AuPerLs, it.Kind == OrreryKind.Moon ? 0.002 : 0.05);
            var ang = (BodyTextures.StableHash(it.Name) % 6283) / 1000.0;
            return Compress(new Vec3(Math.Cos(ang) * au, 0, Math.Sin(ang) * au), Clearance(it.Parent));
        }

        private void Recompute()
        {
            var done = new HashSet<OrreryItem>();
            Vec3 Place(OrreryItem it)
            {
                if (done.Contains(it)) return it.Pos;
                done.Add(it);
                var parent = it.Parent != null ? Place(it.Parent) : new Vec3(0, 0, 0);
                if (it.Kind == OrreryKind.Ship) it.Pos = ShipPos(it, parent);
                else if (it.IsStation) it.Pos = parent + StationOffset(it);
                else it.Pos = parent + DisplayOffset(it, it.Body != null ? MeanAnomalyNow(it.Body) : 0);
                return it.Pos;
            }

            foreach (var it in Items) Place(it);
            if (Focused != null && tweenTo < 0) target = Focused.Pos;
        }

        private Vec3 StationOffset(OrreryItem s)
        {
            var p = s.Parent;
            if (p == null) return new Vec3(0, 0, 0);
            var golden = 2.39996323;
            var spin = (SimTime - DateTime.UtcNow.Date).TotalDays * 2 * Math.PI / 0.3;
            if (s.Kind == OrreryKind.Carrier || p.Body == null || (!s.NearBody && !p.Body.Stations.Contains(s.Station)))
            {
                // unassigned (carriers, megaships…): around the main star at their distance from arrival
                var au = Math.Max(0.02, (s.Station.DistanceLs ?? 10) * AuPerLs);
                var a = s.Index * golden;
                return Compress(new Vec3(Math.Cos(a) * au, 0.03 * au * Math.Sin(a * 3), Math.Sin(a) * au), p.Radius);
            }

            if (s.Kind == OrreryKind.Settlement)
            {
                // on the surface, at a stable spot (the data has no coordinates)
                var h = BodyTextures.StableHash(s.Name);
                var lat = ((h % 1000) / 1000.0 - 0.5) * 2.2;
                var lon = (h / 1000 % 6283) / 1000.0;
                var r = p.Radius * 1.02;
                var local = new Vec3(Math.Cos(lat) * Math.Cos(lon) * r, Math.Sin(lat) * r, Math.Cos(lat) * Math.Sin(lon) * r);
                return BodyFrame(p.Body).Apply(local);
            }

            var ang = s.Index * golden + spin * 0.02;
            var rr = Clearance(p) * 1.15 + p.Radius * 0.4 + 1.5;
            return new Vec3(Math.Cos(ang) * rr, Math.Sin(s.Index * 1.3) * p.Radius * 0.15, Math.Sin(ang) * rr);
        }

        private double BodySpin(LayoutBody b)
        {
            var days = b?.RotationDays ?? 0;
            if (Math.Abs(days) < 1e-6) return 0;
            return (SimTime - new DateTime(2020, 1, 1)).TotalDays / days % 1.0 * 2 * Math.PI;
        }

        /// <summary>Body orientation: axial tilt, then spin about its axis.</summary>
        private Mat3 BodyFrame(LayoutBody b) => Mat3.RotX(b?.AxialTiltRad ?? 0) * Mat3.RotY(-BodySpin(b));

        // ------------------------------------------------------------------ camera

        private Vec3 ToCam(Vec3 world)
        {
            var v = camRot.Apply(world - target);
            return new Vec3(v.X, -v.Y, v.Z + dist);
        }

        private Point Project(Vec3 cam) => new Point(cx0 + focal * cam.X / cam.Z, cy0 + focal * cam.Y / cam.Z);

        private double Extent(IEnumerable<OrreryItem> items, Vec3 around) =>
            items.Where(i => Filter(i)).Select(i => (i.Pos - around).Length + i.Radius).DefaultIfEmpty(50).Max();

        public void FitAll()
        {
            Focused = null;
            var ext = Math.Max(30, Extent(Items.Where(i => i.IsBody), new Vec3(0, 0, 0)));
            TweenTo(new Vec3(0, 0, 0), ext / Math.Tan(fov / 2) * 1.05);
        }

        public void FocusOn(OrreryItem it)
        {
            if (it == null) return;
            // a settlement flies to its body; stations and carriers to themselves, close enough to see the model
            var body = it.Kind == OrreryKind.Settlement ? it.Parent : it;
            Focused = body;
            var ext = body.IsSmall ? body.Radius * (body.Kind == OrreryKind.Ship ? 6 : 2.6) : FocusExtents()[body];
            // look at it from the lit side
            if (body.IsSmall && body.Parent != null && body.Parent.IsBody && body.Parent.Kind != OrreryKind.Star)
            {
                // a station: from its outer side, with its planet as the backdrop
                var l = body.Pos - body.Parent.Pos;
                if (Math.Abs(l.X) + Math.Abs(l.Z) > 1e-6) yawGoal = Math.Atan2(l.X, -l.Z) + 0.45;
            }
            else if (body.Kind != OrreryKind.Star)
            {
                var light = LightFor(body);
                if (light != null)
                {
                    var l = light.Pos - body.Pos;
                    if (Math.Abs(l.X) + Math.Abs(l.Z) > 1e-6) yawGoal = Math.Atan2(l.X, -l.Z) + 1.05;
                }
            }

            TweenTo(body.Pos, ext / Math.Tan(fov / 2) * 1.1);
            Select(it);
        }

        /// <summary>
        /// For each body: the radius that frames it with everything orbiting it (moons, their moons), as used by
        /// "fly to". Ignores the view filters' effect on visibility so it doesn't depend on the last frame.
        /// </summary>
        private Dictionary<OrreryItem, double> FocusExtents()
        {
            var ext = new Dictionary<OrreryItem, double>();
            foreach (var it in Items)
                if (it.IsBody || it.Kind == OrreryKind.Barycentre) ext[it] = 0;
            foreach (var it in Items)
            {
                if (!it.IsBody || !Filter(it)) continue;
                for (var p = it.Parent; p != null; p = p.Parent)
                    if (ext.TryGetValue(p, out var e)) ext[p] = Math.Max(e, (it.Pos - p.Pos).Length + it.Radius);
            }

            foreach (var k in ext.Keys.ToList())
                ext[k] = Math.Max(Math.Max(k.Radius * 3.2, ext[k] * 1.05), 8);
            return ext;
        }

        /// <summary>
        /// What the view is isolated to: the focused body, or (zoomed in by hand) the tightest body whose
        /// neighbourhood the camera is framing. A planet in a binary pair brings its partner along.
        /// </summary>
        private OrreryItem FindIsolation()
        {
            if (!Isolate || Layout == null || Items.Count == 0) return null;
            var ext = FocusExtents();
            OrreryItem subject = null;
            if (Focused != null)
            {
                subject = Focused;
                while (subject != null && !subject.IsBody) subject = subject.Parent;   // station / ship → its body
            }
            else
            {
                var tanH = Math.Tan(fov / 2);
                var best = double.MaxValue;
                foreach (var it in Items)
                {
                    if (!it.IsBody || !Filter(it)) continue;
                    var e = ext[it];
                    if ((target - it.Pos).Length > e || dist > e / tanH * 2.2 || e >= best) continue;
                    best = e;
                    subject = it;
                }
            }

            if (subject == null) return null;
            var bary = subject.Parent;
            if (subject.Kind != OrreryKind.Star && bary?.Kind == OrreryKind.Barycentre &&
                bary.Children.Count(c => c.IsBody) >= 2 && bary.Children.All(c => c.IsBody && c.Kind != OrreryKind.Star || c.IsSmall))
                subject = bary;
            // isolating to a body that holds the whole system changes nothing: say so by returning null
            var outside = Items.Any(i => i.IsBody && i != subject && !IsDescendant(i, subject));
            return outside ? subject : null;
        }

        private static bool InView(OrreryItem it, OrreryItem root) => root == null || it == root || IsDescendant(it, root);

        private static bool IsDescendant(OrreryItem it, OrreryItem of)
        {
            for (var p = it.Parent; p != null; p = p.Parent)
                if (p == of) return true;
            return false;
        }

        private double? yawGoal;
        private double yawFrom;

        private void TweenTo(Vec3 t, double d)
        {
            yawFrom = yaw;
            if (yawGoal.HasValue)
            {
                // shortest way round
                var g = yawGoal.Value;
                while (g - yaw > Math.PI) g -= 2 * Math.PI;
                while (g - yaw < -Math.PI) g += 2 * Math.PI;
                yawGoal = g;
            }

            tweenTargetFrom = target;
            tweenFrom = dist;
            tweenTo = Math.Max(0.5, d);
            tweenT = 0;
            pendingTarget = t;
            EnsureTimer();
            InvalidateVisual();
        }

        private Vec3 pendingTarget;

        public void Select(OrreryItem it)
        {
            Selected = it;
            SelectionChanged?.Invoke(it);
            InvalidateVisual();
        }

        public void ResetTime()
        {
            SimTime = DateTime.UtcNow;
            Recompute();
            TimeChanged?.Invoke();
            InvalidateVisual();
        }

        public void SetSpeed(double daysPerSecond)
        {
            DaysPerSecond = daysPerSecond;
            lastTick = DateTime.UtcNow;
            EnsureTimer();
        }

        private void EnsureTimer()
        {
            if (!timer.IsEnabled)
            {
                lastTick = DateTime.UtcNow;
                timer.Start();
            }
        }

        private void Tick()
        {
            var now = DateTime.UtcNow;
            var dt = (now - lastTick).TotalSeconds;
            lastTick = now;
            var busy = false;
            if (DaysPerSecond != 0)
            {
                SimTime = SimTime.AddDays(DaysPerSecond * dt);
                Recompute();
                TimeChanged?.Invoke();
                busy = true;
            }

            if (tweenTo > 0)
            {
                tweenT = Math.Min(1, tweenT + dt / 0.45);
                var k = 1 - Math.Pow(1 - tweenT, 3);
                var goal = Focused?.Pos ?? pendingTarget;
                target = tweenTargetFrom + (goal - tweenTargetFrom) * k;
                dist = tweenFrom * Math.Pow(tweenTo / tweenFrom, k);
                if (yawGoal.HasValue) yaw = yawFrom + (yawGoal.Value - yawFrom) * k;
                if (tweenT >= 1)
                {
                    tweenTo = -1;
                    yawGoal = null;
                }
                busy = true;
            }
            else if (Focused != null) target = Focused.Pos;

            if (busy) InvalidateVisual();
            else
            {
                timer.Stop();
                InvalidateVisual();
            }
        }

        // ------------------------------------------------------------------ input

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var pt = e.GetCurrentPoint(this);
            dragFrom = last = pt.Position;
            dragged = false;
            // left drag = move the map, right (or middle, or Shift + left) drag = rotate
            leftClick = pt.Properties.IsLeftButtonPressed;
            panning = leftClick && (e.KeyModifiers & KeyModifiers.Shift) == 0;
            e.Pointer.Capture(this);
            Focus();
            if (e.ClickCount == 2 && pt.Properties.IsLeftButtonPressed)
            {
                var hit = HitTest(pt.Position);
                if (hit != null) FocusOn(hit);
                else FitAll();
                dragFrom = null;
            }

            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            var p = e.GetPosition(this);
            if (dragFrom.HasValue)
            {
                var d = p - last;
                if (Math.Abs(p.X - dragFrom.Value.X) + Math.Abs(p.Y - dragFrom.Value.Y) > 3) dragged = true;
                if (dragged)
                {
                    if (panning)
                    {
                        // move the target in the camera plane
                        var k = dist / focal * renderScale;
                        var inv = camRot.T;
                        var right = inv.Apply(new Vec3(1, 0, 0));
                        var up = inv.Apply(new Vec3(0, 1, 0));
                        target = target - right * (d.X * k) + up * (d.Y * k);
                        Focused = null;
                        tweenTo = -1;
                    }
                    else
                    {
                        yawGoal = null;
                        yaw += d.X * 0.008;
                        pitch = Math.Max(-1.52, Math.Min(1.52, pitch + d.Y * 0.008));
                    }

                    InvalidateVisual();
                }

                last = p;
                return;
            }

            var h = HitTest(p);
            if (h != hover)
            {
                hover = h;
                Cursor = h != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
                InvalidateVisual();
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (dragFrom.HasValue && !dragged && leftClick)
            {
                var hit = HitTest(e.GetPosition(this));
                if (hit != null) Select(hit);
            }

            dragFrom = null;
            e.Pointer.Capture(null);
            InvalidateVisual();
        }

        private bool leftClick;

        /// <summary>Zooms towards what is under the pointer (a body there, else the point at the target's depth).</summary>
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            tweenTo = -1;
            yawGoal = null;
            var p = e.GetPosition(this);
            var f = Math.Pow(1.2, -e.Delta.Y);
            var minDist = MinDistance();
            var newDist = Math.Max(minDist, Math.Min(2e6, dist * f));
            f = newDist / dist;
            if (focal > 0 && Math.Abs(f - 1) > 1e-9)
            {
                var hit = HitTest(p);
                Vec3 under;
                if (hit != null && hit.IsBody) under = hit.Pos;
                else
                {
                    var k = dist / focal * renderScale;
                    var inv = camRot.T;
                    var right = inv.Apply(new Vec3(1, 0, 0));
                    var up = inv.Apply(new Vec3(0, 1, 0));
                    under = target + right * ((p.X - Bounds.Width / 2) * k) - up * ((p.Y - Bounds.Height / 2) * k);
                }

                // keep the point under the pointer where it is on screen
                if (Focused != null && hit != Focused) Focused = null;
                target = under + (target - under) * f;
                dist = newDist;
            }

            InvalidateVisual();
            e.Handled = true;
        }

        /// <summary>How close the camera may get: just above the surface of the nearest body.</summary>
        private double MinDistance()
        {
            var nearest = 0.3;
            foreach (var it in Items)
            {
                if (!it.IsBody || !it.Visible) continue;
                var d = (it.Pos - target).Length;
                if (d < it.Radius * 1.05) nearest = Math.Max(nearest, it.Radius * 1.08 - d);
            }

            return nearest;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Left:
                    yaw -= 0.08;
                    break;
                case Key.Right:
                    yaw += 0.08;
                    break;
                case Key.Up:
                    pitch = Math.Min(1.52, pitch + 0.06);
                    break;
                case Key.Down:
                    pitch = Math.Max(-1.52, pitch - 0.06);
                    break;
                case Key.Add:
                case Key.OemPlus:
                    dist /= 1.25;
                    break;
                case Key.Subtract:
                case Key.OemMinus:
                    dist *= 1.25;
                    break;
                case Key.Home:
                    FitAll();
                    break;
                case Key.Enter:
                    if (Selected != null) FocusOn(Selected);
                    break;
                default:
                    return;
            }

            InvalidateVisual();
            e.Handled = true;
        }

        private OrreryItem HitTest(Point p)
        {
            OrreryItem best = null;
            var bestD = double.MaxValue;
            foreach (var it in Items)
            {
                if (!it.OnScreen || !it.Visible || it.Kind == OrreryKind.Barycentre) continue;
                var r = Math.Max(it.ScreenRadius, it.IsSmall ? 6 : 7);
                var dx = it.Screen.X - p.X;
                var dy = it.Screen.Y - p.Y;
                var d = Math.Sqrt(dx * dx + dy * dy);
                if (d > r + 3) continue;
                var score = d - r + it.Cam.Z * 1e-6 + (it.Kind == OrreryKind.Ship ? -4 : it.IsStation ? -2 : 0);
                if (score < bestD)
                {
                    bestD = score;
                    best = it;
                }
            }

            return best;
        }

        // ------------------------------------------------------------------ rendering

        private static Vec3[] MakeStarfield()
        {
            var r = new Random(4242);
            var list = new Vec3[1400];
            for (var i = 0; i < list.Length; i++)
            {
                var u = r.NextDouble() * 2 - 1;
                var a = r.NextDouble() * Math.PI * 2;
                var s = Math.Sqrt(1 - u * u);
                list[i] = new Vec3(s * Math.Cos(a), u, s * Math.Sin(a)) * (0.25 + 0.75 * Math.Pow(r.NextDouble(), 3));
            }

            return list;
        }

        private void EnsureBuffers()
        {
            // lighter while dragging / animating, full resolution once it settles
            var busy = dragFrom.HasValue && dragged || timer.IsEnabled;
            var scaling = Math.Min(1.25, (VisualRoot as TopLevel)?.RenderScaling ?? 1) * (busy ? 0.7 : 1);
            renderScale = scaling;
            var w = Math.Max(1, (int)(Bounds.Width * scaling));
            var h = Math.Max(1, (int)(Bounds.Height * scaling));
            if (bmp != null && w == bw && h == bh) return;
            bmp?.Dispose();
            bw = w;
            bh = h;
            bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            px = new uint[w * h];
            zb = new float[w * h];
        }

        public override void Render(DrawingContext ctx)
        {
            if (Bounds.Width < 2 || Bounds.Height < 2) return;
            EnsureBuffers();
            camRot = Mat3.RotX(pitch) * Mat3.RotY(yaw);
            focal = bh / 2.0 / Math.Tan(fov / 2);
            cx0 = bw / 2.0;
            cy0 = bh / 2.0;

            IsolatedTo = FindIsolation();
            foreach (var it in Items)
            {
                it.Visible = it.Kind != OrreryKind.Barycentre && Filter(it) && InView(it, IsolatedTo);
                it.Cam = ToCam(it.Pos);
                it.OnScreen = it.Cam.Z > 0.05;
                if (it.OnScreen)
                {
                    var s = Project(it.Cam);
                    it.Screen = new Point(s.X / renderScale, s.Y / renderScale);
                    it.ScreenRadius = focal * it.Radius / it.Cam.Z / renderScale;
                    it.OnScreen = s.X > -200 && s.Y > -200 && s.X < bw + 200 && s.Y < bh + 200 || it.ScreenRadius > 50;
                }
            }

            Background();
            var bodies = Items.Where(i => i.Visible && i.IsBody && i.Cam.Length > i.Radius * 1.001).OrderByDescending(i => i.Cam.Z).ToList();
            foreach (var b in bodies) Sphere(b);
            foreach (var b in bodies.Where(b => b.Body.Rings.Any(r => !r.IsBelt))) Rings(b);
            if (ShowOrbits)
            {
                // not the isolated body's own orbit: its parent is hidden and the huge arc would just cut through the view
                foreach (var it in Items.Where(i => i.Visible && i.IsBody && i.Parent != null && i.Body.SemiMajorAxisAu > 0 && i != IsolatedTo)) Orbit(it);
            }

            foreach (var s in Items.Where(i => i.IsSmall).OrderByDescending(i => i.Cam.Z))
            {
                s.MeshDrawn = false;
                if (s.Visible && s.Kind != OrreryKind.Settlement && s.Cam.Z > 0.05) DrawModel(s);
            }

            foreach (var b in bodies.Where(b => b.Kind == OrreryKind.Star)) Glow(b);

            using (var fb = bmp.Lock())
            {
                for (var row = 0; row < bh; row++) Marshal.Copy((int[])(object)px, row * bw, fb.Address + row * fb.RowBytes, bw);
            }

            ctx.DrawImage(bmp, new Rect(0, 0, bw, bh), new Rect(0, 0, Bounds.Width, Bounds.Height));
            Overlay(ctx);
        }

        private void Background()
        {
            for (var y = 0; y < bh; y++)
            {
                var t = y / (double)bh;
                var c = 0xFF000000u | ((uint)(5 + 6 * t) << 16) | ((uint)(7 + 5 * t) << 8) | (uint)(14 + 8 * t);
                var row = y * bw;
                for (var x = 0; x < bw; x++) px[row + x] = c;
            }

            Array.Fill(zb, float.MaxValue);
            foreach (var s in starfield)
            {
                var v = camRot.Apply(s.Norm());
                if (v.Z <= 0.05) continue;
                var sx = (int)(cx0 + focal * v.X / v.Z);
                var sy = (int)(cy0 - focal * v.Y / v.Z);
                if (sx < 0 || sy < 0 || sx >= bw || sy >= bh) continue;
                var b = (uint)(60 + 195 * s.Length);
                px[sy * bw + sx] = 0xFF000000u | (b << 16) | (b << 8) | Math.Min(255u, b + 20);
            }

        }

        private static uint Blend(uint dst, double r, double g, double b, double a)
        {
            var dr = (dst >> 16) & 255;
            var dg = (dst >> 8) & 255;
            var db = dst & 255;
            uint Q(double v) => (uint)(v <= 0 ? 0 : v >= 255 ? 255 : v);
            return 0xFF000000u | (Q(dr + (r * 255 - dr) * a) << 16) | (Q(dg + (g * 255 - dg) * a) << 8) | Q(db + (b * 255 - db) * a);
        }

        private static uint Add(uint dst, double r, double g, double b)
        {
            uint Q(double v) => (uint)(v <= 0 ? 0 : v >= 255 ? 255 : v);
            return 0xFF000000u | (Q(((dst >> 16) & 255) + r * 255) << 16) | (Q(((dst >> 8) & 255) + g * 255) << 8) | Q((dst & 255) + b * 255);
        }

        /// <summary>The light for a body: its nearest star ancestor, else the main star.</summary>
        private OrreryItem LightFor(OrreryItem it)
        {
            for (var p = it.Parent; p != null; p = p.Parent)
            {
                if (p.Kind == OrreryKind.Star) return p;
                if (p.Kind == OrreryKind.Barycentre)
                {
                    var star = p.Children.FirstOrDefault(c => c.Kind == OrreryKind.Star);
                    if (star != null) return star;
                }
            }

            return Items.FirstOrDefault(i => i.Body?.MainStar == true) ?? Items.FirstOrDefault(i => i.Kind == OrreryKind.Star);
        }

        private void Sphere(OrreryItem it)
        {
            var c = it.Cam;
            var R = it.Radius;
            var sc = Project(c);
            // very close (centre near or behind the screen plane): scan the whole screen, the ray test does the rest
            var near = c.Z <= R * 1.05;
            var sr = near ? double.MaxValue : focal * R / Math.Sqrt(Math.Max(1e-6, c.Z * c.Z - R * R)) + 1;
            if (sr < 0.6)
            {
                Dot(sc, it);
                return;
            }

            int x0 = near ? 0 : Math.Max(0, (int)(sc.X - sr)), x1 = near ? bw - 1 : Math.Min(bw - 1, (int)(sc.X + sr) + 1);
            int y0 = near ? 0 : Math.Max(0, (int)(sc.Y - sr)), y1 = near ? bh - 1 : Math.Min(bh - 1, (int)(sc.Y + sr) + 1);
            if (x0 > x1 || y0 > y1) return;
            // close up: a 4× sharper texture (made in the background) and smooth sampling
            var tex = sr > 160 ? BodyTextures.Detailed(it.Body, () => Avalonia.Threading.Dispatcher.UIThread.Post(InvalidateVisual)) : BodyTextures.For(it.Body);
            var smooth = sr > 90;
            // camera → body: undo the y flip, the camera rotation, then the body's tilt and spin
            var toBody = BodyFrame(it.Body).T * camRot.T * FlipY;
            var star = it.Kind == OrreryKind.Star;
            var st = it.Body.SubType ?? "";
            var blackHole = star && st.IndexOf("Black Hole", StringComparison.OrdinalIgnoreCase) >= 0;
            var lightItem = star ? null : LightFor(it);
            var L = lightItem != null ? (lightItem.Cam - c).Norm() : new Vec3(-0.4, -0.5, -0.75).Norm();
            var atmo = BodyTextures.AtmosphereColor(it.Body);
            var cc = c.Dot(c) - R * R;
            System.Threading.Tasks.Parallel.For(y0, y1 + 1, y =>
            {
                var dy = (y + 0.5 - cy0) / focal;
                for (var x = x0; x <= x1; x++)
                {
                    var dx = (x + 0.5 - cx0) / focal;
                    var dd = dx * dx + dy * dy + 1;
                    var dc = dx * c.X + dy * c.Y + c.Z;
                    var disc = dc * dc - dd * cc;
                    if (disc < 0) continue;
                    var t = (dc - Math.Sqrt(disc)) / dd;
                    var z = (float)t;
                    var i = y * bw + x;
                    if (z >= zb[i]) continue;
                    var hit = new Vec3(dx * t, dy * t, t);
                    var n = (hit - c) * (1 / R);
                    // soft edge
                    var edge = Math.Min(1, Math.Sqrt(disc) / dd * focal / R * 0.5);
                    var mu = -(n.Dot(hit)) / hit.Length;
                    if (blackHole)
                    {
                        zb[i] = z;
                        px[i] = 0xFF000000u;
                        continue;
                    }

                    var nb = toBody.Apply(n);
                    var lon = Math.Atan2(nb.Z, nb.X);
                    var lat = Math.Asin(Math.Max(-1, Math.Min(1, nb.Y)));
                    var texel = smooth ? tex.SampleSmooth(lon / (2 * Math.PI) + 0.5, 0.5 - lat / Math.PI) : tex.Sample(lon / (2 * Math.PI) + 0.5, 0.5 - lat / Math.PI);
                    var r = ((texel >> 16) & 255) / 255.0;
                    var g = ((texel >> 8) & 255) / 255.0;
                    var b = (texel & 255) / 255.0;
                    double shade;
                    if (star) shade = 0.62 + 0.5 * Math.Pow(Math.Max(0, mu), 0.5);
                    else
                    {
                        var diff = Math.Max(0, n.Dot(L));
                        shade = 0.13 + 0.87 * Math.Pow(diff, 0.85);
                    }

                    r *= shade;
                    g *= shade;
                    b *= shade;
                    if (atmo.HasValue)
                    {
                        var rim = Math.Pow(1 - Math.Max(0, mu), 3) * (0.25 + 0.75 * Math.Max(0, n.Dot(L) + 0.35));
                        r += atmo.Value.r * rim * 0.9;
                        g += atmo.Value.g * rim * 0.9;
                        b += atmo.Value.b * rim * 0.9;
                    }

                    zb[i] = z;
                    px[i] = edge >= 1 ? Blend(0, r, g, b, 1) : Blend(px[i], r, g, b, edge);
                }
            });
        }

        /// <summary>A station / carrier as a small lit 3D model (when it is at least a few pixels big).</summary>
        private void DrawModel(OrreryItem it)
        {
            var size = focal * it.Radius / it.Cam.Z;
            if (size < 5) return;
            var mesh = it.Kind == OrreryKind.Ship ? StationModels.ShipMesh(it.Ship) : StationModels.For(it.Station);
            var h = BodyTextures.StableHash(it.Name);
            var spin = it.Kind == OrreryKind.Carrier || it.Kind == OrreryKind.Ship ? (h % 628) / 100.0 : (SimTime - new DateTime(2020, 1, 1)).TotalMinutes / 6 % 1.0 * 2 * Math.PI + h % 7;
            var model = Mat3.RotY(spin) * Mat3.RotX(it.Kind == OrreryKind.Carrier || it.Kind == OrreryKind.Ship ? 0 : ((h >> 4) % 100 - 50) / 300.0);
            var toCam = FlipY * camRot;
            var light = LightFor(it);
            var L = light != null ? (light.Cam - it.Cam).Norm() : new Vec3(0, 0, -1);
            var drew = false;
            foreach (var t in mesh.Tris)
            {
                var a = it.Cam + toCam.Apply(model.Apply(t.a) * it.Radius);
                var b = it.Cam + toCam.Apply(model.Apply(t.b) * it.Radius);
                var c = it.Cam + toCam.Apply(model.Apply(t.c) * it.Radius);
                if (a.Z < 0.05 || b.Z < 0.05 || c.Z < 0.05) continue;
                var n = Cross(b - a, c - a).Norm();
                if (n.Dot(a) > 0) n = n * -1; // two-sided: face the camera
                var shade = t.glow ? 1.15 : 0.3 + 0.66 * Math.Max(0, n.Dot(L)) + 0.2 * Math.Abs(n.Dot(a.Norm())); // sun + a little fill from the viewer
                drew |= Raster(a, b, c, t.rgb, shade);
            }

            it.MeshDrawn = drew;
        }

        private static Vec3 Cross(Vec3 u, Vec3 v) => new Vec3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X);

        private bool Raster(Vec3 a, Vec3 b, Vec3 c, uint rgb, double shade)
        {
            var pa = Project(a);
            var pb = Project(b);
            var pc = Project(c);
            var minX = Math.Max(0, (int)Math.Floor(Math.Min(pa.X, Math.Min(pb.X, pc.X))));
            var maxX = Math.Min(bw - 1, (int)Math.Ceiling(Math.Max(pa.X, Math.Max(pb.X, pc.X))));
            var minY = Math.Max(0, (int)Math.Floor(Math.Min(pa.Y, Math.Min(pb.Y, pc.Y))));
            var maxY = Math.Min(bh - 1, (int)Math.Ceiling(Math.Max(pa.Y, Math.Max(pb.Y, pc.Y))));
            if (minX > maxX || minY > maxY) return false;
            var area = (pb.X - pa.X) * (pc.Y - pa.Y) - (pb.Y - pa.Y) * (pc.X - pa.X);
            if (Math.Abs(area) < 1e-9) return false;
            var r = ((rgb >> 16) & 255) / 255.0 * shade;
            var g = ((rgb >> 8) & 255) / 255.0 * shade;
            var bl = (rgb & 255) / 255.0 * shade;
            var col = Blend(0, r, g, bl, 1);
            var any = false;
            for (var y = minY; y <= maxY; y++)
            {
                var py = y + 0.5;
                for (var x = minX; x <= maxX; x++)
                {
                    var px0 = x + 0.5;
                    var w0 = ((pb.X - px0) * (pc.Y - py) - (pb.Y - py) * (pc.X - px0)) / area;
                    var w1 = ((pc.X - px0) * (pa.Y - py) - (pc.Y - py) * (pa.X - px0)) / area;
                    var w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    var z = (float)(w0 * a.Z + w1 * b.Z + w2 * c.Z);
                    var i = y * bw + x;
                    if (z >= zb[i]) continue;
                    zb[i] = z;
                    px[i] = col;
                    any = true;
                }
            }

            return any;
        }

        private static readonly Mat3 FlipY = new Mat3 { A = 1, E = -1, I = 1 };

        /// <summary>Bodies too small to draw: a dot in their colour.</summary>
        private void Dot(Point sc, OrreryItem it)
        {
            var x = (int)sc.X;
            var y = (int)sc.Y;
            if (x < 0 || y < 0 || x >= bw || y >= bh) return;
            var col = SystemTree.BodyColor(it.Body);
            var i = y * bw + x;
            if (it.Cam.Z >= zb[i]) return;
            px[i] = 0xFF000000u | ((uint)col.R << 16) | ((uint)col.G << 8) | col.B;
        }

        private void Rings(OrreryItem it)
        {
            var c = it.Cam;
            var R = it.Radius;
            var axis = (FlipY * camRot * BodyFrame(it.Body)).Apply(new Vec3(0, 1, 0)).Norm();
            var rings = it.Body.Rings.Where(r => !r.IsBelt).ToList();
            var inner = R * 1.25;
            var outer = R * (rings.Count > 1 ? 1.7 : 1.55);
            var sc = Project(c);
            var sr = focal * outer / Math.Max(0.5, c.Z - outer) + 2;
            int x0 = Math.Max(0, (int)(sc.X - sr)), x1 = Math.Min(bw - 1, (int)(sc.X + sr) + 1);
            int y0 = Math.Max(0, (int)(sc.Y - sr)), y1 = Math.Min(bh - 1, (int)(sc.Y + sr) + 1);
            if (c.Z - outer < 0.5)
            {
                x0 = 0;
                y0 = 0;
                x1 = bw - 1;
                y1 = bh - 1;
            }
            var nc = axis.Dot(c);
            var seed = (int)(BodyTextures.StableHash(it.Name) % 1000);
            var lightItem = LightFor(it);
            var L = lightItem != null ? (lightItem.Cam - c).Norm() : new Vec3(0, 0, -1);
            var lit = 0.35 + 0.65 * Math.Abs(axis.Dot(L));
            System.Threading.Tasks.Parallel.For(y0, y1 + 1, y =>
            {
                var dy = (y + 0.5 - cy0) / focal;
                for (var x = x0; x <= x1; x++)
                {
                    var dx = (x + 0.5 - cx0) / focal;
                    var dn = axis.X * dx + axis.Y * dy + axis.Z;
                    if (Math.Abs(dn) < 1e-9) continue;
                    var t = nc / dn;
                    if (t <= 0) continue;
                    var hit = new Vec3(dx * t, dy * t, t);
                    var rr = (hit - c).Length;
                    if (rr < inner || rr > outer) continue;
                    var i = y * bw + x;
                    if (t >= zb[i]) continue;
                    var f = (rr - inner) / (outer - inner);
                    var band = rings.Count > 1 ? Math.Min(rings.Count - 1, (int)(f * rings.Count)) : 0;
                    var (cr, cg, cb) = BodyTextures.RingColor(rings[band].Type);
                    var stripes = 0.65 + 0.35 * Math.Sin(f * 90 + seed) * Math.Sin(f * 23 + seed * 0.3);
                    var gap = rings.Count > 1 && Math.Abs(f * rings.Count - Math.Round(f * rings.Count)) < 0.03 && f > 0.05 && f < 0.95 ? 0.15 : 1;
                    var a = 0.75 * stripes * gap * (f < 0.06 ? f / 0.06 : f > 0.94 ? (1 - f) / 0.06 : 1);
                    px[i] = Blend(px[i], cr / 255.0 * lit, cg / 255.0 * lit, cb / 255.0 * lit, a);
                }
            });
        }

        private void Orbit(OrreryItem it)
        {
            var parent = it.Parent;
            if (parent == null) return;
            var sel = it == Selected || it == Focused || it == hover;
            var col = it.Kind == OrreryKind.Star ? (1.0, 0.85, 0.5) : it.Kind == OrreryKind.Moon ? (0.55, 0.65, 0.8) : (0.5, 0.75, 1.0);
            var alpha = sel ? 0.85 : it.Kind == OrreryKind.Moon ? 0.25 : 0.4;
            var clear = Clearance(parent);
            Vec3 At(double m) => parent.Pos + Compress(Kepler(it.Body, m), clear);
            // leave a gap where the body itself sits
            bool Gap(Vec3 w) => (w - it.Pos).Length < it.Radius * 1.6;

            // split a step of the orbit until it is short on screen, so it stays a smooth curve up close
            void Seg(double m0, Vec3 w0, double m1, Vec3 w1, int depth)
            {
                var g0 = Gap(w0);
                var g1 = Gap(w1);
                var a = ToCam(w0);
                var b = ToCam(w1);
                var split = depth < 8 && (g0 != g1 || a.Z < 0.05 != b.Z < 0.05 ||
                                          a.Z >= 0.05 && b.Z >= 0.05 && (Project(a) - Project(b)) is var d && d.X * d.X + d.Y * d.Y > 16 * 16);
                if (split)
                {
                    var mm = (m0 + m1) / 2;
                    var wm = At(mm);
                    Seg(m0, w0, mm, wm, depth + 1);
                    Seg(mm, wm, m1, w1, depth + 1);
                    return;
                }

                if (!g0 && !g1) Line(a, b, col, alpha);
            }

            const int n = 120;
            var mPrev = 0.0;
            var wPrev = At(0);
            for (var k = 1; k <= n; k++)
            {
                var m = k * 2 * Math.PI / n;
                var w = At(m);
                Seg(mPrev, wPrev, m, w, 0);
                mPrev = m;
                wPrev = w;
            }
        }

        /// <summary>A line in camera space: cut at the near plane and the screen edges, depth-tested with the true (perspective) depth.</summary>
        private void Line(Vec3 a, Vec3 b, (double r, double g, double b) col, double alpha)
        {
            const double near = 0.05;
            if (a.Z < near && b.Z < near) return;
            if (a.Z < near) a = a + (b - a) * ((near - a.Z) / (b.Z - a.Z));
            else if (b.Z < near) b = b + (a - b) * ((near - b.Z) / (a.Z - b.Z));
            var pa = Project(a);
            var pb = Project(b);
            var dx = pb.X - pa.X;
            var dy = pb.Y - pa.Y;
            // clip to the screen (Liang–Barsky) so long segments near the camera aren't dropped
            double t0 = 0, t1 = 1;
            bool Clip(double p, double q)
            {
                if (Math.Abs(p) < 1e-12) return q >= 0;
                var r = q / p;
                if (p < 0)
                {
                    if (r > t1) return false;
                    if (r > t0) t0 = r;
                }
                else
                {
                    if (r < t0) return false;
                    if (r < t1) t1 = r;
                }

                return true;
            }

            if (!Clip(-dx, pa.X) || !Clip(dx, bw - 1 - pa.X) || !Clip(-dy, pa.Y) || !Clip(dy, bh - 1 - pa.Y)) return;
            var steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) * (t1 - t0));
            if (steps <= 0) steps = 1;
            double ia = 1 / a.Z, ib = 1 / b.Z;
            for (var s = 0; s <= steps; s++)
            {
                var t = t0 + (t1 - t0) * s / steps;
                var x = (int)(pa.X + dx * t);
                var y = (int)(pa.Y + dy * t);
                if (x < 0 || y < 0 || x >= bw || y >= bh) continue;
                var z = 1 / (ia + (ib - ia) * t);
                var i = y * bw + x;
                if (z >= zb[i]) continue;
                px[i] = Blend(px[i], col.r, col.g, col.b, alpha);
            }
        }

        private void Glow(OrreryItem it)
        {
            var c = it.Cam;
            var sc = Project(c);
            var sr = focal * it.Radius / c.Z;
            var st = it.Body.SubType ?? "";
            var col = SystemTree.BodyColor(it.Body);
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            var blackHole = st.IndexOf("Black Hole", StringComparison.OrdinalIgnoreCase) >= 0;
            if (blackHole)
            {
                r = 1;
                g = 0.6;
                b = 0.3;
            }

            var reach = Math.Min(Math.Max(sr * 3.2, 14), 520);
            int x0 = Math.Max(0, (int)(sc.X - reach)), x1 = Math.Min(bw - 1, (int)(sc.X + reach));
            int y0 = Math.Max(0, (int)(sc.Y - reach)), y1 = Math.Min(bh - 1, (int)(sc.Y + reach));
            var strength = st.StartsWith("Neutron") || st.StartsWith("White Dwarf") ? 0.9 : 0.55;
            System.Threading.Tasks.Parallel.For(y0, y1 + 1, y =>
            {
                for (var x = x0; x <= x1; x++)
                {
                    var ddx = x + 0.5 - sc.X;
                    var ddy = y + 0.5 - sc.Y;
                    var d = Math.Sqrt(ddx * ddx + ddy * ddy);
                    if (d < sr * 0.98 || d > reach) continue;
                    var i = y * bw + x;
                    if (zb[i] < c.Z - it.Radius) continue;
                    var k = (d - sr) / Math.Max(4, reach - sr);
                    double a;
                    if (blackHole) a = Math.Exp(-Math.Abs(d - sr * 1.6) / Math.Max(1.5, sr * 0.25)) * 0.9;
                    else a = Math.Pow(Math.Max(0, 1 - k), 2.4) * strength;
                    if (a < 0.004) continue;
                    px[i] = Add(px[i], r * a, g * a, b * a);
                }
            });
        }

        // ------------------------------------------------------------------ vector overlay (stations, labels, selection)

        /// <summary>"Fleet carrier", "Squadron carrier", "Coriolis starport"… for the label line above a station's name.</summary>
        public static string StationTypeName(NearStation st)
        {
            var t = st?.Type ?? "";
            if (st != null && st.IsCarrier) return t.IndexOf("Squadron", StringComparison.OrdinalIgnoreCase) >= 0 ? "Squadron carrier" : "Fleet carrier";
            return string.IsNullOrEmpty(t) ? "Station" : char.ToUpper(t[0]) + t.Substring(1).ToLowerInvariant();
        }

        public static readonly IBrush MeBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB4, 0x3C));
        public static readonly IBrush FriendBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xE0, 0x8A));

        public static string ShipKindLine(ShipPosition p) => (p.IsMe ? "Your ship" : p.Mode == "On foot" ? "Friend · on foot" : p.Mode == "SRV" ? "Friend · SRV" : "Friend") +
                                                             (string.IsNullOrEmpty(p.ShipName ?? p.Ship) || p.Mode == "On foot" ? "" : " · " + (p.ShipName ?? p.Ship)) + (p.IsMe ? "" : " · " + p.Source);

        private static IBrush StationBrush(OrreryItem it) => it.Kind == OrreryKind.Ship ? (it.Ship.IsMe ? MeBrush : FriendBrush) : it.Kind == OrreryKind.Carrier ? Look.Purple : it.Kind == OrreryKind.Settlement ? Look.Warn : Look.Info;

        private bool Occluded(OrreryItem it)
        {
            var x = (int)(it.Screen.X * renderScale);
            var y = (int)(it.Screen.Y * renderScale);
            if (x < 0 || y < 0 || x >= bw || y >= bh) return false;
            return zb[y * bw + x] < it.Cam.Z - 0.3;
        }

        /// <summary>A body whose centre is hidden behind another body.</summary>
        private bool BehindSomething(OrreryItem it)
        {
            var x = (int)(it.Screen.X * renderScale);
            var y = (int)(it.Screen.Y * renderScale);
            if (x < 0 || y < 0 || x >= bw || y >= bh) return false;
            return zb[y * bw + x] < it.Cam.Z - it.Radius * 1.1;
        }

        private void Overlay(DrawingContext ctx)
        {
            labelRects.Clear();
            var outline = new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), 1);

            // stations and settlements
            foreach (var s in Items.Where(i => i.IsStation && i.Visible && i.OnScreen && !i.MeshDrawn).OrderByDescending(i => i.Cam.Z))
            {
                if (Occluded(s)) continue;
                var p = s.Screen;
                var brush = StationBrush(s);
                if (s.Kind == OrreryKind.Settlement)
                {
                    var g = new StreamGeometry();
                    using (var gc = g.Open())
                    {
                        gc.BeginFigure(new Point(p.X, p.Y + 1), true);
                        gc.LineTo(new Point(p.X - 3.5, p.Y - 5));
                        gc.LineTo(new Point(p.X + 3.5, p.Y - 5));
                        gc.EndFigure(true);
                    }

                    ctx.DrawGeometry(brush, outline, g);
                }
                else if (s.Kind == OrreryKind.Carrier) ctx.DrawRectangle(brush, outline, new Rect(p.X - 3, p.Y - 3, 6, 6));
                else
                {
                    var g = new StreamGeometry();
                    using (var gc = g.Open())
                    {
                        gc.BeginFigure(new Point(p.X, p.Y - 4.5), true);
                        gc.LineTo(new Point(p.X + 4.5, p.Y));
                        gc.LineTo(new Point(p.X, p.Y + 4.5));
                        gc.LineTo(new Point(p.X - 4.5, p.Y));
                        gc.EndFigure(true);
                    }

                    ctx.DrawGeometry(brush, outline, g);
                }
            }

            // ships: an arrowhead, always on top
            foreach (var s in Items.Where(i => i.Kind == OrreryKind.Ship && i.Visible && i.OnScreen && !i.MeshDrawn))
            {
                var p = s.Screen;
                var g = new StreamGeometry();
                using (var gc = g.Open())
                {
                    gc.BeginFigure(new Point(p.X, p.Y - 7), true);
                    gc.LineTo(new Point(p.X + 5.5, p.Y + 5));
                    gc.LineTo(new Point(p.X, p.Y + 2.5));
                    gc.LineTo(new Point(p.X - 5.5, p.Y + 5));
                    gc.EndFigure(true);
                }

                ctx.DrawEllipse(null, new Pen(StationBrush(s), 1.2), p, 10, 10);
                ctx.DrawGeometry(StationBrush(s), outline, g);
            }

            // selection / hover / focus rings
            void Ring(OrreryItem it, IBrush b, double thick)
            {
                if (it == null || !it.OnScreen || !it.Visible || it.ScreenRadius > 260) return;
                var r = Math.Max(it.ScreenRadius + 5, it.IsSmall ? 8 : 9);
                ctx.DrawEllipse(null, new Pen(b, thick), it.Screen, r, r);
            }

            if (Marked != null)
            {
                var markPen = new Pen(MarkBrush, 1.6, new DashStyle(new double[] { 3, 2 }, 0));
                foreach (var it in Items.Where(i => i.IsBody && i.Visible && i.OnScreen && i.ScreenRadius < 260 && Marked(i)))
                {
                    var r = Math.Max(it.ScreenRadius + 9, 12);
                    ctx.DrawEllipse(null, markPen, it.Screen, r, r);
                    var top = new Point(it.Screen.X, it.Screen.Y - r);
                    var flag = new StreamGeometry();
                    using (var gc = flag.Open())
                    {
                        gc.BeginFigure(new Point(top.X - 4, top.Y - 11), true);
                        gc.LineTo(new Point(top.X + 4, top.Y - 11));
                        gc.LineTo(new Point(top.X + 4, top.Y - 1));
                        gc.LineTo(new Point(top.X, top.Y - 4));
                        gc.LineTo(new Point(top.X - 4, top.Y - 1));
                        gc.EndFigure(true);
                    }

                    ctx.DrawGeometry(MarkBrush, null, flag);
                }
            }

            Ring(hover, new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), 1.2);
            Ring(Selected, Brushes.White, 2);

            // labels: selected and hovered first, then by size
            var candidates = new List<OrreryItem>();
            if (Selected != null) candidates.Add(Selected);
            if (hover != null && hover != Selected) candidates.Add(hover);
            // ships always get their label (yours first)
            candidates.AddRange(Items.Where(i => i.Kind == OrreryKind.Ship && i.Visible && i.OnScreen && i != Selected && i != hover).OrderBy(i => i.Ship.IsMe ? 0 : 1));
            if (LabelMode > 0)
            {
                candidates.AddRange(Items.Where(i => i.Visible && i.OnScreen && i != Selected && i != hover && i.Kind != OrreryKind.Barycentre && i.Kind != OrreryKind.Ship && (!i.IsStation || LabelMode == 2 || i.Kind != OrreryKind.Settlement))
                                         .Where(i => LabelMode == 2 || i.Kind == OrreryKind.Star || i.Kind == OrreryKind.Planet || i.ScreenRadius > 9)
                                         .OrderBy(i => i.Kind == OrreryKind.Star ? 0 : 1).ThenByDescending(i => i.ScreenRadius));
            }

            foreach (var it in candidates)
            {
                if (!it.OnScreen || !it.Visible || (it.IsSmall && !it.MeshDrawn && Occluded(it) && it != Selected) || (it.IsBody && BehindSomething(it) && it != Selected)) continue;
                var name = SystemLayoutParser.ShortName(it.Name, Layout?.Name);
                if (string.IsNullOrEmpty(name)) name = it.Name;
                var ls = it.DistanceLs;
                var sub = it.Ship != null ? it.Ship.Where + (it.Ship.IsMe ? "" : " · " + it.Ship.Age)
                    : ls.HasValue ? (ls.Value < 0.5 ? "0 Ls · arrival star" : $"{ls.Value:N0} Ls") : it.IsStation ? "distance not known" : "";
                var star = StarLetter(it);
                if (star != null) sub = (sub.Length > 0 ? sub + " · " : "") + $"star {star} of this system";
                var kindLine = it.Ship != null ? ShipKindLine(it.Ship) : it.IsStation ? StationTypeName(it.Station) : null;
                var brush = it == Selected ? Brushes.White : it.IsSmall ? StationBrush(it) : new SolidColorBrush(Color.FromArgb(0xE8, 0xE6, 0xEC, 0xF5));
                var t0 = kindLine != null ? Charts.Text(kindLine, 10, StationBrush(it), FontWeight.Medium) : null;
                var t1 = Charts.Text(name, it == Selected ? 13 : 11.5, brush, FontWeight.SemiBold);
                var t2 = Charts.Text(sub, 10.5, new SolidColorBrush(Color.FromArgb(0xC0, 0xB8, 0xC4, 0xD8)));
                var width = Math.Max(t1.Width, Math.Max(t2.Width, t0?.Width ?? 0));
                var height = (t0?.Height ?? 0) + t1.Height + (sub.Length > 0 ? t2.Height : 0);
                // stations and carriers: type, name and distance stacked above the icon; bodies: beside them
                var at = it.IsSmall
                    ? new Point(it.Screen.X - width / 2, it.Screen.Y - Math.Max(it.ScreenRadius, 5) - 8 - height)
                    : new Point(it.Screen.X + Math.Max(it.ScreenRadius, 4) * 0.75 + 6, it.Screen.Y - Math.Max(it.ScreenRadius, 4) * 0.75 - 14);
                var rect = new Rect(at.X - 3, at.Y - 2, width + 8, height + 4);
                var forced = it == Selected || it == hover;
                if (!forced && labelRects.Any(r => r.Intersects(rect))) continue;
                labelRects.Add(rect);
                if (forced || it.IsSmall) ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(forced ? (byte)0xA8 : (byte)0x80, 0x05, 0x06, 0x0B)), null, new RoundedRect(rect, 6));
                else ctx.DrawText(Charts.Text(name, 11.5, new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), FontWeight.SemiBold), new Point(at.X + 1, at.Y + 1));

                var y = at.Y;
                if (t0 != null)
                {
                    ctx.DrawText(t0, new Point(at.X, y));
                    y += t0.Height;
                }

                ctx.DrawText(t1, new Point(at.X, y));
                if (sub.Length > 0) ctx.DrawText(t2, new Point(at.X, y + t1.Height));
            }

            // what the view is isolated to
            if (IsolatedTo != null)
            {
                var what = IsolatedTo.Kind == OrreryKind.Barycentre
                    ? string.Join(" + ", IsolatedTo.Children.Where(c => c.IsBody).Select(c => SystemLayoutParser.ShortName(c.Name, Layout?.Name)))
                    : SystemLayoutParser.ShortName(IsolatedTo.Name, Layout?.Name);
                var alone = !Items.Any(i => i.Visible && i != IsolatedTo && IsDescendant(i, IsolatedTo) && (IsolatedTo.Kind != OrreryKind.Barycentre || !i.IsBody || i.Parent != IsolatedTo));
                var hint = Charts.Text((alone ? $"Showing only {what}" : $"Showing {what} and what orbits it") + "   ·   Home: whole system", 11, new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)));
                var r = new Rect(Bounds.Width / 2 - hint.Width / 2 - 10, 10, hint.Width + 20, hint.Height + 8);
                ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x90, 0x05, 0x06, 0x0B)), null, new RoundedRect(r, 8));
                ctx.DrawText(hint, new Point(r.X + 10, r.Y + 4));
            }

            // time + help
            var light = new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF));
            var when = Charts.Text($"{SimTime.ToLocalTime():d MMM yyyy HH:mm}" + (DaysPerSecond != 0 ? $"   ·   ×{Speed(DaysPerSecond)}" : ""), 11, light);
            ctx.DrawText(when, new Point(14, Bounds.Height - 24));
            var help = Charts.Text("left drag: move   ·   right drag: rotate   ·   wheel: zoom at the pointer   ·   double click: fly to   ·   Home: whole system", 11, new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)));
            ctx.DrawText(help, new Point(Bounds.Width - help.Width - 14, Bounds.Height - 24));
        }

        /// <summary>
        /// A star with its own catalogue name (Shinrarta Dezhra B is "LTT 4550") looks like another system: its letter,
        /// taken from the names of the bodies around it ("B 2", "B 3"), or null when the name already says it.
        /// </summary>
        public string StarLetter(OrreryItem it)
        {
            if (it?.Kind != OrreryKind.Star || Layout?.Name == null) return null;
            if (it.Name.StartsWith(Layout.Name, StringComparison.OrdinalIgnoreCase)) return null;
            return Items.Where(i => i.IsBody && i != it && IsDescendant(i, it))
                        .Select(i => SystemLayoutParser.ShortName(i.Name, Layout.Name).Split(' ')[0])
                        .Where(w => w.Length > 0 && w.Length <= 3 && w.All(c => c >= 'A' && c <= 'Z') && w != it.Name)
                        .GroupBy(w => w).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        }

        public static string Speed(double dps) => Math.Abs(dps) < 1 ? $"{dps * 24:0.#} h/s" : $"{dps:0.#} days/s";
    }
}
