using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using Newtonsoft.Json;

namespace EDToolbox
{
    /// <summary>The overlays' colours and layout. Saved in toolbox-overlay-style.json.</summary>
    public class OverlayTheme
    {
        public string Preset { get; set; } = "teal";
        public string Layout { get; set; } = "panel";   // panel, card, bracket, minimal
        public bool MonoHeaders { get; set; } = true;
        public string Background { get; set; } = "#0C1A20";
        public double BackgroundOpacity { get; set; } = 0.78;
        public string Line { get; set; } = "#36B88C";
        public string Text { get; set; } = "#C9E8EE";
        public string Dim { get; set; } = "#84A8B0";
        public string Good { get; set; } = "#5CE0A2";
        public string Bad { get; set; } = "#FF6B6B";
        public string Gold { get; set; } = "#FFD25A";
        public string Accent { get; set; } = "#C99BFF";

        /// <summary>0 = the theme's own colours, 1 = the line, text and glass take your HUD's colours.</summary>
        public double HudMatch { get; set; }

        public OverlayTheme Clone() => (OverlayTheme)MemberwiseClone();
    }

    /// <summary>
    /// Applies the overlay theme: brushes every overlay shares (so they recolour live), and the frame layout. The HUD
    /// colour match reads your EDHM theme (main text and panel lines) or, without EDHM, the game's colour matrix.
    /// </summary>
    public static class OverlayStyle
    {
        public static readonly SolidColorBrush Bg = new SolidColorBrush(), Line = new SolidColorBrush(), Edge = new SolidColorBrush();
        public static event Action Changed;
        private static OverlayTheme theme;
        private static string FilePath => Path.Combine(BuildStore.Folder, "toolbox-overlay-style.json");

        public static readonly List<(string Key, string Name, OverlayTheme Theme)> Presets = new List<(string, string, OverlayTheme)>
        {
            ("teal", "Elite teal", new OverlayTheme()),
            ("orange", "Classic orange", new OverlayTheme { Preset = "orange", Background = "#1A0E04", Line = "#FF8A00", Text = "#FFB347", Dim = "#B87A30", Good = "#9CE35A", Bad = "#FF5A4A", Gold = "#FFE08A", Accent = "#FF9AE0" }),
            ("ice", "Ice blue", new OverlayTheme { Preset = "ice", Background = "#08121E", Line = "#4FA9FF", Text = "#D8ECFF", Dim = "#8FA9C4", Good = "#6EE7FF", Bad = "#FF6B8A", Gold = "#FFD86E", Accent = "#B8A2FF" }),
            ("phosphor", "Green phosphor", new OverlayTheme { Preset = "phosphor", Background = "#041208", Line = "#39FF7A", Text = "#B8FFC8", Dim = "#5FA874", Good = "#39FF7A", Bad = "#FF5F5F", Gold = "#E8FF6A", Accent = "#7AFFE0" }),
            ("violet", "Imperial violet", new OverlayTheme { Preset = "violet", Background = "#120A1E", Line = "#A86BFF", Text = "#E6D8FF", Dim = "#9A86B8", Good = "#7CF0C0", Bad = "#FF6B9A", Gold = "#FFD66E", Accent = "#FF9AE6" }),
            ("red", "Red alert", new OverlayTheme { Preset = "red", Background = "#1A0606", Line = "#FF4040", Text = "#FFD0C8", Dim = "#B88A84", Good = "#7CE38A", Bad = "#FF5050", Gold = "#FFC84A", Accent = "#FF9AC8" }),
            ("white", "Clean white", new OverlayTheme { Preset = "white", Background = "#0E1014", Line = "#E8ECF2", Text = "#F2F4F7", Dim = "#A9B0BC", Good = "#5EE896", Bad = "#FF6B6B", Gold = "#FFD25A", Accent = "#C99BFF", MonoHeaders = false })
        };

        public static readonly (string Key, string Name)[] Layouts = { ("panel", "Panel"), ("card", "Card"), ("bracket", "Bracket"), ("minimal", "Minimal") };

        public static OverlayTheme Theme
        {
            get
            {
                if (theme == null)
                {
                    try { theme = File.Exists(FilePath) ? JsonConvert.DeserializeObject<OverlayTheme>(File.ReadAllText(FilePath)) : null; }
                    catch { theme = null; }
                    theme = theme ?? new OverlayTheme();
                    Apply(false);
                }

                return theme;
            }
        }

        public static FontFamily HeaderFont => Theme.MonoHeaders ? OverlayWindow.Mono : Kit.Font;

