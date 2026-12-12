using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    public class NavDef
    {
        public string Key, Label, Glyph, Keywords;
        public Func<Page> Make;
    }

    /// <summary>Pages that a search result can jump into.</summary>
    public interface ISearchTarget
    {
        void ShowSearch(string text);
    }

    /// <summary>
    /// Main window in the reference's dashboard style: logo left, pill navigation centred, search / theme / settings /
    /// commander on the right, a large light page title and the page underneath.
    /// </summary>
    public class Shell : Window
    {
        public static Shell Instance { get; private set; }

        public static readonly List<NavDef> Nav = new List<NavDef>
        {
            new NavDef { Key = "overview", Label = "Overview", Glyph = "◉", Keywords = "home dashboard stats", Make = () => new OverviewPage() },
            new NavDef { Key = "engineering", Label = "Engineering", Glyph = "⚙", Keywords = "materials data odyssey blueprints shopping list engineers", Make = () => EngineeringPage.Group() },
            new NavDef { Key = "outfitting", Label = "Outfitting", Glyph = "◆", Keywords = "ship builds modules loadout my ships fleet engineering experimental suit weapon odyssey", Make = () => new GroupPage("Outfitting", new List<(string, string, Func<Page>)> { ("ships", "Ships", () => new OutfittingPage()), ("myships", "My ships", () => new MyShipsPage()), ("stored", "Stored modules", () => new StoredModulesPage()), ("suits", "Suits & weapons", () => new SuitPlannerPage()) }) },
            new NavDef { Key = "exploration", Label = "Exploration", Glyph = "✦", Keywords = "system scans route survey nearby places traders brokers road to riches terraformable water world earth-like", Make = () => ExplorationPages.Group() },
            new NavDef { Key = "surface", Label = "Surface", Glyph = "◒", Keywords = "srv exobiology bio guardian  settlements", Make = () => SurfacePages.Group() },
            new NavDef { Key = "colonisation", Label = "Colonisation", Glyph = "⌂", Keywords = "colonisation colonization system architect planner construction depot raven colonial frontier account capi", Make = () => ColonisationPages.Group() },
            new NavDef { Key = "galaxy", Label = "Galaxy", Glyph = "✺", Keywords = "galaxy map route plot systems where to go copy name", Make = () => new GalaxyPage() },
            new NavDef { Key = "codex", Label = "Codex", Glyph = "◈", Keywords = "codex discoveries entries regions biology geology anomaly thargoid guardian statistics stats kills distance travelled time played", Make = () => CodexPages.Group() },
            new NavDef { Key = "carrier", Label = "Carrier", Glyph = "⛴", Keywords = "fleet carrier squadron carrier tritium fuel jump route storage cargo trade orders", Make = () => CarrierPages.Group() },
            new NavDef { Key = "squadron", Label = "Squadron", Glyph = "⚑", Keywords = "squadron members wing rank carrier docked location", Make = () => new SquadronPage() },
            new NavDef { Key = "market", Label = "Market", Glyph = "⚖", Keywords = "market commodities prices buy sell trade station", Make = () => MarketPages.Group() },
            new NavDef { Key = "mining", Label = "Mining", Glyph = "⬡", Keywords = "asteroids prospect depleted overlay hotspot hotspots ring rings reserves pristine platinum painite ltd low temperature diamonds tritium monazite void opal surface planetary mining sites", Make = () => new GroupPage("Mining", new List<(string, string, Func<Page>)> { ("session", "Session", () => new MiningPage()), ("hotspots", "Hotspot finder", () => new HotspotsPage()) }) },
            new NavDef { Key = "powerplay", Label = "Powerplay", Glyph = "⬢", Keywords = "powerplay power rank merits perks bonuses modules pledge territory", Make = () => new PowerplayPage() },
            new NavDef { Key = "commander", Label = "Commander", Glyph = "☺", Keywords = "inara ranks profile missions community goals cg massacre overlay target hud colours colors edhm theme controls bindings backup restore keybinds", Make = () => new GroupPage("Commander", new List<(string, string, Func<Page>)> { ("profile", "Commander", () => new CommanderPage()), ("missions", "Missions", () => new MissionsPage()), ("hud", "HUD colours", () => new HudPage()), ("overlays", "Overlays", () => new OverlaysPage()), ("controls", "Controls", () => new ControlsPage()) }) }
        };

        private readonly Dictionary<string, Page> pages = new Dictionary<string, Page>();
        private readonly Dictionary<string, (Tap tap, TextBlock label, TextBlock glyph)> navItems = new Dictionary<string, (Tap, TextBlock, TextBlock)>();
        private readonly ContentControl host = new ContentControl();
        private readonly ContentControl filterHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        private readonly TextBlock title = Title("Overview");
        private readonly TextBlock subtitle = Kit.Dim("", 13);
        private readonly StackPanel tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        private Tap popOut;
        private readonly LayoutTransformControl scaler = new LayoutTransformControl();
        private TextBox search;
        private Popup searchPopup;
        private StackPanel searchResults;
        private TextBlock cmdrName, cmdrShip, themeGlyph;
        private Border cmdrAvatarHost;
        private Page current;
        public string CurrentKey { get; private set; }

        /// <summary>Show the loading screen while the journals are read (the render harness turns it off).</summary>
        public static bool Splash = true;
        public static bool SplashHold;   // tests: keep the loading screen up

        private Control BuildSplash()
        {
            var bar = new HatchBar { Value = 0, Fill = Look.Accent, Height = 10, Width = 460 };
            var percent = T("0%", 34, Look.AccentText, FontWeight.SemiBold, false);
            var file = T("Looking for your journals…", 12, Look.Dim, FontWeight.Normal, false);
            var steps = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
            var logo = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = Look.Accent, Child = T("✦", 28, Look.OnActivePill, FontWeight.Bold, false), HorizontalAlignment = HorizontalAlignment.Center };
            ((TextBlock)logo.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)logo.Child).VerticalAlignment = VerticalAlignment.Center;
            var name = T("ED Toolbox", 30, Look.Text, FontWeight.SemiBold, false);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var sub = T("Loading your journals", 14, Look.Dim, FontWeight.Normal, false);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            percent.HorizontalAlignment = HorizontalAlignment.Center;
            file.HorizontalAlignment = HorizontalAlignment.Center;
            var box = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 460, Children = { logo, name, sub, percent, bar, file, steps } };
            var overlay = new Border { Background = Look.Bg, Child = box };

            Control Step(string label, bool done) => new DockPanel
            {
                Children =
                {
                    new TextBlock { Text = done ? "✓" : "…", Foreground = done ? Look.Good : Look.Faint, Width = 22, FontSize = 13 },
                    new TextBlock { Text = label, Foreground = done ? Look.Text : Look.Dim, FontSize = 12.5 }
                }
            };

            var started = DateTime.UtcNow;
            var journalsAt = DateTime.MaxValue;
            bool loggedJournals = false, loggedInv = false, loggedFleet = false;
            DispatcherTimer timer = null;
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Normal, (s, e) =>
            {
                var lj = LiveJournal.Instance;
                var inv = Inventory.Instance.Loaded;
                var fleet = FleetData.Instance.Ready;
                var journals = lj.Loaded;
                var p = journals ? 1 : lj.LoadProgress;
                var total = 0.7 * p + (inv ? 0.15 : 0) + (fleet ? 0.15 : 0);
                bar.Set(total);
                percent.Text = $"{total * 100:0}%";
                file.Text = journals ? (lj.LastError ?? "Journals read") : lj.LoadFilesTotal > 0 ? $"File {Math.Min(lj.LoadFilesDone + 1, lj.LoadFilesTotal)} of {lj.LoadFilesTotal} · {lj.LoadingFile}" : "Looking for your journals…";
                steps.Children.Clear();
                steps.Children.Add(Step("Journal history (location, exploration, cargo, missions)", journals));
                steps.Children.Add(Step("Materials, blueprints and engineers", inv));
                steps.Children.Add(Step("Ships, stored modules and squadron", fleet));

                if (journals && !loggedJournals)
                {
                    loggedJournals = true;
                    journalsAt = DateTime.UtcNow;
                    App.StartupLog("splash: journal history done");
                }

                if (inv && !loggedInv)
                {
                    loggedInv = true;
                    App.StartupLog("splash: materials and engineers done");
                }

                if (fleet && !loggedFleet)
                {
                    loggedFleet = true;
                    App.StartupLog("splash: ships and modules done");
                }

                // done; or the journals are read and the rest is still busy after 8 s (it fills in while you use the app);
                // or give up waiting after 45 s
                var waitedForRest = journals && journalsAt != DateTime.MaxValue && DateTime.UtcNow - journalsAt > TimeSpan.FromSeconds(8);
                if (!SplashHold && (journals && inv && fleet || waitedForRest || DateTime.UtcNow - started > TimeSpan.FromSeconds(45)))
                {
                    App.StartupLog(journals && inv && fleet ? "splash closed: everything loaded" : $"splash closed early (journals {journals}, materials {inv}, ships {fleet})");
                    timer.Stop();
                    overlay.IsHitTestVisible = false;
                    (overlay.Parent as Panel)?.Children.Remove(overlay);
                    Go("overview");
                }
            });
            timer.Start();
            return overlay;
        }

        public Shell()
        {
            Instance = this;
            Title = "ED Toolbox";
            Width = 1480;
            Height = 920;
            MinWidth = 980;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);

            var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
            var top = BuildTopBar();
            root.Children.Add(top);
            root.SizeChanged += (s, e) => Adapt(e.NewSize.Width);

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(36, 14, 36, 18) };
            var titles = V(2, title, subtitle);
            header.Children.Add(titles);
            Grid.SetColumn(tools, 1);
            header.Children.Add(tools);
            filterHost.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(filterHost, 1);
            Grid.SetColumnSpan(filterHost, 2);
            header.Children.Add(filterHost);
            Grid.SetRow(header, 1);
            root.Children.Add(header);

            host.Margin = new Thickness(36, 0, 36, 24);
            Grid.SetRow(host, 2);
            root.Children.Add(host);

            if (Splash)
            {
                var splash = BuildSplash();
                Grid.SetRowSpan(splash, 3);
                root.Children.Add(splash);
            }

            scaler.Child = root;
            Content = scaler;
            ApplyScale();
            Look.ScaleChanged += ApplyScale;
            Look.Changed += () => themeGlyph.Text = Look.Dark ? "☾" : "☀";
            CommanderTracker.Instance.Changed += () => Ui(UpdateCommander);
            UpdateCommander();
            Go(Splash ? "overview" : Nav.Any(n => n.Key == Look.Current.Page) ? Look.Current.Page : "overview");

            KeyDown += (s, e) =>
            {
                if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
                {
                    search.Focus();
                    search.SelectAll();
                    e.Handled = true;
                }
            };
        }

        private void ApplyScale() => scaler.LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale);

        // ------------------------------------------------------------------ top bar

        private Control BuildTopBar()
        {
            var bar = topBar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(28, 16, 28, 4), Background = Brushes.Transparent };

            var mark = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = Look.ActivePill, Child = T("✦", 18, Look.OnActivePill, FontWeight.Bold, false) };
            ((TextBlock)mark.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)mark.Child).VerticalAlignment = VerticalAlignment.Center;
            var logo = Hz(10, mark, T("ED Toolbox", 20, Look.Text, FontWeight.SemiBold, false));
            ((Control)logo.Children[1]).VerticalAlignment = VerticalAlignment.Center;
            logo.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(logo);

            var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var n in Nav)
            {
                var glyph = T(n.Glyph, 13, Look.Dim, FontWeight.Normal, false);
                glyph.VerticalAlignment = VerticalAlignment.Center;
                glyph.IsVisible = false;
                var label = T(n.Label, 14, Look.Text, FontWeight.Medium, false);
                label.VerticalAlignment = VerticalAlignment.Center;
                var tap = new Tap { Child = Hz(0, glyph, label), CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 9), ActiveBrush = Look.ActivePill };
                var key = n.Key;
                tap.Click += () => Go(key);
                ToolTip.SetTip(tap, n.Label);
                navItems[n.Key] = (tap, label, glyph);
                nav.Children.Add(tap);
            }

            var navBox = this.navBox = new Border { Background = Look.Surface, CornerRadius = new CornerRadius(26), Padding = new Thickness(5), Child = nav, BoxShadow = Look.CardShadow, VerticalAlignment = VerticalAlignment.Center }.Track();
            Grid.SetColumn(navBox, 2);
            bar.Children.Add(navBox);

            search = Input("Search everything…", null, 210);
            search.InnerLeftContent = T("⌕", 15, Look.Dim, FontWeight.Normal, false);
            ((TextBlock)search.InnerLeftContent).VerticalAlignment = VerticalAlignment.Center;
            ((TextBlock)search.InnerLeftContent).Margin = new Thickness(0, 0, 6, 0);
            search.Background = Look.Surface;
            search.BorderThickness = new Thickness(0);
            search.TextChanged += (s, e) => RunSearch();
            // arrow keys move through the results, Enter opens the highlighted one
            search.AddHandler(KeyDownEvent, (s, e) =>
            {
                if (!searchPopup.IsOpen) return;
                var taps = searchResults.Children.OfType<Tap>().ToList();
                if (taps.Count == 0) return;
                if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    searchSel = e.Key == Key.Down ? (searchSel + 1) % taps.Count : (searchSel <= 0 ? taps.Count - 1 : searchSel - 1);
                    for (var i = 0; i < taps.Count; i++) taps[i].Active = i == searchSel;
                    taps[searchSel].BringIntoView();
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && searchSel >= 0 && searchSel < taps.Count)
                {
                    taps[searchSel].Fire();
                    e.Handled = true;
                }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            search.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    var top = firstShown;
                    if (top != null && top.RunAll != null && lastResults.Count(r => r.Kind == top.Kind) > 1)
                    {
                        searchPopup.IsOpen = false;
                        top.RunAll();
                    }
                    else (searchResults.Children.OfType<Tap>().FirstOrDefault())?.Fire();
                }
                if (e.Key == Key.Escape)
                {
                    searchPopup.IsOpen = false;
                    search.Text = "";
                }
            };
            searchResults = new StackPanel { Spacing = 2 };
            searchPopup = new Popup
            {
                PlacementTarget = search,
                Placement = PlacementMode.BottomEdgeAlignedRight,
                VerticalOffset = 8,
                IsLightDismissEnabled = true,
                Child = new Border { Background = Look.Surface, CornerRadius = new CornerRadius(20), Padding = new Thickness(8), Width = 460, MaxHeight = 560, BoxShadow = Look.CardShadow, Child = Scroll(searchResults) }
            };

            var themeBtn = Icon(Look.Dark ? "☾" : "☀", "Dark / light", () => Look.SetDark(!Look.Dark));
            themeGlyph = (TextBlock)themeBtn.Child;
            var settingsBtn = Icon("⚙", "Settings", null);
            Tap reloadBtn = null;
            reloadBtn = Icon("⟳", "Refresh data: read your journals again (current system, carriers, statistics, market)", () =>
            {
                App.ReloadData();
                ((TextBlock)reloadBtn.Child).Text = "✓";
                Avalonia.Threading.DispatcherTimer.RunOnce(() => ((TextBlock)reloadBtn.Child).Text = "⟳", TimeSpan.FromSeconds(2));
            });
            settingsBtn.Click += () => SettingsPanel.Show(settingsBtn);

            cmdrName = T("Commander", 13, Look.Text, FontWeight.SemiBold, false);
            cmdrShip = T("", 11.5, Look.Dim, FontWeight.Normal, false);
            cmdrAvatarHost = new Border();
            var chip = new Tap { Child = Hz(10, cmdrAvatarHost, V(0, cmdrName, cmdrShip)), CornerRadius = new CornerRadius(24), Padding = new Thickness(4, 4, 14, 4), Normal = Look.Surface, Hovered = Look.Hover };
            ((Control)((StackPanel)chip.Child).Children[1]).VerticalAlignment = VerticalAlignment.Center;
            chip.Click += () => Go("commander", "profile");
            cmdrText = (Control)((StackPanel)chip.Child).Children[1];
            chip.Paint();

            var right = this.right = Hz(10, new Panel { Children = { search, searchPopup } }, reloadBtn, themeBtn, settingsBtn, chip);
            right.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 4);
            bar.Children.Add(right);

            // drag the window by the top bar
            bar.PointerPressed += (s, e) =>
            {
                if (e.Source is Visual v && (v == bar || v is StackPanel && v.Parent == logo || v == logo)) Drag(e);
            };
            bar.DoubleTapped += (s, e) =>
            {
                if (e.Source == bar) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            return bar;
        }

        private Grid topBar;
        private Border navBox;
        private StackPanel right;
        private Control cmdrText;

        /// <summary>Narrow windows (or a large UI size): navigation moves to its own centred row, commander chip shrinks.</summary>
        private void Adapt(double width)
        {
            var logoW = topBar.Children[0].DesiredSize.Width;
            var needed = logoW + navBox.DesiredSize.Width + right.DesiredSize.Width + 56 + 48;
            var wide = width >= needed;
            Grid.SetRow(navBox, wide ? 0 : 1);
            Grid.SetColumn(navBox, wide ? 2 : 0);
            Grid.SetColumnSpan(navBox, wide ? 1 : 5);
            navBox.HorizontalAlignment = HorizontalAlignment.Center;
            navBox.Margin = new Thickness(0, wide ? 0 : 14, 0, 0);
            cmdrText.IsVisible = width >= 1100;
            search.Width = width >= 1000 ? 210 : 160;
        }

        private void Drag(PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        }

        private void UpdateCommander()
        {
            var c = CommanderTracker.Instance;
            cmdrName.Text = "CMDR " + (c.Name ?? "—");
            cmdrShip.Text = c.Ship == null ? "waiting for the game" : string.IsNullOrEmpty(c.ShipName) ? c.Ship : $"{c.ShipName} · {c.Ship}";
            cmdrAvatarHost.Child = Avatar(c.Name ?? "?", 36);
        }

        // ------------------------------------------------------------------ navigation

        public Page Go(string key, string sub = null)
        {
            if (key == "controls")
            {
                key = "commander";
                sub = "controls";
            }

            var def = Nav.FirstOrDefault(n => n.Key == key) ?? Nav[0];
            if (!pages.TryGetValue(def.Key, out var page))
            {
                pages[def.Key] = page = def.Make();
                page.HeaderChanged += () =>
                {
                    if (page == current) UpdateHeader();
                };
            }

            if (sub != null && page is GroupPage g) g.Show(sub);
            if (current != page)
            {
                current?.SetShowing(false);
                current = page;
                CurrentKey = def.Key;
                host.Content = page;
                page.SetShowing(true);
                Look.Current.Page = def.Key;
                Look.Save();
            }

            foreach (var kv in navItems)
            {
                var active = kv.Key == def.Key;
                kv.Value.tap.Active = active;
                kv.Value.label.Foreground = active ? Look.OnActivePill : Look.Text;
                kv.Value.glyph.Foreground = active ? Look.OnActivePill : Look.Dim;
            }

            UpdateHeader();
            return page is GroupPage gp ? gp.Current : page;
        }

        public T Open<T>(string key, string sub = null) where T : Page => Go(key, sub) as T;

        private void UpdateHeader()
        {
            if (current == null) return;
            title.Text = current.Title;
            subtitle.Text = current.Subtitle ?? "";
            subtitle.IsVisible = !string.IsNullOrEmpty(current.Subtitle);
            // Pages call this on every refresh (e.g. each letter typed in a filter box). Re-hosting a control that is already
            // in place detaches it from the window for a moment, which takes keyboard focus away from it, so only move what changed.
            var t = current.Tools;
            popOut ??= Icon("⧉", "Pop out into its own window (second monitor)", PopOutCurrent, 38);
            var wanted = t != null ? new Control[] { t, popOut } : new Control[] { popOut };
            if (!tools.Children.SequenceEqual(wanted))
            {
                tools.Children.Clear();
                foreach (var c in wanted)
                {
                    Kit.Detach(c);
                    tools.Children.Add(c);
                }
            }

            var f = current.FilterBar;
            if (!ReferenceEquals(filterHost.Content, f))
            {
                filterHost.Content = null;
                if (f != null) Kit.Detach(f);
                filterHost.Content = f;
            }

            filterHost.IsVisible = f != null;
        }

        private void PopOutCurrent()
        {
            var def = Nav.First(n => n.Key == CurrentKey);
            var page = def.Make();
            if (page is GroupPage g && current is GroupPage cg) g.Show(cg.SelectedKey);
            PopWindow.Open(page);
        }

        // ------------------------------------------------------------------ global search

        private class Result
        {
            public string Kind, Title, Sub;
            public int Score;
            public Action Run;
            public Action RunAll;   // Enter with several matches of this kind: show them all, not just the first
        }

        private static int Score(string text, string q)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            if (text.Equals(q, StringComparison.OrdinalIgnoreCase)) return 100;
            if (text.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 80;
            var i = text.IndexOf(q, StringComparison.OrdinalIgnoreCase);
            if (i > 0 && !char.IsLetterOrDigit(text[i - 1])) return 60;
            if (i >= 0) return 40;
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 1 && words.All(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) ? 30 : 0;
        }

        private static readonly System.Text.RegularExpressions.Regex SystemNameRx = new System.Text.RegularExpressions.Regex(
            @"([A-Z]{2}-[A-Z]\s+[a-h]\d)|^(HIP|HD|HR|LHS|LTT|LP|LFT|Col|Wolf|Ross|Gliese|GJ|BD[+-]|CD-|CPD-|Synuefe|Sol$)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private Result firstShown;
        private int searchSel = -1;
        private List<Result> lastResults = new List<Result>();

        private void RunSearch()
        {
            var q = (search.Text ?? "").Trim();
            searchResults.Children.Clear();
            if (q.Length < 2)
            {
                searchPopup.IsOpen = false;
                return;
            }

            var all = new List<Result>();
            void Add(string kind, string t, string sub, int score, Action run, Action runAll = null)
            {
                if (score > 0) all.Add(new Result { Kind = kind, Title = t, Sub = sub, Score = score, Run = run, RunAll = runAll });
            }

            foreach (var n in Nav) Add("Pages", n.Label, n.Keywords, Math.Max(Score(n.Label, q), Score(n.Keywords, q) / 2), () => Go(n.Key));
            Add("Commands", Look.Dark ? "Switch to light theme" : "Switch to dark theme", "Appearance", Score("theme dark light", q), () => Look.SetDark(!Look.Dark));
            foreach (var s in ColorScheme.Presets) Add("Commands", "Colour scheme: " + s.Name, "Appearance", Math.Max(Score(s.Name, q), Score("colour color scheme", q) / 2), () => Look.SetScheme(s.Name));
            Add("Commands", "Settings", "Theme, colours, UI size, journal folder", Score("settings options preferences journal folder", q), () => SettingsPanel.Show(search));
            Add("Commands", "Back up controls now", "Copies your key bindings into a new backup", Math.Max(Score("back up controls bindings", q), Score("backup keybinds", q)), () => Open<ControlsPage>("controls")?.BackupNow());

            var invTabs = new List<string>();
            var lockers = CarrierData.Instance.AllLocker();
            foreach (var e in Inventory.Instance.Entries())
            {
                var score = Score(e.Data.Name, q);
                if (score == 0) continue;
                var name = e.Data.Name;
                var key = EngineeringPage.KeyFor(e);
                invTabs.Add(key);
                var places = new List<string>();
                if (e.Count > 0) places.Add(key == "odyssey" ? $"ship locker / backpack {e.Count}" : $"ship storage {e.Count}");
                var onCarriers = 0;
                foreach (var (carrier, item) in lockers.Where(l => string.Equals(l.Item.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    places.Add($"{(carrier.Squadron ? "squadron carrier" : "fleet carrier")} bartender {item.Count}");
                    onCarriers += item.Count;
                }

                var where = places.Count == 0 ? "you have none" : string.Join("   ·   ", places);
                Add("Your inventory", $"{name}   ·   {e.Count + onCarriers}", (e.Data.KindStringForGui == "OdysseyIngredient" ? "Odyssey item" : e.Data.KindStringForGui) + "   ·   " + where, score + 5,
                    () => Open<EngineeringPage>("engineering", key)?.ShowSearch(name),
                    () =>
                    {
                        // the tab with most matches (ties: this item's tab)
                        var best = invTabs.GroupBy(k => k).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key == key).First().Key;
                        Open<EngineeringPage>("engineering", best)?.ShowSearch(q);
                    });
            }

            // commodities: ship's hold and carriers
            var cargoHits = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var cargoScore = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Cargo(string name, string where, int count)
            {
                var sc = Score(name, q);
                if (sc == 0 || count <= 0) return;
                if (!cargoHits.TryGetValue(name, out var l)) cargoHits[name] = l = new List<string>();
                l.Add($"{where} {count:N0} t");
                cargoScore[name] = sc;
            }

            Dictionary<string, int> shipCargo;
            lock (LiveJournal.Instance.Sync) shipCargo = LiveJournal.Instance.Cargo.ToDictionary(k => k.Key, k => k.Value);
            foreach (var kv in shipCargo) Cargo(LiveJournal.CommodityName(kv.Key), "ship", kv.Value);
            foreach (var (carrier, item) in CarrierData.Instance.AllCargo()) Cargo(item.Name, carrier.Squadron ? "squadron carrier" : "fleet carrier", item.Count);
            foreach (var kv in cargoHits)
            {
                var name = kv.Key;
                var onCarrier = kv.Value.Any(v => v.Contains("carrier"));
                var squadronOnly = kv.Value.All(v => !v.StartsWith("fleet") ) && kv.Value.Any(v => v.StartsWith("squadron"));
                Add("Cargo & carriers", name, string.Join("   ·   ", kv.Value), cargoScore[name] + 6,
                    () => Open<CarrierPage>("carrier", squadronOnly ? "squadron" : "fleet")?.ShowSearch(name),
                    () => Open<CarrierPage>("carrier", "fleet")?.ShowSearch(q));
            }

            foreach (var g in Inventory.Instance.Blueprints.GroupBy(b => (b.Type, b.BlueprintName)))
            {
                var score = Math.Max(Score(g.Key.BlueprintName, q), Score(g.Key.Type + " " + g.Key.BlueprintName, q));
                if (score == 0) continue;
                var text = g.Key.BlueprintName;
                Add("Blueprints", $"{g.Key.Type}: {g.Key.BlueprintName}", string.Join(", ", g.SelectMany(b => b.Engineers).Distinct().Take(4)), score, () => Open<EngineeringPage>("engineering", "blueprints")?.ShowSearch(text), () => Open<EngineeringPage>("engineering", "blueprints")?.ShowSearch(q));
            }

            foreach (var l in LocationsData.All)
            {
                var score = Math.Max(Score(l.Name, q), Math.Max(Score(l.System, q), l.AllMaterials.Select(m => Score(m, q)).DefaultIfEmpty(0).Max() - 10));
                if (score <= 0) continue;
                var loc = l;
                Add("Places", l.Name, $"{l.Category}   ·   {l.System} {l.Body}", score, () => Open<PlacesPage>("exploration", "places")?.ShowSearch(loc.Name), () => Open<PlacesPage>("exploration", "places")?.ShowSearch(q));
            }

            foreach (var c in MarketData.CommodityNames())
            {
                var sc = Score(c, q);
                if (sc < 40) continue;
                var name = c;
                Add("Market", $"Where to sell {c}", "Best prices near you (Spansh)", sc - 8, () => Open<FindCommodityView>("market", "find")?.ShowSearch(name, false));
                Add("Market", $"Where to buy {c}", "Cheapest stations with stock near you", sc - 9, () => Open<FindCommodityView>("market", "find")?.ShowSearch(name, true));
            }

            var exactVisited = false;
            foreach (var r in VisitedDb.Instance.Search(q, 8))
            {
                var rec = r;
                var exact = string.Equals(r.Name, q, StringComparison.OrdinalIgnoreCase);
                exactVisited |= exact;
                Add("Systems you've visited", r.Name, r.Summary + $"   ·   last {r.LastVisit.ToLocalTime():d}   ·   click for bodies, stations, trading, powerplay",
                    exact ? 250 : Score(r.Name, q), () => { if (rec.Address > 0) LayoutWindow.Open(rec.Address, rec.Name); else LayoutWindow.OpenByName(rec.Name); });
            }

            // any system by name (typed or pasted): open its info window
            if (!exactVisited && q.Length >= 3)
            {
                var looksLikeSystem = SystemNameRx.IsMatch(q);
                var current = CommanderTracker.Instance.System;
                var isCurrent = current != null && string.Equals(current, q, StringComparison.OrdinalIgnoreCase);
                Add("System", $"Open system \"{q}\"", "Bodies, stations, services, trading, powerplay, population (Spansh)",
                    isCurrent ? 250 : looksLikeSystem ? 160 : 2, () => LayoutWindow.OpenByName(q));
            }

            List<CodexRefEntry> codex;
            lock (CodexData.Instance.Sync) codex = CodexData.Instance.Ref.Values.ToList();
            foreach (var c in codex)
            {
                var score = Score(c.Name, q);
                if (score <= 0) continue;
                var name = c.Name;
                Add("Codex", c.Name, $"{CodexPages.CategoryLabel(c.HudCategory)}{(c.Reward > 0 ? " · " + ShortCr(c.Reward.Value) : "")} · {(CodexData.Instance.Found(c.EntryId) ? "✓ logged" : "not logged yet")}", score, () => Open<CodexReferencePage>("codex", "reference")?.ShowSearch(name), () => Open<CodexReferencePage>("codex", "reference")?.ShowSearch(q));
            }

            foreach (var sp in BioData.Search(q, 6))
                Add("Exobiology", sp.Name, $"{sp.Genus}   ·   {ShortCr(sp.Reward)}   ·   colony range {BioData.ColonyRange(sp.Genus)} m", Math.Max(Score(sp.Name, q), Score(sp.Genus, q) - 5), () => Go("surface"));

            Add("Look up", $"Systems around \"{q}\"", "Nearby search (Spansh)", 1, () => Open<NearbyPage>("exploration", "nearby")?.ShowSearch(q));
            Add("Look up", $"Commander \"{q}\" on Inara", "Commander lookup", 1, () => Open<CommanderPage>("commander", "profile")?.ShowSearch(q));

            lastResults = all;
            firstShown = null;
            searchSel = -1;
            var order = all.GroupBy(r => r.Kind).OrderByDescending(g => g.Max(r => r.Score)).ToList();
            var shown = 0;
            foreach (var g in order)
            {
                var head = T(g.Key.ToUpperInvariant(), 10.5, Look.Faint, FontWeight.SemiBold, false);
                head.Margin = new Thickness(12, shown == 0 ? 4 : 10, 0, 2);
                head.LetterSpacing = 0.8;
                searchResults.Children.Add(head);
                foreach (var r in g.OrderByDescending(r => r.Score).Take(g.Key == "Look up" ? 2 : 6))
                {
                    var row = new Tap { ActiveBrush = Look.AccentSoft, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(14), Child = V(1, T(r.Title, 13.5, Look.Text, FontWeight.Medium, false), T(r.Sub, 11.5, Look.Dim, FontWeight.Normal, false)) };
                    if (firstShown == null) firstShown = r;
                    var run = r.Run;
                    row.Click += () =>
                    {
                        searchPopup.IsOpen = false;
                        run();
                    };
                    searchResults.Children.Add(row);
                    shown++;
                }
            }

            searchPopup.IsOpen = true;
            SuggestSystems(q);
        }

        private CancellationTokenSource suggestCts;

        /// <summary>System names from Spansh / EDSM for what's typed, added under the results when they arrive.</summary>
        private async void SuggestSystems(string q)
        {
            suggestCts?.Cancel();
            if (q.Length < 3) return;
            var cts = suggestCts = new CancellationTokenSource();
            try
            {
                await Task.Delay(300, cts.Token);
                var names = await SystemNames.SuggestAsync(q, 6, cts.Token);
                if (cts.IsCancellationRequested || (search.Text ?? "").Trim() != q || !searchPopup.IsOpen) return;
                names = names.Where(n => !string.Equals(n, q, StringComparison.OrdinalIgnoreCase) || !lastResults.Any(r => r.Kind == "Systems you've visited")).ToList();
                if (names.Count == 0) return;
                var head = T("SYSTEMS (SPANSH / EDSM)", 10.5, Look.Faint, FontWeight.SemiBold, false);
                head.Margin = new Thickness(12, 10, 0, 2);
                head.LetterSpacing = 0.8;
                searchResults.Children.Add(head);
                foreach (var n in names.Take(6))
                {
                    var name = n;
                    var row = new Tap { ActiveBrush = Look.AccentSoft, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(14), Child = V(1, T(name, 13.5, Look.Text, FontWeight.Medium, false), T("Open system info", 11.5, Look.Dim, FontWeight.Normal, false)) };
                    row.Click += () =>
                    {
                        searchPopup.IsOpen = false;
                        LayoutWindow.OpenByName(name);
                    };
                    searchResults.Children.Add(row);
                }
            }
            catch
            {
                // offline or replaced by newer typing
            }
        }
    }

    /// <summary>A page in its own window (second monitor).</summary>
    public class PopWindow : Window
    {
        public static void Open(Page page)
        {
            var w = new PopWindow(page);
            w.Show();
        }

        private PopWindow(Page page)
        {
            Title = "ED Toolbox · " + page.Title;
            Width = 1100;
            Height = 800;
            TitleBar.Attach(this);
            Background = Look.Bg;
            FontFamily = Font;
            var title = Kit.Title(page.Title);
            title.FontSize = 30;
            var tools = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
            void SetTools()
            {
                var t = page.Tools;
                if (ReferenceEquals(tools.Content, t)) return;   // re-hosting would steal focus from a box being typed in
                tools.Content = null;
                if (t != null) Kit.Detach(t);
                tools.Content = t;
            }

            var filters = new ContentControl { Margin = new Thickness(0, 12, 0, 0) };
            void SetFilters()
            {
                var f = page.FilterBar;
                if (!ReferenceEquals(filters.Content, f))
                {
                    filters.Content = null;
                    if (f != null) Kit.Detach(f);
                    filters.Content = f;
                }

                filters.IsVisible = f != null;
            }

            SetTools();
            SetFilters();
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(26, 18, 26, 14) };
            header.Children.Add(title);
            Grid.SetColumn(tools, 1);
            header.Children.Add(tools);
            Grid.SetRow(filters, 1);
            Grid.SetColumnSpan(filters, 2);
            header.Children.Add(filters);
            page.HeaderChanged += () =>
            {
                title.Text = page.Title;
                SetTools();
                SetFilters();
                Title = "ED Toolbox · " + page.Title;
            };
            var root = new DockPanel();
            DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
            root.Children.Add(header);
            page.Margin = new Thickness(26, 0, 26, 20);
            root.Children.Add(page);
            var scaler = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
            Look.ScaleChanged += () => scaler.LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale);
            Content = scaler;
            Opened += (s, e) => page.SetShowing(true);
            Closed += (s, e) => page.SetShowing(false);
        }
    }
}
