using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Receive;
using Newtonsoft.Json;
using static System.Runtime.InteropServices.JavaScript.JSType;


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