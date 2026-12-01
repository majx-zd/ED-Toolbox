using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>Saved builds, in %APPDATA%\EDEngineer\outfitting-builds.json.</summary>
    public static class BuildStore
    {
        public class SavedMount
        {
            public string Slot;
            public string Module;
            public string Blueprint;
            public int Grade;
            public double Roll;
            public string Special;
            public bool Enabled = true;
        }

        public class SavedBuild
        {
            public string Name;
            public string Ship;
            public DateTime Saved;
            public List<SavedMount> Mounts = new List<SavedMount>();
            public override string ToString() => Name;
        }

        public const string AppName = "ED Toolbox";
        private static string folder;

        /// <summary>%APPDATA%\ED Toolbox (first use copies the add-on files from the old %APPDATA%\EDEngineer folder).</summary>
        public static string Folder
        {
            get
            {
                if (folder != null) return folder;
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var roaming = Path.Combine(appData, AppName);
                if (!Directory.Exists(roaming))
                {
                    Directory.CreateDirectory(roaming);
                    try
                    {
                        var old = Path.Combine(appData, "EDEngineer");
                        foreach (var name in new[] { "outfitting-builds.json", "visited.json", "colonisation.json", "bookmarks.json", "exobio-samples.json", "live-settings.json", "overlays.json", "edsm-coordinates.json" })
                        {
                            var src = Path.Combine(old, name);
                            if (File.Exists(src)) File.Copy(src, Path.Combine(roaming, name), false);
                        }
                    }
                    catch
                    {
                        // migration is best effort
                    }
                }

                folder = roaming;
                return roaming;
            }
        }

        private static string FilePath => Path.Combine(Folder, "outfitting-builds.json");

        public static List<SavedBuild> LoadAll()
        {
            try
            {
                if (!File.Exists(FilePath)) return new List<SavedBuild>();
                return JsonConvert.DeserializeObject<List<SavedBuild>>(File.ReadAllText(FilePath)) ?? new List<SavedBuild>();
            }
            catch
            {
                return new List<SavedBuild>();
            }
        }

        private static void SaveAll(List<SavedBuild> builds)
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(builds, Formatting.Indented));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }

        public static SavedBuild ToSaved(Build build)
        {
            return new SavedBuild
            {
                Name = build.Name,
                Ship = build.Ship.Key,
                Saved = DateTime.Now,
                Mounts = build.Mounts.Select(kv => new SavedMount
                {
                    Slot = kv.Key, Module = kv.Value.Module.Id, Blueprint = kv.Value.Blueprint, Grade = kv.Value.Grade,
                    Roll = kv.Value.Roll, Special = kv.Value.Special, Enabled = kv.Value.Enabled
                }).ToList()
            };
        }

        public static Build FromSaved(OutfittingData data, SavedBuild saved)
        {
            var ship = data.Ships.FirstOrDefault(s => s.Key == saved.Ship);
            if (ship == null) return null;
            var build = new Build(data, ship, false) { Name = saved.Name };
            foreach (var m in saved.Mounts)
            {
                if (!data.ModulesById.TryGetValue(m.Module, out var module)) continue;
                var slot = ship.Slots.FirstOrDefault(s => s.Id == m.Slot);
                if (slot == null || !data.CanFit(ship, slot, module)) continue;
                build.Mounts[slot.Id] = new Mount
                {
                    Module = module, Blueprint = m.Blueprint, Grade = m.Grade == 0 ? 5 : m.Grade, Roll = m.Roll,
                    Special = m.Special, Enabled = m.Enabled
                };
            }

            if (!build.Mounts.ContainsKey("Armour0")) build.Mounts["Armour0"] = new Mount { Module = ship.Bulkheads.First() };
            return build;
        }

        public static void Save(Build build)
        {
            var all = LoadAll();
            all.RemoveAll(b => string.Equals(b.Name, build.Name, StringComparison.OrdinalIgnoreCase));
            all.Add(ToSaved(build));
            SaveAll(all.OrderBy(b => b.Name).ToList());
        }

        public static void Delete(string name)
        {
            var all = LoadAll();
            all.RemoveAll(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
            SaveAll(all);
        }
    }
}
