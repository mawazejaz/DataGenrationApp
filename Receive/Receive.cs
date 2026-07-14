using System.Text;
using CoreLibrary;
using CoreLibrary.Metrics;
using CoreLibrary.Models;
using Newtonsoft.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

const string SentBytesHeader = "x-sent-bytes";

// Outage duration is recorded, not discarded. In the off-net arm it dominates the latency, so a
// result that omits it cannot be compared across runs or reproduced.
var connectivity = new ConnectivityTracker();
await connectivity.WaitForConnectivityAsync(AppConfig.OfflineRetryDelay);

// This program only talks to RabbitMQ, but it still reads the SQL server's clock - that clock is
// the one reference the datagen machine and this fog machine both share, and without it the
// cross-machine latency below cannot be corrected for skew.
var clock = ClockProbe.MeasureAgainstSqlServer(AppConfig.SqlConnectionString);
ClockProbe.Report(clock);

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

var metrics = new RunMetrics("Queuing", connectivity, clock);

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
		var receivedUtc = DateTime.UtcNow;

		// Both ends stamp UTC, so this is a real elapsed time. The old code compared two
		// DateTime.Now values from potentially different machines, then took the absolute value -
		// which silently turned clock skew into plausible-looking latency. A negative value here
		// means the clocks disagree; that is worth seeing, not hiding.
		var latencyMs = (receivedUtc - data.Sendtime).TotalMilliseconds;

		Console.WriteLine($"{no++} -- {data.Number} -- {data.Email} -- {sentBytes} -- {receivedBytes} -- {latencyMs:F1}");

		metrics.Record(new MessageObservation(
			Seq: data.Seq,
			SentBytes: sentBytes,
			ReceivedBytes: receivedBytes,
			SentUtc: data.Sendtime,
			ReceivedUtc: receivedUtc));

		// Ready messages still sitting in the broker - queue depth.
		metrics.RecordBacklog((int)channel.MessageCount(rabbit.QueueName));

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
