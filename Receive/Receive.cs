using System.Diagnostics.Metrics;
using System.Text;
using Newtonsoft.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Receive;

var factory = new ConnectionFactory { HostName = "localhost" };
using var connection = factory.CreateConnection();
using var channel = connection.CreateModel();

channel.QueueDeclare(queue: "hello",
                     durable: false,
                     exclusive: false,
                     autoDelete: false,
                     arguments: null);

Console.WriteLine(" [*] Waiting for messages.");
var countuser = 1;
Console.WriteLine("---------------------------------------------------------------------------------");
Console.WriteLine("--No--------------Email----------------------Size-----------------TimeDiff-------");
var consumer = new EventingBasicConsumer(channel);
consumer.Received += (model, ea) =>
{
    var body = ea.Body.ToArray();
    var message = Encoding.UTF8.GetString(body);


	var user = JsonConvert.DeserializeObject<Result>(message);
	var size = Encoding.UTF8.GetByteCount(message);
    var diff = DateTime.UtcNow - user.Sendtime;
	Console.WriteLine($"--{countuser++}---------{user.Email}----------{size}-------{diff}----");
	//Console.WriteLine($" [x] Received {message}");
	//   Console.WriteLine($" [x] Received Time {DateTime.UtcNow}");
};
channel.BasicConsume(queue: "hello",
                     autoAck: true,
                     consumer: consumer);

Console.WriteLine(" Press [enter] to exit.");
Console.ReadLine();