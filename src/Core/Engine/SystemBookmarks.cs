using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// A system (or one body in it) you want to come back to, with why. Kept in the app only: the game has no API to
    /// add galaxy map bookmarks. Surface spots (lat / lon) are the separate <see cref="Bookmark"/> list.
    /// </summary>
    public class SystemBookmark
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string System { get; set; }
        public long Address { get; set; }
        /// <summary>Galactic coordinates (ly) for the galaxy map, when known.</summary>
        public double[] Pos { get; set; }
        /// <summary>Full body name ("Col 285 Sector AB-C d1-2 3 a"), or null for the whole system.</summary>
        public string Body { get; set; }
        public int? BodyId { get; set; }
        public string Reason { get; set; }
        public string Note { get; set; }
        public DateTime Created { get; set; } = DateTime.UtcNow;
        public DateTime Updated { get; set; } = DateTime.UtcNow;

        [JsonIgnore] public bool IsBody => !string.IsNullOrEmpty(Body);

        public bool SameSystem(long address, string name) =>
            address != 0 && Address != 0 ? Address == address : string.Equals(System, name, StringComparison.OrdinalIgnoreCase);

        public bool SameBody(LayoutBody b) =>
            b != null && IsBody && (BodyId.HasValue && BodyId.Value == b.BodyId && b.BodyId >= 0 && Address != 0 || string.Equals(Body, b.Name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The body name without the system prefix ("3 a").</summary>
        public string ShortBody => !IsBody ? null : System != null && Body.StartsWith(System + " ", StringComparison.OrdinalIgnoreCase) ? Body.Substring(System.Length + 1) : Body;

        public string Title => IsBody ? System + " · " + ShortBody : System;
    }

    /// <summary>Your system / body bookmarks, stored in %APPDATA%\ED Toolbox\system-bookmarks.json.</summary>
    public class SystemBookmarks
    {
        public static readonly string[] Reasons = { "Exobiology", "First footfall", "Valuable bodies", "Undiscovered", "Scenic", "Revisit", "Other" };

        public static SystemBookmarks Instance { get; } = new SystemBookmarks();

        private readonly object sync = new object();
        private List<SystemBookmark> list;

        public event Action Changed;

        private static string FilePath => Path.Combine(BuildStore.Folder, "system-bookmarks.json");

        private List<SystemBookmark> Items
        {
            get
            {
                lock (sync)
                {
                    if (list != null) return list;
                    try
                    {
                        list = File.Exists(FilePath) ? JsonConvert.DeserializeObject<List<SystemBookmark>>(File.ReadAllText(FilePath)) : null;
                    }
                    catch
                    {
                        // a broken file shouldn't stop the app; keep a copy so nothing is lost
                        try
                        {
                            File.Copy(FilePath, FilePath + ".bad", true);
                        }
                        catch
                        {
                            // best effort
                        }
                    }

                    list = (list ?? new List<SystemBookmark>()).Where(b => !string.IsNullOrEmpty(b?.System)).ToList();
                    return list;
                }
            }
        }

        /// <summary>For tests and previews: use this list instead of the file.</summary>
        public void UseInMemory(IEnumerable<SystemBookmark> items)
        {
            lock (sync) list = items.ToList();
            memoryOnly = true;
            Changed?.Invoke();
        }

        private bool memoryOnly;

        public List<SystemBookmark> All()
        {
            lock (sync) return Items.OrderByDescending(b => b.Updated).ToList();
        }

        public int Count
        {
            get
            {
                lock (sync) return Items.Count;
            }
        }

        public List<SystemBookmark> ForSystem(long address, string name)
        {
            lock (sync) return Items.Where(b => b.SameSystem(address, name)).OrderBy(b => b.IsBody).ThenBy(b => b.Body).ToList();
        }

        public bool Has(long address, string name)
        {
            lock (sync) return Items.Any(b => b.SameSystem(address, name));
        }

        public SystemBookmark ForBody(long address, string system, LayoutBody body)
        {
            if (body == null) return null;
            lock (sync) return Items.FirstOrDefault(b => b.SameSystem(address, system) && b.SameBody(body));
        }

        /// <summary>The whole-system bookmark (no body), if any.</summary>
        public SystemBookmark SystemOnly(long address, string name)
        {
            lock (sync) return Items.FirstOrDefault(b => b.SameSystem(address, name) && !b.IsBody);
        }

        public void Save(SystemBookmark b)
        {
            if (b == null || string.IsNullOrWhiteSpace(b.System)) return;
            b.Updated = DateTime.UtcNow;
            lock (sync)
            {
                var items = Items;
                var i = items.FindIndex(x => x.Id == b.Id);
                if (i >= 0) items[i] = b;
                else items.Add(b);
                // fill in what other bookmarks of the same system already know
                foreach (var other in items.Where(x => x.SameSystem(b.Address, b.System)))
                {
                    if (other.Pos == null && b.Pos != null) other.Pos = b.Pos;
                    if (other.Address == 0 && b.Address != 0) other.Address = b.Address;
                }

                Write();
            }

            Changed?.Invoke();
        }

        public void Remove(SystemBookmark b)
        {
            if (b == null) return;
            lock (sync)
            {
                Items.RemoveAll(x => x.Id == b.Id);
                Write();
            }

            Changed?.Invoke();
        }

        /// <summary>Coordinates found later (EDSM / Spansh lookup) for bookmarks saved without them.</summary>
        public void SetPosition(string system, double[] pos)
        {
            if (pos == null || pos.Length != 3) return;
            var changed = false;
            lock (sync)
            {
                foreach (var b in Items.Where(x => x.Pos == null && string.Equals(x.System, system, StringComparison.OrdinalIgnoreCase)))
                {
                    b.Pos = pos;
                    changed = true;
                }

                if (changed) Write();
            }

            if (changed) Changed?.Invoke();
        }

        private void Write()
        {
            if (memoryOnly) return;
            try
            {
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(list, Formatting.Indented));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch
            {
                // disk full / locked: the list stays in memory
            }
        }
    }
}
