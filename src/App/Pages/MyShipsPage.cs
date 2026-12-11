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
        private bool engineeredOnly;
        private string subtitle = "";
        private List<FleetData.ShipEntry> all = new List<FleetData.ShipEntry>();

        public override string Title => "My ships";
        public override string Subtitle => subtitle;

        public MyShipsPage()
        {
            search.TextChanged += (s, e) => FillList();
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
                    Active = s.ShipId == selectedId
                };
                var id = s.ShipId;
                row.Click += () =>
                {
                    selectedId = id;
                    foreach (var c in list.Children.OfType<Tap>()) c.Active = c == row;
                    ShowDetail();
                };
                list.Children.Add(row);
            }
        }

        private void ShowDetail()
        {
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
                p.Children.Add(Card(w, 16));
            }

            var engineered = mods.Count(m => m.Grade > 0);
            var experimentals = mods.Count(m => m.Experimental != null);
            var toggle = new CheckBox { Content = "Engineered only", IsChecked = engineeredOnly, VerticalAlignment = VerticalAlignment.Center };
            toggle.IsCheckedChanged += (o, e) =>
            {
                engineeredOnly = toggle.IsChecked == true;
                ShowDetail();
            };
            var summary = Hz(8, Chip($"{mods.Count} modules", Look.Surface2, Look.Text, 11), Chip($"{engineered} engineered", Look.AccentSoft, Look.AccentText, 11),
                Chip($"{experimentals} experimental{(experimentals == 1 ? "" : "s")}", Look.Surface2, Look.Purple, 11));
            p.Children.Add(Dock(toggle, summary));

            foreach (var g in mods.Where(m => !engineeredOnly || m.Grade > 0).GroupBy(m => m.Group).OrderBy(g => g.Key))
            {
                var c = V(6, CardHeader(GroupName(g.Key), $"{g.Count()} module{(g.Count() == 1 ? "" : "s")} · {g.Count(m => m.Grade > 0)} engineered"));
                foreach (var m in g.OrderBy(m => m.Order)) c.Children.Add(Row(m));
                p.Children.Add(Card(c, 18));
            }

            if (engineeredOnly && engineered == 0) p.Children.Add(Card(Empty("Nothing on this ship is engineered yet.", "◌")));
            return p;
        }

        private static Control Row(Fitted m)
        {
            var name = T(m.Name, 13, Look.Text, FontWeight.SemiBold);
            var left = V(1, Kit.Dim(m.SlotName, 10.5), name);
            if (!m.On) left.Children.Add(T("switched off", 10.5, Look.Warn, FontWeight.Normal, false));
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

            return Inset(Cols("260,*", 14, left, right), 10);
        }

        // ------------------------------------------------------------------ reading the loadout

        private class Mod
        {
            public string Text, Tip;
            public IBrush Brush;
        }

        private class Fitted
        {
            public int Group, Order;
            public string Slot, SlotName, Name, Blueprint, Engineer, Experimental;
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
        private static List<Fitted> Modules(FleetData.ShipEntry s)
        {
            var r = new List<Fitted>();
            if (s.Loadout?["Modules"] is not JArray arr) return r;
            foreach (var t in arr.OfType<JObject>())
            {
                var item = ((string)t["Item"] ?? "").ToLowerInvariant();
                var slot = ((string)t["Slot"] ?? "").ToLowerInvariant();
                if (item.Length == 0 || Cosmetic.Any(c => item.Contains(c) || slot.Contains(c))) continue;
                if (slot is "planetaryapproachsuite" or "vesselvoice" or "datalinkscanner" or "codexscanner" or "discoveryscanner" || slot.StartsWith("shipcockpit") || slot.StartsWith("cargohatch")) continue;
                var def = FleetText.Module(item);
                var f = new Fitted { Slot = slot, Name = def?.DisplayName ?? Armour(item) ?? ((string)t["Item_Localised"] ?? item).ToReadable(), On = (bool?)t["On"] ?? true };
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

                r.Add(f);
            }

            return r;
        }
    }
}
