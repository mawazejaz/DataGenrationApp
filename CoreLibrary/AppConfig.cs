using Microsoft.Extensions.Configuration;

namespace CoreLibrary
{
	public sealed class RabbitMqOptions
	{
		public string HostName { get; set; } = "localhost";
		public int Port { get; set; } = 5672;
		public string UserName { get; set; } = "guest";
		public string Password { get; set; } = "guest";
		public string QueueName { get; set; } = "hello";
	}

	/// <summary>
	/// Central configuration for every app in the solution.
	///
	/// Values are resolved, in increasing order of precedence, from:
	///   1. appsettings.json          - committed, placeholders only. NEVER put secrets here.
	///   2. appsettings.Local.json    - git-ignored, holds the real credentials on a dev box.
	///   3. environment variables     - e.g. ConnectionStrings__DefaultConnection, RabbitMq__Password.
	/// </summary>
	public static class AppConfig
	{
		private static readonly IConfigurationRoot Configuration = new ConfigurationBuilder()
			.SetBasePath(AppContext.BaseDirectory)
			.AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
			.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
			.AddEnvironmentVariables()
			.Build();

		/// <summary>
		/// Which database this run measures against - the independent variable of the experiment.
		/// Names a connection string under "ConnectionStrings", e.g. "Cloud" or "Edge".
		///
		/// Override per run without recompiling:  set Db=Edge in the environment, or in
		/// appsettings.Local.json. This used to be done by commenting/uncommenting a line of C#.
		/// </summary>
		public static string Db => Configuration.GetValue("Db", "Cloud")!;

		/// <summary>Connection string for the currently selected <see cref="Db"/>.</summary>
		public static string SqlConnectionString =>
			Configuration.GetConnectionString(Db)
			?? Configuration.GetConnectionString("DefaultConnection")
			?? throw new InvalidOperationException(
				$"No connection string named '{Db}' (and no 'DefaultConnection' fallback) is configured. " +
				$"Set it in appsettings.Local.json or via ConnectionStrings__{Db} in the environment.");

		public static RabbitMqOptions RabbitMq =>
			Configuration.GetSection("RabbitMq").Get<RabbitMqOptions>() ?? new RabbitMqOptions();

		/// <summary>
		/// The connectivity arm of the experiment: "OnNet" or "OffNet". Recorded in the run log
		/// so a results file states its own condition rather than relying on the filename.
		/// </summary>
		public static string NetMode => Configuration.GetValue("NetMode", "OnNet")!;

		/// <summary>
		/// Assumed CPU package power, used ONLY to estimate energy when a real RAPL counter is
		/// unavailable. Set it to your CPU's actual TDP and state it in the paper - the resulting
		/// figure is a model, not a measurement, and the run log labels it as such.
		/// 0 disables energy estimation entirely.
		/// </summary>
		public static double CpuTdpWatts => Configuration.GetValue("Power:CpuTdpWatts", 15.0);

		/// <summary>How many users to generate / rows to drain per batch.</summary>
		public static int BatchSize => Configuration.GetValue("BatchSize", 4096);

		/// <summary>
		/// How many cloud inserts the producer keeps in flight at once.
		///
		/// One insert costs a round trip to Azure - measured at ~271 ms, of which ~240 ms is pure
		/// network RTT. Awaiting each one in turn caps the producer at under 4 messages/second,
		/// which put a full experiment matrix at ~48 hours of producing alone. Overlapping the
		/// round trips removes that wall without changing what is measured: every message still
		/// gets its own row, its own sequence number and its own Sendtime.
		///
		/// 1 restores the old strictly-sequential behaviour.
		/// </summary>
		public static int ProducerConcurrency => Configuration.GetValue("ProducerConcurrency", 8);

		/// <summary>
		/// A consumer stops once it has this many messages, so a run ends by itself and the
		/// experiment runner does not have to signal it. Defaults to the batch size.
		/// </summary>
		public static int StopAfterMessages => Configuration.GetValue("StopAfterMessages", BatchSize);

		/// <summary>
		/// A consumer also stops if nothing arrives for this long AFTER its first message. Guards
		/// a run that loses messages from hanging forever. It deliberately does not start counting
		/// until the first message lands, so a consumer waiting out an off-net outage is not killed
		/// while it is doing exactly what it is supposed to do.
		/// </summary>
		public static TimeSpan IdleTimeout =>
			TimeSpan.FromSeconds(Configuration.GetValue("IdleTimeoutSeconds", 120));

		/// <summary>How long to wait before re-polling when the queue table is empty.</summary>
		public static TimeSpan EmptyQueuePollDelay =>
			TimeSpan.FromMilliseconds(Configuration.GetValue("EmptyQueuePollDelayMs", 1000));

		/// <summary>How long to wait between connectivity retries while the network is down.</summary>
		public static TimeSpan OfflineRetryDelay =>
			TimeSpan.FromMilliseconds(Configuration.GetValue("OfflineRetryDelayMs", 5000));

		/// <summary>
		/// Where every run log is written. All three programs share it, on whatever machine they
		/// run, so a run's results never land in some bin\Debug directory and get lost.
		///
		/// Resolved in this order:
		///   1. The ResultsFolder setting / environment variable, if set (absolute or relative).
		///   2. &lt;repo root&gt;\CoreLibrary\Results - found by walking up from the executable until
		///      the .sln turns up, so it works regardless of the working directory.
		///   3. &lt;executable&gt;\Results - the fallback when there is no source tree next to the
		///      binary, e.g. a published build on the Azure VM. Better a predictable folder beside
		///      the exe than a crash or a silent write to nowhere.
		///
		/// The directory is created if it does not exist.
		/// </summary>
		public static string ResultsFolder
		{
			get
			{
				var configured = Configuration.GetValue<string>("ResultsFolder");

				var folder = !string.IsNullOrWhiteSpace(configured)
					? Path.GetFullPath(configured)
					: FindRepoResultsFolder() ?? Path.Combine(AppContext.BaseDirectory, "Results");

				Directory.CreateDirectory(folder);
				return folder;
			}
		}

		private static string? FindRepoResultsFolder()
		{
			var dir = new DirectoryInfo(AppContext.BaseDirectory);

			while (dir is not null)
			{
				if (dir.EnumerateFiles("*.sln").Any())
				{
					return Path.Combine(dir.FullName, "CoreLibrary", "Results");
				}

				dir = dir.Parent;
			}

			return null;
		}

		/// <summary>
		/// Prefix applied to the generated .xlsx run logs, so a file states which experiment
		/// condition produced it. Defaults to "{Db}_{BatchSize}_", e.g. "Cloud_4096_".
		/// Set it explicitly to record the other conditions too, e.g. "offNet_Edge_4096_".
		/// </summary>
		public static string RunLabel => Configuration.GetValue<string>("RunLabel") is { Length: > 0 } label
			? label
			: $"{Db}_{BatchSize}_";
	}
}
