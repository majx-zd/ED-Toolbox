using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using EDEngineer.Models.Utils;
using EDEngineer.Outfitting.Engine;
using Newtonsoft.Json;
using static EDToolbox.Kit;

namespace EDToolbox
{
    public class OverlayConfig
    {
        public bool Enabled { get; set; }
        public int? X { get; set; }
        public int? Y { get; set; }
        public double Scale { get; set; } = 1.0;
        public double Opacity { get; set; } = 0.92;
        public bool OnlyWhenElite { get; set; } = true;

        /// <summary>Fade out while you look at a cockpit panel (left / right / comms / role), when the HUD swings away.</summary>
        public bool HideOnPanels { get; set; } = true;

        /// <summary>Fade out on the galaxy / system map, station menus, FSS, surface scanner and Codex (null = per overlay default).</summary>
        public bool? HideOnMaps { get; set; }

        /// <summary>Keep the position relative to the game window (windowed mode, resolution changes).</summary>
        public bool FollowWindow { get; set; } = true;
        public double? RelX { get; set; }
        public double? RelY { get; set; }
        public int RelVersion { get; set; }

        /// <summary>Blocks shown, in order (null = the overlay's defaults).</summary>
        public List<string> Items { get; set; }

        /// <summary>Details switched off (e.g. "Shipyard", "Faction").</summary>
        public List<string> HiddenFields { get; set; } = new List<string>();

        // ---- pickup toast (the "pickups" overlay)

        /// <summary>Seconds a pickup toast stays on screen.</summary>
        public double ToastSeconds { get; set; } = 5;

        /// <summary>Most toasts shown at once.</summary>
        public int ToastLines { get; set; } = 4;

        /// <summary>Materials below this grade are not shown (0 = all). Commodities and Odyssey items have no grade.</summary>
        public int MinGrade { get; set; }

        /// <summary>Only things on your shopping list.</summary>
        public bool OnlyShopping { get; set; }

        /// <summary>Only these items (comma separated, part of the name is enough); empty = everything.</summary>
        public string ItemFilter { get; set; }

        // ---- bounties (the "target" overlay)

        /// <summary>Your Powerplay bounty payout bonus in %; null = estimate it from your power and rank.</summary>
        public int? BountyBonus { get; set; }

        // ---- VR (SteamVR overlay panel; null = the overlay's default spot)

        /// <summary>Metres right (+) / left (-) of your head.</summary>
        public double? VrX { get; set; }

        /// <summary>Metres above (+) / below (-) your eyes, for the panel's top edge.</summary>
        public double? VrY { get; set; }

        /// <summary>Metres in front of you.</summary>
        public double? VrDistance { get; set; }

        /// <summary>1 = 1000 overlay pixels per metre.</summary>
        public double? VrSize { get; set; }

        /// <summary>Stays in the same spot of your view instead of a fixed spot in the cockpit.</summary>
        public bool VrFollowHead { get; set; }
    }

    /// <summary>
    /// Transparent, always-on-top, click-through window over the game (Elite in Borderless or Windowed mode). In VR mode the
    /// same content is also drawn into a SteamVR overlay panel (see VrOverlays). "Move" makes it draggable; position, size and opacity are remembered.
    /// </summary>
    public class OverlayWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200;
        private const uint GW_HWNDPREV = 3, EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0;

        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        private WinEventProc foregroundProc;
        private IntPtr foregroundHook;

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private readonly Action<StackPanel> fill;
        private readonly string id;
        private readonly StackPanel panel = new StackPanel { Spacing = 2, MinWidth = 270, MaxWidth = 520 };
        private readonly Border frame, hint;
        private readonly LayoutTransformControl scaler;
        private readonly DispatcherTimer timer;
        private bool moving;
        private IntPtr lastForeground;
        private Front lastFront;
        private bool lastShown;
        private static IntPtr eliteWindow; // the real game window, never one of ours
        public OverlayConfig Config { get; }

