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

Console.WriteLine();
Console.WriteLine($"Written: {output}");
Console.WriteLine("  Sheet 'Table1'     - the paper's results table, with a significance column");
Console.WriteLine("  Sheet 'AllMetrics' - every metric x every program (Sending/Queuing/Buffering)");
Console.WriteLine("  Sheet 'Runs'       - which files were read, and which were skipped");

return 0;
