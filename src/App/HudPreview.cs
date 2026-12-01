using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    /// <summary>
    /// A cockpit screenshot (from EDHM-UI, GPL-3.0) recoloured with a theme: every orange HUD pixel takes the colour of
    /// the setting that drives that part of the HUD, keeping its brightness. Click an area to jump to its settings.
    /// </summary>
    public class HudPreview : Control
    {
        // areas from EDHM-UI's HUD_Default.json (image 1602 x 932)
        public static readonly (string Group, string Title, double X, double Y, double W, double H)[] Areas =
        {
            ("Panel_UP", "Upper panel", 31, 36, 500, 158), ("Reticle", "Targeting reticle", 710, 178, 300, 334), ("CHUD_AHUD", "Combat & Analysis HUD", 1100, 244, 340, 374),
            ("ShieldsHolo", "Shield & holograms", 1020, 640, 148, 274), ("Power_Distributor", "Power distributor", 1247, 699, 131, 170), ("FuelBars", "Signature & fuel bars", 1384, 733, 170, 140),
            ("RadarHUD", "Radar", 576, 640, 438, 264), ("Panel_Lower", "Ship panels", 9, 640, 363, 276), ("Lighting", "Cabin lighting", 244, 249, 251, 368),
            ("SpecialFX", "Ship systems", 437, 689, 139, 220), ("Settings", "Text & general", 1055, 35, 474, 174), ("Foot_HUD", "Suit & on foot", 1385, 231, 187, 250)
        };

        /// <summary>The setting whose colour represents each area.</summary>
        public static readonly Dictionary<string, string> AreaKey = new Dictionary<string, string>
        {
            ["Panel_UP"] = "x232", ["Reticle"] = "x58", ["CHUD_AHUD"] = "x55", ["ShieldsHolo"] = "x228", ["Power_Distributor"] = "x223", ["FuelBars"] = "x206",
            ["RadarHUD"] = "x237", ["Panel_Lower"] = "x204", ["Lighting"] = "x190", ["SpecialFX"] = "x39", ["Settings"] = "x77", ["Foot_HUD"] = "x31", [""] = "x77"
        };

        private const double SrcW = 1602, SrcH = 932;
        private static int w, h;
        private static byte[] baseRgb;
        private static float[] weight, bright;
        private static sbyte[] area;
        private WriteableBitmap bitmap;
        private int hoverArea = -1;
        public event Action<string> AreaClicked;
        public bool ShowLabels { get; set; } = true;

        private static void Prepare()
        {
            if (baseRgb != null) return;
            using (var s = typeof(HudPreview).Assembly.GetManifestResourceStream("EDToolbox.hud_preview.png"))
            {
                var bmp = new Bitmap(s);
                w = bmp.PixelSize.Width;
                h = bmp.PixelSize.Height;
                var buf = new byte[w * h * 4];
                unsafe
                {
                    fixed (byte* p = buf) bmp.CopyPixels(new PixelRect(0, 0, w, h), (IntPtr)p, buf.Length, w * 4);
                }

                var fmt = bmp.Format ?? PixelFormat.Bgra8888;
                var bgra = fmt == PixelFormat.Bgra8888;
                baseRgb = new byte[w * h * 3];
                weight = new float[w * h];
                bright = new float[w * h];
                area = new sbyte[w * h];
                for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    var r = buf[i * 4 + (bgra ? 2 : 0)];
                    var g = buf[i * 4 + 1];
                    var b = buf[i * 4 + (bgra ? 0 : 2)];
                    baseRgb[i * 3] = r;
                    baseRgb[i * 3 + 1] = g;
                    baseRgb[i * 3 + 2] = b;
                    var max = Math.Max(r, Math.Max(g, b)) / 255f;
                    var min = Math.Min(r, Math.Min(g, b)) / 255f;
                    var sat = max > 0 ? (max - min) / max : 0;
                    float hue = 0;
                    if (max - min > 1e-4f)
                    {
                        var rf = r / 255f;
                        var gf = g / 255f;
                        var bf = b / 255f;
                        if (rf >= gf && rf >= bf) hue = 60 * ((gf - bf) / (max - min));
                        else if (gf >= bf) hue = 60 * (2 + (bf - rf) / (max - min));
                        else hue = 60 * (4 + (rf - gf) / (max - min));
                        if (hue < 0) hue += 360;
                    }

                    // HUD orange: hue ~15-50°, saturated, not too dark
                    var hw = hue >= 8 && hue <= 55 ? 1f - Math.Max(0, Math.Abs(hue - 32) - 14) / 10f : 0;
                    var sw = Math.Max(0, Math.Min(1, (sat - 0.35f) / 0.3f));
                    var vw = Math.Max(0, Math.Min(1, (max - 0.12f) / 0.2f));
                    weight[i] = Math.Max(0, hw) * sw * vw;
                    bright[i] = max;
                    var sx = x * SrcW / w;
                    var sy = y * SrcH / h;
                    area[i] = -1;
                    for (var a = 0; a < Areas.Length; a++)
                        if (sx >= Areas[a].X && sx < Areas[a].X + Areas[a].W && sy >= Areas[a].Y && sy < Areas[a].Y + Areas[a].H)
                        {
                            area[i] = (sbyte)a;
                            break;
                        }
                }
            }
        }

        public static Color AreaColor(HudTheme t, string group)
        {
            if (!AreaKey.TryGetValue(group ?? "", out var key)) key = "x77";
            var e = t?.Elements.FirstOrDefault(x => x.IsColor && x.Keys[0] == key);
            if (e == null) return Color.FromRgb(255, 111, 0);
            var (_, r, g, b) = Edhm.Argb(e.Value);
            return Color.FromRgb(r, g, b);
        }

        public void Render(HudTheme theme)
        {
            Prepare();
            var colors = Areas.Select(a => AreaColor(theme, a.Group)).ToArray();
            var other = AreaColor(theme, "");
            if (bitmap == null) bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var fb = bitmap.Lock())
            {
                unsafe
                {
                    var dst = (byte*)fb.Address;
                    for (var y = 0; y < h; y++)
                    {
                        var row = dst + y * fb.RowBytes;
                        for (var x = 0; x < w; x++)
                        {
                            var i = y * w + x;
                            float r = baseRgb[i * 3], g = baseRgb[i * 3 + 1], b = baseRgb[i * 3 + 2];
                            var wgt = theme == null ? 0 : weight[i];
                            if (wgt > 0)
                            {
                                var c = area[i] >= 0 ? colors[area[i]] : other;
                                var k = Math.Min(1.25f, bright[i] * 1.2f);
                                var nr = Math.Min(255, c.R * k + 30 * k * k);
                                var ng = Math.Min(255, c.G * k + 30 * k * k);
                                var nb = Math.Min(255, c.B * k + 30 * k * k);
                                r += (nr - r) * wgt;
                                g += (ng - g) * wgt;
                                b += (nb - b) * wgt;
                            }

                            row[x * 4] = (byte)b;
                            row[x * 4 + 1] = (byte)g;
                            row[x * 4 + 2] = (byte)r;
                            row[x * 4 + 3] = 255;
                        }
                    }
                }
            }

            InvalidateVisual();
        }

        private Rect ImageRect()
        {
            if (w == 0) return default;
            var s = Math.Min(Bounds.Width / w, Bounds.Height / h);
            var iw = w * s;
            var ih = h * s;
            return new Rect((Bounds.Width - iw) / 2, (Bounds.Height - ih) / 2, iw, ih);
        }

        protected override Size MeasureOverride(Size available)
        {
            var width = double.IsInfinity(available.Width) ? 800 : available.Width;
            return new Size(width, width * SrcH / SrcW);
        }

        private int AreaAt(Point p)
        {
            var r = ImageRect();
            if (r.Width <= 0) return -1;
            var sx = (p.X - r.X) / r.Width * SrcW;
            var sy = (p.Y - r.Y) / r.Height * SrcH;
            for (var a = 0; a < Areas.Length; a++)
                if (sx >= Areas[a].X && sx < Areas[a].X + Areas[a].W && sy >= Areas[a].Y && sy < Areas[a].Y + Areas[a].H)
                    return a;
            return -1;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var a = AreaAt(e.GetPosition(this));
            if (a == hoverArea) return;
            hoverArea = a;
            Cursor = a >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            hoverArea = -1;
            InvalidateVisual();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var a = AreaAt(e.GetPosition(this));
            if (a >= 0) AreaClicked?.Invoke(Areas[a].Group);
        }

        public override void Render(DrawingContext ctx)
        {
            ctx.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
            if (bitmap == null) return;
            var r = ImageRect();
            ctx.DrawImage(bitmap, new Rect(0, 0, w, h), r);
            if (hoverArea >= 0 && ShowLabels)
            {
                var a = Areas[hoverArea];
                var s = r.Width / SrcW;
                var rect = new Rect(r.X + a.X * s, r.Y + a.Y * s, a.W * s, a.H * s);
                ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), new Pen(Brushes.White, 1.2) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) }, rect, 6, 6);
                var text = new FormattedText(a.Title + " · click to edit", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Kit.Font), 12, Brushes.White);
                var bg = new Rect(rect.X, Math.Max(r.Y, rect.Y - 22), text.Width + 14, 20);
                ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xD0, 0, 0, 0)), null, bg, 6, 6);
                ctx.DrawText(text, new Point(bg.X + 7, bg.Y + 2));
            }
        }
    }

    /// <summary>The live preview in its own window: follows the editor while you change things.</summary>
    public class HudPreviewWindow : Window
    {
        public readonly HudPreview Preview = new HudPreview();
        private readonly TextBlock caption = Kit.Dim("", 12);

        public HudPreviewWindow()
        {
            Title = "ED Toolbox · HUD preview";
            Width = 1240;
            Height = 800;
            Background = Look.Bg;
            FontFamily = Kit.Font;
            TitleBar.Attach(this);
            var root = new DockPanel { Margin = new Thickness(18) };
            var top = Kit.V(2, Kit.H("HUD preview", 18), caption);
            top.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(top, Avalonia.Controls.Dock.Top);
            root.Children.Add(top);
            root.Children.Add(new Border { CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = Preview });
            Content = root;
        }

        public void Show(HudTheme t, string note)
        {
            caption.Text = (t?.Name ?? "") + (note != null ? " · " + note : "") + " · approximate: the main colour of each HUD area";
            Preview.Render(t);
        }
    }
}
