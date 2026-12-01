using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Back up, restore, export and import the game's control bindings (and optionally graphics settings).</summary>
    public class ControlsPage : Page
    {
        private readonly StackPanel current = new StackPanel { Spacing = 8 };
        private readonly StackPanel backups = new StackPanel { Spacing = 10 };
        private readonly TextBox note = Input("Note (optional), e.g. \"HOTAS + button box, before update\"");
        private readonly CheckBox graphics = new CheckBox { Content = "Include graphics settings (Options\\Graphics)" };
        private readonly TextBlock status = T("", 13);
        private string subtitle = "";
        public override string Title => "Controls";
        public override string Subtitle => subtitle;
        public override Control Tools => Btn("Back up now", BackupNow, BtnKind.Primary);

        private static DispatcherTimer autoTimer;
        private static string AutoFlag => Path.Combine(BuildStore.Folder, "controls-auto-off");

        public static bool AutoEnabled
        {
            get => !File.Exists(AutoFlag);
            set
            {
                try
                {
                    if (value && File.Exists(AutoFlag)) File.Delete(AutoFlag);
                    if (!value)
                    {
                        Directory.CreateDirectory(BuildStore.Folder);
                        File.WriteAllText(AutoFlag, "off");
                    }
                }
                catch
                {
                    // ignore
                }
            }
        }

        /// <summary>Automatic backups when bindings change: at start-up and every 5 minutes, page open or not.</summary>
        public static void StartAuto()
        {
            if (autoTimer != null) return;
            autoTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(5) };
            autoTimer.Tick += (s, e) => AutoTick();
            autoTimer.Start();
            Dispatcher.UIThread.Post(AutoTick, DispatcherPriority.ApplicationIdle);
        }

        private static void AutoTick()
        {
            if (!AutoEnabled) return;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ControlsBackup.AutoBackupIfChanged();
                }
                catch
                {
                    // try again later
                }
            });
        }

        public ControlsPage()
        {
            var auto = new CheckBox { Content = "Back up automatically whenever my bindings change", IsChecked = AutoEnabled };
            auto.IsCheckedChanged += (s, e) => AutoEnabled = auto.IsChecked == true;
            var make = Card(V(12, CardHeader("Back up now", "Copies your bindings into a new, dated backup"), note, graphics,
                Hz(8, Btn("Back up controls", BackupNow, BtnKind.Primary)), status, Sep(), auto,
                Kit.Dim("Checked at start-up and every 5 minutes; the last 30 automatic backups are kept, manual ones until you delete them.", 11.5)));
            var move = Card(V(12, CardHeader("Move between PCs", "Export a backup as .zip, import it on the other PC, then Restore"),
                new WrapPanel { Children = { Spaced(Btn("Import .zip…", Import, BtnKind.Soft)), Spaced(Btn("Backups folder", () => Explore(ControlsBackup.BackupRoot), BtnKind.Ghost)), Spaced(Btn("Game bindings folder", () => Explore(ControlsBackup.BindingsFolder), BtnKind.Ghost)) } }));
            var left = V(18, Card(V(12, CardHeader("Your current controls", ControlsBackup.BindingsFolder), current)), make, move);
            var right = Card(V(12, CardHeader("Backups", "Newest first"), backups));
            var grid = Cols("*,*", 18, left, right);
            grid.VerticalAlignment = VerticalAlignment.Top;
            Content = Scroll(V(0, grid, new Border { Height = 8 }));
            Live(Refresh);
        }

        private static Control Spaced(Control c)
        {
            c.Margin = new Thickness(0, 0, 8, 8);
            return c;
        }

        private void SetStatus(string text, bool error)
        {
            status.Text = text;
            status.Foreground = error ? Look.Bad : Look.Good;
        }

        private static void Explore(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
            }
            catch
            {
                // no explorer
            }
        }

        public void BackupNow()
        {
            try
            {
                var b = ControlsBackup.Create(string.IsNullOrWhiteSpace(note.Text) ? null : note.Text.Trim(), graphics.IsChecked == true, false);
                note.Text = "";
                SetStatus($"Backed up {b.Files.Count} files.", false);
            }
            catch (Exception ex)
            {
                SetStatus("Backup failed: " + ex.GetBaseException().Message, true);
            }

            Refresh();
        }

        private new void Refresh()
        {
            var files = ControlsBackup.CurrentBindings();
            current.Children.Clear();
            if (files.Count == 0) current.Children.Add(Kit.Dim("No bindings found yet. The game creates them when you change a control and save it."));
            else
            {
                var presets = ControlsBackup.Presets(ControlsBackup.BindingsFolder);
                if (presets.Count > 0) current.Children.Add(Hz(6, presets.Select(p => (Control)AccentChip(p)).ToArray()));
                foreach (var f in files) current.Children.Add(Inset(Dock(Kit.Dim($"{f.LastWriteTime:g} · {f.Length / 1024.0:N0} KB", 11.5), T(f.Name, 13, Look.Text, FontWeight.Medium, false)), 10));
            }

            backups.Children.Clear();
            var list = ControlsBackup.List();
            subtitle = $"{list.Count} backup{(list.Count == 1 ? "" : "s")}" + (list.Count > 0 ? $"   ·   latest {list[0].Created:g}" : "");
            NotifyHeader();
            if (list.Count == 0) backups.Children.Add(Empty("No backups yet. Press \"Back up now\".", "⌘"));
            var currentHash = files.Count > 0 ? ControlsBackup.Hash(files) : null;
            foreach (var b in list)
            {
                var same = b.Hash != null && b.Hash == currentHash;
                var head = Hz(8, T(b.Created.ToString("g"), 15, Look.Text, FontWeight.SemiBold, false), b.Automatic ? Chip("automatic") : AccentChip("manual"), same ? Good("same as current") : null, b.IncludesGraphics ? Info("+ graphics") : null);
                var lines = V(4, head);
                if (!string.IsNullOrEmpty(b.Note)) lines.Children.Add(T(b.Note, 13, Look.Warn));
                lines.Children.Add(Kit.Dim((b.Presets.Count > 0 ? "Presets: " + string.Join(", ", b.Presets) + " · " : "") + $"{b.Files.Count} files", 11.5));
                var backupRef = b;
                var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0), Children =
                {
                    Spaced(Btn("Restore", () => DoRestore(backupRef), BtnKind.Dark)),
                    Spaced(Btn("Export .zip…", () => DoExport(backupRef), BtnKind.Soft)),
                    Spaced(Btn("Open", () => Explore(backupRef.Folder), BtnKind.Ghost)),
                    Spaced(Btn("Delete", () => DoDelete(backupRef), BtnKind.Ghost))
                } };
                lines.Children.Add(actions);
                backups.Children.Add(Inset(lines, 14));
            }
        }

        private async void DoDelete(ControlsBackupInfo b)
        {
            if (!await Dialogs.Confirm(this, "Delete backup?", $"The backup from {b.Created:g} is deleted from disk. This can't be undone.", "Delete", true)) return;
            try
            {
                Directory.Delete(b.Folder, true);
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't delete: " + ex.Message, true);
            }

            Refresh();
        }

        private async void DoRestore(ControlsBackupInfo b)
        {
            var hasGraphics = b.IncludesGraphics || Directory.Exists(Path.Combine(b.Folder, "Graphics"));
            var running = ControlsBackup.GameRunning();
            var text = (b.Presets.Count > 0 ? "Presets: " + string.Join(", ", b.Presets) + "\n" : "") +
                       "Your current bindings are backed up first, so you can go back." +
                       (hasGraphics ? "\nThis backup also has graphics settings: they are restored too." : "") +
                       (running ? "\n\n⚠ Elite Dangerous is running. Quit the game first: it overwrites the files when it exits or when you change controls." : "");
            if (!await Dialogs.Confirm(this, $"Restore controls from {b.Created:g}?", text, "Restore", running)) return;
            try
            {
                ControlsBackup.Restore(b, hasGraphics);
                SetStatus($"Restored the controls from {b.Created:g}." + (running ? " Restart the game to load them." : " Pick the preset in Options > Controls if needed."), false);
            }
            catch (Exception ex)
            {
                SetStatus("Restore failed: " + ex.GetBaseException().Message, true);
            }

            Refresh();
        }

        private async void DoExport(ControlsBackupInfo b)
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = "Elite controls " + b.Created.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ".zip",
                FileTypeChoices = new[] { new FilePickerFileType("Zip archive") { Patterns = new[] { "*.zip" } } }
            });
            var path = file?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                ControlsBackup.Export(b, path);
                SetStatus("Exported to " + path, false);
            }
            catch (Exception ex)
            {
                SetStatus("Export failed: " + ex.GetBaseException().Message, true);
            }
        }

        private async void Import()
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType("Zip archive") { Patterns = new[] { "*.zip" } } } });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                var b = ControlsBackup.Import(path);
                SetStatus($"Imported {b.Files.Count} files. Use Restore on it to put them into the game.", false);
            }
            catch (Exception ex)
            {
                SetStatus("Import failed: " + ex.GetBaseException().Message, true);
            }

            Refresh();
        }
    }
}
