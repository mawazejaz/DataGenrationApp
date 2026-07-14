namespace CoreLibrary.Metrics
{
	/// <summary>
	/// Owns a run's metrics and its run log, and guarantees the summary reaches disk - including
	/// when the run is interrupted.
	///
	/// WHY THIS EXISTS. The summary used to be written only on the last line of a completed run.
	/// But a 4096-message run against a cloud database takes many minutes, and stopping one early
	/// is a normal thing to do. Worse, Ctrl+C terminates a .NET console app WITHOUT running
	/// `using` or `finally` blocks, so an interrupted run lost every observation since the last
	/// flush and produced no summary at all - and a consumer that had not yet reached its first
	/// flush produced no file whatsoever. Hours of experiment time could vanish with one keypress.
	///
	/// Now: the file exists from the moment the run starts, observations are flushed every few
	/// rows, and the summary is written on Ctrl+C, on process exit, and on normal completion -
	/// whichever comes first. A run that did not finish is written anyway and clearly marked
	/// PARTIAL, because partial data that says so is useful, and silence is not.
	/// </summary>
	public sealed class RunSession : IDisposable
	{
		private readonly CancellationTokenSource _cts = new();
		private int _finished;   // 0 = running. Interlocked: shutdown can fire from several places.

		private RunSession(RunMetrics metrics, ExcelRunLog log)
		{
			Metrics = metrics;
			Log = log;

			// Ctrl+C. Cancel the default kill so the finally-path can actually run.
			Console.CancelKeyPress += (_, e) =>
			{
				e.Cancel = true;
				Console.WriteLine();
				Console.WriteLine("Interrupted - writing summary before exit...");
				_cts.Cancel();
				Finish(completed: false);
			};

			// Anything else that ends the process: end of Main, Environment.Exit, an unhandled
			// exception's teardown. Belt and braces - the summary is too expensive to lose.
			AppDomain.CurrentDomain.ProcessExit += (_, _) => Finish(completed: false);
		}

		public RunMetrics Metrics { get; }
		public ExcelRunLog Log { get; }

		/// <summary>Cancelled on Ctrl+C. Long-running loops should honour it.</summary>
		public CancellationToken Token => _cts.Token;

		public static RunSession Start(
			string program,
			string filePath,
			ConnectivityTracker? connectivity = null,
			ClockOffset? clock = null)
		{
			var log = new ExcelRunLog(filePath);
			var metrics = new RunMetrics(program, connectivity, clock);

			Console.WriteLine($"[{program}] {AppConfig.Db} / {AppConfig.NetMode} / batch {AppConfig.BatchSize}");
			Console.WriteLine($"Run log: {filePath}");

			return new RunSession(metrics, log);
		}

		/// <summary>
		/// Writes the summary and flushes. Idempotent - safe to call from the Ctrl+C handler, the
		/// process-exit handler and the normal path, in any order.
		/// </summary>
		public void Finish(bool completed)
		{
			if (Interlocked.Exchange(ref _finished, 1) != 0)
			{
				return;
			}

			try
			{
				var summary = Metrics.Snapshot(completed);
				Log.WriteSummary(summary);
				Log.Dispose();

				MetricsConsole.Print(summary);

				if (!completed)
				{
					Console.WriteLine("  NOTE: this run did NOT complete. The summary above covers only");
					Console.WriteLine("        the messages processed before it stopped, and is marked");
					Console.WriteLine("        PARTIAL in the workbook. Do not compare it against a");
					Console.WriteLine("        completed run without saying so.");
				}

				Console.WriteLine($"Written: {Log.FilePath}");
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine($"Failed to write the run summary: {ex.Message}");
			}
		}

		public void Dispose()
		{
			Finish(completed: true);
			_cts.Dispose();
		}
	}
}
