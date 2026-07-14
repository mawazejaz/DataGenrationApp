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
Console.WriteLine("=== Table 1 ===");
Console.WriteLine($"{"DB",-6} {"Net",-7} {"Batch",6} {"Buf (s)",10} {"Queue (s)",10} {"Gain (s)",10} {"Gain (%)",9}  Significance");

foreach (var c in conditions)
{
	if (c.IsIncomplete)
	{
		Console.WriteLine($"{c.Db,-6} {c.NetMode,-7} {c.BatchSize,6}  INCOMPLETE (no {c.MissingWhat})");
		continue;
	}

	Console.WriteLine(
		$"{c.Db,-6} {c.NetMode,-7} {c.BatchSize,6} {c.BufferingLatencyS,10:F3} {c.QueuingLatencyS,10:F3} " +
		$"{c.LatencyGainS,10:F3} {c.LatencyGainPercent,9:F2}  {c.Separation}");
}

Console.WriteLine();
Console.WriteLine($"Written: {output}");
Console.WriteLine("  Sheet 'Table1'     - the paper's results table, with a significance column");
Console.WriteLine("  Sheet 'AllMetrics' - every metric x every program (Sending/Queuing/Buffering)");
Console.WriteLine("  Sheet 'Runs'       - which files were read, and which were skipped");

return 0;
