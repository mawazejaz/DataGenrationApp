using System.Diagnostics;
using CoreLibrary;
using ExperimentRunner;

// Unattended experiment matrix.
//
//   dotnet run --project ExperimentRunner              run the matrix
//   dotnet run --project ExperimentRunner -- unblock   clear a stale firewall rule and exit
//
// Every scenario is listed up front in scenarios.txt next to the results. The run works down that
// file one scenario at a time, marks each DONE as it finishes, and - if stopped - resumes from the
// first scenario still PENDING. So it can be launched once and left: an interrupted night (reboot,
// Ctrl+C, crash) picks up exactly where it stopped instead of starting over.
//
// Off-net runs need an ELEVATED terminal (they add and remove a Windows Firewall rule).

if (args.Length > 0 && args[0].Equals("unblock", StringComparison.OrdinalIgnoreCase))
{
	CloudLinkBreaker.ForceUnblock();
	return 0;
}

var batchSizes = ExperimentConfig.BatchSizes;
var repetitions = ExperimentConfig.Repetitions;
var netModes = ExperimentConfig.NetModes;
var resultsFolder = AppConfig.ResultsFolder;
var betweenRuns = ExperimentConfig.BetweenRuns;

Console.WriteLine("=================================================================");
Console.WriteLine(" EXPERIMENT MATRIX");
Console.WriteLine("=================================================================");
Console.WriteLine($" Batch sizes : {string.Join(", ", batchSizes)}");
Console.WriteLine($" Repetitions : {repetitions}");
Console.WriteLine($" Net modes   : {string.Join(", ", netModes)}");
Console.WriteLine($" Between runs: {(betweenRuns > TimeSpan.Zero ? $"{betweenRuns.TotalMinutes:F0} min gap" : "back-to-back (next starts once both receivers finish)")}");
Console.WriteLine($" Results     : {resultsFolder}");
Console.WriteLine($" Outage      : random {ExperimentConfig.OutageMin.TotalSeconds:F0}" +
				  $"-{ExperimentConfig.OutageMax.TotalSeconds:F0} s (off-net only)");
Console.WriteLine();

var needsElevation = netModes.Contains("OffNet", StringComparer.OrdinalIgnoreCase);

if (needsElevation && !CloudLinkBreaker.IsElevated())
{
	Console.Error.WriteLine("OffNet runs add a Windows Firewall rule, which needs an ELEVATED terminal.");
	Console.Error.WriteLine("Re-run this from an Administrator prompt, or set NetModes=OnNet to skip them.");
	Console.Error.WriteLine();
	Console.Error.WriteLine("Refusing to continue: silently skipping the block would produce ON-NET data");
	Console.Error.WriteLine("labelled OffNet, which is worse than not running at all.");
	return 1;
}

// The scenario file IS the plan and the progress. Written once listing every scenario, worked top
// to bottom, each line flipped to DONE the moment it finishes, and resumed at the first PENDING
// line if the run is restarted. One file, no second manifest to keep in step.
var scenarios = ScenarioPlan.LoadOrCreate(resultsFolder, netModes, batchSizes, repetitions);
var scenarioFile = Path.Combine(resultsFolder, ScenarioPlan.FileName);

Console.WriteLine($" Scenarios   : {scenarios.Total} listed in {scenarioFile}");

if (scenarios.DoneCount > 0)
{
	Console.WriteLine($" Resuming    : {scenarios.DoneCount} already DONE, " +
					  $"{scenarios.Total - scenarios.DoneCount} still to run.");
}

// If config now describes a different matrix than the file on disk, the FILE wins - say so plainly,
// so a config change that appears to do nothing has a visible explanation (delete the file to apply).
var expected = new HashSet<string>(
	from m in netModes
	from b in batchSizes
	from r in Enumerable.Range(1, repetitions)
	select new RunSpec(m, b, r).Key,
	StringComparer.OrdinalIgnoreCase);

var actual = new HashSet<string>(
	scenarios.Entries.Select(e => e.Spec.Key), StringComparer.OrdinalIgnoreCase);

if (!expected.SetEquals(actual))
{
	Console.WriteLine();
	Console.WriteLine($" NOTE: {ScenarioPlan.FileName} lists {actual.Count} scenario(s); the current config would");
	Console.WriteLine($"       generate {expected.Count}. The FILE is being used. Delete it to regenerate from config.");
}

