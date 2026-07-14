namespace CoreLibrary.Metrics
{
	public static class MetricsConsole
	{
		/// <summary>
		/// Prints the run summary to stdout at the end of a run, so a condition's results are
		/// visible without opening the workbook.
		/// </summary>
		public static void Print(RunSummary summary)
		{
			Console.WriteLine();
			Console.WriteLine("================================================================");
			Console.WriteLine($" RUN SUMMARY - {summary.Program}  [{summary.Db} / {summary.NetMode} / batch {summary.BatchSize}]");
			Console.WriteLine("================================================================");

			foreach (var (metric, value, unit) in summary.ToRows())
			{
				var rendered = value switch
				{
					null => "n/a",
					double d => d.ToString("N3"),
					_ => value.ToString() ?? ""
				};

				Console.WriteLine($" {metric,-34} {rendered,20} {unit}");
			}

			Console.WriteLine("================================================================");

			if (summary.EnergySource.StartsWith("ESTIMATE", StringComparison.Ordinal))
			{
				Console.WriteLine(" NOTE: energy is a MODEL, not a measurement. Do not report it as");
				Console.WriteLine("       measured power. See 'Energy source' above.");
				Console.WriteLine("================================================================");
			}

			Console.WriteLine();
		}
	}
}
