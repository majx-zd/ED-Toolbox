using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Models.Utils;
using EDEngineer.Outfitting.Engine;
using Newtonsoft.Json.Linq;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Outfitting → My ships: every ship you own on the left; click one to see each installed module per slot with its
    /// engineering (blueprint, grade, quality, engineer), experimental effect and the stat changes, from the ship's last
    /// journal Loadout.
    /// </summary>
    public class MyShipsPage : Page
    {
        private readonly StackPanel list = new StackPanel { Spacing = 4 };
        private readonly ContentControl detail = new ContentControl();
        private readonly TextBox search = Input("Find a ship…");
        private long selectedId = -1;
        private bool allShips, filling;

        // module filters (kept while you switch ships)
        private readonly TextBox moduleSearch = Input("Search modules, blueprints, engineers…", null, 300);
        private readonly ComboBox scopeBox = Combo(150), typeBox = Combo(190), slotBox = Combo(170), sizeBox = Combo(130), gradeBox = Combo(150), expBox = Combo(200);
        private Control filterBar;
        private readonly Dictionary<long, (DateTime when, List<Fitted> mods)> cache = new Dictionary<long, (DateTime, List<Fitted>)>();
        private string subtitle = "";
        private List<FleetData.ShipEntry> all = new List<FleetData.ShipEntry>();

        public override string Title => "My ships";
        public override string Subtitle => subtitle;

        public MyShipsPage()
        {
            search.TextChanged += (s, e) => FillList();
            filterBar = FilterBar();
            var left = Card(new DockPanel
            {
                Children =
                {
                    Top(V(10, H("Your ships"), search), new Thickness(0, 0, 0, 10)),
                    Scroll(list)
                }
            }, 14);
            left.Width = 300;
            left.VerticalAlignment = VerticalAlignment.Stretch;
            var root = new DockPanel();
            DockPanel.SetDock(left, Avalonia.Controls.Dock.Left);
            left.Margin = new Thickness(0, 0, 16, 0);
            root.Children.Add(left);
            detail.Margin = new Thickness(0, 0, 14, 0);
            root.Children.Add(Scroll(detail));
            Content = root;
            Live(Refresh, f => FleetData.Instance.Changed += f, f => CommanderTracker.Instance.Changed += f);
        }

        private static Control Top(Control c, Thickness margin)
        {
            c.Margin = margin;
            DockPanel.SetDock(c, Avalonia.Controls.Dock.Top);
            return c;
        }

        private new void Refresh()
        {
            all = FleetData.Instance.Ships();
            cache.Clear();
            var known = all.Count(s => s.Loadout != null);
            subtitle = all.Count == 0 ? "Open the shipyard at any station in game once: the journal then lists your ships" :
                $"{all.Count} ships · {known} with a known build · click a ship for its modules and engineering";
            NotifyHeader();
            if (all.All(s => s.ShipId != selectedId)) selectedId = (all.FirstOrDefault(s => s.Current) ?? all.FirstOrDefault(s => s.Loadout != null) ?? all.FirstOrDefault())?.ShipId ?? -1;
            FillList();
            ShowDetail();
        }

        private void FillList()
        {
            list.Children.Clear();
            if (all.Count == 0)
            {
                list.Children.Add(Kit.Dim("No ships in your journals yet. In game, open the shipyard at any station once.", 12));
                return;
            }

            var q = (search.Text ?? "").Trim();
            foreach (var s in all)
            {
                var type = HangarPage.ShipType(s);
                if (q.Length > 0 && !(s.DisplayName + " " + type + " " + s.Ident + " " + s.System).Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                var eng = Modules(s).Count(m => m.Grade > 0);
                var sub = type + (string.IsNullOrEmpty(s.Ident) ? "" : " · " + s.Ident.ToUpperInvariant());
                var where = s.Current ? T("Flying now", 11, Look.Good, FontWeight.Normal, false) :
                    s.InTransit ? T("In transit", 11, Look.Warn, FontWeight.Normal, false) :
                    Kit.Dim(s.System != null ? s.System + (s.Station != null ? " · " + s.Station : "") : "location unknown", 11);
                where.TextTrimming = TextTrimming.CharacterEllipsis;
                var name = T(s.DisplayName, 13.5, Look.Text, FontWeight.SemiBold, false);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var right = s.Loadout == null ? Chip("no build", Look.Surface2, Look.Dim, 10) : eng > 0 ? Chip($"{eng} eng", Look.AccentSoft, Look.AccentText, 10) : null;
                if (right != null) right.VerticalAlignment = VerticalAlignment.Center;
                var row = new Tap
                {
                    Child = Dock(right, V(1, name, Kit.Dim(sub, 11), where)),
                    Padding = new Thickness(10, 8),
                    CornerRadius = new CornerRadius(10),
                    ActiveBrush = Look.AccentSoft,
                    Tag = s.ShipId,
                    Active = !allShips && s.ShipId == selectedId
                };
                var id = s.ShipId;
                row.Click += () =>
                {
                    selectedId = id;
                    if (allShips)
                    {
                        allShips = false;
                        filling = true;
                        scopeBox.SelectedIndex = 0;
                        filling = false;
                    }

                    foreach (var c in list.Children.OfType<Tap>()) c.Active = c == row;
                    ShowDetail();
                };
                list.Children.Add(row);
            }
        }

        private void ShowDetail()
        {
            Detach(filterBar);
            if (allShips)
            {
                detail.Content = AllShips();
                return;
            }

            var s = all.FirstOrDefault(x => x.ShipId == selectedId);
            detail.Content = s == null ? Card(Empty("Pick a ship on the left.", "⛴")) : Detail(s);
        }

        // ------------------------------------------------------------------ detail

        private Control Detail(FleetData.ShipEntry s)
        {
            var p = new StackPanel { Spacing = 14 };
            var title = Title(s.DisplayName);
            title.FontSize = 30;
            var where = s.Current ? (Control)T("Flying now" + (CommanderTracker.Instance.System is string sys ? " · " + sys : ""), 12.5, Look.Good) :
                s.System != null ? BlueprintCard.SystemLink(s.System, s.Station) : Kit.Dim("location unknown", 12);
            var build = HangarPage.Build(s, out _);
            var buttons = Hz(8,
                build == null ? null : Btn("Open in planner", () => (Shell.Instance?.Go("outfitting", "ships") as OutfittingPage)?.ShowBuild(HangarPage.Build(s, out _)), BtnKind.Primary, "Edit this build in the Ships planner"),
                Btn("Full stats", () => ShipWindow.Open(s), BtnKind.Soft, "Open the ship's stats, cargo and modules in its own window"));
            buttons.VerticalAlignment = VerticalAlignment.Top;
            p.Children.Add(Dock(buttons, V(4, title,
                Kit.Dim(HangarPage.ShipType(s) + (string.IsNullOrEmpty(s.Ident) ? "" : " · " + s.Ident.ToUpperInvariant()) + (s.Value > 0 ? $" · {s.Value:N0} cr" : "") +
                        (s.Loadout != null ? $" · build as of {s.LoadoutTime.ToLocalTime():d MMM yyyy}" : ""), 12.5), where)));

            var mods = Modules(s);
            if (mods.Count == 0)
            {
                p.Children.Add(Card(Empty("This ship's modules aren't in your journals yet: switch to it once (or fly it) with Elite running and it shows up here.", "⛴")));
                return p;
            }

            if (build != null)
            {
                var st = ShipStats.Compute(build);
                var w = new WrapPanel();
                void Stat(string k, string v)
                {
                    var c = V(0, Kit.Dim(k, 10.5), T(v, 15, Look.AccentText, FontWeight.SemiBold, false));
                    c.Margin = new Thickness(0, 0, 22, 4);
                    w.Children.Add(c);
                }

                Stat("Jump", $"{st.JumpLaden:0.0} ly");
                Stat("Cargo", $"{st.CargoCapacity:0} t");
                Stat("Shields", $"{st.ShieldStrength:0} MJ");
                Stat("Armour", $"{st.Armour:0}");
                if (st.WeaponsDps > 0) Stat("DPS", $"{st.WeaponsDps:0}");
                Stat("Speed", $"{st.Speed:0}/{st.Boost:0}");
                Stat("Power", $"{st.PowerDeployed:0.#} / {st.PowerGenerated:0.#} MW");
                p.Children.Add(Card(w, 16));
            }

            FillFilters(mods);
            p.Children.Add(filterBar);
            var shown = mods.Where(Matches).ToList();
            p.Children.Add(Summary(mods, shown));
            foreach (var g in shown.GroupBy(m => m.Group).OrderBy(g => g.Key))
            {
                var c = V(6, CardHeader(GroupName(g.Key), $"{g.Count()} module{(g.Count() == 1 ? "" : "s")} · {g.Count(m => m.Grade > 0)} engineered"));
                foreach (var m in g.OrderBy(m => m.Order)) c.Children.Add(Row(m, false));
                p.Children.Add(Card(c, 18));
            }

            if (shown.Count == 0) p.Children.Add(Card(Empty("No module on this ship matches these filters.", "◌")));
            return p;
        }

        /// <summary>All ships' modules through the filters: "which of my ships have a G5 dirty drive?"</summary>
        private Control AllShips()
        {
            var p = new StackPanel { Spacing = 14 };
            var title = Title("All ships");
            title.FontSize = 30;
            p.Children.Add(V(4, title, Kit.Dim("Modules on every ship with a known build. Pick filters to find a module, blueprint or experimental across your fleet.", 12.5)));
            var mods = all.SelectMany(Modules).ToList();
            FillFilters(mods);
            p.Children.Add(filterBar);
            var shown = mods.Where(Matches).ToList();
            p.Children.Add(Summary(mods, shown));
            foreach (var g in shown.GroupBy(m => m.ShipId))
            {
                var ship = all.First(x => x.ShipId == g.Key);
                var open = Btn("Show ship", () =>
                {
                    allShips = false;
                    selectedId = ship.ShipId;
                    filling = true;
                    scopeBox.SelectedIndex = 0;
                    filling = false;
                    FillList();
                    ShowDetail();
                }, BtnKind.Soft);
                var c = V(6, CardHeader(ship.DisplayName, HangarPage.ShipType(ship) + $" · {g.Count()} matching module{(g.Count() == 1 ? "" : "s")}", open));
                foreach (var m in g.OrderBy(m => m.Group).ThenBy(m => m.Order)) c.Children.Add(Row(m, false));
                p.Children.Add(Card(c, 18));
            }

            if (shown.Count == 0) p.Children.Add(Card(Empty(mods.Count == 0 ? "No ship builds in your journals yet." : "No module on any ship matches these filters.", "◌")));
            return p;
        }

        private static Control Summary(List<Fitted> mods, List<Fitted> shown)
        {
            var engineered = shown.Count(m => m.Grade > 0);
            var experimentals = shown.Count(m => m.Experimental != null);
            return Hz(8, Chip(shown.Count == mods.Count ? $"{mods.Count} modules" : $"{shown.Count} of {mods.Count} modules", Look.Surface2, Look.Text, 11),
                Chip($"{engineered} engineered", Look.AccentSoft, Look.AccentText, 11),
                Chip($"{experimentals} experimental{(experimentals == 1 ? "" : "s")}", Look.Surface2, Look.Purple, 11));
        }

        // ------------------------------------------------------------------ filters

        private const string Any = "Any";

        private static ComboBox Combo(double width) => new ComboBox { Width = width, MaxDropDownHeight = 420, VerticalAlignment = VerticalAlignment.Center };

        private static string Pick(ComboBox c) => c.SelectedItem as string ?? Any;

        private Control FilterBar()
        {
            scopeBox.ItemsSource = new List<string> { "This ship", "All ships" };
            scopeBox.SelectedIndex = 0;
            scopeBox.SelectionChanged += (o, e) =>
            {
                if (filling) return;
                allShips = scopeBox.SelectedIndex == 1;
                foreach (var c in list.Children.OfType<Tap>()) c.Active = !allShips && c.Tag is long id && id == selectedId;
                ShowDetail();
            };
            foreach (var c in new[] { typeBox, slotBox, sizeBox, gradeBox, expBox })
                c.SelectionChanged += (o, e) =>
                {
                    if (!filling) ShowDetail();
                };
            moduleSearch.TextChanged += (o, e) =>
            {
                if (!filling) ShowDetail();
            };
            var clear = Btn("Clear", () =>
            {
                filling = true;
                moduleSearch.Text = "";
                foreach (var c in new[] { typeBox, slotBox, sizeBox, gradeBox, expBox }) c.SelectedItem = Any;
                filling = false;
                ShowDetail();
            }, BtnKind.Soft, "Clear all module filters");
            var w = new WrapPanel();
            void Add(string label, Control c)
            {
                var box = V(3, Kit.Dim(label, 10.5), c);
                box.Margin = new Thickness(0, 0, 12, 8);
                w.Children.Add(box);
            }

            Add("Show", scopeBox);
            Add("Search", moduleSearch);
            Add("Module type", typeBox);
            Add("Slot", slotBox);
            Add("Size", sizeBox);
            Add("Grade", gradeBox);
            Add("Experimental", expBox);
            clear.VerticalAlignment = VerticalAlignment.Bottom;
            clear.Margin = new Thickness(0, 0, 0, 8);
            w.Children.Add(clear);
            return Card(w, 14);
        }

        /// <summary>Fills the drop-downs with what the ship (or fleet) has, keeping the current picks.</summary>
        private void FillFilters(List<Fitted> mods)
        {
            filling = true;
            void Set(ComboBox c, IEnumerable<string> items)
            {
                var keep = Pick(c);
                var l = new List<string> { Any };
                l.AddRange(items.Where(x => !string.IsNullOrEmpty(x)).Distinct());
                if (!l.Contains(keep)) l.Add(keep);
                c.ItemsSource = l;
                c.SelectedItem = keep;
            }

            Set(typeBox, mods.Select(m => m.Type).OrderBy(x => x));
            Set(slotBox, mods.Select(m => m.Group).Distinct().OrderBy(g => g).Select(GroupName));
            Set(sizeBox, mods.OrderBy(m => m.Group).ThenByDescending(m => m.Size).Select(m => m.SizeText));
            Set(gradeBox, new[] { "Engineered", "Not engineered" }.Concat(mods.Where(m => m.Grade > 0).Select(m => m.Grade).Distinct().OrderByDescending(g => g).Select(g => $"Grade {g}")));
            Set(expBox, new[] { "Has experimental", "No experimental" }.Concat(mods.Where(m => m.Experimental != null).Select(m => m.Experimental).OrderBy(x => x)));
            filling = false;
        }

        private bool Matches(Fitted m)
        {
            var q = (moduleSearch.Text ?? "").Trim();
            if (q.Length > 0 && !string.Join(" ", m.Name, m.Type, m.SlotName, m.Blueprint, m.Engineer, m.Experimental, m.ShipName).Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
            var type = Pick(typeBox);
            if (type != Any && m.Type != type) return false;
            var slot = Pick(slotBox);
            if (slot != Any && GroupName(m.Group) != slot) return false;
            var size = Pick(sizeBox);
            if (size != Any && m.SizeText != size) return false;
            var grade = Pick(gradeBox);
            if (grade == "Engineered" && m.Grade == 0 || grade == "Not engineered" && m.Grade > 0) return false;
            if (grade.StartsWith("Grade ") && $"Grade {m.Grade}" != grade) return false;
            var exp = Pick(expBox);
            if (exp == "Has experimental" && m.Experimental == null || exp == "No experimental" && m.Experimental != null) return false;
            if (exp != Any && exp != "Has experimental" && exp != "No experimental" && m.Experimental != exp) return false;
            return true;
        }

        // ------------------------------------------------------------------ one module

        private static Control Row(Fitted m, bool showShip)
        {
            var name = T(m.Name, 13, Look.Text, FontWeight.SemiBold);
            var left = V(1, Kit.Dim(m.SlotName + (m.Group == 2 && m.SizeText != null ? " · " + m.SizeText : ""), 10.5), name);
            if (showShip) left.Children.Insert(0, T(m.ShipName, 10.5, Look.AccentText, FontWeight.SemiBold, false));
            if (!m.On) left.Children.Add(T("switched off", 10.5, Look.Warn, FontWeight.Normal, false));

            var values = new WrapPanel();
            foreach (var (k, v) in m.Values)
            {
                var c = V(0, Kit.Dim(k, 10), T(v, 12.5, Look.Text, FontWeight.SemiBold, false));
                c.Margin = new Thickness(0, 0, 16, 4);
                values.Children.Add(c);
            }

            var right = V(4);
            if (m.Grade > 0)
            {
                var head = new WrapPanel();
                void Add(Control x)
                {
                    if (x == null) return;
                    x.Margin = new Thickness(0, 0, 8, 2);
                    x.VerticalAlignment = VerticalAlignment.Center;
                    head.Children.Add(x);
                }

                Add(Chip($"G{m.Grade}" + (m.Quality > 0 && m.Quality < 1 ? $" · {m.Quality * 100:0}%" : ""), Look.Surface2, EngineeringPage.GradeBrush(m.Grade), 11));
                Add(T(m.Blueprint, 12.5, Look.AccentText, FontWeight.SemiBold, false));
                if (m.Engineer != null) Add(Kit.Dim("by " + m.Engineer, 11));
                right.Children.Add(head);
                if (m.Experimental != null) right.Children.Add(new Border { Child = Chip("★ " + m.Experimental, Look.Surface2, Look.Purple, 11.5), HorizontalAlignment = HorizontalAlignment.Left });
                var mods = new WrapPanel();
                foreach (var x in m.Modifiers)
                {
                    var t = T(x.Text, 11, x.Brush, FontWeight.Normal, false);
                    t.Margin = new Thickness(0, 0, 12, 2);
                    if (x.Tip != null) ToolTip.SetTip(t, x.Tip);
                    mods.Children.Add(t);
                }

                if (mods.Children.Count > 0) right.Children.Add(mods);
            }
            else right.Children.Add(Kit.Dim("not engineered", 11));

            return Inset(Cols("230,1*,1.25*", 14, left, values, right), 10);
        }

        // ------------------------------------------------------------------ reading the loadout

        private class Mod
        {
            public string Text, Tip;
            public IBrush Brush;
        }

        private class Fitted
        {
            public int Group, Order, Size;
            public long ShipId;
            public string Slot, SlotName, Name, Blueprint, Engineer, Experimental, ShipName, Type, SizeText;
            public List<(string label, string value)> Values = new List<(string, string)>();
            public int Grade;
            public double Quality;
            public bool On = true;
            public List<Mod> Modifiers = new List<Mod>();
        }

        private static string GroupName(int g) => g switch
        {
            0 => "Hardpoints",
            1 => "Utility mounts",
            2 => "Core internals",
            3 => "Optional internals",
            _ => "Other"
        };

        private static string Pretty(string label) => label.ToLowerInvariant() switch
        {
            "defence modifier shield multiplier" => "Shield boost",
            "defence modifier health addition" => "Hull boost",
            "shield gen strength" => "Shield strength",
            "shield gen regen rate" => "Shield regen",
            "fsd optimal mass" => "Optimal mass",
            "engine optimal speed" => "Speed",
            _ => label
        };

        /// <summary>"krait_mkii_armour_grade3" → "Military Grade Composite".</summary>
        private static string Armour(string item)
        {
            if (!item.Contains("_armour_")) return null;
            var g = item.Substring(item.LastIndexOf('_') + 1);
            return g switch
            {
                "grade1" => "Lightweight Alloy",
                "grade2" => "Reinforced Alloy",
                "grade3" => "Military Grade Composite",
                "mirrored" => "Mirrored Surface Composite",
                "reactive" => "Reactive Surface Composite",
                _ => null
            };
        }

        private static readonly string[] Cosmetic = { "paintjob", "decal", "nameplate", "voicepack", "bobble", "weaponcustomisation", "enginecustomisation", "shipkit", "string_lights", "cockpit" };

        private static readonly string[] CoreOrder = { "armour", "powerplant", "mainengines", "frameshiftdrive", "lifesupport", "powerdistributor", "radar", "fueltank" };

        /// <summary>The modules of a ship's last Loadout with their engineering, cosmetics left out.</summary>
        private List<Fitted> Modules(FleetData.ShipEntry s)
        {
            if (cache.TryGetValue(s.ShipId, out var c) && c.when == s.LoadoutTime) return c.mods;
            var r = Read(s);
            cache[s.ShipId] = (s.LoadoutTime, r);
            return r;
        }

        private static List<Fitted> Read(FleetData.ShipEntry s)
        {
            var r = new List<Fitted>();
            if (s.Loadout?["Modules"] is not JArray arr) return r;
            var data = OutfittingData.Instance;
            var build = HangarPage.Build(s, out _);
            var ship = build?.Ship;
            ShipStats st = null;
            try
            {
                if (build != null) st = ShipStats.Compute(build);
            }
            catch
            {
                // stats are only for a few headline values
            }
            foreach (var t in arr.OfType<JObject>())
            {
                var item = ((string)t["Item"] ?? "").ToLowerInvariant();
                var slot = ((string)t["Slot"] ?? "").ToLowerInvariant();
                if (item.Length == 0 || Cosmetic.Any(c => item.Contains(c) || slot.Contains(c))) continue;
                if (slot is "planetaryapproachsuite" or "vesselvoice" or "datalinkscanner" or "codexscanner" or "discoveryscanner" || slot.StartsWith("shipcockpit") || slot.StartsWith("cargohatch")) continue;
                var def = FleetText.Module(item);
                if (def == null && slot == "armour" && ship != null)
                {
                    var index = item.Contains("grade1") ? 0 : item.Contains("grade2") ? 1 : item.Contains("grade3") ? 2 : item.Contains("mirrored") ? 3 : item.Contains("reactive") ? 4 : -1;
                    if (index >= 0 && index < ship.Bulkheads.Count) def = ship.Bulkheads[index];
                }

                var f = new Fitted { ShipId = s.ShipId, ShipName = s.DisplayName, Slot = slot, Name = def?.DisplayName ?? Armour(item) ?? ((string)t["Item_Localised"] ?? item).ToReadable(), On = (bool?)t["On"] ?? true };
                if (slot.Contains("hardpoint"))
                {
                    var tiny = slot.StartsWith("tiny");
                    f.Group = tiny ? 1 : 0;
                    var m = Regex.Match(slot, @"^(tiny|small|medium|large|huge)hardpoint(\d+)$");
                    var sizeOrder = Array.IndexOf(new[] { "huge", "large", "medium", "small", "tiny" }, m.Success ? m.Groups[1].Value : "");
                    var n = m.Success ? int.Parse(m.Groups[2].Value) : 0;
                    f.Order = sizeOrder * 100 + n;
                    f.SlotName = tiny ? $"Utility {n}" : m.Success ? $"{CultureInfo.InvariantCulture.TextInfo.ToTitleCase(m.Groups[1].Value)} hardpoint {n}" : slot;
                }
                else if (slot.StartsWith("slot"))
                {
                    f.Group = 3;
                    var m = Regex.Match(slot, @"^slot(\d+)_size(\d+)$");
                    f.Order = m.Success ? int.Parse(m.Groups[1].Value) : 99;
                    f.SlotName = m.Success ? $"Slot {int.Parse(m.Groups[1].Value)} · size {m.Groups[2].Value}" : slot;
                    if (slot.Contains("military")) f.SlotName += " · military";
                }
                else if (Array.IndexOf(CoreOrder, slot) >= 0)
                {
                    f.Group = 2;
                    f.Order = Array.IndexOf(CoreOrder, slot);
                    f.SlotName = slot switch
                    {
                        "armour" => "Bulkheads",
                        "powerplant" => "Power plant",
                        "mainengines" => "Thrusters",
                        "frameshiftdrive" => "Frame shift drive",
                        "lifesupport" => "Life support",
                        "powerdistributor" => "Power distributor",
                        "radar" => "Sensors",
                        "fueltank" => "Fuel tank",
                        _ => slot
                    };
                }
                else
                {
                    f.Group = 4;
                    f.SlotName = slot.ToReadable();
                }

                if (t["Engineering"] is JObject e && e.Count > 0)
                {
                    f.Grade = (int?)e["Level"] ?? 0;
                    f.Quality = (double?)e["Quality"] ?? 0;
                    f.Engineer = (string)e["Engineer"];
                    var bp = FleetText.Blueprint((string)e["BlueprintName"]);
                    f.Blueprint = bp == null ? "Engineered" : bp.Contains(" · ") ? bp.Substring(bp.IndexOf(" · ", StringComparison.Ordinal) + 3) : bp;
                    var x = (string)e["ExperimentalEffect_Localised"];
                    if (string.IsNullOrEmpty(x) && (string)e["ExperimentalEffect"] is string raw && raw.Length > 0)
                        x = Regex.Replace(raw.Replace("special_", ""), "_", " ").Trim();
                    f.Experimental = string.IsNullOrEmpty(x) ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(x);
                    if (e["Modifiers"] is JArray ms)
                        foreach (var mm in ms.OfType<JObject>())
                        {
                            var label = Regex.Replace(Regex.Replace((string)mm["Label"] ?? "", "(?<=[a-z0-9])([A-Z])", " $1"), "(?<=[A-Z])([A-Z][a-z])", " $1").Replace("_", " ").Trim();
                            if (mm["Value"]?.Type is JTokenType.Float or JTokenType.Integer && mm["OriginalValue"] != null)
                            {
                                var v = (double)mm["Value"];
                                var o = (double)mm["OriginalValue"];
                                var lessIsGood = (int?)mm["LessIsGood"] == 1;
                                if (o == 0 || Math.Abs(v - o) < 1e-9) continue;
                                var good = lessIsGood ? v < o : v > o;
                                // resistances and shield boost are already percentages: show the points they moved
                                var points = label.Contains("Resistance") || label.Contains("Multiplier");
                                var ch = points ? v - o : (v - o) / Math.Abs(o) * 100;
                                f.Modifiers.Add(new Mod
                                {
                                    Text = $"{Pretty(label)} {(ch > 0 ? "+" : "")}{ch:0.#}{(points ? " pts" : "%")}",
                                    Tip = $"{label}: {o.ToString("0.###", CultureInfo.InvariantCulture)} → {v.ToString("0.###", CultureInfo.InvariantCulture)}",
                                    Brush = good ? Look.Good : Look.Bad
                                });
                            }
                            else if (((string)mm["ValueStr_Localised"] ?? (string)mm["ValueStr"]) is string vs && vs.Length > 0)
                                f.Modifiers.Add(new Mod { Text = $"{label}: {vs}", Brush = Look.Dim });
                        }
                }

                f.Type = slot == "armour" ? "Bulkheads" : def?.GroupDef?.Name ?? def?.Group ?? f.Name;
                f.Size = def != null && def.Category != "utility" && def.Category != "armour" ? def.Class : FleetText.Size(item, def);
                f.SizeText = f.Group == 1 ? "Utility" : f.Group == 0 ? new[] { "", "Small", "Medium", "Large", "Huge" }[Math.Max(0, Math.Min(4, f.Size))] :
                    slot == "armour" ? null : f.Size > 0 ? $"Size {f.Size}" : null;
                if (def != null)
                {
                    try
                    {
                        var mount = LoadoutImport.MountFor(data, def, (string)t["Engineering"]?["BlueprintName"], f.Grade > 0 ? f.Grade : null, f.Grade > 0 ? f.Quality : 1,
                            f.Experimental);
                        f.Values = Values(data, mount, ship, st, (bool?)t["On"] ?? true, Actual(t["Engineering"] as JObject));
                    }
                    catch
                    {
                        // a module the data doesn't fully describe: no values
                    }
                }

                r.Add(f);
            }

            return r;
        }

        // journal modifier label -> (outfitting attribute, factor to the outfitting unit)
        private static readonly Dictionary<string, (string attr, double factor)> JournalAttr = new Dictionary<string, (string, double)>(StringComparer.OrdinalIgnoreCase)
        {
            ["PowerCapacity"] = ("pgen", 1), ["HeatEfficiency"] = ("eff", 1), ["Mass"] = ("mass", 1), ["Integrity"] = ("integrity", 1), ["PowerDraw"] = ("power", 1),
            ["DefenceModifierShieldMultiplier"] = ("shieldboost", 0.01), ["DefenceModifierHealthMultiplier"] = ("hullboost", 0.01),
            ["DefenceModifierHealthAddition"] = ("hullreinforcement", 1), ["KineticResistance"] = ("kinres", 0.01), ["ThermicResistance"] = ("thermres", 0.01),
            ["ExplosiveResistance"] = ("explres", 0.01), ["DamagePerSecond"] = ("dps", 1), ["Damage"] = ("damage", 1), ["MaximumRange"] = ("range", 1),
            ["ThermalLoad"] = ("thermload", 1), ["DistributorDraw"] = ("distdraw", 1), ["ArmourPenetration"] = ("piercing", 1), ["FSDOptimalMass"] = ("optmass", 1),
            ["MaxFuelPerJump"] = ("maxfuel", 1), ["EngineOptimalMass"] = ("optmass", 1), ["EngineMaximalMass"] = ("maxmass", 1), ["ShieldGenStrength"] = ("optmul", 0.01),
            ["RegenRate"] = ("regen", 1), ["BrokenRegenRate"] = ("brokenregen", 1), ["WeaponsCapacity"] = ("wepcap", 1), ["WeaponsRecharge"] = ("weprate", 1),
            ["SystemsCapacity"] = ("syscap", 1), ["SystemsRecharge"] = ("sysrate", 1), ["EnginesCapacity"] = ("engcap", 1), ["EnginesRecharge"] = ("engrate", 1),
            ["ShieldBankReinforcement"] = ("shieldreinforcement", 1), ["ModuleDefenceAbsorption"] = ("protection", 0.01)
        };

        private static Dictionary<string, double> Actual(JObject e)
        {
            var r = new Dictionary<string, double>();
            if (e?["Modifiers"] is not JArray ms) return r;
            foreach (var mm in ms.OfType<JObject>())
                if (JournalAttr.TryGetValue((string)mm["Label"] ?? "", out var a) && mm["Value"]?.Type is JTokenType.Float or JTokenType.Integer)
                    r[a.attr] = (double)mm["Value"] * a.factor;
            return r;
        }

        /// <summary>The figures that matter for a module, with its engineering (grade, roll, experimental) applied.</summary>
        private static List<(string, string)> Values(OutfittingData data, Mount mount, ShipDef ship, ShipStats st, bool on, Dictionary<string, double> actual)
        {
            var m = mount.Module;
            // the journal's own engineered values win; the rest is worked out from the blueprint at its roll
            double V(string a) => actual.TryGetValue(a, out var x) ? x : Engineering.Value(data, mount, a);
            string Pct(double v) => $"{v * 100:0.#}%";
            var r = new List<(string, string)>();
            void Add(string k, string v) => r.Add((k, v));
            void Res()
            {
                if (Math.Abs(V("kinres")) + Math.Abs(V("thermres")) + Math.Abs(V("explres")) > 0.0001) Add("Resist K / T / E", $"{V("kinres") * 100:0} / {V("thermres") * 100:0} / {V("explres") * 100:0}%");
            }

            if (m.Category == "hardpoint" && m.Has("damage"))
            {
                var fireint = m.Has("fireint") ? V("fireint") : 0;
                var dps = fireint > 0 ? V("damage") / fireint * Math.Max(1, m.Has("roundspershot") ? V("roundspershot") : 1) : V("damage");
                Add("DPS", $"{(actual.TryGetValue("dps", out var jd) ? jd : dps):0.#}");
                Add("Damage", $"{V("damage"):0.##}");
                if (m.Has("range")) Add("Range", $"{V("range"):0} m");
                if (m.Has("thermload")) Add("Heat", $"{V("thermload"):0.##}");
                if (m.Has("distdraw")) Add("Distributor", $"{V("distdraw"):0.##} MW/s");
                if (m.Has("piercing")) Add("Piercing", $"{V("piercing"):0}");
            }
            else
                switch (m.Group)
                {
                    case "bh":
                    {
                        var hb = V("hullboost");
                        if (ship != null) Add("Armour", $"{ship.BaseArmour * (1 + hb):0}");
                        Add("Hull boost", "+" + Pct(hb));
                        Res();
                        break;
                    }
                    case "pp":
                        Add("Power production", $"{V("pgen"):0.##} MW");
                        if (st != null && st.PowerGenerated > 0) Add("In use", $"{st.PowerDeployed / st.PowerGenerated * 100:0}%");
                        Add("Heat efficiency", $"{V("eff"):0.##}");
                        break;
                    case "t":
                        if (st != null) Add("Speed / boost", $"{st.Speed:0} / {st.Boost:0} m/s");
                        Add("Optimal mass", $"{V("optmass"):0} t");
                        Add("Max mass", $"{V("maxmass"):0} t");
                        break;
                    case "fsd":
                        if (st != null) Add("Jump", $"{st.JumpLaden:0.##} ly (max {st.JumpMax:0.##})");
                        Add("Optimal mass", $"{V("optmass"):0} t");
                        Add("Max fuel / jump", $"{V("maxfuel"):0.##} t");
                        break;
                    case "pd":
                        Add("WEP", $"{V("wepcap"):0} MJ · {V("weprate"):0.##}/s");
                        Add("SYS", $"{V("syscap"):0} MJ · {V("sysrate"):0.##}/s");
                        Add("ENG", $"{V("engcap"):0} MJ · {V("engrate"):0.##}/s");
                        break;
                    case "sg": case "bsg": case "psg":
                        if (st != null && on) Add("Shields", $"{st.ShieldStrength:0} MJ");
                        Add("Optimal mul.", $"×{V("optmul"):0.##}");
                        Add("Regen", $"{V("regen"):0.##} MJ/s");
                        Res();
                        break;
                    case "sb":
                        Add("Shield boost", "+" + Pct(V("shieldboost")));
                        Res();
                        break;
                    case "hr":
                        Add("Armour", $"+{V("hullreinforcement"):0}");
                        Res();
                        break;
                    case "mrp": case "gmrp":
                        Add("Integrity", $"{V("integrity"):0}");
                        Add("Protection", Pct(V("protection")));
                        break;
                    case "scb":
                        Add("Shield per cell", $"{V("shieldreinforcement"):0} MJ");
                        Add("Cells", $"{V("ammo"):0}");
                        break;
                    case "cr": case "crl":
                        Add("Cargo", $"{V("cargo"):0} t");
                        break;
                    case "ft":
                        Add("Fuel", $"{V("fuel"):0} t");
                        break;
                    case "ls":
                        Add("Oxygen", $"{V("time"):0} s");
                        break;
                    case "s":
                        Add("Range", $"{V("range"):0.##} km");
                        break;
                    case "fs":
                        Add("Scoop rate", $"{V("rate"):0} kg/s");
                        break;
                    case "gfsb": case "fsdbooster":
                        Add("Jump boost", $"+{V("jumpboost"):0.##} ly");
                        break;
                    default:
                        if (m.Has("range")) Add("Range", $"{V("range"):0.##}");
                        break;
                }

            if (m.Has("mass") && V("mass") > 0) Add("Mass", $"{V("mass"):0.##} t");
            if (m.Has("power") && V("power") > 0) Add("Power draw", $"{V("power"):0.##} MW");
            if (m.Has("integrity") && m.Group != "mrp" && m.Group != "gmrp") Add("Integrity", $"{V("integrity"):0}");
            return r;
        }
    }
}
