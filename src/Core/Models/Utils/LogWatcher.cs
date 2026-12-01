using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Timers;
using EDEngineer.Models.Utils.Json;
using Newtonsoft.Json.Linq;
using NodaTime;

namespace EDEngineer.Models.Utils
{
    public class LogWatcher : IDisposable
    {
        public const string DEFAULT_COMMANDER_NAME = "Default";
        private const string LOG_FILE_PATTERN = "Journal.*.log";

        private readonly string logDirectory;
        private FileSystemWatcher watcher;
        private Timer periodicRefresher;

        private readonly Dictionary<string, long> positions = new Dictionary<string, long>();
        private readonly Dictionary<string, FileInfo> fileInfos = new Dictionary<string, FileInfo>();
        private readonly Dictionary<string, string> fileCommanders = new Dictionary<string, string>();

        public LogWatcher(string logDirectory)
        {
            this.logDirectory = logDirectory;
        }

        public void InitiateWatch(Action<Tuple<string, List<string>>> callback)
        {
            if (watcher != null)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
                watcher = null;
            }

            periodicRefresher?.Stop();
            periodicRefresher?.Dispose();

            if (!Directory.Exists(logDirectory))
            {
                return;
            }

            watcher = new FileSystemWatcher
            {
                Path = logDirectory + Path.DirectorySeparatorChar,
                Filter = LOG_FILE_PATTERN,
                EnableRaisingEvents = true,
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime
            };

            void OnFileEvent(object o, FileSystemEventArgs e)
            {
                try
                {
                    // callbackLock (watcher threads only) keeps batches in file order; readLock is released
                    // before the callback so the UI thread can never deadlock against a watcher thread that
                    // is waiting on Dispatcher.Invoke.
                    lock (callbackLock)
                    {
                        Tuple<string, List<string>> lines;
                        lock (readLock)
                        {
                            lines = ReadNewLines(e.FullPath);
                        }

                        if (lines.Item2.Count > 0)
                        {
                            callback(lines);
                        }
                    }
                }
                catch (IOException)
                {
                    // file briefly locked/rotated by the game: the next change notification will pick it up
                }
            }

            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;

            InitPeriodicRefresh();
        }

        private FileInfo mostRecentLogFile;
        private void InitPeriodicRefresh()
        {
            periodicRefresher = new Timer
            {
                Interval = 2000,
                AutoReset = true
            };

            mostRecentLogFile = Directory
                .GetFiles(logDirectory)
                .Where(f => f != null &&
                            Path.GetFileName(f).StartsWith("Journal.") &&
                            Path.GetFileName(f).EndsWith(".log"))
                .Select(f => fileInfos.GetOrAdd(f, k => new FileInfo(k)))
                .OrderByDescending(f => f.CreationTimeUtc)
                .FirstOrDefault();

            periodicRefresher.Elapsed +=
                (o, e) =>
                {
                    if (mostRecentLogFile != null)
                    {
                        mostRecentLogFile.IsReadOnly = false;
                        mostRecentLogFile.Refresh();
                    }
                };

            periodicRefresher.Start();
        }

        private readonly object readLock = new object();
        private readonly object callbackLock = new object();

        /// <summary>
        /// Reads the lines appended to a journal file since the last call.
        ///
        /// Changes vs. the original implementation:
        ///  - only journal lines with an event EDEngineer actually handles are returned (see JournalLineFilter),
        ///    so the full history of irrelevant events is never held in memory;
        ///  - only complete lines are consumed: a line the game is still writing is left for the next read
        ///    instead of being read half-written (and then lost, as the position used to jump to EOF);
        ///  - calls are serialized (FileSystemWatcher raises events concurrently on thread-pool threads).
        /// </summary>
        public Tuple<string, List<string>> ReadLinesWithoutLock(string file)
        {
            lock (readLock)
            {
                return ReadNewLines(file);
            }
        }

        private Tuple<string, List<string>> ReadNewLines(string file)
        {
            if (!File.Exists(file))
            {
                return Tuple.Create(DEFAULT_COMMANDER_NAME, new List<string>());
            }

            var gameLogLines = new List<string>();
            var watchForLoadGameEvent = !fileCommanders.ContainsKey(file);

            byte[] buffer;
            long startPosition;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                positions.TryGetValue(file, out startPosition);
                if (startPosition > stream.Length)
                {
                    startPosition = 0; // file was truncated/replaced
                }

                var toRead = stream.Length - startPosition;
                if (toRead <= 0)
                {
                    return Tuple.Create(fileCommanders.TryGetValue(file, out var c) ? c : DEFAULT_COMMANDER_NAME, gameLogLines);
                }

                stream.Seek(startPosition, SeekOrigin.Begin);
                buffer = new byte[toRead];
                var read = 0;
                while (read < buffer.Length)
                {
                    var n = stream.Read(buffer, read, buffer.Length - read);
                    if (n <= 0)
                    {
                        break;
                    }

                    read += n;
                }

                if (read < buffer.Length)
                {
                    Array.Resize(ref buffer, read);
                }
            }

