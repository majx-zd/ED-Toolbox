using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    public class App : Application
    {
        public static bool Headless;

        public override void Initialize()
        {
            Look.Fluent = new FluentTheme();
            Styles.Add(Look.Fluent);
            Styles.Add(new Style(x => x.OfType<FlyoutPresenter>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, Look.Surface),
                    new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(20)),
                    new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(20)),
                    new Setter(Control.MaxWidthProperty, 560.0),
                    new Setter(Control.MaxHeightProperty, 760.0)
                }
            });
            Styles.Add(new Style(x => x.OfType<TextBox>()) { Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(14)) } });
            Styles.Add(new Style(x => x.OfType<ComboBox>()) { Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(14)) } });
            Styles.Add(new Style(x => x.OfType<ToolTip>())
            {
                Setters =
                {
                    // the app's card colours, so rich hover cards (module stats, materials) are readable too
                    new Setter(TemplatedControl.BackgroundProperty, Look.Surface),
                    new Setter(TemplatedControl.ForegroundProperty, Look.Text),
                    new Setter(TemplatedControl.BorderBrushProperty, Look.Line),
                    new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(12)),
                    new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 8)),
                    new Setter(Control.MaxWidthProperty, 520.0)
                }
            });
            Styles.Add(new Style(x => x.OfType<CheckBox>()) { Setters = { new Setter(TemplatedControl.ForegroundProperty, Look.Text) } });
        }

        public override void OnFrameworkInitializationCompleted()
        {
            Look.Load();
            // a UI error is logged, never fatal
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (s, e) =>
            {
                Log("UI: " + e.Exception);
                e.Handled = true;
            };
            if (!Headless) StartEngines();
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new Shell();
                if (!Headless)
                {
                    desktop.MainWindow.Opened += (s, e) =>
                    {
                        ControlsPage.StartAuto();
                        // overlays start once the journal history is read: before that they'd only redraw for every old event
                        Avalonia.Threading.DispatcherTimer startOverlays = null;
                        startOverlays = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(300), Avalonia.Threading.DispatcherPriority.Normal, (s2, e2) =>
                        {
                            if (!LiveJournal.Instance.Loaded) return;
                            startOverlays.Stop();
                            StartupLog("overlays started");
                            OverlayManager.RegisterAll();
                        });
                        startOverlays.Start();
                    };
                }

                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                desktop.ShutdownRequested += (s, e) =>
                {
                    try { VisitedDb.Instance.Save(); } catch { }
                    try { InaraClient.Instance.Flush(); } catch { }
                };
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>Re-reads the journals: current system and history, carriers, statistics, market, history index.</summary>
        public static void ReloadData()
        {
            try
            {
                LiveJournal.Instance.Reload(Look.Current.HistoryDays);
                VisitedDb.Instance.Poke();
                CarrierData.Instance.Rescan();
                GameStatistics.Instance.Rescan();
                MarketData.Instance.Reread();
                FleetData.Instance.Rescan();
            }
            catch (Exception ex)
            {
                Log("Reload: " + ex.Message);
            }
        }

        public static void Log(string text)
        {
            try
            {
                Directory.CreateDirectory(BuildStore.Folder);
                File.AppendAllText(Path.Combine(BuildStore.Folder, "crash.log"), DateTime.Now + "\n" + text + "\n\n");
            }
            catch
            {
                // nowhere to log
            }
        }

        public static string JournalFolder => string.IsNullOrWhiteSpace(Look.Current.JournalFolder) ? NavRoute.DefaultJournalFolder : Look.Current.JournalFolder;

        private static readonly System.Diagnostics.Stopwatch startClock = System.Diagnostics.Stopwatch.StartNew();
        private static readonly System.Text.StringBuilder startLog = new System.Text.StringBuilder();

        /// <summary>Startup timings, written to startup-log.txt in the data folder (to see what takes long on a big journal folder).</summary>
        public static void StartupLog(string what)
        {
            try
            {
                lock (startLog)
                {
                    startLog.AppendLine($"{startClock.Elapsed.TotalSeconds,7:0.00} s  {what}");
                    System.IO.Directory.CreateDirectory(BuildStore.Folder);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(BuildStore.Folder, "startup-log.txt"), $"ED Toolbox startup, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n" + startLog);
                }
            }
            catch
            {
                // diagnostics only
            }
        }

        /// <summary>Runs work after the journal history is read, so the first load has the disk and CPU to itself.</summary>
        private static void AfterJournals(string name, Action start)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var waited = 0;
                while (!LiveJournal.Instance.Loaded && waited < 120000)
                {
                    System.Threading.Thread.Sleep(200);
                    waited += 200;
                }

                try
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        StartupLog(name + " started");
                        start();
                    });
                }
                catch
                {
                    start();
                }
            });
        }

        public static void StartEngines()
        {
            StartupLog("engines starting, journal folder " + JournalFolder);
            CommanderTracker.Instance.Start();
            LocalSystem.Instance.Start();
            MissionTracker.Instance.Start();
            TargetTracker.Instance.Start();
            ContactsTracker.Instance.Start();
            PickupTracker.Instance.Start();
            LiveJournal.Instance.Start(() => JournalFolder);
            DepositHotkey.Start();
            RoadToRiches.Start();
            Inventory.Instance.Start(JournalFolder);
            FleetData.Instance.Start(() => JournalFolder);
            CarrierData.Instance.Start(() => JournalFolder);
            MarketData.Instance.Start(() => JournalFolder);
            // whole-history scans that the first screen doesn't need: after the journals are read
            if (Headless)
            {
                VisitedDb.Instance.Start(() => JournalFolder);
                CodexData.Instance.Start(() => JournalFolder);
                EngineerData.Instance.Start(() => JournalFolder);
                GameStatistics.Instance.Start(() => JournalFolder);
            }
            else
            {
                AfterJournals("history index", () => VisitedDb.Instance.Start(() => JournalFolder));
                AfterJournals("codex", () => CodexData.Instance.Start(() => JournalFolder));
                AfterJournals("engineers", () => EngineerData.Instance.Start(() => JournalFolder));
                AfterJournals("statistics", () => GameStatistics.Instance.Start(() => JournalFolder));
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    while (!LiveJournal.Instance.Loaded) System.Threading.Thread.Sleep(100);
                    StartupLog($"journal history read ({LiveJournal.Instance.LoadFilesTotal} files)");
                });
            }
            SharedSync.Instance.Start();
            Friends.Instance.Start();
            try
            {
                InaraClient.Instance.Start();
                InaraClient.Instance.MaterialsProvider = () => Inventory.Instance.Entries()
                    .Where(e => e.Data != null && (e.Data.Kind == EDEngineer.Models.Kind.Material || e.Data.Kind == EDEngineer.Models.Kind.Data) && !string.IsNullOrEmpty(e.Data.FormattedName))
                    .Select(e => new System.Collections.Generic.KeyValuePair<string, int>(e.Data.FormattedName, e.Count)).ToList();
            }
            catch
            {
                // Inara is optional
            }
        }
    }
}
