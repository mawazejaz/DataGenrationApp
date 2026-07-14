using System.Net.NetworkInformation;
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

var metrics = new RunMetrics("Buffering");
using var runLog = new ExcelRunLog(FileName.BufferingFileName());

Console.WriteLine($"[Buffering] {AppConfig.Db} / {AppConfig.NetMode} / batch {AppConfig.BatchSize}");
Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User   --  Sent  --  Recv  --  Latency (ms)");

// Ctrl+C should flush the workbook rather than kill the run mid-write.
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
	e.Cancel = true;
	Console.WriteLine("Shutting down, flushing run log...");
	shutdown.Cancel();
};

var no = 1;

try
{
	while (!shutdown.IsCancellationRequested)
	{
		await WaitForInternetAsync(shutdown.Token);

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
	// Ctrl+C - fall through and flush.
}

var summary = metrics.Snapshot();
runLog.WriteSummary(summary);
MetricsConsole.Print(summary);

static async Task WaitForInternetAsync(CancellationToken cancellationToken)
{
	if (IsInternetAvailable())
	{
		return;
	}

	var downSince = System.Diagnostics.Stopwatch.StartNew();

	while (!IsInternetAvailable() && !cancellationToken.IsCancellationRequested)
	{
		Console.WriteLine($"No internet connection (down for {downSince.Elapsed}). Retrying...");

		// This delay existed but was commented out, so the retry loop pinged 8.8.8.8 in a
		// tight spin whenever the network was down.
		await Task.Delay(AppConfig.OfflineRetryDelay, cancellationToken);
	}

	if (!cancellationToken.IsCancellationRequested)
	{
		Console.WriteLine($"Internet connection restored after {downSince.Elapsed}.");
	}
}

static bool IsInternetAvailable()
{
	try
	{
		using var ping = new Ping();
		return ping.Send("8.8.8.8", 3000).Status == IPStatus.Success;
	}
	catch
	{
		return false;
	}
}
