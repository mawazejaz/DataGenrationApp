namespace CoreLibrary
{
	/// <summary>
	/// Names the run logs. Every method returns a FULL PATH inside <see cref="AppConfig.ResultsFolder"/>,
	/// so all three programs write to the same place on any machine, rather than into whatever the
	/// working directory happened to be (typically bin\Debug\net8.0, where results got lost).
	/// </summary>
	public static class FileName
	{
		public static string QueuingFileName() => Build("Queuing");

		public static string BufferingFileName() => Build("Buffering");

		/// <summary>Run log for the producer side (datagen), so its own cost is recorded too.</summary>
		public static string SendingFileName() => Build("Sending");

		private static string Build(string stage)
		{
			var name = $"{AppConfig.RunLabel}{stage}{DateTime.Now:dd-MM-yyyy_HH-mm-ss}.xlsx";
			return Path.Combine(AppConfig.ResultsFolder, name);
		}
	}
}
