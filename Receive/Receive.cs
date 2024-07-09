using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Receive;
using System.Net.NetworkInformation;
using System.Diagnostics;
using OfficeOpenXml;
using CoreLibrary;



#region Internet Disconnectivity 

TimeSpan totalDisconnectTime = TimeSpan.Zero;
Stopwatch disconnectStopwatch = new Stopwatch();
string filePath =  FileName.QueuingFileName();
Console.WriteLine("Checking internet connection...");

while (!IsInternetAvailable())
{
	if (!disconnectStopwatch.IsRunning)
	{
		disconnectStopwatch.Start();
	}
	totalDisconnectTime = disconnectStopwatch.Elapsed;
	Console.WriteLine($"Internet connection is down for: {totalDisconnectTime}");
	Console.WriteLine("No internet connection. Retrying in 5 seconds...");
	System.Threading.Thread.Sleep(5000); // Wait for 5 seconds before checking again
}

if (disconnectStopwatch.IsRunning)
{
	disconnectStopwatch.Stop();
	totalDisconnectTime = disconnectStopwatch.Elapsed;
	Console.WriteLine($"Internet connection was down for: {totalDisconnectTime}");
}

Console.WriteLine("Internet connection available. Connecting to RabbitMQ...");


#endregion

////20.70.74.83
//var factory = new ConnectionFactory { HostName = "localhost" };
var factory = new ConnectionFactory { HostName = "20.70.74.83" };
using var connection = factory.CreateConnection();
using var channel = connection.CreateModel();

channel.QueueDeclare(queue: "hello",
					 durable: false,
					 exclusive: false,
					 autoDelete: false,
					 arguments: null);

//Console.WriteLine(" [*] Waiting for messages.");
Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User                    --  Size   ---  Send Time ---  Receive Time  ---  Diff");
int no = 1;
var consumer = new EventingBasicConsumer(channel);
consumer.Received += (model, ea) =>
{
	var body = ea.Body.ToArray();
	var message = Encoding.UTF8.GetString(body);

	var data = Newtonsoft.Json.JsonConvert.DeserializeObject<Result>(message);
	var size = Encoding.UTF8.GetByteCount(message);
	var timeNow = DateTime.UtcNow;
	var diff = (timeNow - data.Sendtime).Ticks*100;

	Console.WriteLine($"{no++}   -- {data.Number}--              {data.Email}                  --  {size}   --- {data.Sendtime.TimeOfDay} --- {timeNow} ---  {diff}");
	Console.WriteLine("Count -- Number  --   User                    --  Size   ---  Send Time ---  Receive Time  ---  Diff");
	Console.WriteLine("-----------------------------------------------------------------");

	// Create or load the Excel file
	
	FileInfo fileInfo = new FileInfo(filePath); // Set the license context for EPPlus
	ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
	using (ExcelPackage package = new ExcelPackage(fileInfo))
	{
		ExcelWorksheet worksheet = package.Workbook.Worksheets["Sheet1"] ?? package.Workbook.Worksheets.Add("Sheet1");

		// Find the next empty row
		int row = worksheet.Dimension?.Rows + 1 ?? 1;

		// Add headers if this is the first row
		if (row == 1)
		{
			worksheet.Cells[row, 1].Value = "No";
			worksheet.Cells[row, 2].Value = "Email";
			worksheet.Cells[row, 3].Value = "Size (Bytes)";
			worksheet.Cells[row, 4].Value = "Send Time";
			worksheet.Cells[row, 5].Value = "Recive Time";
			worksheet.Cells[row, 6].Value = "Difference (TimeSpan)";
			row++;
		}

		// Insert the data
		worksheet.Cells[row, 1].Value = data.Number; // Assuming 1 as no, you can increment this as needed
		worksheet.Cells[row, 2].Value = data.Email;
		worksheet.Cells[row, 3].Value = size;
		worksheet.Cells[row, 4].Value = data.Sendtime.GetDateTimeFormats();
		worksheet.Cells[row, 5].Value = timeNow.GetDateTimeFormats();
		worksheet.Cells[row, 6].Value = diff.ToString();

		// Save the package
		package.Save();
	}


};
channel.BasicConsume(queue: "hello",
					 autoAck: true,
					 consumer: consumer);

Console.WriteLine(" Press [enter] to exit.");
Console.ReadLine();

static bool IsInternetAvailable()
{
	try
	{
		using (var ping = new Ping())
		{
			var reply = ping.Send("8.8.8.8", 3000); // Google's public DNS server
			return reply.Status == IPStatus.Success;
		}
	}
	catch
	{
		return false;
	}
}