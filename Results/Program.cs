using CoreLibrary;
using Results;

// Reads every run log in a folder, pairs the buffering and queuing runs per experiment condition,
// calculates the derived comparisons, and writes one consolidated results workbook.
//
//   dotnet run --project Results            <- reads the shared results folder
//   dotnet run --project Results <folder>   <- or an explicit one
//
// Defaults to the same folder the three programs write into (AppConfig.ResultsFolder), so this
// works from any working directory on any machine without being told where to look.
var folder = args.Length > 0 ? args[0] : AppConfig.ResultsFolder;

if (!Directory.Exists(folder))
{
	Console.Error.WriteLine($"No such folder: {folder}");
	return 1;
}

Console.WriteLine($"Reading run logs from: {folder}");

var records = RunLogReader.ReadFolder(folder, out var skipped);

if (records.Count == 0)
{
	Console.Error.WriteLine("No run logs with a Summary sheet were found.");

	foreach (var s in skipped)
	{
		Console.Error.WriteLine($"  skipped: {s}");
	}

	return 1;
}

var conditions = ConditionResult.Build(records);

Console.WriteLine($"Read {records.Count} run(s) across {conditions.Count} condition(s).");

foreach (var s in skipped)
{
	Console.WriteLine($"  SKIPPED: {s}");
}

// Warn loudly about conditions that cannot support the comparison the paper makes. A half-filled
// row is worse than a missing one, because it still looks like a result.
foreach (var c in conditions.Where(c => c.IsIncomplete))
{
	Console.Error.WriteLine(
		$"  INCOMPLETE: {c.Db}/{c.NetMode}/batch {c.BatchSize} has no {c.MissingWhat} run - " +
		"no latency gain can be computed for it.");
}

var output = Path.Combine(folder, $"Results_{DateTime.Now:dd-MM-yyyy_HH-mm-ss}.xlsx");
ResultsWorkbook.Write(output, conditions, records, skipped);

// The combined, LIVE-linked master: one "Results.xlsx" whose formulas read every run log in this
// folder directly, so it stays current as runs are added or re-run. This is the file to open.
var linked = LinkedResultsWorkbook.Write(folder);

Console.WriteLine();
Console.WriteLine("=== Table 1 (measured | clock-corrected) ===");
Console.WriteLine($"{"DB",-6} {"Net",-7} {"Batch",6} {"Buf (s)",9} {"Queue (s)",9} {"Gain (%)",9} | " +
				  $"{"Skew (s)",9} {"Buf* (s)",9} {"Queue* (s)",10} {"Gain* (%)",9}  Significance");

foreach (var c in conditions)
{
	if (c.IsIncomplete)
	{
		Console.WriteLine($"{c.Db,-6} {c.NetMode,-7} {c.BatchSize,6}  INCOMPLETE (no {c.MissingWhat})");
		continue;
	}

	var skewFlag = c.SkewIsMaterial ? " <-- SKEW MATERIAL" : "";

	Console.WriteLine(
		$"{c.Db,-6} {c.NetMode,-7} {c.BatchSize,6} {c.BufferingLatencyS,9:F3} {c.QueuingLatencyS,9:F3} " +
		$"{c.LatencyGainPercent,9:F2} | {c.ClockSkewS,9:F3} {c.BufferingLatencyCorrectedS,9:F3} " +
		$"{c.QueuingLatencyCorrectedS,10:F3} {c.LatencyGainCorrectedPercent,9:F2}  {c.Separation}{skewFlag}");
}

// The datagen and the fog are different machines. Say plainly when their clocks were far enough
// apart that the uncorrected numbers are partly clock error rather than transport delay.
var negative = conditions
	.Where(c => !c.IsIncomplete && (c.BufferingLatencyS < 0 || c.QueuingLatencyS < 0))
	.ToList();

if (negative.Count > 0)
{
	Console.WriteLine();
	Console.WriteLine($"IMPOSSIBLE MEASUREMENT in {negative.Count} condition(s): latency came out NEGATIVE,");
	Console.WriteLine("  i.e. messages appear to arrive before they were sent. This cannot happen, and");
	Console.WriteLine("  it is the unambiguous signature of the two machines' clocks disagreeing.");
	Console.WriteLine("  The corrected columns recover the real values. (The original code took the");
	Console.WriteLine("  ABSOLUTE VALUE here, which turned exactly this clock error into plausible");
	Console.WriteLine("  positive 'latency' and reported it as data.)");
}

