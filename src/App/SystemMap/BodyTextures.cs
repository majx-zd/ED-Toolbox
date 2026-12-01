using System;
using System.Collections.Generic;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    /// <summary>An equirectangular surface map (BGRA, opaque), generated procedurally.</summary>
    public sealed class BodyTexture
    {
        public int W, H;
        public uint[] Px;

        public uint Sample(double u, double v)
        {
            var x = (int)(u * W);
            var y = (int)(v * H);
            x %= W;
            if (x < 0) x += W;
            if (y < 0) y = 0;
            else if (y >= H) y = H - 1;
            return Px[y * W + x];
        }

        /// <summary>Bilinear sample (close-ups).</summary>
        public uint SampleSmooth(double u, double v)
        {
            var fx = u * W - 0.5;
            var fy = v * H - 0.5;
            var x0 = (int)Math.Floor(fx);
            var y0 = (int)Math.Floor(fy);
            var tx = fx - x0;
            var ty = fy - y0;
            int X(int x)
            {
                x %= W;
                return x < 0 ? x + W : x;
            }

            int Y(int y) => y < 0 ? 0 : y >= H ? H - 1 : y;
            uint a = Px[Y(y0) * W + X(x0)], b = Px[Y(y0) * W + X(x0 + 1)], c = Px[Y(y0 + 1) * W + X(x0)], d = Px[Y(y0 + 1) * W + X(x0 + 1)];
            uint Ch(int shift)
            {
                double ca = (a >> shift) & 255, cb = (b >> shift) & 255, cc = (c >> shift) & 255, cd = (d >> shift) & 255;
                var top = ca + (cb - ca) * tx;
                var bottom = cc + (cd - cc) * tx;
                return (uint)(top + (bottom - top) * ty) & 255;
            }

            return 0xFF000000u | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
        }
    }

    /// <summary>
    /// Original, procedurally drawn textures for stars and planets (no game assets): value-noise fBm sampled on the
    /// sphere (no seams), styled per body type. Same body = same look, seeded by its name.
    /// </summary>
    public static class BodyTextures
    {
        private static readonly Dictionary<string, BodyTexture> cache = new Dictionary<string, BodyTexture>();

        private static readonly Dictionary<string, BodyTexture> detailed = new Dictionary<string, BodyTexture>();
        private static readonly HashSet<string> making = new HashSet<string>();

        /// <summary>
        /// The sharp version (4× the texels) for close-ups. Made on a background thread the first time: until then the
        /// normal texture is returned and <paramref name="ready"/> is called once the sharp one exists.
        /// </summary>
        public static BodyTexture Detailed(LayoutBody b, Action ready)
        {
            var key = Key(b);
            lock (cache)
            {
                if (detailed.TryGetValue(key, out var t)) return t;
                if (making.Add(key))
                {
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        var hi = Make(b, 2);
                        lock (cache)
                        {
                            if (detailed.Count > 24) detailed.Clear();
                            detailed[key] = hi;
                            making.Remove(key);
                        }

                        ready?.Invoke();
                    });
                }
            }

            return For(b);
        }

        private static string Key(LayoutBody b) => (b.Name ?? "") + "|" + (b.SubType ?? "") + "|" + (b.Atmosphere ?? "");

        public static BodyTexture For(LayoutBody b)
        {
            var key = Key(b);
            lock (cache)
            {
                if (cache.TryGetValue(key, out var t)) return t;
                t = Make(b);
                if (cache.Count > 600) cache.Clear();
                cache[key] = t;
                return t;
            }
        }

        // ------------------------------------------------------------------ noise

        private static uint Hash(int x, int y, int z, int seed)
        {
            unchecked
            {
                var h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177;
                return h ^ (h >> 16);
            }
        }

        /// <summary>FNV-1a (string.GetHashCode changes every run).</summary>
        public static uint StableHash(string s)
        {
            unchecked
            {
                var h = 2166136261u;
                foreach (var ch in s) h = (h ^ ch) * 16777619u;
                return h;
            }
        }

        private static double Rnd(int x, int y, int z, int seed) => (Hash(x, y, z, seed) & 0xFFFFFF) / (double)0xFFFFFF;

        private static double Smooth(double t) => t * t * (3 - 2 * t);

        private static double Noise(double x, double y, double z, int seed)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y), zi = (int)Math.Floor(z);
            double xf = Smooth(x - xi), yf = Smooth(y - yi), zf = Smooth(z - zi);
            double L(double a, double b, double t) => a + (b - a) * t;
            var x00 = L(Rnd(xi, yi, zi, seed), Rnd(xi + 1, yi, zi, seed), xf);
            var x10 = L(Rnd(xi, yi + 1, zi, seed), Rnd(xi + 1, yi + 1, zi, seed), xf);
            var x01 = L(Rnd(xi, yi, zi + 1, seed), Rnd(xi + 1, yi, zi + 1, seed), xf);
            var x11 = L(Rnd(xi, yi + 1, zi + 1, seed), Rnd(xi + 1, yi + 1, zi + 1, seed), xf);
            return L(L(x00, x10, yf), L(x01, x11, yf), zf);
        }

        private static double Fbm(double x, double y, double z, int seed, int octaves, double lac = 2.03, double gain = 0.5)
        {
            double sum = 0, amp = 0.5, norm = 0;
            for (var i = 0; i < octaves; i++)
            {
                sum += amp * Noise(x, y, z, seed + i * 17);
                norm += amp;
                x *= lac;
                y *= lac;
                z *= lac;
                amp *= gain;
            }

            return sum / norm;
        }

        /// <summary>Ridged noise (cracks / mountain lines).</summary>
        private static double Ridge(double x, double y, double z, int seed, int octaves)
        {
            double sum = 0, amp = 0.5, norm = 0;
            for (var i = 0; i < octaves; i++)
            {
                var n = 1 - Math.Abs(Noise(x, y, z, seed + i * 31) * 2 - 1);
                sum += amp * n * n;
                norm += amp;
                x *= 2.1;
                y *= 2.1;
                z *= 2.1;
                amp *= 0.5;
            }

            return sum / norm;
        }

        // ------------------------------------------------------------------ colour helpers

        private struct C
        {
            public double R, G, B;
            public C(double r, double g, double b)
            {
                R = r;
                G = g;
                B = b;
            }

            public static C Hex(uint rgb) => new C(((rgb >> 16) & 255) / 255.0, ((rgb >> 8) & 255) / 255.0, (rgb & 255) / 255.0);
            public static C operator *(C a, double k) => new C(a.R * k, a.G * k, a.B * k);
            public static C operator +(C a, C b) => new C(a.R + b.R, a.G + b.G, a.B + b.B);
            public static C Mix(C a, C b, double t)
            {
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                return new C(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
            }

            public uint Pack()
            {
                uint Q(double v) => (uint)(v <= 0 ? 0 : v >= 1 ? 255 : v * 255);
                return 0xFF000000u | (Q(R) << 16) | (Q(G) << 8) | Q(B);
            }
        }

        private static C Ramp(double t, params (double at, uint rgb)[] stops)
        {
            if (t <= stops[0].at) return C.Hex(stops[0].rgb);
            for (var i = 1; i < stops.Length; i++)
            {
                if (t <= stops[i].at) return C.Mix(C.Hex(stops[i - 1].rgb), C.Hex(stops[i].rgb), (t - stops[i - 1].at) / (stops[i].at - stops[i - 1].at));
            }

            return C.Hex(stops[stops.Length - 1].rgb);
        }

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        // ------------------------------------------------------------------ generators

        private static BodyTexture Make(LayoutBody b, int scale = 1)
        {
            var seed = (int)(StableHash(b.Name ?? "x") % 100000);
            var st = (b.SubType ?? "").ToLowerInvariant();
            var w = scale > 1 ? (b.IsStar ? 512 : 1024) : (b.IsStar ? 256 : 384);
            var h = w / 2;
            var tex = new BodyTexture { W = w, H = h, Px = new uint[w * h] };
            Func<double, double, double, double, C> paint = Pick(b, st, seed);
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                var lat = Math.PI / 2 - (y + 0.5) / h * Math.PI;
                var cl = Math.Cos(lat);
                var sy = Math.Sin(lat);
                for (var x = 0; x < w; x++)
                {
                    var lon = (x + 0.5) / w * 2 * Math.PI - Math.PI;
                    var px = cl * Math.Cos(lon);
                    var pz = cl * Math.Sin(lon);
                    tex.Px[y * w + x] = paint(px, sy, pz, lat).Pack();
                }
            });


            return tex;
        }

        private static Func<double, double, double, double, C> Pick(LayoutBody b, string st, int seed)
        {
            var r = new Random(seed);
            if (b.IsStar) return Star(b, st, seed);
            if (st.Contains("earth")) return EarthLike(seed);
            if (st == "water world") return Water(seed);
            if (st == "ammonia world") return Ammonia(seed);
            if (st.Contains("gas giant") || st.Contains("water giant")) return Giant(st, seed, r);
            if (st.Contains("metal-rich") || st.Contains("metal rich")) return Rocky(seed, 0x3A3633, 0x6E6862, 0x8C857C, 0.9);
            if (st.Contains("high metal")) return Rocky(seed, 0x5A4636, 0x9A7F64, 0xC4A884, 0.7, b.Atmosphere);
            if (st.Contains("rocky ice")) return Icy(seed, true);
            if (st.Contains("icy")) return Icy(seed, false);
            if (st.Contains("rocky")) return Rocky(seed, 0x4E3B2C, 0x8B6A4E, 0xB8956E, 0.6, b.Atmosphere);
            return Rocky(seed, 0x505050, 0x808080, 0xA0A0A0, 0.6);
        }

        private static Func<double, double, double, double, C> Star(LayoutBody b, string st, int seed)
        {
            var baseCol = SystemTree.BodyColor(b);
            var c0 = new C(baseCol.R / 255.0, baseCol.G / 255.0, baseCol.B / 255.0);
            var hot = C.Mix(c0, new C(1, 1, 1), 0.55);
            var cool = c0 * 0.72;
            var spots = st.StartsWith("k") || st.StartsWith("m") || st.StartsWith("l") || st.StartsWith("t") || st.StartsWith("y");
            return (x, y, z, lat) =>
            {
                var g = Fbm(x * 9, y * 9, z * 9, seed, 4);
                var gran = Fbm(x * 38, y * 38, z * 38, seed + 5, 2);
                var c = C.Mix(cool, hot, 0.25 + 0.6 * g + 0.25 * (gran - 0.5));
                if (spots)
                {
                    var s = Fbm(x * 5, y * 5, z * 5, seed + 11, 3);
                    if (s > 0.66 && Math.Abs(lat) < 0.7) c = c * (1 - Clamp01((s - 0.66) * 5) * 0.55);
                }

                return c;
            };
        }

        private static Func<double, double, double, double, C> EarthLike(int seed)
        {
            return (x, y, z, lat) =>
            {
                var hgt = Fbm(x * 2.2, y * 2.2, z * 2.2, seed, 6);
                var cloud = Fbm(x * 3.5 + 7, y * 6, z * 3.5, seed + 3, 5);
                var polar = Math.Abs(lat) / (Math.PI / 2);
                C c;
                if (hgt < 0.52) c = Ramp(hgt, (0.3, 0x0B2A5C), (0.48, 0x16508F), (0.52, 0x2E7FB8));
                else
                {
                    var dry = Fbm(x * 4, y * 4, z * 4, seed + 9, 4);
                    var land = C.Mix(C.Hex(0x2F7A35), C.Hex(0x9C8A54), Clamp01((dry - 0.45) * 3 + (0.5 - polar) * -0.6 + (1 - Math.Abs(polar - 0.25) * 3) * 0.3));
                    c = C.Mix(land, C.Hex(0x6B5A45), Clamp01((hgt - 0.66) * 6));
                }

                if (polar > 0.8 + 0.08 * (Fbm(x * 6, y * 6, z * 6, seed + 4, 3) - 0.5)) c = C.Hex(0xEEF4F8);
                return C.Mix(c, new C(1, 1, 1), Clamp01((cloud - 0.55) * 2.6) * 0.85);
            };
        }

        private static Func<double, double, double, double, C> Water(int seed)
        {
            return (x, y, z, lat) =>
            {
                var d = Fbm(x * 3, y * 3, z * 3, seed, 5);
                var c = Ramp(d, (0.3, 0x0A2E6E), (0.6, 0x1D5FB4), (0.75, 0x3D8BD6));
                var swirl = Fbm(x * 3 + Math.Sin(y * 6) * 0.6, y * 7, z * 3, seed + 2, 5);
                if (Math.Abs(lat) > 1.25) c = C.Mix(c, C.Hex(0xE8F2FA), Clamp01((Math.Abs(lat) - 1.25) * 6));
                return C.Mix(c, new C(0.96, 0.97, 1), Clamp01((swirl - 0.52) * 2.4) * 0.8);
            };
        }

        private static Func<double, double, double, double, C> Ammonia(int seed)
        {
            return (x, y, z, lat) =>
            {
                var d = Fbm(x * 2.5, y * 4, z * 2.5, seed, 6);
                var band = Math.Sin(lat * 7 + d * 4);
                var c = Ramp(d + band * 0.06, (0.3, 0x4A3A1C), (0.5, 0x8A6E33), (0.65, 0xB89A55), (0.8, 0xD9C38A));
                var cloud = Fbm(x * 5, y * 9, z * 5, seed + 7, 4);
                return C.Mix(c, C.Hex(0xE6D7A8), Clamp01((cloud - 0.58) * 2.5) * 0.6);
            };
        }

        private static Func<double, double, double, double, C> Giant(string st, int seed, Random r)
        {
            (double, uint)[] pal;
            if (st.Contains("class i ") || st.EndsWith("class i gas giant")) pal = new[] { (0.0, 0x8C6B45u), (0.35, 0xC7A577u), (0.55, 0xE8D3A8u), (0.75, 0xB98A5Cu), (1.0, 0xF2E4C4u) };
            else if (st.Contains("class ii")) pal = new[] { (0.0, 0xC9B99Au), (0.4, 0xEDE4CEu), (0.7, 0xD8C6A0u), (1.0, 0xFAF6EAu) };
            else if (st.Contains("class iii")) pal = new[] { (0.0, 0x31578Fu), (0.35, 0x5D8CC4u), (0.6, 0x9DC0E6u), (0.8, 0x6E9BCFu), (1.0, 0xD4E6F6u) };
            else if (st.Contains("class iv")) pal = new[] { (0.0, 0x5C3A28u), (0.4, 0x8E5D3Eu), (0.7, 0xB98A62u), (1.0, 0xD9B48Eu) };
            else if (st.Contains("class v")) pal = new[] { (0.0, 0x2A2730u), (0.4, 0x4D4756u), (0.7, 0x6E6578u), (1.0, 0x9A8FA3u) };
            else if (st.Contains("helium")) pal = new[] { (0.0, 0x9C978Au), (0.4, 0xC9C4B4u), (0.7, 0xE3DFD2u), (1.0, 0xB4AE9Cu) };
            else if (st.Contains("water giant") || st.Contains("water-based")) pal = new[] { (0.0, 0x24638Cu), (0.4, 0x4C93BCu), (0.7, 0x8FC6E0u), (1.0, 0xDCEEF6u) };
            else if (st.Contains("ammonia-based")) pal = new[] { (0.0, 0x7A4A22u), (0.4, 0xB7793Fu), (0.7, 0xDBA86Du), (1.0, 0xF0D6A6u) };
            else pal = new[] { (0.0, 0x6B5B8Au), (0.5, 0xA394C4u), (1.0, 0xE0D6F0u) };
            var bands = 9 + r.Next(9);
            var stormLat = (r.NextDouble() - 0.5) * 1.2;
            var stormLon = r.NextDouble() * Math.PI * 2;
            var hasStorm = r.NextDouble() < 0.5;
            return (x, y, z, lat) =>
            {
                var warp = Fbm(x * 3, y * 3, z * 3, seed, 4) - 0.5;
                var fine = Fbm(x * 12, y * 30, z * 12, seed + 3, 3) - 0.5;
                var t = 0.5 + 0.5 * Math.Sin(lat * bands + warp * 3.2) * 0.85 + fine * 0.18 + Math.Sin(lat * bands * 2.7) * 0.08;
                var c = Ramp(Clamp01(t), pal);
                if (hasStorm)
                {
                    var lon = Math.Atan2(z, x);
                    var dl = Math.Atan2(Math.Sin(lon - stormLon), Math.Cos(lon - stormLon));
                    var dd = (dl * dl) / 0.05 + ((lat - stormLat) * (lat - stormLat)) / 0.012;
                    if (dd < 1) c = C.Mix(c, Ramp(0.15 + 0.3 * (1 - dd), pal) * 0.85, (1 - dd) * 0.8);
                }

                return c;
            };
        }

        private static Func<double, double, double, double, C> Rocky(int seed, uint dark, uint mid, uint light, double craters, string atmosphere = null)
        {
            var r = new Random(seed + 1);
            var craterList = new List<(double x, double y, double z, double rad)>();
            var n = (int)(40 * craters);
            for (var i = 0; i < n; i++)
            {
                var u = r.NextDouble() * 2 - 1;
                var a = r.NextDouble() * Math.PI * 2;
                var s = Math.Sqrt(1 - u * u);
                craterList.Add((s * Math.Cos(a), u, s * Math.Sin(a), 0.03 + Math.Pow(r.NextDouble(), 3) * 0.22));
            }

            var thick = !string.IsNullOrEmpty(atmosphere) && atmosphere.IndexOf("No atmosphere", StringComparison.OrdinalIgnoreCase) < 0;
            return (x, y, z, lat) =>
            {
                var n1 = Fbm(x * 3, y * 3, z * 3, seed, 6);
                var n2 = Ridge(x * 5, y * 5, z * 5, seed + 4, 4);
                var c = Ramp(Clamp01(n1 * 0.85 + n2 * 0.35 - 0.1), (0.25, dark), (0.55, mid), (0.85, light));
                foreach (var cr in craterList)
                {
                    var d = Math.Sqrt((x - cr.x) * (x - cr.x) + (y - cr.y) * (y - cr.y) + (z - cr.z) * (z - cr.z)) / cr.rad;
                    if (d < 1.15)
                    {
                        if (d < 0.85) c = c * (0.78 + 0.18 * d);
                        else if (d < 1.0) c = c * 1.12;
                    }
                }

                if (thick) c = C.Mix(c, C.Hex(0xC9A77A), 0.18);
                return c;
            };
        }

        private static Func<double, double, double, double, C> Icy(int seed, bool rocky)
        {
            return (x, y, z, lat) =>
            {
                var n = Fbm(x * 3, y * 3, z * 3, seed, 5);
                var cracks = Ridge(x * 4, y * 4, z * 4, seed + 8, 4);
                var c = rocky
                    ? Ramp(n, (0.3, 0x6F6A64), (0.55, 0xA9B3B6), (0.8, 0xE3EEF2))
                    : Ramp(n, (0.3, 0xA9C7D6), (0.6, 0xD9EBF2), (0.85, 0xFAFDFF));
                if (cracks > 0.78) c = C.Mix(c, rocky ? C.Hex(0x5A4B3E) : C.Hex(0x7FA6BD), Clamp01((cracks - 0.78) * 6) * 0.7);
                return c;
            };
        }

        // ------------------------------------------------------------------ rings / atmospheres

        public static (byte r, byte g, byte b) RingColor(string type)
        {
            var t = (type ?? "").ToLowerInvariant();
            if (t.Contains("icy")) return (0xD6, 0xE6, 0xF0);
            if (t.Contains("metal rich") || t.Contains("metalrich")) return (0x8A, 0x7A, 0x6A);
            if (t.Contains("metal")) return (0xB0, 0xA0, 0x80);
            return (0xB0, 0x90, 0x70); // rocky
        }

        /// <summary>Rim glow colour of a body's atmosphere, or null for none.</summary>
        public static (double r, double g, double b)? AtmosphereColor(LayoutBody b)
        {
            if (b.IsStar) return null;
            var st = (b.SubType ?? "").ToLowerInvariant();
            if (st.Contains("gas giant") || st.Contains("water giant")) return (0.55, 0.65, 0.85);
            if (st.Contains("earth") || st == "water world") return (0.45, 0.7, 1.0);
            if (st == "ammonia world") return (0.85, 0.7, 0.4);
            var a = (b.Atmosphere ?? b.AtmosphereType ?? "").ToLowerInvariant();
            if (a.Length == 0 || a.Contains("no atmosphere") || a == "none") return null;
            if (a.Contains("sulphur")) return (0.95, 0.85, 0.4);
            if (a.Contains("ammonia")) return (0.85, 0.7, 0.4);
            if (a.Contains("methane")) return (0.5, 0.8, 0.85);
            if (a.Contains("carbon dioxide")) return (0.95, 0.8, 0.6);
            if (a.Contains("neon") || a.Contains("argon")) return (0.8, 0.6, 0.95);
            if (a.Contains("nitrogen") || a.Contains("oxygen")) return (0.5, 0.7, 1.0);
            return (0.7, 0.75, 0.85);
        }
    }
}
