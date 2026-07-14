namespace CoreLibrary
{
	public static class FileName
	{
		public static string QueuingFileName() => Build("Queuing");

		public static string BufferingFileName() => Build("Buffering");

		/// <summary>Run log for the producer side (datagen), so its own cost is recorded too.</summary>
		public static string SendingFileName() => Build("Sending");

		private static string Build(string stage) =>
			$"{AppConfig.RunLabel}{stage}{DateTime.Now:dd-MM-yyyy_HH-mm-ss}.xlsx";
	}
}
