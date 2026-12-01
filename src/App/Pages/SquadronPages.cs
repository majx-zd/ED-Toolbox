using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>The shared-folder setup used by haul lists and the squadron tab.</summary>
    public static class SharedUi
    {
        public static Control SettingsCard(Action changed = null)
        {
            var sync = SharedSync.Instance;
            var p = V(8, CardHeader("Squadron sharing", sync.Shared ? "On · " + sync.Folder : "Off: lists and status stay on this PC"));
            p.Children.Add(T("Frontier doesn't let apps see other commanders, so ED Toolbox shares through a folder you all sync: a shared OneDrive, Google Drive or Dropbox folder, or a network share. Everyone picks the same folder; haul lists then update for everybody (each line merges separately, the newest change wins), and members appear on the Squadron tab.", 12, Look.Dim));
            var box = Input("Shared folder path", sync.Folder);
            var browse = Btn("Browse…", async () =>
            {
                var top = TopLevel.GetTopLevel(box);
                if (top == null) return;
                var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder shared with your squadron", AllowMultiple = false });
                var path = picked.FirstOrDefault()?.TryGetLocalPath();
                if (path == null) return;
                box.Text = path;
                sync.SetFolder(path);
                changed?.Invoke();
            }, BtnKind.Soft);
            var use = Btn("Use", () =>
            {
                sync.SetFolder(box.Text);
                changed?.Invoke();
            }, BtnKind.Primary);
            p.Children.Add(Dock(Hz(6, browse, use), box));
            var share = new CheckBox { Content = "Share my location, ship and carrier with the squadron", IsChecked = sync.ShareStatus };
            share.IsCheckedChanged += (s, e) => sync.ShareStatus = share.IsChecked == true;
            p.Children.Add(share);
            if (!string.IsNullOrEmpty(sync.Folder) && !sync.Shared) p.Children.Add(T("That folder doesn't exist on this PC.", 12, Look.Bad));
            return p;
        }
    }

    // ====================================================================== haul lists

    /// <summary>Named colonisation shopping lists: what to haul, what's delivered, who's on it. Shared through the squadron folder.</summary>
    public class HaulListsPage : Page, ISearchTarget
    {
        private string current;
        private string subtitle = "";
        private readonly ContentControl body = new ContentControl();
        private readonly TextBox newName = Input("New list name", null, 220);
        private bool editing;

        public override string Title => "Haul lists";
        public override string Subtitle => subtitle;

        public HaulListsPage()
        {
            Content = body;
            Live(() =>
            {
                if (!editing) Build();
            }, f => SharedSync.Instance.Changed += f, f => LiveJournal.Instance.Changed += f);
        }

        public void ShowSearch(string text)
        {
            current = text;
            Build();
        }

        public static string Me => CommanderTracker.Instance.Name ?? LiveJournal.Instance.Commander ?? Environment.UserName;

        private void Build()
        {
            var sync = SharedSync.Instance;
            var lists = sync.Lists();
            if (current == null || lists.All(l => l.Name != current)) current = lists.FirstOrDefault()?.Name;
            var list = lists.FirstOrDefault(l => l.Name == current);
            subtitle = $"{lists.Count} list{(lists.Count == 1 ? "" : "s")}" + (sync.Shared ? " · shared with your squadron" : " · on this PC");
            NotifyHeader();

            var left = new StackPanel { Spacing = 14, Width = 330 };
            var names = V(6, CardHeader("Lists"));
            foreach (var l in lists)
            {
                var name = l.Name;
                var pct = l.Need > 0 ? l.Delivered * 100.0 / l.Need : 0;
                var row = new Tap
                {
                    Child = V(4, Dock(T($"{pct:0}%", 12, pct >= 100 ? Look.Good : Look.AccentText, FontWeight.SemiBold, false), T(l.Name, 13.5, Look.Text, FontWeight.SemiBold, false)),
                        Kit.Dim((l.System ?? "no system") + $" · {l.Items.Count(i => !i.Removed)} commodities · {l.Need - l.Delivered:N0} t left", 11),
                        new HatchBar { Value = pct / 100, Fill = Look.Accent, Height = 5 }),
                    Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(12), Normal = l.Name == current ? Look.AccentSoft : Look.Surface2
                };
                row.Background = row.Normal;
                row.Click += () =>
                {
                    current = name;
                    Build();
                };
                names.Children.Add(row);
            }

            var create = Btn("Create", () =>
            {
                var n = (newName.Text ?? "").Trim();
                if (n.Length == 0) return;
                sync.Save(new SharedSync.HaulList { Name = n, CreatedBy = Me });
                current = n;
                newName.Text = "";
                Build();
            }, BtnKind.Primary);
            names.Children.Add(Dock(create, newName));
            names.Children.Add(Kit.Dim("Tip: on Colonisation → System planner, tick commodities under \"Still to haul\" and add them to a list with +.", 11));
            left.Children.Add(Card(names, 18));
            left.Children.Add(Card(SharedUi.SettingsCard(Build), 18));

            Control right = list == null ? Card(Empty("Create a list, or add commodities from the System planner.", "☰")) : Card(ListView(list), 18);
            var grid = new DockPanel();
            DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
            left.Margin = new Thickness(0, 0, 14, 0);
            left.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(left);
            grid.Children.Add(right);
            body.Content = Scroll(grid);
        }

        private Control ListView(SharedSync.HaulList list)
        {
            var sync = SharedSync.Instance;
            var have = Holdings();
            var items = list.Items.Where(i => !i.Removed).OrderBy(i => i.Delivered >= i.Need).ThenBy(i => i.Name).ToList();
            var system = Input("System (optional)", list.System, 220);
            system.LostFocus += (s, e) =>
            {
                if (system.Text == list.System) return;
                list.System = system.Text;
                sync.Save(list);
            };
            var delete = Btn("Delete list", () =>
            {
                sync.Delete(list.Name);
                current = null;
                Build();
            }, BtnKind.Ghost);
            var p = V(10, Dock(Hz(8, system, delete), V(2, H(list.Name, 20), Kit.Dim($"{list.Delivered:N0} of {list.Need:N0} t delivered · created by {list.CreatedBy ?? "?"}", 12))));
            p.Children.Add(new HatchBar { Value = list.Need > 0 ? list.Delivered / (double)list.Need : 0, Fill = Look.Accent, Height = 8 });

            var header = Cols("*,90,110,80,150,40", 10, Kit.Dim("Commodity", 11), Kit.Dim("Need", 11), Kit.Dim("Delivered", 11), Kit.Dim("You have", 11), Kit.Dim("Hauled by", 11), new Border());
            p.Children.Add(header);
            foreach (var item in items)
            {
                var done = item.Delivered >= item.Need;
                var it = item;
                var delivered = new TextBox { Text = item.Delivered.ToString(), Width = 100, HorizontalAlignment = HorizontalAlignment.Left };
                delivered.GotFocus += (s, e) => editing = true;
                delivered.LostFocus += (s, e) =>
                {
                    editing = false;
                    if (int.TryParse((delivered.Text ?? "").Replace(",", "").Replace(".", ""), out var v) && v != it.Delivered) Change(list, it, x => x.Delivered = Math.Max(0, v));
                };
                var need = new TextBox { Text = item.Need.ToString(), Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
                need.GotFocus += (s, e) => editing = true;
                need.LostFocus += (s, e) =>
                {
                    editing = false;
                    if (int.TryParse((need.Text ?? "").Replace(",", "").Replace(".", ""), out var v) && v != it.Need) Change(list, it, x => x.Need = Math.Max(0, v));
                };
                var h = have.TryGetValue(Key(item.Name), out var hv) ? hv : 0;
                var who = new Tap
                {
                    Child = T(string.IsNullOrEmpty(item.Assignee) ? "take it" : item.Assignee, 12, string.IsNullOrEmpty(item.Assignee) ? Look.AccentText : item.Assignee == Me ? Look.Good : Look.Text, FontWeight.SemiBold, false),
                    Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center
                };
                ToolTip.SetTip(who, item.Assignee == Me ? "Click to drop it" : "Click to haul this yourself");
                who.Click += () => Change(list, it, x => x.Assignee = x.Assignee == Me ? null : Me);
                var remove = new Tap { Child = T("✕", 12, Look.Dim, FontWeight.Normal, false), Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(remove, "Remove from the list");
                remove.Click += () => Change(list, it, x => x.Removed = true);
                var name = V(0, T(item.Name, 13, done ? Look.Good : Look.Text, FontWeight.SemiBold, false), Kit.Dim(done ? "✓ done" : $"{item.Need - item.Delivered:N0} t left" + (item.UpdatedBy != null ? $" · {item.UpdatedBy}, {Ago(item.Updated)}" : ""), 10.5));
                var row = Cols("*,90,110,80,150,40", 10, name, need, delivered, T(h > 0 ? $"{h:N0}" : "—", 12.5, h > 0 ? Look.AccentText : Look.Faint, FontWeight.SemiBold, false), who, remove);
                foreach (var c in row.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;
                p.Children.Add(Inset(row, 8));
            }

            if (items.Count == 0) p.Children.Add(Kit.Dim("Empty: add commodities below or from the System planner.", 12));

            // add any colonisation commodity
            var keys = Colonisation.Types.SelectMany(t => t.Cargo.Keys).Distinct().Select(k => (k, n: Colonisation.CommodityName(k))).OrderBy(x => x.n).ToList();
            var pick = new ComboBox { ItemsSource = keys.Select(k => k.n).ToList(), PlaceholderText = "Commodity…", Width = 260 };
            var qty = Input("Tons", null, 100);
            var add = Btn("Shopping list +", () =>
            {
                if (pick.SelectedIndex < 0) return;
                var (k, n) = keys[pick.SelectedIndex];
                int.TryParse(qty.Text, out var q);
                AddTo(list.Name, k, n, Math.Max(1, q));
                Build();
            }, BtnKind.Primary, "Add this commodity to the list");
            p.Children.Add(Hz(8, pick, qty, add));
            p.Children.Add(Kit.Dim("\"You have\" counts your ship's hold and your carriers. Delivered is typed in by whoever hauls (the game's depot progress is on the Construction tab).", 10.5));
            return p;
        }

        private static string Ago(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{d.TotalMinutes:0} min ago" : d.TotalDays < 1 ? $"{d.TotalHours:0} h ago" : $"{d.TotalDays:0} d ago";
        }

        private void Change(SharedSync.HaulList list, SharedSync.HaulItem item, Action<SharedSync.HaulItem> edit)
        {
            edit(item);
            item.UpdatedBy = Me;
            item.Updated = DateTime.UtcNow;
            SharedSync.Instance.Save(list);
            Build();
        }

        /// <summary>Adds tons of a commodity to a list (creating it), adding to what's already there.</summary>
        public static void AddTo(string listName, string key, string name, int tons)
        {
            var sync = SharedSync.Instance;
            var list = sync.Load(listName) ?? new SharedSync.HaulList { Name = listName, CreatedBy = Me };
            var item = list.Items.FirstOrDefault(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase));
            if (item == null || item.Removed)
            {
                if (item != null) list.Items.Remove(item);
                list.Items.Add(new SharedSync.HaulItem { Key = key, Name = name, Need = tons, UpdatedBy = Me });
            }
            else
            {
                item.Need += tons;
                item.UpdatedBy = Me;
                item.Updated = DateTime.UtcNow;
            }

            sync.Save(list);
        }

        public static string Key(string name) => new string((name ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();

        public static Dictionary<string, int> Holdings()
        {
            var have = new Dictionary<string, int>();
            void Add(string name, int n)
            {
                if (string.IsNullOrEmpty(name)) return;
                var k = Key(name);
                have[k] = (have.TryGetValue(k, out var v) ? v : 0) + n;
            }

            lock (LiveJournal.Instance.Sync)
                foreach (var c in LiveJournal.Instance.Cargo) Add(LiveJournal.CommodityName(c.Key), c.Value);
            foreach (var (_, item) in CarrierData.Instance.AllCargo()) Add(item.Name, item.Count);
            foreach (var kv in FrontierApi.Instance.CarrierCargo()) Add(kv.Key, kv.Value);
            return have;
        }
    }

    // ====================================================================== squadron

    /// <summary>Your squadron: name and rank from the journals, the squadron carrier, and members who share their status.</summary>
    public class SquadronPage : Page
    {
        private readonly ContentControl body = new ContentControl();
        private string subtitle = "";
        public override string Title => "Squadron" + (FleetData.Instance.Squadron?.Name is string n ? "  ·  " + n : "");
        public override string Subtitle => subtitle;

        public SquadronPage()
        {
            Content = body;
            Live(Build, f => SharedSync.Instance.Changed += f, f => FleetData.Instance.Changed += f, f => CarrierData.Instance.Changed += f, f => CommanderTracker.Instance.Changed += f);
        }

        private void Build()
        {
            var sq = FleetData.Instance.Squadron;
            var carrier = CarrierData.Instance.Squadron;
            var members = SharedSync.Instance.Members();
            var me = HaulListsPage.Me;
            subtitle = sq == null ? "No squadron in your journals" : $"Your rank: {sq.RankName ?? (sq.Rank >= 0 ? "rank " + sq.Rank : "?")}" + (members.Count > 0 ? $" · {members.Count} member{(members.Count == 1 ? "" : "s")} sharing" : "");
            NotifyHeader();

            Border Tile(string label, string value, string note, IBrush brush) => Card(V(3, Kit.Dim(label, 12), T(value, 22, brush, FontWeight.SemiBold, false), Kit.Dim(note, 11)), 16);
            var docked = carrier == null ? new List<SharedSync.MemberStatus>() : members.Where(m => m.MarketId == carrier.Id).ToList();
            var tiles = Cols("*,*,*,*", 14,
                Tile("Squadron", sq?.Name ?? "—", sq == null ? "join one in game (Squadrons tab)" : "from your journals", Look.Text),
                Tile("Your rank", sq?.RankName ?? "—", sq?.Rank >= 0 ? $"rank {sq.Rank}" : "", Look.AccentText),
                Tile("Members sharing", members.Count.ToString(), SharedSync.Instance.Shared ? "through the shared folder" : "set up sharing below", Look.Purple),
                Tile("On the squadron carrier", carrier == null ? "—" : docked.Count.ToString(), carrier == null ? "no squadron carrier seen" : carrier.Display, Look.Good));
            tiles.Margin = new Thickness(0, 0, 0, 14);

            var left = new StackPanel { Spacing = 14 };
            left.Children.Add(Card(Members(members, carrier, me), 18));
            var right = new StackPanel { Spacing = 14, Width = 400 };
            right.Children.Add(Card(CarrierCard(carrier, docked), 18));
            right.Children.Add(Card(SharedUi.SettingsCard(Build), 18));
            right.Margin = new Thickness(14, 0, 0, 0);
            var grid = new DockPanel();
            DockPanel.SetDock(right, Avalonia.Controls.Dock.Right);
            right.VerticalAlignment = left.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(right);
            grid.Children.Add(left);
            body.Content = Scroll(V(0, tiles, grid));
        }

        private static Control Members(List<SharedSync.MemberStatus> members, CarrierInfo carrier, string me)
        {
            var p = V(8, CardHeader("Members", "Commanders who run ED Toolbox with the same shared folder · locations are copyable for the galaxy map"));
            if (members.Count == 0)
            {
                p.Children.Add(T(SharedSync.Instance.Shared
                    ? "Nobody has shared yet. Members appear here once they pick the same folder in ED Toolbox (with \"Share my location\" on)."
                    : "Set up a shared folder (right) and ask your squadron to do the same: members then show up here with rank, ship, carrier and location.", 12.5, Look.Dim));
                return p;
            }

            foreach (var m in members)
            {
                var onCarrier = carrier != null && m.MarketId == carrier.Id;
                var age = DateTime.UtcNow - m.Updated;
                var online = age < TimeSpan.FromMinutes(15);
                var status = onCarrier ? Good("on the squadron carrier") : online ? Info("online") : Chip(age.TotalHours < 24 ? $"seen {age.TotalHours:0} h ago" : $"seen {age.TotalDays:0} d ago", null, null, 10.5);
                var head = Dock(status, V(0, Hz(8, T("CMDR " + m.Commander, 15, Look.Text, FontWeight.SemiBold, false), m.Commander == me ? AccentChip("you") : null),
                    Kit.Dim(string.Join(" · ", new[] { m.Rank, m.Squadron }.Where(x => !string.IsNullOrEmpty(x))), 11.5)));
                var where = V(2, Kit.Dim("Location", 10.5), m.System != null ? BlueprintCard.SystemLink(m.System) : Kit.Dim("unknown", 12),
                    onCarrier ? T(carrier.Display, 11.5, Look.Good, FontWeight.Medium) : m.Station != null ? T(m.Station, 11.5, Look.Dim, FontWeight.Normal) : null);
                var ship = V(2, Kit.Dim("Ship", 10.5), T(string.IsNullOrEmpty(m.ShipName) ? Pretty(m.Ship) ?? "—" : $"{m.ShipName} ({Pretty(m.Ship)})", 12.5, Look.Text, FontWeight.Medium, false));
                var fc = V(2, Kit.Dim("Own carrier", 10.5), m.Carrier == null ? T("—", 12.5, Look.Faint, FontWeight.Normal, false) :
                    (Control)V(0, T(m.Carrier + (m.CarrierCallsign != null ? $" ({m.CarrierCallsign})" : ""), 12.5, Look.Purple, FontWeight.Medium, false), m.CarrierSystem != null ? BlueprintCard.SystemLink(m.CarrierSystem) : null));
                p.Children.Add(Inset(V(8, head, Cols("*,*,*", 12, where, ship, fc)), 12));
            }

            return p;
        }

        private static string Pretty(string ship)
        {
            if (string.IsNullOrEmpty(ship)) return null;
            return LoadoutImport.ShipName(OutfittingData.Instance, ship) ?? ship;
        }

        private static Control CarrierCard(CarrierInfo carrier, List<SharedSync.MemberStatus> docked)
        {
            var p = V(8, CardHeader("Squadron carrier"));
            if (carrier == null)
            {
                p.Children.Add(T("No squadron carrier in your journals yet. Dock at it (or open its management screen) once and it shows up here and on the Carrier tab.", 12.5, Look.Dim));
                return p;
            }

            p.Children.Add(T(carrier.Display, 16, Look.Purple, FontWeight.SemiBold, false));
            if (carrier.System != null) p.Children.Add(BlueprintCard.SystemLink(carrier.System));
            var btn = Btn("Open on the Carrier tab", () => Shell.Instance?.Go("carrier", "squadron"), BtnKind.Soft);
            btn.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(btn);
            p.Children.Add(Kit.Dim("Docked now", 11));
            if (docked.Count == 0) p.Children.Add(T("Nobody (of the members sharing)", 12.5, Look.Dim));
            foreach (var m in docked) p.Children.Add(T("CMDR " + m.Commander + (string.IsNullOrEmpty(m.ShipName) ? "" : " · " + m.ShipName), 12.5, Look.Good, FontWeight.Medium, false));
            if (CarrierData.Instance.DockedAt(carrier)) p.Children.Add(Good("you're docked here"));
            return p;
        }
    }
}
