using System.Globalization;

namespace ExperimentRunner
{
    /// <summary>
    /// The full list of scenarios, kept as a plain-text file next to the results so the run is
    /// transparent and resumable. Every scenario is written up front as PENDING; each is flipped to
    /// DONE the moment it completes. Interrupt the run and the same file, read back, resumes at the
    /// first scenario still PENDING - nothing is repeated and nothing is skipped.
    ///
    /// The file IS the plan once it exists: it is authoritative over config. Re-shape the matrix
    /// (batch sizes, reps, net modes) by DELETING the file so it regenerates, not by editing config
    /// alone - a half-finished matrix is worth more than one silently rewritten mid-run.
    /// </summary>
    public sealed class ScenarioPlan
    {
        public const string FileName = "scenarios.txt";

        private const string PendingLabel = "PENDING";
        private const string DoneLabel = "DONE";

        private readonly string _path;
        private readonly List<Entry> _entries;

        public sealed class Entry
        {
            public Entry(RunSpec spec, bool isDone, string? completedAt = null)
            {
                Spec = spec;
                IsDone = isDone;
                CompletedAt = completedAt;
            }

            public RunSpec Spec { get; }
            public bool IsDone { get; set; }
            public string? CompletedAt { get; set; }
        }

        private ScenarioPlan(string path, List<Entry> entries)
        {
            _path = path;
            _entries = entries;
        }

        public IReadOnlyList<Entry> Entries => _entries;
        public int Total => _entries.Count;
        public int DoneCount => _entries.Count(e => e.IsDone);

        /// <summary>The scenarios still to run, in file order.</summary>
        public IEnumerable<Entry> Pending => _entries.Where(e => !e.IsDone);

        /// <summary>
        /// Loads the scenario file if it exists (resuming an interrupted matrix), or writes a fresh
        /// one listing every scenario as PENDING. The order is net mode, then batch size, then rep.
        /// </summary>
        public static ScenarioPlan LoadOrCreate(
            string folder, string[] netModes, int[] batchSizes, int repetitions)
        {
            var path = Path.Combine(folder, FileName);

            if (File.Exists(path))
            {
                return new ScenarioPlan(path, Parse(File.ReadAllLines(path)));
            }

            var entries = new List<Entry>();

            foreach (var mode in netModes)
            {
                foreach (var batch in batchSizes)
                {
                    for (var rep = 1; rep <= repetitions; rep++)
                    {
                        entries.Add(new Entry(new RunSpec(mode, batch, rep), isDone: false));
                    }
                }
            }

            var plan = new ScenarioPlan(path, entries);
            plan.Save();
            return plan;
        }

        /// <summary>
        /// Flip one scenario to DONE and rewrite the file immediately, so a crash right after a run
        /// still leaves that run recorded as finished rather than repeating it next time.
        /// </summary>
        public void MarkDone(RunSpec spec, string completedAt)
        {
            var entry = _entries.FirstOrDefault(
                e => e.Spec.Key.Equals(spec.Key, StringComparison.OrdinalIgnoreCase));

            if (entry is null)
            {
                return;
            }

            entry.IsDone = true;
            entry.CompletedAt = completedAt;
            Save();
        }

        private void Save()
        {
            var lines = new List<string>
            {
                "# Experiment scenarios. One per line: STATUS  NetMode  BatchSize  Rep  [completed]",
                "# STATUS is PENDING or DONE. The run works top to bottom, marking each DONE as it",
                "# finishes, and resumes at the first PENDING line if restarted. Delete this file to",
                "# regenerate the whole matrix from config.",
            };

            foreach (var e in _entries)
            {
                var status = e.IsDone ? DoneLabel : PendingLabel;
                var tail = e.IsDone && e.CompletedAt is not null ? $"\t{e.CompletedAt}" : "";
                lines.Add($"{status}\t{e.Spec.NetMode}\t{e.Spec.BatchSize}\t{e.Spec.Repetition}{tail}");
            }

            // Write to a temp file then move over the real one, so an interrupted write (power loss
            // mid-save) can never leave a half-written, corrupt plan.
            var tmp = _path + ".tmp";
            File.WriteAllLines(tmp, lines);
            File.Move(tmp, _path, overwrite: true);
        }

        private static List<Entry> Parse(IEnumerable<string> lines)
        {
            var entries = new List<Entry>();

            foreach (var raw in lines)
            {
                var line = raw.Trim();

                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;  // blank line or comment
                }

                var parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                if (parts.Length < 4)
                {
                    continue;  // not a scenario line
                }

                var isDone = parts[0].Equals(DoneLabel, StringComparison.OrdinalIgnoreCase);
                var netMode = parts[1];

                if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var batch) ||
                    !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rep))
                {
                    continue;  // malformed - skip rather than guess
                }

                entries.Add(new Entry(
                    new RunSpec(netMode, batch, rep),
                    isDone,
                    completedAt: parts.Length > 4 ? parts[4] : null));
            }

            return entries;
        }
    }
}
