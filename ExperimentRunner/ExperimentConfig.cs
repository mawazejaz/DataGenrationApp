using Microsoft.Extensions.Configuration;

namespace ExperimentRunner
{
	/// <summary>
	/// The matrix. All of it is config, so the experiment can be re-shaped without touching code.
	/// Override any value via appsettings.json, appsettings.Local.json or the environment, e.g.
	///
	///     BatchSizes=1024,2048  Repetitions=3  NetModes=OnNet  dotnet run --project ExperimentRunner
	/// </summary>
	public static class ExperimentConfig
	{
		private static readonly IConfigurationRoot Configuration = new ConfigurationBuilder()
			.SetBasePath(AppContext.BaseDirectory)
			.AddJsonFile("appsettings.json", optional: true)
			.AddJsonFile("appsettings.Local.json", optional: true)
			.AddEnvironmentVariables()
			.Build();

		public static int[] BatchSizes =>
			Split(Configuration.GetValue("BatchSizes", "1024,2048,4096")!)
				.Select(int.Parse)
				.ToArray();

		public static int Repetitions => Configuration.GetValue("Repetitions", 10);

		public static string[] NetModes =>
			Split(Configuration.GetValue("NetModes", "OnNet,OffNet")!).ToArray();

		public static TimeSpan OutageMin =>
			TimeSpan.FromSeconds(Configuration.GetValue("OutageMinSeconds", 60));

		public static TimeSpan OutageMax =>
			TimeSpan.FromSeconds(Configuration.GetValue("OutageMaxSeconds", 180));

		/// <summary>A single program is killed if it runs longer than this, so one wedged run cannot eat the night.</summary>
		public static TimeSpan RunTimeout =>
			TimeSpan.FromMinutes(Configuration.GetValue("RunTimeoutMinutes", 90));

		/// <summary>
		/// An OPTIONAL extra gap left BETWEEN one run finishing and the next starting. It is not needed
		/// for correctness: a run only returns once BOTH receivers - the queuing consumer and the
		/// buffering consumer - have taken their whole batch, and the next run drains any stale rows
		/// before it produces, so the next round already starts exactly when all data has been received.
		/// The default is therefore 0 (back-to-back). Set BetweenRunsMinutes to a positive value only
		/// to deliberately spread the matrix across the day so the samples are not all taken under one
		/// momentary condition. There is no gap before the first run or after the last - only between.
		/// </summary>
		public static TimeSpan BetweenRuns =>
			TimeSpan.FromMinutes(Configuration.GetValue("BetweenRunsMinutes", 0));

		/// <summary>
		/// A random outage length, but DETERMINISTIC for a given cell: the seed comes from the cell
		/// itself, so re-running OffNet_4096_rep03 reproduces the same outage rather than a new one.
		/// A reviewer asking "what outage produced this number?" has an answer, and a rerun is
		/// actually a rerun.
		/// </summary>
		public static TimeSpan RandomOutage(RunSpec spec)
		{
			var seed = HashCode.Combine(spec.NetMode, spec.BatchSize, spec.Repetition);
			var rng = new Random(seed);

			var min = OutageMin.TotalSeconds;
			var max = Math.Max(min, OutageMax.TotalSeconds);

			return TimeSpan.FromSeconds(min + rng.NextDouble() * (max - min));
		}

		private static IEnumerable<string> Split(string csv) =>
			csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}
}
