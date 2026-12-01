using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace EDEngineer.Outfitting.Engine
{
    public class ControlsBackupInfo
    {
        public DateTime Created { get; set; }
        public string Note { get; set; }
        public bool Automatic { get; set; }
        public bool IncludesGraphics { get; set; }
        public List<string> Presets { get; set; } = new List<string>();
        public List<string> Files { get; set; } = new List<string>();
        public string Hash { get; set; }
        [JsonIgnore] public string Folder { get; set; }
    }

    /// <summary>
    /// Backups of Elite's controls (Options\Bindings: *.binds + StartPreset*.start) and optionally graphics settings
    /// (Options\Graphics), kept in %APPDATA%\ED Toolbox\ControlsBackups. Automatic backup whenever the bindings change.
    /// </summary>
    public static class ControlsBackup
    {
        public static string OptionsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Frontier Developments", "Elite Dangerous", "Options");
        public static string BindingsFolder => Path.Combine(OptionsFolder, "Bindings");
        public static string GraphicsFolder => Path.Combine(OptionsFolder, "Graphics");
        public static string BackupRoot
        {
            get
            {
                var p = Path.Combine(BuildStore.Folder, "ControlsBackups");
                Directory.CreateDirectory(p);
                return p;
            }
        }

        private const int KeepAutomatic = 30;

        public static List<FileInfo> CurrentBindings() =>
            Directory.Exists(BindingsFolder)
                ? new DirectoryInfo(BindingsFolder).GetFiles().Where(f => f.Extension.Equals(".binds", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".start", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name).ToList()
                : new List<FileInfo>();

        /// <summary>Preset names in use (StartPreset*.start: one line per mode in Odyssey: general, ship, SRV, on foot).</summary>
        public static List<string> Presets(string bindingsFolder)
        {
            var result = new List<string>();
            try
            {
                foreach (var f in Directory.GetFiles(bindingsFolder, "StartPreset*.start").OrderByDescending(x => x))
                {
                    foreach (var line in File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l.Length > 0))
                    {
                        if (!result.Contains(line)) result.Add(line);
                    }

                    if (result.Count > 0) break;
                }
            }
            catch
            {
                // unreadable
            }

            return result;
        }

        public static string Hash(IEnumerable<FileInfo> files)
        {
            using (var sha = SHA1.Create())
            {
                var sb = new StringBuilder();
                foreach (var f in files.OrderBy(x => x.Name))
                {
                    sb.Append(f.Name).Append(':');
                    try
                    {
                        sb.Append(Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(f.FullName))));
                    }
                    catch
                    {
                        sb.Append(f.Length);
                    }

                    sb.Append(';');
                }

                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
            }
        }

        public static List<ControlsBackupInfo> List()
        {
            var list = new List<ControlsBackupInfo>();
            foreach (var dir in Directory.GetDirectories(BackupRoot))
            {
                try
                {
                    var infoPath = Path.Combine(dir, "backup.json");
                    var info = File.Exists(infoPath) ? JsonConvert.DeserializeObject<ControlsBackupInfo>(File.ReadAllText(infoPath)) : new ControlsBackupInfo { Created = Directory.GetCreationTime(dir) };
                    info.Folder = dir;
                    list.Add(info);
                }
                catch
                {
                    // skip broken
                }
            }

            return list.OrderByDescending(b => b.Created).ToList();
        }

        private static void CopyDir(string from, string to, Func<FileInfo, bool> filter = null)
        {
            Directory.CreateDirectory(to);
            foreach (var f in new DirectoryInfo(from).GetFiles())
            {
                if (filter != null && !filter(f)) continue;
                f.CopyTo(Path.Combine(to, f.Name), true);
            }
        }

        public static ControlsBackupInfo Create(string note, bool includeGraphics, bool automatic)
        {
            var files = CurrentBindings();
            if (files.Count == 0) throw new InvalidOperationException("No bindings found in " + BindingsFolder);
            var stamp = DateTime.Now;
            var name = stamp.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture) + (automatic ? "_auto" : "");
            var dir = Path.Combine(BackupRoot, name);
            CopyDir(BindingsFolder, Path.Combine(dir, "Bindings"), f => f.Extension.Equals(".binds", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".start", StringComparison.OrdinalIgnoreCase));
            var graphics = includeGraphics && Directory.Exists(GraphicsFolder);
            if (graphics) CopyDir(GraphicsFolder, Path.Combine(dir, "Graphics"), f => f.Extension.Equals(".xml", StringComparison.OrdinalIgnoreCase));
            var info = new ControlsBackupInfo
            {
                Created = stamp, Note = note, Automatic = automatic, IncludesGraphics = graphics,
                Presets = Presets(BindingsFolder), Files = files.Select(f => f.Name).ToList(), Hash = Hash(files), Folder = dir
            };
            File.WriteAllText(Path.Combine(dir, "backup.json"), JsonConvert.SerializeObject(info, Formatting.Indented));
            if (automatic) Prune();
            return info;
        }

        private static void Prune()
        {
            foreach (var old in List().Where(b => b.Automatic).Skip(KeepAutomatic))
            {
                try
                {
                    Directory.Delete(old.Folder, true);
                }
                catch
                {
                    // in use
                }
            }
        }

        /// <summary>Backs up if the bindings differ from the newest backup. Returns the new backup or null.</summary>
        public static ControlsBackupInfo AutoBackupIfChanged()
        {
            var files = CurrentBindings();
            if (files.Count == 0) return null;
            var hash = Hash(files);
            var latest = List().FirstOrDefault();
            if (latest != null && latest.Hash == hash) return null;
            return Create(latest == null ? "First backup" : "Bindings changed", false, true);
        }

        public static bool GameRunning() => Process.GetProcesses().Any(p =>
        {
            try
            {
                return p.ProcessName.StartsWith("EliteDangerous", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        });

        public static void Restore(ControlsBackupInfo backup, bool restoreGraphics)
        {
            var src = Path.Combine(backup.Folder, "Bindings");
            if (!Directory.Exists(src)) throw new InvalidOperationException("This backup has no bindings folder.");
            // safety net: keep what is there now
            if (CurrentBindings().Count > 0) Create("Before restoring " + backup.Created.ToString("g", CultureInfo.CurrentCulture), Directory.Exists(Path.Combine(backup.Folder, "Graphics")) && restoreGraphics, false);
            CopyDir(src, BindingsFolder);
            var g = Path.Combine(backup.Folder, "Graphics");
            if (restoreGraphics && Directory.Exists(g)) CopyDir(g, GraphicsFolder);
        }

        public static void Export(ControlsBackupInfo backup, string zipPath)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(backup.Folder, zipPath, CompressionLevel.Optimal, false);
        }

        public static ControlsBackupInfo Import(string zipPath)
        {
            var name = "imported_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
            var dir = Path.Combine(BackupRoot, name);
            Directory.CreateDirectory(dir);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var target = Path.GetFullPath(Path.Combine(dir, entry.FullName));
                    if (!target.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)) continue; // no path tricks
                    var ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                    if (ext != ".binds" && ext != ".start" && ext != ".xml" && ext != ".json") continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }

            if (!Directory.Exists(Path.Combine(dir, "Bindings")))
            {
                // a zip of bare .binds files
                var bindings = Path.Combine(dir, "Bindings");
                Directory.CreateDirectory(bindings);
                foreach (var f in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".binds", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".start", StringComparison.OrdinalIgnoreCase)))
                {
                    File.Copy(f, Path.Combine(bindings, Path.GetFileName(f)), true);
                }
            }

            var infoPath = Path.Combine(dir, "backup.json");
            var info = File.Exists(infoPath) ? JsonConvert.DeserializeObject<ControlsBackupInfo>(File.ReadAllText(infoPath)) : new ControlsBackupInfo { Created = DateTime.Now };
            info.Note = "Imported from " + Path.GetFileName(zipPath) + (string.IsNullOrEmpty(info.Note) ? "" : " (" + info.Note + ")");
            info.Automatic = false;
            info.Presets = Presets(Path.Combine(dir, "Bindings"));
            info.Files = Directory.GetFiles(Path.Combine(dir, "Bindings")).Select(Path.GetFileName).ToList();
            info.IncludesGraphics = Directory.Exists(Path.Combine(dir, "Graphics"));
            info.Created = DateTime.Now;
            info.Folder = dir;
            File.WriteAllText(infoPath, JsonConvert.SerializeObject(info, Formatting.Indented));
            return info;
        }
    }
}
