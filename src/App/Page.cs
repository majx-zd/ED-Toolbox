using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace EDToolbox
{
    /// <summary>A page of the app: content plus its header (title, subtitle, tools on the right).</summary>
    public abstract class Page : UserControl
    {
        public abstract string Title { get; }
        public virtual string Subtitle => null;
        public virtual Control Tools => null;

        private Control filters;
        private bool filtersTaken;

        /// <summary>Search boxes and grouping buttons, shown by the shell under the tab selector (taken from the page's Toolbar).</summary>
        public virtual Control FilterBar
        {
            get
            {
                if (!filtersTaken)
                {
                    filtersTaken = true;
                    filters = Kit.TakeFilters(Content as Control);
                }

                return filters;
            }
        }
        public event Action HeaderChanged;
        protected void NotifyHeader() => Kit.Ui(() => HeaderChanged?.Invoke());
        public bool Showing { get; private set; }

        public void SetShowing(bool showing)
        {
            Showing = showing;
            if (showing)
            {
                OnShown();
                shown?.Invoke();
            }
            else OnHidden();
        }

        protected virtual void OnShown() { }
        protected virtual void OnHidden() { }

        /// <summary>Runs on the UI thread, only while the page is on screen (refreshed when it is shown again).</summary>
        protected void Live(Action refresh, params Action<Action>[] subscribe)
        {
            var pending = false;
            void Fire()
            {
                if (pending) return;
                pending = true;
                Kit.Ui(() =>
                {
                    pending = false;
                    if (Showing) Safe(refresh);
                });
            }

            foreach (var s in subscribe) s(Fire);
            shown += () => Safe(refresh);
        }

        /// <summary>
        /// Refreshes while holding the journal lock, so the background reader (e.g. re-reading a year of journals) can't
        /// change the data mid-way. If anything still fails, it's logged and retried instead of closing the app.
        /// </summary>
        protected void Safe(Action refresh)
        {
            try
            {
                lock (EDEngineer.Outfitting.Engine.LiveJournal.Instance.Sync) refresh();
            }
            catch (Exception ex)
            {
                App.Log("Page refresh (" + GetType().Name + "): " + ex);
                Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                {
                    if (Showing) Safe(refresh);
                }, TimeSpan.FromMilliseconds(800));
            }
        }

        private Action shown;

        public void Refresh() => shown?.Invoke();
    }

    /// <summary>A page made of sub-pages picked with a segmented control in the header.</summary>
    public class GroupPage : Page
    {
        private readonly string title;
        private readonly List<(string key, string label, Func<Page> make)> defs;
        private readonly Dictionary<string, Page> made = new Dictionary<string, Page>();
        private readonly Kit.Segmented tabs;
        private readonly StackPanel tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        private Page current;

        public GroupPage(string title, List<(string key, string label, Func<Page> make)> defs, string selected = null)
        {
            this.title = title;
            this.defs = defs;
            tabs = new Kit.Segmented(defs.Select(d => (d.key, d.label)), selected ?? defs[0].key);
            tabs.Changed += Show;
            Show(tabs.Selected);
        }

        public Page Current => current;
        public override string Title => current?.Title ?? title;
        public override string Subtitle => current?.Subtitle;

        public override Control FilterBar => current?.FilterBar;

        public override Control Tools
        {
            get
            {
                var wanted = current?.Tools is Control t ? new Control[] { t, tabs } : new Control[] { tabs };
                if (!tools.Children.SequenceEqual(wanted))
                {
                    tools.Children.Clear();
                    foreach (var c in wanted)
                    {
                        Kit.Detach(c);
                        tools.Children.Add(c);
                    }
                }

                return tools;
            }
        }

        public void Show(string key)
        {
            var def = defs.FirstOrDefault(d => d.key == key);
            if (def.make == null) return;
            if (tabs.Selected != key) tabs.Select(key, false);
            if (!made.TryGetValue(key, out var page))
            {
                made[key] = page = def.make();
                page.HeaderChanged += NotifyHeader;
            }

            current?.SetShowing(false);
            current = page;
            Content = page;
            if (Showing) page.SetShowing(true);
            NotifyHeader();
        }

        public string SelectedKey => tabs.Selected;

        protected override void OnShown() => current?.SetShowing(true);
        protected override void OnHidden() => current?.SetShowing(false);
    }
}
