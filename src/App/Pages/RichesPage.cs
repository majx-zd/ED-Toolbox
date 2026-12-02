using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Road to Riches: a Spansh-planned route through nearby systems with high-value bodies (terraformables, water,
    /// ammonia and earth-like worlds). Progress follows your FSS / DSS scans in the journal; the next system can be
    /// copied (or copied for you) to paste into the galaxy map.
    /// </summary>
    public class RichesPage : Page
    {
        private readonly AutoCompleteBox from = SystemBox("Start system (default: where you are)");
        private readonly AutoCompleteBox to = SystemBox("End system (optional)");
        private readonly TextBox range = Input("ly", null, 80);
        private readonly TextBox radius = Input("ly", "25", 80);
        private readonly TextBox maxSystems = Input("", "25", 70);
        private readonly TextBox minValue = Input("cr", "300000", 110);
        private readonly TextBox maxLs = Input("ls", "50000", 100);
        private readonly CheckBox mapping = Check("Use mapping value", true, "Count DSS mapping value and pick bodies worth mapping (the route is only done when they're mapped)");
        private readonly CheckBox loop = Check("Loop back to start", false, "Finish where you started");
        private readonly CheckBox thargoids = Check("Avoid Thargoids", true, "Skip systems with Thargoid activity");
        private readonly CheckBox autoCopy = Check("Auto-copy next system", true, "When a system is done, put the next one on the clipboard (paste it in the galaxy map)");
        private readonly TextBlock systemsBig = Big("—"), jumpsBig = Big("—"), valueBig = Big("—"), doneBig = Big("—");
        private readonly TextBlock systemsNote = Kit.Dim(""), jumpsNote = Kit.Dim(""), valueNote = Kit.Dim(""), doneNote = Kit.Dim("");
        private readonly HatchBar doneBar = new HatchBar { Height = 14, Margin = new Thickness(0, 4, 0, 0) };
        private readonly StackPanel nextPanel = new StackPanel { Spacing = 8 };
        private readonly StackPanel listPanel = new StackPanel { Spacing = 8 };
        private CancellationTokenSource cts;
        private string subtitle = "";

        public override string Title => "Road to Riches";
        public override string Subtitle => subtitle;

        public override Control Tools => Hz(8,
            Btn("Copy next system", CopyNext, BtnKind.Soft, "Copy the next system on the route (paste it in the galaxy map)"),
            Btn("Clear route", () =>
            {
                cts?.Cancel();
                RoadToRiches.Current = null;
            }, BtnKind.Ghost));

        private static CheckBox Check(string text, bool on, string tip)
        {
            var c = new CheckBox { Content = T(text, 12.5, Look.Text, FontWeight.Normal, false), IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(c, tip);
            return c;
        }

        public RichesPage()
        {
            from.Width = 260;
            to.Width = 220;
            Control Field(string label, Control box) => V(3, Kit.Dim(label, 11.5), box);
            var plan = Btn("Plan route", Plan, BtnKind.Primary, "Ask Spansh for a Road to Riches route with these settings");
            var bar = new WrapPanel();
            foreach (var c in new Control[]
                     {
                         Field("From", from), Field("To", to), Field("Jump range", range), Field("Radius", radius), Field("Max systems", maxSystems),
                         Field("Min body value", minValue), Field("Max distance to arrival", maxLs), plan
                     })
            {
                c.Margin = new Thickness(0, 0, 10, 8);
                c.VerticalAlignment = VerticalAlignment.Bottom;
                bar.Children.Add(c);
            }

            var checks = new WrapPanel();
            foreach (var c in new Control[] { mapping, loop, thargoids, autoCopy })
            {
                c.Margin = new Thickness(0, 0, 18, 6);
                checks.Children.Add(c);
            }

            foreach (var box in new[] { range, radius, maxSystems, minValue, maxLs })
                box.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter) Plan();
                };

            Border Tile(string label, TextBlock big, TextBlock note, Control extra = null) => Card(V(6, Kit.Dim(label, 12.5), big, note, extra), 18);
            var tiles = Cols("*,*,*,*", 16, Tile("Systems", systemsBig, systemsNote), Tile("Jumps", jumpsBig, jumpsNote), Tile("Estimated value", valueBig, valueNote), Tile("Progress", doneBig, doneNote, doneBar));
            var nextCard = Card(V(10, CardHeader("Next stop", "Scan (FSS) and map (DSS) the bodies listed; progress follows your journal"), nextPanel), 18);
            var listCard = Card(V(10, CardHeader("Route", "Spansh Road to Riches · values are estimates without first-discovery bonuses"), listPanel), 18);
            var grid = Cols("2*,3*", 18, nextCard, listCard);
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Toolbar(V(2, bar, checks), Scroll(V(18, tiles, grid, new Border { Height = 8 })));

            Live(Render, f => RoadToRiches.Changed += f, f => CommanderTracker.Instance.Changed += f);
            RoadToRiches.SystemCompleted += s => Ui(() =>
            {
                if (autoCopy.IsChecked == true) CopyNext();
            });
        }

        protected override void OnShown()
        {
            var route = RoadToRiches.Current;
            if (route != null && string.IsNullOrWhiteSpace(from.Text))
            {
                var r = route.Request;
                from.Text = r.From;
                to.Text = r.To;
                range.Text = N(r.Range);
                radius.Text = N(r.Radius);
                maxSystems.Text = r.MaxSystems.ToString(CultureInfo.InvariantCulture);
                minValue.Text = r.MinValue.ToString(CultureInfo.InvariantCulture);
                maxLs.Text = r.MaxDistanceLs.ToString(CultureInfo.InvariantCulture);
                mapping.IsChecked = r.UseMapping;
                loop.IsChecked = r.Loop;
                thargoids.IsChecked = r.AvoidThargoids;
            }

            if (string.IsNullOrWhiteSpace(range.Text) && CommanderTracker.Instance.JumpRange > 0) range.Text = N(Math.Round(CommanderTracker.Instance.JumpRange, 1));
        }

        private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static double Num(TextBox box, double fallback)
        {
            var t = (box.Text ?? "").Replace(" ", "").Replace(",", "");
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;
        }

        private void CopyNext()
        {
            var next = RoadToRiches.Current?.Next;
            if (next == null) return;
            Copy(this, next.Name);
            subtitle = $"Copied {next.Name}: paste it in the galaxy map";
            NotifyHeader();
        }

        private async void Plan()
        {
            var start = from.Text?.Trim();
            if (string.IsNullOrEmpty(start)) start = CommanderTracker.Instance.System ?? LiveJournal.Instance.System.Name;
            if (string.IsNullOrEmpty(start))
            {
                subtitle = "Type a start system (or start the game so the app knows where you are)";
                NotifyHeader();
                return;
            }

            from.Text = start;
            var jump = Num(range, CommanderTracker.Instance.JumpRange > 0 ? CommanderTracker.Instance.JumpRange : 30);
            range.Text = N(Math.Round(jump, 2));
            var request = new RichesRequest
            {
                From = start,
                To = to.Text?.Trim(),
                Range = jump,
                Radius = Math.Min(1000, Num(radius, 25)),
                MaxSystems = (int)Math.Min(100, Num(maxSystems, 25)),
                MinValue = (long)Num(minValue, 300000),
                MaxDistanceLs = (int)Num(maxLs, 50000),
                UseMapping = mapping.IsChecked == true,
                Loop = loop.IsChecked == true,
                AvoidThargoids = thargoids.IsChecked == true
            };

            cts?.Cancel();
            var my = cts = new CancellationTokenSource();
            subtitle = $"Asking Spansh for a route from {start}…";
            NotifyHeader();
            try
            {
                var progress = new Progress<string>(s =>
                {
                    if (!my.IsCancellationRequested)
                    {
                        subtitle = s;
                        NotifyHeader();
                    }
                });
                var route = await RoadToRiches.PlanAsync(request, progress, my.Token);
                if (my.IsCancellationRequested) return;
                // you're already in the start system
                var here = CommanderTracker.Instance.System;
                foreach (var s in route.Systems.Where(s => string.Equals(s.Name, here, StringComparison.OrdinalIgnoreCase))) s.Visited = true;
                RoadToRiches.Current = route;
                subtitle = route.Bodies.Any()
                    ? $"{route.Systems.Count(s => s.Bodies.Count > 0)} systems with {route.Bodies.Count()} bodies worth {ShortCr(route.Value)}"
                    : "Spansh found nothing worth scanning: try a bigger radius, a lower minimum value or somewhere less explored";
                NotifyHeader();
                if (autoCopy.IsChecked == true && route.Bodies.Any()) CopyNext();
            }
            catch (OperationCanceledException)
            {
                // superseded or cleared
            }
            catch (Exception ex)
            {
                if (!my.IsCancellationRequested)
                {
                    subtitle = "Route failed: " + ex.GetBaseException().Message;
                    NotifyHeader();
                }
            }
            finally
            {
                if (ReferenceEquals(cts, my)) cts = null;
            }
        }

        private void Render()
        {
            RichesRoute route;
            RichesSystem next;
            lock (RoadToRiches.Sync)
            {
                route = RoadToRiches.Current;
                next = route?.Next;
                listPanel.Children.Clear();
                nextPanel.Children.Clear();
                if (route == null || route.Systems.Count == 0)
                {
                    foreach (var t in new[] { systemsBig, jumpsBig, valueBig, doneBig }) t.Text = "—";
                    foreach (var t in new[] { systemsNote, jumpsNote, valueNote, doneNote }) t.Text = "";
                    doneBar.Set(0);
                    nextPanel.Children.Add(Empty("Set your jump range, radius and minimum value above, then Plan route. Spansh picks nearby systems with terraformables, water, ammonia and earth-like worlds.", "✦"));
                    listPanel.Children.Add(Empty("No route yet.", "⤳"));
                    return;
                }

                var targets = route.Systems.Where(s => s.Bodies.Count > 0).ToList();
                var bodies = route.Bodies.ToList();
                var doneBodies = bodies.Count(b => b.Done(route.Request.UseMapping));
                systemsBig.Text = $"{targets.Count(route.SystemDone)} / {targets.Count}";
                systemsNote.Text = $"systems done · from {route.Request.From}";
                jumpsBig.Text = route.Jumps.ToString(CultureInfo.InvariantCulture);
                jumpsNote.Text = $"at {route.Request.Range:0.#} ly · {route.Request.Radius:0.#} ly radius";
                valueBig.Text = ShortCr(route.Value);
                valueNote.Text = $"{bodies.Count} bodies · {(route.Request.UseMapping ? "scan + map" : "scan only")}";
                doneBig.Text = ShortCr(route.Earned);
                doneNote.Text = $"{doneBodies} of {bodies.Count} bodies {(route.Request.UseMapping ? "mapped" : "scanned")}";
                doneBar.Set(bodies.Count == 0 ? 0 : doneBodies / (double)bodies.Count, doneBodies == bodies.Count && bodies.Count > 0 ? (IBrush)Look.Good : Look.Accent);

                if (next == null)
                {
                    nextPanel.Children.Add(Empty("Route complete. Sell the data at Universal Cartographics, or plan another.", "✓"));
                }
                else
                {
                    var here = string.Equals(next.Name, CommanderTracker.Instance.System, StringComparison.OrdinalIgnoreCase);
                    nextPanel.Children.Add(Dock(Btn("Copy", () => Copy(this, next.Name), BtnKind.Primary, "Copy the system name for the galaxy map"),
                        V(2, T(next.Name, 22, Look.Text, FontWeight.SemiBold, false), Kit.Dim(here ? "You're here: scan the bodies below" : $"{next.Jumps} jump{(next.Jumps == 1 ? "" : "s")} · {ShortCr(next.Value)}", 12))));
                    foreach (var b in next.Bodies) nextPanel.Children.Add(BodyRow(route, b, true));
                }

                var index = 0;
                foreach (var s in route.Systems)
                {
                    index++;
                    listPanel.Children.Add(SystemRow(route, s, index, s == next));
                }
            }
        }

        private Control BodyRow(RichesRoute route, RichesBody b, bool large)
        {
            var done = b.Done(route.Request.UseMapping);
            var state = done ? Good(route.Request.UseMapping ? "✓ mapped" : "✓ scanned") : b.Scanned ? Warn("scanned · map it") : Chip("to do");
            var name = T(b.Name, large ? 13.5 : 12.5, done ? Look.Dim : Look.Text, FontWeight.Medium, false);
            var right = V(0, T(ShortCr(b.Value), large ? 13.5 : 12.5, Look.Text, FontWeight.SemiBold, false), state);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            ((Control)right.Children[0]).HorizontalAlignment = HorizontalAlignment.Right;
            var left = V(1, name, Kit.Dim($"{b.Short} · {b.DistanceLs:N0} ls", 11.5));
            return large ? Inset(Dock(right, left), 10) : (Control)new Border { Child = Dock(right, left), Padding = new Thickness(0, 3) };
        }

        private Control SystemRow(RichesRoute route, RichesSystem s, int index, bool isNext)
        {
            var done = s.Bodies.Count > 0 ? route.SystemDone(s) : s.Visited;
            var chips = new WrapPanel();
            void Add(Border c)
            {
                c.Margin = new Thickness(0, 4, 6, 0);
                chips.Children.Add(c);
            }

            if (isNext) Add(AccentChip("next"));
            if (done) Add(Good(s.Bodies.Count > 0 ? "✓ done" : "✓ visited"));
            else if (s.Visited) Add(Info("visited"));
            foreach (var g in s.Bodies.GroupBy(b => b.Short)) Add(Chip(g.Count() > 1 ? $"{g.Count()}× {g.Key}" : g.Key));
            var right = V(0, T(s.Bodies.Count > 0 ? ShortCr(s.Value) : "", 14, Look.Text, FontWeight.SemiBold, false), Kit.Dim(s.Jumps > 0 && index > 1 ? $"{s.Jumps} jump{(s.Jumps == 1 ? "" : "s")}" : "", 11.5));
            right.HorizontalAlignment = HorizontalAlignment.Right;
            foreach (var c in right.Children) ((Control)c).HorizontalAlignment = HorizontalAlignment.Right;
            var idx = T(index == 1 ? "start" : (index - 1).ToString(CultureInfo.InvariantCulture), 11.5, Look.Faint, FontWeight.SemiBold, false);
            idx.Width = 34;
            var sub = s.Bodies.Count > 0 ? $"{s.Bodies.Count} bod{(s.Bodies.Count == 1 ? "y" : "ies")} · nearest {s.Bodies.Min(b => b.DistanceLs):N0} ls" : index == 1 ? "where the route begins" : "on the way";
            var left = Hz(8, idx, V(1, T(s.Name, 14, done ? Look.Dim : Look.Text, FontWeight.SemiBold, false), Kit.Dim(sub, 11.5), chips));
            var detail = new StackPanel { Spacing = 0, Margin = new Thickness(42, 6, 0, 0), IsVisible = isNext };
            foreach (var b in s.Bodies) detail.Children.Add(BodyRow(route, b, false));
            var tap = new Tap { Child = V(0, Dock(right, left), detail), Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(16), Normal = Look.Surface, ActiveBrush = Look.AccentSoft };
            tap.Active = isNext;
            tap.Click += () => detail.IsVisible = !detail.IsVisible;
            tap.DoubleTapped += (o, e) => Copy(this, s.Name);
            ToolTip.SetTip(tap, "Click for the bodies · double-click copies the name");
            tap.Paint();
            return tap;
        }
    }
}
