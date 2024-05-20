using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Receive;
using Newtonsoft.Json;
using static System.Runtime.InteropServices.JavaScript.JSType;
using System.Net.NetworkInformation;
using System.Diagnostics;


#region Internet Disconnectivity 

TimeSpan totalDisconnectTime = TimeSpan.Zero;
Stopwatch disconnectStopwatch = new Stopwatch();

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

Console.WriteLine(" [*] Waiting for messages.");
Console.WriteLine("################################################################");
Console.WriteLine("Count   --               User                  --  Size   ----  Diff");
int no = 1;
var consumer = new EventingBasicConsumer(channel);
consumer.Received += (model, ea) =>
{
	var body = ea.Body.ToArray();
	var message = Encoding.UTF8.GetString(body);

	var data = Newtonsoft.Json.JsonConvert.DeserializeObject<Result>(message);
	var size = Encoding.UTF8.GetByteCount(message);
	var diff = DateTime.UtcNow - data.Sendtime;

	Console.WriteLine($"{no++}   --               {data.Email}                  --  {size}   ----  {diff}");
	Console.WriteLine("-----------------------------------------------------------------");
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