using System.Diagnostics;
using CoreLibrary;

namespace ExperimentRunner
{
	/// <summary>One cell of the matrix: a net mode, a batch size, and which repetition this is.</summary>
	public sealed record RunSpec(string NetMode, int BatchSize, int Repetition)
	{
		public string Key => $"{NetMode}_{BatchSize}_rep{Repetition:D2}";

		/// <summary>Prefixes the run logs, so every file states the cell it came from.</summary>
		public string RunLabel => $"{NetMode}_{BatchSize}_rep{Repetition:D2}_";
	}

	public sealed class RunExecutor
	{
		private readonly string _resultsFolder;
		private readonly CloudLinkBreaker? _breaker;

		public RunExecutor(string resultsFolder, CloudLinkBreaker? breaker)
		{
			_resultsFolder = resultsFolder;
			_breaker = breaker;
		}

		public async Task<bool> RunAsync(RunSpec spec, CancellationToken ct)
		{
			return spec.NetMode.Equals("OffNet", StringComparison.OrdinalIgnoreCase)
				? await RunOffNetAsync(spec, ct)
				: await RunOnNetAsync(spec, ct);
		}

		/// <summary>
		/// ON-NET. Consumers run alongside the producer and drain live, so latency is transit only.
		/// </summary>
		private async Task<bool> RunOnNetAsync(RunSpec spec, CancellationToken ct)
		{
			await DrainStaleRowsAsync();

			// Consumers first: a consumer started after the producer would miss the head of the
			// batch and measure a latency that is short by however long it took to get going.
			using var queuing = Launch("Receive", spec);
			using var buffering = Launch("DataBuffering", spec);

			await Task.Delay(TimeSpan.FromSeconds(3), ct);   // let them attach to the broker/queue

			using var producer = Launch("DataGenrationApp", spec);
			await WaitAsync(producer, "producer", ct);

			// Consumers stop by themselves once the batch has arrived (or the idle watchdog fires).
			var a = WaitAsync(queuing, "queuing", ct);
			var b = WaitAsync(buffering, "buffering", ct);
			await Task.WhenAll(a, b);

			return producer.ExitCode == 0 && queuing.ExitCode == 0 && buffering.ExitCode == 0;
		}

		/// <summary>
		/// OFF-NET. The disruption is aimed at the RECEIVERS, exactly as the paper describes: the
		/// batch is generated and sent to the cloud with the link up, THEN the link is cut for a
		/// period, THEN it is restored and the fog drains.
		///
		/// The producer therefore runs to completion BEFORE the block goes on. That matters here
		/// because the sender and the receivers share one machine, so a firewall rule hits both -
		/// sequencing it this way is what makes the outage receiver-only in effect.
		///
		/// The consumers are started while the link is DOWN, so they genuinely experience it:
		/// failed connects, retries, and a reconnect when it comes back. That is the phenomenon
		/// off-net is supposed to measure, and it is why we cut the link for real instead of just
		/// delaying the consumers by N seconds.
		/// </summary>
		private async Task<bool> RunOffNetAsync(RunSpec spec, CancellationToken ct)
		{
			if (_breaker is null)
			{
				throw new InvalidOperationException("Off-net run requested with no firewall control.");
			}

			await DrainStaleRowsAsync();

			// 1. Link UP: produce the whole batch into the cloud.
			using (var producer = Launch("DataGenrationApp", spec))
			{
				await WaitAsync(producer, "producer", ct);

				if (producer.ExitCode != 0)
				{
					return false;
				}
			}

			// 2. Cut the link, and start the receivers into the outage.
			var outage = ExperimentConfig.RandomOutage(spec);
			Console.WriteLine($"  [outage] {outage.TotalSeconds:F0}s (random)");

			_breaker.Block();

			Process? queuing = null;
			Process? buffering = null;

			try
			{
				queuing = Launch("Receive", spec);
				buffering = Launch("DataBuffering", spec);

				// 3. Hold the outage. The consumers sit here retrying, which is the point.
				await Task.Delay(outage, ct);
			}
			finally
			{
				// 4. Restore the link - even if the wait was cancelled. A run must never leave the
				//    machine cut off from its own database.
				_breaker.Unblock();
			}

			// 5. The consumers reconnect and drain; they stop themselves once the batch is in.
			var a = WaitAsync(queuing!, "queuing", ct);
			var b = WaitAsync(buffering!, "buffering", ct);
			await Task.WhenAll(a, b);

			var ok = queuing!.ExitCode == 0 && buffering!.ExitCode == 0;

			queuing.Dispose();
			buffering.Dispose();

			return ok;
		}

		/// <summary>
		/// Rows left unread by an earlier run would be drained into this one and reported as its
		/// data. Retire them (marked read, not deleted) so each run measures only its own batch.
		/// </summary>
		private static async Task DrainStaleRowsAsync()
		{
			try
			{
				using var db = new Microsoft.Data.SqlClient.SqlConnection(AppConfig.SqlConnectionString);
				await db.OpenAsync();

				using var cmd = db.CreateCommand();
				cmd.CommandText =
					"UPDATE DataQueuing SET ISRead='True', DBTime=GETUTCDATE() WHERE ISRead='False';";

				var n = await cmd.ExecuteNonQueryAsync();

				if (n > 0)
				{
					Console.WriteLine($"  retired {n} stale unread row(s) from a previous run");
				}
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine($"  could not retire stale rows: {ex.Message}");
			}
		}

		private Process Launch(string project, RunSpec spec)
		{
			var exe = Path.Combine(
				AppContext.BaseDirectory, "..", "..", "..", "..",
				project, "bin", "Debug", "net8.0", $"{project}.exe");

			exe = Path.GetFullPath(exe);

			if (!File.Exists(exe))
			{
				throw new FileNotFoundException(
					$"{project} is not built. Run: dotnet build DataGenrationApp.sln", exe);
			}

			var psi = new ProcessStartInfo(exe)
			{
				UseShellExecute = false,
				WorkingDirectory = Path.GetDirectoryName(exe)!
			};

			// The whole cell is passed as environment, so nothing has to be edited or recompiled
			// between runs.
			psi.Environment["Db"] = "Cloud";
			psi.Environment["NetMode"] = spec.NetMode;
			psi.Environment["BatchSize"] = spec.BatchSize.ToString();
			psi.Environment["StopAfterMessages"] = spec.BatchSize.ToString();
			psi.Environment["RunLabel"] = spec.RunLabel;
			psi.Environment["ResultsFolder"] = _resultsFolder;

			return Process.Start(psi)!;
		}

		private static async Task WaitAsync(Process p, string what, CancellationToken ct)
		{
			var limit = ExperimentConfig.RunTimeout;

			try
			{
				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
				timeout.CancelAfter(limit);

				await p.WaitForExitAsync(timeout.Token);
			}
			catch (OperationCanceledException) when (!ct.IsCancellationRequested)
			{
				Console.Error.WriteLine($"  {what} exceeded {limit.TotalMinutes:F0} min - killing it.");

				try
				{
					p.Kill(entireProcessTree: true);
				}
				catch
				{
					// already gone
				}
			}
		}
	}
}
