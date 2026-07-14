namespace CoreLibrary
{
	public static class FileName
	{
		public static string QueuingFileName() => Build("Queuing");

		public static string BufferingFileName() => Build("Buffering");

		private static string Build(string stage) =>
			$"{AppConfig.RunLabel}{stage}{DateTime.Now:dd-MM-yyyy_HH-mm-ss}.xlsx";
	}
}