        public static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(0xC9, 0xE8, 0xEE));
        public static readonly IBrush InkDim = new SolidColorBrush(Color.FromRgb(0x84, 0xA8, 0xB0));
        public static readonly IBrush InkGood = new SolidColorBrush(Color.FromRgb(0x5C, 0xE0, 0xA2));
        public static readonly IBrush InkLine = new SolidColorBrush(Color.FromRgb(0x36, 0xB8, 0x8C));
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas, Lucida Console, monospace");
        public static readonly IBrush InkBad = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
        public static readonly IBrush InkGold = new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x5A));
        public static readonly IBrush InkPurple = new SolidColorBrush(Color.FromRgb(0xC9, 0x9B, 0xFF));

        public OverlayWindow(string id, OverlayConfig config, Action<StackPanel> fill)
        {
            this.fill = fill;
            Config = config;
            Title = "ED Toolbox overlay " + id;
            SystemDecorations = SystemDecorations.None;
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            CanResize = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = Font;
            Opacity = Math.Max(0.2, Math.Min(1, config.Opacity));

            hint = new Border { Background = Look.Accent, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3), Margin = new Thickness(0, 0, 0, 6), IsVisible = false, Child = T("⠿ Drag me, then press \"Lock\" in ED Toolbox", 11.5, Look.OnAccent, FontWeight.SemiBold, false) };
            // the look of the game's own side panels by default; colours and layout come from OverlayStyle
            frame = new Border();
            OverlayStyle.Decorate(frame, hint, panel);
            scaler = new LayoutTransformControl { Child = frame, LayoutTransform = new ScaleTransform(config.Scale, config.Scale) };
            scaler.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(140) } };
            this.id = id;
            Content = scaler;

            Opened += (s, e) =>
            {
                if (config.X == null || config.Y == null)
                {
                    var spot = DefaultSpot();
                    config.X = spot.X;
                    config.Y = spot.Y;
                }

                Position = new PixelPoint(config.X.Value, config.Y.Value);
                KeepOnScreen();
                ApplyStyles();
                timer.Start();
            };
            PointerPressed += (s, e) =>
            {
                if (!moving) return;
                BeginMoveDrag(e);
                // after the drag: don't leave it hanging over a screen edge
                DispatcherTimer.RunOnce(() => KeepOnScreen(true), TimeSpan.FromMilliseconds(200));
            };
            PositionChanged += (s, e) =>
            {
                if (!moving) return;
                Config.X = Position.X;
                Config.Y = Position.Y;
            };

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) =>
            {
                Housekeeping();
                // signal sources count down and ships age out: redraw contacts every few seconds
                if (++ticks % 5 == 0 && OverlayContent.ItemsFor(id, Config).Any(k => k.StartsWith("contacts.") || k == "x.clock")) Changed();
                // pickup toasts time out: redraw every second while one is up
                else if (OverlayContent.ItemsFor(id, Config).Contains("pickups.toast") && (panel.Children.Count > 0 || PickupTracker.Instance.HasRecent)) Changed();
                // the last kill's bounty stays up for a while after the target is gone
                else if (ticks % 5 == 0 && OverlayContent.ItemsFor(id, Config).Contains("target.bounties") && OverlayContent.BountyKillRecent(120)) Changed();
                // refinery: "+1 t" flash and "x s ago" tick while mining
                else if (OverlayContent.ItemsFor(id, Config).Contains("mining.refinery") && OverlayContent.RefineryTicking(ticks)) Changed();
                // the "deposit marked" flash goes away after a few seconds
                else if (OverlayContent.ItemsFor(id, Config).Contains("mining.rhino") && (DateTime.UtcNow - OverlayContent.LastDepositMark).TotalSeconds < 7) Changed();
            };
            Opened += (s, e) => HookForeground();
            Closed += (s, e) =>
            {
                VrOverlays.Remove(id);
                if (foregroundHook != IntPtr.Zero && OperatingSystem.IsWindows()) UnhookWinEvent(foregroundHook);
                foregroundHook = IntPtr.Zero;
                timer.Stop();
                LiveJournal.Instance.Changed -= Changed;
                LiveJournal.Instance.StatusChanged -= Changed;
                TargetTracker.Instance.Changed -= Changed;
                LocalSystem.Instance.Changed -= Changed;
                ContactsTracker.Instance.Changed -= Changed;
                OverlayContent.Updated -= Changed;
                PickupTracker.Instance.Changed -= Changed;
                Inventory.Instance.Changed -= Changed;
                OverlayStyle.Changed -= Restyle;
            };
            LiveJournal.Instance.Changed += Changed;
            LiveJournal.Instance.StatusChanged += Changed;
            TargetTracker.Instance.Changed += Changed;
            LocalSystem.Instance.Changed += Changed;
            ContactsTracker.Instance.Changed += Changed;
            OverlayContent.Updated += Changed;
            PickupTracker.Instance.Changed += Changed;
            Inventory.Instance.Changed += Changed;
            OverlayStyle.Changed += Restyle;
            Refresh();
        }

        private int ticks;
        private bool refreshPending;
        private DateTime lastRefresh;

        /// <summary>Many events can arrive at once (e.g. while journals load): redraw at most about 4 times a second.</summary>
        private void Changed()
        {
            if (refreshPending) return;
            refreshPending = true;
            var wait = Math.Max(0, 250 - (DateTime.UtcNow - lastRefresh).TotalMilliseconds);
            Dispatcher.UIThread.Post(() => DispatcherTimer.RunOnce(() =>
            {
                refreshPending = false;
                lastRefresh = DateTime.UtcNow;
                Refresh();
            }, TimeSpan.FromMilliseconds(Math.Max(1, wait))), DispatcherPriority.Background);
        }

        private void Restyle() => Ui(() =>
        {
            OverlayStyle.Decorate(frame, hint, panel);
            if (moving)
            {
                frame.BorderBrush = Look.Accent;
                frame.BorderThickness = new Thickness(2);
            }

            Refresh();
        });

        public bool Moving
        {
            get => moving;
            set
            {
                moving = value;
                hint.IsVisible = value;
                OverlayStyle.Decorate(frame, hint, panel);
                if (value)
                {
                    frame.BorderBrush = Look.Accent;
                    frame.BorderThickness = new Thickness(2);
                }
                ApplyStyles();
                if (!value)
                {
                    RememberRelative();
                    OverlayManager.Save();
                }
                // the others come up over ED Toolbox too while one moves, so you can line them up
                OverlayManager.HousekeepAll();
            }
        }

        /// <summary>Re-checks whether the overlay should be up right now.</summary>
        public void Recheck() => Housekeeping();

        public void SetScale(double scale)
        {
            // remember which edge it hugs, so it grows away from the screen edge instead of off the screen
            var screen = Screens?.ScreenFromWindow(this);
            var px = screen?.Scaling ?? 1;
            var right = Position.X + (int)(Bounds.Width * px);
            var hugsRight = screen != null && right > screen.Bounds.Right - 120;
            var bottom = Position.Y + (int)(Bounds.Height * px);
            var hugsBottom = screen != null && bottom > screen.Bounds.Bottom - 120;
            Config.Scale = scale;
            scaler.LayoutTransform = new ScaleTransform(scale, scale);
            scaler.InvalidateMeasure();
            InvalidateMeasure();
            DispatcherTimer.RunOnce(() =>
            {
                var w = (int)(Bounds.Width * px);
                var h = (int)(Bounds.Height * px);
                var pos = Position;
                if (hugsRight) pos = new PixelPoint(right - w, pos.Y);
                if (hugsBottom) pos = new PixelPoint(pos.X, bottom - h);
                if (pos != Position) Position = pos;
                KeepOnScreen(true);
            }, TimeSpan.FromMilliseconds(120));
        }

        public void SetOpacity(double opacity)
        {
            Config.Opacity = opacity;
            Housekeeping();
        }

        private IntPtr Handle => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

        private void ApplyStyles()
        {
            if (!OperatingSystem.IsWindows() || Handle == IntPtr.Zero) return;
            var ex = GetWindowLong(Handle, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE;
            ex = moving ? ex & ~WS_EX_TRANSPARENT : ex | WS_EX_TRANSPARENT;
            SetWindowLong(Handle, GWL_EXSTYLE, ex);
        }

        private void Refresh()
        {
            if (!LiveJournal.Instance.Loaded && !moving)
            {
                // nothing sensible to show until the history is read; try again shortly
                panel.Children.Clear();
                Housekeeping();
                DispatcherTimer.RunOnce(Changed, TimeSpan.FromMilliseconds(700));
                return;
            }

            try
            {
                panel.Children.Clear();
                lock (LiveJournal.Instance.Sync) fill(panel);
                if (panel.Children.Count == 0 && moving) panel.Children.Add(OverlayContent.Line("(nothing to show right now)", 12, InkDim));
            }
            catch (Exception ex)
            {
                panel.Children.Clear();
                panel.Children.Add(OverlayContent.Line("overlay error: " + ex.Message, 11, InkBad));
            }

            Housekeeping();
            RenderVr();
        }

        private bool vrPending;

        /// <summary>Sends the new look to the headset once the layout has caught up with the content.</summary>
        public void RenderVr()
        {
            if (!VrOverlays.Connected || vrPending) return;
            vrPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                vrPending = false;
                if (!IsVisible) return;
                VrOverlays.Render(id, Config, frame);
                Housekeeping();
            }, DispatcherPriority.Background);
        }

        /// <summary>Re-applies the VR panel's position and size after a settings change.</summary>
        public void MoveVr() => VrOverlays.Move(id, Config);

        public void Redraw() => Ui(Refresh);

        private enum Front { Other, Elite, Toolbox, Overlay }

        /// <summary>What kind of window has the focus: the game, ED Toolbox itself, one of the overlays, or something else.</summary>
        private Front WhatIsInFront()
        {
            if (!OperatingSystem.IsWindows()) return Front.Elite;
            var fg = GetForegroundWindow();
            if (fg == lastForeground) return lastFront;
            lastForeground = fg;
            lastFront = Front.Other;
            try
            {
                if (fg == IntPtr.Zero) return lastFront;
                GetWindowThreadProcessId(fg, out var pid);
                if (pid == (uint)Environment.ProcessId)
                    lastFront = OverlayManager.IsOverlayHandle(fg) ? Front.Overlay : Front.Toolbox;
                else
                {
                    using (var p = Process.GetProcessById((int)pid))
                        if (p.ProcessName.StartsWith("EliteDangerous", StringComparison.OrdinalIgnoreCase))
                        {
                            lastFront = Front.Elite;
                            eliteWindow = fg;
                        }
                }
            }
            catch
            {
                lastFront = Front.Other;
            }

            return lastFront;
        }

        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        private static DateTime runningChecked;
        private static bool running;

        /// <summary>Is the game running at all? Checked at most every couple of seconds (shared by every overlay).</summary>
        public static bool EliteRunning()
        {
            if (!OperatingSystem.IsWindows()) return true;
            if (eliteWindow != IntPtr.Zero && IsWindow(eliteWindow)) return running = true;
            if ((DateTime.UtcNow - runningChecked).TotalSeconds < 2) return running;
            runningChecked = DateTime.UtcNow;
            running = false;
            try
            {
                foreach (var name in new[] { "EliteDangerous64", "EliteDangerous" })
                    foreach (var pr in Process.GetProcessesByName(name))
                        using (pr)
                        {
                            running = true;
                            if (eliteWindow == IntPtr.Zero && pr.MainWindowHandle != IntPtr.Zero) eliteWindow = pr.MainWindowHandle;
                        }
            }
            catch
            {
                running = false;
            }

            return running;
        }

        /// <summary>
        /// Should the overlay be on the monitor? Only while the game runs. With "Only when Elite is in front" on, also only
        /// while the game has the focus: alt-tab away (to ED Toolbox too) and it hides. While any overlay is being moved,
        /// they all stay up over ED Toolbox so you can place them.
        /// </summary>
        private bool ShowOnMonitor()
        {
            if (moving) return true;
            if (panel.Children.Count == 0 || !EliteRunning()) return false;
            if (!Config.OnlyWhenElite) return true;
            switch (WhatIsInFront())
            {
                case Front.Elite: return true;
                case Front.Overlay: return lastShown; // clicking an overlay (only possible while moving) changes nothing
                case Front.Toolbox: return OverlayManager.AnyMoving;
                default: return false;
            }
        }

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        /// <summary>The game's window rectangle (null when it isn't running or not on Windows). Only Elite's own window counts.</summary>
        private static PixelRect? GameRect()
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                var h = eliteWindow;
                if (h == IntPtr.Zero || !IsWindowVisible(h))
                {
                    h = IntPtr.Zero;
                    foreach (var name in new[] { "EliteDangerous64", "EliteDangerous" })
                        foreach (var pr in Process.GetProcessesByName(name))
                            using (pr)
                                if (h == IntPtr.Zero && pr.MainWindowHandle != IntPtr.Zero)
                                    h = pr.MainWindowHandle;
                    eliteWindow = h;
                }

                if (h == IntPtr.Zero || !GetWindowRect(h, out var r) || r.Right - r.Left < 400 || r.Bottom - r.Top < 300) return null;
                return new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Each overlay's own default spot on the right of the main screen, stacked so they never overlap.</summary>
        private PixelPoint DefaultSpot()
        {
            var area = Screens?.Primary?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
            var width = Math.Max(300, (int)(Bounds.Width * (Screens?.Primary?.Scaling ?? 1)));
            // contacts sit on the left, like the game's contacts panel; the rest stack on the right
            if (id == OverlayContent.ContactsId) return new PixelPoint(area.X + 40, area.Y + (int)(area.Height * 0.18));
            // pickup toasts: in the middle, below the crosshair; collected list: on the left under contacts
            if (id == OverlayContent.PickupsId) return new PixelPoint(area.X + Math.Max(0, (area.Width - width) / 2), area.Y + (int)(area.Height * 0.64));
            if (id == OverlayContent.CollectedId) return new PixelPoint(area.X + 40, area.Y + (int)(area.Height * 0.58));
            // compass: centred at the top of the screen
            if (id == OverlayContent.CompassId) return new PixelPoint(area.X + Math.Max(0, (area.Width - width) / 2), area.Y + (int)(area.Height * 0.03));
            var slot = id == OverlayContent.TargetId ? 0 : id == OverlayContent.ExploreId ? 1 : id == OverlayContent.SrvId ? 2 : 3;
            return new PixelPoint(Math.Max(area.X, area.Right - width - 40), area.Y + (int)(area.Height * (0.08 + 0.22 * slot)));
        }

        /// <summary>Keeps the overlay on a monitor: back to its own spot when it's off every screen, nudged in when it hangs over an edge.</summary>
        private void KeepOnScreen(bool evenWhileMoving = false)
        {
            var screens = Screens?.All;
            if (screens == null || screens.Count == 0 || moving && !evenWhileMoving) return;
            var scale = Screens.ScreenFromWindow(this)?.Scaling ?? 1;
            var size = new PixelSize(Math.Max(60, (int)(Bounds.Width * scale)), Math.Max(40, (int)(Bounds.Height * scale)));
            var me = new PixelRect(Position, size);
            var screen = screens.FirstOrDefault(sc => sc.Bounds.Intersects(new PixelRect(me.X + 20, me.Y + 10, 40, 20)));
            PixelPoint pos;
            if (screen == null) pos = DefaultSpot();
            else
            {
                // hanging over the right / bottom edge: pull it in
                var b = screen.Bounds;
                var x = Math.Min(Math.Max(me.X, b.X), Math.Max(b.X, b.Right - size.Width));
                var y = Math.Min(Math.Max(me.Y, b.Y), Math.Max(b.Y, b.Bottom - size.Height));
                pos = new PixelPoint(x, y);
            }

            if (pos == Position) return;
            Position = pos;
            Config.X = pos.X;
            Config.Y = pos.Y;
            if (screen == null) Config.RelX = Config.RelY = null;
            OverlayManager.Save();
        }

        /// <summary>Remembers where the overlay sits inside the game window (called when you lock it after moving).</summary>
        public void RememberRelative()
        {
            var g = GameRect();
            if (g == null) return;
            Config.RelX = (Position.X - g.Value.X) / (double)g.Value.Width;
            Config.RelY = (Position.Y - g.Value.Y) / (double)g.Value.Height;
        }

        private void FollowGame()
        {
            if (moving || !Config.FollowWindow) return;
            var g = GameRect();
            if (g == null) return;
            if (Config.RelX == null || Config.RelY == null)
            {
                // first time we see the game: remember where the overlay sits inside it
                RememberRelative();
                OverlayManager.Save();
                return;
            }

            var pos = new PixelPoint(g.Value.X + (int)Math.Round(Config.RelX.Value * g.Value.Width), g.Value.Y + (int)Math.Round(Config.RelY.Value * g.Value.Height));
            if (pos != Position) Position = pos;
        }

        /// <summary>Settings from 2.2.34 measured positions against ED Toolbox's own window: forget those once.</summary>
        public static void FixOldRelativePositions(OverlayConfig c)
        {
            if (c.RelVersion >= 2) return;
            c.RelX = c.RelY = null;
            c.RelVersion = 2;
        }

        /// <summary>Is the game showing something the HUD isn't on (a cockpit panel, a map, a menu)?</summary>
        private bool GameLooksAway()
        {
            var focus = LiveJournal.Instance.Status?.GuiFocus ?? 0;
            if (focus >= 1 && focus <= 4) return Config.HideOnPanels;
            if (focus >= 5) return Config.HideOnMaps ?? id != OverlayContent.ExploreId;
            return false;
        }

        private void Housekeeping()
        {
            var show = ShowOnMonitor();
            lastShown = show;
            // the headset follows the game, not the desktop focus: alt-tabbing on the monitor doesn't blank the HUD in VR
            var vrShow = moving || panel.Children.Count > 0 && EliteRunning();
            // the window holds the layout the VR panel is drawn from, so it stays open (invisible) while VR needs it
            var keepWindow = show || VrOverlays.Connected && vrShow;
            if (keepWindow != IsVisible)
            {
                if (keepWindow) Show();
                else Hide();
            }

            var away = !moving && GameLooksAway();
            VrOverlays.Visibility(id, vrShow, away ? 0 : Math.Max(0.2, Math.Min(1, Config.Opacity)));
            // in the headset only, or hidden on the monitor while VR still shows it: keep the window but don't paint it
            var monitorOpacity = !show || VrOverlays.HideOnMonitor && !moving ? 0 : Math.Max(0.2, Math.Min(1, Config.Opacity));
            if (Math.Abs(Opacity - monitorOpacity) > 0.001) Opacity = monitorOpacity;
            if (!keepWindow) return;
            // fade with the HUD instead of hanging in front of a panel you turned to
            scaler.Opacity = away ? 0 : 1;
            FollowGame();
            KeepOnScreen();
            if (show) KeepOnTop(false);
        }

        /// <summary>
        /// Keeps the overlay above the game. Borderless games are often "topmost" themselves and win the z-order when
        /// they're activated, so when the game (or any window) is above us, we drop out of the topmost band and come
        /// back in on top of it. Never takes focus.
        /// </summary>
        private void KeepOnTop(bool force)
        {
            if (!OperatingSystem.IsWindows() || Handle == IntPtr.Zero || !IsVisible) return;
            var fg = GetForegroundWindow();
            var covered = force;
            if (!covered && fg != IntPtr.Zero && fg != Handle)
            {
                // is the foreground window above us? walk up from our window (bounded)
                // our own windows (other overlays, ED Toolbox) never count: otherwise two overlays take turns on top and flicker
                GetWindowThreadProcessId(fg, out var fgPid);
                if (fgPid != (uint)Environment.ProcessId)
                {
                    var w = Handle;
                    for (var i = 0; i < 400 && (w = GetWindow(w, GW_HWNDPREV)) != IntPtr.Zero; i++)
                        if (w == fg)
                        {
                            covered = true;
                            break;
                        }
                }
            }

            const uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_SHOWWINDOW;
            if (covered) SetWindowPos(Handle, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, flags);
        }

        private void HookForeground()
        {
            if (!OperatingSystem.IsWindows() || foregroundHook != IntPtr.Zero) return;
            foregroundProc = (h, ev, hwnd, o, c, t, time) => Dispatcher.UIThread.Post(() =>
            {
                Housekeeping();
                // the game finishes raising itself a moment after it's activated: check again shortly after
                DispatcherTimer.RunOnce(() => KeepOnTop(true), TimeSpan.FromMilliseconds(250));
                DispatcherTimer.RunOnce(() => KeepOnTop(false), TimeSpan.FromMilliseconds(1000));
            });
            foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, foregroundProc, 0, 0, WINEVENT_OUTOFCONTEXT);
        }
    }

    /// <summary>The overlays and their settings (overlays.json in the ED Toolbox data folder).</summary>
    public static class OverlayManager
    {
        private static Dictionary<string, OverlayConfig> configs;
        private static readonly Dictionary<string, OverlayWindow> windows = new Dictionary<string, OverlayWindow>();
        private static readonly Dictionary<string, Action<StackPanel>> fills = new Dictionary<string, Action<StackPanel>>();
        private static string FilePath => Path.Combine(BuildStore.Folder, "toolbox-overlays.json");

        public static OverlayConfig Config(string id)
        {
            if (configs == null)
            {
                try
                {
                    configs = File.Exists(FilePath) ? JsonConvert.DeserializeObject<Dictionary<string, OverlayConfig>>(File.ReadAllText(FilePath)) : null;
                }
                catch
                {
                    configs = null;
                }

                configs ??= new Dictionary<string, OverlayConfig>();
            }

            if (!configs.TryGetValue(id, out var c)) configs[id] = c = new OverlayConfig { RelVersion = 2 };
            OverlayWindow.FixOldRelativePositions(c);
            return c;
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(BuildStore.Folder);
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(configs, Formatting.Indented));
            }
            catch
            {
                // best effort
            }
        }

        public static OverlayWindow Window(string id) => windows.TryGetValue(id, out var w) ? w : null;

        /// <summary>Is any overlay being dragged into place right now?</summary>
        public static bool AnyMoving => windows.Values.Any(w => w.Moving);

        /// <summary>Is this window handle one of the overlays?</summary>
        public static bool IsOverlayHandle(IntPtr h) => windows.Values.Any(w => w.TryGetPlatformHandle()?.Handle == h);

        /// <summary>Re-checks every overlay's visibility now (one started or stopped moving).</summary>
        public static void HousekeepAll()
        {
            foreach (var w in windows.Values.ToList()) w.Recheck();
        }

        /// <summary>Redraws every open overlay (VR connected or gone, monitor copies on or off).</summary>
        public static void RefreshAll()
        {
            foreach (var w in windows.Values.ToList()) w.Redraw();
        }

        public static void RegisterAll()
        {
            _ = OverlayStyle.Theme; // load the saved colours before the first overlay opens
            // overlays saved on top of each other (2.2.35 put every off-screen overlay in the same spot): give each its own place
            var ids = new[] { OverlayContent.TargetId, OverlayContent.ExploreId, OverlayContent.SrvId, OverlayContent.MiningId, OverlayContent.ContactsId, OverlayContent.PickupsId, OverlayContent.CollectedId, OverlayContent.CompassId };
            for (var a = 0; a < ids.Length; a++)
            for (var b = 0; b < a; b++)
            {
                var ca = Config(ids[a]);
                var cb = Config(ids[b]);
                if (ca.X.HasValue && cb.X.HasValue && Math.Abs(ca.X.Value - cb.X.Value) < 40 && Math.Abs(ca.Y.Value - cb.Y.Value) < 40)
                {
                    ca.X = ca.Y = null;
                    ca.RelX = ca.RelY = null;
                }
            }

            Save();
            PickupTracker.Instance.ToastSeconds = Config(OverlayContent.PickupsId).ToastSeconds;
            foreach (var id in new[] { OverlayContent.SrvId, OverlayContent.MiningId, OverlayContent.ExploreId, OverlayContent.TargetId, OverlayContent.ContactsId, OverlayContent.PickupsId, OverlayContent.CollectedId, OverlayContent.CompassId })
            {
                var oid = id;
                Register(oid, p => OverlayContent.Compose(oid, Config(oid), p));
            }

            if (!App.Headless) VrOverlays.Start();
        }

        public static void Register(string id, Action<StackPanel> fill)
        {
            fills[id] = fill;
            if (Config(id).Enabled) Show(id, true);
        }

        public static void Show(string id, bool show)
        {
            var config = Config(id);
            config.Enabled = show;
            Save();
            if (show)
            {
                if (windows.ContainsKey(id) || !fills.TryGetValue(id, out var fill)) return;
                var w = new OverlayWindow(id, config, fill);
                windows[id] = w;
                w.Closed += (s, e) => windows.Remove(id);
                w.Show();
            }
            else if (windows.TryGetValue(id, out var w))
            {
                w.Close();
            }
        }

        /// <summary>Overlay settings card used on the Mining, Surface and Exploration pages.</summary>
        public static Control Controls(string id, string what, string name = "In-game overlay")
        {
            var config = Config(id);
            var show = new ToggleSwitch { IsChecked = config.Enabled, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
            Tap move = null;
            move = Btn("Move", () =>
            {
                var w = Window(id);
                if (w == null)
                {
                    show.IsChecked = true;
                    w = Window(id);
                }

                if (w == null) return;
                w.Moving = !w.Moving;
                ((TextBlock)move.Child).Text = w.Moving ? "Lock" : "Move";
            }, BtnKind.Soft, "Unlock to drag the overlay into place; press Lock when done (it becomes click-through)");
            var size = new Slider { Minimum = 0.6, Maximum = 2.0, Value = config.Scale, Width = 110, VerticalAlignment = VerticalAlignment.Center };
            var opacity = new Slider { Minimum = 0.3, Maximum = 1.0, Value = config.Opacity, Width = 100, VerticalAlignment = VerticalAlignment.Center };
            var onlyElite = new CheckBox { Content = "Only when Elite is in front", IsChecked = config.OnlyWhenElite, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(onlyElite, "Hide the overlay when you alt-tab away from the game, ED Toolbox included (except while you move an overlay). Overlays always hide when Elite isn't running.");
            var panels = new CheckBox { Content = "Fade when looking at a cockpit panel", IsChecked = config.HideOnPanels, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(panels, "The game tells us when you turn to the left / right / comms / role panel: the HUD swings away, so the overlay fades out until you look back");
            var maps = new CheckBox { Content = "Fade on maps & menus", IsChecked = config.HideOnMaps ?? id != OverlayContent.ExploreId, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(maps, "Galaxy / system map, station services, FSS, surface scanner, Codex");
            var follow = new CheckBox { Content = "Stick to the game window", IsChecked = config.FollowWindow, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(follow, "Keeps its place inside the game window when you move or resize it (windowed mode) or change resolution");
            panels.IsCheckedChanged += (s, e) =>
            {
                config.HideOnPanels = panels.IsChecked == true;
                Save();
            };
            maps.IsCheckedChanged += (s, e) =>
            {
                config.HideOnMaps = maps.IsChecked == true;
                Save();
            };
            follow.IsCheckedChanged += (s, e) =>
            {
                config.FollowWindow = follow.IsChecked == true;
                if (config.FollowWindow) Window(id)?.RememberRelative();
                Save();
            };

            show.IsCheckedChanged += (s, e) => Show(id, show.IsChecked == true);
            size.ValueChanged += (s, e) =>
            {
                config.Scale = size.Value;
                Window(id)?.SetScale(size.Value);
                Save();
            };
            opacity.ValueChanged += (s, e) =>
            {
                config.Opacity = opacity.Value;
                Window(id)?.SetOpacity(opacity.Value);
                Save();
            };
            onlyElite.IsCheckedChanged += (s, e) =>
            {
                config.OnlyWhenElite = onlyElite.IsChecked == true;
                Save();
            };

            Control Label(string t)
            {
                var l = T(t, 12, Look.Dim, FontWeight.Normal, false);
                l.VerticalAlignment = VerticalAlignment.Center;
                return l;
            }

            var desc = Kit.Dim("Shows " + what + " over Elite (Borderless / Windowed)", 11.5);
            desc.TextWrapping = TextWrapping.Wrap;
            desc.MaxWidth = 520;
            var title = V(0, T(name, 14, Look.Text, FontWeight.SemiBold, false), desc);
            var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in new Control[] { show, move, Label("Size"), size, Label("Opacity"), opacity, onlyElite, panels, maps, follow })
            {
                c.Margin = new Thickness(0, 2, 12, 2);
                row.Children.Add(c);
            }

            var vr = VrRow(id, config, Label);
            return Card(V(8, Cols("Auto,*", 24, title, row), vr), 16);
        }

        /// <summary>Where the overlay floats in the headset; only shown while VR mode is on.</summary>
        private static Control VrRow(string id, OverlayConfig config, Func<string, Control> label)
        {
            var place = VrOverlays.Place(id, config);
            var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            Slider Slide(double min, double max, double value, string tip, Action<double> set)
            {
                var sl = new Slider { Minimum = min, Maximum = max, Value = value, Width = 100, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(sl, tip);
                sl.ValueChanged += (s, e) =>
                {
                    set(Math.Round(sl.Value, 3));
                    Window(id)?.MoveVr();
                    Save();
                };
                return sl;
            }

            var x = Slide(-1.0, 1.0, place.X, "Left / right of your head, in metres", v => config.VrX = v);
            var y = Slide(-0.7, 0.7, place.Y, "Above / below your eyes, in metres (the panel's top edge)", v => config.VrY = v);
            var dist = Slide(0.3, 2.0, place.Distance, "How far in front of you, in metres", v => config.VrDistance = v);
            var size = Slide(0.4, 2.5, place.Size, "Panel size in the headset (separate from the monitor size)", v => config.VrSize = v);
            var head = new CheckBox { Content = "Follow my head", IsChecked = config.VrFollowHead, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(head, "Off: the panel stays put in the cockpit, like the game's own panels. On: it stays in the same spot of your view wherever you look.");
            head.IsCheckedChanged += (s, e) =>
            {
                config.VrFollowHead = head.IsChecked == true;
                Window(id)?.MoveVr();
                Save();
            };
            var reset = Btn("Default spot", () =>
            {
                config.VrX = config.VrY = config.VrDistance = config.VrSize = null;
                config.VrFollowHead = false;
                var d = VrOverlays.DefaultPlace(id);
                x.Value = d.X;
                y.Value = d.Y;
                dist.Value = d.Distance;
                size.Value = d.Size;
                head.IsChecked = false;
                config.VrX = config.VrY = config.VrDistance = config.VrSize = null;
                Window(id)?.MoveVr();
                Save();
            }, BtnKind.Ghost);
            var tag = T("VR", 12, Look.Accent, FontWeight.Bold, false);
            tag.VerticalAlignment = VerticalAlignment.Center;
            foreach (var c in new[] { tag, label("Left/right"), x, label("Up/down"), y, label("Distance"), dist, label("Size"), size, head, reset })
            {
                c.Margin = new Thickness(0, 2, 12, 2);
                row.Children.Add(c);
            }

            row.IsVisible = VrOverlays.Settings.Enabled;
            VrOverlays.StatusChanged += () => Ui(() => row.IsVisible = VrOverlays.Settings.Enabled);
            return row;
        }
    }

    /// <summary>What the overlays show. An empty panel hides the overlay.</summary>
    public static class OverlayContent
    {
        public const string SrvId = "srv", MiningId = "mining", ExploreId = "explore", TargetId = "target", ContactsId = "contacts", PickupsId = "pickups", CollectedId = "collected", CompassId = "compass";

        // ------------------------------------------------------------------ composition: blocks you can add, remove and reorder

        [ThreadStatic] private static string only;
        [ThreadStatic] private static HashSet<string> hidden;

        /// <summary>Inside a block's function: is this block the one being drawn?</summary>
        private static bool On(string block) => only == null || only == block;

        /// <summary>Is this detail (a label like "Faction" or "Shipyard") switched on?</summary>
        public static bool Field(string name) => hidden == null || !hidden.Contains(name);

        public class Block
        {
            public string Key, Name, Description;
            public Action<StackPanel> Draw;
            public string Owner; // overlay it belongs to; null = can go on any overlay
        }

        public static readonly List<Block> Blocks = new List<Block>
        {
            new Block { Key = "contacts.ships", Name = "Ships nearby", Description = "ships you targeted, that scanned / interdicted / attacked you, local chat", Draw = ContactShips },
            new Block { Key = "contacts.signals", Name = "Signals in this system", Description = "stations, carriers, conflict zones, resource sites, signal sources (time left), installations", Draw = ContactSignals },
            new Block { Key = "target.info", Owner = TargetId, Name = "Target", Description = "the locked ship, station, body or next system", Draw = p => Target(p) },
            new Block { Key = "target.bounties", Owner = TargetId, Name = "Bounty vouchers", Description = "unclaimed bounties, the last kill's bounty and the total with your Powerplay bonus (while a ship is targeted)", Draw = p => TargetBounties(p) },
            new Block { Key = "explore.next", Owner = ExploreId, Name = "Next jump", Description = "the system you'll jump to: new or visited, star", Draw = p => Explore(p) },
            new Block { Key = "explore.summary", Owner = ExploreId, Name = "This system", Description = "FSS %, first discoveries, bio, value now → up to", Draw = p => Explore(p) },
            new Block { Key = "explore.carried", Owner = ExploreId, Name = "On you (unsold)", Description = "exobiology and scan data you carry and haven't sold yet, with first-discovery / first-footfall bonuses; resets when you sell or die", Draw = p => ExploreCarried(p) },
            new Block { Key = "explore.bodies", Owner = ExploreId, Name = "Bodies to scan", Description = "bodies worth mapping or sampling, green to do / red done", Draw = p => Explore(p) },
            new Block { Key = "srv.scan", Owner = SrvId, Name = "Active sample", Description = "species, samples, distance to the last samples", Draw = p => Srv(p) },
            new Block { Key = "srv.bio", Owner = SrvId, Name = "Exobiology here", Description = "species on this body and progress", Draw = p => Srv(p) },
            new Block { Key = "srv.poi", Owner = SrvId, Name = "Points of interest", Description = "nearest sites, Guardian ruins, your bookmarks", Draw = p => Srv(p) },
            new Block { Key = "mining.last", Owner = MiningId, Name = "Last asteroid", Description = "verdict, content, motherlode, % left", Draw = p => Mining(p) },
            new Block { Key = "mining.session", Owner = MiningId, Name = "Session", Description = "prospected, refined t, t/h, limpets", Draw = p => Mining(p) },
            new Block { Key = "mining.refined", Owner = MiningId, Name = "Refined", Description = "top refined commodities", Draw = p => Mining(p) },
            new Block { Key = "compass.strip", Owner = CompassId, Name = "Compass", Description = "heading tape with degrees (near a planet, outside supercruise), gold marks for nearby places", Draw = p => Compass(p) },
            new Block { Key = "mining.cargo", Owner = MiningId, Name = "Cargo hold", Description = "tons used, free and total capacity, limpets left, with a fill bar", Draw = p => MiningCargo(p) },
            new Block { Key = "mining.refinery", Owner = MiningId, Name = "Refinery", Description = "each ton as it's refined, refining speed, what went in the hold lately, time until the hold is full, cargo scoop open/closed. The game doesn't report how full the refinery bins are, so those aren't shown", Draw = p => Refinery(p) },
            new Block { Key = "mining.rhino", Owner = MiningId, Name = "Rhino deposit radar", Description = "in the SRV: a top-down radar with the Rhino in the middle and the deposit as a cross-hair, metres ahead/behind and left/right, and the way back to the ship. The game doesn't say where deposits are, so a spot is saved when you refine there or press Ctrl+Alt+M over it", Draw = p => RhinoRadar(p) },
            new Block { Key = "pickups.toast", Owner = PickupsId, Name = "Pickup toasts", Description = "what you just collected, for a few seconds, with what you now have", Draw = p => PickupToasts(p) },
            // extras: can go on any overlay
            new Block { Key = "x.location", Name = "Location", Description = "system, body or station you're at", Draw = XLocation },
            new Block { Key = "x.fuel", Name = "Fuel & jump", Description = "fuel left, reservoir, jump range", Draw = XFuel },
            new Block { Key = "x.cargo", Name = "Cargo", Description = "tons carried of your capacity", Draw = XCargo },
            new Block { Key = "x.route", Name = "Route", Description = "jumps left, next star, scoopable", Draw = XRoute },
            new Block { Key = "x.legal", Name = "Legal & bounties", Description = "legal state, bounties and fines here", Draw = XLegal },
            new Block { Key = "x.credits", Name = "Credits", Description = "balance and unsold data", Draw = XCredits },
            new Block { Key = "x.missions", Name = "Missions", Description = "active missions, next to expire, massacre kills", Draw = XMissions },
            new Block { Key = "x.powerplay", Name = "Powerplay", Description = "your power, rank and merits", Draw = XPowerplay },
            new Block { Key = "x.faction", Name = "System faction", Description = "controlling faction, state, your reputation", Draw = XFaction },
            new Block { Key = "x.clock", Name = "Clock", Description = "local time and game time (UTC)", Draw = XClock },
            new Block { Key = "pickups.session", Name = "Collected this session", Description = "materials and cargo picked up since you loaded the game, and what you have in storage", Draw = p => CollectedSession(p) }
        };

        public static readonly Dictionary<string, string[]> Defaults = new Dictionary<string, string[]>
        {
            [TargetId] = new[] { "target.info", "target.bounties" },
            [ContactsId] = new[] { "contacts.ships", "contacts.signals" },
            [ExploreId] = new[] { "explore.next", "explore.summary", "explore.carried", "explore.bodies" },
            [SrvId] = new[] { "srv.scan", "srv.bio", "srv.poi" },
            [MiningId] = new[] { "mining.rhino", "mining.last", "mining.cargo", "mining.refinery", "mining.session", "mining.refined" },
            [PickupsId] = new[] { "pickups.toast" },
            [CollectedId] = new[] { "pickups.session" },
            [CompassId] = new[] { "compass.strip" }
        };

        /// <summary>Details of the compass you can switch off one by one.</summary>
        public static readonly string[] CompassFields = { "Places", "Samples" };

        /// <summary>Details of the pickup blocks you can switch off one by one.</summary>
        public static readonly string[] PickupFields = { "Storage", "Grade", "Shopping list" };

        /// <summary>Details of the Target block you can switch off one by one.</summary>
        public static readonly (string Group, string[] Fields)[] TargetFields =
        {
            ("Ship", new[] { "Pilot", "Legal", "Faction", "Power", "Shield", "Hull", "Subsystem", "Squadron", "Ship stats", "Scan hint" }),
            ("Station", new[] { "Pads", "Economy", "Body", "Special services", "Services", "Shipyard", "Outfitting", "Market" }),
            ("Body", new[] { "Distance", "Gravity", "Temp", "Atmosphere", "Landable", "Terraform", "Mapped", "Bio", "Geo", "Rings", "Genera", "Materials" }),
            ("System", new[] { "Your visits", "Star", "Bodies", "Value", "Stations", "Powerplay", "Security" }),
            ("Bounties", new[] { "Unclaimed", "By faction", "Last kill", "Powerplay bonus", "On target" })
        };

        /// <summary>Groups of the contacts blocks you can switch off one by one.</summary>
        public static readonly string[] ContactFields = { "Ships", "Stations", "Carriers", "Combat zones", "Resource sites", "Signal sources", "Installations", "Other signals" };

        private static void ContactShips(StackPanel p)
        {
            if (!Field("Ships")) return;
            var list = ContactsTracker.Instance.Ships();
            if (list.Count == 0) return;
            p.Children.Add(Header($"Ships: {list.Count}"));
            foreach (var c in list.Take(8))
            {
                var wanted = string.Equals(c.Legal, "Wanted", StringComparison.OrdinalIgnoreCase);
                var right = (c.Bounty > 0 ? ShortCr(c.Bounty) + " · " : "") + Ago(c.Seen);
                var name = (c.Commander ? "CMDR " : "") + (c.Name ?? "?").Replace("CMDR ", "") + (c.Ship != null ? "  " + c.Ship : "");
                p.Children.Add(Row(name, right, c.Hostile || wanted ? Bad : c.Commander ? OverlayWindow.InkPurple : Ink, Dim, 15));
                if (!string.IsNullOrEmpty(c.Note)) p.Children.Add(Line("   " + c.Note + (c.Legal != null && c.Legal != "Clean" ? " · " + c.Legal : ""), 11.5, wanted ? Bad : Dim));
            }
        }

        private static string Ago(DateTime t)
        {
            var m = (DateTime.UtcNow - t).TotalMinutes;
            return m < 1 ? "now" : $"{m:0} min";
        }

        private static void ContactSignals(StackPanel p)
        {
            var list = ContactsTracker.Instance.Signals();
            if (list.Count == 0) return;
            var order = new[] { "Stations", "Carriers", "Combat zones", "Resource sites", "Signal sources", "Installations", "Other signals" };
            var shown = list.Where(s => Field(s.Category)).ToList();
            if (shown.Count == 0) return;
            p.Children.Add(Header($"Signals: {shown.Count} · {ContactsTracker.Instance.System}"));
            foreach (var g in shown.GroupBy(s => s.Category).OrderBy(g => Array.IndexOf(order, g.Key)))
            {
                var items = g.ToList();
                IBrush brush = g.Key == "Combat zones" ? Bad : g.Key == "Signal sources" ? Gold : g.Key == "Resource sites" ? Good : g.Key == "Carriers" ? OverlayWindow.InkPurple : Ink;
                if (g.Key == "Carriers" && items.Count > 3)
                {
                    p.Children.Add(Row($"{items.Count} fleet carriers", string.Join(", ", items.Take(3).Select(c => c.Name)) + " …", brush, Dim, 14));
                    continue;
                }

                foreach (var s in items.OrderBy(x => x.Expires ?? DateTime.MaxValue).Take(g.Key == "Signal sources" ? 6 : 5))
                {
                    var right = s.Expires.HasValue ? Left(s.Expires.Value) : s.Threat > 0 ? "threat " + s.Threat : "";
                    if (s.Threat > 0 && s.Expires.HasValue) right = $"threat {s.Threat} · " + right;
                    var name = s.Category == "Signal sources" && !string.IsNullOrEmpty(s.UssType) && !s.Name.Contains(s.UssType) ? s.UssType : s.Name;
                    p.Children.Add(Row(name, right, s.Threat >= 3 ? Bad : brush, s.Threat >= 3 ? Bad : Dim, 14));
                }

                if (items.Count > (g.Key == "Signal sources" ? 6 : 5)) p.Children.Add(Line($"   +{items.Count - (g.Key == "Signal sources" ? 6 : 5)} more {g.Key.ToLowerInvariant()}", 11, Dim));
            }
        }

        private static string Left(DateTime t)
        {
            var span = t - DateTime.UtcNow;
            return span.TotalSeconds <= 0 ? "gone" : span.TotalMinutes >= 60 ? $"{(int)span.TotalHours}h {span.Minutes}m" : $"{(int)span.TotalMinutes}:{span.Seconds:00}";
        }

        // ------------------------------------------------------------------ pickups

        [ThreadStatic] private static OverlayConfig composing;
        [ThreadStatic] private static bool sample;

        /// <summary>What you have of a picked-up thing: count, storage cap (0 = none), grade (0 = none), shopping need (0 = not on the list).</summary>
        public static (int Have, int Cap, int Grade, int Need) Storage(Pickup p)
        {
            if (p.Category == "Commodities")
            {
                var lj = LiveJournal.Instance;
                var cargo = lj.Cargo;
                return (cargo != null && cargo.TryGetValue(p.Key, out var c) ? c : 0, lj.CargoCapacity, 0, 0);
            }

            var entry = Inventory.Instance.Entries().FirstOrDefault(e => string.Equals(e.Data.FormattedName, p.Key, StringComparison.OrdinalIgnoreCase))
                        ?? Inventory.Instance.Entries().FirstOrDefault(e => string.Equals(e.Data.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            if (entry == null) return (0, 0, 0, 0);
            var need = Inventory.Instance.ShoppingNeeds().FirstOrDefault(n => n.Entry == entry)?.Need ?? 0;
            var odyssey = entry.Data.Kind == EDEngineer.Models.Kind.OdysseyIngredient;
            return (Math.Max(0, entry.Count), odyssey ? 0 : entry.Data.MaximumCapacity, odyssey ? 0 : entry.Data.Rarity.Rank() ?? 0, need);
        }

        /// <summary>Does this pickup pass the overlay's filters (categories, grade, shopping list, item names)?</summary>
        public static bool Wanted(Pickup p, OverlayConfig c, (int Have, int Cap, int Grade, int Need) st)
        {
            if (c == null) return true;
            if (c.HiddenFields != null && c.HiddenFields.Contains(p.Category)) return false;
            if (c.MinGrade > 0 && st.Grade > 0 && st.Grade < c.MinGrade) return false;
            if (c.MinGrade > 0 && st.Grade == 0 && (p.Category == "Raw" || p.Category == "Manufactured" || p.Category == "Encoded")) return false;
            if (c.OnlyShopping && st.Need == 0) return false;
            var words = (c.ItemFilter ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim()).Where(w => w.Length > 0).ToList();
            if (words.Count > 0 && !words.Any(w => (p.Name ?? "").IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || p.Key.IndexOf(w.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            return true;
        }

        private static string StorageText((int Have, int Cap, int Grade, int Need) st, string category)
        {
            var parts = new List<string>();
            if (Field("Grade") && st.Grade > 0) parts.Add("G" + st.Grade);
            if (Field("Storage"))
            {
                if (st.Cap > 0) parts.Add(category == "Commodities" ? $"{st.Have} t in hold" : $"{st.Have}/{st.Cap}");
                else if (st.Have > 0) parts.Add(category == "Commodities" ? $"{st.Have} t in hold" : $"{st.Have} in locker");
            }

            if (Field("Shopping list") && st.Need > 0) parts.Add($"list {Math.Min(st.Have, st.Need)}/{st.Need}");
            return string.Join(" · ", parts);
        }

        private static IBrush StorageBrush((int Have, int Cap, int Grade, int Need) st, string category) =>
            category != "Commodities" && st.Cap > 0 && st.Have >= st.Cap ? Gold : st.Need > 0 && st.Have >= st.Need ? Good : Dim;

        /// <summary>The pickup toast: what you just collected, newest on top.</summary>
        public static void PickupToasts(StackPanel p)
        {
            var c = composing ?? OverlayManager.Config(PickupsId);
            var seconds = Math.Max(1, c.ToastSeconds);
            var list = PickupTracker.Instance.Recent(seconds);
            if (list.Count == 0 && sample)
            {
                // the settings page preview: the last things you picked up, or an example
                list = PickupTracker.Instance.Session().Take(3).ToList();
                if (list.Count == 0) list.Add(new Pickup { Key = "iron", Name = "Iron", Category = "Raw", Count = 3 });
            }

            var shown = 0;
            foreach (var r in list)
            {
                if (shown >= Math.Max(1, c.ToastLines)) break;
                var st = Storage(r);
                if (!Wanted(r, c, st)) continue;
                var full = r.Category != "Commodities" && st.Cap > 0 && st.Have >= st.Cap;
                var name = (r.Category == "Commodities" ? $"+{r.Count} t  " : $"+{r.Count}  ") + r.Name;
                var right = (full && Field("Storage") ? "FULL · " : "") + StorageText(st, r.Category);
                p.Children.Add(Row(name, right, Good, StorageBrush(st, r.Category), 16));
                shown++;
            }
        }

        /// <summary>Everything collected this game session, with what you have in storage.</summary>
        public static void CollectedSession(StackPanel p)
        {
            var c = composing;
            var all = PickupTracker.Instance.Session();
            var rows = new List<(Pickup r, (int Have, int Cap, int Grade, int Need) st)>();
            foreach (var r in all)
            {
                var st = Storage(r);
                if (!Wanted(r, c, st)) continue;
                rows.Add((r, st));
            }

            if (rows.Count == 0) return;
            var start = PickupTracker.Instance.SessionStart;
            p.Children.Add(Header($"Collected: {rows.Sum(x => x.r.Count):N0}" + (start.HasValue ? " · since " + start.Value.ToLocalTime().ToString("HH:mm") : "")));
            const int lines = 10;
            foreach (var (r, st) in rows.Take(lines))
                p.Children.Add(Row((r.Category == "Commodities" ? $"+{r.Count} t  " : $"+{r.Count}  ") + r.Name, StorageText(st, r.Category), Ink, StorageBrush(st, r.Category), 14));
            if (rows.Count > lines) p.Children.Add(Line($"   +{rows.Count - lines} more", 11, Dim));
        }

        /// <summary>The settings page preview of the pickup toast (shows an example when nothing was just collected).</summary>
        public static void ComposeSample(string id, OverlayConfig c, StackPanel p)
        {
            var old = sample;
            sample = true;
            try { Compose(id, c, p); }
            finally { sample = old; }
        }

        public static List<string> ItemsFor(string id, OverlayConfig c) => c.Items ?? (Defaults.TryGetValue(id, out var d) ? d.ToList() : new List<string>());

        /// <summary>Draws an overlay from its chosen blocks, in order.</summary>
        public static void Compose(string id, OverlayConfig c, StackPanel p)
        {
            var oldOnly = only;
            var oldHidden = hidden;
            var oldComposing = composing;
            composing = c;
            hidden = c.HiddenFields != null && c.HiddenFields.Count > 0 ? new HashSet<string>(c.HiddenFields) : null;
            try
            {
                foreach (var key in ItemsFor(id, c))
                {
                    var b = Blocks.FirstOrDefault(x => x.Key == key);
                    if (b == null) continue;
                    var before = p.Children.Count;
                    only = key;
                    try { b.Draw(p); }
                    catch (Exception ex) { p.Children.Add(Line(b.Name + ": " + ex.Message, 11, Bad)); }
                    // a thin gap between blocks
                    if (p.Children.Count > before && before > 0 && p.Children[before] is Control first) first.Margin = new Thickness(first.Margin.Left, first.Margin.Top + 6, first.Margin.Right, first.Margin.Bottom);
                }
            }
            finally
            {
                only = oldOnly;
                hidden = oldHidden;
                composing = oldComposing;
            }
        }

        private static void XLocation(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            var st = lj.Status;
            var ct = CommanderTracker.Instance;
            p.Children.Add(Header("Location"));
            p.Children.Add(Row(ct.System ?? "?", ct.Station ?? st?.BodyName ?? "", Ink, Dim, 15));
        }

        private static void XFuel(StackPanel p)
        {
            var st = LiveJournal.Instance.Status;
            var ct = CommanderTracker.Instance;
            if (st?.FuelMain == null) return;
            var cap = ct.FuelCapacity;
            var low = cap > 0 && st.FuelMain.Value / cap < 0.25;
            p.Children.Add(Row("Fuel", $"{st.FuelMain:0.0}" + (cap > 0 ? $" / {cap:0} t" : " t") + (st.FuelReservoir.HasValue ? $" · res {st.FuelReservoir:0.00}" : ""), Dim, low ? Bad : Good, 14));
            if (ct.JumpRange > 0) p.Children.Add(Row("Jump range", $"{ct.JumpRange:0.0} ly", Dim, Ink, 14));
        }

        private static void XCargo(StackPanel p)
        {
            var st = LiveJournal.Instance.Status;
            if (st?.Cargo == null) return;
            var cap = LiveJournal.Instance.CargoCapacity;
            p.Children.Add(Row("Cargo", cap > 0 ? $"{st.Cargo:0} / {cap} t · {Math.Max(0, cap - st.Cargo.Value):0} free" : $"{st.Cargo:0} t", Dim, Ink, 14));
        }

        private static void XRoute(StackPanel p)
        {
            List<RouteHop> hops;
            try { hops = NavRoute.Load(App.JournalFolder, out _); }
            catch { return; }
            var here = CommanderTracker.Instance.System;
            var rest = hops.Skip(hops.FindIndex(h => h.Name == here) + 1).ToList();
            if (rest.Count == 0) return;
            var next = rest[0];
            p.Children.Add(Row($"Route: {rest.Count} jumps", $"{rest.Sum(h => h.JumpLy):N0} ly", Dim, Ink, 14));
            p.Children.Add(Row("▶ " + next.Name, (next.StarClass ?? "?") + (next.Scoopable ? " ⛽" : next.Neutron ? " neutron" : next.WhiteDwarf ? " white dwarf" : " no scoop"), Ink, next.Scoopable ? Good : Gold, 14));
            var scoops = rest.Take(10).Count(h => h.Scoopable);
            p.Children.Add(Line($"scoopable in the next {Math.Min(10, rest.Count)}: {scoops}", 12, Dim));
        }

        private static void XLegal(StackPanel p)
        {
            var legal = LiveJournal.Instance.Status?.LegalState;
            LocalSystemInfo info;
            lock (LocalSystem.Instance.Sync) info = LocalSystem.Instance.Current;
            var (here, all, vHere, _) = LocalSystemWindow.LegalSummary(info);
            p.Children.Add(Row("Legal", legal ?? "?", Dim, legal == null || legal == "Clean" ? Good : Bad, 14));
            var b = here.Sum(l => l.Bounties);
            var f = here.Sum(l => l.Fines);
            if (b > 0) p.Children.Add(Row("Bounty here", ShortCr(b), Dim, Bad, 14));
            if (f > 0) p.Children.Add(Row("Fines here", ShortCr(f), Dim, Gold, 14));
            if (b == 0 && f == 0 && all.Count > 0) p.Children.Add(Row("Owed elsewhere", ShortCr(all.Sum(l => l.Bounties + l.Fines)), Dim, Gold, 14));
            if (vHere > 0) p.Children.Add(Row("Cash in here", ShortCr(vHere), Dim, Good, 14));
        }

        private static void XCredits(StackPanel p)
        {
            var c = CommanderTracker.Instance.Credits;
            if (c.HasValue) p.Children.Add(Row("Credits", ShortCr(c.Value), Dim, Ink, 14));
            var unsold = LiveJournal.Instance.UnsoldExplorationValue;
            if (unsold > 0) p.Children.Add(Row("Unsold data", ShortCr(unsold), Dim, Gold, 14));
        }

        private static void XMissions(StackPanel p)
        {
            var a = MissionTracker.Instance.Active();
            if (a.Count == 0) return;
            p.Children.Add(Row($"Missions: {a.Count}", ShortCr(a.Sum(m => m.Reward)), Dim, Gold, 14));
            var next = a.Where(m => m.State == "Active" && m.Expiry.HasValue).OrderBy(m => m.Expiry).FirstOrDefault();
            if (next != null) p.Children.Add(Row(next.Title ?? next.Name, MissionsPage.Left(next.Expiry), Ink, (next.Expiry.Value - DateTime.UtcNow).TotalHours < 2 ? Bad : Dim, 13));
            foreach (var s in a.Where(m => m.IsMassacre).GroupBy(m => m.TargetFaction))
            {
                var need = s.GroupBy(m => m.Faction).Max(g => g.Sum(m => m.KillCount));
                var done = s.GroupBy(m => m.Faction).Max(g => g.Sum(m => Math.Min(m.Kills, m.KillCount)));
                p.Children.Add(Row("⚔ " + s.Key, $"{done} / {need} kills", Ink, done >= need ? Good : Gold, 13));
            }
        }

        private static void XPowerplay(StackPanel p)
        {
            var ls = LocalSystem.Instance;
            if (ls.PledgedPower == null) return;
            var power = PowerplayData.Find(ls.PledgedPower)?.Name ?? ls.PledgedPower;
            p.Children.Add(Row(power, $"rank {ls.PowerRank ?? PowerplayData.RankFor(ls.Merits ?? 0)} · {ls.Merits ?? 0:N0} merits", OverlayWindow.InkPurple, Ink, 14));
        }

        private static void XFaction(StackPanel p)
        {
            LocalSystemInfo info;
            lock (LocalSystem.Instance.Sync) info = LocalSystem.Instance.Current;
            var f = info?.Controlling;
            if (f == null) return;
            p.Children.Add(Row(f.Name, LocalSystemWindow.Pretty(f.State) ?? "", Ink, Dim, 14));
            p.Children.Add(Row(info.Government + " · " + info.Security, f.MyReputation.HasValue ? LocalFaction.RepLabel(f.MyReputation) : "", Dim, f.MyReputation >= 35 ? Good : f.MyReputation < -35 ? Bad : Ink, 12.5));
        }

        private static void XClock(StackPanel p)
        {
            p.Children.Add(Row(DateTime.Now.ToString("HH:mm"), "game " + DateTime.UtcNow.ToString("HH:mm") + " UTC", Ink, Dim, 15));
        }

        /// <summary>Raised when data an overlay waits for arrives (e.g. station info from Spansh).</summary>
        public static event Action Updated;

        public static void RaiseUpdated() => Updated?.Invoke();

        /// <summary>A small monospace header line, like "Bio signals: 8".</summary>
        public static TextBlock Header(string text) => new TextBlock { Text = text, FontSize = 13, Foreground = Dim, FontFamily = OverlayStyle.HeaderFont, Margin = new Thickness(0, 0, 0, 2) };

        /// <summary>Name on the left (big), value on the right.</summary>
        public static Control Row(string left, string right, IBrush leftBrush = null, IBrush rightBrush = null, double size = 17)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinWidth = 320 };
            var l = new TextBlock { Text = left, FontSize = size, Foreground = leftBrush ?? Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var r = new TextBlock { Text = right ?? "", FontSize = size * 0.92, Foreground = rightBrush ?? Ink, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(r, 1);
            g.Children.Add(l);
            g.Children.Add(r);
            return g;
        }

        /// <summary>Label · value pairs in two columns.</summary>
        public static Control Facts(params (string key, string value, IBrush brush)[] facts)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var row = 0;
            foreach (var (k, v, b) in facts)
            {
                if (string.IsNullOrEmpty(v) || !Field(k)) continue;
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var kt = new TextBlock { Text = k, FontSize = 12.5, Foreground = Dim, FontFamily = OverlayStyle.HeaderFont, Margin = new Thickness(0, 1, 12, 1) };
                var vt = new TextBlock { Text = v, FontSize = 14, Foreground = b ?? Ink, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
                Grid.SetRow(kt, row);
                Grid.SetRow(vt, row);
                Grid.SetColumn(vt, 1);
                g.Children.Add(kt);
                g.Children.Add(vt);
                row++;
            }

            return g;
        }

        private static string Pct(double? v) => v.HasValue ? $"{(v.Value > 1.0001 ? v.Value : v.Value * 100):0}%" : null;

        /// <summary>Whatever you have targeted: a ship, a station, a body, or the system you'll jump to.</summary>
        public static void Target(StackPanel p)
        {
            var tt = TargetTracker.Instance;
            var kind = tt.Latest;
            if (kind == "ship")
            {
                ShipTarget t;
                lock (tt.Sync) t = tt.Ship;
                if (t != null) ShipTargetInfo(p, t);
                return;
            }

            if (kind != "destination") return;
            var lj = LiveJournal.Instance;
            ExploredSystem sys;
            lock (lj.Sync) sys = lj.System;
            string name;
            long? system;
            int? bodyId;
            lock (tt.Sync)
            {
                name = tt.Destination;
                system = tt.DestinationSystem;
                bodyId = tt.DestinationBody;
            }

            if (system.HasValue && sys != null && system.Value != sys.Address && system.Value != 0)
            {
                SystemTargetInfo(p, name, system.Value);
                return;
            }

            var layout = sys?.Name != null ? SystemInfoCard.Cached(sys.Name) : null;
            var station = layout?.AllStations.FirstOrDefault(st => string.Equals(st.Name, name, StringComparison.OrdinalIgnoreCase));
            ExploredBody body = null;
            if (station == null && bodyId.HasValue && sys != null)
                lock (lj.Sync)
                    sys.Bodies.TryGetValue(bodyId.Value, out body);
            if (station == null && body == null && sys != null)
                lock (lj.Sync)
                    body = sys.Bodies.Values.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

            if (station != null) StationInfo(p, station, layout);
            else if (body != null) BodyInfo(p, body, sys);
            else
            {
                var lb = layout?.Bodies.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase) || bodyId.HasValue && b.BodyId == bodyId);
                if (lb != null) LayoutBodyInfo(p, lb, sys?.Name);
                else
                {
                    p.Children.Add(Header("Target"));
                    p.Children.Add(Row(name, "", Ink, null, 19));
                    if (layout == null && sys?.Name != null)
                    {
                        p.Children.Add(Line("loading station data…", 12, Dim));
                        LoadLayout(sys.Name, sys.Address);
                    }
                    else p.Children.Add(Line("signal source, carrier or something Spansh doesn't know", 12, Dim));
                }
            }
        }

        private static readonly HashSet<string> loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static void LoadLayout(string name, long address)
        {
            lock (loading)
                if (!loading.Add(name)) return;
            System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    await SystemInfoCard.LoadAsync(name, address, System.Threading.CancellationToken.None);
                }
                catch
                {
                    // offline
                }

                lock (loading) loaded.Add(name);
                Dispatcher.UIThread.Post(() => Updated?.Invoke());
            });
        }

        private static readonly HashSet<string> loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A Spansh lookup for this system has finished (found or not).</summary>
        private static bool LayoutTried(string name)
        {
            lock (loading) return loaded.Contains(name);
        }

        private const int BountyKillSeconds = 90;

        /// <summary>Was a bounty kill made in the last few seconds (journal time)?</summary>
        public static bool BountyKillRecent(int seconds = BountyKillSeconds)
        {
            BountyKill last;
            lock (LocalSystem.Instance.Sync) last = LocalSystem.Instance.LastBounty;
            return last != null && (DateTime.UtcNow - last.Time).TotalSeconds < seconds;
        }

        private static string AgoLong(DateTime t)
        {
            var d = DateTime.UtcNow - t;
            return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{d.TotalMinutes:0} min ago" : d.TotalDays < 1 ? $"{d.TotalHours:0} h ago" : $"{d.TotalDays:0} d ago";
        }

        /// <summary>
        /// Bounty vouchers you carry, the last kill's bounty and the total with your Powerplay bounty bonus. Shown while a
        /// ship is targeted and for a short while after a bounty kill.
        /// </summary>
        public static void TargetBounties(StackPanel p)
        {
            var ls = LocalSystem.Instance;
            var vouchers = ls.BountyVouchers();
            BountyKill last;
            string power;
            int? rank;
            LocalSystemInfo here;
            lock (ls.Sync)
            {
                last = ls.LastBounty;
                power = ls.PledgedPower;
                rank = ls.PowerRank;
                here = ls.Current;
            }

            var tt = TargetTracker.Instance;
            ShipTarget ship = null;
            if (tt.Latest == "ship")
                lock (tt.Sync)
                    ship = tt.Ship;

            var total = vouchers.Values.Sum();
            if (sample && total == 0 && last == null)
            {
                // the settings page preview with no bounty history: an example
                vouchers = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase) { ["Example Federal Alliance"] = 1_250_000, ["Example Defence Force"] = 380_000 };
                total = vouchers.Values.Sum();
                last = new BountyKill { Target = "Python", VictimFaction = "Example Pirates", Reward = 310_000, Time = DateTime.UtcNow.AddMinutes(-2) };
            }

            if (!sample && ship == null && !BountyKillRecent()) return;
            if (total == 0 && last == null && (ship == null || ship.Bounty == 0)) return;

            var pi = PowerplayData.Find(power);
            var manual = composing?.BountyBonus;
            var bonus = manual ?? (pi != null && rank.HasValue ? PowerplayData.BountyBonusEstimate(pi, rank.Value) : 0);
            var est = manual == null ? " (est.)" : "";
            long WithBonus(long v) => v * (100 + bonus) / 100;

            p.Children.Add(Header("Bounty vouchers"));
            if (Field("Unclaimed"))
            {
                p.Children.Add(Row("Unclaimed", total > 0 ? ShortCr(total) : "none", Dim, total > 0 ? Gold : Dim, 17));
                if (Field("By faction") && vouchers.Count > 1)
                {
                    var top = vouchers.OrderByDescending(v => v.Value).ToList();
                    p.Children.Add(Line(string.Join(" · ", top.Take(3).Select(v => $"{v.Key} {Charts.Short(v.Value)}")) + (top.Count > 3 ? $" · +{top.Count - 3} more" : ""), 11.5, Dim));
                }
            }

            if (Field("Last kill") && last != null)
            {
                var shipName = OutfittingData.Instance.Ships.FirstOrDefault(s => string.Equals(s.Key, last.Target, StringComparison.OrdinalIgnoreCase))?.Name ?? last.Target;
                p.Children.Add(Row("Last kill", ShortCr(last.Reward), Dim, Good, 15));
                var who = string.Join(" · ", new[] { shipName, last.Pilot, last.VictimFaction, last.Shared ? "shared with wing" : null, AgoLong(last.Time) }.Where(x => !string.IsNullOrEmpty(x)));
                p.Children.Add(Line(who, 11.5, Dim));
            }

            if (Field("On target") && ship != null && ship.Bounty > 0 && bonus > 0)
                p.Children.Add(Row("On target", $"{ShortCr(ship.Bounty)} → {ShortCr(WithBonus(ship.Bounty))}", Dim, Gold, 14));

            if (!Field("Powerplay bonus")) return;
            if (manual == null && pi == null)
            {
                p.Children.Add(Line(power == null ? "not pledged to a power: no Powerplay bounty bonus" : $"{power}: unknown power, no bonus", 11.5, Dim));
                return;
            }

            if (bonus <= 0)
            {
                p.Children.Add(Line(manual != null ? "Powerplay bounty bonus set to 0%" : $"{pi.Short} has no bounty payout perk", 11.5, Dim));
                return;
            }

            var name = pi?.Short ?? "Powerplay";
            p.Children.Add(Row($"With {name} +{bonus}%{est}", ShortCr(WithBonus(total)), Dim, Good, 17));
            var herePower = PowerplayData.Find(here?.ControllingPower);
            var inTerritory = pi != null && herePower == pi;
            var where = pi == null ? "in your power's territory" : inTerritory ? $"you're in {name} territory: cash in here" : $"only when cashed in inside {name} territory";
            var note = manual == null && rank.HasValue ? $" · rank {rank} estimate" : "";
            p.Children.Add(Line(where + note, 11.5, inTerritory ? Good : Dim));
        }

        private static void ShipTargetInfo(StackPanel p, ShipTarget t)
        {
            var wanted = string.Equals(t.LegalStatus, "Wanted", StringComparison.OrdinalIgnoreCase) || string.Equals(t.LegalStatus, "WantedEnemy", StringComparison.OrdinalIgnoreCase);
            p.Children.Add(Header($"Target: ship · scan {Math.Min(3, t.ScanStage)}/3"));
            p.Children.Add(Row(t.Ship ?? "Ship", t.Bounty > 0 ? ShortCr(t.Bounty) : "", Ink, Gold, 20));
            if (t.Pilot != null && Field("Pilot")) p.Children.Add(Row(t.Pilot, t.PilotRank ?? "", Dim, Dim, 14));
            p.Children.Add(Facts(
                ("Legal", t.LegalStatus, wanted ? Bad : Good),
                ("Faction", t.Faction, null),
                ("Power", t.Power, OverlayWindow.InkPurple),
                ("Shield", Pct(t.Shield), t.Shield < 0.0001 ? Bad : Good),
                ("Hull", Pct(t.Hull), t.Hull < 50 && t.Hull > 1 || t.Hull < 0.5 ? Bad : null),
                ("Subsystem", t.Subsystem != null ? t.Subsystem + (t.SubsystemHealth.HasValue ? " · " + Pct(t.SubsystemHealth) : "") : null, Gold),
                ("Squadron", t.Squadron, null)));
            var def = OutfittingData.Instance.Ships.FirstOrDefault(s => string.Equals(s.Key, t.ShipKey, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Name, t.Ship, StringComparison.OrdinalIgnoreCase));
            if (def != null && Field("Ship stats"))
                p.Children.Add(Line($"{def.Manufacturer} · {(def.Size == 1 ? "small" : def.Size == 2 ? "medium" : "large")} · hull {def.HullMass:0} t · {def.Speed:0}/{def.Boost:0} m/s · shield {def.BaseShield:0} · armour {def.BaseArmour:0}", 12, Dim));
            if (t.ScanStage < 3 && Field("Scan hint")) p.Children.Add(Line("keep it targeted for a full scan (pilot, bounty, legal status)", 11.5, Dim));
        }

        private static void StationInfo(StackPanel p, NearStation st, SystemLayout layout)
        {
            p.Children.Add(Header($"Target: {(st.IsSettlement ? "settlement" : st.IsCarrier ? "carrier" : "station")} · {st.Type}"));
            p.Children.Add(Row(st.Name, st.DistanceLs.HasValue ? $"{st.DistanceLs:N0} ls" : "", Ink, Dim, 20));
            var rep = LocalSystem.Instance.Reputation(st.Faction);
            p.Children.Add(Facts(
                ("Pads", (st.LargePads > 0 ? $"L {st.LargePads}  " : "") + (st.MediumPads > 0 ? $"M {st.MediumPads}  " : "") + (st.SmallPads > 0 ? $"S {st.SmallPads}" : ""), st.LargePads > 0 ? Good : Gold),
                ("Economy", st.Economy, null),
                ("Faction", st.Faction != null ? st.Faction + (rep.HasValue ? $" · {LocalFaction.RepLabel(rep)}" : "") : null, rep < -35 ? Bad : rep >= 35 ? Good : null),
                ("Body", st.Body, null)));
            var key = new[] { ("Material Trader", "Mat trader" + (st.MaterialTraderType != null ? " (" + st.MaterialTraderType + ")" : "")), ("Technology Broker", "Tech broker"), ("Interstellar Factors Contact", "Interstellar Factors"), ("Universal Cartographics", "Cartographics"), ("Vista Genomics", "Vista Genomics"), ("Black Market", "Black market") };
            var special = key.Where(k => st.Has(k.Item1)).Select(k => k.Item2).ToList();
            if (special.Count > 0 && Field("Special services")) p.Children.Add(Line("★ " + string.Join(" · ", special), 14, Gold, true));
            var basic = new[] { "Market", "Outfitting", "Shipyard", "Refuel", "Repair", "Restock", "Crew Lounge", "Pioneer Supplies", "Frontline Solutions", "Apex Interstellar", "Bartender", "Search and Rescue" }.Where(st.Has).ToList();
            if (basic.Count > 0 && Field("Services")) p.Children.Add(Line(string.Join(" · ", basic), 12.5, Ink));
            if (st.Ships.Count > 0 && Field("Shipyard")) p.Children.Add(Line($"Shipyard ({st.Ships.Count}): " + string.Join(", ", st.Ships.Take(14)) + (st.Ships.Count > 14 ? " …" : ""), 12, Dim));
            if (st.OutfittingModules > 0 && Field("Outfitting")) p.Children.Add(Line($"Outfitting: {st.OutfittingModules} modules", 12, Dim));
            if (st.Market.Count > 0 && Field("Market")) p.Children.Add(Line($"Market: {st.Market.Count} commodities" + (st.MarketUpdated.HasValue ? $" · updated {st.MarketUpdated.Value.ToLocalTime():d MMM}" : ""), 12, Dim));
        }

        private static void BodyInfo(StackPanel p, ExploredBody b, ExploredSystem sys)
        {
            var name = SystemLayoutParser.ShortName(b.Name, sys.Name);
            var lay = sys.ToLayout();
            p.Children.Add(Header($"Target: {(b.IsStar ? "star" : "body")} · {b.SubType ?? "not scanned yet"}"));
            var value = b.MappedByMe || b.IsStar ? b.EstimatedPayout : b.PotentialPayout;
            p.Children.Add(Row(name, ShortCr(value) + (b.FirstDiscovery ? " ★FD" : ""), Ink, b.Valuable ? Gold : Ink, 20));
            var bio = Math.Max(b.Count("Biological"), b.Organics.Count);
            var (got, max) = b.BioPayout(lay);
            p.Children.Add(Facts(
                ("Distance", b.DistanceLs.HasValue ? $"{b.DistanceLs:N0} ls" : null, null),
                ("Gravity", b.Gravity.HasValue ? $"{b.Gravity:0.00} g" : null, b.Gravity > 2 ? Bad : null),
                ("Temp", b.Temperature.HasValue ? $"{b.Temperature:N0} K" : null, null),
                ("Atmosphere", string.IsNullOrEmpty(b.Atmosphere) ? null : b.Atmosphere, null),
                ("Landable", b.IsStar ? null : b.Landable ? "yes" : "no", b.Landable ? Good : Dim),
                ("Terraform", b.ToLayout().Terraformable ? "terraformable" : null, Gold),
                ("Mapped", b.IsStar ? null : b.MappedByMe ? "✓ by you" : b.WasMapped == true ? "by someone (no first-mapped bonus)" : b.WasMapped == false ? "not yet: first mapping bonus" : null, b.MappedByMe ? Dim : Good),
                ("Bio", bio > 0 ? $"{b.BioDone}/{bio} · " + (max > 0 ? ShortCr(max) : "?") + (b.WasFootfalled == false ? " ×5 first footfall" : "") : null, Good),
                ("Geo", b.Count("Geological") > 0 ? b.Count("Geological").ToString() : null, Gold),
                ("Rings", b.Rings.Count > 0 ? string.Join(", ", b.Rings.Select(r => r.Type?.Replace("eRingClass_", "") ?? "ring")) : null, null)));
            if (b.Genuses.Count > 0 && Field("Genera")) p.Children.Add(Line("🌿 " + string.Join(", ", b.Genuses), 12.5, Good));
            if (b.Materials.Count > 0 && Field("Materials")) p.Children.Add(Line(string.Join("  ", b.Materials.OrderByDescending(m => m.Value).Take(6).Select(m => $"{m.Key} {m.Value:0.#}%")), 12, Dim));
        }

        private static void LayoutBodyInfo(StackPanel p, LayoutBody b, string system)
        {
            p.Children.Add(Header($"Target: {(b.IsStar ? "star" : "body")} · {b.SubType} (Spansh)"));
            p.Children.Add(Row(SystemLayoutParser.ShortName(b.Name, system), ShortCr(b.Payout(!b.IsStar && b.Valuable, false, false)), Ink, b.Valuable ? Gold : Ink, 20));
            p.Children.Add(Facts(
                ("Distance", b.DistanceLs.HasValue ? $"{b.DistanceLs:N0} ls" : null, null),
                ("Gravity", b.Gravity.HasValue ? $"{b.Gravity:0.00} g" : null, null),
                ("Landable", b.IsStar ? null : b.Landable ? "yes" : "no", b.Landable ? Good : Dim),
                ("Bio", b.Count("Biological") > 0 ? b.Count("Biological").ToString() : null, Good),
                ("Geo", b.Count("Geological") > 0 ? b.Count("Geological").ToString() : null, Gold),
                ("Stations", b.Stations.Count > 0 ? string.Join(", ", b.Stations.Select(s => s.Name).Take(4)) : null, null)));
        }

        private static void SystemTargetInfo(StackPanel p, string name, long address)
        {
            p.Children.Add(Header("Target: system (next jump)"));
            var visited = VisitedDb.Instance.Get(address, name);
            var layout = SystemInfoCard.Cached(name);
            p.Children.Add(Row(name, visited == null ? "new" : visited.FullyScanned ? "✓ scanned" : "visited", Ink, visited == null ? Good : OverlayWindow.InkPurple, 20));
            if (visited != null && Field("Your visits")) p.Children.Add(Line(visited.Summary + $" · last {visited.LastVisit.ToLocalTime():d}", 12, OverlayWindow.InkPurple));
            if (layout == null)
            {
                LoadLayout(name, address);
                p.Children.Add(Line("loading from Spansh…", 12, Dim));
                return;
            }

            var star = layout.MainStar;
            p.Children.Add(Facts(
                ("Star", star?.SubType + (star?.Scoopable == true ? " · scoopable ⛽" : ""), star?.Scoopable == true ? Good : Gold),
                ("Bodies", layout.BodyCount > 0 ? $"{layout.Bodies.Count} known of {layout.BodyCount}" : layout.Bodies.Count > 0 ? $"{layout.Bodies.Count} known" : "none known: maybe undiscovered", layout.Bodies.Count == 0 ? Good : null),
                ("Value", layout.ValuableBodies > 0 ? $"{layout.ValuableBodies} worth mapping · ≈{ShortCr(layout.EstimatedValue)}" : null, Gold),
                ("Bio", layout.BioSignals > 0 ? $"{layout.BioSignals} signals on {layout.BioBodies} bodies" : null, Good),
                ("Stations", layout.Ports + layout.Settlements > 0 ? $"{layout.Ports} stations · {layout.Settlements} settlements" : null, null),
                ("Powerplay", layout.ControllingPower, OverlayWindow.InkPurple),
                ("Security", layout.Security, null)));
        }
        private static IBrush Good => OverlayWindow.InkGood;
        private static IBrush Bad => OverlayWindow.InkBad;
        private static IBrush Gold => OverlayWindow.InkGold;
        private static IBrush Dim => OverlayWindow.InkDim;
        private static IBrush Ink => OverlayWindow.Ink;

        public static TextBlock Line(string text, double size, IBrush brush, bool bold = false) =>
            new TextBlock { Text = text, FontSize = size, Foreground = brush, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap };

        public static void Srv(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            StatusInfo st;
            ExoSpecies active;
            ExploredBody activeBody;
            ExploredSystem sys;
            lock (lj.Sync)
            {
                st = lj.Status;
                active = lj.ActiveScan;
                activeBody = lj.ActiveScanBody;
                sys = lj.System;
            }

            var body = lj.CurrentExploredBody;
            var radius = st.PlanetRadius ?? (body?.RadiusKm * 1000) ?? 0;

            if (On("srv.scan") && active != null && (body == null || activeBody == null || body.BodyId == activeBody.BodyId))
            {
                var dots = string.Concat(Enumerable.Range(1, 3).Select(i => i <= active.Stage ? "●" : "○"));
                var value = active.Reward * (activeBody?.WasFootfalled == false ? 5 : 1);
                p.Children.Add(Line($"{active.Species}   {dots}", 16, Good, true));
                p.Children.Add(Line($"{ShortCr(value)}   ·   colony range {active.Range} m", 12, Dim));
                if (st.HasPosition && radius > 0 && active.Samples.Count > 0)
                {
                    var distances = active.Samples.Select(s => LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, s[0], s[1], radius)).ToList();
                    var nearest = distances.Min();
                    var ok = nearest >= active.Range;
                    p.Children.Add(Line(ok ? "✓ OK TO SAMPLE" : $"✗ TOO CLOSE: {LiveJournal.FormatDistance(active.Range - nearest)} more", 20, ok ? Good : Bad, true));
                    for (var i = 0; i < active.Samples.Count; i++)
                    {
                        var s = active.Samples[i];
                        var bearing = LiveJournal.Bearing(st.Latitude.Value, st.Longitude.Value, s[0], s[1]);
                        p.Children.Add(Line($"sample {i + 1}: {LiveJournal.FormatDistance(distances[i])}  {Arrow(bearing - (st.Heading ?? 0))}", 13, distances[i] >= active.Range ? Dim : Bad));
                    }
                }

                return;
            }

            if (On("srv.bio") && body != null && st.HasPosition && (body.Count("Biological") > 0 || body.Organics.Count > 0))
            {
                var total = Math.Max(body.Count("Biological"), body.Organics.Count);
                p.Children.Add(Line($"Exobiology {body.BioDone}/{total}" + (body.WasFootfalled == false ? "   ·   ×5 first footfall" : ""), 15, body.BioDone >= total ? Dim : Good, true));
                foreach (var o in body.Organics.Values) p.Children.Add(Line($"{(o.Complete ? "✓" : "…")} {o.Species}  {o.Stage}/3", 13, o.Complete ? Dim : Good));
                foreach (var g in body.Genuses.Where(g => !body.Organics.Values.Any(o => o.Genus != null && g.StartsWith(o.Genus.Substring(0, Math.Min(5, o.Genus.Length)), StringComparison.OrdinalIgnoreCase))))
                    p.Children.Add(Line($"○ {g}  ·  range {BioData.ColonyRange(g)} m", 13, Ink));
            }

            if (On("srv.poi") && body != null && st.HasPosition && radius > 0)
            {
                var shortBody = SystemLayoutParser.ShortName(body.Name, sys.Name);
                var targets = body.Pois.Select(x => (x.Name, x.Lat, x.Lon))
                                  .Concat(GuardianData.InSystem(sys.Address, sys.Name).Where(g => g.Lat.HasValue && string.Equals(g.Body, shortBody, StringComparison.OrdinalIgnoreCase)).Select(g => (g.Title, g.Lat.Value, g.Lon.Value)))
                                  .Concat(lj.Bookmarks.Where(b => string.Equals(b.Body, body.Name, StringComparison.OrdinalIgnoreCase)).Select(b => ("📍 " + (b.Note ?? "bookmark"), b.Lat, b.Lon)))
                                  .Select(t => (t.Item1, d: LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, t.Item2, t.Item3, radius), b: LiveJournal.Bearing(st.Latitude.Value, st.Longitude.Value, t.Item2, t.Item3)))
                                  .OrderBy(t => t.d).Take(2).ToList();
                foreach (var t in targets) p.Children.Add(Line($"{t.Item1}: {LiveJournal.FormatDistance(t.d)}  {Arrow(t.b - (st.Heading ?? 0))} {t.b:0}°", 13, Gold));
            }
        }

        // ------------------------------------------------------------------ compass

        /// <summary>
        /// The game only reports a heading (Status.json) near a planet: low flight, glide, SRV, on foot. In rings and
        /// deep space there is none, so the compass hides itself there instead of showing a made-up direction.
        /// </summary>
        public static void Compass(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            var st = lj.Status;
            var strip = new CompassStrip { Margin = new Thickness(0, 2, 0, 2) };
            if (st != null && st.Heading.HasValue && st.NormalSpace) strip.Heading = st.Heading.Value;
            else if (sample) strip.Heading = 47;
            else return;

            if (st != null && st.HasPosition)
            {
                var body = lj.CurrentExploredBody;
                var radius = st.PlanetRadius ?? (body?.RadiusKm * 1000) ?? 0;
                if (radius > 0)
                {
                    double Bear(double lat, double lon) => LiveJournal.Bearing(st.Latitude.Value, st.Longitude.Value, lat, lon);
                    double Dist(double lat, double lon) => LiveJournal.Distance(st.Latitude.Value, st.Longitude.Value, lat, lon, radius);
                    if (Field("Samples") && lj.ActiveScan != null && (body == null || lj.ActiveScanBody == null || body.BodyId == lj.ActiveScanBody.BodyId))
                        foreach (var s in lj.ActiveScan.Samples)
                            strip.Marks.Add((Bear(s[0], s[1]), "sample"));
                    if (Field("Places") && body != null)
                    {
                        var sys = lj.System;
                        var shortBody = sys != null ? SystemLayoutParser.ShortName(body.Name, sys.Name) : body.Name;
                        var places = body.Pois.Select(x => (x.Name, x.Lat, x.Lon))
                                         .Concat(sys == null ? Enumerable.Empty<(string, double, double)>() : GuardianData.InSystem(sys.Address, sys.Name).Where(g => g.Lat.HasValue && string.Equals(g.Body, shortBody, StringComparison.OrdinalIgnoreCase)).Select(g => (g.Title, g.Lat.Value, g.Lon.Value)))
                                         .Concat(lj.Bookmarks.Where(b => string.Equals(b.Body, body.Name, StringComparison.OrdinalIgnoreCase)).Select(b => (b.Note ?? "bookmark", b.Lat, b.Lon)))
                                         .OrderBy(t => Dist(t.Item2, t.Item3)).Take(3);
                        foreach (var t in places) strip.Marks.Add((Bear(t.Item2, t.Item3), t.Item1));
                    }
                }
            }
            else if (sample) strip.Marks.Add((95, "example"));

            p.Children.Add(strip);
        }

        public static void Explore(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            var db = VisitedDb.Instance;
            ExploredSystem sys;
            string targetName, targetClass;
            long targetAddress;
            int? jumpsLeft;
            lock (lj.Sync)
            {
                sys = lj.System;
                targetName = lj.TargetName;
                targetAddress = lj.TargetAddress;
                targetClass = lj.TargetStarClass;
                jumpsLeft = lj.TargetJumpsLeft;
            }

            if (On("explore.next") && targetName != null && targetAddress != sys.Address)
            {
                var t = db.Get(targetAddress, targetName);
                var scoop = !string.IsNullOrEmpty(targetClass) && "KGBFOAM".IndexOf(targetClass[0]) >= 0 && targetClass.Length == 1;
                p.Children.Add(Line($"▶ {targetName}  ({targetClass}{(scoop ? " ⛽" : "")})" + (jumpsLeft > 0 ? $"   {jumpsLeft} jumps left" : ""), 14, Ink, true));
                if (t == null) p.Children.Add(Line(db.Ready ? "NEW: never visited" : "checking history…", 17, Good, true));
                else
                {
                    p.Children.Add(Line(t.FullyScanned ? "✓ ALREADY SCANNED" : "VISITED BEFORE", 17, OverlayWindow.InkPurple, true));
                    p.Children.Add(Line(t.Summary + $"  ·  last {t.LastVisit.ToLocalTime():d}", 12, OverlayWindow.InkPurple));
                }
            }

            if (string.IsNullOrEmpty(sys.Name)) return;
            var rec = db.Get(sys.Address, sys.Name);
            List<ExploredBody> bodies;
            SystemLayout lay;
            int scanned, found = 0, fromKnown;
            SystemLayout known;
            lock (lj.Sync)
            {
                scanned = sys.ScannedCount;
                if (sys.BodyCount.HasValue && sys.BodyCount > 0) found = sys.DiscoveredCount;
                // In already-known systems the honk reveals every body but the game writes no Scan events for
                // them, so the journal alone prices the system at 0 cr: fill the gaps from Spansh.
                var gaps = scanned < Math.Max(found, sys.Bodies.Count);
                known = gaps ? SystemInfoCard.Cached(sys.Name) : null;
                if (gaps && known == null && sys.Address != 0) LoadLayout(sys.Name, sys.Address);
                bodies = sys.WithKnown(known, out fromKnown);
                lay = fromKnown > 0 ? known : sys.ToLayout();
            }

            var parts = new List<string>();
            if (sys.BodyCount.HasValue && sys.BodyCount > 0)
            {
                var note = scanned >= found ? "" : fromKnown > 0 ? $" ({scanned} scanned, rest from Spansh)" : known == null && sys.Address != 0 && !LayoutTried(sys.Name) ? $" ({scanned} scanned, loading Spansh…)" : $" ({scanned} scanned)";
                parts.Add($"FSS {found * 100 / sys.BodyCount.Value}%" + (found >= sys.BodyCount ? " ✓" : "") + note);
            }
            var first = bodies.Count(b => b.FirstDiscovery);
            if (first > 0) parts.Add($"★ {first} first");
            var bio = bodies.Sum(b => b.Count("Biological"));
            if (bio > 0) parts.Add($"bio {bodies.Sum(b => b.BioDone)}/{bio}");
            var worth = bodies.Count(b => b.Valuable && !b.MappedByMe);
            if (worth > 0) parts.Add($"{worth} to map");
            var payout = bodies.Sum(b => b.EstimatedPayout);

            var potential = bodies.Where(b => !b.IsStar && b.Valuable).Sum(b => b.PotentialPayout) + bodies.Where(b => b.IsStar || !b.Valuable).Sum(b => b.EstimatedPayout)
                            + bodies.Sum(b => b.BioPayout(lay).max);
            parts.Add("≈" + ShortCr(payout) + (potential > payout * 1.05 ? $" → up to {ShortCr(potential)}" : ""));
            if (On("explore.summary"))
            {
                p.Children.Add(Line($"Here: {sys.Name}" + (rec != null && rec.Visits > 1 ? $"  (visit {rec.Visits})" : ""), 13, Dim, true));
                p.Children.Add(Line(string.Join("  ·  ", parts), 13, first > 0 || bio > 0 ? Gold : Ink));
            }

            if (!On("explore.bodies")) return;

            // bodies worth a detailed surface scan or with life: green = still to do, red = already done
            var rows = new List<(double order, TextBlock line)>();
            foreach (var b in bodies.Where(b => !b.IsStar && b.Valuable))
            {
                var name = SystemLayoutParser.ShortName(b.Name, sys.Name);
                var bonus = (b.FirstDiscovery ? " ★FD" : "") + (b.WasMapped == false ? " ★FM" : "");
                var kind = b.SubType == "Earth-like world" ? "ELW" : b.SubType == "Water world" ? "WW" : b.SubType == "Ammonia world" ? "AW" : b.ToLayout().Terraformable ? "TF" : "";
                var done = b.MappedByMe;
                var text = done ? $"✓ {name}  {kind}  mapped  {ShortCr(b.EstimatedPayout)}" : $"◎ {name}  {kind}  DSS  {ShortCr(b.PotentialPayout)}{bonus}";
                rows.Add((done ? 1e12 + (b.DistanceLs ?? 0) : b.DistanceLs ?? 0, Line(text, 13, done ? Bad : Good, !done)));
            }

            foreach (var b in bodies.Where(b => b.Count("Biological") > 0 || b.Organics.Count > 0))
            {
                var name = SystemLayoutParser.ShortName(b.Name, sys.Name);
                var total = Math.Max(b.Count("Biological"), b.Organics.Count);
                var (got, max) = b.BioPayout(lay);
                var done = b.BioDone >= total;
                var ff = b.WasFootfalled == false || b.FootfallByMe && b.WasFootfalled != true ? " ×5 FF" : "";
                var text = done ? $"✓ {name}  bio {b.BioDone}/{total}  {ShortCr(got)}" : $"🌿 {name}  bio {b.BioDone}/{total}  {(max > 0 ? "up to " + ShortCr(max) : "")}{ff}";
                rows.Add((done ? 1e12 + (b.DistanceLs ?? 0) : (b.DistanceLs ?? 0) + 0.1, Line(text, 13, done ? Bad : Good, !done)));
            }

            foreach (var r in rows.OrderBy(r => r.order).Take(8)) p.Children.Add(r.line);
            if (rows.Count > 8) p.Children.Add(Line($"+{rows.Count - 8} more", 11, Dim));
        }

        /// <summary>Unsold exobiology and cartographic data: what you'd lose if you died now.</summary>
        public static void ExploreCarried(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            List<UnsoldOrganic> organics;
            lock (lj.Sync) organics = lj.UnsoldOrganics.ToList();
            var exo = organics.Sum(u => u.Payout);
            var scans = lj.UnsoldExplorationValue;
            var systems = lj.UnsoldSystemCount;
            if (exo == 0 && scans == 0)
            {
                p.Children.Add(Line("On you: no unsold data", 12, Dim));
                return;
            }

            p.Children.Add(Row("On you", ShortCr(exo + scans), Dim, Gold, 15));
            if (organics.Count > 0)
            {
                var bonus = organics.Count(u => u.LikelyBonus);
                p.Children.Add(Row($"🌿 Exobiology  {organics.Count} sample{(organics.Count == 1 ? "" : "s")}" + (bonus > 0 ? $"  ({bonus} with ×5 bonus)" : ""), ShortCr(exo), Ink, Good, 13));
            }

            if (scans > 0) p.Children.Add(Row($"◎ Scans  {systems} system{(systems == 1 ? "" : "s")}", ShortCr(scans), Ink, Good, 13));
        }

        public static void Mining(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            MiningSession m;
            lock (lj.Sync) m = lj.Mining;
            if (m == null) return;

            var last = m.Last;
            if (On("mining.last") && last != null && (DateTime.UtcNow - last.Last.ToUniversalTime()).TotalMinutes < 10)
            {
                var (verdict, good) = lj.Verdict(last);
                if (m.LastWasRepeat)
                {
                    p.Children.Add(Line($"⚠ ALREADY PROSPECTED  #{last.Index}", 18, last.Depleted || last.RefinedTotal > 0 ? Bad : Gold, true));
                    p.Children.Add(Line($"seen {last.Prospects}×   ·   mined {last.RefinedTotal} t   ·   {last.Remaining:0}% left", 14, Gold));
                }

                p.Children.Add(Line($"#{last.Index}  {verdict}", 18, last.Depleted ? Bad : good ? Good : Dim, true));
                p.Children.Add(Line(last.Summary, 12, Ink));
                p.Children.Add(Line($"{last.Content}{(string.IsNullOrEmpty(last.Motherlode) ? "" : "  ·  core: " + last.Motherlode)}   ·   {last.Remaining:0}% remaining", 12, Dim));
            }

            if (On("mining.session"))
            {
                p.Children.Add(Line($"{m.Asteroids.Count} prospected  ·  {m.Asteroids.Count(a => a.RefinedTotal > 0)} mined  ·  {m.Asteroids.Count(a => a.Depleted)} depleted", 12, Dim));
                p.Children.Add(Line($"{m.RefinedTotal} t refined  ·  {m.TonsPerHour:0} t/h  ·  limpets P{m.Prospectors} C{m.Collectors}", 12, Dim));
            }

            if (On("mining.refined"))
                foreach (var kv in m.Refined.OrderByDescending(k => k.Value).Take(3)) p.Children.Add(Line($"   {kv.Value} t {kv.Key}", 12, Ink));
        }

        // ------------------------------------------------------------------ mining: cargo hold and refinery

        /// <summary>Tons in the hold now: Status.json (updated live) first, else the last Cargo event.</summary>
        private static (double used, int capacity, int limpets) Hold()
        {
            var lj = LiveJournal.Instance;
            Dictionary<string, int> cargo;
            int capacity;
            double? live;
            lock (lj.Sync)
            {
                cargo = lj.Cargo;
                capacity = lj.CargoCapacity;
                live = lj.Status?.Cargo;
            }

            var limpets = cargo != null && cargo.TryGetValue("drones", out var d) ? d : 0;
            var used = live ?? (cargo?.Values.Sum() ?? 0);
            return (used, capacity, limpets);
        }

        /// <summary>A thin fill bar, green → gold → red as it fills.</summary>
        private static Control FillBar(double fraction)
        {
            fraction = Math.Max(0, Math.Min(1, fraction));
            var brush = fraction >= 0.999 ? Bad : fraction >= 0.9 ? Gold : Good;
            var g = new Grid { Height = 6, MinWidth = 320, Margin = new Thickness(0, 3, 0, 3), ColumnDefinitions = new ColumnDefinitions($"{fraction.ToString(CultureInfo.InvariantCulture)}*,{(1 - fraction).ToString(CultureInfo.InvariantCulture)}*") };
            var track = new Border { Background = new SolidColorBrush(Color.FromArgb(0x40, 0x84, 0xA8, 0xB0)), CornerRadius = new CornerRadius(3) };
            Grid.SetColumnSpan(track, 2);
            g.Children.Add(track);
            g.Children.Add(new Border { Background = brush, CornerRadius = new CornerRadius(3) });
            return g;
        }

        /// <summary>Cargo hold while mining: used / total, free, limpets.</summary>
        public static void MiningCargo(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            MiningSession m;
            lock (lj.Sync) m = lj.Mining;
            if (m == null) return;

            var (used, capacity, limpets) = Hold();
            if (capacity <= 0)
            {
                p.Children.Add(Row("Cargo", $"{used:0} t", Dim, Ink, 15));
                p.Children.Add(Line("capacity unknown until the game writes your loadout (board or swap ship)", 11, Dim));
                return;
            }

            var free = Math.Max(0, capacity - used);
            var fraction = used / capacity;
            p.Children.Add(Row("Cargo", $"{used:0} / {capacity} t", Dim, fraction >= 0.999 ? Bad : fraction >= 0.9 ? Gold : Ink, 15));
            p.Children.Add(FillBar(fraction));
            var mined = Math.Max(0, used - limpets);
            p.Children.Add(Line(free < 0.5 ? "HOLD FULL" + (limpets > 0 ? $"  ·  {limpets} limpets" : "") : $"{free:0} t free  ·  {mined:0} t cargo  ·  {limpets} limpets", free < 0.5 ? 14 : 12, free < 0.5 ? Bad : limpets == 0 ? Gold : Dim, free < 0.5));
        }

        /// <summary>Should the overlay redraw this second for the refinery block?</summary>
        public static bool RefineryTicking(int ticks)
        {
            var lj = LiveJournal.Instance;
            DateTime? last;
            lock (lj.Sync) last = lj.Mining?.RefineLog.LastOrDefault()?.Time;
            if (last == null) return lj.Mining != null && ticks % 5 == 0;
            var age = DateTime.UtcNow - last.Value;
            return age.TotalSeconds < 8 || ticks % 5 == 0;
        }

        private static string AgoShort(TimeSpan t) => t.TotalSeconds < 60 ? $"{Math.Max(0, t.TotalSeconds):0} s ago" : t.TotalMinutes < 60 ? $"{t.TotalMinutes:0} min ago" : $"{t.TotalHours:0.#} h ago";

        /// <summary>
        /// What the refinery is doing: every ton as it lands in the hold, how fast, and when the hold will be full.
        /// The refinery bins' fill levels aren't in the journal or Status.json, so they aren't shown.
        /// </summary>
        public static void Refinery(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            List<RefineEvent> log;
            bool scoop, hardpoints, mining;
            Dictionary<string, int> cargo;
            lock (lj.Sync)
            {
                mining = lj.Mining != null;
                log = lj.Mining?.RefineLog.ToList() ?? new List<RefineEvent>();
                scoop = lj.Status?.CargoScoopDeployed == true;
                hardpoints = lj.Status?.HardpointsDeployed == true;
                cargo = lj.Cargo;
            }

            if (!mining) return;
            var now = DateTime.UtcNow;
            var state = (scoop ? "scoop OPEN" : "scoop closed") + (hardpoints ? " · hardpoints out" : "");
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinWidth = 320 };
            header.Children.Add(Header("Refinery"));
            var st = new TextBlock { Text = state, FontSize = 12, Foreground = scoop ? Good : Dim, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(st, 1);
            header.Children.Add(st);
            p.Children.Add(header);

            var last = log.LastOrDefault();
            if (last == null)
            {
                p.Children.Add(Line("nothing refined yet: scoop fragments to fill a bin", 12, Dim));
                return;
            }

            var age = now - last.Time;
            int Held(RefineEvent r) => cargo != null && r.Key != null && cargo.TryGetValue(r.Key, out var c) ? c : 0;
            if (age.TotalSeconds < 8)
            {
                // the "just refined" flash, like the game's own refinery bin emptying
                var streak = log.AsEnumerable().Reverse().TakeWhile(r => (now - r.Time).TotalSeconds < 8 && r.Name == last.Name).Count();
                p.Children.Add(Row($"+{streak} t {last.Name}", $"{Held(last)} t in hold", Good, Good, 18));
            }
            else p.Children.Add(Row($"Last: {last.Name}", AgoShort(age), Ink, Dim, 15));

            // speed over the last 10 minutes, and time until the hold is full at that speed
            var rate = MiningSession.RateOf(log, now, TimeSpan.FromMinutes(10));
            var (used, capacity, _) = Hold();
            var parts = new List<string>();
            if (rate > 0)
            {
                parts.Add($"last 10 min: 1 t every {3600 / rate:0} s");
                parts.Add($"{rate:0} t/h");
                if (capacity > 0)
                {
                    var free = Math.Max(0, capacity - used);
                    var hours = free / rate;
                    parts.Add(free < 0.5 ? "hold full" : hours < 1 ? $"full in ~{hours * 60:0} min" : $"full in ~{hours:0.#} h");
                }
            }
            else parts.Add("refining speed after the 2nd ton");
            p.Children.Add(Line(string.Join("  ·  ", parts), 12, Dim));

            // what went into the hold in the last 10 minutes, per commodity
            var recent = log.Where(r => now - r.Time < TimeSpan.FromMinutes(10)).GroupBy(r => r.Name).OrderByDescending(g => g.Count()).Take(4).ToList();
            foreach (var g in recent) p.Children.Add(Row($"   +{g.Count()} t {g.Key}", $"{Held(g.First())} t in hold", Ink, Dim, 12.5));
            if (recent.Count == 0) p.Children.Add(Line("idle for 10+ min", 12, Gold));
        }

        // ------------------------------------------------------------------ mining: Rhino deposit radar

        /// <summary>When the Ctrl+Alt+M hotkey last marked a deposit (for the "marked" flash).</summary>
        public static DateTime LastDepositMark { get; set; }

        /// <summary>
        /// Parking the Rhino on a surface deposit. Elite writes the SRV's latitude, longitude and heading to Status.json,
        /// but never where a deposit is, so the radar points at spots you mined before (saved by themselves the moment
        /// something is refined in the SRV) or marked with Ctrl+Alt+M. Shown only while you're in the SRV.
        /// </summary>
        public static void RhinoRadar(StackPanel p)
        {
            var lj = LiveJournal.Instance;
            StatusInfo st;
            string sysName;
            lock (lj.Sync)
            {
                st = lj.Status;
                sysName = lj.System?.Name;
            }

            var radar = new DepositRadar { Margin = new Thickness(0, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
            var lines = new List<Control>();
            if (st != null && st.InSrv && st.HasPosition && (st.PlanetRadius ?? 0) > 0)
            {
                var body = st.BodyName ?? lj.CurrentBody;
                var radius = st.PlanetRadius.Value;
                var heading = st.Heading ?? 0;
                radar.Heading = heading;
                var here = (lat: st.Latitude.Value, lon: st.Longitude.Value);
                var spots = SurfaceDeposits.Instance.On(body)
                    .Select(s => (s, d: LiveJournal.Distance(here.lat, here.lon, s.Lat, s.Lon, radius), b: LiveJournal.Bearing(here.lat, here.lon, s.Lat, s.Lon)))
                    .OrderBy(x => x.d).ToList();
                var ship = SurfaceDeposits.Instance.ShipOn(body);
                foreach (var x in spots.Skip(1).Take(12)) radar.Marks.Add((x.b, x.d, DepositRadar.Kind.Other));
                if (spots.Count > 0) radar.Marks.Add((spots[0].b, spots[0].d, DepositRadar.Kind.Deposit));
                double shipD = 0, shipB = 0;
                if (ship != null)
                {
                    shipD = LiveJournal.Distance(here.lat, here.lon, ship.Lat, ship.Lon, radius);
                    shipB = LiveJournal.Bearing(here.lat, here.lon, ship.Lat, ship.Lon);
                    if (shipD > 3) radar.Marks.Add((shipB, shipD, DepositRadar.Kind.Ship));
                }

                if (spots.Count > 0)
                {
                    var (s, d, b) = spots[0];
                    lines.Add(DepositGuide(d, CompassStrip.Relative(b, heading), radar.OnSpot));
                    var what = s.Summary;
                    lines.Add(Line((spots.Count > 1 ? $"nearest of {spots.Count} spots here" : "deposit") + (string.IsNullOrEmpty(what) ? "" : "  ·  " + what), 11.5, Dim));
                }
                else lines.Add(Line("No deposit saved on this body yet. Park on one and press Ctrl+Alt+M, or just start drilling: the spot is saved with the first ton refined.", 12, Dim));

                if (ship != null && shipD > 3) lines.Add(Line($"ship: {LiveJournal.FormatDistance(shipD)}  {Arrow(shipB - heading)}  {shipB:0}°", 12, radar.Ship));
            }
            else if (sample)
            {
                radar.Heading = 20;
                radar.Marks.Add((52, 6.5, DepositRadar.Kind.Deposit));
                radar.Marks.Add((300, 14, DepositRadar.Kind.Other));
                radar.Marks.Add((200, 450, DepositRadar.Kind.Ship));
                lines.Add(DepositGuide(6.5, 32, radar.OnSpot));
                lines.Add(Line("deposit  ·  6 t Platinum", 11.5, Dim));
                lines.Add(Line("ship: 450 m  ↓  200°", 12, radar.Ship));
            }
            else return;

            p.Children.Add(Header("Rhino · deposit"));
            if ((DateTime.UtcNow - LastDepositMark).TotalSeconds < 5) p.Children.Add(Line("📍 Deposit marked here", 15, Good, true));
            p.Children.Add(radar);
            foreach (var l in lines) p.Children.Add(l);
        }

        /// <summary>"3.2 m ahead · 1.1 m left" close in, distance and a turn arrow further out, "ON THE DEPOSIT" when there.</summary>
        private static Control DepositGuide(double metres, double relative, double onSpot)
        {
            if (metres <= onSpot) return Line("● ON THE DEPOSIT", 20, Good, true);
            var a = relative * Math.PI / 180;
            if (metres <= 40)
            {
                var ahead = Math.Cos(a) * metres;
                var side = Math.Sin(a) * metres;
                var fwd = Math.Abs(ahead) < 0.3 ? "" : $"{Math.Abs(ahead):0.0} m {(ahead >= 0 ? "ahead" : "behind")}";
                var lr = Math.Abs(side) < 0.3 ? "" : $"{Math.Abs(side):0.0} m {(side >= 0 ? "right" : "left")}";
                return Line(string.Join("  ·  ", new[] { fwd, lr }.Where(x => x.Length > 0)), 18, Gold, true);
            }

            var turn = Math.Abs(relative) < 8 ? "straight ahead" : $"turn {Math.Abs(relative):0}° {(relative > 0 ? "right" : "left")}";
            return Line($"{LiveJournal.FormatDistance(metres)}  {Arrow(relative)}  {turn}", 18, Gold, true);
        }
    }
}
