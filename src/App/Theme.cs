using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using EDEngineer.Outfitting.Engine;
using Newtonsoft.Json;

namespace EDToolbox
{
    public class ColorScheme
    {
        public string Name;
        public Color Accent;
        public Color Second;

        public ColorScheme(string name, uint accent, uint second)
        {
            Name = name;
            Accent = Color.FromUInt32(0xFF000000 | accent);
            Second = Color.FromUInt32(0xFF000000 | second);
        }

        public static readonly List<ColorScheme> Presets = new List<ColorScheme>
        {
            new ColorScheme("Calm Green", 0x34C37A, 0x8FE3B8),
            new ColorScheme("Elite Orange", 0xFF8A1F, 0xFFC27A),
            new ColorScheme("Ice Blue", 0x38BDF8, 0x9ADCFB),
            new ColorScheme("Cobalt", 0x4F7CFF, 0xA3B8FF),
            new ColorScheme("Violet Haze", 0x9B7BFF, 0xCDBDFF),
            new ColorScheme("Amber", 0xF2B33D, 0xF8D892),
            new ColorScheme("Crimson", 0xEF4E5E, 0xF7A3AC),
            new ColorScheme("Steel Grey", 0x8C9AAE, 0xC5CDD8)
        };

        public static ColorScheme Find(string name) => Presets.FirstOrDefault(p => p.Name == name) ?? Presets[0];
    }

    /// <summary>
    /// Palette as shared, mutable brushes: every control uses these instances, so switching dark / light or the colour
    /// scheme recolours the whole app instantly (no restyling pass needed).
    /// </summary>
    public static class Look
    {
        public class Settings
        {
            public bool Dark { get; set; } = true;
            public string Scheme { get; set; } = ColorScheme.Presets[0].Name;
            public double Scale { get; set; } = 1.0;
            public string JournalFolder { get; set; }
            public int HistoryDays { get; set; } = 14;
            public string Page { get; set; } = "overview";
            public List<TileDef> Overview { get; set; }
            public bool OverviewLocked { get; set; } = true;
            public string OutfittingView { get; set; } = "plan";
        }

        public static Settings Current { get; private set; } = new Settings();
        public static bool Dark => Current.Dark;
        public static ColorScheme Scheme => ColorScheme.Find(Current.Scheme);
        public static readonly double[] Scales = { 0.9, 1.0, 1.1, 1.25, 1.4, 1.5 };
        public static event Action Changed;
        public static event Action ScaleChanged;

        public static readonly SolidColorBrush Bg = new SolidColorBrush();
        public static readonly SolidColorBrush Surface = new SolidColorBrush();
        public static readonly SolidColorBrush Surface2 = new SolidColorBrush();
        public static readonly SolidColorBrush Hover = new SolidColorBrush();
        public static readonly SolidColorBrush Line = new SolidColorBrush();
        public static readonly SolidColorBrush Text = new SolidColorBrush();
        public static readonly SolidColorBrush Dim = new SolidColorBrush();
        public static readonly SolidColorBrush Faint = new SolidColorBrush();
        public static readonly SolidColorBrush Accent = new SolidColorBrush();
        public static readonly SolidColorBrush AccentText = new SolidColorBrush();
        public static readonly SolidColorBrush AccentSoft = new SolidColorBrush();
        public static readonly SolidColorBrush OnAccent = new SolidColorBrush();
        public static readonly SolidColorBrush Second = new SolidColorBrush();
        public static readonly SolidColorBrush ActivePill = new SolidColorBrush();
        public static readonly SolidColorBrush OnActivePill = new SolidColorBrush();
        public static readonly SolidColorBrush Hatch = new SolidColorBrush();
        public static readonly SolidColorBrush Good = new SolidColorBrush();
        public static readonly SolidColorBrush Bad = new SolidColorBrush();
        public static readonly SolidColorBrush Warn = new SolidColorBrush();
        public static readonly SolidColorBrush Info = new SolidColorBrush();
        public static readonly SolidColorBrush Purple = new SolidColorBrush();
        public static readonly SolidColorBrush GoodSoft = new SolidColorBrush();
        public static readonly SolidColorBrush BadSoft = new SolidColorBrush();
        public static readonly SolidColorBrush WarnSoft = new SolidColorBrush();
        public static readonly SolidColorBrush InfoSoft = new SolidColorBrush();
        public static readonly SolidColorBrush Shadow = new SolidColorBrush();
        public static readonly SolidColorBrush Overlay = new SolidColorBrush(Color.FromArgb(0xC8, 0x0B, 0x0D, 0x12));