var material = conditions.Where(c => c.SkewIsMaterial).ToList();

if (material.Count > 0)
{
	Console.WriteLine();
	Console.WriteLine($"WARNING: clock skew is material in {material.Count} condition(s).");
	Console.WriteLine("  The datagen and fog clocks disagreed by enough to distort the measurement.");
	Console.WriteLine("  Quote the CORRECTED (*) columns; the uncorrected ones contain clock error.");
}

var unmeasured = conditions.Count(c => double.IsNaN(c.ClockSkewS));

if (unmeasured > 0)
{
	Console.WriteLine();
	Console.WriteLine($"NOTE: {unmeasured} condition(s) have no clock offset recorded, so no");
	Console.WriteLine("  correction is possible. Runs from before the clock probe existed cannot");
	Console.WriteLine("  be corrected retrospectively - the offset was never captured.");
}

// Resource cost: what each mechanism spent to achieve the latency above.
Console.WriteLine("=== Resources (CPU / memory / power / network) ===");
Console.WriteLine($"{"Net",-7} {"Batch",6} {"Program",-10} {"CPU (s)",8} {"CPU ms/msg",11} " +
				  $"{"Peak WS (MB)",13} {"Energy (J)",11} {"Avg W",7} {"Payload (MB)",13} {"Mbps",7}");

foreach (var c in conditions)
{
	foreach (var (program, r) in new[]
			 {
				 ("Sending", c.Sending), ("Queuing", c.Queuing), ("Buffering", c.Buffering)
			 })
	{
		if (r is null)
		{
			continue;
		}

		var payloadMb = Math.Max(r.Number("Data received (payload)"), r.Number("Data sent (payload)"))
						/ 1_048_576.0;

		// Mark modelled energy inline. A CPU-time x TDP estimate must never read as measured power.
		var estimated = r.Text("Energy source").StartsWith("ESTIMATE", StringComparison.OrdinalIgnoreCase);

		Console.WriteLine(
			$"{c.NetMode,-7} {c.BatchSize,6} {program,-10} {r.Number("CPU time"),8:F2} " +
			$"{r.Number("CPU cost per message"),11:F3} " +
			$"{r.Number("Peak working set") / 1_048_576.0,13:F1} " +
			$"{r.Number("Energy"),11:F2}{(estimated ? "*" : " ")} " +
			$"{r.Number("Average power"),6:F2} {payloadMb,13:F2} " +
			$"{r.Number("Throughput (wall clock)"),7:F2}");
	}
}

if (records.Any(r => r.Text("Energy source").StartsWith("ESTIMATE", StringComparison.OrdinalIgnoreCase)))
{
	Console.WriteLine();
	Console.WriteLine("  * Energy is a MODEL (CPU-time x assumed TDP), not a measurement.");
	Console.WriteLine("    Do not report it as measured power. Only rows whose Energy source says");
	Console.WriteLine("    MEASURED come from the CPU's own RAPL counter.");
}

Console.WriteLine();
Console.WriteLine("  NOTE: NIC counters are host-wide, not per-process - they bound the run's");
Console.WriteLine("        network load rather than isolate it. Payload figures are exact.");

Console.WriteLine();
Console.WriteLine($"Written: {output}");
Console.WriteLine("  Sheet 'Table1'     - the paper's results table (latency, gain, clock-corrected)");
Console.WriteLine("  Sheet 'Resources'  - CPU, memory, power and network, per program per condition");
Console.WriteLine("  Sheet 'AllMetrics' - every metric x every program (derived from RunSummary,");
Console.WriteLine("                       so nothing collected can go missing here)");
Console.WriteLine("  Sheet 'Runs'       - which files were read, and which were skipped");

Console.WriteLine();
Console.WriteLine($"Combined master (LIVE links to {linked.Linked} run log(s)): {linked.OutputPath}");
Console.WriteLine("  Sheet 'RunData'    - one row per run log; every measured cell is an external");
Console.WriteLine("                       formula reading that file's Summary directly (VLOOKUP by name)");
Console.WriteLine("  Sheet 'MainResults'- per (NetMode x BatchSize) cell, aggregated from RunData by formula");
Console.WriteLine("  Keep Results.xlsx in this folder alongside the run logs - the links are relative.");
Console.WriteLine("  Excel may ask to 'Enable/Update links' on open; allow it to refresh from the files.");

return 0;
