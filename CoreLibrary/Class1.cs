using System.IO.Enumeration;

namespace CoreLibrary
{
	public static class FileName
	{
		public static string QueuingFileName()
		{
			return "Queuing_"+DateTime.Now.ToString("dd-MM-yyyy")+"_"+DateTime.Now.ToString("HH-mm-ss")+ ".xlsx";
		}
		public static string BufferingFileName()
		{
			return "Buffering_" + DateTime.Now.ToString("dd-MM-yyyy") + "_" + DateTime.Now.ToString("HH-mm-ss") + ".xlsx";
		}
	}
}
