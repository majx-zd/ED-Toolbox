using System.Linq;
using System;
using System.Collections.Generic;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    /// <summary>A small triangle mesh in model units (about −1…1), one colour per triangle.</summary>
    public sealed class Mesh
    {
        public readonly List<(Vec3 a, Vec3 b, Vec3 c, uint rgb, bool glow)> Tris = new List<(Vec3, Vec3, Vec3, uint, bool)>();

        public void Tri(Vec3 a, Vec3 b, Vec3 c, uint rgb, bool glow = false) => Tris.Add((a, b, c, rgb, glow));

        public void Quad(Vec3 a, Vec3 b, Vec3 c, Vec3 d, uint rgb, bool glow = false)
        {
            Tri(a, b, c, rgb, glow);
            Tri(a, c, d, rgb, glow);
        }

        /// <summary>Axis-aligned box: centre and half sizes.</summary>
        public void Box(double cx, double cy, double cz, double hx, double hy, double hz, uint rgb, uint? front = null, bool glow = false)
        {
            Vec3 P(double x, double y, double z) => new Vec3(cx + x * hx, cy + y * hy, cz + z * hz);
            // glow: the front face when it has its own colour, otherwise every face
            var all = glow && front == null;
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), front ?? rgb, glow);   // +z
            Quad(P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), rgb, all);        // -z
            Quad(P(1, -1, 1), P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), rgb, all);            // +x
            Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), rgb, all);        // -x
            Quad(P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1), all ? rgb : Shade(rgb, 1.1), all); // +y
            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), all ? rgb : Shade(rgb, 0.8), all); // -y
        }

        /// <summary>Cylinder along z from z0 to z1.</summary>
        public void Cylinder(double r, double z0, double z1, int seg, uint rgb, double x = 0, double y = 0, bool caps = true)
        {
            for (var i = 0; i < seg; i++)
            {
                double a0 = i * 2 * Math.PI / seg, a1 = (i + 1) * 2 * Math.PI / seg;
                var p0 = new Vec3(x + r * Math.Cos(a0), y + r * Math.Sin(a0), z0);
                var p1 = new Vec3(x + r * Math.Cos(a1), y + r * Math.Sin(a1), z0);
                var q0 = new Vec3(p0.X, p0.Y, z1);
                var q1 = new Vec3(p1.X, p1.Y, z1);
                Quad(p0, p1, q1, q0, i % 2 == 0 ? rgb : Shade(rgb, 0.92));
                if (caps)
                {
                    Tri(new Vec3(x, y, z1), q0, q1, Shade(rgb, 1.08));
                    Tri(new Vec3(x, y, z0), p1, p0, Shade(rgb, 0.85));
                }
            }
        }

        /// <summary>Torus around the y axis.</summary>
        public void Torus(double R, double r, int segU, int segV, uint rgb, uint? alt = null, double y = 0)
        {
            Vec3 P(int u, int v)
            {
                double a = u * 2 * Math.PI / segU, b = v * 2 * Math.PI / segV;
                var rr = R + r * Math.Cos(b);
                return new Vec3(rr * Math.Cos(a), y + r * Math.Sin(b), rr * Math.Sin(a));
            }

            for (var u = 0; u < segU; u++)
            for (var v = 0; v < segV; v++)
                Quad(P(u, v), P(u, v + 1), P(u + 1, v + 1), P(u + 1, v), alt.HasValue && u % 4 == 0 ? alt.Value : rgb);
        }

        /// <summary>UV sphere, optionally squashed and lumpy (asteroids).</summary>
        public void Sphere(double r, int seg, uint rgb, double lump = 0, int seed = 1, double cy = 0)
        {
            var rnd = new Random(seed);
            var bumps = new double[seg + 1, seg * 2 + 1];
            for (var i = 0; i <= seg; i++)
            for (var j = 0; j <= seg * 2; j++)
                bumps[i, j] = 1 + (rnd.NextDouble() - 0.5) * lump;
            for (var i = 0; i <= seg; i++)
            {
                bumps[i, seg * 2] = bumps[i, 0];
                if (i == 0 || i == seg)
                    for (var j = 1; j <= seg * 2; j++) bumps[i, j] = bumps[i, 0];
            }

            Vec3 P(int i, int j)
            {
                double lat = Math.PI / 2 - i * Math.PI / seg, lon = j * Math.PI / seg;
                var k = r * bumps[i, j];
                return new Vec3(k * Math.Cos(lat) * Math.Cos(lon), cy + k * Math.Sin(lat), k * Math.Cos(lat) * Math.Sin(lon));
            }

            for (var i = 0; i < seg; i++)
            for (var j = 0; j < seg * 2; j++)
                Quad(P(i, j), P(i, j + 1), P(i + 1, j + 1), P(i + 1, j), rgb);
        }

        public static uint Shade(uint rgb, double k)
        {
            uint C(int s) => (uint)Math.Max(0, Math.Min(255, ((rgb >> s) & 255) * k));
            return (C(16) << 16) | (C(8) << 8) | C(0);
        }
    }

    /// <summary>
    /// Original low-poly models for stations and carriers, drawn by type: cuboctahedron starports (Coriolis style),
    /// ring stations (Orbis style), spherical ones (Ocellus style), outposts, asteroid bases, megaships, fleet carriers,
    /// construction depots. Generic shapes, not copies of the game's models.
    /// </summary>
    public static class StationModels
    {
        private static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        public static Mesh For(NearStation st)
        {
            var kind = Kind(st);
            lock (cache)
            {
                if (cache.TryGetValue(kind, out var m)) return m;
                m = Build(kind);
                cache[kind] = m;
                return m;
            }
        }

        private static Mesh meShip, friendShip;

        /// <summary>A small generic ship: a wedge hull with a lit canopy and engines, trimmed in your colour or a friend's.</summary>
        public static Mesh ShipMesh(ShipPosition p)
        {
            lock (cache)
            {
                if (p != null && p.IsMe) return meShip ?? (meShip = Ship(0xFFB43C));
                return friendShip ?? (friendShip = Ship(0x4CE08A));
            }
        }

        private static Mesh Ship(uint trim)
        {
            var m = new Mesh();
            Vec3 P(double x, double y, double z) => new Vec3(x, y, z);
            const uint hull = 0xD8DDE4, dark = 0x6A707A;
            // wedge: nose at +z, wide flat rear
            Vec3 nose = P(0, 0.02, 1), rl = P(-0.75, 0, -0.7), rr = P(0.75, 0, -0.7), top = P(0, 0.26, -0.55), bot = P(0, -0.16, -0.6);
            m.Tri(nose, rr, top, hull);
            m.Tri(nose, top, rl, Mesh.Shade(hull, 0.92));
            m.Tri(nose, bot, rr, dark);
            m.Tri(nose, rl, bot, dark);
            m.Quad(rl, top, rr, bot, dark);
            // canopy
            m.Tri(P(0, 0.11, 0.42), P(0.12, 0.13, 0.12), P(-0.12, 0.13, 0.12), 0x7FD0FF, true);
            // trim stripes along the wings
            m.Tri(P(0.5, 0.012, -0.45), P(0.72, 0.004, -0.66), P(0.35, 0.07, -0.55), trim, true);
            m.Tri(P(-0.5, 0.012, -0.45), P(-0.35, 0.07, -0.55), P(-0.72, 0.004, -0.66), trim, true);
            // engines
            m.Box(0.25, 0.02, -0.72, 0.1, 0.06, 0.02, 0x9FD8FF, null, true);
            m.Box(-0.25, 0.02, -0.72, 0.1, 0.06, 0.02, 0x9FD8FF, null, true);
            return m;
        }

        public static string Kind(NearStation st)
        {
            var t = (st?.Type ?? "").ToLowerInvariant();
            if (st != null && st.IsCarrier) return "carrier";
            if (t.Contains("construction")) return "depot";
            if (t.Contains("coriolis")) return "coriolis";
            if (t.Contains("orbis")) return "orbis";
            if (t.Contains("ocellus")) return "ocellus";
            if (t.Contains("asteroid")) return "asteroid";
            if (t.Contains("mega")) return "megaship";
            if (t.Contains("outpost")) return "outpost";
            if (t.Contains("dodec")) return "dodec";
            return "coriolis";
        }

        private const uint Hull = 0xA8ADB5, HullDark = 0x6E737C, Light = 0xFFE7A0, Blue = 0x6FB4FF, Rust = 0x8C6A4E;

        private static Mesh Build(string kind)
        {
            var m = new Mesh();
            switch (kind)
            {
                case "coriolis":
                {
                    var c = new Mesh();
                    Cuboctahedron(c, 0.72, Hull);
                    // inset panels on the triangle faces and a light at each one's middle
                    foreach (var t in c.Tris.ToList())
                    {
                        var mid = (t.a + t.b + t.c) * (1.0 / 3);
                        if (Math.Abs(mid.X) < 0.1 || Math.Abs(mid.Y) < 0.1 || Math.Abs(mid.Z) < 0.1) continue; // square faces
                        Vec3 In(Vec3 v) => (mid + (v - mid) * 0.62) * 1.004;
                        c.Tri(In(t.a), In(t.b), In(t.c), HullDark);
                        Vec3 Dot(Vec3 v) => (mid + (v - mid) * 0.07) * 1.008;
                        c.Tri(Dot(t.a), Dot(t.b), Dot(t.c), Light, true);
                    }

                    // the docking slot: a dark letterbox on the front square face, framed by lights
                    const double f = 0.723;
                    c.Quad(new Vec3(-0.26, -0.08, f), new Vec3(0.26, -0.08, f), new Vec3(0.26, 0.08, f), new Vec3(-0.26, 0.08, f), 0x0B0D11);
                    c.Quad(new Vec3(-0.29, -0.12, f - 0.001), new Vec3(0.29, -0.12, f - 0.001), new Vec3(0.29, -0.09, f - 0.001), new Vec3(-0.29, -0.09, f - 0.001), 0x7CFF9A, true);
                    c.Quad(new Vec3(-0.29, 0.09, f - 0.001), new Vec3(0.29, 0.09, f - 0.001), new Vec3(0.29, 0.12, f - 0.001), new Vec3(-0.29, 0.12, f - 0.001), 0xFF6A5A, true);
                    // tip the slot face up a little so it shows from the usual, slightly raised view
                    m.Tris.AddRange(Rotated(c, 0, -0.6));
                    break;
                }
                case "dodec":
                    m.Sphere(0.9, 5, Hull);
                    m.Quad(new Vec3(-0.3, -0.1, 0.91), new Vec3(0.3, -0.1, 0.91), new Vec3(0.3, 0.1, 0.91), new Vec3(-0.3, 0.1, 0.91), 0x101318);
                    break;
                case "orbis":
                    m.Torus(0.85, 0.12, 36, 6, Hull, HullDark);
                    // spindle and spokes
                    m.Tris.AddRange(Rotated(Cyl(0.13, -0.9, 0.9, 10, HullDark), 0, Math.PI / 2));
                    for (var k = 0; k < 4; k++)
                        m.Tris.AddRange(Rotated(Cyl(0.04, 0.1, 0.78, 6, Hull), k * Math.PI / 2, 0));
                    m.Sphere(0.24, 6, Hull);
                    m.Box(0, 0.95, 0, 0.12, 0.06, 0.12, Light);
                    break;
                case "ocellus":
                    m.Sphere(0.8, 10, Hull, 0, 1);
                    m.Torus(0.82, 0.07, 30, 5, HullDark, Light);
                    m.Quad(new Vec3(-0.25, 0.78, -0.12), new Vec3(0.25, 0.78, -0.12), new Vec3(0.25, 0.78, 0.12), new Vec3(-0.25, 0.78, 0.12), 0x101318);
                    break;
                case "asteroid":
                    m.Sphere(0.85, 8, Rust, 0.45, 7);
                    m.Box(0, 0, 0.86, 0.2, 0.08, 0.1, HullDark, Light);
                    m.Box(0.5, 0.45, 0.45, 0.08, 0.08, 0.08, Light);
                    break;
                case "outpost":
                    // a truss with modules
                    m.Box(0, 0, 0, 0.05, 0.05, 0.95, HullDark);
                    m.Tris.AddRange(Cyl(0.22, -0.9, -0.45, 10, Hull).Tris);
                    m.Tris.AddRange(Cyl(0.16, -0.3, 0.1, 8, Hull).Tris);
                    m.Box(0, 0.25, 0.4, 0.3, 0.06, 0.25, HullDark, Light);
                    m.Box(0, -0.25, 0.4, 0.3, 0.06, 0.25, HullDark);
                    m.Box(0, 0, 0.85, 0.12, 0.12, 0.1, Hull, Light);
                    break;
                case "megaship":
                    // long spine with cargo modules, a bridge block and engines
                    m.Box(0, 0, 0, 0.08, 0.08, 0.95, HullDark);
                    m.Quad(new Vec3(-0.08, 0.08, 0.95), new Vec3(0.08, 0.08, 0.95), new Vec3(0.02, 0.02, 1.08), new Vec3(-0.02, 0.02, 1.08), Hull);
                    m.Quad(new Vec3(0.08, -0.08, 0.95), new Vec3(-0.08, -0.08, 0.95), new Vec3(-0.02, -0.02, 1.08), new Vec3(0.02, -0.02, 1.08), HullDark);
                    m.Quad(new Vec3(0.08, 0.08, 0.95), new Vec3(0.08, -0.08, 0.95), new Vec3(0.02, -0.02, 1.08), new Vec3(0.02, 0.02, 1.08), Hull);
                    m.Quad(new Vec3(-0.08, -0.08, 0.95), new Vec3(-0.08, 0.08, 0.95), new Vec3(-0.02, 0.02, 1.08), new Vec3(-0.02, -0.02, 1.08), Hull);
                    for (var k = 0; k < 5; k++)
                    for (var sd = -1; sd <= 1; sd += 2)
                        m.Box(sd * 0.17, 0, -0.55 + k * 0.26, 0.09, 0.11, 0.11, k % 2 == 0 ? Hull : 0x8A7F6E);
                    m.Box(0, 0.16, 0.7, 0.07, 0.08, 0.12, Hull, Blue, true);
                    m.Box(0, 0, -1.0, 0.14, 0.12, 0.05, HullDark);
                    for (var sd = -1; sd <= 1; sd += 2) m.Box(sd * 0.07, 0, -1.055, 0.05, 0.07, 0.005, Blue, null, true);
                    break;
                case "depot":
                    m.Box(0, 0, 0, 0.6, 0.6, 0.6, 0x55606A);
                    for (var k = -1; k <= 1; k += 2)
                    {
                        m.Box(k * 0.65, 0, 0, 0.04, 0.7, 0.04, 0xD9A23A);
                        m.Box(0, k * 0.65, 0, 0.7, 0.04, 0.04, 0xD9A23A);
                    }

                    break;
                case "carrier":
                    Carrier(m);
                    break;
            }

            return m;
        }

        private static Mesh Cyl(double r, double z0, double z1, int seg, uint rgb)
        {
            var m = new Mesh();
            m.Cylinder(r, z0, z1, seg, rgb);
            return m;
        }

        private static IEnumerable<(Vec3, Vec3, Vec3, uint, bool)> Rotated(Mesh m, double yaw, double pitch)
        {
            var rot = Mat3.RotY(yaw) * Mat3.RotX(pitch);
            foreach (var t in m.Tris) yield return (rot.Apply(t.a), rot.Apply(t.b), rot.Apply(t.c), t.rgb, t.glow);
        }

        /// <summary>A cuboctahedron: 6 squares, 8 triangles; vertices at the edge midpoints of a cube.</summary>
        private static void Cuboctahedron(Mesh m, double s, uint rgb)
        {
            Vec3 V(double x, double y, double z) => new Vec3(x * s, y * s, z * s);
            // squares (one per axis direction)
            m.Quad(V(0, -1, 1), V(1, 0, 1), V(0, 1, 1), V(-1, 0, 1), rgb);   // +z (front, with the slot)
            m.Quad(V(0, -1, -1), V(-1, 0, -1), V(0, 1, -1), V(1, 0, -1), rgb);
            m.Quad(V(1, -1, 0), V(1, 0, -1), V(1, 1, 0), V(1, 0, 1), rgb);
            m.Quad(V(-1, -1, 0), V(-1, 0, 1), V(-1, 1, 0), V(-1, 0, -1), rgb);
            m.Quad(V(-1, 1, 0), V(0, 1, 1), V(1, 1, 0), V(0, 1, -1), Mesh.Shade(rgb, 1.08));
            m.Quad(V(-1, -1, 0), V(0, -1, -1), V(1, -1, 0), V(0, -1, 1), Mesh.Shade(rgb, 0.85));
            // triangles at the cube corners
            var tri = Mesh.Shade(rgb, 0.78);
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                Vec3 a = V(x, y, 0), b = V(0, y, z), c = V(x, 0, z);
                // keep the outward winding
                if (x * y * z > 0) m.Tri(a, b, c, tri);
                else m.Tri(a, c, b, tri);
            }
        }

        /// <summary>Fleet carrier: long hull tapering to the bow, flat deck, command tower, engine block, hangar lights.</summary>
        private static void Carrier(Mesh m)
        {
            const uint deck = 0x6F757E, hull = 0x9CA2AB, dark = 0x454A52, trim = 0xC9CDD3;
            // long hull (about 5:1) tapering to a wedge bow at +z
            double w = 0.19, h = 0.1, rear = -0.92, mid = 0.45, bow = 1.0;
            Vec3 P(double x, double y, double z) => new Vec3(x, y, z);
            m.Box(0, 0, (rear + mid) / 2, w, h, (mid - rear) / 2, hull);
            m.Quad(P(-w, h, mid), P(w, h, mid), P(0.04, h * 0.5, bow), P(-0.04, h * 0.5, bow), deck);
            m.Quad(P(w, -h, mid), P(-w, -h, mid), P(-0.04, -h * 0.4, bow), P(0.04, -h * 0.4, bow), dark);
            m.Quad(P(w, h, mid), P(w, -h, mid), P(0.04, -h * 0.4, bow), P(0.04, h * 0.5, bow), hull);
            m.Quad(P(-w, -h, mid), P(-w, h, mid), P(-0.04, h * 0.5, bow), P(-0.04, -h * 0.4, bow), hull);
            m.Quad(P(-0.04, -h * 0.4, bow), P(0.04, -h * 0.4, bow), P(0.04, h * 0.5, bow), P(-0.04, h * 0.5, bow), dark);
            // keel under the hull and armour bands along the top
            m.Box(0, -h - 0.035, -0.15, w * 0.6, 0.035, 0.68, dark);
            m.Box(0, h + 0.006, 0.05, w * 0.32, 0.006, 0.38, trim);
            for (var k = -1; k <= 1; k += 2) m.Box(k * w * 0.72, h + 0.008, -0.1, w * 0.18, 0.008, 0.6, deck);
            // side sponsons with hangar mouths (lit)
            for (var k = -1; k <= 1; k += 2)
            {
                m.Box(k * (w + 0.04), -0.01, -0.12, 0.04, h * 0.75, 0.34, dark);
                for (var j = 0; j < 3; j++)
                    m.Box(k * (w + 0.082), -0.01, -0.34 + j * 0.22, 0.002, h * 0.38, 0.07, Light, null, true);
            }

            // command tower amidships-aft: a tall block, a wider bridge with windows and a mast with a crossbar
            m.Box(0, h + 0.13, -0.5, 0.06, 0.13, 0.1, hull);
            m.Box(0, h + 0.28, -0.47, 0.13, 0.04, 0.12, trim, Blue, true);
            m.Box(0, h + 0.36, -0.52, 0.012, 0.06, 0.012, dark);
            m.Box(0, h + 0.41, -0.52, 0.09, 0.008, 0.008, dark);
            // engine block with four glowing nozzles
            m.Box(0, 0, rear - 0.05, w * 0.92, h * 0.9, 0.05, dark);
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
                m.Box(x * 0.085, y * 0.045, rear - 0.102, 0.05, 0.03, 0.004, Blue, null, true);
            // navigation lights
            m.Box(0.04, h * 0.5 + 0.01, bow - 0.02, 0.01, 0.01, 0.01, 0xFF5050, null, true);
            m.Box(-0.04, h * 0.5 + 0.01, bow - 0.02, 0.01, 0.01, 0.01, 0x50FF70, null, true);
        }
    }
}
