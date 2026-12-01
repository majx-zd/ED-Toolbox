using System;
using System.Collections.Generic;

namespace EDEngineer.Models.Utils
{
    /// <summary>
    /// Cheap pre-filter for raw journal lines.
    ///
    /// The vast majority of journal lines (Scan, Music, ReceiveText, FSSSignalDiscovered, NavRoute, Status...)
    /// are irrelevant to EDEngineer. The original code fully parsed every one of them into a JObject, then
    /// re-serialized it (JObject.ToString(), indented) just to keep a copy, before even looking at the event
    /// name. Extracting the event name with a plain string scan and dropping irrelevant lines up front cuts
    /// both startup time and peak memory dramatically, since irrelevant lines are no longer kept in memory.
    /// </summary>
    public static class JournalLineFilter
    {
        private static readonly HashSet<string> relevantEvents =
            new HashSet<string>(Enum.GetNames(typeof(JournalEvent)), StringComparer.Ordinal);

        private const string EVENT_KEY = "\"event\"";

        public static bool IsRelevant(string line)
        {
            var name = GetEventName(line);
            return name != null && relevantEvents.Contains(name);
        }

        /// <summary>
        /// Returns the value of the "event" property of a journal line without parsing the JSON,
        /// or null when it can't be found.
        /// </summary>
        public static string GetEventName(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }

            var index = line.IndexOf(EVENT_KEY, StringComparison.Ordinal);
            if (index < 0)
            {
                return null;
            }

            var i = index + EVENT_KEY.Length;
            i = SkipWhitespace(line, i);
            if (i >= line.Length || line[i] != ':')
            {
                return null;
            }

            i = SkipWhitespace(line, i + 1);
            if (i >= line.Length || line[i] != '"')
            {
                return null;
            }

            var start = i + 1;
            var end = line.IndexOf('"', start);
            if (end < 0)
            {
                return null;
            }

            return line.Substring(start, end - start);
        }

        private static int SkipWhitespace(string line, int i)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i]))
            {
                i++;
            }

            return i;
        }
    }
}
