using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class HudElement
    {
        public string Group { get; set; }
        public string GroupTitle { get; set; }
        public string Category { get; set; }
        public string Title { get; set; }
        public string File { get; set; }
        public string Section { get; set; }
        public string Key { get; set; }
        public double Value { get; set; }
        public double Default { get; set; }
        public string ValueType { get; set; }
        public string Type { get; set; }
        public string Description { get; set; }

        public bool IsColor => ValueType == "Color";
        public HudElement Copy() => (HudElement)MemberwiseClone();
        public string[] Keys => Key.Split('|');

        public double Max
        {
            get
            {
                var t = (Type ?? "").ToUpperInvariant();
                var m = Regex.Match(t, @"(\d+)X");
                return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 2.0;
            }
        }
    }

    public class HudTheme
    {
        public string Name { get; set; }
        public string Author { get; set; }
        public string Description { get; set; }
        public string Folder { get; set; }
        public string Source { get; set; }   // "EDHM-UI", "ED Toolbox", "Current", "Backup"
        public string Preview { get; set; }
        public List<HudElement> Elements { get; set; } = new List<HudElement>();
        public List<(string Key, double Value)> Xml { get; set; } = new List<(string, double)>();

        public HudTheme Clone()
        {
            var t = (HudTheme)MemberwiseClone();
            t.Elements = Elements.Select(e => e.Copy()).ToList();
            t.Xml = Xml.ToList();
            return t;
        }

        /// <summary>A few headline colours to preview a theme.</summary>
        public IEnumerable<HudElement> Swatches()
        {
            var keys = new[] { "x77|y77|z77|w77", "x204|y204|z204|w204", "x232|y232|z232|w232", "x228|y228|z228", "x237|y237|z237", "x223|y223|z223" };
            return keys.Select(k => Elements.FirstOrDefault(e => e.Key == k)).Where(e => e != null);
        }
    }

    public class HudBackup
    {
        public string Folder { get; set; }
        public DateTime Time { get; set; }
        public string Note { get; set; }
        public List<string> Files { get; set; } = new List<string>();
    }

    /// <summary>
    /// EDHM (Elite Dangerous HUD Mod) themes the way EDHM-UI stores them: ThemeSettings.json (v3) or the older ini set,
    /// applied by writing the EDHM-ini files in the game folder. Also the game's own HUD colour matrix
    /// (GraphicsConfigurationOverride.xml), which works without the mod. Template data from EDHM-UI (GPL-3.0).
    /// </summary>
    public static class Edhm
    {
        public static readonly string[] IniFiles = { "Startup-Profile.ini", "Advanced.ini", "SuitHud.ini", "XML-Profile.ini" };
        private static JObject template;
        private static List<(string Type, string Name, double Index)> presets;

        // ------------------------------------------------------------------ settings / paths

        private class Settings
        {
            public string GameFolder { get; set; }
        }

        private static Settings settings;
        private static string SettingsPath => Path.Combine(BuildStore.Folder, "hud-settings.json");

        public static string GameFolder
        {
            get
            {
                if (settings == null)
                {
                    try { settings = File.Exists(SettingsPath) ? JsonConvert.DeserializeObject<Settings>(File.ReadAllText(SettingsPath)) : null; }
                    catch { settings = null; }
                    settings = settings ?? new Settings();
                    if (string.IsNullOrEmpty(settings.GameFolder)) settings.GameFolder = DetectGameFolders().Select(g => g.Path).FirstOrDefault(p => Directory.Exists(Path.Combine(p, "EDHM-ini")));
                }

                return settings.GameFolder;
            }
            set
            {
                settings = settings ?? new Settings();
                settings.GameFolder = value;
                try
                {
                    Directory.CreateDirectory(BuildStore.Folder);
                    File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(settings, Formatting.Indented));
                }
                catch
                {
                    // read-only
                }
            }
        }

        public static string IniFolder => string.IsNullOrEmpty(GameFolder) ? null : Path.Combine(GameFolder, "EDHM-ini");
        public static bool Installed => IniFolder != null && File.Exists(Path.Combine(IniFolder, "Advanced.ini"));
        public static string OwnThemes => Path.Combine(BuildStore.Folder, "hud-themes");
        public static string BackupsFolder => Path.Combine(BuildStore.Folder, "hud-backups");
        private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public static string EdhmUiData
        {
            get
            {
                var settingsFile = Path.Combine(Home, "EDHM_UI", "Settings.json");
                try
                {
                    if (File.Exists(settingsFile))
                    {
                        var j = JObject.Parse(File.ReadAllText(settingsFile));
                        var u = (string)j["UserDataFolder"];
                        if (!string.IsNullOrEmpty(u)) return Environment.ExpandEnvironmentVariables(u);
                    }
                }
                catch
                {
                    // not there
                }

                return Path.Combine(Home, "EDHM_UI");
            }
        }

        /// <summary>Where EDHM-UI keeps its themes (v3 and the older v2 location).</summary>
        public static IEnumerable<string> EdhmUiThemeFolders()
        {
            var list = new[]
            {
                Path.Combine(EdhmUiData, "ODYSS", "Themes"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Elite Dangerous", "EDHM_UI", "ODYSS", "Themes")
            };
            return list.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
        }

        /// <summary>Odyssey game folders from EDHM-UI's settings and the usual Steam / Epic / Frontier places.</summary>
        public static List<(string Name, string Path)> DetectGameFolders()
        {
            var found = new List<(string, string)>();
            void Add(string name, string p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                p = Environment.ExpandEnvironmentVariables(p).TrimEnd('\\', '/');
                if (Directory.Exists(p) && !found.Any(f => string.Equals(f.Item2, p, StringComparison.OrdinalIgnoreCase))) found.Add((name, p));
            }

            try
            {
                var file = Path.Combine(Home, "EDHM_UI", "Settings.json");
                if (File.Exists(file))
                {
                    var j = JObject.Parse(File.ReadAllText(file));
                    var active = (string)j["ActiveInstance"];
                    var games = (j["GameInstances"] as JArray)?.SelectMany(i => (i["games"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>()).ToList() ?? new List<JObject>();
                    foreach (var g in games.OrderByDescending(g => (string)g["instance"] == active))
                        if ((string)g["key"] == "ED_Odissey") Add("EDHM-UI · " + (string)g["instance"], (string)g["path"]);
                }
            }
            catch
            {
                // ignore
            }

            foreach (var drive in new[] { "C:", "D:", "E:", "F:" })
            {
                Add("Steam", drive + @"\Program Files (x86)\Steam\steamapps\common\Elite Dangerous\Products\elite-dangerous-odyssey-64");
                Add("Steam", drive + @"\SteamLibrary\steamapps\common\Elite Dangerous\Products\elite-dangerous-odyssey-64");
                Add("Epic", drive + @"\Program Files\Epic Games\EliteDangerous\Products\elite-dangerous-odyssey-64");
                Add("Frontier", drive + @"\Program Files (x86)\Frontier\Products\elite-dangerous-odyssey-64");
            }

            return found;
        }

        // ------------------------------------------------------------------ template

        private static JObject Template()
        {
            if (template == null)
                using (var s = typeof(Edhm).Assembly.GetManifestResourceStream("EDEngineer.Outfitting.Resources.edhmThemeTemplate.json"))
                using (var r = new StreamReader(s))
                    template = JObject.Parse(r.ReadToEnd());
            return template;
        }

        public static List<(string Type, string Name, double Index)> Presets
        {
            get
            {
                if (presets == null)
                    presets = (Template()["Presets"] as JArray)?.OfType<JObject>().Select(p => ((string)p["Type"], (string)p["Name"], (double?)p["Index"] ?? 0)).ToList() ?? new List<(string, string, double)>();
                return presets;
            }
        }

        public static string TemplateVersion => (string)Template()["version"];

        public static HudTheme NewTheme()
        {
            var t = new HudTheme { Name = "Default", Author = "", Source = "Template" };
            foreach (var g in (Template()["ui_groups"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            foreach (var e in (g["Elements"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var v = (double?)e["Value"] ?? 0;
                t.Elements.Add(new HudElement
                {
                    Group = (string)g["Name"], GroupTitle = (string)g["Title"], Category = (string)e["Category"], Title = (string)e["Title"], File = (string)e["File"],
                    Section = (string)e["Section"] ?? "Constants", Key = (string)e["Key"], Value = v, Default = v, ValueType = (string)e["ValueType"], Type = (string)e["Type"],
                    Description = ((string)e["Description"])?.Replace("<br>", "\n")
                });
            }

            foreach (var x in (Template()["xml_profile"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>()) t.Xml.Add(((string)x["key"], (double?)x["value"] ?? 0));
            return t;
        }

        public static List<(string Name, string Title)> Groups()
        {
            return (Template()["ui_groups"] as JArray)?.OfType<JObject>().Where(g => (g["Elements"] as JArray)?.Count > 0).Select(g => ((string)g["Name"], (string)g["Title"])).ToList() ?? new List<(string, string)>();
        }

        // ------------------------------------------------------------------ colours

        private static double ToLinear(double s) => s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        private static double FromLinear(double l)
        {
            l = Math.Max(0, Math.Min(1, l));
            return l <= 0.0031308 ? l * 12.92 : Math.Pow(l, 1 / 2.4) * 1.055 - 0.055;
        }

        public static (byte a, byte r, byte g, byte b) Argb(double value)
        {
            var u = unchecked((uint)(long)value);
            return ((byte)(u >> 24), (byte)(u >> 16), (byte)(u >> 8), (byte)u);
        }

        public static double FromArgb(byte a, byte r, byte g, byte b) => unchecked((int)(((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b));

        public static double[] ColorToIni(double value)
        {
            var (a, r, g, b) = Argb(value);
            return new[] { Math.Round(ToLinear(r / 255.0), 4), Math.Round(ToLinear(g / 255.0), 4), Math.Round(ToLinear(b / 255.0), 4), Math.Round(a / 255.0, 3) };
        }

        public static double IniToColor(IList<double> c)
        {
            double N(double v) => v >= 0 && v <= 1 ? v : 1.0;
            byte B(double v) => (byte)Math.Round(FromLinear(N(v)) * 255);
            var a = c.Count > 3 ? (byte)Math.Round(N(c[3]) * 255) : (byte)255;
            return FromArgb(a, B(c[0]), B(c[1]), B(c[2]));
        }

        // ------------------------------------------------------------------ ini

        private static string FileKey(string f) => f.Replace("-", "").Replace(".ini", "").ToLowerInvariant();

        /// <summary>key → value per file (lower-case file key without hyphens, e.g. "startupprofile").</summary>
        public static Dictionary<string, Dictionary<string, double>> ReadInis(string folder)
        {
            var all = new Dictionary<string, Dictionary<string, double>>();
            foreach (var f in IniFiles)
            {
                var path = Path.Combine(folder, f);
                if (!File.Exists(path)) continue;
                var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadAllLines(path))
                {
                    var m = Regex.Match(line, @"^\s*([A-Za-z]\w*)\s*=\s*(-?[\d.]+(?:[eE][-+]?\d+)?)");
                    if (m.Success && double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) d[m.Groups[1].Value] = v;
                }

                all[FileKey(f)] = d;
            }

            return all;
        }

        private static void ApplyInis(HudTheme t, Dictionary<string, Dictionary<string, double>> inis)
        {
            foreach (var e in t.Elements)
            {
                if (!inis.TryGetValue(FileKey(e.File), out var d)) continue;
                var keys = e.Keys;
                if (keys.Length > 2)
                {
                    var comps = keys.Select(k => d.TryGetValue(k, out var v) ? v : (double?)null).ToList();
                    if (comps.All(c => c.HasValue)) e.Value = IniToColor(comps.Select(c => c.Value).ToList());
                }
                else if (d.TryGetValue(e.Key, out var v)) e.Value = v;
            }

            if (inis.TryGetValue("xmlprofile", out var x))
                t.Xml = t.Xml.Select(p => (p.Key, x.TryGetValue(p.Key, out var v) ? v : p.Value)).ToList();
        }

        public static HudTheme LoadTheme(string folder, bool preferIni = false)
        {
            var t = NewTheme();
            t.Folder = folder;
            t.Name = Path.GetFileName(folder.TrimEnd('\\', '/'));
            var json = Path.Combine(folder, "ThemeSettings.json");
            var hasIni = File.Exists(Path.Combine(folder, "Advanced.ini")) || File.Exists(Path.Combine(folder, "Startup-Profile.ini"));
            if (File.Exists(json) && !(preferIni && hasIni))
            {
                var j = JObject.Parse(File.ReadAllText(json));
                var values = new Dictionary<string, double>();
                foreach (var g in (j["ui_groups"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                foreach (var e in (g["Elements"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                    if ((string)e["Key"] is string k && (double?)e["Value"] is double v)
                        values[k] = v;
                foreach (var e in t.Elements)
                    if (values.TryGetValue(e.Key, out var v))
                        e.Value = v;
                var xml = (j["xml_profile"] as JArray)?.OfType<JObject>().ToDictionary(x => (string)x["key"], x => (double?)x["value"] ?? 0);
                if (xml != null) t.Xml = t.Xml.Select(p => (p.Key, xml.TryGetValue(p.Key, out var v) ? v : p.Value)).ToList();
                var c = j["credits"] as JObject;
                if (c != null)
                {
                    t.Name = (string)c["theme"] ?? t.Name;
                    t.Author = (string)c["author"];
                    t.Description = (string)c["description"];
                }
            }
            else if (hasIni)
            {
                ApplyInis(t, ReadInis(folder));
                var credits = Directory.GetFiles(folder, "*.credits").FirstOrDefault();
                if (credits != null)
                    try
                    {
                        var c = JObject.Parse(File.ReadAllText(credits));
                        t.Name = (string)c["theme"] ?? t.Name;
                        t.Author = (string)c["author"];
                        t.Description = (string)c["description"];
                    }
                    catch
                    {
                        // old plain text credits
                    }
            }
            else throw new FileNotFoundException("No ThemeSettings.json or EDHM ini files in " + folder);

            var preview = new[] { Path.Combine(folder, t.Name + ".jpg"), Path.Combine(folder, "PREVIEW.jpg") }.FirstOrDefault(File.Exists);
            t.Preview = preview;
            return t;
        }

        /// <summary>What the game uses right now (the EDHM-ini files).</summary>
        public static HudTheme Current()
        {
            if (!Installed) return null;
            var t = LoadTheme(IniFolder, true);
            t.Name = "Current settings";
            t.Source = "Current";
            return t;
        }

        public static List<HudTheme> Themes()
        {
            var list = new List<HudTheme>();
            void Scan(string root, string source)
            {
                if (!Directory.Exists(root)) return;
                foreach (var d in Directory.GetDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    try
                    {
                        var t = LoadTheme(d);
                        t.Source = source;
                        list.Add(t);
                    }
                    catch
                    {
                        // not a theme
                    }
            }

            Scan(OwnThemes, "ED Toolbox");
            foreach (var f in EdhmUiThemeFolders()) Scan(f, "EDHM-UI");
            return list;
        }

        // ------------------------------------------------------------------ writing

        /// <summary>The theme in EDHM-UI's v3 format (the whole template with this theme's values).</summary>
        public static JObject ToJson(HudTheme t)
        {
            var j = (JObject)Template().DeepClone();
            var values = t.Elements.GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);
            foreach (var g in (j["ui_groups"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            foreach (var e in (g["Elements"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                if (values.TryGetValue((string)e["Key"], out var v))
                    e["Value"] = v;
            var xml = t.Xml.ToDictionary(x => x.Key, x => x.Value);
            foreach (var x in (j["xml_profile"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                if (xml.TryGetValue((string)x["key"], out var v))
                    x["value"] = v;
            j["credits"] = new JObject { ["theme"] = t.Name, ["author"] = t.Author ?? "", ["description"] = t.Description ?? "", ["preview"] = "" };
            j["path"] = "";
            j["isFavorite"] = false;
            return j;
        }

        private static string Safe(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "Theme" : name.Trim();
        }

        /// <summary>Saves a theme in ED Toolbox's theme folder (EDHM-UI format) and optionally into EDHM-UI's own.</summary>
        public static string SaveTheme(HudTheme t, bool alsoToEdhmUi)
        {
            var dir = Path.Combine(OwnThemes, Safe(t.Name));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "ThemeSettings.json"), ToJson(t).ToString(Formatting.Indented));
            if (t.Preview != null && File.Exists(t.Preview) && !string.Equals(Path.GetDirectoryName(t.Preview), dir, StringComparison.OrdinalIgnoreCase))
                File.Copy(t.Preview, Path.Combine(dir, "PREVIEW.jpg"), true);
            if (alsoToEdhmUi)
            {
                var ui = EdhmUiThemeFolders().FirstOrDefault();
                if (ui != null)
                {
                    var d2 = Path.Combine(ui, Safe(t.Name));
                    Directory.CreateDirectory(d2);
                    File.WriteAllText(Path.Combine(d2, "ThemeSettings.json"), ToJson(t).ToString(Formatting.Indented));
                }
            }

            return dir;
        }

        /// <summary>Writes a zip EDHM-UI can import (a folder named after the theme with ThemeSettings.json).</summary>
        public static void Export(HudTheme t, string zipPath)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var name = Safe(t.Name);
                var entry = zip.CreateEntry(name + "/ThemeSettings.json");
                using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false))) w.Write(ToJson(t).ToString(Formatting.Indented));
                if (t.Preview != null && File.Exists(t.Preview)) zip.CreateEntryFromFile(t.Preview, name + "/PREVIEW.jpg");
            }
        }

        /// <summary>Imports an EDHM-UI theme zip, a theme folder or a ThemeSettings.json / ini file into ED Toolbox's themes.</summary>
        public static HudTheme Import(string path)
        {
            string source;
            string temp = null;
            if (Directory.Exists(path)) source = path;
            else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                temp = Path.Combine(Path.GetTempPath(), "edtoolbox-hud-" + Guid.NewGuid().ToString("N"));
                ZipFile.ExtractToDirectory(path, temp);
                var json = Directory.GetFiles(temp, "ThemeSettings.json", SearchOption.AllDirectories).FirstOrDefault()
                           ?? Directory.GetFiles(temp, "Advanced.ini", SearchOption.AllDirectories).FirstOrDefault()
                           ?? Directory.GetFiles(temp, "Startup-Profile.ini", SearchOption.AllDirectories).FirstOrDefault();
                if (json == null) throw new InvalidDataException("The zip has no EDHM theme (ThemeSettings.json or ini files).");
                source = Path.GetDirectoryName(json);
            }
            else source = Path.GetDirectoryName(path);

            try
            {
                var t = LoadTheme(source);
                if (temp != null && string.Equals(Path.GetFullPath(source).TrimEnd('\\', '/'), Path.GetFullPath(temp).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    t.Name = Path.GetFileNameWithoutExtension(path);
                var dir = SaveTheme(t, false);
                var jpg = Directory.GetFiles(source, "*.jpg").FirstOrDefault();
                if (jpg != null) File.Copy(jpg, Path.Combine(dir, "PREVIEW.jpg"), true);
                var saved = LoadTheme(dir);
                saved.Source = "ED Toolbox";
                return saved;
            }
            finally
            {
                if (temp != null)
                    try { Directory.Delete(temp, true); }
                    catch { /* temp */ }
            }
        }

        public static void DeleteOwn(HudTheme t)
        {
            if (t?.Folder != null && t.Folder.StartsWith(OwnThemes, StringComparison.OrdinalIgnoreCase) && Directory.Exists(t.Folder)) Directory.Delete(t.Folder, true);
        }

        /// <summary>Writes the theme into the game's EDHM-ini files (after a backup). Comments and other keys stay as they are.</summary>
        public static (int written, int missing, HudBackup backup) Apply(HudTheme t)
        {
            if (!Installed) throw new InvalidOperationException("EDHM isn't installed in the selected game folder (no EDHM-ini folder).");
            var backup = Backup("before applying " + t.Name);
            var perFile = new Dictionary<string, Dictionary<string, double>>();
            Dictionary<string, double> F(string file)
            {
                var k = FileKey(file);
                if (!perFile.TryGetValue(k, out var d)) perFile[k] = d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                return d;
            }

            foreach (var e in t.Elements)
            {
                var keys = e.Keys;
                if (keys.Length > 2)
                {
                    var c = ColorToIni(e.Value);
                    for (var i = 0; i < keys.Length; i++) F(e.File)[keys[i]] = c[i];
                }
                else F(e.File)[e.Key] = e.Value;
            }

            foreach (var x in t.Xml) F("XML-Profile")[x.Key] = x.Value;

            int written = 0, missing = 0;
            foreach (var f in IniFiles)
            {
                var path = Path.Combine(IniFolder, f);
                if (!perFile.TryGetValue(FileKey(f), out var values) || !File.Exists(path)) continue;
                var lines = File.ReadAllLines(path);
                var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < lines.Length; i++)
                {
                    var m = Regex.Match(lines[i], @"^(\s*)([A-Za-z]\w*)(\s*=\s*)(-?[\d.]+(?:[eE][-+]?\d+)?)(.*)$");
                    if (!m.Success || !values.TryGetValue(m.Groups[2].Value, out var v)) continue;
                    lines[i] = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + v.ToString("0.####", CultureInfo.InvariantCulture) + m.Groups[5].Value;
                    if (done.Add(m.Groups[2].Value)) written++;
                }

                missing += values.Keys.Count(k => !done.Contains(k));
                File.WriteAllLines(path, lines);
            }

            try { File.WriteAllText(Path.Combine(IniFolder, "ThemeSettings.json"), ToJson(t).ToString(Formatting.Indented)); }
            catch
            {
                // EDHM-UI's copy of the current settings: nice to have
            }

            return (written, missing, backup);
        }

        // ------------------------------------------------------------------ backups

        public static string MatrixFile => Path.Combine(ControlsBackup.OptionsFolder, "Graphics", "GraphicsConfigurationOverride.xml");

        /// <summary>Copies the EDHM-ini files and the game's HUD colour override into a dated backup folder.</summary>
        public static HudBackup Backup(string note)
        {
            var time = DateTime.Now;
            var dir = Path.Combine(BackupsFolder, time.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            var b = new HudBackup { Folder = dir, Time = time, Note = note };
            if (IniFolder != null && Directory.Exists(IniFolder))
                foreach (var f in IniFiles.Concat(new[] { "Custom.ini", "ThemeSettings.json" }))
                {
                    var src = Path.Combine(IniFolder, f);
                    if (!File.Exists(src)) continue;
                    File.Copy(src, Path.Combine(dir, f), true);
                    b.Files.Add(f);
                }

            if (File.Exists(MatrixFile))
            {
                File.Copy(MatrixFile, Path.Combine(dir, "GraphicsConfigurationOverride.xml"), true);
                b.Files.Add("GraphicsConfigurationOverride.xml");
            }

            File.WriteAllText(Path.Combine(dir, "backup.json"), JsonConvert.SerializeObject(new { b.Note, b.Time, GameFolder }, Formatting.Indented));
            return b;
        }

        public static List<HudBackup> Backups()
        {
            if (!Directory.Exists(BackupsFolder)) return new List<HudBackup>();
            return Directory.GetDirectories(BackupsFolder).Select(d =>
            {
                var b = new HudBackup { Folder = d, Files = Directory.GetFiles(d).Select(Path.GetFileName).Where(f => f != "backup.json").ToList() };
                try
                {
                    var j = JObject.Parse(File.ReadAllText(Path.Combine(d, "backup.json")));
                    b.Note = (string)j["Note"];
                    b.Time = (DateTime?)j["Time"] ?? Directory.GetCreationTime(d);
                }
                catch
                {
                    b.Time = Directory.GetCreationTime(d);
                }

                return b;
            }).OrderByDescending(b => b.Time).ToList();
        }

        public static void Restore(HudBackup b)
        {
            Backup("before restoring " + b.Time.ToString("d MMM HH:mm", CultureInfo.InvariantCulture));
            foreach (var f in b.Files)
            {
                var src = Path.Combine(b.Folder, f);
                if (f == "GraphicsConfigurationOverride.xml")
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(MatrixFile));
                    File.Copy(src, MatrixFile, true);
                }
                else if (IniFolder != null && Directory.Exists(IniFolder)) File.Copy(src, Path.Combine(IniFolder, f), true);
            }
        }

        public static void ExportBackup(HudBackup b, string zipPath)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(b.Folder, zipPath, CompressionLevel.Optimal, false);
        }

        /// <summary>A backup as a theme (to look at it or apply it).</summary>
        public static HudTheme BackupTheme(HudBackup b)
        {
            var t = LoadTheme(b.Folder, true);
            t.Name = "Backup " + b.Time.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
            t.Source = "Backup";
            return t;
        }

        // ------------------------------------------------------------------ HUD colour matrix (no mod)

        public static double[][] ReadMatrix()
        {
            var id = new[] { new double[] { 1, 0, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 0, 1 } };
            try
            {
                if (!File.Exists(MatrixFile)) return id;
                var x = XDocument.Load(MatrixFile);
                var d = x.Descendants("GUIColour").Descendants("Default").FirstOrDefault();
                if (d == null) return id;
                double[] Row(string n, double[] fallback)
                {
                    var v = d.Element(n)?.Value;
                    if (v == null) return fallback;
                    var p = v.Split(',').Select(s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0).ToArray();
                    return p.Length == 3 ? p : fallback;
                }

                return new[] { Row("MatrixRed", id[0]), Row("MatrixGreen", id[1]), Row("MatrixBlue", id[2]) };
            }
            catch
            {
                return id;
            }
        }

        public static void WriteMatrix(double[][] m)
        {
            Backup("before changing the HUD colour matrix");
            XDocument x;
            try { x = File.Exists(MatrixFile) ? XDocument.Load(MatrixFile) : null; }
            catch { x = null; }
            x = x ?? new XDocument(new XElement("GraphicsConfig"));
            var root = x.Root;
            var gui = root.Element("GUIColour") ?? new XElement("GUIColour");
            if (gui.Parent == null) root.Add(gui);
            var def = gui.Element("Default") ?? new XElement("Default");
            if (def.Parent == null) gui.Add(def);
            if (def.Element("LocalisationName") == null) def.Add(new XElement("LocalisationName", "Standard"));
            string R(double[] r) => " " + string.Join(", ", r.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))) + " ";
            def.SetElementValue("MatrixRed", R(m[0]));
            def.SetElementValue("MatrixGreen", R(m[1]));
            def.SetElementValue("MatrixBlue", R(m[2]));
            Directory.CreateDirectory(Path.GetDirectoryName(MatrixFile));
            x.Save(MatrixFile);
        }

        /// <summary>The game's HUD colour after the matrix: out = r·Red + g·Green + b·Blue (clamped).</summary>
        public static (byte r, byte g, byte b) ApplyMatrix(double[][] m, byte r, byte g, byte b)
        {
            double C(int i) => Math.Max(0, Math.Min(1, r / 255.0 * m[0][i] + g / 255.0 * m[1][i] + b / 255.0 * m[2][i]));
            return ((byte)Math.Round(C(0) * 255), (byte)Math.Round(C(1) * 255), (byte)Math.Round(C(2) * 255));
        }
    }
}
