using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using EDEngineer.Models;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>
    /// Hover card for a blueprint: effects, every ingredient with what you have and where to get it, and the
    /// engineers who craft it. System names open the galaxy map; the copy buttons copy them for the in-game map.
    /// </summary>
    public static class BlueprintCard
    {
        /// <summary>Opens the card after a short hover; it stays while the pointer is over the row or the card.</summary>
        public static void Attach(Control row, Func<Control> build, PlacementMode placement = PlacementMode.Pointer)
        {
            DispatcherTimer timer = null;
            Flyout open = null;
            row.PointerEntered += (s, e) =>
            {
                timer?.Stop();
                timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
                timer.Tick += (s2, e2) =>
                {
                    timer.Stop();
                    if (open != null && open.IsOpen) return;
                    if (TopLevel.GetTopLevel(row) == null) return; // the list was refreshed meanwhile
                    open = new Flyout
                    {
                        Content = build(),
                        Placement = placement,
                        ShowMode = FlyoutShowMode.TransientWithDismissOnPointerMoveAway,
                    };
                    open.ShowAt(row, placement == PlacementMode.Pointer);
                };
                timer.Start();
            };
            row.PointerExited += (s, e) => timer?.Stop();
        }

        private static double[] Here()
        {
            try
            {
                lock (LiveJournal.Instance.Sync) return LiveJournal.Instance.System?.StarPos;
            }
            catch
            {
                return null;
            }
        }

        private static string Ly(string system)
        {
            var here = Here();
            var there = Edsm.CachedCoordinates(system);
            var d = here != null && there != null ? LocationsData.Distance(here, there) : null;
            return d.HasValue ? $"{d.Value:N0} ly" : null;
        }

        /// <summary>A system name that opens the galaxy map, plus a copy button.</summary>
        public static Control SystemLink(string system, string detail = null)
        {
            var name = T(system, 12.5, Look.AccentText, FontWeight.SemiBold, false);
            var link = new Tap { Child = name, Padding = new Thickness(4, 1), CornerRadius = new CornerRadius(6) };
            ToolTip.SetTip(link, "Show on the galaxy map");
            link.Click += () => Shell.Instance?.Open<GalaxyPage>("galaxy")?.ShowSearch(system);
            var copy = new Tap { Child = T("⧉", 12, Look.Dim, FontWeight.Normal, false), Padding = new Thickness(5, 1), CornerRadius = new CornerRadius(6) };
            ToolTip.SetTip(copy, "Copy the system name (paste it into the in-game galaxy map)");
            copy.Click += () => Copy(copy, system);
            var row = Hz(2, link, copy);
            var ly = Ly(system);
            if (detail != null || ly != null) row.Children.Add(T("  " + string.Join(" · ", new[] { detail, ly }.Where(x => !string.IsNullOrEmpty(x))), 11.5, Look.Dim, FontWeight.Normal, false));
            foreach (var c in row.Children) ((Control)c).VerticalAlignment = VerticalAlignment.Center;
            return row;
        }

        public static Control Build(Blueprint b)
        {
            var p = new StackPanel { Spacing = 6, Width = 460 };
            p.Children.Add(T(b.Type, 11.5, Look.Dim, FontWeight.Medium, false));
            p.Children.Add(Hz(8, T(b.BlueprintName, 18, Look.Text, FontWeight.SemiBold, false), b.Grade.HasValue ? Chip("G" + b.Grade, Look.Surface2, Look.AccentText, 11) : null));
            var can = b.CanCraftCount;
            p.Children.Add(T(can > 0 ? $"You can craft this {can}× right now" : $"{b.Progress:0}% of the materials in hand", 12.5, can > 0 ? Look.Good : Look.Warn, FontWeight.SemiBold, false));

            if (b.Effects.Count > 0)
            {
                p.Children.Add(Head("Effects"));
                foreach (var e in b.Effects)
                    p.Children.Add(Dock(T(e.Effect, 12, e.IsGood ? Look.Good : Look.Bad, FontWeight.SemiBold, false), T((e.IsGood ? "▲ " : "▼ ") + e.Property, 12, Look.Text, FontWeight.Normal, false)));
            }

            p.Children.Add(Head("Materials"));
            foreach (var i in b.Ingredients)
            {
                var have = i.Entry.Count;
                var ok = have >= i.Size;
                var box = new StackPanel { Spacing = 2 };
                box.Children.Add(Dock(T($"{have} / {i.Size}", 12.5, ok ? Look.Good : Look.Bad, FontWeight.SemiBold, false),
                    Hz(6, T(i.Entry.Data.Name, 13, Look.Text, FontWeight.SemiBold, false), Kit.Dim($"{i.Entry.Data.Rarity} · {Pretty(i.Entry.Data.KindStringForGui)}", 11))));
                AddSources(box, i.Entry, ok);
                p.Children.Add(Inset(box, 8));
            }

            var engineers = b.Engineers.Where(e => !e.StartsWith("@")).ToList();
            if (engineers.Count > 0)
            {
                p.Children.Add(Head("Engineers"));
                Dictionary<string, EngineerStatus> status;
                lock (EngineerData.Instance.Sync) status = EngineerData.Instance.Status.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
                foreach (var en in engineers)
                {
                    var loc = LocationsData.All.FirstOrDefault(x => string.Equals(x.EngineerName, en, StringComparison.OrdinalIgnoreCase));
                    status.TryGetValue(en, out var st);
                    var state = st == null ? Chip("not met", Look.Surface2, Look.Faint, 10.5) : st.Unlocked ? Good(st.Rank > 0 ? $"Unlocked · G{st.Rank}" : "Unlocked") : Chip(st.Progress ?? "known", Look.WarnSoft, Look.Warn, 10.5);
                    var box = new StackPanel { Spacing = 2 };
                    box.Children.Add(Dock(state, T(en, 13, Look.Text, FontWeight.SemiBold, false)));
                    if (loc != null) box.Children.Add(SystemLink(loc.System, string.IsNullOrEmpty(loc.Body) ? null : loc.Body));
                    p.Children.Add(Inset(box, 8));
                }
            }

            p.Children.Add(Kit.Dim("Click a system to show it on the galaxy map · ⧉ copies its name", 11));
            var sc = Scroll(p);
            sc.MaxHeight = 640;
            return sc;
        }

        /// <summary>Where to get a material: how it's found, your carriers' bartenders, the nearest known places and trading.</summary>
        public static void AddSources(StackPanel box, Entry entry, bool enough)
        {
            var name = entry.Data.Name;
            var origins = entry.Data.OriginDetails?.Where(o => !string.IsNullOrWhiteSpace(o)).Take(4).ToList();
            if (origins != null && origins.Count > 0) box.Children.Add(T(string.Join(" · ", origins), 11.5, Look.Dim));

            // bartender on your carrier
            foreach (var (carrier, item) in CarrierData.Instance.AllLocker().Where(l => string.Equals(l.Item.Name, name, StringComparison.OrdinalIgnoreCase)))
                box.Children.Add(T($"⛴ {item.Count} with your {(carrier.Squadron ? "squadron carrier's" : "carrier's")} bartender", 11.5, Look.Purple));

            var here = Here();
            var places = LocationsData.All.Where(l => l.AllMaterials.Any(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase)))
                                     .Select(l => (l, d: here != null && Edsm.CachedCoordinates(l.System) is double[] c ? LocationsData.Distance(here, c) : null))
                                     .OrderBy(x => x.d ?? double.MaxValue).Take(3).ToList();
            foreach (var (l, _) in places)
                box.Children.Add(Hz(4, Kit.Dim("•", 11.5), SystemLink(l.System, l.Name + (string.IsNullOrEmpty(l.Body) ? "" : " (" + l.Body + ")"))));
            if (!enough && entry.Data.Kind == Kind.Material) box.Children.Add(T("Or trade for it at a material trader (Places → Material traders).", 11, Look.Faint));
        }

        private static string Pretty(string kind) => kind == "OdysseyIngredient" ? "Odyssey item" : kind;

        private static Control Head(string text) => new Border { Margin = new Thickness(0, 6, 0, 0), Child = T(text, 13.5, Look.Text, FontWeight.SemiBold, false) };
    }
}
