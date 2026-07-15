using CoreLibrary;
using CoreLibrary.Metrics;
using DataAccessLayer;
using Microsoft.Extensions.DependencyInjection;

// Connection string comes from appsettings.Local.json / environment variables - see AppConfig.
await using var serviceProvider = new ServiceCollection()
	.AddSingleton<IDataService, DataService>()
	.AddSingleton<IDbConnectionFactory>(_ => new DbConnectionFactory(AppConfig.SqlConnectionString))
	.BuildServiceProvider();

var dataService = serviceProvider.GetRequiredService<IDataService>();

// Outage duration is accumulated across the whole run and reported, rather than measured and
// thrown away as it was before. In the off-net arm it dominates the latency.
var connectivity = new ConnectivityTracker();

// The datagen runs on a different machine, so its clock and this one's disagree by some unknown
// amount that lands in every latency. Measure this machine's error against a clock both can see.
var clock = ClockProbe.MeasureAgainstSqlServer(AppConfig.SqlConnectionString);
ClockProbe.Report(clock);

// The session owns the run log and the shutdown hooks: the file exists immediately, and the
// summary is written on Ctrl+C, on process exit, or on normal completion - whichever comes first.
using var session = RunSession.Start("Buffering", FileName.BufferingFileName(), connectivity, clock);

// The run ends by itself, so the experiment runner never has to signal this process: it stops once
// the whole batch has been drained, or once nothing has arrived for IdleTimeout AFTER the first
// row. The idle clock does not start until that first row lands - otherwise a consumer patiently
// waiting out an off-net outage would be killed for doing exactly its job.
var stopAfter = AppConfig.StopAfterMessages;

Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User   --  Sent  --  Recv  --  Latency (ms)");
Console.WriteLine($" Waiting for {stopAfter} row(s). Stops by itself, or on Ctrl+C.");

var no = 1;
var lastRowAt = DateTime.UtcNow;
var anyReceived = false;

try
{
	while (!session.Token.IsCancellationRequested && no - 1 < stopAfter)
	{
		await connectivity.WaitForConnectivityAsync(AppConfig.OfflineRetryDelay, session.Token);

		var processed = await dataService.ReadBatchAsync(session.Log, session.Metrics, no, clock);

		// The old code did `no = await ReadData(...)` and ReadData returned 0 on an empty queue,
		// which silently reset the running count back to zero every time the queue drained.
		no += processed;

		if (processed > 0)
		{
			lastRowAt = DateTime.UtcNow;
			anyReceived = true;
			continue;
		}

		if (anyReceived && DateTime.UtcNow - lastRowAt > AppConfig.IdleTimeout)
		{
			Console.WriteLine($"No rows for {AppConfig.IdleTimeout.TotalSeconds:F0}s - " +
							  $"ending run with {no - 1} of {stopAfter} drained.");
			break;
		}

		// Nothing to do. The old loop had its delay commented out and spun the CPU flat out,
		// re-querying SQL as fast as it could.
		await Task.Delay(AppConfig.EmptyQueuePollDelay, session.Token);
	}
}
catch (OperationCanceledException)
{
	// Ctrl+C. The session has already written the summary.
}

// Complete only if the whole batch actually arrived.
session.Finish(completed: no - 1 >= stopAfter);
