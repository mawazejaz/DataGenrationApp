using System.Text;
using CoreLibrary;
using RabbitMQ.Client;

namespace RabbitMQNameSpce
{
	public interface IRabbitMQService : IDisposable
	{
		void SendMessage(string message);
	}

	public class RabbitMQService : IRabbitMQService
	{
		private readonly IConnection _connection;
		private readonly IModel _channel;
		private readonly string _queueName;
		private bool _disposed;

		public RabbitMQService(IConnectionFactory factory)
		{
			_queueName = AppConfig.RabbitMq.QueueName;

			_connection = factory.CreateConnection();
			_channel = _connection.CreateModel();
			_channel.QueueDeclare(queue: _queueName,
								  durable: false,
								  exclusive: false,
								  autoDelete: false,
								  arguments: null);
		}

		public void SendMessage(string message)
		{
			var body = Encoding.UTF8.GetBytes(message);

			_channel.BasicPublish(exchange: string.Empty,
								  routingKey: _queueName,
								  basicProperties: null,
								  body: body);
		}

		public void Dispose()
		{
			if (_disposed)
			{
				return;
			}

			_channel.Dispose();
			_connection.Dispose();
			_disposed = true;
		}
	}
}
