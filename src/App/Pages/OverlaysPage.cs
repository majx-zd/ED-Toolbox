using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Every in-game overlay in one place: on/off, size, opacity, position, and a live preview of each.</summary>
    public class OverlaysPage : Page
    {
        private readonly StackPanel body = new StackPanel { Spacing = 16 };
        private readonly (string id, string title, string what, Action<StackPanel> fill)[] overlays =
        {
            (OverlayContent.TargetId, "Target", "what you have locked: ship (pilot, bounty, legal, shields, hull), station (pads, services, traders, shipyard), body (value, bio, gravity) or the next system", OverlayContent.Target),
            (OverlayContent.ContactsId, "Contacts", "what's around you without opening the contacts panel: ships you targeted, that scanned, interdicted or attacked you or spoke in local; and the system's stations, carriers, conflict zones, resource sites and signal sources with time left", OverlayContent.Target),
            (OverlayContent.ExploreId, "Exploration", "the system's scan progress, the bodies worth mapping or sampling, and the next jump", OverlayContent.Explore),
            (OverlayContent.SrvId, "Surface / exobiology", "sample distances, species and points of interest on the planet", OverlayContent.Srv),
            (OverlayContent.MiningId, "Mining", "the last prospected asteroid, your cargo hold (used, free, capacity), the refinery as it refines, your mining session, and in the Rhino a radar to park on the deposit", OverlayContent.Mining),
            (OverlayContent.PickupsId, "Pickup toast", "a short note for a few seconds when you collect materials, data, cargo or suit items, with how many you now have", OverlayContent.PickupToasts),
            (OverlayContent.CollectedId, "Collected this session", "materials and cargo you collected since loading the game, next to what you have in storage", OverlayContent.CollectedSession),
            (OverlayContent.CompassId, "Compass", "a heading tape with degrees at the top of the screen while you fly, drive or walk near a planet (not in supercruise or a jump). Elite only reports your heading near planets, so in rings and deep space it hides itself", OverlayContent.Compass)
        };
        private readonly StackPanel[] previews;
        private readonly Border[] frames;
        private readonly StackPanel[] contents;
        private readonly StackPanel appearance = new StackPanel { Spacing = 12 };

        public override string Title => "Overlays";
        public override string Subtitle => "Shown over Elite in Borderless or Windowed mode, or in your headset with VR mode. Move unlocks dragging; Lock makes it click-through again.";

        // ------------------------------------------------------------------ VR

        private static Control VrCard()
        {
            var s = VrOverlays.Settings;
            var on = new ToggleSwitch { IsChecked = s.Enabled, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
            var status = T(VrOverlays.Status, 12.5, Look.Dim, FontWeight.Medium, false);
            status.VerticalAlignment = VerticalAlignment.Center;
            var monitor = new CheckBox { Content = "Also show on the monitor", IsChecked = s.ShowOnMonitor, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(monitor, "Off: while SteamVR is connected the overlays only appear in the headset");
            on.IsCheckedChanged += (o, e) => VrOverlays.SetEnabled(on.IsChecked == true);
            monitor.IsCheckedChanged += (o, e) =>
            {
                VrOverlays.Settings.ShowOnMonitor = monitor.IsChecked == true;
                VrOverlays.Save();
                OverlayManager.RefreshAll();
            };

            void Paint()
            {
                status.Text = VrOverlays.Status;
                status.Foreground = VrOverlays.Connected ? OverlayWindow.InkGood : Look.Dim;
                monitor.IsVisible = VrOverlays.Settings.Enabled;
            }

            Paint();
            VrOverlays.StatusChanged += () => Ui(Paint);

            var help = Kit.Dim("Draws every overlay that is switched on as a panel in your headset, using SteamVR's overlay system. Works with any headset "
                + "as long as Elite runs through SteamVR (if Steam asks how to launch, pick SteamVR mode). Oculus / Meta mode can't show them. "
                + "Panels sit in the cockpit relative to your seat: recentre your view in Elite (or SteamVR) and they come with you. "
                + "Each overlay below gets VR sliders for its spot, distance and size; they move live, so you can tune them with the headset on "
                + "(the SteamVR dashboard shows your desktop).", 11.5);
            help.TextWrapping = TextWrapping.Wrap;
            help.MaxWidth = 760;
            help.HorizontalAlignment = HorizontalAlignment.Left;
            var head = Hz(12, T("VR mode (SteamVR)", 14, Look.Text, FontWeight.SemiBold, false), on, status);
            head.VerticalAlignment = VerticalAlignment.Center;
            return Card(V(8, head, help, monitor), 16);
        }

        public OverlaysPage()
        {
            previews = new StackPanel[overlays.Length];
            frames = new Border[overlays.Length];
            contents = new StackPanel[overlays.Length];
            body.Children.Add(Card(appearance, 20));
            body.Children.Add(VrCard());
            for (var i = 0; i < overlays.Length; i++)
            {
                var o = overlays[i];
                previews[i] = new StackPanel { Spacing = 2 };
                var frame = new Border { MinWidth = 360, HorizontalAlignment = HorizontalAlignment.Left };
                frames[i] = frame;
                OverlayStyle.Decorate(frame, null, previews[i]);
                var preview = new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromRgb(0x05, 0x08, 0x10), 0), new GradientStop(Color.FromRgb(0x14, 0x18, 0x2A), 1) } }, CornerRadius = new CornerRadius(14), Padding = new Thickness(18), Child = frame };
                contents[i] = new StackPanel { Spacing = 8 };
                var editorCard = Card(contents[i], 16);
                body.Children.Add(V(10, OverlayManager.Controls(o.id, o.what, o.title + " overlay"),
                    Cols("*,auto", 16, editorCard, V(6, Kit.Dim($"Preview: {o.title} (what it shows right now)", 11.5), preview))));
                BuildContents(i);
            }

            Content = Scroll(body);
            BuildAppearance();
            OverlayStyle.Changed += () =>
            {
                for (var i = 0; i < frames.Length; i++) OverlayStyle.Decorate(frames[i], null, previews[i]);
                Fill();
            };
            Live(Fill, f => LiveJournal.Instance.Changed += f, f => LiveJournal.Instance.StatusChanged += f, f => TargetTracker.Instance.Changed += f, f => OverlayContent.Updated += f, f => PickupTracker.Instance.Changed += f);
        }

        // ------------------------------------------------------------------ appearance

        private void Changed(bool rebuild = false)
        {
            OverlayStyle.Apply(true);
            OverlayStyle.Save();
            if (rebuild) BuildAppearance();
        }

        private Control ColorBox(string label, Func<OverlayTheme, string> get, Action<OverlayTheme, string> set)
        {
            var t = OverlayStyle.Theme;
            var c = OverlayStyle.Parse(get(t), Colors.Gray);
            var swatch = new Border { Width = 26, Height = 22, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(c), BorderBrush = Look.Line, BorderThickness = new Thickness(1) };
            var box = Input("#RRGGBB", OverlayStyle.Hex(c), 96);
            box.TextChanged += (s, e) =>
            {
                var txt = (box.Text ?? "").Trim();
                if (!txt.StartsWith("#")) txt = "#" + txt;
                if (txt.Length != 7) return;
                try
                {
                    var col = Color.Parse(txt);
                    swatch.Background = new SolidColorBrush(col);
                    set(OverlayStyle.Theme, txt);
                    OverlayStyle.Theme.Preset = "custom";
                    Changed();
                }
                catch
                {
                    // still typing
                }
            };

            // quick picks from the presets' colours
            var picks = new WrapPanel { MaxWidth = 150 };
            foreach (var pr in OverlayStyle.Presets.Select(x => get(x.Theme)).Distinct().Take(7))
            {
                var hex = pr;
                var dot = new Tap { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Padding = new Thickness(0), Normal = new SolidColorBrush(OverlayStyle.Parse(hex, Colors.Gray)), Margin = new Thickness(0, 0, 4, 4) };
                dot.Paint();
                dot.Click += () => box.Text = hex;
                picks.Children.Add(dot);
            }

            var head = T(label, 12, Look.Dim, FontWeight.Medium, false);
            return V(4, head, Hz(6, swatch, box), picks);
        }

        private void BuildAppearance()
        {
            appearance.Children.Clear();
            var t = OverlayStyle.Theme;
            appearance.Children.Add(CardHeader("Appearance", "Colours and layout for every overlay. Changes show at once, in game too.", Btn("Reset", () =>
            {
                OverlayStyle.Set(OverlayStyle.Presets[0].Theme.Clone());
                OverlayStyle.Save();
                BuildAppearance();
            }, BtnKind.Ghost)));

            // presets
            var presets = new WrapPanel();
            foreach (var (key, name, theme) in OverlayStyle.Presets)
            {
                var th = theme;
                var bar = new Border { Height = 3, Background = new SolidColorBrush(OverlayStyle.Parse(th.Line, Colors.Gray)), Margin = new Thickness(0, 0, 0, 5) };
                var sample = V(2, bar, new TextBlock { Text = name, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(OverlayStyle.Parse(th.Text, Colors.White)) },
                    new TextBlock { Text = "12.4M cr", FontSize = 11.5, Foreground = new SolidColorBrush(OverlayStyle.Parse(th.Gold, Colors.Gold)) });
                var tile = new Tap
                {
                    Child = sample, Width = 128, Padding = new Thickness(10, 6, 10, 8), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 8),
                    Normal = new SolidColorBrush(OverlayStyle.Parse(th.Background, Colors.Black)), BorderBrush = t.Preset == key ? Look.Text : new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), BorderThickness = new Thickness(t.Preset == key ? 2 : 1)
                };
                tile.Paint();
                tile.Click += () =>
                {
                    var n = th.Clone();
                    n.Layout = OverlayStyle.Theme.Layout;
                    n.BackgroundOpacity = OverlayStyle.Theme.BackgroundOpacity;
                    n.HudMatch = OverlayStyle.Theme.HudMatch;
                    OverlayStyle.Set(n);
                    OverlayStyle.Save();
                    BuildAppearance();
                };
                presets.Children.Add(tile);
            }

            appearance.Children.Add(V(6, T("Preset themes", 13, Look.Text, FontWeight.SemiBold, false), presets));

            // layout + font
            var layout = new Segmented(OverlayStyle.Layouts.Select(l => (l.Key, l.Name)), t.Layout, 12);
            layout.Changed += k =>
            {
                OverlayStyle.Theme.Layout = k;
                Changed();
            };
            var mono = new CheckBox { Content = "Monospace headers", IsChecked = t.MonoHeaders, VerticalAlignment = VerticalAlignment.Center };
            mono.IsCheckedChanged += (s, e) =>
            {
                OverlayStyle.Theme.MonoHeaders = mono.IsChecked == true;
                Changed();
            };
            var opacity = new Slider { Minimum = 0, Maximum = 1, Value = t.BackgroundOpacity, Width = 160, VerticalAlignment = VerticalAlignment.Center };
            opacity.ValueChanged += (s, e) =>
            {
                OverlayStyle.Theme.BackgroundOpacity = Math.Round(opacity.Value, 2);
                Changed();
            };
            var row = new WrapPanel();
            foreach (var c in new Control[] { T("Layout", 12.5, Look.Dim, FontWeight.Medium, false), layout, T("Glass", 12.5, Look.Dim, FontWeight.Medium, false), opacity, mono })
            {
                c.Margin = new Thickness(0, 0, 12, 6);
                c.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(c);
            }

            appearance.Children.Add(V(6, T("Layout", 13, Look.Text, FontWeight.SemiBold, false), row, Kit.Dim("Panel: green lines like the game's side panels · Card: rounded with an outline · Bracket: a HUD bracket on the left · Minimal: text on faint glass", 11.5)));

            // match HUD colours
            var hud = OverlayStyle.HudColors(true);
            var match = new Slider { Minimum = 0, Maximum = 1, Value = t.HudMatch, Width = 220, VerticalAlignment = VerticalAlignment.Center };
            var pct = T($"{t.HudMatch * 100:0}%", 12.5, Look.Text, FontWeight.SemiBold, false);
            pct.VerticalAlignment = VerticalAlignment.Center;
            match.ValueChanged += (s, e) =>
            {
                OverlayStyle.Theme.HudMatch = Math.Round(match.Value, 2);
                pct.Text = $"{OverlayStyle.Theme.HudMatch * 100:0}%";
                Changed();
            };
            Control hudInfo;
            if (hud.HasValue)
            {
                var sw = Hz(4, new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(hud.Value.main) }, new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(hud.Value.text) });
                hudInfo = Hz(8, sw, Kit.Dim("from " + hud.Value.source, 11.5));
            }
            else hudInfo = Kit.Dim("Your HUD colours couldn't be read.", 11.5);
            var matchRow = Hz(10, T("Match HUD colours", 12.5, Look.Text, FontWeight.Medium, false), match, pct, Btn("Re-read HUD", () => BuildAppearance(), BtnKind.Ghost, "After changing your HUD theme"));
            matchRow.VerticalAlignment = VerticalAlignment.Center;
            appearance.Children.Add(V(6, T("Copy HUD colours", 13, Look.Text, FontWeight.SemiBold, false), matchRow, hudInfo,
                Kit.Dim("Slide right to blend the overlay's lines, text and glass into your in-game HUD colours (100% = the same). Green / red / gold keep their meaning.", 11.5)));

            // custom colours
            var colors = new WrapPanel();
            foreach (var c in new[]
            {
                ColorBox("Lines", x => x.Line, (x, v) => x.Line = v), ColorBox("Text", x => x.Text, (x, v) => x.Text = v), ColorBox("Labels", x => x.Dim, (x, v) => x.Dim = v),
                ColorBox("Glass", x => x.Background, (x, v) => x.Background = v), ColorBox("Good / to do", x => x.Good, (x, v) => x.Good = v), ColorBox("Bad / done", x => x.Bad, (x, v) => x.Bad = v),
                ColorBox("Values", x => x.Gold, (x, v) => x.Gold = v), ColorBox("Accent", x => x.Accent, (x, v) => x.Accent = v)
            })
            {
                c.Margin = new Thickness(0, 0, 18, 10);
                colors.Children.Add(c);
            }

            appearance.Children.Add(V(6, T("Custom colours", 13, Look.Text, FontWeight.SemiBold, false), colors));
        }

        // ------------------------------------------------------------------ contents: blocks and details

        private void SaveItems(int i, List<string> items)
        {
            var c = OverlayManager.Config(overlays[i].id);
            c.Items = items;
            OverlayManager.Save();
            OverlayContent.RaiseUpdated();
            BuildContents(i);
            Fill();
        }

        private void BuildContents(int i)
        {
            var id = overlays[i].id;
            var c = OverlayManager.Config(id);
            var items = OverlayContent.ItemsFor(id, c);
            var p = contents[i];
            p.Children.Clear();
            p.Children.Add(CardHeader("What it shows", "Turn blocks off, change their order, or add more info", Btn("Default", () =>
            {
                c.HiddenFields = new List<string>();
                SaveItems(i, null);
            }, BtnKind.Ghost, "Back to the default blocks and details")));

            for (var k = 0; k < items.Count; k++)
            {
                var b = OverlayContent.Blocks.FirstOrDefault(x => x.Key == items[k]);
                if (b == null) continue;
                var idx = k;
                var buttons = Hz(4,
                    idx > 0 ? Btn("↑", () =>
                    {
                        var l = items.ToList();
                        (l[idx - 1], l[idx]) = (l[idx], l[idx - 1]);
                        SaveItems(i, l);
                    }, BtnKind.Ghost, "Move up") : null,
                    idx < items.Count - 1 ? Btn("↓", () =>
                    {
                        var l = items.ToList();
                        (l[idx + 1], l[idx]) = (l[idx], l[idx + 1]);
                        SaveItems(i, l);
                    }, BtnKind.Ghost, "Move down") : null,
                    Btn("✕", () =>
                    {
                        var l = items.ToList();
                        l.RemoveAt(idx);
                        SaveItems(i, l);
                    }, BtnKind.Ghost, "Remove from this overlay"));
                var row = Dock(buttons, V(0, T((b.Owner == null ? "＋ " : "") + b.Name, 13, Look.Text, FontWeight.SemiBold, false), Kit.Dim(b.Description, 11)));
                p.Children.Add(Inset(row, 8));
            }

            if (items.Count == 0) p.Children.Add(Kit.Dim("Empty: this overlay stays hidden. Add something below.", 12));

            var available = OverlayContent.Blocks.Where(b => (b.Owner == null || b.Owner == id) && !items.Contains(b.Key)).ToList();
            if (available.Count > 0)
            {
                var combo = new ComboBox { MinWidth = 260 };
                foreach (var b in available) combo.Items.Add(new ComboBoxItem { Content = $"{b.Name}: {b.Description}", Tag = b.Key });
                combo.SelectedIndex = 0;
                p.Children.Add(Hz(8, combo, Btn("Add", () =>
                {
                    if (!(combo.SelectedItem is ComboBoxItem ci)) return;
                    var l = items.ToList();
                    l.Add((string)ci.Tag);
                    SaveItems(i, l);
                }, BtnKind.Soft)));
            }

            if (items.Any(k => k.StartsWith("pickups."))) PickupSettings(i, id, c, items.Contains("pickups.toast"));

            void FieldChips(string title, string[] fields)
            {
                var wrap = new WrapPanel();
                wrap.Children.Add(new TextBlock { Text = "Show", Width = 60, FontSize = 12, Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center });
                foreach (var f in fields)
                {
                    var on = !c.HiddenFields.Contains(f);
                    var name = f;
                    var label = T(f, 11.5, on ? Look.OnActivePill : Look.Dim, FontWeight.Medium, false);
                    var tap = new Tap { Child = label, CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 4), Normal = Look.Surface2, ActiveBrush = Look.ActivePill, Active = on, Margin = new Thickness(0, 0, 5, 5) };
                    tap.Click += () =>
                    {
                        if (!c.HiddenFields.Remove(name)) c.HiddenFields.Add(name);
                        OverlayManager.Save();
                        OverlayContent.RaiseUpdated();
                        BuildContents(i);
                        Fill();
                    };
                    wrap.Children.Add(tap);
                }

                p.Children.Add(T(title, 13, Look.Text, FontWeight.SemiBold, false));
                p.Children.Add(wrap);
            }

            if (items.Any(k => k.StartsWith("contacts."))) FieldChips("Contacts details", OverlayContent.ContactFields);
            if (items.Contains("compass.strip")) FieldChips("Marks on the compass", OverlayContent.CompassFields);

            if (id == OverlayContent.TargetId && (items.Contains("target.info") || items.Contains("target.bounties")))
            {
                p.Children.Add(T("Target details", 13, Look.Text, FontWeight.SemiBold, false));
                foreach (var (group, fields) in OverlayContent.TargetFields)
                {
                    var wrap = new WrapPanel();
                    wrap.Children.Add(new TextBlock { Text = group, Width = 60, FontSize = 12, Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center });
                    foreach (var f in fields)
                    {
                        var on = !c.HiddenFields.Contains(f);
                        var name = f;
                        var label = T(f, 11.5, on ? Look.OnActivePill : Look.Dim, FontWeight.Medium, false);
                        var tap = new Tap { Child = label, CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 4), Normal = Look.Surface2, ActiveBrush = Look.ActivePill, Active = on, Margin = new Thickness(0, 0, 5, 5) };
                        ToolTip.SetTip(tap, on ? "Shown: click to hide" : "Hidden: click to show");
                        tap.Click += () =>
                        {
                            if (!c.HiddenFields.Remove(name)) c.HiddenFields.Add(name);
                            OverlayManager.Save();
                            OverlayContent.RaiseUpdated();
                            BuildContents(i);
                            Fill();
                        };
                        wrap.Children.Add(tap);
                    }

                    p.Children.Add(wrap);
                }

                if (items.Contains("target.bounties"))
                {
                    string power;
                    int? rank;
                    lock (LocalSystem.Instance.Sync)
                    {
                        power = LocalSystem.Instance.PledgedPower;
                        rank = LocalSystem.Instance.PowerRank;
                    }

                    var pi = PowerplayData.Find(power);
                    var auto = pi != null && rank.HasValue ? PowerplayData.BountyBonusEstimate(pi, rank.Value) : 0;
                    var autoText = pi == null ? "Auto (not pledged: 0%)" : $"Auto ({pi.Short}, rank {rank}: ~{auto}% of max {PowerplayData.BountyPerkMax(pi)}%)";
                    var steps = new[] { 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 };
                    var bonus = new ComboBox { MinWidth = 260 };
                    bonus.Items.Add(new ComboBoxItem { Content = autoText });
                    foreach (var v in steps) bonus.Items.Add(new ComboBoxItem { Content = $"+{v}%" });
                    var idx = c.BountyBonus.HasValue ? Array.IndexOf(steps, c.BountyBonus.Value) : -1;
                    bonus.SelectedIndex = idx >= 0 ? idx + 1 : 0;
                    ToolTip.SetTip(bonus, "Frontier hasn't published how the bounty perk grows per rank, so Auto is an estimate. If you know your real bonus (Powerplay panel in game), pick it here.");
                    bonus.SelectionChanged += (s, e) =>
                    {
                        c.BountyBonus = bonus.SelectedIndex <= 0 ? (int?)null : steps[bonus.SelectedIndex - 1];
                        OverlayManager.Save();
                        OverlayContent.RaiseUpdated();
                        Fill();
                    };
                    var row = new WrapPanel();
                    row.Children.Add(new TextBlock { Text = "Powerplay bounty bonus", FontSize = 12, Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                    row.Children.Add(bonus);
                    p.Children.Add(row);
                }
            }
        }

        /// <summary>Pickup overlays: what to show (categories, grade, shopping list, names), details, and for the toast how long.</summary>
        private void PickupSettings(int i, string id, OverlayConfig c, bool toast)
        {
            void Changed()
            {
                OverlayManager.Save();
                PickupTracker.Instance.ToastSeconds = OverlayManager.Config(OverlayContent.PickupsId).ToastSeconds;
                OverlayContent.RaiseUpdated();
                Fill();
            }

            WrapPanel Chips(string title, IEnumerable<string> names, Func<string, string> tip)
            {
                var wrap = new WrapPanel();
                wrap.Children.Add(new TextBlock { Text = title, Width = 60, FontSize = 12, Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center });
                foreach (var f in names)
                {
                    var on = !c.HiddenFields.Contains(f);
                    var name = f;
                    var label = T(f, 11.5, on ? Look.OnActivePill : Look.Dim, FontWeight.Medium, false);
                    var tap = new Tap { Child = label, CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 4), Normal = Look.Surface2, ActiveBrush = Look.ActivePill, Active = on, Margin = new Thickness(0, 0, 5, 5) };
                    ToolTip.SetTip(tap, (on ? "Shown: click to hide" : "Hidden: click to show") + (tip(f) != null ? ". " + tip(f) : ""));
                    tap.Click += () =>
                    {
                        if (!c.HiddenFields.Remove(name)) c.HiddenFields.Add(name);
                        Changed();
                        BuildContents(i);
                    };
                    wrap.Children.Add(tap);
                }

                return wrap;
            }

            var p = contents[i];
            p.Children.Add(T(toast ? "Which pickups" : "Which items", 13, Look.Text, FontWeight.SemiBold, false));
            p.Children.Add(Chips("Show", PickupTracker.Categories, f => f == "Encoded" ? "Encoded data from scans" : f == "Commodities" ? "Refined by mining or scooped canisters" : f == "Odyssey" ? "Suit and weapon materials picked up on foot" : null));
            p.Children.Add(Chips("Details", OverlayContent.PickupFields, f => f == "Storage" ? "How many you now have, of the most you can carry" : f == "Grade" ? "Material grade G1 to G5" : "Have / need when it's on your shopping list"));

            var grade = new ComboBox { MinWidth = 150 };
            foreach (var g in new[] { "All grades", "Grade 2 and up", "Grade 3 and up", "Grade 4 and up", "Grade 5 only" }) grade.Items.Add(new ComboBoxItem { Content = g });
            grade.SelectedIndex = Math.Max(0, Math.Min(4, c.MinGrade - 1));
            ToolTip.SetTip(grade, "Materials below this grade are left out (commodities and suit items have no grade and are left out too when a grade is picked)");
            grade.SelectionChanged += (s, e) =>
            {
                c.MinGrade = grade.SelectedIndex <= 0 ? 0 : grade.SelectedIndex + 1;
                Changed();
            };
            var shopping = new CheckBox { Content = "Only my shopping list", IsChecked = c.OnlyShopping, VerticalAlignment = VerticalAlignment.Center };
            shopping.IsCheckedChanged += (s, e) =>
            {
                c.OnlyShopping = shopping.IsChecked == true;
                Changed();
            };
            var names = Input("Only these, e.g. arsenic, painite", c.ItemFilter, 300);
            names.TextChanged += (s, e) =>
            {
                c.ItemFilter = string.IsNullOrWhiteSpace(names.Text) ? null : names.Text.Trim();
                Changed();
            };
            var filters = new WrapPanel();
            foreach (var x in new Control[] { grade, shopping, names })
            {
                x.Margin = new Thickness(0, 0, 12, 6);
                filters.Children.Add(x);
            }

            p.Children.Add(filters);
            if (!toast) return;

            var secs = new Slider { Minimum = 2, Maximum = 30, Value = c.ToastSeconds, Width = 160, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            var secsText = T($"{c.ToastSeconds:0} s", 12.5, Look.Text, FontWeight.SemiBold, false);
            secsText.VerticalAlignment = VerticalAlignment.Center;
            secs.ValueChanged += (s, e) =>
            {
                c.ToastSeconds = Math.Round(secs.Value);
                secsText.Text = $"{c.ToastSeconds:0} s";
                Changed();
            };
            var lines = new Slider { Minimum = 1, Maximum = 8, Value = c.ToastLines, Width = 110, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            var linesText = T($"{c.ToastLines}", 12.5, Look.Text, FontWeight.SemiBold, false);
            linesText.VerticalAlignment = VerticalAlignment.Center;
            lines.ValueChanged += (s, e) =>
            {
                c.ToastLines = (int)Math.Round(lines.Value);
                linesText.Text = $"{c.ToastLines}";
                Changed();
            };
            var test = Btn("Test", () => PickupTracker.Instance.Test(), BtnKind.Soft, "Shows a pretend pickup in game, to check where the toast sits and how long it stays");
            var row = new WrapPanel();
            foreach (var x in new Control[] { T("Show for", 12.5, Look.Dim, FontWeight.Medium, false), secs, secsText, T("At most", 12.5, Look.Dim, FontWeight.Medium, false), lines, linesText, test })
            {
                x.Margin = new Thickness(0, 0, 10, 6);
                x.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(x);
            }

            p.Children.Add(T("Toast", 13, Look.Text, FontWeight.SemiBold, false));
            p.Children.Add(row);
        }

        private void Fill()
        {
            for (var i = 0; i < overlays.Length; i++)
            {
                var p = previews[i];
                p.Children.Clear();
                try
                {
                    OverlayContent.ComposeSample(overlays[i].id, OverlayManager.Config(overlays[i].id), p);
                }
                catch (Exception ex)
                {
                    p.Children.Add(OverlayContent.Line("error: " + ex.Message, 11, OverlayWindow.InkBad));
                }

                if (p.Children.Count == 0) p.Children.Add(OverlayContent.Line(overlays[i].id == OverlayContent.TargetId ? "Nothing targeted. Lock a ship, station or body in game." : overlays[i].id == OverlayContent.ContactsId ? "No contacts yet: jump into a system and its signals show up here." : overlays[i].id == OverlayContent.CollectedId ? "Nothing collected yet this session (or all of it is filtered out)." : "Nothing to show right now (the overlay hides itself).", 12, OverlayWindow.InkDim));
            }
        }
    }
}
