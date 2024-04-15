using System;
using System.Text;
using RabbitMQ.Client;
using Newtonsoft.Json;

namespace RabbitMQNameSpce
{
    public interface IRabbitMQService
    {
        void SendMessage(string message);
        void CloseConnection();
    }

    public class RabbitMQService : IRabbitMQService
    {
        private readonly IConnection _connection;
        private readonly IModel _channel;

        public RabbitMQService(IConnectionFactory factory)
        {
            _connection = factory.CreateConnection();
            _channel = _connection.CreateModel();
            _channel.QueueDeclare(queue: "hello",
                                  durable: false,
                                  exclusive: false,
                                  autoDelete: false,
                                  arguments: null);
        }


        public void SendMessage(string message)
        {
            message = "TimeNow :: " + DateTime.UtcNow + " ::  " + message;
            var body = Encoding.UTF8.GetBytes(message);
            _channel.BasicPublish(exchange: string.Empty,
                                  routingKey: "hello",
                                  basicProperties: null,
                                  body: body);
          //  Console.WriteLine($" [x] Sent {message}");
        }

        public void CloseConnection()
        {
            _channel.Close();
            _connection.Close();
        }
    }
}