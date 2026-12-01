using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Settings flyout from the ⚙ button: appearance, colour scheme, UI size, journal folder, history.</summary>
    public static class SettingsPanel
    {
        public static void Show(Control at)
        {
            var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = Build(at) };
            flyout.ShowAt(at);
        }

        /// <summary>Commanders who helped build and test ED Toolbox (shown under Credits).</summary>
        private static readonly string[] Contributors = { "CMDR Cro Punisher", "CMDR MateMistic", "CMDR Ra'cci" };

        private static Control Section(string title, Control body) => V(10, T(title.ToUpperInvariant(), 10.5, Look.Faint, FontWeight.SemiBold, false), body);

        public static Control Build(Control owner)
        {
            var root = new StackPanel { Spacing = 22, Width = 440 };
            root.Children.Add(Dock(Chip("v" + (typeof(SettingsPanel).Assembly.GetName().Version is System.Version ver ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "2")), H("Settings", 20)));

            var mode = new Segmented(new[] { ("dark", "☾  Dark"), ("light", "☀  Light") }, Look.Dark ? "dark" : "light");
            mode.BoxShadow = default;
            mode.Background = Look.Surface2;
            mode.Changed += k => Look.SetDark(k == "dark");
            root.Children.Add(Section("Appearance", mode));

            var swatches = new WrapPanel();
            foreach (var s in ColorScheme.Presets)
            {
                var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(s.Accent) };
                var dot2 = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(s.Second), Margin = new Thickness(-8, 12, 0, 0) };
                var label = T(s.Name, 12.5, Look.Text, FontWeight.Medium, false);
                label.VerticalAlignment = VerticalAlignment.Center;
                var tap = new Tap { Child = Hz(10, Hz(0, dot, dot2), label), Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(14), Width = 210, Margin = new Thickness(0, 0, 6, 6), Normal = Look.Surface2, ActiveBrush = Look.AccentSoft };
                tap.Active = s.Name == Look.Scheme.Name;
                var name = s.Name;
                tap.Click += () =>
                {
                    Look.SetScheme(name);
                    foreach (var t in swatches.Children.OfType<Tap>()) t.Active = false;
                    tap.Active = true;
                };
                swatches.Children.Add(tap);
            }

            root.Children.Add(Section("Colour scheme", swatches));

            var size = new Segmented(Look.Scales.Select(x => (x.ToString("0.##"), $"{x * 100:0}%")), Look.Current.Scale.ToString("0.##"), 12);
            size.BoxShadow = default;
            size.Background = Look.Surface2;
            size.Changed += k => Look.SetScale(double.Parse(k, System.Globalization.CultureInfo.InvariantCulture));
            root.Children.Add(Section("UI size", size));

            var folder = Input("Default: Saved Games\\Frontier Developments\\Elite Dangerous", Look.Current.JournalFolder);
            var browse = Btn("Browse…", async () =>
            {
                var top = TopLevel.GetTopLevel(owner);
                if (top == null) return;
                var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Elite Dangerous journal folder", AllowMultiple = false });
                var path = picked.FirstOrDefault()?.TryGetLocalPath();
                if (path != null) folder.Text = path;
            });
            var apply = Btn("Apply", () =>
            {
                Look.Current.JournalFolder = string.IsNullOrWhiteSpace(folder.Text) ? null : folder.Text.Trim();
                Look.Save();
            }, BtnKind.Primary);
            var exists = Directory.Exists(App.JournalFolder);
            root.Children.Add(Section("Journal folder", V(8, folder, Hz(8, browse, apply),
                Kit.Dim(exists ? "Reading: " + App.JournalFolder : "Folder not found: " + App.JournalFolder, 11.5),
                Kit.Dim("A new folder is used after restarting ED Toolbox.", 11.5))));

            var days = new Segmented(new[] { 7, 14, 30, 90, 365 }.Select(d => (d.ToString(), d == 365 ? "1 year" : d + " days")), LiveJournal.Instance.Settings.HistoryDays.ToString(), 12);
            days.BoxShadow = default;
            days.Background = Look.Surface2;
            days.Changed += k =>
            {
                Look.Current.HistoryDays = int.Parse(k);
                Look.Save();
                LiveJournal.Instance.Reload(Look.Current.HistoryDays);
            };
            root.Children.Add(Section("Journal history", V(8, days, Kit.Dim("How far back exploration, exobiology and the activity charts read. Visited systems always use your full history.", 11.5))));

            root.Children.Add(Section("Data", V(8,
                Hz(8, Btn("Open data folder", () => Open(BuildStore.Folder), BtnKind.Ghost), Btn("Open journal folder", () => Open(App.JournalFolder), BtnKind.Ghost)),
                Kit.Dim("ED Toolbox only reads the game's journals; nothing is sent anywhere unless you enable Inara on the Commander page.", 11.5))));

            var crew = V(6, Contributors.Select(n => (Control)T(n, 12.5, Look.Text, FontWeight.Medium, false)).ToArray());
            root.Children.Add(Section("Credits", V(8,
                Kit.Dim("Contributors and testers", 11.5),
                crew,
                Kit.Dim("Thanks for flying with it, breaking it and helping fix it. o7", 11.5))));
            return Scroll(root);
        }
    }
}