        public static void Set(OverlayTheme t)
        {
            theme = t;
            Apply(true);
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(BuildStore.Folder);
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(Theme, Formatting.Indented));
            }
            catch
            {
                // best effort
            }
        }

        public static Color Parse(string hex, Color fallback)
        {
            try { return Color.Parse(hex); }
            catch { return fallback; }
        }

        public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        private static Color Mix(Color a, Color b, double t) =>
            Color.FromArgb(255, (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

        private static (Color main, Color text, string source)? hudCache;
        private static DateTime hudRead;

        /// <summary>Your HUD's main colours: EDHM panel lines + main text, or the game's colour matrix applied to the stock orange.</summary>
        public static (Color main, Color text, string source)? HudColors(bool refresh = false)
        {
            if (!refresh && hudCache.HasValue && (DateTime.UtcNow - hudRead).TotalMinutes < 2) return hudCache;
            hudRead = DateTime.UtcNow;
            try
            {
                if (Edhm.Installed)
                {
                    var cur = Edhm.Current();
                    Color C(string key, Color fb)
                    {
                        var e = cur?.Elements.FirstOrDefault(x => x.IsColor && x.Keys[0] == key);
                        if (e == null) return fb;
                        var (_, r, g, b) = Edhm.Argb(e.Value);
                        return Color.FromRgb(r, g, b);
                    }

                    hudCache = (C("x204", Color.FromRgb(255, 111, 0)), C("x77", Color.FromRgb(255, 170, 60)), "your EDHM theme (panel lines and main text)");
                    return hudCache;
                }

                var m = Edhm.ReadMatrix();
                var (r1, g1, b1) = Edhm.ApplyMatrix(m, 255, 111, 0);
                var (r2, g2, b2) = Edhm.ApplyMatrix(m, 255, 170, 60);
                var identity = m[0][0] == 1 && m[1][1] == 1 && m[2][2] == 1 && m[0][1] == 0 && m[0][2] == 0 && m[1][0] == 0 && m[1][2] == 0 && m[2][0] == 0 && m[2][1] == 0;
                hudCache = (Color.FromRgb(r1, g1, b1), Color.FromRgb(r2, g2, b2), identity ? "the game's default orange HUD" : "the game's HUD colour matrix");
                return hudCache;
            }
            catch
            {
                hudCache = null;
                return null;
            }
        }

        /// <summary>Pushes the theme into the shared brushes (overlays recolour at once) and tells the windows to re-layout.</summary>
        public static void Apply(bool raise)
        {
            var t = theme ?? new OverlayTheme();
            var line = Parse(t.Line, Color.FromRgb(0x36, 0xB8, 0x8C));
            var text = Parse(t.Text, Colors.White);
            var dim = Parse(t.Dim, Colors.Gray);
            var bg = Parse(t.Background, Color.FromRgb(0x0C, 0x1A, 0x20));
            if (t.HudMatch > 0.001 && HudColors() is var hc && hc.HasValue)
            {
                var k = Math.Max(0, Math.Min(1, t.HudMatch));
                line = Mix(line, hc.Value.main, k);
                text = Mix(text, hc.Value.text, k);
                dim = Mix(dim, Mix(hc.Value.text, Color.FromRgb(0x60, 0x60, 0x60), 0.45), k);
                bg = Mix(bg, Mix(Color.FromRgb(0x06, 0x07, 0x0A), hc.Value.main, 0.10), k);
            }

            var alpha = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, t.Layout == "minimal" ? t.BackgroundOpacity * 0.45 : t.BackgroundOpacity)));
            Bg.Color = Color.FromArgb(alpha, bg.R, bg.G, bg.B);
            Line.Color = line;
            Edge.Color = Color.FromArgb(0x60, line.R, line.G, line.B);
            Set(OverlayWindow.Ink, text);
            Set(OverlayWindow.InkDim, dim);
            Set(OverlayWindow.InkGood, Parse(t.Good, Colors.LightGreen));
            Set(OverlayWindow.InkBad, Parse(t.Bad, Colors.IndianRed));
            Set(OverlayWindow.InkGold, Parse(t.Gold, Colors.Gold));
            Set(OverlayWindow.InkPurple, Parse(t.Accent, Colors.Plum));
            Set(OverlayWindow.InkLine, line);
            if (raise) Changed?.Invoke();
        }

        private static void Set(IBrush brush, Color c)
        {
            if (brush is SolidColorBrush s) s.Color = c;
        }

        /// <summary>Builds the frame around an overlay's content in the chosen layout.</summary>
        public static void Decorate(Border frame, Control hint, Control content)
        {
            var t = Theme;
            var top = new Border { Height = 2, Background = Line, Margin = new Thickness(0, 0, 0, 6) };
            var bottom = new Border { Height = 2, Background = Line, Margin = new Thickness(0, 6, 0, 0) };
            var stack = new StackPanel();
            if (hint != null)
            {
                if (hint.Parent is Panel old) old.Children.Remove(hint);
                stack.Children.Add(hint);
            }

            if (content.Parent is Panel oldParent) oldParent.Children.Remove(content);
            frame.Child = null;
            frame.Background = Bg;
            switch (t.Layout)
            {
                case "card":
                    frame.BorderBrush = Line;
                    frame.BorderThickness = new Thickness(1.5);
                    frame.CornerRadius = new CornerRadius(14);
                    frame.Padding = new Thickness(14, 10, 14, 12);
                    stack.Children.Add(content);
                    break;
                case "bracket":
                    frame.BorderBrush = Line;
                    frame.BorderThickness = new Thickness(3, 0, 0, 0);
                    frame.CornerRadius = new CornerRadius(0);
                    frame.Padding = new Thickness(14, 8, 14, 8);
                    var tick = new Border { Height = 2, Width = 26, Background = Line, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Margin = new Thickness(-14, 0, 0, 6) };
                    var tick2 = new Border { Height = 2, Width = 26, Background = Line, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Margin = new Thickness(-14, 6, 0, 0) };
                    stack.Children.Add(tick);
                    stack.Children.Add(content);
                    stack.Children.Add(tick2);
                    break;
                case "minimal":
                    frame.BorderBrush = null;
                    frame.BorderThickness = new Thickness(0);
                    frame.CornerRadius = new CornerRadius(8);
                    frame.Padding = new Thickness(10, 6, 10, 6);
                    stack.Children.Add(content);
                    break;
                default:
                    frame.BorderBrush = Edge;
                    frame.BorderThickness = new Thickness(1);
                    frame.CornerRadius = new CornerRadius(3);
                    frame.Padding = new Thickness(12, 4, 12, 4);
                    stack.Children.Add(top);
                    stack.Children.Add(content);
                    stack.Children.Add(bottom);
                    break;
            }

            frame.Child = stack;
        }
    }
}
