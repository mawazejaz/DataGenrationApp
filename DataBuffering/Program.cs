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

var metrics = new RunMetrics("Buffering", connectivity, clock);

using var runLog = new ExcelRunLog(FileName.BufferingFileName());

Console.WriteLine($"[Buffering] {AppConfig.Db} / {AppConfig.NetMode} / batch {AppConfig.BatchSize}");
Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User   --  Sent  --  Recv  --  Latency (ms)");

// Ctrl+C should flush the workbook and write the summary, not kill the run mid-write.
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
	e.Cancel = true;
	Console.WriteLine("Shutting down, writing summary...");
	shutdown.Cancel();
};

var no = 1;

try
{
	while (!shutdown.IsCancellationRequested)
	{
		await connectivity.WaitForConnectivityAsync(AppConfig.OfflineRetryDelay, shutdown.Token);

		var processed = await dataService.ReadBatchAsync(runLog, metrics, no);

		// The old code did `no = await ReadData(...)` and ReadData returned 0 on an empty queue,
		// which silently reset the running count back to zero every time the queue drained.
		no += processed;

		if (processed == 0)
		{
			// Nothing to do. The old loop had its delay commented out and spun the CPU flat out,
			// re-querying SQL as fast as it could.
			await Task.Delay(AppConfig.EmptyQueuePollDelay, shutdown.Token);
		}
	}
}
catch (OperationCanceledException)
{
	// Ctrl+C - fall through and write the summary.
}

var summary = metrics.Snapshot();
runLog.WriteSummary(summary);
MetricsConsole.Print(summary);