        public static Color ShadowColor => Dark ? Color.FromArgb(0x50, 0, 0, 0) : Color.FromArgb(0x16, 0x20, 0x28, 0x3A);
        public static BoxShadows CardShadow => new BoxShadows(new BoxShadow { OffsetY = Dark ? 4 : 6, Blur = Dark ? 18 : 24, Color = ShadowColor });

        public static FluentTheme Fluent;

        private static string SettingsPath => Path.Combine(BuildStore.Folder, "toolbox-ui.json");

        public static void Load()
        {
            try
            {
                if (File.Exists(SettingsPath)) Current = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(SettingsPath)) ?? new Settings();
            }
            catch
            {
                Current = new Settings();
            }

            if (!Scales.Contains(Current.Scale)) Current.Scale = 1.0;
            Apply();
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(BuildStore.Folder);
                File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(Current, Formatting.Indented));
            }
            catch
            {
                // read-only folder
            }
        }

        public static void SetDark(bool dark)
        {
            Current.Dark = dark;
            Save();
            Apply();
        }

        public static void SetScheme(string name)
        {
            Current.Scheme = ColorScheme.Find(name).Name;
            Save();
            Apply();
        }

        public static void SetScale(double scale)
        {
            Current.Scale = scale;
            Save();
            ScaleChanged?.Invoke();
        }

        private static Color Rgb(uint rgb) => Color.FromUInt32(0xFF000000 | rgb);
        private static Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

        public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        private static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

        public static void Apply()
        {
            var s = Scheme;
            var dark = Current.Dark;
            if (dark)
            {
                Bg.Color = Rgb(0x0E1014);
                Surface.Color = Rgb(0x171A20);
                Surface2.Color = Rgb(0x20242C);
                Hover.Color = Rgb(0x262B34);
                Line.Color = Rgb(0x2A2F39);
                Text.Color = Rgb(0xECEEF2);
                Dim.Color = Rgb(0x8E96A3);
                Faint.Color = Rgb(0x5C6370);
                Hatch.Color = Rgb(0x343A45);
                AccentText.Color = Mix(s.Accent, Colors.White, 0.28);
                ActivePill.Color = s.Accent;
            }
            else
            {
                Bg.Color = Rgb(0xEDEFF3);
                Surface.Color = Rgb(0xFFFFFF);
                Surface2.Color = Rgb(0xF3F4F7);
                Hover.Color = Rgb(0xE8EAEF);
                Line.Color = Rgb(0xE2E5EA);
                Text.Color = Rgb(0x16191E);
                Dim.Color = Rgb(0x767D88);
                Faint.Color = Rgb(0xA4AAB3);
                Hatch.Color = Rgb(0xD5D9E0);
                AccentText.Color = Mix(s.Accent, Colors.Black, 0.32);
                ActivePill.Color = Rgb(0x1B1E24);
            }

            Accent.Color = s.Accent;
            Second.Color = s.Second;
            AccentSoft.Color = A(s.Accent, (byte)(dark ? 0x2A : 0x24));
            OnAccent.Color = Luma(s.Accent) > 0.55 ? Rgb(0x111318) : Colors.White;
            OnActivePill.Color = dark ? OnAccent.Color : Colors.White;
            Good.Color = dark ? Rgb(0x4ADE80) : Rgb(0x16A34A);
            Bad.Color = dark ? Rgb(0xF87171) : Rgb(0xDC2626);
            Warn.Color = dark ? Rgb(0xFBBF24) : Rgb(0xB7791F);
            Info.Color = dark ? Rgb(0x60A5FA) : Rgb(0x2563EB);
            Purple.Color = dark ? Rgb(0xC084FC) : Rgb(0x7E3AF2);
            GoodSoft.Color = A(Good.Color, 0x26);
            BadSoft.Color = A(Bad.Color, 0x26);
            WarnSoft.Color = A(Warn.Color, 0x26);
            InfoSoft.Color = A(Info.Color, 0x26);
            Shadow.Color = ShadowColor;

            if (Application.Current != null)
            {
                Application.Current.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
                if (Fluent != null)
                {
                    foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                    {
                        if (!Fluent.Palettes.TryGetValue(variant, out var palette)) Fluent.Palettes[variant] = palette = new ColorPaletteResources();
                        palette.Accent = s.Accent;
                    }
                }
            }

            Changed?.Invoke();
        }
    }
}
