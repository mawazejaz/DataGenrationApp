using System.Net.NetworkInformation;
using System.Text;
using CoreLibrary;
using CoreLibrary.Models;
using Newtonsoft.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

await WaitForInternetAsync();

var rabbit = AppConfig.RabbitMq;
var factory = new ConnectionFactory
{
	HostName = rabbit.HostName,
	Port = rabbit.Port,
	UserName = rabbit.UserName,
	Password = rabbit.Password
};

using var connection = factory.CreateConnection();
using var channel = connection.CreateModel();

channel.QueueDeclare(queue: rabbit.QueueName,
					 durable: false,
					 exclusive: false,
					 autoDelete: false,
					 arguments: null);

// Opened once and flushed periodically, instead of re-opening and re-saving the whole
// workbook for every message.
using var runLog = new ExcelRunLog(FileName.QueuingFileName());

Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User                    --  Size   ---  Send Time (UTC) ---  Latency (ms)");

var no = 1;
var consumer = new EventingBasicConsumer(channel);

consumer.Received += (_, ea) =>
{
	try
	{
		var message = Encoding.UTF8.GetString(ea.Body.ToArray());
		var data = JsonConvert.DeserializeObject<Result>(message);

		if (data is null)
		{
			Console.Error.WriteLine("Skipping message that did not deserialize to a Result.");
			return;
		}

		var size = Encoding.UTF8.GetByteCount(message);

		// Both ends stamp UTC, so this is a real elapsed time. The old code compared two
		// DateTime.Now values from potentially different machines, then took the absolute
		// value - which silently turned clock skew into plausible-looking latency.
		// A negative value here means the clocks disagree; that is worth seeing, not hiding.
		var latencyMs = (DateTime.UtcNow - data.Sendtime).TotalMilliseconds;

		Console.WriteLine($"{no++}   -- {data.Number} --   {data.Email}   --  {size}   --- {data.Sendtime:HH:mm:ss.fff} ---  {latencyMs:F1}");

		runLog.Append(data.Number, data.Email, size, latencyMs);
	}
	catch (Exception ex)
	{
		Console.Error.WriteLine($"Failed to handle message: {ex.Message}");
	}
};

channel.BasicConsume(queue: rabbit.QueueName,
					 autoAck: true,
					 consumer: consumer);

Console.WriteLine(" Press [enter] to exit.");
Console.ReadLine();

// runLog is flushed and saved by its using-block on the way out.

static async Task WaitForInternetAsync()
{
	if (IsInternetAvailable())
	{
		return;
	}

	var downSince = System.Diagnostics.Stopwatch.StartNew();

	while (!IsInternetAvailable())
	{
		Console.WriteLine($"No internet connection (down for {downSince.Elapsed}). Retrying...");
		await Task.Delay(AppConfig.OfflineRetryDelay);
	}

	Console.WriteLine($"Internet connection restored after {downSince.Elapsed}.");
}

static bool IsInternetAvailable()
{
	try
	{
		using var ping = new Ping();
		return ping.Send("8.8.8.8", 3000).Status == IPStatus.Success;
	}
	catch
	{
		return false;
	}
}
