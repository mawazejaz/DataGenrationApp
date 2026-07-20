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
	Password = rabbit.Password,
	AutomaticRecoveryEnabled = true
};

// In the off-net arm this consumer is deliberately STARTED while the cloud link is cut, so the
// first connection attempt is expected to fail. Retry until the outage lifts instead of dying -
// waiting out the outage IS the measurement.
IConnection connection = null!;

while (true)
{
	try
	{
		connection = factory.CreateConnection();
		break;
	}
	catch (Exception ex)
	{
		Console.WriteLine($"Broker unreachable ({ex.GetType().Name}); retrying in " +
						  $"{AppConfig.OfflineRetryDelay.TotalSeconds:F0}s...");
		await connectivity.WaitForConnectivityAsync(AppConfig.OfflineRetryDelay);
	}
}

using var _ = connection;
using var channel = connection.CreateModel();

// A second channel used ONLY to sample queue depth from the watchdog thread. IModel is not
// thread-safe, so the consuming channel above must never be touched off its own dispatch thread;
// a dedicated channel lets the watchdog probe the broker without racing message delivery.
using var probeChannel = connection.CreateModel();

channel.QueueDeclare(queue: rabbit.QueueName,
					 durable: false,
					 exclusive: false,
					 autoDelete: false,
					 arguments: null);

// The session creates the run log immediately and guarantees the summary is written on Ctrl+C as
// well as on normal exit. Previously the file only appeared at the first 200-message flush, so a
// consumer stopped before that left NO FILE AT ALL - which is exactly what happened on the last run.
using var session = RunSession.Start("Queuing", FileName.QueuingFileName(), connectivity, clock);

var metrics = session.Metrics;
var runLog = session.Log;

Console.WriteLine("################################################################");
Console.WriteLine("Count -- Number  --   User   --  Sent  --  Recv  --  Latency (ms)");

var no = 1;

// The run ends by itself, so the experiment runner never has to signal this process: it stops once
// the whole batch has arrived, or once nothing has arrived for IdleTimeout AFTER the first message.
// The idle clock deliberately does not start until the first message lands - otherwise a consumer
// patiently waiting out an off-net outage would be killed for doing exactly its job.
var stopAfter = AppConfig.StopAfterMessages;
var done = new TaskCompletionSource();
var lastMessageAt = DateTime.UtcNow;
var anyReceived = false;

var consumer = new EventingBasicConsumer(channel);

consumer.Received += (_, ea) =>
{
	try
	{
		lastMessageAt = DateTime.UtcNow;
		anyReceived = true;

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

		// Queue depth is sampled on the watchdog timer below, NOT here. channel.MessageCount is a
		// synchronous queue.declare round-trip to the broker; called from inside this callback it
		// blocked the dispatch thread on every message and capped the drain rate at ~4 msg/s, which
		// turned transit latency into queue-residency time. Sampling it off-thread once a second
		// measures the same depth without throttling delivery.
		runLog.Append(data.Number, data.Email, sentBytes, receivedBytes, latencyMs);

		if (no > stopAfter)
		{
			done.TrySetResult();
		}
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

Console.WriteLine($" Waiting for {stopAfter} message(s). Stops by itself, or on Ctrl+C.");

// Idle watchdog: only armed once the first message has arrived.
var idleWatch = Task.Run(async () =>
{
	while (!done.Task.IsCompleted && !session.Token.IsCancellationRequested)
	{
		await Task.Delay(1000);

		// Queue depth, sampled off the dispatch thread so the broker round-trip never throttles
		// delivery. Only meaningful once messages are flowing; before the first arrival the count
		// is just the full backlog waiting to be drained.
		if (anyReceived)
		{
			try
			{
				metrics.RecordBacklog((int)probeChannel.MessageCount(rabbit.QueueName));
			}
			catch
			{
				// Broker momentarily unreachable (e.g. mid-reconnect in the off-net arm) - skip this
				// sample rather than kill the watchdog; the next tick will pick it up.
			}
		}

		if (anyReceived && DateTime.UtcNow - lastMessageAt > AppConfig.IdleTimeout)
		{
			Console.WriteLine($"No message for {AppConfig.IdleTimeout.TotalSeconds:F0}s - " +
							  $"ending run with {no - 1} of {stopAfter} received.");
			done.TrySetResult();
		}
	}
});

using (session.Token.Register(() => done.TrySetResult()))
{
	await done.Task;
}

await idleWatch;

// Complete only if the whole batch actually arrived. A run that ended on the idle watchdog is
// short of messages, and must not be written up as though it were whole.
session.Finish(completed: no - 1 >= stopAfter);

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
