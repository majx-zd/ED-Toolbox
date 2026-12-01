using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// The system you are in: government, state, factions with your reputation, conflicts, Powerplay, your fines /
    /// bounties / vouchers, services here and the nearest Interstellar Factors, technology brokers and material traders.
    /// </summary>
    public class LocalSystemWindow : Window
    {
        private static LocalSystemWindow open;
        private readonly Dictionary<string, Control> sections = new Dictionary<string, Control>();
        private readonly StackPanel servicesHere = new StackPanel { Spacing = 6 };
        private readonly StackPanel nearest = new StackPanel { Spacing = 6 };
        private readonly CancellationTokenSource cts = new CancellationTokenSource();

        public static LocalSystemWindow Open(string focus = null)
        {
            if (open != null)
            {
                open.Close();
                open = null;
            }

            var w = new LocalSystemWindow(focus);
            open = w;
            w.Closed += (s, e) =>
            {
                if (open == w) open = null;
            };
            w.Show();
            return w;
        }

        // ------------------------------------------------------------------ shared bits (tile + window)

        public static IBrush StateBrush(string state)
        {
            switch (state)
            {
                case "War":
                case "CivilWar":
                case "Civil war":
                case "Lockdown":
                case "CivilUnrest":
                case "Civil unrest":
                case "Famine":
                case "Outbreak":
                case "Blight":
                case "Drought":
                case "InfrastructureFailure":
                case "Infrastructure Failure":
                case "NaturalDisaster":
                case "Natural Disaster":
                case "Terrorism":
                case "PirateAttack":
                case "Retreat":
                case "Bust":
                    return Look.Bad;
                case "Election":
                case "Expansion":
                case "Investment":
                case "PublicHoliday":
                case "Public Holiday":
                    return Look.Info;
                case "Boom":
                case "CivilLiberty":
                case "Civil Liberty":
                    return Look.Good;
                default:
                    return Look.Dim;
            }
        }

        public static string Pretty(string state)
        {
            if (string.IsNullOrEmpty(state)) return state;
            var s = System.Text.RegularExpressions.Regex.Replace(state, "(?<=[a-z])(?=[A-Z])", " ");
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        public static Border RepChip(double? rep, string prefix = "")
        {
            var label = LocalFaction.RepLabel(rep);
            if (label == null) return null;
            var text = prefix + label + $" ({rep:0}%)";
            return rep >= 35 ? Good(text) : rep >= 4 ? Info(text) : rep > -35 ? Chip(text, Look.Surface2, Look.Dim) : rep > -90 ? Warn(text) : Bad(text);
        }

        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static bool HasFailed(LocalSystemInfo i, string service)
        {
            lock (nearestCache) return Failed.Contains(i.Name + "|" + service);
        }

        private static readonly HashSet<string> fetching = new HashSet<string>();
        private static readonly Dictionary<string, List<Spansh.ServiceHit>> nearestCache = new Dictionary<string, List<Spansh.ServiceHit>>();

        /// <summary>Nearest stations with a service, or null while it loads (then onLoaded runs on the UI thread).</summary>
        public static List<Spansh.ServiceHit> Nearest(LocalSystemInfo here, string service, Action onLoaded)
        {
            if (here?.Name == null) return null;
            var key = here.Name + "|" + service;
            lock (nearestCache)
            {
                if (nearestCache.TryGetValue(key, out var hit)) return hit;
                if (Failed.Contains(key) || !fetching.Add(key)) return null;
            }

            System.Threading.Tasks.Task.Run(async () =>
            {
                List<Spansh.ServiceHit> r;
                try { r = await Spansh.NearestServiceAsync(here.Name, here.StarPos, service, service == "Material Trader" ? 60 : 10, CancellationToken.None); }
                catch { r = null; }
                lock (nearestCache)
                {
                    if (r != null) nearestCache[key] = r;
                    else Failed.Add(key);
                    fetching.Remove(key);
                }

                if (onLoaded != null) Dispatcher.UIThread.Post(onLoaded);
            });
            return null;
        }

        /// <summary>Your fines and bounties with the factions present here, and the vouchers you can cash here.</summary>
        public static (List<LegalEntry> here, List<LegalEntry> all, long vouchersHere, long vouchersAll) LegalSummary(LocalSystemInfo info)
        {
            var all = LocalSystem.Instance.Legal();
            var names = new HashSet<string>(info?.Factions.Select(f => f.Name) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var here = all.Where(l => names.Contains(l.Faction)).ToList();
            var vouchers = LocalSystem.Instance.BountyVouchers().Concat(LocalSystem.Instance.BondVouchers()).ToList();
            return (here, all, vouchers.Where(v => names.Contains(v.Key)).Sum(v => v.Value), vouchers.Sum(v => v.Value));
        }

        private static Border Click(Border c, string tip, string focus)
        {
            if (c == null) return null;
            var t = new Tap { Child = c, CornerRadius = new CornerRadius(10), Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 6) };
            ToolTip.SetTip(t, tip + " (click for details)");
            t.Click += () => { Open(focus); };
            return t;
        }

        /// <summary>Compact chips for the overview tile. Each opens this window at its section.</summary>
        public static WrapPanel TileChips(string system, Action refresh)
        {
            var w = new WrapPanel();
            LocalSystemInfo info;
            lock (LocalSystem.Instance.Sync) info = LocalSystem.Instance.Current;
            if (info == null || !string.Equals(info.Name, system, StringComparison.OrdinalIgnoreCase)) return w;
            void Add(Border b)
            {
                if (b != null) w.Children.Add(b);
            }

            var ctrl = info.Controlling;
            Add(Click(Chip(info.Government ?? "No government", Look.Surface2, Look.Text, 11), $"{info.Allegiance ?? "No allegiance"} · {info.Government} · {info.Economy}" + (info.Population > 0 ? $" · {info.Population:N0} people" : ""), "system"));
            if (!string.IsNullOrEmpty(info.Allegiance)) Add(Click(Chip(info.Allegiance, Look.Surface2, Look.Dim, 11), "Allegiance of the system", "system"));
            if (!string.IsNullOrEmpty(info.Security)) Add(Click(Chip(info.Security, Look.Surface2, info.Security.StartsWith("High") ? Look.Good : info.Security.StartsWith("Low") || info.Security.StartsWith("Anarchy") ? Look.Warn : Look.Dim, 11), "Security level", "system"));
            var state = info.ControllingState;
            if (!string.IsNullOrEmpty(state) && state != "None") Add(Click(Chip(Pretty(state), Look.Surface2, StateBrush(state), 11), $"State of {info.ControllingFaction}", "factions"));
            if (info.Conflicts.Count > 0) Add(Click(Bad($"⚔ {info.Conflicts.Count} conflict{(info.Conflicts.Count == 1 ? "" : "s")}"), "Wars and elections in this system", "factions"));
            if (ctrl != null) Add(Click(RepChip(ctrl.MyReputation, "Rep: "), $"Your reputation with {ctrl.Name} (controls the system). {info.Factions.Count} factions here.", "factions"));
            if (!string.IsNullOrEmpty(info.ControllingPower) || info.Powers.Count > 0)
                Add(Click(Chip("⬢ " + (info.ControllingPower ?? "Contested") + (string.IsNullOrEmpty(info.PowerplayState) ? "" : " · " + Pretty(info.PowerplayState)), Look.Surface2, Look.Purple, 11), "Powerplay in this system", "powerplay"));
            if (!string.IsNullOrEmpty(info.ThargoidState) && info.ThargoidState != "None") Add(Click(Bad("Thargoid: " + Pretty(info.ThargoidState.Replace("Thargoid_", ""))), "Thargoid war state", "system"));

            var legalState = LiveJournal.Instance.Status?.LegalState;
            var (here, all, vHere, vAll) = LegalSummary(info);
            if (!string.IsNullOrEmpty(legalState) && legalState != "Clean") Add(Click(Bad(Pretty(legalState)), "Your legal state here (live)", "legal"));
            var bounty = here.Sum(l => l.Bounties);
            var fines = here.Sum(l => l.Fines);
            if (bounty > 0) Add(Click(Bad("Bounty " + ShortCr(bounty)), "Bounties on you with factions here", "legal"));
            if (fines > 0) Add(Click(Warn("Fines " + ShortCr(fines)), "Fines with factions here", "legal"));
            if (bounty == 0 && fines == 0 && all.Count > 0) Add(Click(Warn($"{ShortCr(all.Sum(l => l.Bounties + l.Fines))} owed elsewhere"), "Fines and bounties with factions in other systems", "legal"));
            if (vHere > 0) Add(Click(Good("Cash in " + ShortCr(vHere)), "Bounty vouchers / combat bonds from factions present here", "legal"));

            var layout = SystemInfoCard.Cached(info.Name);
            if (layout != null)
            {
                var traders = layout.AllStations.Where(s => !s.IsCarrier && s.Has("Material Trader")).Select(s => s.MaterialTraderType ?? "?").Distinct().ToList();
                if (traders.Count > 0) Add(Click(AccentChip("Mat trader · " + string.Join(", ", traders)), "Material traders in this system", "services"));
                if (layout.AllStations.Any(s => !s.IsCarrier && s.Has("Technology Broker"))) Add(Click(AccentChip("Tech broker"), "Technology brokers in this system", "services"));
                if (layout.AllStations.Any(s => !s.IsCarrier && s.Has("Interstellar Factors Contact"))) Add(Click(Info("Interstellar Factors here"), "Pay bounties and fines from any faction here", "services"));
            }
            else LoadLayout(info, refresh);

            if (all.Count > 0 && layout?.AllStations.Any(s => !s.IsCarrier && s.Has("Interstellar Factors Contact")) != true)
            {
                var hits = Nearest(info, "Interstellar Factors Contact", refresh);
                var h = hits?.FirstOrDefault();
                if (h != null) Add(Click(Info($"Nearest IF: {h.System} · {h.Distance:0.#} ly"), $"{h.Station} ({h.Pads} pad, {h.DistanceLs:N0} ls): pay off bounties and fines there", "nearest"));
            }

            return w;
        }

        private static readonly HashSet<string> layoutLoading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static void LoadLayout(LocalSystemInfo info, Action refresh)
        {
            lock (layoutLoading)
                if (!layoutLoading.Add(info.Name)) return;
            System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    var l = await SystemInfoCard.LoadAsync(info.Name, info.Address, CancellationToken.None);
                    if (l != null && refresh != null) Dispatcher.UIThread.Post(refresh);
                }
                catch
                {
                    // offline: no services list
                }
            });
        }

        // ------------------------------------------------------------------ window

        private static Control Fact(string key, string value, IBrush brush = null) =>
            string.IsNullOrEmpty(value) ? null : Cols("170,*", 8, T(key, 12, Look.Dim, FontWeight.Normal, false), T(value, 12.5, brush ?? Look.Text, FontWeight.Medium));

        private static WrapPanel ChipRow(IEnumerable<Border> chips)
        {
            var w = new WrapPanel();
            foreach (var c in chips.Where(c => c != null))
            {
                c.Margin = new Thickness(0, 0, 6, 6);
                w.Children.Add(c);
            }

            return w;
        }

        private Border Section(string id, string title, string sub, params Control[] content)
        {
            var p = V(10, CardHeader(title, sub));
            foreach (var c in content.Where(c => c != null)) p.Children.Add(c);
            var card = Card(p, 20);
            card.Margin = new Thickness(0, 0, 0, 14);
            sections[id] = card;
            return card;
        }

        private LocalSystemWindow(string focus)
        {
            LocalSystemInfo info;
            lock (LocalSystem.Instance.Sync) info = LocalSystem.Instance.Current;
            Title = "ED Toolbox · " + (info?.Name ?? "This system");
            Width = 940;
            Height = 820;
            Background = Look.Bg;
            FontFamily = Font;
            TitleBar.Attach(this);
            Closed += (s, e) => cts.Cancel();

            var body = new StackPanel();
            if (info == null)
            {
                body.Children.Add(Empty("No location in your journals yet. Jump or log in and this fills in.", "✦"));
                Content = Wrap(body);
                return;
            }

            var title = Big(info.Name, 30);
            var head = V(4, T("YOUR SYSTEM", 11, Look.Faint, FontWeight.SemiBold, false), title, Kit.Dim($"From your journal · {info.Time.ToLocalTime():d MMM yyyy, HH:mm}", 12), BlueprintCard.SystemLink(info.Name));
            head.Margin = new Thickness(0, 0, 0, 16);
            body.Children.Add(head);

            // system
            body.Children.Add(Section("system", "System", "Government, economy and security",
                Fact("Allegiance", info.Allegiance ?? "None"),
                Fact("Government", info.Government),
                Fact("Economy", info.Economy + (string.IsNullOrEmpty(info.SecondEconomy) || info.SecondEconomy == "None" ? "" : " / " + info.SecondEconomy)),
                Fact("Security", info.Security),
                Fact("Population", info.Population > 0 ? info.Population.ToString("N0", CultureInfo.InvariantCulture) : "Uninhabited"),
                Fact("Controlling faction", info.ControllingFaction),
                Fact("State", string.IsNullOrEmpty(info.ControllingState) ? null : Pretty(info.ControllingState), StateBrush(info.ControllingState)),
                Fact("Thargoid war", string.IsNullOrEmpty(info.ThargoidState) || info.ThargoidState == "None" ? null : Pretty(info.ThargoidState.Replace("Thargoid_", "")), Look.Bad)));

            // factions
            var fac = new StackPanel { Spacing = 8 };
            if (info.Factions.Count == 0) fac.Children.Add(Kit.Dim("No factions here (uninhabited system).", 12));
            foreach (var f in info.Factions)
            {
                var top = Dock(RepChip(f.MyReputation) ?? (Border)Chip("rep unknown", Look.Surface2, Look.Faint, 11),
                    Hz(6, T(f.Name, 13.5, f.Controlling ? Look.AccentText : Look.Text, FontWeight.SemiBold, false), f.Controlling ? AccentChip("controls") : null));
                var sub = Kit.Dim(string.Join(" · ", new[] { f.Allegiance, f.Government, f.Happiness }.Where(x => !string.IsNullOrEmpty(x))), 11.5);
                var bar = Meter("Influence", f.Influence, $"{f.Influence * 100:0.0}%", f.Controlling ? Look.Accent : Look.Info);
                var states = new List<Border>();
                states.AddRange(f.Active.Select(s => Chip(Pretty(s), Look.Surface2, StateBrush(s), 10.5)));
                states.AddRange(f.Pending.Select(s => Chip("pending: " + Pretty(s), Look.Surface2, Look.Faint, 10.5)));
                states.AddRange(f.Recovering.Select(s => Chip("recovering: " + Pretty(s), Look.Surface2, Look.Faint, 10.5)));
                if (states.Count == 0 && !string.IsNullOrEmpty(f.State) && f.State != "None") states.Add(Chip(Pretty(f.State), Look.Surface2, StateBrush(f.State), 10.5));
                var box = V(6, top, sub, bar);
                if (states.Count > 0) box.Children.Add(ChipRow(states));
                fac.Children.Add(Inset(box, 12));
            }

            foreach (var c in info.Conflicts)
            {
                var line = V(4, Hz(6, Bad(Pretty(c.Type) ?? "Conflict"), T($"{c.Faction1}  {c.Won1} : {c.Won2}  {c.Faction2}", 13, Look.Text, FontWeight.SemiBold, false)),
                    Kit.Dim($"Status: {c.Status ?? "?"}" + (string.IsNullOrEmpty(c.Stake1) ? "" : $" · {c.Faction1} stakes {c.Stake1}") + (string.IsNullOrEmpty(c.Stake2) ? "" : $" · {c.Faction2} stakes {c.Stake2}"), 11.5));
                fac.Children.Add(Inset(line, 12));
            }

            body.Children.Add(Section("factions", "Factions and your reputation", "Influence, states and your standing with each (Hostile → Allied)", fac));

            // powerplay
            var pp = new StackPanel { Spacing = 6 };
            if (string.IsNullOrEmpty(info.ControllingPower) && info.Powers.Count == 0) pp.Children.Add(Kit.Dim("No powers in this system.", 12));
            else
            {
                Add(pp, Fact("Controlling power", info.ControllingPower ?? "None (contested or unoccupied)", Look.Purple));
                Add(pp, Fact("System state", Pretty(info.PowerplayState)));
                if (info.ControlProgress.HasValue) pp.Children.Add(Meter("Control progress", Math.Max(0, Math.Min(1, info.ControlProgress.Value)), $"{info.ControlProgress.Value * 100:0.#}%", Look.Purple));
                Add(pp, Fact("Reinforcement", info.Reinforcement?.ToString("N0", CultureInfo.InvariantCulture) + " merits", Look.Good));
                Add(pp, Fact("Undermining", info.Undermining?.ToString("N0", CultureInfo.InvariantCulture) + " merits", Look.Bad));
                Add(pp, Fact("Powers present", string.Join(", ", info.Powers)));
                foreach (var (power, prog) in info.PowerConflict.OrderByDescending(x => x.Progress))
                    pp.Children.Add(Meter(power, Math.Min(1, prog), $"{prog * 100:0.#}%", Look.Purple));
            }

            var pledged = LocalSystem.Instance.PledgedPower;
            pp.Children.Add(new Border { Height = 4 });
            pp.Children.Add(pledged == null ? Kit.Dim("You are not pledged to a power.", 12)
                : (Control)Inset(V(3, T("You: " + pledged, 13, Look.Purple, FontWeight.SemiBold, false),
                    Kit.Dim(string.Join(" · ", new[] { LocalSystem.Instance.PowerRank.HasValue ? "rank " + LocalSystem.Instance.PowerRank : null, LocalSystem.Instance.Merits.HasValue ? $"{LocalSystem.Instance.Merits:N0} merits" : null, LocalSystem.Instance.PledgedSince.HasValue ? "pledged since " + LocalSystem.Instance.PledgedSince.Value.ToLocalTime().ToString("d MMM yyyy") : null }.Where(x => x != null)), 11.5),
                    Kit.Dim(pledged == info.ControllingPower ? "This is your power's system: reinforce it." : !string.IsNullOrEmpty(info.ControllingPower) ? "Another power controls this system: you can undermine it." : "Nobody controls it: you can help your power acquire it.", 11.5)), 12));
            body.Children.Add(Section("powerplay", "Powerplay", "Who controls the system, its progress, and your pledge", pp));

            // legal
            var legal = new StackPanel { Spacing = 6 };
            var legalState = LiveJournal.Instance.Status?.LegalState;
            Add(legal, Fact("Legal state (live)", Pretty(legalState) ?? "unknown", legalState == null || legalState == "Clean" ? Look.Good : Look.Bad));
            var (here, all, vHere, vAll) = LegalSummary(info);
            if (all.Count == 0) legal.Children.Add(Good("No fines or bounties in your journals"));
            var names = new HashSet<string>(info.Factions.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var l in all)
            {
                var right = Hz(6, l.Bounties > 0 ? Bad("Bounty " + ShortCr(l.Bounties)) : null, l.Fines > 0 ? Warn("Fine " + ShortCr(l.Fines)) : null);
                var line = V(2, Dock(right, Hz(6, T(l.Faction, 13, Look.Text, FontWeight.SemiBold, false), names.Contains(l.Faction) ? Info("here") : null)),
                    Kit.Dim((l.Crimes.Count > 0 ? string.Join(", ", l.Crimes.Take(4)) + " · " : "") + "last " + l.Last.ToLocalTime().ToString("d MMM, HH:mm"), 11));
                legal.Children.Add(Inset(line, 10));
            }

            if (all.Count > 0) legal.Children.Add(Kit.Dim("Pay fines at a station of that faction, or bounties and fines of any faction at an Interstellar Factors contact (25% fee). Unpaid fines become bounties after 7 days. Estimated from your journals.", 11));
            var vouchers = LocalSystem.Instance.BountyVouchers().Select(v => (v.Key, v.Value, "bounty vouchers")).Concat(LocalSystem.Instance.BondVouchers().Select(v => (v.Key, v.Value, "combat bonds"))).ToList();
            if (vouchers.Count > 0)
            {
                legal.Children.Add(H("Uncashed vouchers", 13));
                foreach (var (f, v, kind) in vouchers.OrderByDescending(x => x.Value))
                    legal.Children.Add(Inset(Dock(Good(ShortCr(v)), Hz(6, T(f == "" ? "Any faction" : f, 13, Look.Text, FontWeight.Medium, false), Kit.Dim(kind, 11), names.Contains(f) ? Info("cash in here") : null)), 10));
            }

            body.Children.Add(Section("legal", "Bounties, fines and vouchers", "What you owe and what you can cash in", legal));

            // services
            body.Children.Add(Section("services", "Services in this system", "Material traders, technology brokers, Interstellar Factors and more", servicesHere));
            body.Children.Add(Section("nearest", "Nearest services", "Closest stations with each service (Spansh / EDDN)", nearest));
            FillServices(info);
            FillNearest(info);

            Content = Wrap(body);
            if (focus != null && focus != "system" && sections.TryGetValue(focus, out var target))
            {
                var done = false;
                body.LayoutUpdated += (s, e) =>
                {
                    if (done || scroll == null || body.Bounds.Height < 10) return;
                    var pt = target.TranslatePoint(new Point(0, 0), body);
                    if (pt == null) return;
                    done = true;
                    Dispatcher.UIThread.Post(() => scroll.Offset = new Vector(0, Math.Max(0, pt.Value.Y - 10)));
                };
            }
        }

        private static void Add(StackPanel p, Control c)
        {
            if (c != null) p.Children.Add(c);
        }

        private ScrollViewer scroll;

        private Control Wrap(Control body)
        {
            scroll = Scroll(body);
            var root = new Border { Padding = new Thickness(26, 18, 26, 20), Child = scroll };
            return new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(Look.Current.Scale, Look.Current.Scale) };
        }

        private async void FillServices(LocalSystemInfo info)
        {
            servicesHere.Children.Clear();
            servicesHere.Children.Add(Kit.Dim("Loading stations…", 12));
            SystemLayout l = null;
            try { l = await SystemInfoCard.LoadAsync(info.Name, info.Address, cts.Token); }
            catch
            {
                // offline
            }

            servicesHere.Children.Clear();
            if (l == null)
            {
                servicesHere.Children.Add(Kit.Dim("Station data isn't available (offline or not on Spansh yet).", 12));
                return;
            }

            var interesting = new[] { "Material Trader", "Technology Broker", "Interstellar Factors Contact", "Universal Cartographics", "Vista Genomics", "Shipyard", "Outfitting", "Market", "Black Market", "Pioneer Supplies" };
            var stations = l.AllStations.Where(s => !s.IsCarrier).OrderBy(s => s.IsSettlement).ThenBy(s => s.DistanceLs ?? 1e9).ToList();
            if (stations.Count == 0) servicesHere.Children.Add(Kit.Dim("No stations here.", 12));
            foreach (var st in stations)
            {
                var chips = new List<Border>();
                if (st.Has("Material Trader")) chips.Add(AccentChip("Material trader" + (st.MaterialTraderType != null ? " · " + st.MaterialTraderType : "")));
                if (st.Has("Technology Broker")) chips.Add(AccentChip("Technology broker"));
                if (st.Has("Interstellar Factors Contact")) chips.Add(Info("Interstellar Factors"));
                chips.AddRange(interesting.Skip(3).Where(st.Has).Select(s => Chip(s, Look.Surface2, Look.Dim, 10.5)));
                var head = Dock(Kit.Dim((st.Pads != "" ? st.Pads + " pad · " : "") + (st.DistanceLs.HasValue ? $"{st.DistanceLs:N0} ls" : ""), 11.5), V(0, T(st.Name, 13, Look.Text, FontWeight.SemiBold, false), Kit.Dim(st.Type + (st.Faction != null ? " · " + st.Faction : ""), 11)));
                var box = V(6, head);
                if (chips.Count > 0) box.Children.Add(ChipRow(chips));
                servicesHere.Children.Add(Inset(box, 10));
            }
        }

        private void FillNearest(LocalSystemInfo info)
        {
            nearest.Children.Clear();
            var rows = new List<(string label, string service, Func<Spansh.ServiceHit, bool> pick)>
            {
                ("Interstellar Factors", "Interstellar Factors Contact", h => true),
                ("Technology broker", "Technology Broker", h => true),
                ("Raw material trader", "Material Trader", h => h.TraderType == "Raw"),
                ("Manufactured material trader", "Material Trader", h => h.TraderType == "Manufactured"),
                ("Encoded material trader", "Material Trader", h => h.TraderType == "Encoded")
            };
            var loading = false;
            foreach (var (label, service, pick) in rows)
            {
                var hits = Nearest(info, service, () =>
                {
                    if (IsVisible) FillNearest(info);
                });
                if (hits == null)
                {
                    if (HasFailed(info, service)) nearest.Children.Add(Inset(Dock(Kit.Dim("couldn't reach Spansh", 11.5), T(label, 13, Look.Text, FontWeight.SemiBold, false)), 10));
                    else loading = true;
                    continue;
                }

                var h = hits.FirstOrDefault(pick);
                var line = h == null
                    ? (Control)Dock(Kit.Dim("none found within 1,000 ly", 11.5), T(label, 13, Look.Text, FontWeight.SemiBold, false))
                    : Dock(T($"{h.Distance:0.#} ly", 14, Look.AccentText, FontWeight.SemiBold, false),
                        V(2, T(label, 13, Look.Text, FontWeight.SemiBold, false), Kit.Dim($"{h.Station} · {h.Pads} pad · {h.DistanceLs:N0} ls", 11.5), BlueprintCard.SystemLink(h.System)));
                nearest.Children.Add(Inset(line, 10));
            }

            if (loading) nearest.Children.Add(Kit.Dim("Searching Spansh…", 12));
        }
    }
}
