using System.Diagnostics;
using CoreLibrary;
using ExperimentRunner;

// Unattended experiment matrix.
//
//   dotnet run --project ExperimentRunner              run the matrix
//   dotnet run --project ExperimentRunner -- unblock   clear a stale firewall rule and exit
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
var manifestPath = Path.Combine(resultsFolder, "runs-completed.txt");

Console.WriteLine("=================================================================");
Console.WriteLine(" EXPERIMENT MATRIX");
Console.WriteLine("=================================================================");
Console.WriteLine($" Batch sizes : {string.Join(", ", batchSizes)}");
Console.WriteLine($" Repetitions : {repetitions}");
Console.WriteLine($" Net modes   : {string.Join(", ", netModes)}");
Console.WriteLine($" Total runs  : {batchSizes.Length * repetitions * netModes.Length}");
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

// Resumable: a completed run is never repeated, so an interrupted night picks up exactly where it
// stopped rather than starting the matrix over.
var completed = File.Exists(manifestPath)
	? new HashSet<string>(File.ReadAllLines(manifestPath), StringComparer.OrdinalIgnoreCase)
	: new HashSet<string>(StringComparer.OrdinalIgnoreCase);

if (completed.Count > 0)
{
	Console.WriteLine($"Resuming: {completed.Count} run(s) already done, skipping those.");
	Console.WriteLine();
}

var plan = new List<RunSpec>();

foreach (var mode in netModes)
{
	foreach (var batch in batchSizes)
	{
		for (var rep = 1; rep <= repetitions; rep++)
		{
			plan.Add(new RunSpec(mode, batch, rep));
		}
	}
}

var remaining = plan.Count(p => !completed.Contains(p.Key));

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

foreach (var spec in plan)
{
	if (shutdown.IsCancellationRequested)
	{
		break;
	}

	if (completed.Contains(spec.Key))
	{
		continue;
	}

	Console.WriteLine();
	Console.WriteLine("-----------------------------------------------------------------");
	Console.WriteLine($" RUN {spec.Key}   ({doneNow + failed + 1} of {remaining} this session)");
	Console.WriteLine($" elapsed {overall.Elapsed:hh\\:mm\\:ss}");
	Console.WriteLine("-----------------------------------------------------------------");

	try
	{
		var ok = await executor.RunAsync(spec, shutdown.Token);

		if (ok)
		{
			// Only a run that actually completed is recorded, so a failed or interrupted one is
			// retried on the next pass instead of leaving a silent hole in the matrix.
			File.AppendAllLines(manifestPath, new[] { spec.Key });
			completed.Add(spec.Key);
			doneNow++;
		}
		else
		{
			failed++;
			Console.Error.WriteLine($" RUN {spec.Key} did NOT complete - it will be retried next pass.");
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
}

// Whatever happened, the cloud link must be open when we leave.
breaker?.Unblock();

Console.WriteLine();
Console.WriteLine("=================================================================");
Console.WriteLine($" Completed this session : {doneNow}");
Console.WriteLine($" Failed / incomplete    : {failed}");
Console.WriteLine($" Total done overall     : {completed.Count} of {plan.Count}");
Console.WriteLine($" Elapsed                : {overall.Elapsed:hh\\:mm\\:ss}");
Console.WriteLine("=================================================================");

if (completed.Count < plan.Count)
{
	Console.WriteLine(" Re-run this command to continue where it left off.");
}
else
{
	Console.WriteLine(" Matrix complete. Now build the compiled workbook:");
	Console.WriteLine("   dotnet run --project Results");
}

return failed > 0 ? 1 : 0;
