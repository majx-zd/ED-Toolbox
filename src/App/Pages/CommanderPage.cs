using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Your commander from the journal, the Inara connection (API key, journal upload) and commander lookup.</summary>
    public class CommanderPage : Page, ISearchTarget
    {
        private readonly StackPanel me = new StackPanel { Spacing = 12 };
        private readonly StackPanel inaraMe = new StackPanel { Spacing = 10 };
        private readonly StackPanel lookup = new StackPanel { Spacing = 10 };
        private readonly TextBlock status = T("", 13);
        private readonly TextBlock queue = Kit.Dim("", 11.5);
        private readonly TextBox key = Input("Paste your personal Inara API key");
        private readonly CheckBox upload = new CheckBox { Content = "Upload my journal to Inara (keeps my profile up to date)" };
        private readonly TextBox who = Input("Commander name", null, 260);
        private readonly DispatcherTimer timer;
        private bool loadedMine;

        public override string Title => "Commander";
        public override string Subtitle => (InaraClient.Instance.InaraUser != null ? "Inara user " + InaraClient.Instance.InaraUser + "   ·   " : "") + InaraClient.Instance.Status;

        public CommanderPage()
        {
            var inara = InaraClient.Instance;
            key.PasswordChar = '•';
            upload.IsChecked = inara.UploadEnabled;
            upload.IsCheckedChanged += (s, e) => inara.UploadEnabled = upload.IsChecked == true;

            var connection = V(12,
                CardHeader("Inara connection", "Lookups and profile updates through inara.cz"),
                Inset(status, 12),
                key,
                Hz(8, Btn("Save key", () =>
                {
                    inara.SetApiKey(key.Text);
                    key.Text = "";
                    UpdateStatus();
                    LoadMine();
                }, BtnKind.Primary), Btn("Get my API key", () => Open("https://inara.cz/elite/settings-api/"), BtnKind.Ghost), Btn("Remove key", () =>
                {
                    inara.SetApiKey(null);
                    UpdateStatus();
                }, BtnKind.Ghost)),
                Sep(),
                upload,
                Kit.Dim("Sends location, jumps, docking and landing, credits, ranks and progress, reputation, engineers, current ship, materials and statistics. Only live game data, batched politely (Inara allows about 2 requests a minute). If EDMC also uploads to Inara, keep upload on in only one of them.", 11.5),
                Hz(10, Btn("Sync now", () => status.Text = inara.SyncNow()), queue),
                Sep(),
                H("Inara approval", 14),
                Kit.Dim($"Inara only answers apps its admin has white-listed. If you see \"This application has no access allowed\", ask Inara's admin (Artie, via the Inara forum or Discord) to allow \"{InaraClient.AppName}\": a personal desktop companion doing profile updates from the journal and commander lookups. Everything else in ED Toolbox works without it.", 11.5));

            who.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) Lookup(who.Text);
            };
            var lookupCard = Card(V(12, CardHeader("Look up a commander", "Any commander's public Inara profile"), Hz(8, who, Btn("Search", () => Lookup(who.Text), BtnKind.Dark)), lookup));
            var inaraCard = Card(V(12, CardHeader("My commander on Inara", null, Btn("Refresh", LoadMine, BtnKind.Ghost)), inaraMe));

            var left = V(18, Card(me), Card(connection));
            var right = V(18, inaraCard, lookupCard);
            var grid = Cols("*,*", 18, left, right);
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Scroll(V(0, grid, new Border { Height = 8 }));

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (s, e) => UpdateStatus();
            Live(Refresh, f => CommanderTracker.Instance.Changed += f, f => inara.Changed += f);
        }

        protected override void OnShown()
        {
            timer.Start();
            if (!loadedMine) LoadMine();
        }

        protected override void OnHidden() => timer.Stop();

        public void ShowSearch(string text)
        {
            who.Text = text;
            Lookup(text);
        }

        private new void Refresh()
        {
            UpdateStatus();
            var c = CommanderTracker.Instance;
            me.Children.Clear();
            var name = V(2, T("CMDR " + (c.Name ?? "—"), 24, Look.Text, FontWeight.SemiBold, false), Kit.Dim(c.Ship == null ? "Start the game once to read your commander" : $"{c.ShipName} · {c.Ship} · {c.ShipIdent}"));
            name.VerticalAlignment = VerticalAlignment.Center;
            me.Children.Add(Hz(16, Avatar(c.Name, 72), name));
            var stats = Cols("*,*,*", 12,
                Inset(V(2, Kit.Dim("Credits", 12), Big(c.Credits.HasValue ? ShortCr(c.Credits.Value) : "—", 22)), 14),
                Inset(V(2, Kit.Dim("Ship value", 12), Big(c.ShipValue > 0 ? ShortCr(c.ShipValue) : "—", 22)), 14),
                Inset(V(2, Kit.Dim("Jump range", 12), Big(c.JumpRange > 0 ? $"{c.JumpRange:0.0} ly" : "—", 22)), 14));
            me.Children.Add(stats);
            me.Children.Add(H("Ranks", 14));
            lock (c.Sync)
            {
                foreach (var r in new[] { "Combat", "Trade", "Explore", "Exobiologist", "Soldier", "CQC", "Empire", "Federation" }.Where(c.Ranks.ContainsKey).Select(k => c.Ranks[k]))
                    me.Children.Add(Meter($"{(r.Name == "Explore" ? "Exploration" : r.Name)} · {r.Title}", r.Progress / 100.0, r.Progress + "%"));
                if (c.Reputation.Count > 0)
                {
                    me.Children.Add(H("Reputation", 14));
                    foreach (var kv in c.Reputation) me.Children.Add(Meter(kv.Key, Math.Abs(kv.Value) / 100, kv.Value.ToString("0.#", CultureInfo.InvariantCulture), kv.Value < 0 ? (IBrush)Look.Bad : Look.Info));
                }
            }
        }

        private void UpdateStatus()
        {
            var inara = InaraClient.Instance;
            status.Text = inara.Status;
            status.Foreground = inara.StatusIsError ? Look.Bad : inara.HasKey ? Look.Good : Look.Dim;
            var next = inara.NextSlot;
            queue.Text = $"{inara.QueueCount} updates waiting" + (next > TimeSpan.Zero ? $" · next request in {next.TotalSeconds:0} s" : "") + (inara.LastSent.HasValue ? $" · last sent {inara.LastSent.Value:t}" : "") + $" · {inara.SentEvents} sent";
            queue.VerticalAlignment = VerticalAlignment.Center;
            NotifyHeader();
        }

        private void LoadMine()
        {
            loadedMine = true;
            if (!InaraClient.Instance.HasKey)
            {
                inaraMe.Children.Clear();
                inaraMe.Children.Add(Empty("Add your Inara API key to see your Inara profile here.", "☺"));
                return;
            }

            Load(null, inaraMe);
        }

        private void Lookup(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            Load(name.Trim(), lookup);
        }

        private async void Load(string name, StackPanel target)
        {
            var inara = InaraClient.Instance;
            target.Children.Clear();
            var next = inara.NextSlot;
            target.Children.Add(Kit.Dim(next > TimeSpan.Zero ? $"Waiting for Inara (next request in {next.TotalSeconds:0} s)…" : "Asking Inara…"));
            try
            {
                var profile = InaraClient.ParseProfile(await inara.LookupAsync(name));
                target.Children.Clear();
                if (profile == null)
                {
                    target.Children.Add(Kit.Dim("No commander with that name on Inara."));
                    return;
                }

                Render(profile, target);
            }
            catch (Exception ex)
            {
                target.Children.Clear();
                target.Children.Add(T(ex.GetBaseException().Message, 12.5, Look.Bad));
            }
        }

        private void Render(InaraProfile p, StackPanel target)
        {
            var lines = V(3, T("CMDR " + p.CommanderName, 20, Look.Text, FontWeight.SemiBold, false));
            if (!string.IsNullOrEmpty(p.UserName) && p.UserName != p.CommanderName) lines.Children.Add(Kit.Dim("Inara user " + p.UserName));
            var chips = new WrapPanel();
            foreach (var t in new[] { p.Role, p.Allegiance, p.Power, p.ShipType != null ? $"{p.ShipType}{(string.IsNullOrEmpty(p.ShipName) ? "" : " \"" + p.ShipName + "\"")}" : null, p.Squadron != null ? $"{p.Squadron}{(p.SquadronRank != null ? " · " + p.SquadronRank : "")}" : null }.Where(x => !string.IsNullOrEmpty(x)))
            {
                var c = Chip(t);
                c.Margin = new Thickness(0, 4, 6, 0);
                chips.Children.Add(c);
            }

            lines.Children.Add(chips);
            var buttons = Hz(8, p.InaraUrl != null ? Btn("Open on Inara", () => Open(p.InaraUrl), BtnKind.Ghost) : null, p.SquadronUrl != null ? Btn("Squadron", () => Open(p.SquadronUrl), BtnKind.Ghost) : null);
            buttons.Margin = new Thickness(0, 6, 0, 0);
            lines.Children.Add(buttons);
            lines.VerticalAlignment = VerticalAlignment.Center;
            target.Children.Add(Hz(14, Avatar(p.CommanderName, 56), lines));
            foreach (var r in p.Ranks) target.Children.Add(Meter($"{CultureInfo.InvariantCulture.TextInfo.ToTitleCase(r.Name ?? "")} · {InaraClient.RankTitle(r.Name, r.Value)}", r.Progress, $"{r.Progress:P0}"));
            if (p.OtherNames.Count > 0)
            {
                target.Children.Add(Kit.Dim("Similar names:"));
                var others = new WrapPanel();
                foreach (var n in p.OtherNames.Take(20))
                {
                    var b = Btn(n, () => ShowSearch(n), BtnKind.Soft);
                    b.Margin = new Thickness(0, 0, 6, 6);
                    others.Children.Add(b);
                }

                target.Children.Add(others);
            }
        }
    }
}