            // only consume up to the last complete line
            var lastNewLine = Array.LastIndexOf(buffer, (byte)'\n');
            if (lastNewLine < 0)
            {
                return Tuple.Create(fileCommanders.TryGetValue(file, out var c) ? c : DEFAULT_COMMANDER_NAME, gameLogLines);
            }

            var offset = 0;
            if (startPosition == 0 && buffer.Length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
            {
                offset = 3; // UTF-8 BOM
            }

            var text = Encoding.UTF8.GetString(buffer, offset, Math.Max(0, lastNewLine + 1 - offset));

            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    if (watchForLoadGameEvent)
                    {
                        if (VersionIsBeta(line))
                        {
                            fileCommanders.Remove(file);
                            return Tuple.Create(DEFAULT_COMMANDER_NAME, new List<string>());
                        }

                        if (line.Contains($@"""event"":""{JournalEvent.LoadGame}"""))
                        {
                            try
                            {
                                var data = JObject.Parse(line);
                                fileCommanders[file] = (string)data["Commander"];
                            }
                            catch
                            {
                                fileCommanders[file] = DEFAULT_COMMANDER_NAME;
                            }

                            watchForLoadGameEvent = false;
                        }
                    }

                    if (JournalLineFilter.IsRelevant(line))
                    {
                        gameLogLines.Add(line);
                    }
                }
            }

            positions[file] = startPosition + lastNewLine + 1;

            if (!fileCommanders.TryGetValue(file, out var commanderName))
            {
                commanderName = DEFAULT_COMMANDER_NAME;
            }

            if (mostRecentLogFile != null && file != mostRecentLogFile.FullName)
            {
                mostRecentLogFile = new FileInfo(file);
            }

            return Tuple.Create(commanderName, gameLogLines);
        }

        /// <summary>
        /// Chronological sort key for journal file names. Name order is NOT chronological across the 2022
        /// filename format change ("Journal.220101123456.01.log" sorts after "Journal.2022-06-01T...log"),
        /// which made older dumps overwrite newer ones on a full reload.
        /// </summary>
        public static string JournalSortKey(string path)
        {
            var name = Path.GetFileName(path) ?? string.Empty;
            // new: Journal.2026-11-28T225600.01.log  old: Journal.170403201234.01.log
            var core = name.StartsWith("Journal.") ? name.Substring("Journal.".Length) : name;
            if (core.EndsWith(".log"))
            {
                core = core.Substring(0, core.Length - ".log".Length);
            }

            var parts = core.Split('.');
            var stamp = parts[0];
            var part = parts.Length > 1 ? parts[1] : "00";

            string digits;
            if (stamp.Length >= 10 && stamp[4] == '-')
            {
                digits = new string(stamp.Where(char.IsDigit).ToArray()); // yyyyMMddHHmmss
            }
            else if (stamp.Length == 12 && stamp.All(char.IsDigit))
            {
                digits = "20" + stamp;
            }
            else
            {
                try
                {
                    digits = File.GetLastWriteTimeUtc(path).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                }
                catch
                {
                    digits = stamp;
                }
            }

            return digits.PadRight(14, '0') + "." + part;
        }

        private static bool VersionIsBeta(string line)
        {
            var lowered = line.ToLower(CultureInfo.InvariantCulture);
            return lowered.Contains(@"""event"":""fileheader""") && lowered.Contains("beta");
        }

        public static string ManualChangesDirectory { get; } = IO.GetManualChangesDirectory();

        public Dictionary<string, List<string>> RetrieveAllLogs()
        {
            var gameLogLines = new Dictionary<string, List<string>>();
            if (logDirectory != null && Directory.Exists(logDirectory))
            {
                // ED Toolbox: the game writes a full "Materials" snapshot at every login (counts are absolute), so only
                // the files from the latest snapshot on are needed, not years of history. Walk back from the newest file.
                var files = Directory.GetFiles(logDirectory)
                                     .Where(f => f != null && Path.GetFileName(f).StartsWith("Journal.") && Path.GetFileName(f).EndsWith(".log"))
                                     .OrderBy(JournalSortKey, StringComparer.Ordinal).ToList();
                var picked = new List<Tuple<string, List<string>>>();
                string newest = null;
                for (var i = files.Count - 1; i >= 0; i--)
                {
                    var fileContents = ReadLinesWithoutLock(files[i]);
                    if (fileContents.Item1 == DEFAULT_COMMANDER_NAME)
                    {
                        continue;
                    }

                    newest = newest ?? fileContents.Item1;
                    picked.Insert(0, fileContents);
                    if (fileContents.Item1 == newest && fileContents.Item2.Any(l => l.IndexOf("\"event\":\"Materials\"", StringComparison.Ordinal) >= 0))
                    {
                        break;
                    }
                }

                foreach (var fileContents in picked)
                {
                    if (gameLogLines.ContainsKey(fileContents.Item1))
                    {
                        gameLogLines[fileContents.Item1].AddRange(fileContents.Item2);
                    }
                    else
                    {
                        gameLogLines[fileContents.Item1] = fileContents.Item2;
                    }
                }
            }

            var commandersInGame = gameLogLines.Keys.ToHashSet();

            // ED Toolbox: counts come only from the game's journals; manual +/- changes are no longer replayed
            // (the manualChanges.*.json files are left untouched on disk).
            foreach (var file in Enumerable.Empty<string>())
            {
                var fileName = Path.GetFileName(file);
                var manualChangesCommander = fileName.Substring("manualChanges.".Length);

                string commanderName;

                if (manualChangesCommander == "json") // manualChanges.json
                {
                    commanderName = gameLogLines.Keys.FirstOrDefault(k => k != DEFAULT_COMMANDER_NAME) ?? DEFAULT_COMMANDER_NAME;
                }
                else // manualChanges.Hg.Json
                {
                    commanderName = manualChangesCommander
                        .Substring(0, manualChangesCommander.Length - ".json".Length)
                        .Desanitize();

                }

                // if there's commanders found in the logs and none of them corresponds to the current commander's manualChange, then skip it
                if (commandersInGame.Any() && commandersInGame.All(x => x != commanderName))
                {
                    continue;
                }

                var content = File.ReadLines(file).Where(JournalLineFilter.IsRelevant).ToList();

                if (!gameLogLines.ContainsKey(commanderName))
                {
                    gameLogLines[commanderName] = content;
                }
                else
                {
                    gameLogLines[commanderName].AddRange(content);
                }

                // migrate old manualChanges.json files to new one:
                if (manualChangesCommander == "json")
                {
                    File.Move(file, Path.Combine(ManualChangesDirectory, $"manualChanges.{commanderName.Sanitize()}.json"));
                    File.Delete(file);
                }
            }

            return gameLogLines;
        }

        public void Dispose()
        {
            periodicRefresher?.Dispose();
            watcher?.Dispose();
        }

        public Dictionary<string, List<string>> GetFilesContentFrom(Instant? latestInstant)
        {
            if (latestInstant.HasValue && logDirectory != null && Directory.Exists(logDirectory))
            {
                var files = Directory.GetFiles(logDirectory)
                                     .Where(
                                         f =>
                                             f != null && Path.GetFileName(f).StartsWith("Journal.") &&
                                             Path.GetFileName(f).EndsWith(".log")).Select(f => new FileInfo(f))
                                     .OrderByDescending(f => f.LastWriteTimeUtc)
                                     .ToList();

                var moreRecentFiles =
                    files.TakeWhile((f, i) => i == 0 || f.LastWriteTimeUtc > latestInstant.Value.ToDateTimeUtc() ||
                                              files[i - 1].LastWriteTimeUtc > latestInstant.Value.ToDateTimeUtc())
                         .ToList();

                if (moreRecentFiles.Any())
                {
                    // apply oldest first (was newest first, so older events were replayed over newer ones)
                    return moreRecentFiles.OrderBy(f => JournalSortKey(f.FullName), StringComparer.Ordinal)
                                          .Select(f => ReadLinesWithoutLock(f.FullName)).Aggregate(
                        new Dictionary<string, List<string>>(),
                        (current, content) =>
                        {
                            if (current.ContainsKey(content.Item1))
                            {
                                current[content.Item1].AddRange(content.Item2);
                            }
                            else
                            {
                                current[content.Item1] = content.Item2;
                            }

                            return current;
                        });
                }

                if (files.Any())
                {
                    var content =
                        ReadLinesWithoutLock(files.OrderByDescending(f => f.LastWriteTimeUtc).First().FullName);
                    return new Dictionary<string, List<string>>
                    {
                        [content.Item1] = content.Item2
                    };
                }
            }

            return new Dictionary<string, List<string>>();
        }
    }
}