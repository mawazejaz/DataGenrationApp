using System.Net.NetworkInformation;
using System.Text;
using CoreLibrary;
using CoreLibrary.Metrics;
using CoreLibrary.Models;
using Newtonsoft.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

const string SentBytesHeader = "x-sent-bytes";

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

var metrics = new RunMetrics("Queuing");

// Opened once and flushed periodically, instead of re-opening and re-saving the whole workbook
// for every message - which made the logger's cost grow with batch size, the independent variable.
using var runLog = new ExcelRunLog(FileName.QueuingFileName());

Console.WriteLine($"[Queuing] {AppConfig.Db} / {AppConfig.NetMode} / batch {AppConfig.BatchSize}");
Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User   --  Sent  --  Recv  --  Latency (ms)");

var no = 1;
var consumer = new EventingBasicConsumer(channel);

consumer.Received += (_, ea) =>
{
	try
	{
		var body = ea.Body.ToArray();
		var message = Encoding.UTF8.GetString(body);
		var data = JsonConvert.DeserializeObject<Result>(message);

		if (data is null)
		{
			Console.Error.WriteLine("Skipping message that did not deserialize to a Result.");
			metrics.RecordMalformed();
			return;
		}

		var receivedBytes = body.Length;
		var sentBytes = ReadSentBytesHeader(ea) ?? 0;

		// Both ends stamp UTC, so this is a real elapsed time. The old code compared two
		// DateTime.Now values from potentially different machines, then took the absolute value -
		// which silently turned clock skew into plausible-looking latency. A negative value here
		// means the clocks disagree; that is worth seeing, not hiding.
		var latencyMs = (DateTime.UtcNow - data.Sendtime).TotalMilliseconds;

		Console.WriteLine($"{no++} -- {data.Number} -- {data.Email} -- {sentBytes} -- {receivedBytes} -- {latencyMs:F1}");

		metrics.RecordMessage(sentBytes, receivedBytes, latencyMs);
		runLog.Append(data.Number, data.Email, sentBytes, receivedBytes, latencyMs);
	}
	catch (Exception ex)
	{
		Console.Error.WriteLine($"Failed to handle message: {ex.Message}");
		metrics.RecordMalformed();
	}
};

channel.BasicConsume(queue: rabbit.QueueName,
					 autoAck: true,
					 consumer: consumer);

Console.WriteLine(" Press [enter] to finish the run and write the summary.");
Console.ReadLine();

var summary = metrics.Snapshot();
runLog.WriteSummary(summary);
MetricsConsole.Print(summary);

static int? ReadSentBytesHeader(BasicDeliverEventArgs ea)
{
	if (ea.BasicProperties?.Headers is null ||
		!ea.BasicProperties.Headers.TryGetValue(SentBytesHeader, out var raw))
	{
		return null;
	}

	// AMQP header integers arrive boxed; strings arrive as byte[].
	return raw switch
	{
		int i => i,
		long l => (int)l,
		byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
		_ => null
	};
}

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
