using System.Collections.Generic;
using Newtonsoft.Json;
using NodaTime;

namespace EDEngineer.Models.Utils
{
    /// <summary>
    /// Applies raw journal lines to a commander state.
    ///
    /// Replaces the original CommanderViewModel.ApplyEventsToSate, which deserialized every line (relevant or not),
    /// materialized the whole list, kept every entry in State.Operations and re-sorted the cargo after each change.
    /// </summary>
    public static class JournalReplay
    {
        /// <returns>the most recent timestamp applied (or <paramref name="lastUpdate"/> if nothing newer)</returns>
        public static Instant Apply(State.State state, IEnumerable<string> lines, JsonSerializerSettings settings, Instant lastUpdate)
        {
            var threshold = lastUpdate;
            var latest = lastUpdate;

            state.Cargo.InitLoad(); // one sort for the whole batch instead of one per change
            try
            {
                foreach (var line in lines)
                {
                    if (!JournalLineFilter.IsRelevant(line))
                    {
                        continue;
                    }

                    var entry = JsonConvert.DeserializeObject<JournalEntry>(line, settings);
                    if (entry?.Relevant != true || entry.Timestamp < threshold)
                    {
                        continue;
                    }

                    entry.JournalOperation.Mutate(state);
                    if (entry.Timestamp > latest)
                    {
                        latest = entry.Timestamp;
                    }
                }
            }
            finally
            {
                state.Cargo.CompleteLoad();
            }

            return latest;
        }
    }
}
