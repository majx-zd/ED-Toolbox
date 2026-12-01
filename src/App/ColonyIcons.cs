using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    /// <summary>
    /// Small drawn icons for the colonisation planner: stars by class, planets by type (with rings), facilities by kind,
    /// body features and economy colours. All vector shapes, so they stay sharp at every UI scale.
    /// </summary>
    public static class ColonyIcons
    {
        // ------------------------------------------------------------------ colours

        public static Color EconomyColor(string key)
        {
            switch (key)
            {
                case "agriculture": return Color.FromRgb(0x7E, 0xD9, 0x57);
                case "extraction": return Color.FromRgb(0xEF, 0x5B, 0x5B);
                case "hightech": return Color.FromRgb(0x38, 0xD6, 0xE8);
                case "industrial": return Color.FromRgb(0xF2, 0xD0, 0x3B);
                case "military": return Color.FromRgb(0xD9, 0x5B, 0xD9);
                case "refinery": return Color.FromRgb(0xF5, 0x95, 0x3A);
                case "terraforming": return Color.FromRgb(0x2F, 0xB3, 0x6B);
                case "tourism": return Color.FromRgb(0x9B, 0x7B, 0xF5);
                case "service": return Color.FromRgb(0x5B, 0x8D, 0xF5);
                case "colony": return Color.FromRgb(0xA0, 0xA6, 0xB0);
                default: return Color.FromRgb(0x70, 0x76, 0x80);
            }
        }

        /// <summary>Small round-cornered economy label in the economy's colour.</summary>
        public static Border EconomyChip(string key, string suffix = null, double size = 10.5)
        {
            var c = EconomyColor(key);
            var dot = new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { Text = (Colonisation.EconomyName(key) ?? key) + (suffix ?? ""), FontSize = size, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center };
            return new Border
            {
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { dot, text } },
                Background = new SolidColorBrush(Color.FromArgb(0x22, c.R, c.G, c.B)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static Color Shade(Color c, double t) => t >= 0 ? Look.Mix(c, Colors.White, t) : Look.Mix(c, Colors.Black, -t);
        private static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

        // ------------------------------------------------------------------ bodies

        /// <summary>A star or planet drawn in a square of the given size.</summary>
        public static Control Body(LayoutBody b, double size = 40)
        {
            var g = new Grid { Width = size, Height = size, IsHitTestVisible = false };
            if (b == null)
            {
                g.Children.Add(new Ellipse { Width = size * 0.5, Height = size * 0.5, Stroke = Look.Faint, StrokeThickness = 1.5, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 2, 2 } });
                return g;
            }

            var kind = ColonyModel.Kind(b);
            if (b.IsStar) Star(g, b, kind, size);
            else Planet(g, b, kind, size);
            return g;
        }

        private static void Star(Grid g, LayoutBody b, string kind, double size)
        {
            var color = SystemTree.BodyColor(b);
            if (kind == "bh")
            {
                g.Children.Add(Glow(Color.FromRgb(0x9B, 0x6B, 0xF5), size * 0.95));
                g.Children.Add(Disk(Color.FromRgb(0xFF, 0x9A, 0x3C), size * 0.98, size * 0.3, -18, 2.2));
                g.Children.Add(new Ellipse { Width = size * 0.42, Height = size * 0.42, Fill = Brushes.Black, Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xC0, 0x70)), StrokeThickness = 1.2 });
                g.Children.Add(FrontHalf(Disk(Color.FromRgb(0xFF, 0x9A, 0x3C), size * 0.98, size * 0.3, -18, 2.2), size));
                return;
            }

            if (kind == "ns")
            {
                var jet = new SolidColorBrush(Color.FromArgb(0xC0, 0xB8, 0xEC, 0xFF));
                g.Children.Add(new Rectangle { Width = 1.6, Height = size * 0.98, Fill = jet, RenderTransform = new RotateTransform(20) });
                g.Children.Add(Glow(Color.FromRgb(0x7F, 0xD8, 0xFF), size * 0.8));
                g.Children.Add(Core(Color.FromRgb(0xB8, 0xEC, 0xFF), size * 0.32));
                return;
            }

            if (kind == "wd")
            {
                g.Children.Add(Glow(Color.FromRgb(0xC8, 0xD8, 0xFF), size * 0.85));
                g.Children.Add(Core(Color.FromRgb(0xF4, 0xF6, 0xFF), size * 0.36));
                return;
            }

            var core = b.MainStar ? 0.66 : 0.56;
            var sub = b.SubType ?? "";
            if (sub.StartsWith("L") || sub.StartsWith("T") || sub.StartsWith("Y")) core *= 0.85;   // brown dwarfs
            g.Children.Add(Glow(color, size));
            g.Children.Add(Core(color, size * core));
            if (b.Rings.Any(r => r.IsBelt)) g.Children.Add(Belt(size));
        }

        private static Ellipse Glow(Color c, double d) => new Ellipse
        {
            Width = d, Height = d,
            Fill = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Alpha(c, 0x90), 0), new GradientStop(Alpha(c, 0x38), 0.55), new GradientStop(Alpha(c, 0), 1) }
            }
        };

        private static Ellipse Core(Color c, double d) => new Ellipse
        {
            Width = d, Height = d,
            Fill = new RadialGradientBrush
            {
                GradientOrigin = new RelativePoint(0.38, 0.35, RelativeUnit.Relative),
                Center = new RelativePoint(0.45, 0.42, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Shade(c, 0.25), 0.35), new GradientStop(c, 0.75), new GradientStop(Shade(c, -0.25), 1) }
            }
        };

        private static Ellipse Disk(Color c, double w, double h, double angle, double thickness) => new Ellipse
        {
            Width = w, Height = h, Stroke = new SolidColorBrush(c), StrokeThickness = thickness, RenderTransform = new RotateTransform(angle)
        };

        /// <summary>Only the lower half of a ring, drawn over the planet so the ring seems to pass in front.</summary>
        private static Control FrontHalf(Control ring, double size)
        {
            var holder = new Grid { Width = size, Height = size, Children = { ring } };
            holder.Clip = new RectangleGeometry(new Rect(0, size / 2, size, size / 2));
            return holder;
        }

        private static Control Belt(double size)
        {
            var p = new Canvas { Width = size, Height = size };
            var rnd = new Random(7);
            for (var i = 0; i < 14; i++)
            {
                var a = i / 14.0 * Math.PI * 2;
                var x = size / 2 + Math.Cos(a) * size * 0.46;
                var y = size / 2 + Math.Sin(a) * size * 0.16;
                var d = 1.4 + rnd.NextDouble() * 1.2;
                var dot = new Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(Color.FromRgb(0xB8, 0xA8, 0x90)) };
                Canvas.SetLeft(dot, x - d / 2);
                Canvas.SetTop(dot, y - d / 2);
                p.Children.Add(dot);
            }

            p.RenderTransform = new RotateTransform(-14);
            return p;
        }

        private static void Planet(Grid g, LayoutBody b, string kind, double size)
        {
            var giant = kind == "gg" || kind == "wg";
            var scale = giant ? 0.66 : kind == "elw" || kind == "ww" || kind == "aw" ? 0.66 : Math.Max(0.44, Math.Min(0.62, 0.42 + (b.Radius ?? 2500) / 30000));
            var d = size * scale;
            var color = SystemTree.BodyColor(b);
            var disc = new Grid { Width = d, Height = d, ClipToBounds = true };
            disc.Clip = new EllipseGeometry(new Rect(0, 0, d, d));
            disc.Children.Add(new Ellipse
            {
                Width = d, Height = d,
                Fill = new RadialGradientBrush
                {
                    GradientOrigin = new RelativePoint(0.32, 0.3, RelativeUnit.Relative),
                    Center = new RelativePoint(0.4, 0.38, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Shade(color, 0.35), 0), new GradientStop(color, 0.55), new GradientStop(Shade(color, -0.3), 1) }
                }
            });
            var detail = new Canvas { Width = d, Height = d };
            void Blob(double x, double y, double w, double h, Color c, double angle = 0)
            {
                var e = new Ellipse { Width = w * d, Height = h * d, Fill = new SolidColorBrush(c), RenderTransform = angle != 0 ? new RotateTransform(angle) : null };
                Canvas.SetLeft(e, x * d);
                Canvas.SetTop(e, y * d);
                detail.Children.Add(e);
            }

            void Band(double y, double h, Color c)
            {
                var r = new Rectangle { Width = d, Height = h * d, Fill = new SolidColorBrush(c) };
                Canvas.SetTop(r, y * d);
                detail.Children.Add(r);
            }

            switch (kind)
            {
                case "gg":
                    Band(0.18, 0.09, Alpha(Shade(color, 0.35), 0x90));
                    Band(0.36, 0.14, Alpha(Shade(color, -0.25), 0x80));
                    Band(0.58, 0.07, Alpha(Shade(color, 0.3), 0x90));
                    Band(0.72, 0.1, Alpha(Shade(color, -0.2), 0x70));
                    Blob(0.56, 0.4, 0.16, 0.09, Alpha(Shade(color, -0.4), 0xB0));
                    break;
                case "wg":
                    Band(0.22, 0.1, Alpha(Shade(color, 0.4), 0x80));
                    Band(0.48, 0.12, Alpha(Shade(color, -0.25), 0x70));
                    Band(0.7, 0.08, Alpha(Shade(color, 0.3), 0x80));
                    break;
                case "elw":
                    Blob(0.12, 0.18, 0.38, 0.3, Color.FromRgb(0x4C, 0xB0, 0x4C), -20);
                    Blob(0.52, 0.5, 0.34, 0.3, Color.FromRgb(0x5D, 0xA8, 0x45), 25);
                    Blob(0.3, 0.62, 0.18, 0.12, Color.FromRgb(0xC8, 0xB8, 0x70));
                    Blob(0.2, 0.42, 0.62, 0.08, Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF), -12);
                    Blob(0.3, -0.04, 0.4, 0.12, Color.FromArgb(0xE0, 0xF4, 0xFA, 0xFF));
                    break;
                case "ww":
                    Blob(0.08, 0.3, 0.7, 0.1, Color.FromArgb(0xA0, 0xE8, 0xF4, 0xFF), -14);
                    Blob(0.3, 0.6, 0.6, 0.08, Color.FromArgb(0x90, 0xE8, 0xF4, 0xFF), -8);
                    Blob(0.5, 0.18, 0.3, 0.06, Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF), -20);
                    break;
                case "aw":
                    Band(0.25, 0.12, Alpha(Shade(color, 0.3), 0x80));
                    Band(0.55, 0.16, Alpha(Shade(color, -0.25), 0x70));
                    break;
                case "ib":
                    Blob(0.15, -0.08, 0.7, 0.3, Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));
                    Blob(0.5, 0.55, 0.18, 0.14, Alpha(Shade(color, -0.2), 0xA0));
                    break;
                case "ri":
                    Blob(0.2, -0.06, 0.6, 0.24, Color.FromArgb(0xC8, 0xF0, 0xFA, 0xFF));
                    Blob(0.52, 0.5, 0.2, 0.16, Alpha(Shade(color, -0.35), 0xC0));
                    Blob(0.2, 0.6, 0.13, 0.1, Alpha(Shade(color, -0.35), 0xC0));
                    break;
                default:   // rocky, metal-rich, high metal content: craters
                    Blob(0.55, 0.22, 0.2, 0.16, Alpha(Shade(color, -0.35), 0xC0));
                    Blob(0.22, 0.52, 0.16, 0.13, Alpha(Shade(color, -0.35), 0xC0));
                    Blob(0.58, 0.62, 0.12, 0.1, Alpha(Shade(color, -0.3), 0xB0));
                    if (kind == "mrb" || kind == "hmc") Blob(0.3, 0.2, 0.1, 0.08, Alpha(Shade(color, 0.5), 0xC0));
                    break;
            }

            disc.Children.Add(detail);
            // night side
            disc.Children.Add(new Ellipse
            {
                Width = d, Height = d,
                Fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.25, 0.2, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.45), new GradientStop(Color.FromArgb(0x90, 0, 0, 0), 1) }
                }
            });

            var hasRings = b.Rings.Any(r => !r.IsBelt);
            var ringColor = Color.FromArgb(0xD0, 0xD8, 0xC8, 0xA4);
            if (hasRings) g.Children.Add(Disk(ringColor, d * 1.5, d * 0.46, -18, Math.Max(1.6, size / 20)));
            if (b.Terraformable) g.Children.Add(new Ellipse { Width = d + 4, Height = d + 4, Stroke = new SolidColorBrush(Color.FromArgb(0xA0, 0x4A, 0xDE, 0x80)), StrokeThickness = 1.2, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 2, 2 } });
            g.Children.Add(disc);
            if (hasRings) g.Children.Add(FrontHalf(Disk(ringColor, d * 1.5, d * 0.46, -18, Math.Max(1.6, size / 20)), size));
            if (b.Atmosphere != null && !b.Atmosphere.StartsWith("No", StringComparison.OrdinalIgnoreCase))
                g.Children.Add(new Ellipse { Width = d + 2, Height = d + 2, Stroke = new SolidColorBrush(Color.FromArgb(0x80, 0xA8, 0xD8, 0xFF)), StrokeThickness = 1.4 });
        }

        // ------------------------------------------------------------------ facilities

        private const string Coriolis = "M12,1 L23,12 L12,23 L1,12 Z M8.5,10.8 L15.5,10.8 L15.5,13.2 L8.5,13.2 Z";
        private const string Orbis = "M12,1.5 A10.5,10.5 0 1 1 11.99,1.5 Z M12,5 A7,7 0 1 0 12.01,5 Z M12,9 A3,3 0 1 1 11.99,9 Z M11.2,5 L12.8,5 L12.8,9 L11.2,9 Z M11.2,15 L12.8,15 L12.8,19 L11.2,19 Z";
        private const string Ocellus = "M12,1.5 A10.5,10.5 0 1 1 11.99,1.5 Z M12,4.5 A7.5,7.5 0 1 0 12.01,4.5 Z M12,7.5 A4.5,4.5 0 1 1 11.99,7.5 Z";
        private const string Dodec = "M12,1 L21.5,6.5 L21.5,17.5 L12,23 L2.5,17.5 L2.5,6.5 Z M12,6 L17,9 L17,15 L12,18 L7,15 L7,9 Z M12,9.5 L14.2,10.8 L14.2,13.2 L12,14.5 L9.8,13.2 L9.8,10.8 Z";
        private const string Asteroid = "M5,7 L10,2.5 L17,3.5 L22,9.5 L20.5,17.5 L13.5,22 L5.5,19.5 L1.8,13 Z M11,10 L14,10 L14,13 L11,13 Z";
        private const string Outpost = "M10,1.5 L14,1.5 L14,10 L22.5,10 L22.5,14 L14,14 L14,22.5 L10,22.5 L10,14 L1.5,14 L1.5,10 L10,10 Z";
        private const string Installation = "M8.5,8.5 L15.5,8.5 L15.5,15.5 L8.5,15.5 Z M1,10 L7,10 L7,14 L1,14 Z M17,10 L23,10 L23,14 L17,14 Z M11,3 L13,3 L13,8 L11,8 Z";
        private const string SurfacePort = "M1,19.5 L23,19.5 L23,22.5 L1,22.5 Z M3,18.5 A9,9 0 0 1 21,18.5 Z M11,4 L13,4 L13,9.6 L11,9.6 Z";
        private const string SurfaceOutpost = "M1,19.5 L23,19.5 L23,22.5 L1,22.5 Z M4,10 L13,10 L13,18.5 L4,18.5 Z M14.5,14 L20.5,14 L20.5,18.5 L14.5,18.5 Z M7,5 L9,5 L9,10 L7,10 Z";
        private const string Settlement = "M1,19.5 L23,19.5 L23,22.5 L1,22.5 Z M2,12 L7.5,12 L7.5,18.5 L2,18.5 Z M9.2,7 L14.8,7 L14.8,18.5 L9.2,18.5 Z M16.5,13.5 L22,13.5 L22,18.5 L16.5,18.5 Z";
        private const string Hub = "M12,1 L21.5,6.5 L21.5,17.5 L12,23 L2.5,17.5 L2.5,6.5 Z M12,8.5 A3.5,3.5 0 1 0 12.01,8.5 Z";
        private const string Unknown = "M12,2 A10,10 0 1 1 11.99,2 Z M12,5.5 A6.5,6.5 0 1 0 12.01,5.5 Z";

        public static string FacilityKind(SiteType t)
        {
            if (t == null) return "Facility";
            switch (t.Class)
            {
                case "starport": return t.Orbital ? "Starport" : "Planetary port";
                case "outpost": return t.Orbital ? "Outpost" : "Surface outpost";
                case "installation": return "Installation";
                case "settlement": return "Settlement";
                case "hub": return "Hub";
                default: return t.Surface ? "Surface facility" : "Orbital facility";
            }
        }

        private static string FacilityPath(SiteType t)
        {
            if (t == null) return Unknown;
            switch (t.Class)
            {
                case "starport":
                    if (!t.Orbital) return SurfacePort;
                    if (t.Is("asteroid")) return Asteroid;
                    if (t.Is("dodec")) return Dodec;
                    if (t.Is("ocellus")) return Ocellus;
                    if (t.Is("apollo")) return Orbis;
                    return Coriolis;
                case "outpost": return t.Orbital ? Outpost : SurfaceOutpost;
                case "installation": return Installation;
                case "settlement": return Settlement;
                case "hub": return Hub;
                default: return Unknown;
            }
        }

        /// <summary>A facility's silhouette (starport shape, outpost, installation, surface port, settlement or hub).</summary>
        public static Control Facility(SiteType t, IBrush fill, double size = 18) => new Path
        {
            Data = Geometry.Parse("F1 " + FacilityPath(t)), Fill = fill, Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center
        };

        // ------------------------------------------------------------------ body features

        private static readonly (string key, string name, string path, bool stroke)[] FeatureIcons =
        {
            ("landable", "Landable", "M12,3 L12,13 M7,9 L12,14 L17,9 M4,20 L20,20", true),
            ("atmosphere", "Atmosphere", "M3,17 A9,9 0 0 1 21,17 M7,17 A5,5 0 0 1 17,17 M2,20 L22,20", true),
            ("bio", "Biological signals", "M5,19 C5,10 11,4 20,4 C20,13 14,19 5,19 Z M5,19 L13,11", true),
            ("geo", "Geological signals", "M12,2.5 C15,8 18.5,10.5 18.5,15 A6.5,6.5 0 0 1 5.5,15 C5.5,11 9,8.5 12,2.5 Z", false),
            ("volcanism", "Volcanism", "M1.5,21 L8.5,9 L15.5,9 L22.5,21 Z M10,7 C9,5 10,3 12,2 C12,4 14,4 13.5,7 Z", false),
            ("rings", "Rings", "M2,12 A10,4 0 1 0 22,12 A10,4 0 1 0 2,12 Z M12,7.5 A4.5,4.5 0 1 1 11.99,7.5", true),
            ("terraformable", "Terraformable", "M12,3 A9,9 0 1 1 11.99,3 Z M12,7.5 L12,16.5 M7.5,12 L16.5,12", true),
            ("tidal", "Tidally locked", "M6,11 L18,11 L18,21 L6,21 Z M8.5,11 L8.5,7.5 A3.5,3.5 0 0 1 15.5,7.5 L15.5,11", true),
        };

        public static string FeatureName(string key) => FeatureIcons.FirstOrDefault(f => f.key == key).name ?? key;

        /// <summary>A small feature glyph with an optional count and a tooltip naming it.</summary>
        public static Control Feature(string key, IBrush brush, int count = 0, double size = 12)
        {
            var f = FeatureIcons.FirstOrDefault(x => x.key == key);
            if (f.key == null) return null;
            var path = new Path
            {
                Data = Geometry.Parse(f.path), Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                Stroke = f.stroke ? brush : null, StrokeThickness = f.stroke ? 1.6 : 0, Fill = f.stroke ? null : brush, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round
            };
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { path } };
            if (count > 0) p.Children.Add(new TextBlock { Text = count.ToString(), FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = brush, VerticalAlignment = VerticalAlignment.Center });
            var b = new Border { Child = p, Padding = new Thickness(5, 3), CornerRadius = new CornerRadius(7), Background = Look.Surface2, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(b, f.name + (count > 0 ? $": {count}" : ""));
            return b;
        }

        public static IBrush FeatureBrush(string key)
        {
            switch (key)
            {
                case "landable": return Look.Good;
                case "bio": return new SolidColorBrush(EconomyColor("agriculture"));
                case "geo": return new SolidColorBrush(EconomyColor("refinery"));
                case "volcanism": return new SolidColorBrush(EconomyColor("extraction"));
                case "rings": return new SolidColorBrush(Color.FromRgb(0xD8, 0xC8, 0xA4));
                case "terraformable": return new SolidColorBrush(EconomyColor("terraforming"));
                case "atmosphere": return new SolidColorBrush(Color.FromRgb(0x8C, 0xC8, 0xFF));
                default: return Look.Dim;
            }
        }
    }
}
