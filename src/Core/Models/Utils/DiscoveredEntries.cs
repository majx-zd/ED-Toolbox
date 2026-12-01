using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace EDEngineer.Models.Utils
{
    /// <summary>
    /// Ingredients learnt from the journal (not in this build's entryData.json, see ItemNameConverter.Register)
    /// are remembered between runs in discoveredEntries.json, so they keep their name and tab even when the
    /// state is restored from aggregation.json.
    /// </summary>
    public static class DiscoveredEntries
    {
        private static string FilePath => Path.Combine(LogWatcher.ManualChangesDirectory, "discoveredEntries.json");

        public static void Load(List<EntryData> entryDatas)
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                var discovered = JsonConvert.DeserializeObject<List<EntryData>>(File.ReadAllText(FilePath)) ?? new List<EntryData>();
                foreach (var data in discovered)
                {
                    if (string.IsNullOrEmpty(data?.Name) || string.IsNullOrEmpty(data.FormattedName))
                    {
                        continue;
                    }

                    // an official entry now exists (newer entryData.json): drop the learnt one
                    if (entryDatas.Any(e => e.Name == data.Name || (e.FormattedName == data.FormattedName && e.Kind == data.Kind)))
                    {
                        continue;
                    }

                    data.Discovered = true;
                    data.Unused = true;
                    data.SettlementType = data.SettlementType ?? new string[0];
                    data.BuildingType = data.BuildingType ?? new string[0];
                    data.ContainerType = data.ContainerType ?? new string[0];
                    entryDatas.Add(data);
                }
            }
            catch
            {
                // corrupted file: entries will simply be re-discovered from the journal
            }
        }

        public static void Save(List<EntryData> entryDatas)
        {
            try
            {
                var discovered = entryDatas.Where(e => e.Discovered).ToList();
                if (discovered.Count == 0 && !File.Exists(FilePath))
                {
                    return;
                }

                File.WriteAllText(FilePath, JsonConvert.SerializeObject(discovered, Formatting.Indented, new JsonSerializerSettings
                {
                    NullValueHandling = NullValueHandling.Ignore
                }));
            }
            catch
            {
                // non critical
            }
        }
    }
}
