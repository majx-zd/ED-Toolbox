using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>One Codex find: where exactly, how far from you, the body, and who discovered / mapped / walked it first.</summary>
    public class CodexFindWindow : Window
    {
        public static CodexFindWindow Open(CodexFind f, CodexRefEntry e)
        {
            var w = new CodexFindWindow(f, e);
            w.Show();
            return w;
        }

        private readonly CodexFind find;
        private readonly StackPanel distance = new StackPanel { Spacing = 4 };
        private readonly StackPanel body = new StackPanel { Spacing = 4 };
        private readonly StackPanel discovery = new StackPanel { Spacing = 6 };
        private readonly CancellationTokenSource cts = new CancellationTokenSource();

        private CodexFindWindow(CodexFind f, CodexRefEntry e)
        {
            find = f;
            Title = "ED Toolbox · " + (e?.Name ?? f.Name);
            Width = 860;
            Height = 760;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);
            Closed += (s, a) => cts.Cancel();

            var title = Title(e?.Name ?? f.Name);
            title.FontSize = 28;
            var chips = new WrapPanel();
            void Add(Border c)
            {
                c.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(c);
            }

            if (e != null) Add(Chip(CodexPages.CategoryLabel(e.HudCategory), Look.Surface2, CodexPages.CategoryBrush(e.HudCategory)));
            if (f.IsNew) Add(Info("new Codex entry for you"));
            if (f.Voucher > 0) Add(AccentChip(ShortCr(f.Voucher) + " voucher"));
            if (e?.Reward > 0) Add(Good(ShortCr(e.Reward.Value) + " to sample · ×5 first footfall"));
            var head = V(4, title, Kit.Dim($"Logged {f.Time.ToLocalTime():d MMM yyyy, HH:mm}", 12.5), chips);
            head.Margin = new Thickness(0, 0, 0, 14);

            var where = V(6, CardHeader("Location", "Copy the system for the galaxy map, the coordinates for your ship's / suit's compass"));
            where.Children.Add(Row("System", BlueprintCard.SystemLink(f.System)));
            if (!string.IsNullOrEmpty(f.Body)) where.Children.Add(Row("Body", Copyable(f.Body)));
            if (f.Lat.HasValue && f.Lon.HasValue)
                where.Children.Add(Row("Coordinates", Copyable($"{f.Lat.Value.ToString("0.0000", CultureInfo.InvariantCulture)}, {f.Lon.Value.ToString("0.0000", CultureInfo.InvariantCulture)}")));
            where.Children.Add(Row("Region", T(f.Region ?? "?", 12.5, Look.Text, FontWeight.Medium)));

            distance.Children.Add(Kit.Dim("Working out the distance…", 12));
            body.Children.Add(Kit.Dim("Loading the body…", 12));
            discovery.Children.Add(Kit.Dim("Asking EDSM who discovered it…", 12));

            var content = new StackPanel { Spacing = 14 };
            content.Children.Add(Card(where, 18));
            content.Children.Add(Cols("*,*", 14, Card(V(6, CardHeader("Distance"), distance), 18), Card(V(6, CardHeader("The body"), body), 18)));
            content.Children.Add(Card(V(8, CardHeader("Who was first", "Discovery and mapping from EDSM and your journals"), discovery), 18));

            var root = new DockPanel { Margin = new Thickness(26, 18, 26, 20) };
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            root.Children.Add(head);
            root.Children.Add(Scroll(content));
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
            Load();
        }

        private static Control Row(string key, Control value) => Cols("120,*", 8, T(key, 12, Look.Dim, FontWeight.Normal, false), value);

        private Control Copyable(string text)
        {
            var t = new Tap { Child = Hz(6, T(text, 12.5, Look.Text, FontWeight.Medium, false), T("⧉", 11, Look.Dim, FontWeight.Normal, false)), Padding = new Thickness(4, 1), CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(t, "Copy");
            t.Click += () => Copy(this, text);
            return t;
        }

        private async void Load()
        {
            var token = cts.Token;

            // distance from where you are now
            try
            {
                double[] me;
                lock (LiveJournal.Instance.Sync) me = LiveJournal.Instance.System?.StarPos;
                var here = CommanderTracker.Instance.System;
                var there = VisitedDb.Instance.Get(find.SystemAddress, find.System)?.Pos ?? await EdsmDiscovery.CoordinatesAsync(find.System, token);
                distance.Children.Clear();
                if (string.Equals(here, find.System, StringComparison.OrdinalIgnoreCase)) distance.Children.Add(T("You're in this system", 18, Look.Good, FontWeight.SemiBold, false));
                else if (me != null && there != null)
                {
                    var d = Math.Sqrt(Math.Pow(me[0] - there[0], 2) + Math.Pow(me[1] - there[1], 2) + Math.Pow(me[2] - there[2], 2));
                    distance.Children.Add(T($"{d:N1} ly", 24, Look.AccentText, FontWeight.SemiBold, false));
                    distance.Children.Add(Kit.Dim($"from {here ?? "your position"}" + (CommanderTracker.Instance.JumpRange > 0 ? $" · ≈ {Math.Ceiling(d / CommanderTracker.Instance.JumpRange):N0} jumps at {CommanderTracker.Instance.JumpRange:0.0} ly" : ""), 11.5));
                }
                else distance.Children.Add(Kit.Dim("Coordinates not known for one of the systems.", 12));
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                distance.Children.Clear();
                distance.Children.Add(Kit.Dim("Couldn't work it out: " + ex.GetBaseException().Message, 12));
            }

            // the body (Spansh)
            SystemLayout layout = null;
            LayoutBody b = null;
            try
            {
                layout = SystemInfoCard.Cached(find.System) ?? await SystemInfoCard.LoadAsync(find.System, find.SystemAddress, token);
                b = layout?.Bodies.FirstOrDefault(x => find.BodyId.HasValue && x.BodyId == find.BodyId) ??
                    layout?.Bodies.FirstOrDefault(x => !string.IsNullOrEmpty(find.Body) && string.Equals(x.Name, find.Body, StringComparison.OrdinalIgnoreCase));
                body.Children.Clear();
                if (b == null) body.Children.Add(Kit.Dim(find.Body == null ? "Not on a body (space or the star field)." : "Body details not known to Spansh yet.", 12));
                else
                {
                    body.Children.Add(T(b.Name, 15, Look.Text, FontWeight.SemiBold, false));
                    body.Children.Add(Kit.Dim(b.SubType ?? "", 12));
                    void F(string k, string v)
                    {
                        if (!string.IsNullOrEmpty(v)) body.Children.Add(Cols("110,*", 8, T(k, 12, Look.Dim, FontWeight.Normal, false), T(v, 12.5, Look.Text, FontWeight.Medium)));
                    }

                    F("From arrival", b.DistanceLs.HasValue ? $"{b.DistanceLs.Value:N0} ls" : null);
                    F("Gravity", b.Gravity.HasValue ? $"{b.Gravity.Value:0.00} g" : null);
                    F("Temperature", b.Temperature.HasValue ? $"{b.Temperature.Value:N0} K" : null);
                    F("Atmosphere", b.Atmosphere);
                    F("Volcanism", b.Volcanism);
                    var bio = b.Count("Biological");
                    var geo = b.Count("Geological");
                    F("Signals", bio + geo > 0 ? $"{bio} bio · {geo} geo" : null);
                    if (layout != null)
                    {
                        var open = Btn("Open the system", () => SystemDetailWindow.OpenSignals(layout, bio > 0 ? "Biological" : "Geological"), BtnKind.Ghost);
                        open.HorizontalAlignment = HorizontalAlignment.Left;
                        if (bio + geo > 0) body.Children.Add(open);
                    }
                }
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                body.Children.Clear();
                body.Children.Add(Kit.Dim("Couldn't load from Spansh: " + ex.GetBaseException().Message, 12));
            }

            // who was first
            discovery.Children.Clear();
            var rec = VisitedDb.Instance.Get(find.SystemAddress, find.System);
            void Line(string label, string value, IBrush brush = null) =>
                discovery.Children.Add(Cols("190,*", 8, T(label, 12, Look.Dim, FontWeight.Normal, false), T(value, 12.5, brush ?? Look.Text, FontWeight.Medium)));

            try
            {
                var edsm = await EdsmDiscovery.BodiesAsync(find.System, token);
                var star = edsm.FirstOrDefault(x => x.MainStar) ?? edsm.FirstOrDefault(x => x.BodyId == 0);
                var onBody = edsm.FirstOrDefault(x => find.BodyId.HasValue && x.BodyId == find.BodyId) ?? edsm.FirstOrDefault(x => string.Equals(x.Body, find.Body, StringComparison.OrdinalIgnoreCase));
                Line("System discovered by", star?.Commander != null ? $"CMDR {star.Commander}" + (star.Date.HasValue ? $" · {star.Date.Value:d MMM yyyy}" : "") : "not recorded on EDSM");
                if (!string.IsNullOrEmpty(find.Body))
                    Line("Body discovered by", onBody?.Commander != null ? $"CMDR {onBody.Commander}" + (onBody.Date.HasValue ? $" · {onBody.Date.Value:d MMM yyyy}" : "") : "not recorded on EDSM");
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                Line("EDSM", "couldn't reach it: " + ex.GetBaseException().Message, Look.Warn);
            }

            if (find.BodyId.HasValue && rec != null)
            {
                var id = find.BodyId.Value;
                if (rec.FirstDiscovered.Contains(id)) Line("Your journals", "★ you discovered this body first", Look.Good);
                else if (rec.Scanned.Contains(id)) Line("Your journals", "you scanned it; it was already discovered");
                if (rec.Mapped.Contains(id)) Line("Mapped", "you mapped it with the DSS", Look.Good);
            }

            var mine = LiveJournal.Instance.Explored(find.SystemAddress, find.System);
            ExploredBody jb = null;
            if (mine != null)
                lock (LiveJournal.Instance.Sync)
                    jb = mine.Bodies.Values.FirstOrDefault(x => find.BodyId.HasValue && x.BodyId == find.BodyId) ?? mine.Bodies.Values.FirstOrDefault(x => string.Equals(x.Name, find.Body, StringComparison.OrdinalIgnoreCase));
            var walked = jb?.FootfallByMe == true || b?.FootfallByMe == true;
            var wasWalked = jb?.WasFootfalled ?? b?.WasFootfalled;
            if (jb?.WasMapped == false && jb.MappedByMe) Line("First mapped", "★ you were the first to map it", Look.Good);
            else if (jb?.WasMapped == true) Line("First mapped", "someone mapped it before you");
            if (walked && wasWalked == false) Line("First footfall", "★ yours: nobody had walked here before you", Look.Good);
            else if (wasWalked == true) Line("First footfall", "someone walked here before you");
            else if (wasWalked == false) Line("First footfall", "still available when you scanned it", Look.Good);

            discovery.Children.Add(Kit.Dim("EDSM credits whoever first uploaded the body, which is usually but not always the in-game discoverer. The game doesn't publish who first mapped a body, walked on it or logged a Codex entry: the in-game system map shows those names.", 11));
        }
    }
}
