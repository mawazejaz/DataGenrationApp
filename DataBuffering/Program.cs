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

Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User   --  Sent  --  Recv  --  Latency (ms)");
Console.WriteLine(" Press Ctrl+C to finish the run and write the summary.");

var no = 1;

try
{
	while (!session.Token.IsCancellationRequested)
	{
		await connectivity.WaitForConnectivityAsync(AppConfig.OfflineRetryDelay, session.Token);

		var processed = await dataService.ReadBatchAsync(session.Log, session.Metrics, no);

		// The old code did `no = await ReadData(...)` and ReadData returned 0 on an empty queue,
		// which silently reset the running count back to zero every time the queue drained.
		no += processed;

		if (processed == 0)
		{
			// Nothing to do. The old loop had its delay commented out and spun the CPU flat out,
			// re-querying SQL as fast as it could.
			await Task.Delay(AppConfig.EmptyQueuePollDelay, session.Token);
		}
	}
}
catch (OperationCanceledException)
{
	// Ctrl+C. The session has already written the summary.
}
