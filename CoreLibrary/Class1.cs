using System.IO.Enumeration;

namespace CoreLibrary
{
	public static class FileName
	{
		private static string Type { get; } = "offNet5000Records10min_2_";
        public static string QueuingFileName()
		{
			return Type+"Queuing_1024_" +DateTime.Now.ToString("dd-MM-yyyy")+"_"+DateTime.Now.ToString("HH-mm-ss")+ ".xlsx";
		}
		public static string BufferingFileName()
		{
			return Type + "Buffering_1024_" + DateTime.Now.ToString("dd-MM-yyyy") + "_" + DateTime.Now.ToString("HH-mm-ss") + ".xlsx";
		}
	}
}