var toRun = scenarios.Pending.Select(e => e.Spec).ToList();
var remaining = toRun.Count;
var gapTotal = TimeSpan.FromTicks(betweenRuns.Ticks * Math.Max(0, remaining - 1));

Console.WriteLine(betweenRuns > TimeSpan.Zero
	? $" To run now  : {remaining}  (~{gapTotal.TotalHours:F1} h of gaps alone between them)"
	: $" To run now  : {remaining}  (back-to-back, no gaps)");
Console.WriteLine();

if (remaining == 0)
{
	Console.WriteLine("Every scenario is already DONE. Nothing to run.");
	Console.WriteLine("Delete the scenario file to start a fresh matrix, or build the workbook:");
	Console.WriteLine("   dotnet run --project Results");
	return 0;
}

using var breaker = needsElevation ? CloudLinkBreaker.Create() : null;
using var shutdown = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
	e.Cancel = true;
	Console.WriteLine();
	Console.WriteLine("Stopping after the current run. (Ctrl+C again to abort immediately.)");
	shutdown.Cancel();
};

var executor = new RunExecutor(resultsFolder, breaker);
var overall = Stopwatch.StartNew();
var doneNow = 0;
var failed = 0;

for (var i = 0; i < toRun.Count; i++)
{
	if (shutdown.IsCancellationRequested)
	{
		break;
	}

	var spec = toRun[i];

	Console.WriteLine();
	Console.WriteLine("-----------------------------------------------------------------");
	Console.WriteLine($" RUN {spec.Key}   ({i + 1} of {remaining} this session)");
	Console.WriteLine($" elapsed {overall.Elapsed:hh\\:mm\\:ss}");
	Console.WriteLine("-----------------------------------------------------------------");

	try
	{
		var ok = await executor.RunAsync(spec, shutdown.Token);

		if (ok)
		{
			// Marked DONE the instant it finishes, so a crash before the next run cannot lose it.
			// A failed or interrupted run stays PENDING and is retried on the next pass rather than
			// leaving a silent hole in the matrix.
			scenarios.MarkDone(spec, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
			doneNow++;
		}
		else
		{
			failed++;
			Console.Error.WriteLine($" RUN {spec.Key} did NOT complete - stays PENDING, retried next pass.");
		}
	}
	catch (OperationCanceledException)
	{
		break;
	}
	catch (Exception ex)
	{
		failed++;
		Console.Error.WriteLine($" RUN {spec.Key} FAILED: {ex.Message}");
	}

	// One scenario just finished - do NOT stop here. If more scenarios remain, wait the fixed gap
	// and then continue with the next one. The wait is skipped only after the very last scenario
	// (nothing left to pace) or once Ctrl+C has been pressed.
	var moreToRun = i < toRun.Count - 1;

	if (moreToRun && betweenRuns > TimeSpan.Zero && !shutdown.IsCancellationRequested)
	{
		var resumesAt = DateTime.Now + betweenRuns;

		Console.WriteLine();
		Console.WriteLine($" scenario complete - waiting {betweenRuns.TotalMinutes:F0} min, then continuing with the next.");
		Console.WriteLine($"   next run at {resumesAt:HH:mm:ss}   ({doneNow + failed} of {remaining} done this session)");
		Console.WriteLine("   (Ctrl+C to stop; resumes from the next PENDING scenario next time.)");

		try
		{
			await Task.Delay(betweenRuns, shutdown.Token);
		}
		catch (OperationCanceledException)
		{
			break;
		}
	}
}

// Whatever happened, the cloud link must be open when we leave.
breaker?.Unblock();

Console.WriteLine();
Console.WriteLine("=================================================================");
Console.WriteLine($" Completed this session : {doneNow}");
Console.WriteLine($" Failed / incomplete    : {failed}");
Console.WriteLine($" Total DONE overall     : {scenarios.DoneCount} of {scenarios.Total}");
Console.WriteLine($" Elapsed                : {overall.Elapsed:hh\\:mm\\:ss}");
Console.WriteLine("=================================================================");

if (scenarios.DoneCount < scenarios.Total)
{
	Console.WriteLine(" Re-run this command to continue from the next PENDING scenario.");
}
else
{
	Console.WriteLine(" All scenarios DONE. Now build the compiled workbook:");
	Console.WriteLine("   dotnet run --project Results");
}

return failed > 0 ? 1 : 0;
